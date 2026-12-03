using System;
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
    internal static class PackagedLiveProfileLoader
    {
        public static bool Exists => File.Exists(PackagedLiveProfile.DefaultPath);

        public static HostResult<PackagedLiveProfile> Load()
        {
            string file = PackagedLiveProfile.DefaultPath;
            string directory = Path.GetDirectoryName(file);
            try
            {
                if (!File.Exists(file) || !Directory.Exists(directory) ||
                    !IsCurrentUserOnly(directory, true) || !IsCurrentUserOnly(file, false))
                    return Invalid("PACKAGED_PROFILE_ACCESS_INVALID");

                byte[] protectedBytes = File.ReadAllBytes(file);
                if (protectedBytes.Length == 0 || protectedBytes.Length > 8192)
                    return Invalid("PACKAGED_PROFILE_SIZE_INVALID");
                byte[] clearBytes = ProtectedData.Unprotect(
                    protectedBytes, null, DataProtectionScope.CurrentUser);
                string text;
                try { text = new UTF8Encoding(false, true).GetString(clearBytes); }
                finally { Array.Clear(clearBytes, 0, clearBytes.Length); }
                HostResult<PackagedLiveProfile> parsed = PackagedLiveProfile.Parse(text.Split('\n'));
                if (!parsed.IsSuccess) return parsed;

                string executable = Assembly.GetEntryAssembly().Location;
                if ((File.GetAttributes(executable) & FileAttributes.ReparsePoint) != 0)
                    return Invalid("PACKAGED_HOST_PATH_INVALID");
                using (var sha = SHA256.Create())
                using (var stream = File.OpenRead(executable))
                {
                    string actual = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
                    if (!string.Equals(actual, parsed.Value.HostSha256, StringComparison.Ordinal))
                        return Invalid("PACKAGED_HOST_DIGEST_MISMATCH");
                }
                return parsed;
            }
            catch (Exception exception) when (exception is IOException ||
                exception is UnauthorizedAccessException || exception is CryptographicException ||
                exception is DecoderFallbackException || exception is ArgumentException)
            {
                return Invalid("PACKAGED_PROFILE_UNREADABLE");
            }
        }

        private static bool IsCurrentUserOnly(string path, bool directory)
        {
            FileAttributes attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.ReparsePoint) != 0) return false;
            FileSystemSecurity security = directory
                ? (FileSystemSecurity)Directory.GetAccessControl(path)
                : File.GetAccessControl(path);
            SecurityIdentifier user = WindowsIdentity.GetCurrent().User;
            if (user == null || !security.AreAccessRulesProtected ||
                !security.GetOwner(typeof(SecurityIdentifier)).Equals(user)) return false;
            var rules = security.GetAccessRules(true, false, typeof(SecurityIdentifier))
                .Cast<FileSystemAccessRule>().ToArray();
            return rules.Length == 1 && rules[0].IdentityReference.Equals(user) &&
                   rules[0].AccessControlType == AccessControlType.Allow &&
                   (rules[0].FileSystemRights & FileSystemRights.FullControl) == FileSystemRights.FullControl;
        }

        private static HostResult<PackagedLiveProfile> Invalid(string code) =>
            HostResult<PackagedLiveProfile>.Failure(new HostError(
                HostErrorCode.UnauthorizedLiveStartup,
                "Packaged live startup is not authorized.", code));
    }
}
