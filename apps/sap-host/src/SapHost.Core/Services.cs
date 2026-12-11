using System;
using System.Globalization;

namespace SapHost.Core
{
    public sealed class SapReadService
    {
        private readonly HostLifecycle lifecycle;
        private readonly ISapReadAdapter adapter;

        public SapReadService(HostLifecycle lifecycle, ISapReadAdapter adapter)
        {
            this.lifecycle = lifecycle ?? throw new ArgumentNullException(nameof(lifecycle));
            this.adapter = adapter ?? throw new ArgumentNullException(nameof(adapter));
        }

        public HostResult<CompanyInfo> GetCompanyInfo(SessionContext session)
        {
            HostError validation = ValidateSession(session);
            return validation == null ? adapter.GetCompanyInfo() : HostResult<CompanyInfo>.Failure(validation);
        }

        public HostResult<ItemInfo> GetItem(SessionContext session, string itemCode)
        {
            HostError sessionError = ValidateSession(session);
            if (sessionError != null)
            {
                return HostResult<ItemInfo>.Failure(sessionError);
            }

            HostResult<string> normalized = ItemCodeValidator.Normalize(itemCode);
            if (!normalized.IsSuccess)
            {
                return HostResult<ItemInfo>.Failure(normalized.Error);
            }

            return adapter.GetItem(normalized.Value);
        }

        public HostResult<ItemCatalogPage> ListItems(SessionContext session, string query,
            string filterBy, string sortBy, bool descending, int page, int pageSize, bool refresh)
        {
            HostError sessionError = ValidateSession(session);
            return sessionError == null
                ? adapter.ListItems(query, filterBy, sortBy, descending, page, pageSize, refresh)
                : HostResult<ItemCatalogPage>.Failure(sessionError);
        }

        private HostError ValidateSession(SessionContext session)
        {
            if (lifecycle.State != HostLifecycleState.Connected)
            {
                return new HostError(HostErrorCode.NotConnected, "No active SAP session is available.", "SESSION_NOT_CONNECTED");
            }

            if (!lifecycle.IsCurrent(session))
            {
                return new HostError(HostErrorCode.SessionChanged, "The SAP session changed. Refresh and try again.", "SESSION_STALE");
            }

            return null;
        }
    }

    public static class ItemCodeValidator
    {
        public static HostResult<string> Normalize(string itemCode)
        {
            string normalized = itemCode?.Trim();
            if (string.IsNullOrEmpty(normalized))
            {
                return Invalid("ITEM_CODE_EMPTY");
            }

            int scalars = 0;
            for (int index = 0; index < normalized.Length; index++)
            {
                int scalarStart = index;
                char current = normalized[index];
                if (char.IsHighSurrogate(current))
                {
                    if (index + 1 >= normalized.Length || !char.IsLowSurrogate(normalized[index + 1]))
                    {
                        return Invalid("ITEM_CODE_INVALID_UNICODE");
                    }

                    index++;
                }
                else if (char.IsLowSurrogate(current))
                {
                    return Invalid("ITEM_CODE_INVALID_UNICODE");
                }

                UnicodeCategory category = CharUnicodeInfo.GetUnicodeCategory(normalized, scalarStart);
                if (category == UnicodeCategory.Control)
                {
                    return Invalid("ITEM_CODE_CONTROL_CHARACTER");
                }

                scalars++;
            }

            if (scalars > HostProtocol.MaximumItemCodeScalars)
            {
                return Invalid("ITEM_CODE_TOO_LONG");
            }

            return HostResult<string>.Success(normalized);
        }

        private static HostResult<string> Invalid(string diagnosticCode) => HostResult<string>.Failure(
            new HostError(HostErrorCode.InvalidInput, "Enter a valid item code.", diagnosticCode));
    }

    public static class ItemAvailability
    {
        public static bool IsActive(
            bool valid,
            bool frozen,
            DateTime? validFrom,
            DateTime? validTo,
            DateTime? frozenFrom,
            DateTime? frozenTo,
            DateTime now)
        {
            bool validWindow = IsInWindow(validFrom, validTo, now);
            bool frozenWindow = frozen && IsInWindow(frozenFrom, frozenTo, now);
            return valid && validWindow && !frozenWindow;
        }

        private static bool IsInWindow(DateTime? from, DateTime? to, DateTime value)
        {
            DateTime date = value.Date;
            return (!from.HasValue || date >= from.Value.Date) &&
                   (!to.HasValue || date <= to.Value.Date);
        }
    }
}
