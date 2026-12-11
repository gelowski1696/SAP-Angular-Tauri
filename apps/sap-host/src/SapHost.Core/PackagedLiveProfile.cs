using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace SapHost.Core
{
    public sealed class PackagedLiveProfile
    {
        public const string FileName = "profile.dpapi";
        public const string DirectoryName = "phase-04b";
        private static readonly string[] ExactApprovalLines =
        {
            "Mode=PHASE4B_PACKAGED_LIVE",
            "LiveAttachmentApproved=true",
            "SapUserPermissionsConfirmed=true",
            "SapLicensingConfirmed=true",
            "StartupProcedureConfirmed=true",
            "ItemReadApproved=true",
            "TemporaryMenuApproved=true",
            "CompanionLaunchApproved=true",
            "LocalAuthenticatedIpcApproved=true",
            "ReadOnlyItemApproved=true",
            "TemporaryMenuRemovalApproved=true"
        };

        private PackagedLiveProfile(string hostSha256, string companionSha256, string identifier,
            LiveTestAuthorization authorization, bool allItemReads, bool allSalesOrderReads,
            string salesOrderCustomerCode, string salesOrderItemCode,
            string[] runtimeAllowedCompanies, bool allSalesOrderCreates,
            bool allSalesOrderModifications)
        {
            HostSha256 = hostSha256;
            CompanionSha256 = companionSha256;
            AddonIdentifier = identifier;
            LiveAuthorization = authorization;
            AllItemReads = allItemReads;
            AllSalesOrderReads = allSalesOrderReads;
            SalesOrderCustomerCode = salesOrderCustomerCode;
            SalesOrderItemCode = salesOrderItemCode;
            RuntimeAllowedCompanies = runtimeAllowedCompanies;
            AllSalesOrderCreates = allSalesOrderCreates;
            AllSalesOrderModifications = allSalesOrderModifications;
        }

        public string HostSha256 { get; }
        public string CompanionSha256 { get; }
        public string AddonIdentifier { get; }
        public LiveTestAuthorization LiveAuthorization { get; }
        public bool AllItemReads { get; }
        public bool AllSalesOrderReads { get; }
        public bool SalesOrderTestAuthorized => SalesOrderCustomerCode != null && SalesOrderItemCode != null;
        public string SalesOrderCustomerCode { get; }
        public string SalesOrderItemCode { get; }
        public string[] RuntimeAllowedCompanies { get; }
        public bool RuntimeCompanyScope => RuntimeAllowedCompanies != null;
        public bool OmitUiIdentifier => RuntimeCompanyScope;
        public bool AllSalesOrderCreates { get; }
        public bool AllSalesOrderModifications { get; }

        public override string ToString() =>
            "PackagedLiveProfile(Company=" + LiveAuthorization.ExpectedCompany +
            ", Item=" + LiveAuthorization.ExpectedItemCode + ", Identifier=[REDACTED])";

        public static string DefaultPath => System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SapB1AngularTauri", DirectoryName, FileName);

        public static HostResult<PackagedLiveProfile> Parse(IEnumerable<string> source)
        {
            string[] lines = source?.Select(line => line?.Trim()).ToArray();
            if (lines == null || (lines.Length != 17 && lines.Length != 22 &&
                lines.Length != 23 && lines.Length != 25 && lines.Length != 28))
                return Invalid("PACKAGED_PROFILE_FORMAT_INVALID");
            if (!string.Equals(lines[0], ExactApprovalLines[0], StringComparison.Ordinal))
                return Invalid("PACKAGED_PROFILE_APPROVAL_INVALID");
            for (int index = 1; index < ExactApprovalLines.Length; index++)
                if (!string.Equals(lines[index + 3], ExactApprovalLines[index], StringComparison.Ordinal))
                    return Invalid("PACKAGED_PROFILE_APPROVAL_INVALID");
            string hostHash = Extract(lines[14], "HostSha256=");
            string companionHash = Extract(lines[15], "CompanionSha256=");
            string identifier = Extract(lines[16], "AddonIdentifier=");
            if (!IsSha256(hostHash) || !IsSha256(companionHash))
                return Invalid("PACKAGED_PROFILE_DIGEST_INVALID");
            bool runtimeCompanyScope = lines.Length == 25 || lines.Length == 28;
            if (runtimeCompanyScope)
            {
                if (identifier != string.Empty || lines[22] != "CompanySelection=RUNTIME_ALLOWLIST" ||
                    lines[24] != "UiIdentifierMode=OMIT")
                    return Invalid("PACKAGED_PROFILE_IDENTIFIER_INVALID");
            }
            else
            {
                HostResult<string> checkedIdentifier = SapAddonIdentifierValidator.Validate(identifier);
                if (!checkedIdentifier.IsSuccess)
                    return Invalid("PACKAGED_PROFILE_IDENTIFIER_INVALID");
                identifier = checkedIdentifier.Value;
            }

            var liveLines = new[]
            {
                "Mode=PHASE2B_LIVE_TEST", lines[1], lines[2], lines[3],
                lines[4], lines[5], lines[6], lines[7], lines[8], lines[9]
            };
            HostResult<LiveTestAuthorization> authorization = LiveTestAuthorization.Parse(liveLines);
            if (!authorization.IsSuccess || !authorization.Value.TemporaryMenuApproved)
                return Invalid("PACKAGED_PROFILE_APPROVAL_INVALID");
            bool allItemReads = false;
            bool allSalesOrderReads = false;
            string customerCode = null;
            string itemCode = null;
            string[] allowedCompanies = null;
            bool allSalesOrderCreates = lines.Length == 28;
            bool allSalesOrderModifications = false;
            if (lines.Length == 22 || runtimeCompanyScope)
            {
                if (lines[17] != "ItemReadScope=ALL" ||
                    lines[18] != "SalesOrderReadApproved=true" ||
                    lines[19] != "SalesOrderReadScope=ALL" ||
                    lines[20] != (allSalesOrderCreates
                        ? "SalesOrderWriteApproved=true" : "SalesOrderWriteApproved=false") ||
                    lines[21] != "ItemMasterWritesApproved=false")
                    return Invalid("PACKAGED_PROFILE_APPROVAL_INVALID");
                allItemReads = true;
                allSalesOrderReads = true;
                if (runtimeCompanyScope)
                {
                    if (allSalesOrderCreates)
                    {
                        if (lines[25] != "SalesOrderCreateScope=ALL" ||
                            (lines[26] != "SalesOrderUpdateApproved=false" &&
                             lines[26] != "SalesOrderUpdateApproved=true"))
                            return Invalid("PACKAGED_PROFILE_APPROVAL_INVALID");
                        allSalesOrderModifications = lines[26] == "SalesOrderUpdateApproved=true";
                        if (lines[27] != (allSalesOrderModifications
                            ? "SalesOrderCancelApproved=true" : "SalesOrderCancelApproved=false"))
                            return Invalid("PACKAGED_PROFILE_APPROVAL_INVALID");
                    }
                    string companyList = Extract(lines[23], "AllowedCompanies=");
                    allowedCompanies = companyList?.Split(',');
                    if (allowedCompanies == null || allowedCompanies.Length == 0 ||
                        allowedCompanies.Length > 16 ||
                        allowedCompanies.Any(value => value == null ||
                            !Regex.IsMatch(value, "^[A-Za-z0-9_]{1,128}$", RegexOptions.CultureInvariant)) ||
                        allowedCompanies.Distinct(StringComparer.Ordinal).Count() != allowedCompanies.Length ||
                        !allowedCompanies.Contains(authorization.Value.ExpectedCompany, StringComparer.Ordinal))
                        return Invalid("PACKAGED_PROFILE_COMPANY_SCOPE_INVALID");
                }
            }
            if (lines.Length == 23)
            {
                if (lines[17] != "ItemReadScope=ALL" ||
                    lines[18] != "SalesOrderReadApproved=true" ||
                    lines[19] != "SalesOrderWriteApproved=true" ||
                    lines[22] != "ItemMasterWritesApproved=false")
                    return Invalid("PACKAGED_PROFILE_APPROVAL_INVALID");
                customerCode = Extract(lines[20], "SalesOrderCustomerCode=");
                itemCode = Extract(lines[21], "SalesOrderItemCode=");
                if (customerCode == null || customerCode.Length == 0 || customerCode.Length > 15 ||
                    customerCode != customerCode.Trim() || customerCode.Any(char.IsControl) ||
                    !ItemCodeValidator.Normalize(itemCode).IsSuccess ||
                    itemCode != itemCode.Trim())
                    return Invalid("PACKAGED_PROFILE_SCOPE_INVALID");
                allItemReads = true;
            }
            return HostResult<PackagedLiveProfile>.Success(new PackagedLiveProfile(
                hostHash, companionHash, identifier, authorization.Value,
                allItemReads, allSalesOrderReads, customerCode, itemCode, allowedCompanies,
                allSalesOrderCreates, allSalesOrderModifications));
        }

        private static string Extract(string line, string prefix) =>
            line != null && line.StartsWith(prefix, StringComparison.Ordinal)
                ? line.Substring(prefix.Length) : null;

        private static bool IsSha256(string value) =>
            value != null && Regex.IsMatch(value, "^[0-9A-F]{64}$", RegexOptions.CultureInvariant);

        private static HostResult<PackagedLiveProfile> Invalid(string code) =>
            HostResult<PackagedLiveProfile>.Failure(new HostError(
                HostErrorCode.UnauthorizedLiveStartup,
                "Packaged live startup is not authorized.", code));
    }
}
