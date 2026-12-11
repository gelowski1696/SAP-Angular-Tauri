using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using SapHost.Core;

namespace SapHost.App
{
    internal static class AssignedPackagePolicyLoader
    {
        public static bool Exists => File.Exists(Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory, AssignedPackagePolicy.FileName));

        public static HostResult<AssignedPackagePolicy> Load()
        {
            try
            {
                string installed = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory)
                    .TrimEnd(Path.DirectorySeparatorChar);
                string addOnsRoot = TrustedAddOnsRoot(installed);
                if (addOnsRoot == null) return Invalid("ASSIGNED_PACKAGE_LOCATION_INVALID");
                for (string directory = installed; ; directory = Path.GetDirectoryName(directory))
                {
                    if (!TrustedAcl(directory, true))
                        return Invalid("ASSIGNED_PACKAGE_ACL_INVALID");
                    if (string.Equals(directory, addOnsRoot, StringComparison.OrdinalIgnoreCase)) break;
                }

                string policyPath = Path.Combine(installed, AssignedPackagePolicy.FileName);
                if (!TrustedAcl(policyPath, false))
                    return Invalid("ASSIGNED_PACKAGE_ACL_INVALID");
                byte[] bytes = File.ReadAllBytes(policyPath);
                if (bytes.Length == 0 || bytes.Length > 4096)
                    return Invalid("ASSIGNED_PACKAGE_POLICY_INVALID");
                string text = new UTF8Encoding(false, true).GetString(bytes);
                HostResult<AssignedPackagePolicy> parsed = AssignedPackagePolicy.Parse(
                    text.TrimEnd('\r', '\n').Split('\n'));
                if (!parsed.IsSuccess) return parsed;

                string entryAssembly = Path.GetFullPath(Assembly.GetEntryAssembly().Location);
                if (!string.Equals(entryAssembly, Path.Combine(installed, "SapHost.App.exe"),
                    StringComparison.OrdinalIgnoreCase))
                    return Invalid("ASSIGNED_PACKAGE_LOCATION_INVALID");
                foreach (string relative in AssignedPackagePolicy.PayloadPaths)
                {
                    string path = Path.GetFullPath(Path.Combine(installed, relative.Replace('/', '\\')));
                    string subdirectory = Path.GetDirectoryName(path);
                    if (!string.Equals(subdirectory, installed, StringComparison.OrdinalIgnoreCase) &&
                        !TrustedAcl(subdirectory, true))
                        return Invalid("ASSIGNED_PACKAGE_ACL_INVALID");
                    if (!TrustedAcl(path, false))
                        return Invalid("ASSIGNED_PACKAGE_ACL_INVALID");
                    using (var stream = File.OpenRead(path))
                    using (var sha = SHA256.Create())
                    {
                        string actual = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
                        if (!string.Equals(actual, parsed.Value.FileHashes[relative],
                            StringComparison.Ordinal))
                            return Invalid("ASSIGNED_PACKAGE_DIGEST_MISMATCH");
                    }
                }
                return parsed;
            }
            catch (Exception exception) when (exception is IOException ||
                exception is UnauthorizedAccessException || exception is ArgumentException ||
                exception is DecoderFallbackException || exception is CryptographicException ||
                exception is System.Security.SecurityException)
            {
                return Invalid("ASSIGNED_PACKAGE_UNREADABLE");
            }
        }

        private static string TrustedAddOnsRoot(string directory)
        {
            foreach (Process process in Process.GetProcessesByName("SAP Business One"))
            {
                using (process)
                {
                    try
                    {
                        string client = Path.GetFullPath(process.MainModule.FileName);
                        if (!string.Equals(Path.GetFileName(client), "SAP Business One.exe",
                            StringComparison.OrdinalIgnoreCase)) continue;
                        string root = Path.Combine(Path.GetDirectoryName(client), "AddOns")
                            .TrimEnd(Path.DirectorySeparatorChar);
                        if (directory.StartsWith(root + Path.DirectorySeparatorChar,
                            StringComparison.OrdinalIgnoreCase)) return root;
                    }
                    catch (Exception exception) when (exception is Win32Exception ||
                        exception is InvalidOperationException ||
                        exception is UnauthorizedAccessException) { }
                }
            }
            foreach (Environment.SpecialFolder folder in new[]
            {
                Environment.SpecialFolder.ProgramFiles,
                Environment.SpecialFolder.ProgramFilesX86
            })
            {
                string programFiles = Environment.GetFolderPath(folder);
                if (string.IsNullOrWhiteSpace(programFiles)) continue;
                string root = Path.GetFullPath(Path.Combine(programFiles,
                    "SAP", "SAP Business One", "AddOns"))
                    .TrimEnd(Path.DirectorySeparatorChar);
                if (directory.StartsWith(root + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase)) return root;
            }
            return null;
        }

        private static bool TrustedAcl(string path, bool directory)
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) return false;
            FileSystemSecurity acl = directory
                ? (FileSystemSecurity)Directory.GetAccessControl(path)
                : File.GetAccessControl(path);
            SecurityIdentifier user = WindowsIdentity.GetCurrent().User;
            if (user == null) return false;
            var allowed = new HashSet<string>(StringComparer.Ordinal)
            {
                user.Value,
                new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null).Value,
                new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null).Value,
                new SecurityIdentifier(WellKnownSidType.CreatorOwnerSid, null).Value,
                new NTAccount("NT SERVICE", "TrustedInstaller")
                    .Translate(typeof(SecurityIdentifier)).Value
            };
            if (!allowed.Contains(acl.GetOwner(typeof(SecurityIdentifier)).Value)) return false;
            FileSystemRights write = FileSystemRights.Write | FileSystemRights.Delete |
                FileSystemRights.DeleteSubdirectoriesAndFiles |
                FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership;
            return acl.GetAccessRules(true, true, typeof(SecurityIdentifier))
                .Cast<FileSystemAccessRule>().All(rule =>
                    rule.AccessControlType != AccessControlType.Allow ||
                    (rule.FileSystemRights & write) == 0 ||
                    allowed.Contains(rule.IdentityReference.Value));
        }

        private static HostResult<AssignedPackagePolicy> Invalid(string code) =>
            HostResult<AssignedPackagePolicy>.Failure(new HostError(
                HostErrorCode.UnauthorizedLiveStartup,
                "The SAP-assigned package cannot start.", code));
    }
}
