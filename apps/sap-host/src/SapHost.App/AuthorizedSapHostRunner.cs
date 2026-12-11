using System;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using SapHost.Core;
using SapHost.Sdk;
using SapHost.Ipc;

namespace SapHost.App
{
    internal static class AuthorizedSapHostRunner
    {
        public static int Run(
            StartupRequest request,
            LiveTestAuthorization authorization,
            string addonIdentifier,
            Phase4LaunchAuthorization phase4,
            bool enforcePackagedBuild = false,
            PackagedLiveProfile packagedProfile = null,
            AssignedPackagePolicy assignedPolicy = null)
        {
            bool runtimeCompanyScope = assignedPolicy != null ||
                packagedProfile?.RuntimeCompanyScope == true;
            if (authorization == null ||
                (string.IsNullOrWhiteSpace(addonIdentifier) && !runtimeCompanyScope))
            {
                return (int)HostExitCode.UnauthorizedLiveStartup;
            }

            var lifecycle = new HostLifecycle();
            using (var sessionEnded = new ManualResetEventSlim(false))
            using (var dispatcher = new StaDispatcher("SAP Business One SDK STA"))
            {
                SapSdkSession session = null;
                SecureNamedPipeServer ipcServer = null;
                CompanionLaunchCoordinator launchCoordinator = null;
                var menuSink = new MenuLaunchSink();
                ConsoleCancelEventHandler cancelHandler = (sender, eventArgs) =>
                {
                    eventArgs.Cancel = true;
                    sessionEnded.Set();
                };
                if (!enforcePackagedBuild) Console.CancelKeyPress += cancelHandler;
                try
                {
                    session = dispatcher.InvokeAsync(() => new SapSdkSession(
                        dispatcher,
                        lifecycle,
                        phase4 == null ? (ICompanionLauncher)new LiveTestMenuObserver() : menuSink,
                        () => sessionEnded.Set(),
                        addonIdentifier,
                        authorization.ExpectedCompany,
                        packagedProfile?.RuntimeAllowedCompanies,
                        assignedPolicy != null || (packagedProfile?.OmitUiIdentifier ?? false),
                        assignedPolicy != null)).GetAwaiter().GetResult();

                    var timer = Stopwatch.StartNew();
                    HostResult<UiConnectionInfo> uiConnection = dispatcher.InvokeAsync(() =>
                        session.ConnectUi(request.SapConnectionArgument, authorization.ExpectedCompany))
                        .GetAwaiter().GetResult();
                    timer.Stop();
                    if (!uiConnection.IsSuccess)
                    {
                        return ReportFailure("UI API attachment", uiConnection.Error);
                    }

                    Console.WriteLine(
                        "UI API attachment: PASS; company database={0}; durationMs={1}",
                        uiConnection.Value.DatabaseName,
                        timer.ElapsedMilliseconds.ToString(CultureInfo.InvariantCulture));

                    string boundCompany = uiConnection.Value.DatabaseName;

                    timer.Restart();
                    HostResult<SessionContext> diConnection = dispatcher.InvokeAsync(() =>
                        session.ConnectDi(boundCompany)).GetAwaiter().GetResult();
                    timer.Stop();
                    if (!diConnection.IsSuccess)
                    {
                        return ReportFailure("DI API attachment", diConnection.Error);
                    }

                    SessionContext context = diConnection.Value;
                    Console.WriteLine(
                        "DI API attachment: PASS; sessionGeneration={0}; durationMs={1}",
                        context.Generation.ToString(CultureInfo.InvariantCulture),
                        timer.ElapsedMilliseconds.ToString(CultureInfo.InvariantCulture));

                    var readService = new SapReadService(lifecycle, session);
                    HostResult<CompanyInfo> company = dispatcher.InvokeAsync(() =>
                        readService.GetCompanyInfo(context)).GetAwaiter().GetResult();
                    if (!company.IsSuccess ||
                        !string.Equals(company.Value.DatabaseName, boundCompany, StringComparison.Ordinal))
                    {
                        return ReportFailure(
                            "Company verification",
                            company.Error ?? new HostError(
                                HostErrorCode.CompanyNotAuthorized,
                                "The current SAP company is not authorized for this live test.",
                                "COMPANY_NOT_AUTHORIZED"));
                    }

                    if (enforcePackagedBuild &&
                        !string.Equals(company.Value.SapVersion,
                            authorization.ExpectedSdkVersion, StringComparison.Ordinal))
                    {
                        Console.Error.WriteLine("Company verification: FAIL (SAP_BUILD_NOT_AUTHORIZED).");
                        return (int)HostExitCode.CompanyNotAuthorized;
                    }

                    Console.WriteLine(
                        "Company verification: PASS; database={0}; sdkVersion={1}",
                        company.Value.DatabaseName,
                        company.Value.SapVersion);

                    if (!InvalidInputChecksPass(dispatcher, readService, context))
                    {
                        Console.Error.WriteLine("Pre-COM input validation: FAIL (LIVE_INPUT_VALIDATION_FAILED).");
                        return (int)HostExitCode.LiveTestFailed;
                    }

                    if (runtimeCompanyScope)
                    {
                        Console.WriteLine("Read-only item startup lookup: NOT RUN (runtime company selection).");
                    }
                    else
                    {
                        timer.Restart();
                        HostResult<ItemInfo> item = dispatcher.InvokeAsync(() =>
                            readService.GetItem(context, authorization.ExpectedItemCode)).GetAwaiter().GetResult();
                        HostResult<ItemInfo> repeatedItem = dispatcher.InvokeAsync(() =>
                            readService.GetItem(context, authorization.ExpectedItemCode)).GetAwaiter().GetResult();
                        timer.Stop();
                        if (!item.IsSuccess || !repeatedItem.IsSuccess)
                        {
                            return ReportFailure("Read-only item lookup", item.Error ?? repeatedItem.Error);
                        }

                        PrintItem(item.Value, timer.ElapsedMilliseconds);
                    }

                    if (packagedProfile?.SalesOrderTestAuthorized == true)
                    {
                        HostResult<ItemInfo> orderItem = dispatcher.InvokeAsync(() =>
                            readService.GetItem(context, packagedProfile.SalesOrderItemCode))
                            .GetAwaiter().GetResult();
                        if (!orderItem.IsSuccess || !orderItem.Value.SalesItem ||
                            !orderItem.Value.Active || orderItem.Value.Frozen)
                        {
                            Console.Error.WriteLine("Sales-order item verification: FAIL (ORDER_ITEM_NOT_ELIGIBLE).");
                            return (int)HostExitCode.LiveTestFailed;
                        }
                        Console.WriteLine("Sales-order item verification: PASS; itemCode=" +
                            packagedProfile.SalesOrderItemCode + "; salesItem=True.");
                        HostResult<bool> customer = dispatcher.InvokeAsync(() =>
                            session.IsEligibleSalesCustomer(packagedProfile.SalesOrderCustomerCode))
                            .GetAwaiter().GetResult();
                        if (!customer.IsSuccess || !customer.Value)
                        {
                            Console.Error.WriteLine("Sales-order customer verification: FAIL (ORDER_CUSTOMER_NOT_ELIGIBLE).");
                            return (int)HostExitCode.LiveTestFailed;
                        }
                        Console.WriteLine("Sales-order customer verification: PASS; customerCode=" +
                            packagedProfile.SalesOrderCustomerCode + ".");
                    }

                    if (phase4 != null)
                    {
                        ipcServer = new SecureNamedPipeServer(new LiveIpcBackend(
                            dispatcher,
                            lifecycle,
                            readService,
                            new SapCrudService(lifecycle, session),
                            session,
                            context,
                            boundCompany,
                            authorization.ExpectedItemCode,
                            assignedPolicy != null || (packagedProfile?.AllItemReads ?? false),
                            session.ReportReadAssigned,
                            assignedPolicy != null || (packagedProfile?.AllSalesOrderReads ?? false),
                            assignedPolicy != null || (packagedProfile?.AllSalesOrderCreates ?? false),
                            assignedPolicy != null || (packagedProfile?.AllSalesOrderModifications ?? false),
                            packagedProfile?.SalesOrderCustomerCode,
                            packagedProfile?.SalesOrderItemCode));
                        ipcServer.Start();
                        Console.WriteLine("Authenticated local IPC: PASS; protocol=" + IpcProtocol.Version +
                            "; company=" + boundCompany + "; itemScope=" +
                            (assignedPolicy != null || packagedProfile?.AllItemReads == true
                                ? "ALL" : authorization.ExpectedItemCode) + ".");
                    }
                    else
                    {
                        Console.WriteLine("Authenticated local IPC: NOT RUN (separate approval not supplied).");
                    }

                    if (phase4 != null)
                    {
                        launchCoordinator = new CompanionLaunchCoordinator(
                            phase4.Policy,
                            new CompanionProcessStarter(),
                            () => lifecycle.IsCurrent(context),
                            ipcServer.HostInstance,
                            context.Generation,
                            Console.WriteLine);
                        menuSink.Target = launchCoordinator;
                    }

                    if (authorization.TemporaryMenuApproved)
                    {
                        HostResult<bool> menu = dispatcher.InvokeAsync(
                            () => session.RegisterTemporaryMenu()).GetAwaiter().GetResult();
                        if (!menu.IsSuccess)
                        {
                            return ReportFailure("Temporary menu registration", menu.Error);
                        }

                        Console.WriteLine("Temporary menu registration: PASS; menuId=" + MenuRegistrationManager.MenuId);
                    }
                    else
                    {
                        Console.WriteLine("Temporary menu registration: NOT RUN (separate approval not supplied).");
                    }

                    Console.WriteLine(enforcePackagedBuild
                        ? "Controlled live host is running under SAP add-on management."
                        : "Controlled live host is running. Press Ctrl+C for graceful host shutdown.");
                    sessionEnded.Wait();
                    return (int)HostExitCode.Success;
                }
                finally
                {
                    launchCoordinator?.Invalidate();
                    ipcServer?.Dispose();
                    if (!enforcePackagedBuild) Console.CancelKeyPress -= cancelHandler;
                    if (session != null)
                    {
                        dispatcher.InvokeAsync(() =>
                        {
                            session.Dispose();
                            return true;
                        }).GetAwaiter().GetResult();
                    }
                }
            }
        }

        private static bool InvalidInputChecksPass(
            StaDispatcher dispatcher,
            SapReadService service,
            SessionContext context)
        {
            string[] invalidValues = { string.Empty, "   ", "BAD\u0085CODE", new string('X', 51) };
            foreach (string value in invalidValues)
            {
                HostResult<ItemInfo> result = dispatcher.InvokeAsync(
                    () => service.GetItem(context, value)).GetAwaiter().GetResult();
                if (result.IsSuccess || result.Error.Code != HostErrorCode.InvalidInput)
                {
                    return false;
                }
            }

            Console.WriteLine("Pre-COM input validation: PASS.");
            return true;
        }

        private static void PrintItem(ItemInfo item, long durationMilliseconds)
        {
            Console.WriteLine(
                "Read-only item lookup: PASS; itemCode={0}; itemName={1}; itemGroup={2}; inventoryItem={3}; salesItem={4}; purchaseItem={5}; inventoryUom={6}; valid={7}; frozen={8}; validFrom={9}; validTo={10}; active={11}; durationMs={12}",
                item.ItemCode,
                DiagnosticTextSanitizer.Sanitize(item.ItemName),
                DiagnosticTextSanitizer.Sanitize(item.ItemGroup),
                item.InventoryItem,
                item.SalesItem,
                item.PurchaseItem,
                item.InventoryUom == null ? "[null]" : DiagnosticTextSanitizer.Sanitize(item.InventoryUom),
                item.Valid,
                item.Frozen,
                FormatDate(item.ValidFrom),
                FormatDate(item.ValidTo),
                item.Active,
                durationMilliseconds.ToString(CultureInfo.InvariantCulture));
        }

        private static string FormatDate(DateTime? value)
        {
            return value.HasValue ? value.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "[null]";
        }

        private static int ReportFailure(string operation, HostError error)
        {
            Console.Error.WriteLine(operation + ": FAIL (" + error.DiagnosticCode + ").");
            return error.Code == HostErrorCode.CompanyNotAuthorized
                ? (int)HostExitCode.CompanyNotAuthorized
                : (int)HostExitCode.SdkFailure;
        }

        private sealed class LiveTestMenuObserver : ICompanionLauncher
        {
            public void RequestOpen()
            {
                Console.WriteLine("Temporary menu event: PASS; UI API after-action event received.");
            }
        }
    }
}
