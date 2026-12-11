using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace SapHost.Core
{
    public sealed class LiveTestAuthorization
    {
        public const string ConfigurationFileName = "SapHost.LiveTest.local.config";
        public const string RequiredMode = "PHASE2B_LIVE_TEST";
        private LiveTestAuthorization(string expectedCompany, string expectedItemCode,
            string expectedBuild, bool temporaryMenuApproved)
        {
            ExpectedCompany = expectedCompany;
            ExpectedItemCode = expectedItemCode;
            ExpectedBuild = expectedBuild;
            TemporaryMenuApproved = temporaryMenuApproved;
        }

        public string ExpectedCompany { get; }

        public string ExpectedItemCode { get; }

        public string ExpectedBuild { get; }

        public string ExpectedSdkVersion => ExpectedBuild.Replace(".", string.Empty);

        public bool TemporaryMenuApproved { get; }

        public static LiveTestAuthorization ForAssignedPackage(AssignedPackagePolicy policy)
        {
            if (policy == null) throw new ArgumentNullException(nameof(policy));
            return new LiveTestAuthorization(
                AssignedPackagePolicy.CompanyPlaceholder,
                AssignedPackagePolicy.ItemPlaceholder,
                policy.ExpectedBuild,
                true);
        }

        public static HostResult<LiveTestAuthorization> Parse(IEnumerable<string> lines)
        {
            if (lines == null)
            {
                return Invalid("LIVE_TEST_CONFIG_MISSING");
            }

            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            var allowedKeys = new HashSet<string>(StringComparer.Ordinal)
            {
                "Mode",
                "ExpectedCompany",
                "ExpectedItemCode",
                "ExpectedBuild",
                "LiveAttachmentApproved",
                "SapUserPermissionsConfirmed",
                "SapLicensingConfirmed",
                "StartupProcedureConfirmed",
                "ItemReadApproved",
                "TemporaryMenuApproved"
            };

            foreach (string rawLine in lines)
            {
                string line = rawLine?.Trim();
                if (string.IsNullOrEmpty(line) || line.StartsWith("#", StringComparison.Ordinal))
                {
                    continue;
                }

                int separator = line.IndexOf('=');
                if (separator <= 0 || separator == line.Length - 1)
                {
                    return Invalid("LIVE_TEST_CONFIG_MALFORMED");
                }

                string key = line.Substring(0, separator).Trim();
                string value = line.Substring(separator + 1).Trim();
                if (!allowedKeys.Contains(key))
                {
                    return Invalid("LIVE_TEST_CONFIG_UNKNOWN_KEY");
                }

                if (values.ContainsKey(key))
                {
                    return Invalid("LIVE_TEST_CONFIG_DUPLICATE_KEY");
                }

                values.Add(key, value);
            }

            string company;
            string itemCode;
            string build;
            if (!HasExact(values, "Mode", RequiredMode) ||
                !values.TryGetValue("ExpectedCompany", out company) ||
                !Regex.IsMatch(company, "^[A-Za-z0-9_]{1,128}$", RegexOptions.CultureInvariant) ||
                !values.TryGetValue("ExpectedItemCode", out itemCode) ||
                !ItemCodeValidator.Normalize(itemCode).IsSuccess ||
                !string.Equals(itemCode, itemCode.Trim(), StringComparison.Ordinal) ||
                !values.TryGetValue("ExpectedBuild", out build) ||
                !Regex.IsMatch(build, "^[0-9]{1,3}\\.[0-9]{1,3}\\.[0-9]{1,5}$", RegexOptions.CultureInvariant))
            {
                return Invalid("LIVE_TEST_CONFIG_ALLOWLIST_MISMATCH");
            }

            string[] requiredApprovals =
            {
                "LiveAttachmentApproved",
                "SapUserPermissionsConfirmed",
                "SapLicensingConfirmed",
                "StartupProcedureConfirmed",
                "ItemReadApproved"
            };
            foreach (string key in requiredApprovals)
            {
                if (!TryGetBoolean(values, key, out bool approved) || !approved)
                {
                    return Invalid("LIVE_TEST_CONFIG_APPROVAL_MISSING");
                }
            }

            if (!TryGetBoolean(values, "TemporaryMenuApproved", out bool menuApproved))
            {
                return Invalid("LIVE_TEST_CONFIG_MENU_APPROVAL_INVALID");
            }

            return HostResult<LiveTestAuthorization>.Success(new LiveTestAuthorization(
                company, itemCode, build, menuApproved));
        }

        private static bool HasExact(IReadOnlyDictionary<string, string> values, string key, string expected)
        {
            return values.TryGetValue(key, out string actual) &&
                   string.Equals(actual, expected, StringComparison.Ordinal);
        }

        private static bool TryGetBoolean(
            IReadOnlyDictionary<string, string> values,
            string key,
            out bool parsed)
        {
            parsed = false;
            return values.TryGetValue(key, out string value) && bool.TryParse(value, out parsed);
        }

        private static HostResult<LiveTestAuthorization> Invalid(string diagnosticCode)
        {
            return HostResult<LiveTestAuthorization>.Failure(new HostError(
                HostErrorCode.UnauthorizedLiveStartup,
                "Live SAP startup is not authorized.",
                diagnosticCode));
        }
    }
}
