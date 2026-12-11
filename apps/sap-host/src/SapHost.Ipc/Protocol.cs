using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using SapHost.Core;

namespace SapHost.Ipc
{
    public static class IpcProtocol
    {
        public const string Version = "1.0";
        public const string HostVersion = "0.3.0-phase3a";
        public const int MaximumFrameBytes = 65536;
        public const int HandshakeTimeoutMilliseconds = 5000;
        public const int RequestTimeoutMilliseconds = 5000;
        public const int MaximumServerInstances = 2;
        public const int MaximumReplayEntries = 128;

        public static readonly string[] Operations =
        {
            "get_host_info",
            "get_connection_status",
            "get_company_info",
            "get_item_by_code",
            "list_items",
            "compile_report_query",
            "execute_report_query",
            "create_item",
            "update_item",
            "remove_item",
            "get_sales_order",
            "create_sales_order",
            "update_sales_order",
            "cancel_sales_order",
            "get_diagnostics",
            "test_connection"
        };
    }

    public sealed class IpcRequest
    {
        public string ProtocolVersion { get; set; }
        public string RequestId { get; set; }
        public string Operation { get; set; }
        public string HostInstance { get; set; }
        public string SessionId { get; set; }
        public long SessionGeneration { get; set; }
        public IDictionary<string, object> Payload { get; set; }
    }

    public static class StrictJson
    {
        private static readonly string[] RequestFields =
        {
            "protocolVersion", "requestId", "operation", "hostInstance",
            "sessionId", "sessionGeneration", "payload"
        };

        public static IpcRequest ParseRequest(string json, bool handshake)
        {
            var serializer = NewSerializer();
            object parsed = serializer.DeserializeObject(json);
            var root = parsed as IDictionary<string, object>;
            if (root == null)
            {
                throw new InvalidDataException("PROTOCOL_ROOT_INVALID");
            }

            RejectUnknown(root, RequestFields);
            string[] required = handshake
                ? new[] { "protocolVersion", "requestId", "operation", "hostInstance", "sessionGeneration", "payload" }
                : RequestFields;
            Require(root, required);

            var request = new IpcRequest
            {
                ProtocolVersion = ReadString(root, "protocolVersion", 16),
                RequestId = ReadString(root, "requestId", 64),
                Operation = ReadString(root, "operation", 64),
                HostInstance = ReadString(root, "hostInstance", 64),
                SessionGeneration = ReadInt64(root, "sessionGeneration"),
                Payload = ReadObject(root, "payload")
            };
            if (!handshake)
            {
                request.SessionId = ReadString(root, "sessionId", 64);
            }
            else if (root.ContainsKey("sessionId") && root["sessionId"] != null)
            {
                throw new InvalidDataException("HANDSHAKE_SESSION_ID_NOT_ALLOWED");
            }

            return request;
        }

        public static string Serialize(IDictionary<string, object> value)
        {
            string json = NewSerializer().Serialize(value);
            if (Encoding.UTF8.GetByteCount(json) > IpcProtocol.MaximumFrameBytes)
            {
                throw new InvalidDataException("RESPONSE_TOO_LARGE");
            }

            return json;
        }

        public static void RequirePayloadFields(
            IDictionary<string, object> payload,
            params string[] required)
        {
            RejectUnknown(payload, required);
            Require(payload, required);
        }

        public static void RequirePayloadFieldsWithOptional(
            IDictionary<string, object> payload, string[] required, params string[] optional)
        {
            RejectUnknown(payload, required.Concat(optional));
            Require(payload, required);
        }

        public static string PayloadOptionalString(
            IDictionary<string, object> payload, string name, int maximumLength)
        {
            object raw;
            if (!payload.TryGetValue(name, out raw) || raw == null) return null;
            return ReadString(payload, name, maximumLength);
        }

        public static double? PayloadOptionalNumber(IDictionary<string, object> payload, string name)
        {
            object raw;
            if (!payload.TryGetValue(name, out raw) || raw == null) return null;
            return PayloadNumber(payload, name);
        }

        public static DateTime? PayloadOptionalDate(IDictionary<string, object> payload, string name)
        {
            object raw;
            if (!payload.TryGetValue(name, out raw) || raw == null) return null;
            return PayloadDate(payload, name);
        }

        public static string PayloadString(
            IDictionary<string, object> payload,
            string name,
            int maximumLength)
        {
            return ReadString(payload, name, maximumLength);
        }

        public static string PayloadSearchText(IDictionary<string, object> payload, string name)
        {
            object raw;
            string value = payload.TryGetValue(name, out raw) ? raw as string : null;
            if (value == null || value.Length > 100 || value.Any(char.IsControl))
                throw new InvalidDataException("PROTOCOL_SEARCH_INVALID");
            return value;
        }

        public static int PayloadInt32(IDictionary<string, object> payload, string name)
        {
            object value;
            if (!payload.TryGetValue(name, out value) || !(value is int))
                throw new InvalidDataException("PROTOCOL_INTEGER_INVALID");
            return (int)value;
        }

        public static bool PayloadBoolean(IDictionary<string, object> payload, string name)
        {
            object value;
            if (!payload.TryGetValue(name, out value) || !(value is bool))
                throw new InvalidDataException("PROTOCOL_BOOLEAN_INVALID");
            return (bool)value;
        }

        public static double PayloadNumber(IDictionary<string, object> payload, string name)
        {
            object value;
            if (!payload.TryGetValue(name, out value) ||
                !(value is int || value is long || value is double || value is decimal))
                throw new InvalidDataException("PROTOCOL_NUMBER_INVALID");
            double result = Convert.ToDouble(value, CultureInfo.InvariantCulture);
            if (double.IsNaN(result) || double.IsInfinity(result))
                throw new InvalidDataException("PROTOCOL_NUMBER_INVALID");
            return result;
        }

        public static DateTime PayloadDate(IDictionary<string, object> payload, string name)
        {
            string value = ReadString(payload, name, 10);
            DateTime result;
            if (!DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out result))
                throw new InvalidDataException("PROTOCOL_DATE_INVALID");
            return result;
        }

        public static object[] PayloadArray(IDictionary<string, object> payload, string name, int maximumItems)
        {
            object value;
            var result = payload.TryGetValue(name, out value) ? value as object[] : null;
            if (result == null || result.Length == 0 || result.Length > maximumItems)
                throw new InvalidDataException("PROTOCOL_ARRAY_INVALID");
            return result;
        }

        public static IDictionary<string, object> PayloadObject(object value)
        {
            var result = value as IDictionary<string, object>;
            if (result == null) throw new InvalidDataException("PROTOCOL_OBJECT_INVALID");
            return result;
        }

        private static JavaScriptSerializer NewSerializer() => new JavaScriptSerializer
        {
            MaxJsonLength = IpcProtocol.MaximumFrameBytes,
            RecursionLimit = 16
        };

        private static void RejectUnknown(IDictionary<string, object> value, IEnumerable<string> allowed)
        {
            var names = new HashSet<string>(allowed, StringComparer.Ordinal);
            if (value.Keys.Any(key => !names.Contains(key)))
            {
                throw new InvalidDataException("PROTOCOL_UNKNOWN_FIELD");
            }
        }

        private static void Require(IDictionary<string, object> value, IEnumerable<string> required)
        {
            if (required.Any(name => !value.ContainsKey(name)))
            {
                throw new InvalidDataException("PROTOCOL_REQUIRED_FIELD_MISSING");
            }
        }

        private static string ReadString(
            IDictionary<string, object> value,
            string name,
            int maximumLength)
        {
            object raw;
            string text;
            if (!value.TryGetValue(name, out raw) || (text = raw as string) == null ||
                string.IsNullOrWhiteSpace(text) || text.Length > maximumLength || text.Any(char.IsControl))
            {
                throw new InvalidDataException("PROTOCOL_STRING_INVALID");
            }

            return text;
        }

        private static long ReadInt64(IDictionary<string, object> value, string name)
        {
            object raw;
            if (!value.TryGetValue(name, out raw))
            {
                throw new InvalidDataException("PROTOCOL_INTEGER_MISSING");
            }

            if (raw is int || raw is long)
            {
                return Convert.ToInt64(raw, CultureInfo.InvariantCulture);
            }

            throw new InvalidDataException("PROTOCOL_INTEGER_INVALID");
        }

        private static IDictionary<string, object> ReadObject(
            IDictionary<string, object> value,
            string name)
        {
            object raw;
            var result = value.TryGetValue(name, out raw) ? raw as IDictionary<string, object> : null;
            if (result == null)
            {
                throw new InvalidDataException("PROTOCOL_PAYLOAD_INVALID");
            }

            return result;
        }
    }

    public static class FrameCodec
    {
        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

        public static string ReadFrame(Stream stream, int timeoutMilliseconds)
        {
            if (stream == null)
            {
                throw new ArgumentNullException(nameof(stream));
            }

            Task<string> read = Task.Run(() => ReadFrameCore(stream));
            Task completed = Task.WhenAny(read, Task.Delay(timeoutMilliseconds)).GetAwaiter().GetResult();
            if (!object.ReferenceEquals(completed, read))
            {
                throw new TimeoutException("IPC_FRAME_TIMEOUT");
            }

            return read.GetAwaiter().GetResult();
        }

        public static void WriteFrame(Stream stream, string json)
        {
            byte[] payload = StrictUtf8.GetBytes(json ?? string.Empty);
            if (payload.Length == 0 || payload.Length > IpcProtocol.MaximumFrameBytes)
            {
                throw new InvalidDataException("IPC_FRAME_SIZE_INVALID");
            }

            byte[] header = BitConverter.GetBytes(payload.Length);
            stream.Write(header, 0, header.Length);
            stream.Write(payload, 0, payload.Length);
            stream.Flush();
        }

        private static string ReadFrameCore(Stream stream)
        {
            byte[] header = ReadExactly(stream, sizeof(int));
            int length = BitConverter.ToInt32(header, 0);
            if (length <= 0 || length > IpcProtocol.MaximumFrameBytes)
            {
                throw new InvalidDataException("IPC_FRAME_SIZE_INVALID");
            }

            byte[] payload = ReadExactly(stream, length);
            return StrictUtf8.GetString(payload);
        }

        private static byte[] ReadExactly(Stream stream, int length)
        {
            var buffer = new byte[length];
            int offset = 0;
            while (offset < length)
            {
                int count = stream.Read(buffer, offset, length - offset);
                if (count <= 0)
                {
                    throw new EndOfStreamException("IPC_FRAME_TRUNCATED");
                }

                offset += count;
            }

            return buffer;
        }
    }

    public static class IpcResponse
    {
        public static IDictionary<string, object> Success(
            IpcRequest request,
            string sessionId,
            long generation,
            object result)
        {
            return Envelope(request, sessionId, generation, true, result, null);
        }

        public static IDictionary<string, object> Failure(
            IpcRequest request,
            string sessionId,
            long generation,
            string code,
            string message,
            string diagnosticCode)
        {
            var error = new Dictionary<string, object>
            {
                { "code", code },
                { "message", message },
                { "diagnosticCode", diagnosticCode }
            };
            return Envelope(request, sessionId, generation, false, null, error);
        }

        private static IDictionary<string, object> Envelope(
            IpcRequest request,
            string sessionId,
            long generation,
            bool ok,
            object result,
            object error)
        {
            var response = new Dictionary<string, object>
            {
                { "protocolVersion", IpcProtocol.Version },
                { "requestId", request?.RequestId ?? "unavailable" },
                { "hostInstance", request?.HostInstance ?? "unavailable" },
                { "sessionId", sessionId ?? string.Empty },
                { "sessionGeneration", generation },
                { "ok", ok }
            };
            response.Add(ok ? "result" : "error", ok ? result : error);
            return response;
        }
    }
}
