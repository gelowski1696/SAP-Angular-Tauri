using System;

namespace SapHost.Core
{
    public interface IMenuRegistry
    {
        bool Exists(string menuId);

        string GetCaption(string menuId);

        bool HasChildren(string menuId);

        void AddPopupMenu(string parentMenuId, string menuId, string caption, int position);

        void AddStringMenu(string parentMenuId, string menuId, string caption, int position);

        void Remove(string menuId);
    }

    public sealed class MenuRegistrationManager : IDisposable
    {
        public const string MenuId = "B1ATPOC_OPEN_COMPANION";
        public const string ParentMenuId = "43520";
        public const string PopupMenuId = "B1ATPOC_MENU";
        public const string PopupCaption = "SAP B1 Companion";
        public const string Caption = "Open Companion";

        private readonly IMenuRegistry registry;
        private bool ownsMenu;
        private bool ownsPopup;
        private bool disposed;

        public MenuRegistrationManager(IMenuRegistry registry)
        {
            this.registry = registry ?? throw new ArgumentNullException(nameof(registry));
        }

        public HostResult<bool> EnsureRegistered()
        {
            if (registry.Exists(PopupMenuId) || registry.Exists(MenuId))
            {
                if (ownsPopup && ownsMenu && registry.Exists(PopupMenuId) && registry.Exists(MenuId) &&
                    string.Equals(registry.GetCaption(PopupMenuId), PopupCaption, StringComparison.Ordinal) &&
                    string.Equals(registry.GetCaption(MenuId), Caption, StringComparison.Ordinal))
                {
                    return HostResult<bool>.Success(false);
                }

                return HostResult<bool>.Failure(new HostError(
                    HostErrorCode.SdkError,
                    "The add-on menu identifier is already in use.",
                    "MENU_ID_COLLISION"));
            }

            registry.AddPopupMenu(ParentMenuId, PopupMenuId, PopupCaption, -1);
            ownsPopup = true;
            registry.AddStringMenu(PopupMenuId, MenuId, Caption, -1);
            ownsMenu = true;
            return HostResult<bool>.Success(true);
        }

        public bool IsAfterActionForOwnedMenu(string menuId, bool beforeAction)
        {
            return ownsMenu && !beforeAction && string.Equals(menuId, MenuId, StringComparison.Ordinal);
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            if (ownsMenu && registry.Exists(MenuId) &&
                string.Equals(registry.GetCaption(MenuId), Caption, StringComparison.Ordinal))
            {
                registry.Remove(MenuId);
            }

            if (ownsPopup && registry.Exists(PopupMenuId) &&
                string.Equals(registry.GetCaption(PopupMenuId), PopupCaption, StringComparison.Ordinal) &&
                !registry.HasChildren(PopupMenuId))
            {
                registry.Remove(PopupMenuId);
            }

            ownsMenu = false;
            ownsPopup = false;
            disposed = true;
        }
    }

    public enum ComReferenceOwnership
    {
        HostCreatedReleaseRcw,
        BorrowedReleaseRcwOnly,
        BorrowedCompanyNeverDisconnect
    }

    public static class ComOwnershipPolicy
    {
        public static bool MayDisconnectCompany(ComReferenceOwnership ownership) => false;

        public static bool MustReleaseRcw(ComReferenceOwnership ownership) =>
            ownership == ComReferenceOwnership.HostCreatedReleaseRcw ||
            ownership == ComReferenceOwnership.BorrowedReleaseRcwOnly ||
            ownership == ComReferenceOwnership.BorrowedCompanyNeverDisconnect;
    }
}
