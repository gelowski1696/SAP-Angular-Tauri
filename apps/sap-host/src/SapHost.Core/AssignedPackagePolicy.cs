using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace SapHost.Core
{
    public sealed class AssignedPackagePolicy
    {
        public const string FileName = "SapHost.AssignedPackage.policy";
        public const string AssignmentProperty = "B1AT_SCOPE";
        public const string AssignmentValue = "SALES_ORDER_WRITE";
        public const string ReportReadProperty = "B1AT_REPORTS";
        public const string ReportReadValue = "READ_ONLY";
        public const string CompanyPlaceholder = "SAP_ASSIGNED_COMPANY";
        public const string ItemPlaceholder = "RUNTIME_SCOPE";

        public static readonly string[] PayloadPaths =
        {
            "SapHost.App.exe", "SapHost.App.exe.config", "SapHost.Core.dll",
            "SapHost.Ipc.dll", "SapHost.Sdk.dll", "Assets/companion-menu.bmp",
            "companion/sap-b1-companion.exe"
        };

        private AssignedPackagePolicy(string expectedBuild, IDictionary<string, string> hashes)
        {
            ExpectedBuild = expectedBuild;
            FileHashes = new Dictionary<string, string>(hashes, StringComparer.Ordinal);
        }

        public string ExpectedBuild { get; }
        public IReadOnlyDictionary<string, string> FileHashes { get; }
        public string CompanionSha256 => FileHashes["companion/sap-b1-companion.exe"];

        public static bool AllowsAssignment(string databaseName, string value) =>
            databaseName != null &&
            Regex.IsMatch(databaseName, "^[A-Za-z0-9_]{1,128}$", RegexOptions.CultureInvariant) &&
            string.Equals(value, AssignmentValue, StringComparison.Ordinal);

        public static bool AllowsReportRead(string value) =>
            string.Equals(value, ReportReadValue, StringComparison.Ordinal);

        public static HostResult<AssignedPackagePolicy> Parse(IEnumerable<string> source)
        {
            string[] lines = source?.Select(line => line?.Trim()).ToArray();
            if (lines == null || lines.Length != PayloadPaths.Length + 4 ||
                lines[0] != "Mode=SAP_ASSIGNED_AUTO_V1" ||
                lines[2] != "AssignmentProperty=" + AssignmentProperty ||
                lines[3] != "AssignmentValue=" + AssignmentValue ||
                lines[1] == null || !lines[1].StartsWith("ExpectedBuild=", StringComparison.Ordinal))
                return Invalid();

            string build = lines[1].Substring("ExpectedBuild=".Length);
            if (!Regex.IsMatch(build, "^[0-9]{1,3}\\.[0-9]{1,3}\\.[0-9]{1,5}$",
                RegexOptions.CultureInvariant)) return Invalid();

            var hashes = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int index = 0; index < PayloadPaths.Length; index++)
            {
                string prefix = "FileSha256:" + PayloadPaths[index] + "=";
                string line = lines[index + 4];
                if (line == null || !line.StartsWith(prefix, StringComparison.Ordinal))
                    return Invalid();
                string digest = line.Substring(prefix.Length);
                if (!Regex.IsMatch(digest, "^[0-9A-F]{64}$", RegexOptions.CultureInvariant))
                    return Invalid();
                hashes.Add(PayloadPaths[index], digest);
            }
            return HostResult<AssignedPackagePolicy>.Success(new AssignedPackagePolicy(build, hashes));
        }

        private static HostResult<AssignedPackagePolicy> Invalid() =>
            HostResult<AssignedPackagePolicy>.Failure(new HostError(
                HostErrorCode.UnauthorizedLiveStartup,
                "The SAP-assigned package policy is invalid.",
                "ASSIGNED_PACKAGE_POLICY_INVALID"));
    }
}
