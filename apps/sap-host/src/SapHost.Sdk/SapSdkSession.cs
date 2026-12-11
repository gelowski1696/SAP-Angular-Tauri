using System;
using System.Globalization;
using System.IO;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using SapHost.Core;

namespace SapHost.Sdk
{
    public sealed partial class SapSdkSession : ISapReadAdapter, ISapCrudAdapter, IMenuRegistry, IDisposable
    {
        private const int AccessDeniedHresult = unchecked((int)0x80070005);

        private readonly StaDispatcher dispatcher;
        private readonly HostLifecycle lifecycle;
        private readonly ICompanionLauncher companionLauncher;
        private readonly Action sessionEnded;
        private readonly string addonIdentifier;
        private readonly string expectedCompany;
        private readonly HashSet<string> runtimeAllowedCompanies;
        private readonly bool omitUiIdentifier;
        private readonly bool requireAssignedPackagePolicy;
        private string boundCompany;
        private SAPbouiCOM.SboGuiApi guiApi;
        private SAPbouiCOM.Application application;
        private SAPbobsCOM.Company diCompany;
        private List<ItemCatalogEntry> itemCatalog;
        private MenuRegistrationManager menuManager;
        private SubscriptionBag eventSubscriptions;
        private string cleanupDiagnosticCode;
        private string eventDiagnosticCode;
        private bool menuEventSubscribed;
        private bool disposed;
        private bool reportReadAssigned;

        public SapSdkSession(
            StaDispatcher dispatcher,
            HostLifecycle lifecycle,
            ICompanionLauncher companionLauncher,
            Action sessionEnded,
            string addonIdentifier,
            string expectedCompany,
            IEnumerable<string> runtimeAllowedCompanies = null,
            bool omitUiIdentifier = false,
            bool requireAssignedPackagePolicy = false)
        {
            this.dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
            this.lifecycle = lifecycle ?? throw new ArgumentNullException(nameof(lifecycle));
            this.companionLauncher = companionLauncher ?? throw new ArgumentNullException(nameof(companionLauncher));
            this.sessionEnded = sessionEnded ?? throw new ArgumentNullException(nameof(sessionEnded));
            if (!omitUiIdentifier && !SapAddonIdentifierValidator.Validate(addonIdentifier).IsSuccess)
            {
                throw new ArgumentException("A valid SAP add-on identifier is required.", nameof(addonIdentifier));
            }
            if (omitUiIdentifier && (addonIdentifier != null ||
                (runtimeAllowedCompanies == null && !requireAssignedPackagePolicy)))
                throw new ArgumentException("Identifier omission requires a runtime company allowlist.");
            if (!omitUiIdentifier && (runtimeAllowedCompanies != null || requireAssignedPackagePolicy))
                throw new ArgumentException("Runtime company selection requires identifier omission.");
            if (requireAssignedPackagePolicy &&
                (runtimeAllowedCompanies != null ||
                 expectedCompany != AssignedPackagePolicy.CompanyPlaceholder))
                throw new ArgumentException("SAP-assigned scope must derive its company at runtime.");
            this.addonIdentifier = addonIdentifier;
            this.omitUiIdentifier = omitUiIdentifier;
            this.requireAssignedPackagePolicy = requireAssignedPackagePolicy;
            this.runtimeAllowedCompanies = requireAssignedPackagePolicy
                ? new HashSet<string>(StringComparer.Ordinal)
                : runtimeAllowedCompanies == null ? null :
                new HashSet<string>(runtimeAllowedCompanies, StringComparer.Ordinal);
            if (this.runtimeAllowedCompanies != null && this.runtimeAllowedCompanies.Count == 0 &&
                !requireAssignedPackagePolicy)
                throw new ArgumentException("At least one runtime company is required.");
            this.expectedCompany = !string.IsNullOrWhiteSpace(expectedCompany)
                ? expectedCompany : throw new ArgumentException("Expected company is required.", nameof(expectedCompany));
            if (this.runtimeAllowedCompanies != null && !requireAssignedPackagePolicy &&
                !this.runtimeAllowedCompanies.Contains(expectedCompany))
                throw new ArgumentException("The configured company must be in the runtime allowlist.");
            boundCompany = expectedCompany;
        }

        public string CleanupDiagnosticCode => cleanupDiagnosticCode;

        public string EventDiagnosticCode => eventDiagnosticCode;

        public bool ReportReadAssigned => requireAssignedPackagePolicy && reportReadAssigned;

        public HostResult<UiConnectionInfo> ConnectUi(string sapStartupArgument, string expectedCompany)
        {
            dispatcher.AssertAccess();
            if (string.IsNullOrWhiteSpace(sapStartupArgument))
            {
                return HostResult<UiConnectionInfo>.Failure(new HostError(
                    HostErrorCode.InvalidInput,
                    "The SAP startup argument is unavailable.",
                    "SDK_STARTUP_ARGUMENT_MISSING"));
            }

            if (!string.Equals(expectedCompany, this.expectedCompany, StringComparison.Ordinal))
            {
                return CompanyNotAuthorized<UiConnectionInfo>();
            }

            if (lifecycle.State != HostLifecycleState.NotStarted)
            {
                return HostResult<UiConnectionInfo>.Failure(new HostError(
                    HostErrorCode.SdkError,
                    "The SAP host has already been started.",
                    "SDK_DUPLICATE_STARTUP"));
            }

            try
            {
                lifecycle.TransitionTo(HostLifecycleState.Starting);
                lifecycle.TransitionTo(HostLifecycleState.Connecting);

                guiApi = new SAPbouiCOM.SboGuiApi();
                if (!omitUiIdentifier) guiApi.AddonIdentifier = addonIdentifier;
                guiApi.Connect(sapStartupArgument);
                application = guiApi.GetApplication(-1);
                SubscribeApplicationEvents();

                SAPbouiCOM.Company uiCompany = null;
                try
                {
                    uiCompany = application.Company;
                    string databaseName = uiCompany.DatabaseName;
                    if (requireAssignedPackagePolicy)
                    {
                        string assignment;
                        try
                        {
                            assignment = uiCompany.GetExtensionProperty(
                                sapStartupArgument,
                                SAPbouiCOM.BoExtensionLCMStageType.lcm_assignment,
                                AssignedPackagePolicy.AssignmentProperty);
                        }
                        catch (COMException)
                        {
                            MoveToFaulted();
                            CleanupSdkReferences();
                            return CompanyNotAuthorized<UiConnectionInfo>();
                        }
                        if (!AssignedPackagePolicy.AllowsAssignment(databaseName, assignment))
                        {
                            MoveToFaulted();
                            CleanupSdkReferences();
                            return CompanyNotAuthorized<UiConnectionInfo>();
                        }
                        runtimeAllowedCompanies.Add(databaseName);
                        string reportAssignment = null;
                        try
                        {
                            reportAssignment = uiCompany.GetExtensionProperty(
                                sapStartupArgument,
                                SAPbouiCOM.BoExtensionLCMStageType.lcm_assignment,
                                AssignedPackagePolicy.ReportReadProperty);
                        }
                        catch (COMException)
                        {
                            // An older package may omit this property. Reports fail closed.
                        }
                        reportReadAssigned = AssignedPackagePolicy.AllowsReportRead(reportAssignment);
                    }
                    if (runtimeAllowedCompanies == null
                        ? !string.Equals(databaseName, expectedCompany, StringComparison.Ordinal)
                        : !runtimeAllowedCompanies.Contains(databaseName))
                    {
                        MoveToFaulted();
                        CleanupSdkReferences();
                        return CompanyNotAuthorized<UiConnectionInfo>();
                    }

                    boundCompany = databaseName;

                    return HostResult<UiConnectionInfo>.Success(new UiConnectionInfo(
                        uiCompany.Name,
                        databaseName));
                }
                finally
                {
                    ReleaseRcw(uiCompany);
                }
            }
            catch (Exception exception)
            {
                MoveToFaulted();
                CleanupSdkReferences();
                return HostResult<UiConnectionInfo>.Failure(MapException(exception, "SDK_UI_CONNECT"));
            }
        }

        public HostResult<SessionContext> ConnectDi(string expectedCompany)
        {
            dispatcher.AssertAccess();
            if (!string.Equals(expectedCompany, boundCompany, StringComparison.Ordinal))
            {
                return CompanyNotAuthorized<SessionContext>();
            }

            if (lifecycle.State != HostLifecycleState.Connecting || application == null || diCompany != null)
            {
                return HostResult<SessionContext>.Failure(new HostError(
                    HostErrorCode.SdkError,
                    "The UI API session is not ready for DI attachment.",
                    "SDK_DI_STARTUP_STATE_INVALID"));
            }

            try
            {
                SAPbouiCOM.Company uiCompany = null;
                try
                {
                    uiCompany = application.Company;
                    if (!string.Equals(uiCompany.DatabaseName, expectedCompany, StringComparison.Ordinal))
                    {
                        MoveToFaulted();
                        CleanupSdkReferences();
                        return CompanyNotAuthorized<SessionContext>();
                    }

                    diCompany = (SAPbobsCOM.Company)uiCompany.GetDICompany();
                }
                finally
                {
                    ReleaseRcw(uiCompany);
                }

                if (diCompany == null || !diCompany.Connected)
                {
                    throw new InvalidOperationException("The borrowed DI company is not connected.");
                }

                if (!string.Equals(diCompany.CompanyDB, expectedCompany, StringComparison.Ordinal))
                {
                    MoveToFaulted();
                    CleanupSdkReferences();
                    return CompanyNotAuthorized<SessionContext>();
                }

                lifecycle.TransitionTo(HostLifecycleState.Connected);
                return HostResult<SessionContext>.Success(lifecycle.GetCurrentSession());
            }
            catch (Exception exception)
            {
                MoveToFaulted();
                CleanupSdkReferences();
                return HostResult<SessionContext>.Failure(MapException(exception, "SDK_DI_CONNECT"));
            }
        }

        public HostResult<bool> RegisterTemporaryMenu()
        {
            dispatcher.AssertAccess();
            if (lifecycle.State != HostLifecycleState.Connected || application == null)
            {
                return NotConnected<bool>();
            }

            if (menuManager != null)
            {
                return menuManager.EnsureRegistered();
            }

            try
            {
                menuManager = new MenuRegistrationManager(this);
                HostResult<bool> result = menuManager.EnsureRegistered();
                if (!result.IsSuccess)
                {
                    menuManager = null;
                    return result;
                }

                SubscribeMenuEvent();
                return result;
            }
            catch (Exception exception)
            {
                if (menuManager != null)
                {
                    try
                    {
                        menuManager.Dispose();
                    }
                    catch (Exception)
                    {
                        cleanupDiagnosticCode = "SDK_MENU_CLEANUP_FAILED";
                    }

                    menuManager = null;
                }

                return HostResult<bool>.Failure(MapException(exception, "SDK_MENU_REGISTER"));
            }
        }

        public HostResult<CompanyInfo> GetCompanyInfo()
        {
            dispatcher.AssertAccess();
            if (!HasUsableCompany())
            {
                return NotConnected<CompanyInfo>();
            }

            try
            {
                return HostResult<CompanyInfo>.Success(new CompanyInfo(
                    diCompany.CompanyName,
                    diCompany.CompanyDB,
                    diCompany.Version.ToString(CultureInfo.InvariantCulture)));
            }
            catch (Exception exception)
            {
                return HostResult<CompanyInfo>.Failure(MapException(exception, "SDK_COMPANY_INFO"));
            }
        }

        public HostResult<ItemInfo> GetItem(string itemCode)
        {
            dispatcher.AssertAccess();
            if (!HasUsableCompany())
            {
                return NotConnected<ItemInfo>();
            }

            SAPbobsCOM.Items items = null;
            try
            {
                items = (SAPbobsCOM.Items)diCompany.GetBusinessObject(SAPbobsCOM.BoObjectTypes.oItems);
                if (!items.GetByKey(itemCode))
                {
                    return HostResult<ItemInfo>.Failure(new HostError(
                        HostErrorCode.ItemNotFound,
                        "The item was not found.",
                        "SDK_ITEM_NOT_FOUND"));
                }

                bool valid = items.Valid == SAPbobsCOM.BoYesNoEnum.tYES;
                bool frozen = items.Frozen == SAPbobsCOM.BoYesNoEnum.tYES;
                DateTime? validFrom = NormalizeSapDate(items.ValidFrom);
                DateTime? validTo = NormalizeSapDate(items.ValidTo);
                DateTime? frozenFrom = NormalizeSapDate(items.FrozenFrom);
                DateTime? frozenTo = NormalizeSapDate(items.FrozenTo);
                bool active = ItemAvailability.IsActive(
                    valid,
                    frozen,
                    validFrom,
                    validTo,
                    frozenFrom,
                    frozenTo,
                    DateTime.Now);

                return HostResult<ItemInfo>.Success(new ItemInfo(
                    items.ItemCode,
                    items.ItemName,
                    items.ItemsGroupCode.ToString(CultureInfo.InvariantCulture),
                    items.InventoryItem == SAPbobsCOM.BoYesNoEnum.tYES,
                    items.SalesItem == SAPbobsCOM.BoYesNoEnum.tYES,
                    items.PurchaseItem == SAPbobsCOM.BoYesNoEnum.tYES,
                    valid,
                    frozen,
                    validFrom,
                    validTo,
                    frozenFrom,
                    frozenTo,
                    active,
                    NullIfEmpty(items.InventoryUOM),
                    items.Manufacturer));
            }
            catch (Exception exception)
            {
                return HostResult<ItemInfo>.Failure(MapException(exception, "SDK_ITEM_LOOKUP"));
            }
            finally
            {
                ReleaseRcw(items);
            }
        }

        public HostResult<ItemCatalogPage> ListItems(string query, string filterBy, string sortBy,
            bool descending, int page, int pageSize, bool refresh)
        {
            dispatcher.AssertAccess();
            if (!HasUsableCompany()) return NotConnected<ItemCatalogPage>();
            HostResult<ItemCatalogSelection> options = ItemCatalog.Select(
                new ItemCatalogEntry[0], query, filterBy, sortBy, descending, page, pageSize);
            if (!options.IsSuccess) return HostResult<ItemCatalogPage>.Failure(options.Error);

            SAPbobsCOM.SBObob bridge = null;
            SAPbobsCOM.Recordset records = null;
            SAPbobsCOM.Fields fields = null;
            SAPbobsCOM.Field codeField = null;
            SAPbobsCOM.Field nameField = null;
            try
            {
                if (refresh || itemCatalog == null)
                {
                    bridge = (SAPbobsCOM.SBObob)diCompany.GetBusinessObject(
                        SAPbobsCOM.BoObjectTypes.BoBridge);
                    records = bridge.GetItemList();
                    fields = records.Fields;
                    codeField = fields.Item("ItemCode");
                    nameField = fields.Item("ItemName");
                    var snapshot = new List<ItemCatalogEntry>();
                    while (!records.EoF)
                    {
                        string code = Convert.ToString(codeField.Value, CultureInfo.InvariantCulture);
                        string name = Convert.ToString(nameField.Value, CultureInfo.InvariantCulture);
                        if (!string.IsNullOrEmpty(code))
                            snapshot.Add(new ItemCatalogEntry(code, name));
                        records.MoveNext();
                    }
                    itemCatalog = snapshot;
                }

                HostResult<ItemCatalogSelection> selection = ItemCatalog.Select(
                    itemCatalog, query, filterBy, sortBy, descending, page, pageSize);
                if (!selection.IsSuccess) return HostResult<ItemCatalogPage>.Failure(selection.Error);
                var items = new List<ItemInfo>(selection.Value.Items.Count);
                foreach (ItemCatalogEntry entry in selection.Value.Items)
                {
                    HostResult<ItemInfo> item = GetItem(entry.ItemCode);
                    if (item.IsSuccess) items.Add(item.Value);
                    else if (item.Error.Code != HostErrorCode.ItemNotFound)
                        return HostResult<ItemCatalogPage>.Failure(item.Error);
                }
                return HostResult<ItemCatalogPage>.Success(new ItemCatalogPage(
                    items, selection.Value.Total, page, pageSize));
            }
            catch (Exception exception)
            {
                return HostResult<ItemCatalogPage>.Failure(MapException(exception, "SDK_ITEM_LIST"));
            }
            finally
            {
                ReleaseRcw(nameField);
                ReleaseRcw(codeField);
                ReleaseRcw(fields);
                ReleaseRcw(records);
                ReleaseRcw(bridge);
            }
        }

        public bool Exists(string menuId)
        {
            dispatcher.AssertAccess();
            SAPbouiCOM.Menus menus = null;
            try
            {
                menus = application.Menus;
                return menus.Exists(menuId);
            }
            finally
            {
                ReleaseRcw(menus);
            }
        }

        public string GetCaption(string menuId)
        {
            dispatcher.AssertAccess();
            SAPbouiCOM.Menus menus = null;
            SAPbouiCOM.MenuItem menu = null;
            try
            {
                menus = application.Menus;
                menu = menus.Item(menuId);
                return menu.String;
            }
            finally
            {
                ReleaseRcw(menu);
                ReleaseRcw(menus);
            }
        }

        public bool HasChildren(string menuId)
        {
            dispatcher.AssertAccess();
            SAPbouiCOM.Menus rootMenus = null;
            SAPbouiCOM.MenuItem menu = null;
            SAPbouiCOM.Menus children = null;
            try
            {
                rootMenus = application.Menus;
                menu = rootMenus.Item(menuId);
                children = menu.SubMenus;
                return children.Count > 0;
            }
            finally
            {
                ReleaseRcw(children);
                ReleaseRcw(menu);
                ReleaseRcw(rootMenus);
            }
        }

        public void AddPopupMenu(string parentMenuId, string menuId, string caption, int position)
        {
            AddMenu(parentMenuId, menuId, caption, position, SAPbouiCOM.BoMenuType.mt_POPUP);
        }

        public void AddStringMenu(string parentMenuId, string menuId, string caption, int position)
        {
            AddMenu(parentMenuId, menuId, caption, position, SAPbouiCOM.BoMenuType.mt_STRING);
        }

        private void AddMenu(string parentMenuId, string menuId, string caption, int position,
            SAPbouiCOM.BoMenuType type)
        {
            dispatcher.AssertAccess();
            SAPbouiCOM.Menus rootMenus = null;
            SAPbouiCOM.MenuItem parent = null;
            SAPbouiCOM.Menus childMenus = null;
            SAPbouiCOM.MenuCreationParams creation = null;
            try
            {
                rootMenus = application.Menus;
                parent = rootMenus.Item(parentMenuId);
                childMenus = parent.SubMenus;
                creation = (SAPbouiCOM.MenuCreationParams)application.CreateObject(
                    SAPbouiCOM.BoCreatableObjectType.cot_MenuCreationParams);
                creation.Type = type;
                creation.UniqueID = menuId;
                creation.String = caption;
                creation.Enabled = true;
                creation.Position = position;
                if (type == SAPbouiCOM.BoMenuType.mt_POPUP &&
                    string.Equals(menuId, MenuRegistrationManager.PopupMenuId, StringComparison.Ordinal))
                {
                    string imagePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                        "Assets", "companion-menu.bmp");
                    if (!File.Exists(imagePath))
                    {
                        throw new FileNotFoundException("The companion menu icon is missing.");
                    }
                    creation.Image = imagePath;
                }
                childMenus.AddEx(creation);
            }
            finally
            {
                ReleaseRcw(creation);
                ReleaseRcw(childMenus);
                ReleaseRcw(parent);
                ReleaseRcw(rootMenus);
            }
        }

        public void Remove(string menuId)
        {
            dispatcher.AssertAccess();
            SAPbouiCOM.Menus menus = null;
            try
            {
                menus = application.Menus;
                menus.RemoveEx(menuId);
            }
            finally
            {
                ReleaseRcw(menus);
            }
        }

        public void Dispose()
        {
            dispatcher.AssertAccess();
            if (disposed)
            {
                return;
            }

            BeginShutdown();
            CleanupSdkReferences();
            if (lifecycle.State == HostLifecycleState.ShuttingDown)
            {
                lifecycle.TransitionTo(HostLifecycleState.Stopped);
            }

            disposed = true;
        }

        private void SubscribeApplicationEvents()
        {
            eventSubscriptions = new SubscriptionBag();
            application.AppEvent += OnApplicationEvent;
            eventSubscriptions.Add(() => application.AppEvent -= OnApplicationEvent);
        }

        private void SubscribeMenuEvent()
        {
            if (menuEventSubscribed)
            {
                return;
            }

            application.MenuEvent += OnMenuEvent;
            eventSubscriptions.Add(() => application.MenuEvent -= OnMenuEvent);
            menuEventSubscribed = true;
        }

        private void UnsubscribeEvents()
        {
            if (eventSubscriptions == null)
            {
                return;
            }

            eventSubscriptions.Dispose();
            eventSubscriptions = null;
            menuEventSubscribed = false;
        }

        private void OnMenuEvent(ref SAPbouiCOM.MenuEvent value, out bool bubbleEvent)
        {
            bubbleEvent = true;
            try
            {
                if (menuManager != null && menuManager.IsAfterActionForOwnedMenu(value.MenuUID, value.BeforeAction))
                {
                    if (!HasUsableCompany())
                    {
                        eventDiagnosticCode = "SDK_MENU_SESSION_INVALID";
                        return;
                    }
                    SAPbouiCOM.Company currentCompany = null;
                    try
                    {
                        currentCompany = application.Company;
                        if (!string.Equals(currentCompany.DatabaseName, boundCompany, StringComparison.Ordinal))
                        {
                            InvalidateSession();
                            eventDiagnosticCode = "SDK_MENU_COMPANY_NOT_AUTHORIZED";
                            sessionEnded();
                            return;
                        }
                    }
                    finally { ReleaseRcw(currentCompany); }
                    companionLauncher.RequestOpen();
                    Console.WriteLine("Temporary menu event: PASS; UI API after-action event received.");
                    application.SetStatusBarMessage(
                        "SAP B1 Companion - opening companion.",
                        SAPbouiCOM.BoMessageTime.bmt_Short,
                        false);
                }
            }
            catch (Exception)
            {
                eventDiagnosticCode = "SDK_MENU_EVENT_FAILED";
            }
        }

        private void OnApplicationEvent(SAPbouiCOM.BoAppEventTypes eventType)
        {
            try
            {
                switch (eventType)
                {
                    case SAPbouiCOM.BoAppEventTypes.aet_CompanyChanged:
                        InvalidateSession();
                        sessionEnded();
                        break;
                    case SAPbouiCOM.BoAppEventTypes.aet_ShutDown:
                    case SAPbouiCOM.BoAppEventTypes.aet_ServerTerminition:
                        InvalidateSession();
                        sessionEnded();
                        break;
                }
            }
            catch (Exception)
            {
                eventDiagnosticCode = "SDK_APPLICATION_EVENT_FAILED";
                try
                {
                    sessionEnded();
                }
                catch (Exception)
                {
                    eventDiagnosticCode = "SDK_APPLICATION_EVENT_SHUTDOWN_SIGNAL_FAILED";
                }
            }
        }

        private bool HasUsableCompany()
        {
            return lifecycle.State == HostLifecycleState.Connected && diCompany != null && diCompany.Connected;
        }

        private void InvalidateSession()
        {
            if (lifecycle.State == HostLifecycleState.Connected || lifecycle.State == HostLifecycleState.Connecting)
            {
                lifecycle.TransitionTo(HostLifecycleState.SessionInvalidated);
            }

            ReleaseRcw(diCompany);
            diCompany = null;
        }

        private void BeginShutdown()
        {
            HostLifecycleState state = lifecycle.State;
            if (state == HostLifecycleState.Connected || state == HostLifecycleState.Connecting)
            {
                InvalidateSession();
                state = lifecycle.State;
            }

            if (state != HostLifecycleState.ShuttingDown && state != HostLifecycleState.Stopped)
            {
                lifecycle.TransitionTo(HostLifecycleState.ShuttingDown);
            }
        }

        private void MoveToFaulted()
        {
            HostLifecycleState state = lifecycle.State;
            if (state == HostLifecycleState.Starting || state == HostLifecycleState.Connecting ||
                state == HostLifecycleState.Disconnected || state == HostLifecycleState.Connected ||
                state == HostLifecycleState.SessionInvalidated)
            {
                lifecycle.TransitionTo(HostLifecycleState.Faulted);
            }
        }

        private void CleanupSdkReferences()
        {
            itemCatalog = null;
            try
            {
                UnsubscribeEvents();
            }
            catch (Exception)
            {
                cleanupDiagnosticCode = "SDK_EVENT_CLEANUP_FAILED";
                eventSubscriptions = null;
                menuEventSubscribed = false;
            }

            if (menuManager != null)
            {
                try
                {
                    menuManager.Dispose();
                }
                catch (COMException)
                {
                    cleanupDiagnosticCode = "SDK_MENU_CLEANUP_FAILED";
                }
                finally
                {
                    menuManager = null;
                }
            }

            // GetDICompany returns the current client session. Never call Disconnect on it.
            ReleaseRcw(diCompany);
            diCompany = null;
            ReleaseRcw(application);
            application = null;
            ReleaseRcw(guiApi);
            guiApi = null;
        }

        private static DateTime? NormalizeSapDate(DateTime value)
        {
            return value == DateTime.MinValue || value.Year <= 1900 ? (DateTime?)null : value;
        }

        private static string NullIfEmpty(string value) => string.IsNullOrWhiteSpace(value) ? null : value;

        private static HostResult<T> NotConnected<T>() => HostResult<T>.Failure(new HostError(
            HostErrorCode.NotConnected,
            "No active SAP session is available.",
            "SDK_SESSION_UNAVAILABLE"));

        private static HostResult<T> CompanyNotAuthorized<T>() => HostResult<T>.Failure(new HostError(
            HostErrorCode.CompanyNotAuthorized,
            "The current SAP company is not authorized for this live test.",
            "COMPANY_NOT_AUTHORIZED"));

        private static HostError MapException(Exception exception, string operationCode)
        {
            if (exception is UnauthorizedAccessException ||
                (exception is COMException comException && comException.ErrorCode == AccessDeniedHresult))
            {
                return new HostError(
                    HostErrorCode.AccessDenied,
                    "SAP denied access to the requested operation.",
                    operationCode + "_ACCESS_DENIED");
            }

            return new HostError(
                HostErrorCode.SdkError,
                "The SAP SDK operation failed.",
                operationCode + "_FAILED");
        }

        private static void ReleaseRcw(object value)
        {
            if (value != null && Marshal.IsComObject(value))
            {
                Marshal.ReleaseComObject(value);
            }
        }
    }
}
