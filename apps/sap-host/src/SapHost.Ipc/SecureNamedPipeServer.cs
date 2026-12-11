using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.AccessControl;
using System.Threading;
using System.Threading.Tasks;
using SapHost.Core;

namespace SapHost.Ipc
{
    public sealed class SecureNamedPipeServer : IDisposable
    {
        private readonly object gate = new object();
        private readonly IIpcBackend backend;
        private readonly string hostInstance;
        private readonly string pipeName;
        private readonly byte[] secret;
        private readonly string expectedSid;
        private readonly string expectedAuthenticationId;
        private readonly SemaphoreSlim operationGate = new SemaphoreSlim(1, 1);
        private readonly SemaphoreSlim connectionGate = new SemaphoreSlim(IpcProtocol.MaximumServerInstances, IpcProtocol.MaximumServerInstances);
        private readonly ManualResetEventSlim handlersIdle = new ManualResetEventSlim(true);
        private readonly HashSet<string> replaySet = new HashSet<string>(StringComparer.Ordinal);
        private readonly Queue<string> replayOrder = new Queue<string>();
        private readonly List<NamedPipeServerStream> openStreams = new List<NamedPipeServerStream>();
        private readonly List<Thread> listeners = new List<Thread>();
        private BootstrapStore bootstrap;
        private Timer bootstrapRefresh;
        private bool stopping;
        private bool disposed;
        private int activeHandlers;

        public SecureNamedPipeServer(IIpcBackend backend)
        {
            this.backend = backend ?? throw new ArgumentNullException(nameof(backend));
            hostInstance = Guid.NewGuid().ToString("N");
            pipeName = "SapB1AT.Phase3." + hostInstance;
            secret = IpcAuthentication.CreateSecret();
            expectedSid = PipeSecurityFactory.CurrentUserSid();
            expectedAuthenticationId = PipeSecurityFactory.AuthenticationId();
        }

        public string HostInstance => hostInstance;
        public string PipeName => pipeName;
        public string BootstrapPath => bootstrap?.Path;

        public void Start()
        {
            lock (gate)
            {
                if (bootstrap != null || disposed)
                {
                    throw new InvalidOperationException("The IPC server cannot be started in its current state.");
                }

                string testDirectory = backend.RuntimeMode == "PHASE3A_FAKE"
                    ? Environment.GetEnvironmentVariable("SAP_B1_FAKE_BOOTSTRAP_DIRECTORY") : null;
                bootstrap = BootstrapStore.Write(new BootstrapDescriptor
                {
                    ProtocolVersion = IpcProtocol.Version,
                    PipeName = pipeName,
                    HostInstance = hostInstance,
                    RuntimeMode = backend.RuntimeMode,
                    SessionGeneration = backend.SessionGeneration,
                    Secret = Convert.ToBase64String(secret),
                    ExpiresAtEpochMs = DateTimeOffset.UtcNow.AddMinutes(10).ToUnixTimeMilliseconds()
                }, testDirectory);

                for (int index = 0; index < IpcProtocol.MaximumServerInstances; index++)
                {
                    var listener = new Thread(ListenLoop)
                    {
                        IsBackground = true,
                        Name = "Phase3 IPC listener " + index.ToString(CultureInfo.InvariantCulture)
                    };
                    listeners.Add(listener);
                    listener.Start();
                }

                bootstrapRefresh = new Timer(_ => RefreshBootstrap(), null,
                    TimeSpan.FromMinutes(4), TimeSpan.FromMinutes(4));
            }
        }

        public void Dispose()
        {
            List<NamedPipeServerStream> streams;
            lock (gate)
            {
                if (disposed)
                {
                    return;
                }

                stopping = true;
                bootstrapRefresh?.Dispose();
                bootstrapRefresh = null;
                streams = openStreams.ToList();
            }

            foreach (NamedPipeServerStream stream in streams)
            {
                try
                {
                    stream.Dispose();
                }
                catch (IOException)
                {
                }
            }

            foreach (Thread listener in listeners)
            {
                listener.Join(TimeSpan.FromSeconds(5));
            }

            // Closing connected streams unblocks framing reads. An already running COM call
            // cannot be cancelled, so keep synchronization objects alive until it finishes.
            bool idle = handlersIdle.Wait(TimeSpan.FromSeconds(5));

            lock (gate)
            {
                bootstrap?.Dispose();
                bootstrap = null;
            }
            Array.Clear(secret, 0, secret.Length);
            if (idle)
            {
                operationGate.Dispose();
                connectionGate.Dispose();
                handlersIdle.Dispose();
            }
            disposed = true;
        }

        private void ListenLoop()
        {
            while (true)
            {
                lock (gate)
                {
                    if (stopping)
                    {
                        return;
                    }
                }

                NamedPipeServerStream stream = null;
                try
                {
                    stream = CreatePipe();
                    lock (gate)
                    {
                        if (stopping)
                        {
                            stream.Dispose();
                            return;
                        }

                        openStreams.Add(stream);
                    }

                    stream.WaitForConnection();
                    if (!connectionGate.Wait(0))
                    {
                        lock (gate)
                        {
                            openStreams.Remove(stream);
                        }
                        stream.Dispose();
                        stream = null;
                        continue;
                    }
                    NamedPipeServerStream connected = stream;
                    stream = null;
                    lock (gate)
                    {
                        activeHandlers++;
                        handlersIdle.Reset();
                    }
                    Task.Run(() =>
                    {
                        try
                        {
                            HandleConnection(connected);
                        }
                        finally
                        {
                            connectionGate.Release();
                            lock (gate)
                            {
                                activeHandlers--;
                                if (activeHandlers == 0)
                                {
                                    handlersIdle.Set();
                                }
                            }
                        }
                    });
                }
                catch (Exception exception) when (
                    exception is IOException || exception is ObjectDisposedException || exception is UnauthorizedAccessException)
                {
                    if (stream != null)
                    {
                        lock (gate)
                        {
                            openStreams.Remove(stream);
                        }
                        stream.Dispose();
                    }
                    lock (gate)
                    {
                        if (stopping)
                        {
                            return;
                        }
                    }
                }
            }
        }

        private void RefreshBootstrap()
        {
            lock (gate)
            {
                if (stopping || bootstrap == null)
                {
                    return;
                }

                try
                {
                    bootstrap.RefreshExpiry();
                }
                catch (Exception)
                {
                    // Existing sessions continue; new clients fail closed when the descriptor expires.
                    Console.Error.WriteLine("IPC_BOOTSTRAP_REFRESH_FAILED");
                }
            }
        }

        private NamedPipeServerStream CreatePipe()
        {
            PipeSecurity security = PipeSecurityFactory.CreateCurrentUserOnly();
            return new NamedPipeServerStream(
                pipeName,
                PipeDirection.InOut,
                IpcProtocol.MaximumServerInstances,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous,
                4096,
                4096,
                security);
        }

        private void HandleConnection(NamedPipeServerStream stream)
        {
            try
            {
                PipeSecurityFactory.VerifyClient(stream, expectedSid, expectedAuthenticationId);
                IpcRequest handshake = StrictJson.ParseRequest(
                    FrameCodec.ReadFrame(stream, IpcProtocol.HandshakeTimeoutMilliseconds),
                    true);
                ValidateHandshake(handshake);
                string clientNonce = StrictJson.PayloadString(handshake.Payload, "clientNonce", 128);
                string proof = StrictJson.PayloadString(handshake.Payload, "proof", 128);
                StrictJson.RequirePayloadFields(handshake.Payload, "clientNonce", "proof");

                string clientPurpose = ClientProofPurpose(clientNonce);
                if (!IpcAuthentication.VerifyProof(secret, clientPurpose, proof) || !RememberNonce(clientNonce))
                {
                    WriteFailure(stream, handshake, "ACCESS_DENIED", "IPC authentication failed.", "IPC_AUTH_INVALID");
                    return;
                }

                string serverNonce = IpcAuthentication.CreateNonce();
                var handshakeResult = new Dictionary<string, object>
                {
                    { "hostVersion", IpcProtocol.HostVersion },
                    { "runtimeMode", backend.RuntimeMode },
                    { "serverNonce", serverNonce },
                    { "proof", IpcAuthentication.Proof(secret, ServerProofPurpose(clientNonce, serverNonce)) },
                    { "supportedOperations", IpcProtocol.Operations }
                };
                Write(stream, IpcResponse.Success(
                    handshake,
                    backend.SessionId,
                    backend.SessionGeneration,
                    handshakeResult));

                IpcRequest request = StrictJson.ParseRequest(
                    FrameCodec.ReadFrame(stream, IpcProtocol.RequestTimeoutMilliseconds),
                    false);
                ValidateAuthorizedRequest(request);
                if (!operationGate.Wait(0))
                {
                    WriteFailure(stream, request, "BUSY", "The SAP operation queue is busy.", "IPC_QUEUE_SATURATED");
                    return;
                }

                try
                {
                    Dispatch(stream, request);
                }
                finally
                {
                    operationGate.Release();
                }
            }
            catch (TimeoutException)
            {
            }
            catch (Exception exception) when (
                exception is InvalidDataException ||
                exception is UnauthorizedAccessException ||
                exception is IOException ||
                exception is FormatException)
            {
                TryWriteProtocolFailure(stream, exception);
            }
            catch (Exception exception)
            {
                TryWriteProtocolFailure(stream, exception);
            }
            finally
            {
                lock (gate)
                {
                    openStreams.Remove(stream);
                }

                stream.Dispose();
            }
        }

        private void ValidateHandshake(IpcRequest request)
        {
            if (!string.Equals(request.ProtocolVersion, IpcProtocol.Version, StringComparison.Ordinal))
            {
                throw new InvalidDataException("IPC_PROTOCOL_VERSION_UNSUPPORTED");
            }
            if (!string.Equals(request.Operation, "handshake", StringComparison.Ordinal) ||
                !string.Equals(request.HostInstance, hostInstance, StringComparison.Ordinal) ||
                request.SessionGeneration != backend.SessionGeneration)
            {
                throw new UnauthorizedAccessException("IPC_HOST_IDENTITY_REJECTED");
            }
        }

        private void ValidateAuthorizedRequest(IpcRequest request)
        {
            if (!string.Equals(request.ProtocolVersion, IpcProtocol.Version, StringComparison.Ordinal))
            {
                throw new InvalidDataException("IPC_PROTOCOL_VERSION_UNSUPPORTED");
            }
            if (!string.Equals(request.HostInstance, hostInstance, StringComparison.Ordinal))
            {
                throw new UnauthorizedAccessException("IPC_HOST_IDENTITY_REJECTED");
            }
            if (!backend.IsSessionCurrent(request.SessionId, request.SessionGeneration))
            {
                throw new InvalidDataException("IPC_SESSION_STALE");
            }
            if (!IpcProtocol.Operations.Contains(request.Operation, StringComparer.Ordinal))
            {
                throw new InvalidDataException("IPC_OPERATION_UNKNOWN");
            }
        }

        private void Dispatch(NamedPipeServerStream stream, IpcRequest request)
        {
            switch (request.Operation)
            {
                case "get_host_info":
                    RequireEmptyPayload(request);
                    WriteSuccess(stream, request, new Dictionary<string, object>
                    {
                        { "protocolVersion", IpcProtocol.Version },
                        { "hostVersion", IpcProtocol.HostVersion },
                        { "runtimeMode", backend.RuntimeMode },
                        { "processArchitecture", Environment.Is64BitProcess ? "x64" : "x86" },
                        { "supportedOperations", IpcProtocol.Operations }
                    });
                    return;
                case "get_connection_status":
                    RequireEmptyPayload(request);
                    IDictionary<string, object> status = backend.GetConnectionStatus();
                    status["hostInstance"] = hostInstance;
                    status["sessionGeneration"] = backend.SessionGeneration;
                    WriteSuccess(stream, request, status);
                    return;
                case "get_company_info":
                    RequireEmptyPayload(request);
                    WriteHostResult(stream, request, backend.GetCompanyInfo(), CompanyResult);
                    return;
                case "get_item_by_code":
                    StrictJson.RequirePayloadFields(request.Payload, "itemCode");
                    string itemCode = StrictJson.PayloadString(request.Payload, "itemCode", HostProtocol.MaximumItemCodeScalars * 2);
                    WriteHostResult(stream, request, backend.GetItem(itemCode), ItemResult);
                    return;
                case "list_items":
                    StrictJson.RequirePayloadFields(request.Payload,
                        "query", "filterBy", "sortBy", "descending", "page", "pageSize", "refresh");
                    WriteHostResult(stream, request, backend.ListItems(
                        StrictJson.PayloadSearchText(request.Payload, "query"),
                        StrictJson.PayloadString(request.Payload, "filterBy", 8),
                        StrictJson.PayloadString(request.Payload, "sortBy", 8),
                        StrictJson.PayloadBoolean(request.Payload, "descending"),
                        StrictJson.PayloadInt32(request.Payload, "page"),
                        StrictJson.PayloadInt32(request.Payload, "pageSize"),
                        StrictJson.PayloadBoolean(request.Payload, "refresh")), ItemPageResult);
                    return;
                case "compile_report_query":
                    WriteHostResult(stream, request,
                        backend.CompileReportQuery(ReadReportQueryDefinition(request.Payload)),
                        value => new Dictionary<string, object>
                        {
                            { "sql", value.Sql },
                            { "resultFields", value.ResultFields.ToArray() }
                        });
                    return;
                case "execute_report_query":
                    StrictJson.RequirePayloadFields(request.Payload, "plan", "page", "pageSize");
                    WriteHostResult(stream, request, backend.ExecuteReportQuery(
                        ReadReportQueryDefinition(StrictJson.PayloadObject(request.Payload["plan"])),
                        StrictJson.PayloadInt32(request.Payload, "page"),
                        StrictJson.PayloadInt32(request.Payload, "pageSize")),
                        value => new Dictionary<string, object>
                        {
                            { "fields", value.Fields.ToArray() },
                            { "rows", value.Rows.ToArray() },
                            { "total", value.Total },
                            { "page", value.Page },
                            { "pageSize", value.PageSize },
                            { "durationMs", value.DurationMs }
                        });
                    return;
                case "create_item":
                    WriteHostResult(stream, request, backend.CreateItem(ReadItemDraft(request.Payload)), value => value);
                    return;
                case "update_item":
                    WriteHostResult(stream, request, backend.UpdateItem(ReadItemDraft(request.Payload)), value => value);
                    return;
                case "remove_item":
                    StrictJson.RequirePayloadFields(request.Payload, "itemCode");
                    WriteHostResult(stream, request, backend.RemoveItem(
                        StrictJson.PayloadString(request.Payload, "itemCode", HostProtocol.MaximumItemCodeScalars * 2)), value => value);
                    return;
                case "get_sales_order":
                    StrictJson.RequirePayloadFields(request.Payload, "docEntry");
                    WriteHostResult(stream, request, backend.GetSalesOrder(
                        StrictJson.PayloadInt32(request.Payload, "docEntry")), SalesOrderResult);
                    return;
                case "create_sales_order":
                    WriteHostResult(stream, request, backend.CreateSalesOrder(ReadSalesOrderDraft(request.Payload)), value => value);
                    return;
                case "update_sales_order":
                    StrictJson.RequirePayloadFields(request.Payload, "docEntry", "dueDate");
                    WriteHostResult(stream, request, backend.UpdateSalesOrderDueDate(
                        StrictJson.PayloadInt32(request.Payload, "docEntry"),
                        StrictJson.PayloadDate(request.Payload, "dueDate")), value => value);
                    return;
                case "cancel_sales_order":
                    StrictJson.RequirePayloadFields(request.Payload, "docEntry");
                    WriteHostResult(stream, request, backend.CancelSalesOrder(
                        StrictJson.PayloadInt32(request.Payload, "docEntry")), value => value);
                    return;
                case "get_diagnostics":
                    RequireEmptyPayload(request);
                    WriteSuccess(stream, request, backend.GetDiagnostics());
                    return;
                case "test_connection":
                    RequireEmptyPayload(request);
                    WriteSuccess(stream, request, backend.TestConnection());
                    return;
                default:
                    WriteFailure(stream, request, "PROTOCOL_ERROR", "The operation is not supported.", "IPC_OPERATION_UNKNOWN");
                    return;
            }
        }

        private void RequireEmptyPayload(IpcRequest request)
        {
            StrictJson.RequirePayloadFields(request.Payload);
        }

        private static ItemDraft ReadItemDraft(IDictionary<string, object> payload)
        {
            StrictJson.RequirePayloadFields(payload, "itemCode", "itemName", "itemGroup",
                "manufacturerCode", "inventoryItem", "salesItem", "purchaseItem");
            return new ItemDraft(
                StrictJson.PayloadString(payload, "itemCode", HostProtocol.MaximumItemCodeScalars * 2),
                StrictJson.PayloadString(payload, "itemName", 200),
                StrictJson.PayloadInt32(payload, "itemGroup"),
                StrictJson.PayloadInt32(payload, "manufacturerCode"),
                StrictJson.PayloadBoolean(payload, "inventoryItem"),
                StrictJson.PayloadBoolean(payload, "salesItem"),
                StrictJson.PayloadBoolean(payload, "purchaseItem"));
        }

        private static ReportQueryDefinition ReadReportQueryDefinition(IDictionary<string, object> payload)
        {
            StrictJson.RequirePayloadFields(payload, "sourceId", "columns", "joins", "filters",
                "sortBy", "descending", "groupBy", "includeCount", "includeOnHandSum");
            object[] rawFilters = ReportArray(payload, "filters", 6);
            var filters = new List<ReportQueryFilter>();
            foreach (object raw in rawFilters)
            {
                IDictionary<string, object> filter = StrictJson.PayloadObject(raw);
                StrictJson.RequirePayloadFields(filter, "fieldId", "comparison", "value");
                filters.Add(new ReportQueryFilter(
                    StrictJson.PayloadString(filter, "fieldId", 32),
                    StrictJson.PayloadString(filter, "comparison", 8),
                    StrictJson.PayloadString(filter, "value", 100)));
            }
            return new ReportQueryDefinition(
                StrictJson.PayloadString(payload, "sourceId", 32),
                ReportStrings(payload, "columns", 8), filters,
                StrictJson.PayloadString(payload, "sortBy", 32),
                StrictJson.PayloadBoolean(payload, "descending"),
                ReportStrings(payload, "groupBy", 3),
                StrictJson.PayloadBoolean(payload, "includeCount"),
                StrictJson.PayloadBoolean(payload, "includeOnHandSum"),
                ReportStrings(payload, "joins", 1));
        }

        private static object[] ReportArray(IDictionary<string, object> payload, string name, int maximum)
        {
            object raw;
            object[] values = payload.TryGetValue(name, out raw) ? raw as object[] : null;
            if (values == null || values.Length > maximum)
                throw new InvalidDataException("PROTOCOL_REPORT_ARRAY_INVALID");
            return values;
        }

        private static string[] ReportStrings(IDictionary<string, object> payload, string name, int maximum)
        {
            return ReportArray(payload, name, maximum).Select(raw =>
            {
                string value = raw as string;
                if (value == null || value.Length == 0 || value.Length > 32 || value.Any(char.IsControl))
                    throw new InvalidDataException("PROTOCOL_REPORT_FIELD_INVALID");
                return value;
            }).ToArray();
        }

        private static SalesOrderDraft ReadSalesOrderDraft(IDictionary<string, object> payload)
        {
            StrictJson.RequirePayloadFieldsWithOptional(payload,
                new[] { "cardCode", "dueDate", "lines" },
                "externalReference", "postingDate", "shippingAddress", "comments");
            object[] rawLines = StrictJson.PayloadArray(payload, "lines", 100);
            var lines = new List<SalesOrderLineDraft>();
            foreach (object value in rawLines)
            {
                IDictionary<string, object> line = StrictJson.PayloadObject(value);
                StrictJson.RequirePayloadFieldsWithOptional(line,
                    new[] { "itemCode", "quantity" }, "priceAfterVat", "warehouseCode");
                lines.Add(new SalesOrderLineDraft(
                    StrictJson.PayloadString(line, "itemCode", HostProtocol.MaximumItemCodeScalars * 2),
                    StrictJson.PayloadNumber(line, "quantity"),
                    StrictJson.PayloadOptionalNumber(line, "priceAfterVat"),
                    StrictJson.PayloadOptionalString(line, "warehouseCode", 8)));
            }
            return new SalesOrderDraft(
                StrictJson.PayloadString(payload, "cardCode", 15),
                StrictJson.PayloadDate(payload, "dueDate"),
                lines,
                StrictJson.PayloadOptionalString(payload, "externalReference", 100),
                StrictJson.PayloadOptionalDate(payload, "postingDate"),
                StrictJson.PayloadOptionalString(payload, "shippingAddress", 254),
                StrictJson.PayloadOptionalString(payload, "comments", 254));
        }

        private void WriteHostResult<T>(
            NamedPipeServerStream stream,
            IpcRequest request,
            HostResult<T> result,
            Func<T, object> projector)
        {
            if (result.IsSuccess)
            {
                WriteSuccess(stream, request, projector(result.Value));
                return;
            }

            WriteFailure(
                stream,
                request,
                ErrorCode(result.Error.Code),
                result.Error.Message,
                result.Error.DiagnosticCode);
        }

        private static object CompanyResult(CompanyInfo company) => new Dictionary<string, object>
        {
            { "companyName", company.CompanyName },
            { "databaseName", company.DatabaseName },
            { "sapVersion", company.SapVersion }
        };

        private static object ItemResult(ItemInfo item) => new Dictionary<string, object>
        {
            { "itemCode", item.ItemCode },
            { "itemName", item.ItemName },
            { "itemGroup", item.ItemGroup },
            { "manufacturerCode", item.ManufacturerCode },
            { "inventoryItem", item.InventoryItem },
            { "salesItem", item.SalesItem },
            { "purchaseItem", item.PurchaseItem },
            { "valid", item.Valid },
            { "frozen", item.Frozen },
            { "validFrom", FormatDate(item.ValidFrom) },
            { "validTo", FormatDate(item.ValidTo) },
            { "frozenFrom", FormatDate(item.FrozenFrom) },
            { "frozenTo", FormatDate(item.FrozenTo) },
            { "active", item.Active },
            { "inventoryUom", item.InventoryUom }
        };

        private static object ItemPageResult(ItemCatalogPage page) => new Dictionary<string, object>
        {
            { "items", page.Items.Select(ItemResult).ToArray() },
            { "total", page.Total },
            { "page", page.Page },
            { "pageSize", page.PageSize }
        };

        private static object SalesOrderResult(SalesOrderInfo order) => new Dictionary<string, object>
        {
            { "docEntry", order.DocEntry },
            { "docNum", order.DocNum },
            { "cardCode", order.CardCode },
            { "dueDate", order.DueDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) },
            { "status", order.Status },
            { "externalReference", order.ExternalReference },
            { "lines", order.Lines.Select(line => new Dictionary<string, object>
                {
                    { "itemCode", line.ItemCode }, { "quantity", line.Quantity }
                }).ToArray() }
        };

        private static string FormatDate(DateTime? value) =>
            value.HasValue ? value.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null;

        private static string ErrorCode(HostErrorCode code)
        {
            switch (code)
            {
                case HostErrorCode.InvalidInput: return "INVALID_INPUT";
                case HostErrorCode.NotConnected: return "NOT_CONNECTED";
                case HostErrorCode.ItemNotFound: return "ITEM_NOT_FOUND";
                case HostErrorCode.OrderNotFound: return "ORDER_NOT_FOUND";
                case HostErrorCode.AccessDenied: return "ACCESS_DENIED";
                case HostErrorCode.WriteNotAuthorized: return "WRITE_NOT_AUTHORIZED";
                case HostErrorCode.CompanyNotAuthorized: return "UNAUTHORIZED_COMPANY";
                case HostErrorCode.SessionChanged: return "SESSION_INVALIDATED";
                case HostErrorCode.HostShuttingDown: return "HOST_SHUTTING_DOWN";
                case HostErrorCode.Timeout: return "TIMEOUT";
                case HostErrorCode.ResultTooLarge: return "RESULT_TOO_LARGE";
                default: return "SDK_ERROR";
            }
        }

        private void WriteSuccess(NamedPipeServerStream stream, IpcRequest request, object result)
        {
            Write(stream, IpcResponse.Success(request, backend.SessionId, backend.SessionGeneration, result));
        }

        private void WriteFailure(
            NamedPipeServerStream stream,
            IpcRequest request,
            string code,
            string message,
            string diagnosticCode)
        {
            Write(stream, IpcResponse.Failure(
                request,
                backend.SessionId,
                backend.SessionGeneration,
                code,
                message,
                diagnosticCode));
        }

        private static void Write(NamedPipeServerStream stream, IDictionary<string, object> response)
        {
            FrameCodec.WriteFrame(stream, StrictJson.Serialize(response));
        }

        private void TryWriteProtocolFailure(NamedPipeServerStream stream, Exception exception)
        {
            if (!stream.IsConnected)
            {
                return;
            }

            var request = new IpcRequest
            {
                RequestId = "unavailable",
                HostInstance = hostInstance
            };
            string code = exception is UnauthorizedAccessException ? "ACCESS_DENIED" : "PROTOCOL_ERROR";
            try
            {
                WriteFailure(stream, request, code, "The IPC request was rejected.", Diagnostic(exception));
            }
            catch (IOException)
            {
            }
        }

        private static string Diagnostic(Exception exception)
        {
            var invalid = exception as InvalidDataException;
            if (invalid != null && !string.IsNullOrWhiteSpace(invalid.Message) && invalid.Message.Length <= 80)
            {
                return invalid.Message;
            }

            var unauthorized = exception as UnauthorizedAccessException;
            if (unauthorized != null && !string.IsNullOrWhiteSpace(unauthorized.Message) && unauthorized.Message.Length <= 80)
            {
                return unauthorized.Message;
            }

            var io = exception as IOException;
            if (io != null)
            {
                return "IPC_IO_REJECTED_" + io.HResult.ToString("X8", CultureInfo.InvariantCulture);
            }

            if (exception is FormatException)
            {
                return "IPC_FORMAT_REJECTED";
            }

            var range = exception as ArgumentOutOfRangeException;
            if (range != null && !string.IsNullOrWhiteSpace(range.ParamName))
            {
                return "IPC_RANGE_REJECTED_" + range.ParamName.ToUpperInvariant();
            }

            return "IPC_REQUEST_REJECTED_" + exception.GetType().Name.ToUpperInvariant();
        }

        private string ClientProofPurpose(string clientNonce) => string.Join("|", new[]
        {
            "client", IpcProtocol.Version, hostInstance,
            backend.SessionGeneration.ToString(CultureInfo.InvariantCulture), clientNonce
        });

        private string ServerProofPurpose(string clientNonce, string serverNonce) => string.Join("|", new[]
        {
            "server", IpcProtocol.Version, hostInstance,
            backend.SessionGeneration.ToString(CultureInfo.InvariantCulture), clientNonce, serverNonce
        });

        private bool RememberNonce(string nonce)
        {
            byte[] decoded;
            try
            {
                decoded = Convert.FromBase64String(nonce);
            }
            catch (FormatException)
            {
                return false;
            }
            if (decoded.Length < 16 || decoded.Length > 64)
            {
                return false;
            }

            lock (gate)
            {
                if (!replaySet.Add(nonce))
                {
                    return false;
                }
                replayOrder.Enqueue(nonce);
                while (replayOrder.Count > IpcProtocol.MaximumReplayEntries)
                {
                    replaySet.Remove(replayOrder.Dequeue());
                }
                return true;
            }
        }
    }
}
