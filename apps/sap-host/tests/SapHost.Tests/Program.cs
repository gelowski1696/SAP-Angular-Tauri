using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SapHost.Core;
using SapHost.Ipc;

namespace SapHost.Tests
{
    internal static class Program
    {
        private static readonly List<string> Failures = new List<string>();
        private static int passed;

        private static int Main()
        {
            Run("Valid offline startup mode", ValidOfflineStartup);
            Run("Valid offline profile-check mode", ValidOfflineProfileCheckStartup);
            Run("Valid SAP client startup mode", ValidSapStartup);
            Run("Missing startup arguments", MissingStartupArguments);
            Run("Invalid startup arguments", InvalidStartupArguments);
            Run("Live startup blocked without approvals", LiveStartupBlocked);
            Run("Valid controlled live authorization", ValidLiveAuthorization);
            Run("Configured live scope", ConfiguredLiveScope);
            Run("Company scope validation", CompanyAllowlistEnforcement);
            Run("Item scope validation", ItemAllowlistEnforcement);
            Run("Unknown live configuration rejection", UnknownLiveConfigurationRejection);
            Run("Separate menu approval", SeparateMenuApproval);
            Run("Sensitive argument redaction", SensitiveArgumentRedaction);
            Run("Valid add-on identifier", ValidAddonIdentifier);
            Run("Missing add-on identifier", MissingAddonIdentifier);
            Run("Invalid add-on identifier", InvalidAddonIdentifier);
            Run("Valid packaged startup profile", ValidPackagedProfile);
            Run("Expanded packaged scope requires exact approvals", ExpandedPackagedScope);
            Run("Runtime company profile requires exact read-only scope", RuntimeCompanyProfile);
            Run("Runtime company profile rejects invalid allowlist", RuntimeCompanyProfileRejectsInvalidScope);
            Run("Runtime sales-order creation requires exact scope", RuntimeSalesOrderCreateScope);
            Run("SAP-assigned package policy requires exact hashes and scope", AssignedPackagePolicyScope);
            Run("Sales-order read and write scopes remain separate", SalesOrderScope);
            Run("Configured packaged scope", ConfiguredPackagedScope);
            Run("Packaged profile rejects missing approval", PackagedProfileRejectsMissingApproval);
            Run("Packaged profile rejects changed digest", PackagedProfileRejectsChangedDigest);
            Run("Packaged profile redacts identifier", PackagedProfileRedactsIdentifier);
            Run("Diagnostic text sanitization", DiagnosticTextSanitization);
            Run("STA dispatcher initialization", StaDispatcherInitialization);
            Run("Serialized dispatcher execution", SerializedExecution);
            Run("Owning-thread enforcement", OwningThreadEnforcement);
            Run("Dispatcher shutdown", DispatcherShutdown);
            Run("Invalid lifecycle transition", InvalidLifecycleTransition);
            Run("Session invalidation", SessionInvalidation);
            Run("Stale session rejection", StaleSessionRejection);
            Run("Simulated company retrieval", SimulatedCompanyRetrieval);
            Run("Item lookup success", ItemLookupSuccess);
            Run("Item lookup not found", ItemLookupNotFound);
            Run("Invalid item code", InvalidItemCode);
            Run("Item active date boundaries", ItemActiveDateBoundaries);
            Run("Item catalog filter sort and page", ItemCatalogFilterSortAndPage);
            Run("Report query compiler bounded projection and join", ReportQueryProjection);
            Run("Report query compiler grouping and totals", ReportQueryGrouping);
            Run("Report query compiler rejects injected structure", ReportQueryRejectsStructure);
            Run("Report query compiler escapes typed values", ReportQueryTypedValues);
            Run("Report query page and soft limit", ReportQueryPageLimits);
            Run("Fake SDK failure", FakeSdkFailure);
            Run("Menu registration", MenuRegistration);
            Run("Duplicate menu prevention", DuplicateMenuPrevention);
            Run("Menu ownership collision", MenuOwnershipCollision);
            Run("Popup menu ownership collision", PopupMenuOwnershipCollision);
            Run("Owned popup cleanup preserves unrelated child", PopupCleanupPreservesUnrelatedChild);
            Run("Unowned same-caption menu preserved", UnownedSameCaptionMenuPreserved);
            Run("Companion launch and duplicate click", CompanionLaunchAndDuplicate);
            Run("Companion exit and relaunch", CompanionExitAndRelaunch);
            Run("Companion invalid session rejected", CompanionInvalidSession);
            Run("Companion missing executable rejected", CompanionMissingExecutable);
            Run("Companion substituted executable rejected", CompanionSubstitutedExecutable);
            Run("Staged companion resolves relative to host", StagedCompanionRelativeToHost);
            Run("Companion process start failure", CompanionProcessStartFailure);
            Run("Companion shutdown rejects launch", CompanionShutdownRejectsLaunch);
            Run("Event subscription cleanup", EventSubscriptionCleanup);
            Run("Structured error mapping", StructuredErrorMapping);
            Run("COM ownership cleanup policy", ComOwnershipCleanupPolicy);
            Run("No SAP activation during isolated testing", NoSapActivation);
            Run("IPC operation allowlist", IpcOperationAllowlist);
            Run("IPC authentication proof", IpcAuthenticationProof);
            Run("IPC unknown field rejection", IpcUnknownFieldRejection);
            Run("IPC missing field rejection", IpcMissingFieldRejection);
            Run("IPC non-integer generation rejection", IpcNonIntegerGenerationRejection);
            Run("IPC oversized frame rejection", IpcOversizedFrameRejection);
            Run("IPC invalid UTF-8 rejection", IpcInvalidUtf8Rejection);
            Run("IPC partial frame handling", IpcPartialFrameHandling);
            Run("Fake IPC company and item", FakeIpcCompanyAndItem);
            Run("Fake IPC unauthorized item", FakeIpcUnauthorizedItem);
            Run("Fake IPC item lifecycle", FakeIpcItemLifecycle);
            Run("Fake IPC sales order lifecycle", FakeIpcSalesOrderLifecycle);
            Run("Strict CRUD payload fields", StrictCrudPayloadFields);
            Run("Fake IPC session invalidation", FakeIpcSessionInvalidation);
            Run("Fake IPC serialized operation evidence", FakeIpcSerializedOperationEvidence);
            Run("IPC bootstrap protected cleanup", IpcBootstrapProtectedCleanup);
            Run("IPC bootstrap protected renewal", IpcBootstrapProtectedRenewal);
            Run("Named Pipe invalid client proof rejection", NamedPipeInvalidProofRejection);
            Run("Named Pipe ACL user and network isolation", NamedPipeAclIsolation);

            Console.WriteLine($"SapHost isolated tests: {passed} passed, {Failures.Count} failed.");
            foreach (string failure in Failures)
            {
                Console.Error.WriteLine(failure);
            }

            return Failures.Count == 0 ? 0 : 1;
        }

        private static void Run(string name, Action test)
        {
            try
            {
                test();
                passed++;
                Console.WriteLine("PASS " + name);
            }
            catch (Exception exception)
            {
                Failures.Add("FAIL " + name + ": " + exception.Message);
            }
        }

        private static void ValidOfflineStartup()
        {
            StartupParseResult result = StartupParser.Parse(new[] { "--self-test" });
            Assert(result.IsSuccess && result.Request.Mode == StartupMode.OfflineSelfTest, "offline mode was not parsed");
        }

        private static void ValidOfflineProfileCheckStartup()
        {
            StartupParseResult result = StartupParser.Parse(new[] { "--verify-package-profile" });
            Assert(result.IsSuccess && result.Request.Mode == StartupMode.OfflineProfileCheck,
                "offline profile check was not parsed");
        }

        private static void ValidSapStartup()
        {
            StartupParseResult result = StartupParser.Parse(new[] { "opaque-sap-value" });
            Assert(result.IsSuccess && result.Request.Mode == StartupMode.SapClientLaunch, "SAP mode was not parsed");
            Assert(result.Request.UsesVerifiedSapLaunchContract, "direct SAP launch contract was not recognized");
            Assert(result.Request.ToString().IndexOf("opaque-sap-value", StringComparison.Ordinal) < 0, "request string exposed sensitive input");

            StartupParseResult diagnosticForm = StartupParser.Parse(new[] { "--sap-client", "opaque-sap-value" });
            Assert(diagnosticForm.IsSuccess && !diagnosticForm.Request.UsesVerifiedSapLaunchContract, "diagnostic wrapper was treated as the SAP launch contract");
        }

        private static void MissingStartupArguments()
        {
            StartupParseResult result = StartupParser.Parse(new string[0]);
            Assert(!result.IsSuccess && result.Error.DiagnosticCode == "STARTUP_ARGUMENT_MISSING", "missing args were accepted");
        }

        private static void InvalidStartupArguments()
        {
            Assert(!StartupParser.Parse(new[] { "--unknown" }).IsSuccess, "unknown mode was accepted");
            Assert(!StartupParser.Parse(new[] { "--sap-client", "bad\nvalue" }).IsSuccess, "control character was accepted");
        }

        private static void LiveStartupBlocked()
        {
            List<string> lines = ValidAuthorizationLines(false);
            lines[4] = "LiveAttachmentApproved=false";
            HostResult<LiveTestAuthorization> result = LiveTestAuthorization.Parse(lines);
            Assert(!result.IsSuccess && result.Error.DiagnosticCode == "LIVE_TEST_CONFIG_APPROVAL_MISSING", "missing approval was accepted");
        }

        private static void ValidLiveAuthorization()
        {
            HostResult<LiveTestAuthorization> result = LiveTestAuthorization.Parse(ValidAuthorizationLines(false));
            Assert(result.IsSuccess, "valid authorization was rejected");
            Assert(result.Value.ExpectedCompany == "TEST_COMPANY", "company allowlist changed");
            Assert(result.Value.ExpectedItemCode == "ITEM-001", "item allowlist changed");
        }

        private static void ConfiguredLiveScope()
        {
            List<string> lines = ValidAuthorizationLines(false);
            lines[1] = "ExpectedCompany=TEST_COMPANY";
            lines[2] = "ExpectedItemCode=ITEM-42";
            lines[3] = "ExpectedBuild=10.00.300";
            HostResult<LiveTestAuthorization> result = LiveTestAuthorization.Parse(lines);
            Assert(result.IsSuccess && result.Value.ExpectedCompany == "TEST_COMPANY" &&
                result.Value.ExpectedItemCode == "ITEM-42" && result.Value.ExpectedSdkVersion == "1000300",
                "configured scope was rejected or changed");
        }

        private static void CompanyAllowlistEnforcement()
        {
            List<string> lines = ValidAuthorizationLines(false);
            lines[1] = "ExpectedCompany=BAD/COMPANY";
            HostResult<LiveTestAuthorization> result = LiveTestAuthorization.Parse(lines);
            Assert(!result.IsSuccess && result.Error.DiagnosticCode == "LIVE_TEST_CONFIG_ALLOWLIST_MISMATCH", "invalid company was authorized");
        }

        private static void ItemAllowlistEnforcement()
        {
            List<string> lines = ValidAuthorizationLines(false);
            lines[2] = "ExpectedItemCode=BAD\nITEM";
            HostResult<LiveTestAuthorization> result = LiveTestAuthorization.Parse(lines);
            Assert(!result.IsSuccess && result.Error.DiagnosticCode == "LIVE_TEST_CONFIG_ALLOWLIST_MISMATCH", "invalid item was authorized");
        }

        private static void UnknownLiveConfigurationRejection()
        {
            List<string> lines = ValidAuthorizationLines(false);
            lines.Add("UnexpectedSetting=true");
            HostResult<LiveTestAuthorization> result = LiveTestAuthorization.Parse(lines);
            Assert(!result.IsSuccess && result.Error.DiagnosticCode == "LIVE_TEST_CONFIG_UNKNOWN_KEY", "unknown setting was accepted");
        }

        private static void SeparateMenuApproval()
        {
            HostResult<LiveTestAuthorization> withoutMenu = LiveTestAuthorization.Parse(ValidAuthorizationLines(false));
            HostResult<LiveTestAuthorization> withMenu = LiveTestAuthorization.Parse(ValidAuthorizationLines(true));
            Assert(withoutMenu.IsSuccess && !withoutMenu.Value.TemporaryMenuApproved, "menu default was not denied");
            Assert(withMenu.IsSuccess && withMenu.Value.TemporaryMenuApproved, "explicit menu approval was not retained");
        }

        private static void SensitiveArgumentRedaction()
        {
            const string secret = "do-not-log-this";
            string output = SensitiveDataRedactor.Redact("before " + secret + " after", secret);
            Assert(output == "before [REDACTED] after", "redaction failed");
        }

        private static void ValidAddonIdentifier()
        {
            HostResult<string> result = SapAddonIdentifierValidator.Validate("local-test-identifier");
            Assert(result.IsSuccess && result.Value == "local-test-identifier", "valid identifier was rejected");
        }

        private static void MissingAddonIdentifier()
        {
            HostResult<string> result = SapAddonIdentifierValidator.Validate(null);
            Assert(!result.IsSuccess && result.Error.DiagnosticCode == "ADDON_IDENTIFIER_MISSING", "missing identifier was accepted");
        }

        private static void InvalidAddonIdentifier()
        {
            HostResult<string> control = SapAddonIdentifierValidator.Validate("bad\nidentifier");
            HostResult<string> oversized = SapAddonIdentifierValidator.Validate(new string('x', SapAddonIdentifierValidator.MaximumLength + 1));
            Assert(!control.IsSuccess && control.Error.DiagnosticCode == "ADDON_IDENTIFIER_CONTROL_CHARACTER", "control character was accepted");
            Assert(!oversized.IsSuccess && oversized.Error.DiagnosticCode == "ADDON_IDENTIFIER_TOO_LONG", "oversized identifier was accepted");
        }

        private static void ValidPackagedProfile()
        {
            HostResult<PackagedLiveProfile> result = PackagedLiveProfile.Parse(ValidPackagedProfileLines());
            Assert(result.IsSuccess, "valid packaged profile was rejected");
            Assert(result.Value.LiveAuthorization.TemporaryMenuApproved, "menu approval was lost");
            Assert(result.Value.HostSha256.Length == 64, "host digest was lost");
            Assert(!result.Value.AllItemReads && !result.Value.AllSalesOrderReads &&
                !result.Value.SalesOrderTestAuthorized,
                "legacy packaged profile expanded its scope");
        }

        private static void ExpandedPackagedScope()
        {
            List<string> lines = ValidPackagedProfileLines();
            lines.AddRange(new[] {
                "ItemReadScope=ALL",
                "SalesOrderReadApproved=true",
                "SalesOrderWriteApproved=true",
                "SalesOrderCustomerCode=C001",
                "SalesOrderItemCode=ITEM-1",
                "ItemMasterWritesApproved=false"
            });
            HostResult<PackagedLiveProfile> valid = PackagedLiveProfile.Parse(lines);
            Assert(valid.IsSuccess && valid.Value.AllItemReads && !valid.Value.AllSalesOrderReads &&
                valid.Value.SalesOrderTestAuthorized &&
                valid.Value.SalesOrderCustomerCode == "C001" && valid.Value.SalesOrderItemCode == "ITEM-1",
                "expanded scope was not parsed");
            List<string> readOnly = ValidPackagedProfileLines();
            readOnly.AddRange(new[] {
                "ItemReadScope=ALL",
                "SalesOrderReadApproved=true",
                "SalesOrderReadScope=ALL",
                "SalesOrderWriteApproved=false",
                "ItemMasterWritesApproved=false"
            });
            HostResult<PackagedLiveProfile> allReads = PackagedLiveProfile.Parse(readOnly);
            Assert(allReads.IsSuccess && allReads.Value.AllSalesOrderReads,
                "explicit all-order read scope was not parsed");
            Assert(!allReads.Value.SalesOrderTestAuthorized,
                "all-order read scope also enabled sales-order writes");
            readOnly[19] = "SalesOrderReadScope=PARTIAL";
            Assert(!PackagedLiveProfile.Parse(readOnly).IsSuccess,
                "unapproved sales-order read scope was accepted");
            readOnly[19] = "SalesOrderReadScope=ALL";
            readOnly[20] = "SalesOrderWriteApproved=true";
            Assert(!PackagedLiveProfile.Parse(readOnly).IsSuccess,
                "all-order read profile enabled writes");
            lines[19] = "SalesOrderWriteApproved=false";
            Assert(!PackagedLiveProfile.Parse(lines).IsSuccess, "missing write approval was accepted");
            lines[19] = "SalesOrderWriteApproved=true";
            lines[22] = "ItemMasterWritesApproved=true";
            Assert(!PackagedLiveProfile.Parse(lines).IsSuccess, "item-master writes were accepted");
        }

        private static List<string> RuntimeCompanyProfileLines()
        {
            List<string> lines = ValidPackagedProfileLines();
            lines[16] = "AddonIdentifier=";
            lines.AddRange(new[] {
                "ItemReadScope=ALL",
                "SalesOrderReadApproved=true",
                "SalesOrderReadScope=ALL",
                "SalesOrderWriteApproved=false",
                "ItemMasterWritesApproved=false",
                "CompanySelection=RUNTIME_ALLOWLIST",
                "AllowedCompanies=TEST_COMPANY,SECOND_COMPANY",
                "UiIdentifierMode=OMIT"
            });
            return lines;
        }

        private static void RuntimeCompanyProfile()
        {
            HostResult<PackagedLiveProfile> result = PackagedLiveProfile.Parse(RuntimeCompanyProfileLines());
            Assert(result.IsSuccess, "runtime company profile was rejected");
            Assert(result.Value.RuntimeCompanyScope && result.Value.OmitUiIdentifier &&
                result.Value.AddonIdentifier == string.Empty, "identifier omission was not retained");
            Assert(result.Value.RuntimeAllowedCompanies.SequenceEqual(new[] { "TEST_COMPANY", "SECOND_COMPANY" }),
                "company allowlist was changed");
            Assert(result.Value.AllItemReads && result.Value.AllSalesOrderReads &&
                !result.Value.SalesOrderTestAuthorized, "runtime profile enabled writes or lost read scope");
            List<string> legacy = ValidPackagedProfileLines();
            legacy[16] = "AddonIdentifier=";
            Assert(!PackagedLiveProfile.Parse(legacy).IsSuccess,
                "legacy profile accepted an omitted identifier");
        }

        private static void RuntimeCompanyProfileRejectsInvalidScope()
        {
            List<string> lines = RuntimeCompanyProfileLines();
            lines[23] = "AllowedCompanies=SECOND_COMPANY";
            Assert(!PackagedLiveProfile.Parse(lines).IsSuccess, "configured company was absent from allowlist");
            lines[23] = "AllowedCompanies=TEST_COMPANY,TEST_COMPANY";
            Assert(!PackagedLiveProfile.Parse(lines).IsSuccess, "duplicate company was accepted");
            lines[23] = "AllowedCompanies=TEST_COMPANY,BAD/COMPANY";
            Assert(!PackagedLiveProfile.Parse(lines).IsSuccess, "invalid company name was accepted");
            lines[23] = "AllowedCompanies=TEST_COMPANY,SECOND_COMPANY";
            lines[16] = "AddonIdentifier=test-only-identifier";
            Assert(!PackagedLiveProfile.Parse(lines).IsSuccess,
                "runtime profile accepted an identifier despite omission mode");
            lines[16] = "AddonIdentifier=";
            lines[20] = "SalesOrderWriteApproved=true";
            Assert(!PackagedLiveProfile.Parse(lines).IsSuccess, "runtime profile enabled sales-order writes");
            lines[20] = "SalesOrderWriteApproved=false";
            lines[24] = "UiIdentifierMode=SET";
            Assert(!PackagedLiveProfile.Parse(lines).IsSuccess, "runtime profile accepted identifier mode change");
        }

        private static void RuntimeSalesOrderCreateScope()
        {
            List<string> lines = RuntimeCompanyProfileLines();
            lines[20] = "SalesOrderWriteApproved=true";
            lines.AddRange(new[] {
                "SalesOrderCreateScope=ALL",
                "SalesOrderUpdateApproved=false",
                "SalesOrderCancelApproved=false"
            });
            HostResult<PackagedLiveProfile> result = PackagedLiveProfile.Parse(lines);
            Assert(result.IsSuccess && result.Value.AllSalesOrderCreates &&
                !result.Value.AllSalesOrderModifications &&
                !result.Value.SalesOrderTestAuthorized && result.Value.AllSalesOrderReads,
                "create-only runtime scope was rejected or widened");
            lines[26] = "SalesOrderUpdateApproved=true";
            Assert(!PackagedLiveProfile.Parse(lines).IsSuccess,
                "update without cancellation was accepted");
            lines[27] = "SalesOrderCancelApproved=true";
            result = PackagedLiveProfile.Parse(lines);
            Assert(result.IsSuccess && result.Value.AllSalesOrderCreates &&
                result.Value.AllSalesOrderModifications && result.Value.AllSalesOrderReads,
                "runtime update and cancellation scope was rejected");
            lines[26] = "SalesOrderUpdateApproved=false";
            Assert(!PackagedLiveProfile.Parse(lines).IsSuccess,
                "cancellation without update was accepted");
            lines[27] = "SalesOrderCancelApproved=false";
            lines[25] = "SalesOrderCreateScope=NONE";
            Assert(!PackagedLiveProfile.Parse(lines).IsSuccess, "unapproved create scope was accepted");
        }

        private static void AssignedPackagePolicyScope()
        {
            List<string> lines = new[]
            {
                "Mode=SAP_ASSIGNED_AUTO_V1", "ExpectedBuild=10.00.281",
                "AssignmentProperty=B1AT_SCOPE", "AssignmentValue=SALES_ORDER_WRITE"
            }.Concat(AssignedPackagePolicy.PayloadPaths.Select(path =>
                "FileSha256:" + path + "=" + new string('A', 64))).ToList();
            HostResult<AssignedPackagePolicy> result = AssignedPackagePolicy.Parse(lines);
            Assert(result.IsSuccess && result.Value.ExpectedBuild == "10.00.281" &&
                result.Value.FileHashes.Count == AssignedPackagePolicy.PayloadPaths.Length,
                "valid assigned package policy was rejected");
            Assert(LiveTestAuthorization.ForAssignedPackage(result.Value).TemporaryMenuApproved,
                "assigned package omitted menu authorization");
            Assert(AssignedPackagePolicy.AllowsAssignment("TEST_COMPANY", "SALES_ORDER_WRITE") &&
                !AssignedPackagePolicy.AllowsAssignment("TEST_COMPANY", "READ_ONLY") &&
                !AssignedPackagePolicy.AllowsAssignment("OTHER/COMPANY", "SALES_ORDER_WRITE") &&
                !AssignedPackagePolicy.AllowsAssignment(null, "SALES_ORDER_WRITE"),
                "assignment scope accepted an unapproved company or value");
            Assert(AssignedPackagePolicy.AllowsReportRead("READ_ONLY") &&
                !AssignedPackagePolicy.AllowsReportRead(null) &&
                !AssignedPackagePolicy.AllowsReportRead("SALES_ORDER_WRITE"),
                "report assignment accepted a missing or wrong value");
            lines[3] = "AssignmentValue=READ_ONLY";
            Assert(!AssignedPackagePolicy.Parse(lines).IsSuccess,
                "package policy accepted a weaker assignment value");
            lines[3] = "AssignmentValue=SALES_ORDER_WRITE";
            lines[4] = "FileSha256:" + AssignedPackagePolicy.PayloadPaths[0] + "=" + new string('0', 63);
            Assert(!AssignedPackagePolicy.Parse(lines).IsSuccess,
                "package policy accepted an invalid executable hash");
            lines[4] = "FileSha256:" + AssignedPackagePolicy.PayloadPaths[0] + "=" + new string('A', 64);
            lines.Add("Extra=true");
            Assert(!AssignedPackagePolicy.Parse(lines).IsSuccess,
                "package policy accepted an extra directive");
        }

        private static void SalesOrderScope()
        {
            Assert(!SalesOrderScopePolicy.CanRead(false, 0, 5),
                "legacy profile read an old order after restart");
            Assert(SalesOrderScopePolicy.CanRead(false, 5, 5),
                "legacy profile could not read its current order");
            Assert(SalesOrderScopePolicy.CanRead(true, 0, 5) &&
                SalesOrderScopePolicy.CanRead(true, 9, 5),
                "explicit all-order reads were not allowed");
            Assert(!SalesOrderScopePolicy.CanRead(true, 0, 0),
                "all-order scope accepted an invalid DocEntry");
            Assert(!SalesOrderScopePolicy.CanWrite(0, 5) &&
                !SalesOrderScopePolicy.CanWrite(9, 5) &&
                SalesOrderScopePolicy.CanWrite(5, 5),
                "read scope widened the current-session write boundary");
        }

        private static void ConfiguredPackagedScope()
        {
            List<string> lines = ValidPackagedProfileLines();
            lines[1] = "ExpectedCompany=TEST_COMPANY";
            lines[2] = "ExpectedItemCode=ITEM-42";
            lines[3] = "ExpectedBuild=10.00.300";
            HostResult<PackagedLiveProfile> result = PackagedLiveProfile.Parse(lines);
            Assert(result.IsSuccess && result.Value.LiveAuthorization.ExpectedCompany == "TEST_COMPANY" &&
                result.Value.LiveAuthorization.ExpectedItemCode == "ITEM-42" &&
                result.Value.LiveAuthorization.ExpectedSdkVersion == "1000300",
                "configured packaged scope was rejected or changed");
        }

        private static void PackagedProfileRejectsMissingApproval()
        {
            List<string> lines = ValidPackagedProfileLines();
            lines[10] = "CompanionLaunchApproved=false";
            Assert(!PackagedLiveProfile.Parse(lines).IsSuccess, "missing companion approval was accepted");
        }

        private static void PackagedProfileRejectsChangedDigest()
        {
            List<string> lines = ValidPackagedProfileLines();
            lines[14] = "HostSha256=" + new string('G', 64);
            Assert(!PackagedLiveProfile.Parse(lines).IsSuccess, "invalid host digest was accepted");
        }

        private static void PackagedProfileRedactsIdentifier()
        {
            HostResult<PackagedLiveProfile> result = PackagedLiveProfile.Parse(ValidPackagedProfileLines());
            Assert(result.IsSuccess, "test profile invalid");
            Assert(result.Value.ToString().IndexOf("test-only-identifier", StringComparison.Ordinal) < 0,
                "identifier appeared in diagnostic string");
        }

        private static void DiagnosticTextSanitization()
        {
            string output = DiagnosticTextSanitizer.Sanitize("line1\r\nline2\u0085", 10);
            Assert(output == "line1??lin", "diagnostic text was not bounded and control-sanitized");
        }

        private static void StaDispatcherInitialization()
        {
            using (var dispatcher = new StaDispatcher("test STA"))
            {
                ApartmentState state = dispatcher.InvokeAsync(() => Thread.CurrentThread.GetApartmentState()).GetAwaiter().GetResult();
                Assert(state == ApartmentState.STA, "dispatcher thread is not STA");
            }
        }

        private static void SerializedExecution()
        {
            using (var dispatcher = new StaDispatcher("serialization STA"))
            {
                int active = 0;
                int maximumActive = 0;
                var order = new List<int>();
                var tasks = new List<Task<int>>();
                for (int index = 0; index < 6; index++)
                {
                    int captured = index;
                    tasks.Add(dispatcher.InvokeAsync(() =>
                    {
                        active++;
                        maximumActive = Math.Max(maximumActive, active);
                        order.Add(captured);
                        Thread.Sleep(5);
                        active--;
                        return captured;
                    }));
                }

                Task.WaitAll(tasks.Cast<Task>().ToArray());
                Assert(maximumActive == 1, "dispatcher executed operations concurrently");
                Assert(order.SequenceEqual(Enumerable.Range(0, 6)), "dispatcher did not preserve queue order");
            }
        }

        private static void OwningThreadEnforcement()
        {
            using (var dispatcher = new StaDispatcher("ownership STA"))
            {
                AssertThrows<InvalidOperationException>(() => dispatcher.AssertAccess());
                bool allowed = dispatcher.InvokeAsync(() =>
                {
                    dispatcher.AssertAccess();
                    return true;
                }).GetAwaiter().GetResult();
                Assert(allowed, "owner access failed");
            }
        }

        private static void DispatcherShutdown()
        {
            var dispatcher = new StaDispatcher("shutdown STA");
            dispatcher.Shutdown();
            AssertThrows<InvalidOperationException>(() => dispatcher.InvokeAsync(() => true));
            dispatcher.Dispose();
        }

        private static void InvalidLifecycleTransition()
        {
            var lifecycle = new HostLifecycle();
            AssertThrows<InvalidOperationException>(() => lifecycle.TransitionTo(HostLifecycleState.Connected));
        }

        private static void SessionInvalidation()
        {
            HostLifecycle lifecycle = ConnectedLifecycle();
            SessionContext session = lifecycle.GetCurrentSession();
            lifecycle.TransitionTo(HostLifecycleState.SessionInvalidated);
            Assert(!lifecycle.IsCurrent(session) && lifecycle.GetCurrentSession() == null, "session remained valid");
        }

        private static void StaleSessionRejection()
        {
            HostLifecycle lifecycle = ConnectedLifecycle();
            SessionContext stale = lifecycle.GetCurrentSession();
            lifecycle.TransitionTo(HostLifecycleState.SessionInvalidated);
            lifecycle.TransitionTo(HostLifecycleState.Connecting);
            lifecycle.TransitionTo(HostLifecycleState.Connected);
            var service = new SapReadService(lifecycle, FakeSapAdapter.Successful());
            HostResult<CompanyInfo> result = service.GetCompanyInfo(stale);
            Assert(!result.IsSuccess && result.Error.Code == HostErrorCode.SessionChanged, "stale session was accepted");
        }

        private static void SimulatedCompanyRetrieval()
        {
            HostLifecycle lifecycle = ConnectedLifecycle();
            var service = new SapReadService(lifecycle, FakeSapAdapter.Successful());
            HostResult<CompanyInfo> result = service.GetCompanyInfo(lifecycle.GetCurrentSession());
            Assert(result.IsSuccess && result.Value.CompanyName == "Fake Company", "company result mismatch");
        }

        private static void ItemLookupSuccess()
        {
            HostLifecycle lifecycle = ConnectedLifecycle();
            var service = new SapReadService(lifecycle, FakeSapAdapter.Successful());
            HostResult<ItemInfo> result = service.GetItem(lifecycle.GetCurrentSession(), "  TEST-001  ");
            Assert(result.IsSuccess && result.Value.ItemCode == "TEST-001" && result.Value.Active, "item result mismatch");
        }

        private static void ItemLookupNotFound()
        {
            HostLifecycle lifecycle = ConnectedLifecycle();
            var service = new SapReadService(lifecycle, FakeSapAdapter.Successful());
            HostResult<ItemInfo> result = service.GetItem(lifecycle.GetCurrentSession(), "MISSING");
            Assert(!result.IsSuccess && result.Error.Code == HostErrorCode.ItemNotFound, "missing item result mismatch");
        }

        private static void InvalidItemCode()
        {
            HostLifecycle lifecycle = ConnectedLifecycle();
            var service = new SapReadService(lifecycle, FakeSapAdapter.Successful());
            Assert(service.GetItem(lifecycle.GetCurrentSession(), "  ").Error.Code == HostErrorCode.InvalidInput, "empty code accepted");
            Assert(service.GetItem(lifecycle.GetCurrentSession(), new string('X', 51)).Error.Code == HostErrorCode.InvalidInput, "long code accepted");
        }

        private static void ItemActiveDateBoundaries()
        {
            DateTime noon = new DateTime(2026, 11, 26, 12, 0, 0);
            bool activeOnInclusiveEndDate = ItemAvailability.IsActive(
                true,
                false,
                new DateTime(2026, 11, 1),
                new DateTime(2026, 11, 26),
                null,
                null,
                noon);
            bool frozenOnInclusiveDate = ItemAvailability.IsActive(
                true,
                true,
                null,
                null,
                new DateTime(2026, 11, 26),
                new DateTime(2026, 11, 26),
                noon);
            Assert(activeOnInclusiveEndDate, "valid-to date was not inclusive for the full date");
            Assert(!frozenOnInclusiveDate, "frozen date window was not applied for the full date");
        }

        private static void FakeSdkFailure()
        {
            HostLifecycle lifecycle = ConnectedLifecycle();
            var service = new SapReadService(lifecycle, FakeSapAdapter.Failing());
            HostResult<ItemInfo> result = service.GetItem(lifecycle.GetCurrentSession(), "TEST-001");
            Assert(!result.IsSuccess && result.Error.Code == HostErrorCode.SdkError, "fake SDK failure was not preserved");
        }

        private static void MenuRegistration()
        {
            var registry = new FakeMenuRegistry();
            using (var manager = new MenuRegistrationManager(registry))
            {
                HostResult<bool> result = manager.EnsureRegistered();
                Assert(result.IsSuccess && result.Value && registry.Exists(MenuRegistrationManager.MenuId) &&
                    registry.Exists(MenuRegistrationManager.PopupMenuId), "menu popup and command were not registered");
                Assert(registry.ParentOf(MenuRegistrationManager.PopupMenuId) == MenuRegistrationManager.ParentMenuId &&
                    registry.ParentOf(MenuRegistrationManager.MenuId) == MenuRegistrationManager.PopupMenuId,
                    "menu hierarchy was not registered");
                Assert(manager.IsAfterActionForOwnedMenu(MenuRegistrationManager.MenuId, false), "after-action was not recognized");
                Assert(!manager.IsAfterActionForOwnedMenu(MenuRegistrationManager.MenuId, true), "before-action was accepted");
            }
            Assert(!registry.Exists(MenuRegistrationManager.MenuId) &&
                !registry.Exists(MenuRegistrationManager.PopupMenuId), "owned menu hierarchy was not removed");
        }

        private static void DuplicateMenuPrevention()
        {
            var registry = new FakeMenuRegistry();
            using (var manager = new MenuRegistrationManager(registry))
            {
                Assert(manager.EnsureRegistered().Value, "initial registration failed");
                HostResult<bool> duplicate = manager.EnsureRegistered();
                Assert(duplicate.IsSuccess && !duplicate.Value && registry.AddCount == 2, "duplicate menu was added");
            }
        }

        private static void MenuOwnershipCollision()
        {
            var registry = new FakeMenuRegistry();
            registry.AddStringMenu(MenuRegistrationManager.ParentMenuId, MenuRegistrationManager.MenuId, "Other Add-on", -1);
            using (var manager = new MenuRegistrationManager(registry))
            {
                HostResult<bool> result = manager.EnsureRegistered();
                Assert(!result.IsSuccess && result.Error.DiagnosticCode == "MENU_ID_COLLISION", "collision was not rejected");
            }

            Assert(registry.Exists(MenuRegistrationManager.MenuId), "unowned collision menu was removed");
        }

        private static void UnownedSameCaptionMenuPreserved()
        {
            var registry = new FakeMenuRegistry();
            registry.AddStringMenu(MenuRegistrationManager.ParentMenuId, MenuRegistrationManager.MenuId,
                MenuRegistrationManager.Caption, -1);
            using (var manager = new MenuRegistrationManager(registry))
                Assert(!manager.EnsureRegistered().IsSuccess, "same-caption collision was accepted");
            Assert(registry.Exists(MenuRegistrationManager.MenuId), "unowned same-caption menu was removed");
        }

        private static void PopupMenuOwnershipCollision()
        {
            var registry = new FakeMenuRegistry();
            registry.AddPopupMenu(MenuRegistrationManager.ParentMenuId,
                MenuRegistrationManager.PopupMenuId, "Other Add-on", -1);
            using (var manager = new MenuRegistrationManager(registry))
                Assert(!manager.EnsureRegistered().IsSuccess, "unowned popup collision was accepted");
            Assert(registry.Exists(MenuRegistrationManager.PopupMenuId) &&
                !registry.Exists(MenuRegistrationManager.MenuId), "unowned popup was modified");
        }

        private static void PopupCleanupPreservesUnrelatedChild()
        {
            var registry = new FakeMenuRegistry();
            using (var manager = new MenuRegistrationManager(registry))
            {
                Assert(manager.EnsureRegistered().IsSuccess, "menu registration failed");
                registry.AddStringMenu(MenuRegistrationManager.PopupMenuId, "OTHER_CHILD", "Other child", -1);
            }
            Assert(!registry.Exists(MenuRegistrationManager.MenuId) &&
                registry.Exists(MenuRegistrationManager.PopupMenuId) &&
                registry.Exists("OTHER_CHILD"), "unrelated child was removed");
        }

        private static void CompanionLaunchAndDuplicate()
        {
            WithFakeRelease((policy, path) =>
            {
                var starter = new FakeProcessStarter();
                using (var launcher = NewLauncher(policy, starter, () => true))
                {
                    launcher.RequestOpen();
                    launcher.RequestOpen();
                    WaitUntil(() => launcher.State == CompanionProcessState.Running);
                    Assert(starter.Count == 1, "duplicate process was started");
                    Assert(starter.Path == path && starter.HostInstance == new string('a', 32) &&
                        starter.Generation == 1, "process identity was not scoped to host");
                    launcher.RequestOpen();
                    Assert(starter.Count == 1, "running process was started again");
                }
            });
        }

        private static void CompanionExitAndRelaunch()
        {
            WithFakeRelease((policy, _) =>
            {
                var starter = new FakeProcessStarter();
                using (var launcher = NewLauncher(policy, starter, () => true))
                {
                    launcher.RequestOpen();
                    WaitUntil(() => launcher.State == CompanionProcessState.Running);
                    starter.Last.Exit();
                    WaitUntil(() => launcher.State == CompanionProcessState.Exited);
                    launcher.RequestOpen();
                    WaitUntil(() => launcher.State == CompanionProcessState.Running && starter.Count == 2);
                }
            });
        }

        private static void CompanionInvalidSession()
        {
            WithFakeRelease((policy, _) =>
            {
                var starter = new FakeProcessStarter();
                using (var launcher = NewLauncher(policy, starter, () => false))
                {
                    launcher.RequestOpen();
                    Assert(starter.Count == 0 && launcher.DiagnosticCode == "COMPANION_SESSION_INVALID",
                        "invalid session launched a process");
                }
            });
        }

        private static void CompanionMissingExecutable()
        {
            string root = Path.Combine(Path.GetTempPath(), "sap-companion-missing-" + Guid.NewGuid().ToString("N"));
            var policy = new CompanionExecutablePolicy(root, new string('0', 64));
            var starter = new FakeProcessStarter();
            using (var launcher = NewLauncher(policy, starter, () => true))
            {
                launcher.RequestOpen();
                WaitUntil(() => launcher.State == CompanionProcessState.Failed);
                Assert(starter.Count == 0, "missing executable was launched");
            }
        }

        private static void CompanionSubstitutedExecutable()
        {
            WithFakeRelease((policy, path) =>
            {
                File.WriteAllText(path, "substituted");
                var starter = new FakeProcessStarter();
                using (var launcher = NewLauncher(policy, starter, () => true))
                {
                    launcher.RequestOpen();
                    WaitUntil(() => launcher.State == CompanionProcessState.Failed);
                    Assert(starter.Count == 0, "untrusted executable was launched");
                }
            });
        }

        private static void StagedCompanionRelativeToHost()
        {
            string root = Path.Combine(Path.GetTempPath(), "sap-staged-host-" + Guid.NewGuid().ToString("N"));
            string path = Path.Combine(root, @"companion\sap-b1-companion.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            try
            {
                File.WriteAllText(path, "staged companion fixture");
                string digest;
                using (var stream = File.OpenRead(path))
                using (var sha = SHA256.Create())
                    digest = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
                var policy = CompanionExecutablePolicy.ForStagedPackage(root, digest);
                Assert(policy.Verify() == path, "staged path did not resolve from the host directory");
                File.WriteAllText(path, "substituted staged companion");
                AssertThrows<InvalidOperationException>(() => policy.Verify());
            }
            finally { Directory.Delete(root, true); }
        }

        private static void CompanionProcessStartFailure()
        {
            WithFakeRelease((policy, _) =>
            {
                var starter = new FakeProcessStarter { Fail = true };
                using (var launcher = NewLauncher(policy, starter, () => true))
                {
                    launcher.RequestOpen();
                    WaitUntil(() => launcher.State == CompanionProcessState.Failed);
                    Assert(launcher.DiagnosticCode == "COMPANION_PROCESS_START_FAILED", "failure was not reported");
                }
            });
        }

        private static void CompanionShutdownRejectsLaunch()
        {
            WithFakeRelease((policy, _) =>
            {
                var starter = new FakeProcessStarter();
                using (var launcher = NewLauncher(policy, starter, () => true))
                {
                    launcher.Invalidate();
                    launcher.RequestOpen();
                    Assert(starter.Count == 0 && launcher.State == CompanionProcessState.ShuttingDown,
                        "shutdown accepted a launch");
                }
            });
        }

        private static CompanionLaunchCoordinator NewLauncher(CompanionExecutablePolicy policy,
            ICompanionProcessStarter starter, Func<bool> current) =>
            new CompanionLaunchCoordinator(policy, starter, current, new string('a', 32), 1);

        private static void WithFakeRelease(Action<CompanionExecutablePolicy, string> test)
        {
            string root = Path.Combine(Path.GetTempPath(), "sap-companion-test-" + Guid.NewGuid().ToString("N"));
            string path = Path.Combine(root, @"apps\desktop\src-tauri\target\release\sap-b1-companion.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            try
            {
                File.WriteAllText(path, "fake release artifact");
                string digest;
                using (var stream = File.OpenRead(path))
                using (var sha = SHA256.Create())
                    digest = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
                test(new CompanionExecutablePolicy(root, digest), path);
            }
            finally { Directory.Delete(root, true); }
        }

        private static void WaitUntil(Func<bool> ready)
        {
            Assert(SpinWait.SpinUntil(ready, TimeSpan.FromSeconds(5)), "asynchronous launch timed out");
        }

        private sealed class FakeProcessStarter : ICompanionProcessStarter
        {
            public int Count { get; private set; }
            public string Path { get; private set; }
            public string HostInstance { get; private set; }
            public long Generation { get; private set; }
            public bool Fail { get; set; }
            public FakeProcess Last { get; private set; }
            public ICompanionProcess Start(string executable, string hostInstance, long sessionGeneration)
            {
                if (Fail) throw new InvalidOperationException("fake start failure");
                Count++;
                Path = executable;
                HostInstance = hostInstance;
                Generation = sessionGeneration;
                return Last = new FakeProcess();
            }
        }

        private sealed class FakeProcess : ICompanionProcess
        {
            public bool HasExited { get; private set; }
            public event EventHandler Exited;
            public void Exit() { HasExited = true; Exited?.Invoke(this, EventArgs.Empty); }
            public void Dispose() { }
        }

        private static void EventSubscriptionCleanup()
        {
            int subscriptions = 2;
            var bag = new SubscriptionBag();
            bag.Add(() => subscriptions--);
            bag.Add(() => subscriptions--);
            bag.Dispose();
            bag.Dispose();
            Assert(subscriptions == 0, "subscriptions were not cleaned exactly once");

            bool secondCleanupRan = false;
            var failingBag = new SubscriptionBag();
            failingBag.Add(() => secondCleanupRan = true);
            failingBag.Add(() => throw new InvalidOperationException("simulated unsubscribe failure"));
            AssertThrows<InvalidOperationException>(() => failingBag.Dispose());
            Assert(secondCleanupRan, "cleanup stopped after the first unsubscribe failure");
        }

        private static void StructuredErrorMapping()
        {
            var error = new HostError(HostErrorCode.AccessDenied, "Access denied.", "FAKE_ACCESS_DENIED");
            HostResult<ItemInfo> result = HostResult<ItemInfo>.Failure(error);
            Assert(!result.IsSuccess && result.Error.Code == HostErrorCode.AccessDenied && result.Error.DiagnosticCode == "FAKE_ACCESS_DENIED", "structured error changed");
        }

        private static void ComOwnershipCleanupPolicy()
        {
            Assert(!ComOwnershipPolicy.MayDisconnectCompany(ComReferenceOwnership.BorrowedCompanyNeverDisconnect), "borrowed company may be disconnected");
            Assert(ComOwnershipPolicy.MustReleaseRcw(ComReferenceOwnership.HostCreatedReleaseRcw), "owned RCW release was not required");
            Assert(ComOwnershipPolicy.MustReleaseRcw(ComReferenceOwnership.BorrowedReleaseRcwOnly), "borrowed RCW release was not required");
        }

        private static void NoSapActivation()
        {
            bool loaded = AppDomain.CurrentDomain.GetAssemblies()
                .Any(assembly => string.Equals(assembly.GetName().Name, "SAPBusinessOneSDK", StringComparison.Ordinal));
            Assert(!loaded, "SAPBusinessOneSDK was loaded by isolated tests");
            Assert(FakeSapAdapter.ActivationCount == 0, "a fake activation path was called");
        }

        private static void IpcOperationAllowlist()
        {
            Assert(IpcProtocol.Operations.Length == 16, "unexpected operation count");
            Assert(IpcProtocol.Operations.Contains("list_items"), "item listing operation missing");
            Assert(IpcProtocol.Operations.Contains("compile_report_query"), "report compilation operation missing");
            Assert(IpcProtocol.Operations.Contains("execute_report_query"), "bounded report execution missing");
            Assert(IpcProtocol.Operations.Contains("get_item_by_code"), "item operation missing");
            Assert(IpcProtocol.Operations.Contains("cancel_sales_order"), "sales order cancellation missing");
            Assert(!IpcProtocol.Operations.Any(value => value.Contains("do_query") ||
                value.Contains("raw_sql")), "raw SQL operation exposed");
        }

        private static void IpcAuthenticationProof()
        {
            byte[] secret = IpcAuthentication.CreateSecret();
            string proof = IpcAuthentication.Proof(secret, "bounded-purpose");
            Assert(IpcAuthentication.VerifyProof(secret, "bounded-purpose", proof), "valid proof rejected");
            Assert(!IpcAuthentication.VerifyProof(secret, "different-purpose", proof), "replayed proof accepted for another purpose");
            Assert(!IpcAuthentication.VerifyProof(secret, "bounded-purpose", "invalid"), "invalid proof accepted");
            Array.Clear(secret, 0, secret.Length);
        }

        private static void IpcUnknownFieldRejection()
        {
            const string json = "{\"protocolVersion\":\"1.0\",\"requestId\":\"r\",\"operation\":\"handshake\",\"hostInstance\":\"h\",\"sessionGeneration\":1,\"payload\":{},\"unexpected\":true}";
            AssertThrows<InvalidDataException>(() => StrictJson.ParseRequest(json, true));
        }

        private static void IpcMissingFieldRejection()
        {
            AssertThrows<InvalidDataException>(() => StrictJson.ParseRequest("{\"protocolVersion\":\"1.0\"}", true));
        }

        private static void IpcNonIntegerGenerationRejection()
        {
            const string prefix = "{\"protocolVersion\":\"1.0\",\"requestId\":\"r\",\"operation\":\"handshake\",\"hostInstance\":\"h\",\"sessionGeneration\":";
            const string suffix = ",\"payload\":{}}";
            AssertThrows<InvalidDataException>(() => StrictJson.ParseRequest(prefix + "\"1\"" + suffix, true));
            AssertThrows<InvalidDataException>(() => StrictJson.ParseRequest(prefix + "true" + suffix, true));
            AssertThrows<InvalidDataException>(() => StrictJson.ParseRequest(prefix + "1.5" + suffix, true));
        }

        private static void IpcOversizedFrameRejection()
        {
            byte[] header = BitConverter.GetBytes(IpcProtocol.MaximumFrameBytes + 1);
            using (var stream = new MemoryStream(header))
            {
                AssertThrows<InvalidDataException>(() => FrameCodec.ReadFrame(stream, 1000));
            }
        }

        private static void IpcInvalidUtf8Rejection()
        {
            byte[] header = BitConverter.GetBytes(2);
            using (var stream = new MemoryStream(header.Concat(new byte[] { 0xff, 0xff }).ToArray()))
            {
                AssertThrows<DecoderFallbackException>(() => FrameCodec.ReadFrame(stream, 1000));
            }
        }

        private static void IpcPartialFrameHandling()
        {
            using (var stream = new MemoryStream())
            {
                FrameCodec.WriteFrame(stream, "{\"ok\":true}");
                stream.Position = 0;
                Assert(FrameCodec.ReadFrame(stream, 1000) == "{\"ok\":true}", "frame round trip changed");
            }
        }

        private static void FakeIpcCompanyAndItem()
        {
            var backend = new FakeIpcBackend();
            Assert(backend.GetCompanyInfo().Value.DatabaseName == "PHASE3A_FAKE_DB", "fake company changed");
            Assert(backend.GetItem("ITEM-001").Value.ItemCode == "ITEM-001", "approved fake item failed");
        }

        private static void FakeIpcUnauthorizedItem()
        {
            HostResult<ItemInfo> result = new FakeIpcBackend().GetItem("OTHER");
            Assert(!result.IsSuccess && result.Error.Code == HostErrorCode.AccessDenied, "unauthorized item was accepted");
        }

        private static void FakeIpcItemLifecycle()
        {
            var backend = new FakeIpcBackend();
            var first = new ItemDraft("TEST-001", "First name", 10, -1, true, true, false);
            Assert(backend.CreateItem(first).IsSuccess, "fake item create failed");
            Assert(backend.GetItem("TEST-001").Value.ItemName == "First name", "created item could not be read");
            var updated = new ItemDraft("TEST-001", "Updated name", 10, -1, true, true, false);
            Assert(backend.UpdateItem(updated).IsSuccess, "fake item update failed");
            Assert(backend.GetItem("TEST-001").Value.ItemName == "Updated name", "item update was not visible");
            Assert(backend.RemoveItem("TEST-001").IsSuccess, "fake item removal failed");
            Assert(!backend.GetItem("TEST-001").IsSuccess, "removed item remained visible");
        }

        private static void FakeIpcSalesOrderLifecycle()
        {
            var backend = new FakeIpcBackend();
            var lines = new[] { new SalesOrderLineDraft("TEST-001", 2.5) };
            int entry = backend.CreateSalesOrder(new SalesOrderDraft("C001", new DateTime(2027, 1, 15), lines)).Value;
            Assert(entry > 0, "fake order create failed");
            Assert(backend.GetSalesOrder(entry).Value.Lines[0].Quantity == 2.5, "created order line changed");
            Assert(backend.UpdateSalesOrderDueDate(entry, new DateTime(2027, 1, 20)).IsSuccess,
                "fake order update failed");
            Assert(backend.GetSalesOrder(entry).Value.DueDate == new DateTime(2027, 1, 20),
                "order due date did not update");
            Assert(backend.CancelSalesOrder(entry).IsSuccess, "fake order cancel failed");
            Assert(backend.GetSalesOrder(entry).Value.Status == "Cancelled", "order cancellation was not visible");
        }

        private static void ItemCatalogFilterSortAndPage()
        {
            var catalog = new List<ItemCatalogEntry>();
            for (int index = 0; index < 33; index++)
                catalog.Add(new ItemCatalogEntry("IT" + index.ToString("D2"),
                    index % 2 == 0 ? "Bolt " + index : "Nut " + index));
            HostResult<ItemCatalogSelection> first = ItemCatalog.Select(
                catalog, "bolt", "all", "code", false, 1, 15);
            Assert(first.IsSuccess && first.Value.Total == 17 && first.Value.Items.Count == 15,
                "catalog filtering or first page changed");
            HostResult<ItemCatalogSelection> last = ItemCatalog.Select(
                catalog, "bolt", "all", "code", true, 2, 15);
            Assert(last.IsSuccess && last.Value.Total == 17 && last.Value.Items.Count == 2 &&
                last.Value.Items[0].ItemCode == "IT02", "catalog descending page changed");
            HostResult<ItemCatalogSelection> codeOnly = ItemCatalog.Select(
                catalog, "bolt", "code", "code", false, 1, 15);
            Assert(codeOnly.IsSuccess && codeOnly.Value.Total == 0,
                "code-only filter matched an item name");
            Assert(!ItemCatalog.Select(catalog, "", "all", "price", false, 1, 15).IsSuccess,
                "unsupported sort field accepted");
        }

        private static ReportQueryDefinition ItemQuery(
            IReadOnlyList<string> columns = null, IReadOnlyList<ReportQueryFilter> filters = null,
            string sortBy = "itemCode", IReadOnlyList<string> groups = null,
            bool count = false, bool onHandSum = false, IReadOnlyList<string> joins = null) =>
            new ReportQueryDefinition("items", columns ?? new[] { "itemCode", "itemName" },
                filters ?? new ReportQueryFilter[0], sortBy, false,
                groups ?? new string[0], count, onHandSum, joins);

        private static void ReportQueryProjection()
        {
            HostResult<CompiledReportQuery> result = ReportQueryCompiler.Compile(ItemQuery(
                new[] { "itemCode", "groupName", "inventoryUom" },
                new[] { new ReportQueryFilter("salesItem", "eq", "yes") }, joins: new[] { "itemGroup" }));
            Assert(result.IsSuccess, "approved item query rejected");
            Assert(result.Value.Sql.StartsWith("SELECT TOP 501 ", StringComparison.Ordinal),
                "row cap was not compiled into SQL");
            Assert(result.Value.Sql.Contains("LEFT JOIN [OITB] T1 ON T1.[ItmsGrpCod] = T0.[ItmsGrpCod]"),
                "approved item group join was not fixed by the compiler");
            Assert(result.Value.Sql.Contains("T0.[SellItem] = 'Y'"), "typed yes/no filter missing");
            Assert(result.Value.ResultFields.SequenceEqual(new[] { "itemCode", "groupName", "inventoryUom" }),
                "result fields differ from projection");
        }

        private static void ReportQueryGrouping()
        {
            HostResult<CompiledReportQuery> result = ReportQueryCompiler.Compile(ItemQuery(
                new[] { "groupName" }, null, "onHandTotal", new[] { "groupName" }, true, true,
                new[] { "itemGroup" }));
            Assert(result.IsSuccess && result.Value.Sql.Contains("GROUP BY T1.[ItmsGrpNam]"),
                "approved grouping was not generated");
            Assert(result.Value.Sql.Contains("COUNT_BIG(*) AS [rowCount]") &&
                result.Value.Sql.Contains("SUM(T0.[OnHand]) AS [onHandTotal]"),
                "approved totals were not generated");
            Assert(!ReportQueryCompiler.Compile(ItemQuery(
                new[] { "itemName" }, null, "itemName", new[] { "groupName" }, true)).IsSuccess,
                "non-grouped field was accepted with an aggregate");
            Assert(!ReportQueryCompiler.Compile(ItemQuery(new[] { "groupName" }, sortBy: "groupName")).IsSuccess,
                "group-name projection without approved join was accepted");
            Assert(!ReportQueryCompiler.Compile(ItemQuery(joins: new[] { "itemGroup" })).IsSuccess,
                "unnecessary join was accepted");
        }

        private static void ReportQueryRejectsStructure()
        {
            Assert(!ReportQueryCompiler.Compile(new ReportQueryDefinition("ORDR", new[] { "itemCode" },
                new ReportQueryFilter[0], "itemCode", false, new string[0], false, false)).IsSuccess,
                "unknown source was accepted");
            foreach (string value in new[] { "T0.ItemCode", "itemCode; DELETE FROM OITM", "rowCount" })
                Assert(!ReportQueryCompiler.Compile(ItemQuery(new[] { value })).IsSuccess,
                    "unregistered projection accepted");
            Assert(!ReportQueryCompiler.Compile(ItemQuery(filters: new[] {
                new ReportQueryFilter("itemCode) OR 1=1 --", "eq", "A") })).IsSuccess,
                "unregistered filter accepted");
            Assert(!ReportQueryCompiler.Compile(ItemQuery(sortBy: "itemCode DESC; DELETE FROM OITM")).IsSuccess,
                "unregistered sort expression accepted");
            Assert(!ReportQueryCompiler.Compile(ItemQuery(filters: new[] {
                new ReportQueryFilter("itemName", "like", "%") })).IsSuccess,
                "unsupported operator accepted");
        }

        private static void ReportQueryTypedValues()
        {
            HostResult<CompiledReportQuery> result = ReportQueryCompiler.Compile(ItemQuery(
                filters: new[] { new ReportQueryFilter("itemName", "eq", "O'Brien -- ;") }));
            Assert(result.IsSuccess && result.Value.Sql.Contains("N'O''Brien -- ;'"),
                "text value did not remain inside a single escaped SQL literal");
            Assert(!ReportQueryCompiler.Compile(ItemQuery(filters: new[] {
                new ReportQueryFilter("itemName", "eq", "line\nfeed") })).IsSuccess,
                "control character accepted");
            Assert(!ReportQueryCompiler.Compile(ItemQuery(filters: new[] {
                new ReportQueryFilter("itemName", "eq", "\ud800") })).IsSuccess,
                "unpaired surrogate accepted");
            Assert(!ReportQueryCompiler.Compile(ItemQuery(filters: new[] {
                new ReportQueryFilter("onHand", "gte", "1;DELETE") })).IsSuccess,
                "untyped number accepted");
            Assert(!ReportQueryCompiler.Compile(ItemQuery(filters: new[] {
                new ReportQueryFilter("groupCode", "eq", "1.5") })).IsSuccess,
                "fractional group code accepted");
        }

        private static void ReportQueryPageLimits()
        {
            CompiledReportQuery compiled = ReportQueryCompiler.Compile(ItemQuery(
                new[] { "itemCode" })).Value;
            string[][] rows = Enumerable.Range(0, 31).Select(index =>
                new[] { "IT" + index.ToString("D3") }).ToArray();
            HostResult<ReportQueryPage> second = ReportQueryLimits.SelectPage(
                compiled, rows, 2, 15, 100);
            Assert(second.IsSuccess && second.Value.Total == 31 &&
                second.Value.Rows.Count == 15 && second.Value.Rows[0][0] == "IT015",
                "report page selection changed");
            Assert(!ReportQueryLimits.SelectPage(compiled, rows, 4, 15, 100).IsSuccess,
                "out-of-range page was accepted");
            Assert(ReportQueryLimits.SelectPage(compiled, rows, 1, 15, 5001)
                .Error.Code == HostErrorCode.Timeout, "soft time limit was not enforced");
            string[][] overflow = Enumerable.Range(0, 501).Select(index =>
                new[] { index.ToString() }).ToArray();
            Assert(ReportQueryLimits.SelectPage(compiled, overflow, 1, 15, 1)
                .Error.Code == HostErrorCode.ResultTooLarge, "row limit was not enforced");
            Assert(ReportQueryLimits.SelectPage(compiled,
                new[] { new[] { new string('A', 513) } }, 1, 15, 1)
                .Error.Code == HostErrorCode.ResultTooLarge, "cell limit was not enforced");
        }

        private static void StrictCrudPayloadFields()
        {
            var payload = new Dictionary<string, object> { { "docEntry", 12 }, { "unexpected", true } };
            AssertThrows<InvalidDataException>(() => StrictJson.RequirePayloadFields(payload, "docEntry"));
            Assert(StrictJson.PayloadInt32(new Dictionary<string, object> { { "docEntry", 12 } }, "docEntry") == 12,
                "integer payload changed");
            AssertThrows<InvalidDataException>(() => StrictJson.PayloadInt32(
                new Dictionary<string, object> { { "docEntry", 12.5 } }, "docEntry"));
            var order = new Dictionary<string, object>
            {
                { "cardCode", "C001" }, { "dueDate", "2027-01-15" }, { "lines", new object[] { } },
                { "externalReference", "WH01-42" }
            };
            StrictJson.RequirePayloadFieldsWithOptional(order,
                new[] { "cardCode", "dueDate", "lines" }, "externalReference");
            Assert(StrictJson.PayloadOptionalString(order, "externalReference", 100) == "WH01-42",
                "external reference was lost");
            order.Add("unexpected", true);
            AssertThrows<InvalidDataException>(() => StrictJson.RequirePayloadFieldsWithOptional(order,
                new[] { "cardCode", "dueDate", "lines" }, "externalReference"));
        }

        private static void FakeIpcSessionInvalidation()
        {
            var backend = new FakeIpcBackend();
            string session = backend.SessionId;
            long generation = backend.SessionGeneration;
            backend.Invalidate();
            Assert(!backend.IsSessionCurrent(session, generation), "stale IPC session remained current");
        }

        private static void FakeIpcSerializedOperationEvidence()
        {
            var backend = new FakeIpcBackend(10);
            Task.WaitAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => backend.GetCompanyInfo())).ToArray());
            Assert(backend.MaximumConcurrentOperations > 1, "concurrency test did not exercise the backend");
        }

        private static void IpcBootstrapProtectedCleanup()
        {
            string path;
            using (BootstrapStore store = BootstrapStore.Write(new BootstrapDescriptor
            {
                ProtocolVersion = IpcProtocol.Version,
                PipeName = "SapB1AT.Test." + Guid.NewGuid().ToString("N"),
                HostInstance = Guid.NewGuid().ToString("N"),
                RuntimeMode = "PHASE3A_FAKE",
                SessionGeneration = 1,
                Secret = Convert.ToBase64String(IpcAuthentication.CreateSecret()),
                ExpiresAtEpochMs = DateTimeOffset.UtcNow.AddMinutes(1).ToUnixTimeMilliseconds()
            }))
            {
                path = store.Path;
                Assert(File.Exists(path), "bootstrap was not created");
                Assert(BootstrapStore.GetFileSddl(path).IndexOf("WD", StringComparison.Ordinal) < 0, "bootstrap grants Everyone access");
            }
            Assert(!File.Exists(path), "bootstrap was not removed on cleanup");
        }

        private static void IpcBootstrapProtectedRenewal()
        {
            using (BootstrapStore store = BootstrapStore.Write(new BootstrapDescriptor
            {
                ProtocolVersion = IpcProtocol.Version,
                PipeName = "SapB1AT.Test." + Guid.NewGuid().ToString("N"),
                HostInstance = Guid.NewGuid().ToString("N"),
                RuntimeMode = "PHASE3A_FAKE",
                SessionGeneration = 1,
                Secret = Convert.ToBase64String(IpcAuthentication.CreateSecret()),
                ExpiresAtEpochMs = DateTimeOffset.UtcNow.AddSeconds(1).ToUnixTimeMilliseconds()
            }))
            {
                string previous = File.ReadAllText(store.Path);
                store.RefreshExpiry();
                string refreshed = File.ReadAllText(store.Path);
                Assert(!string.Equals(previous, refreshed, StringComparison.Ordinal), "bootstrap expiry was not renewed");
                Assert(BootstrapStore.GetFileSddl(store.Path).IndexOf("WD", StringComparison.Ordinal) < 0,
                    "renewal broadened bootstrap ACL");
            }
        }

        private static void NamedPipeInvalidProofRejection()
        {
            using (var server = new SecureNamedPipeServer(new FakeIpcBackend()))
            {
                server.Start();
                using (var client = new NamedPipeClientStream(
                    ".", server.PipeName, PipeDirection.InOut,
                    PipeOptions.None, TokenImpersonationLevel.Impersonation))
                {
                    client.Connect(2000);
                    string request = "{\"protocolVersion\":\"1.0\",\"requestId\":\"proof-test\",\"operation\":\"handshake\",\"hostInstance\":\"" +
                        server.HostInstance +
                        "\",\"sessionGeneration\":1,\"payload\":{\"clientNonce\":\"AAAAAAAAAAAAAAAAAAAAAA==\",\"proof\":\"invalid\"}}";
                    FrameCodec.WriteFrame(client, request);
                    string response = FrameCodec.ReadFrame(client, 2000);
                    Assert(response.Contains("\"requestId\":\"proof-test\""), "proof rejection lost correlation");
                    Assert(response.Contains("\"code\":\"ACCESS_DENIED\""), "invalid proof was accepted");
                }
                Assert(File.Exists(server.BootstrapPath), "active bootstrap was not protected");
            }
        }

        private static void NamedPipeAclIsolation()
        {
            PipeSecurity security;
            using (var pipe = new NamedPipeServerStream(
                "SapB1AT.Phase3.AclTest." + Guid.NewGuid().ToString("N"),
                PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.None,
                4096, 4096, PipeSecurityFactory.CreateCurrentUserOnly()))
            {
                security = pipe.GetAccessControl();
            }
            string user = PipeSecurityFactory.CurrentUserSid();
            Assert(security.AreAccessRulesProtected, "pipe DACL inherits broader access");
            var rules = security.GetAccessRules(true, false, typeof(SecurityIdentifier))
                .Cast<PipeAccessRule>().ToArray();
            Assert(rules.Any(rule => rule.IdentityReference.Value == user &&
                rule.AccessControlType == AccessControlType.Allow), "current user lacks pipe access");
            Assert(rules.Any(rule => rule.IdentityReference.Value == new SecurityIdentifier(WellKnownSidType.NetworkSid, null).Value &&
                rule.AccessControlType == AccessControlType.Deny), "network clients are not denied");
            Assert(rules.Any(rule => rule.IdentityReference.Value == new SecurityIdentifier(WellKnownSidType.AnonymousSid, null).Value &&
                rule.AccessControlType == AccessControlType.Deny), "anonymous clients are not denied");
            Assert(!rules.Any(rule => rule.IdentityReference.Value == new SecurityIdentifier(WellKnownSidType.WorldSid, null).Value &&
                rule.AccessControlType == AccessControlType.Allow), "Everyone has pipe access");
        }

        private static HostLifecycle ConnectedLifecycle()
        {
            var lifecycle = new HostLifecycle();
            lifecycle.TransitionTo(HostLifecycleState.Starting);
            lifecycle.TransitionTo(HostLifecycleState.Connecting);
            lifecycle.TransitionTo(HostLifecycleState.Connected);
            return lifecycle;
        }

        private static List<string> ValidAuthorizationLines(bool menuApproved)
        {
            return new List<string>
            {
                "Mode=PHASE2B_LIVE_TEST",
                "ExpectedCompany=TEST_COMPANY",
                "ExpectedItemCode=ITEM-001",
                "ExpectedBuild=10.00.100",
                "LiveAttachmentApproved=true",
                "SapUserPermissionsConfirmed=true",
                "SapLicensingConfirmed=true",
                "StartupProcedureConfirmed=true",
                "ItemReadApproved=true",
                "TemporaryMenuApproved=" + (menuApproved ? "true" : "false")
            };
        }

        private static List<string> ValidPackagedProfileLines()
        {
            return new List<string>
            {
                "Mode=PHASE4B_PACKAGED_LIVE",
                "ExpectedCompany=TEST_COMPANY",
                "ExpectedItemCode=ITEM-001",
                "ExpectedBuild=10.00.100",
                "LiveAttachmentApproved=true",
                "SapUserPermissionsConfirmed=true",
                "SapLicensingConfirmed=true",
                "StartupProcedureConfirmed=true",
                "ItemReadApproved=true",
                "TemporaryMenuApproved=true",
                "CompanionLaunchApproved=true",
                "LocalAuthenticatedIpcApproved=true",
                "ReadOnlyItemApproved=true",
                "TemporaryMenuRemovalApproved=true",
                "HostSha256=" + new string('A', 64),
                "CompanionSha256=" + new string('B', 64),
                "AddonIdentifier=test-only-identifier"
            };
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }

        private static void AssertThrows<TException>(Action action) where TException : Exception
        {
            try
            {
                action();
            }
            catch (TException)
            {
                return;
            }

            throw new InvalidOperationException("Expected " + typeof(TException).Name + ".");
        }

        private sealed class FakeSapAdapter : ISapReadAdapter
        {
            private readonly bool fail;

            private FakeSapAdapter(bool fail)
            {
                this.fail = fail;
            }

            public static int ActivationCount => 0;

            public static FakeSapAdapter Successful() => new FakeSapAdapter(false);

            public static FakeSapAdapter Failing() => new FakeSapAdapter(true);

            public HostResult<CompanyInfo> GetCompanyInfo()
            {
                if (fail)
                {
                    return HostResult<CompanyInfo>.Failure(SdkFailure());
                }

                return HostResult<CompanyInfo>.Success(new CompanyInfo("Fake Company", "FAKE_DB", "fake"));
            }

            public HostResult<ItemInfo> GetItem(string itemCode)
            {
                if (fail)
                {
                    return HostResult<ItemInfo>.Failure(SdkFailure());
                }

                if (!string.Equals(itemCode, "TEST-001", StringComparison.Ordinal))
                {
                    return HostResult<ItemInfo>.Failure(new HostError(HostErrorCode.ItemNotFound, "The item was not found.", "FAKE_NOT_FOUND"));
                }

                return HostResult<ItemInfo>.Success(new ItemInfo(
                    itemCode,
                    "Fake Item",
                    "100",
                    true,
                    true,
                    true,
                    true,
                    false,
                    null,
                    null,
                    null,
                    null,
                    true,
                    "EA"));
            }

            public HostResult<ItemCatalogPage> ListItems(string query, string filterBy, string sortBy,
                bool descending, int page, int pageSize, bool refresh)
            {
                if (fail) return HostResult<ItemCatalogPage>.Failure(SdkFailure());
                HostResult<ItemCatalogSelection> selected = ItemCatalog.Select(
                    new[] { new ItemCatalogEntry("TEST-001", "Fake Item") },
                    query, filterBy, sortBy, descending, page, pageSize);
                if (!selected.IsSuccess) return HostResult<ItemCatalogPage>.Failure(selected.Error);
                var rows = selected.Value.Items.Count == 0
                    ? new ItemInfo[0]
                    : new[] { GetItem("TEST-001").Value };
                return HostResult<ItemCatalogPage>.Success(new ItemCatalogPage(
                    rows, selected.Value.Total, page, pageSize));
            }

            private static HostError SdkFailure() =>
                new HostError(HostErrorCode.SdkError, "The SAP SDK operation failed.", "FAKE_SDK_FAILURE");
        }

        private sealed class FakeMenuRegistry : IMenuRegistry
        {
            private readonly Dictionary<string, string> menus = new Dictionary<string, string>(StringComparer.Ordinal);
            private readonly Dictionary<string, string> parents = new Dictionary<string, string>(StringComparer.Ordinal);

            public int AddCount { get; private set; }

            public bool Exists(string menuId) => menus.ContainsKey(menuId);

            public string GetCaption(string menuId) => menus[menuId];

            public string ParentOf(string menuId) => parents[menuId];

            public bool HasChildren(string menuId) => parents.Values.Any(parent => parent == menuId);

            public void AddPopupMenu(string parentMenuId, string menuId, string caption, int position) =>
                AddMenu(parentMenuId, menuId, caption);

            public void AddStringMenu(string parentMenuId, string menuId, string caption, int position)
                => AddMenu(parentMenuId, menuId, caption);

            private void AddMenu(string parentMenuId, string menuId, string caption)
            {
                if (menus.ContainsKey(menuId))
                {
                    throw new InvalidOperationException("Duplicate menu.");
                }

                menus.Add(menuId, caption);
                parents.Add(menuId, parentMenuId);
                AddCount++;
            }

            public void Remove(string menuId)
            {
                menus.Remove(menuId);
                parents.Remove(menuId);
            }
        }
    }
}
