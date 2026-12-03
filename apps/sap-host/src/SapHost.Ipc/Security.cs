using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

namespace SapHost.Ipc
{
    public static class IpcAuthentication
    {
        public static byte[] CreateSecret(int bytes = 32)
        {
            if (bytes < 32)
            {
                throw new ArgumentOutOfRangeException(nameof(bytes));
            }

            return RandomBytes(bytes);
        }

        public static string CreateNonce()
        {
            return Convert.ToBase64String(RandomBytes(24));
        }

        private static byte[] RandomBytes(int bytes)
        {
            var value = new byte[bytes];
            using (RandomNumberGenerator generator = RandomNumberGenerator.Create())
            {
                generator.GetBytes(value);
            }

            return value;
        }

        public static string Proof(byte[] secret, string purpose)
        {
            if (secret == null || secret.Length < 32 || string.IsNullOrEmpty(purpose))
            {
                throw new ArgumentException("Authentication inputs are invalid.");
            }

            using (var hmac = new HMACSHA256(secret))
            {
                return Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(purpose)));
            }
        }

        public static bool VerifyProof(byte[] secret, string purpose, string supplied)
        {
            byte[] expected;
            byte[] actual;
            try
            {
                expected = Convert.FromBase64String(Proof(secret, purpose));
                actual = Convert.FromBase64String(supplied ?? string.Empty);
            }
            catch (FormatException)
            {
                return false;
            }

            if (expected.Length != actual.Length)
            {
                return false;
            }

            int difference = 0;
            for (int index = 0; index < expected.Length; index++)
            {
                difference |= expected[index] ^ actual[index];
            }

            return difference == 0;
        }
    }

    public static class PipeSecurityFactory
    {
        public static PipeSecurity CreateCurrentUserOnly()
        {
            SecurityIdentifier user = WindowsIdentity.GetCurrent().User;
            if (user == null)
            {
                throw new InvalidOperationException("Current Windows user SID is unavailable.");
            }

            var security = new PipeSecurity();
            security.SetOwner(user);
            security.SetAccessRuleProtection(true, false);
            security.AddAccessRule(new PipeAccessRule(
                user,
                PipeAccessRights.ReadWrite | PipeAccessRights.CreateNewInstance,
                AccessControlType.Allow));
            security.AddAccessRule(new PipeAccessRule(
                new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
                PipeAccessRights.FullControl,
                AccessControlType.Deny));
            security.AddAccessRule(new PipeAccessRule(
                new SecurityIdentifier(WellKnownSidType.AnonymousSid, null),
                PipeAccessRights.FullControl,
                AccessControlType.Deny));
            return security;
        }

        public static string CurrentUserSid()
        {
            SecurityIdentifier user = WindowsIdentity.GetCurrent().User;
            return user?.Value ?? throw new InvalidOperationException("Current Windows user SID is unavailable.");
        }

        public static string AuthenticationId()
        {
            return TokenInspector.GetAuthenticationId(WindowsIdentity.GetCurrent().Token);
        }

        public static void VerifyClient(NamedPipeServerStream pipe, string expectedSid, string expectedAuthenticationId)
        {
            if (pipe == null || !pipe.IsConnected)
            {
                throw new UnauthorizedAccessException("IPC_CLIENT_NOT_CONNECTED");
            }

            uint processId;
            if (!NativeMethods.GetNamedPipeClientProcessId(pipe.SafePipeHandle.DangerousGetHandle(), out processId) || processId == 0)
            {
                throw new UnauthorizedAccessException("IPC_REMOTE_CLIENT_REJECTED");
            }

            string clientSid = null;
            string clientAuthenticationId = null;
            pipe.RunAsClient(() =>
            {
                using (WindowsIdentity identity = WindowsIdentity.GetCurrent(true))
                {
                    clientSid = identity.User?.Value;
                    clientAuthenticationId = TokenInspector.GetAuthenticationId(identity.Token);
                }
            });

            if (!string.Equals(clientSid, expectedSid, StringComparison.Ordinal) ||
                !string.Equals(clientAuthenticationId, expectedAuthenticationId, StringComparison.Ordinal))
            {
                throw new UnauthorizedAccessException("IPC_LOGON_SESSION_REJECTED");
            }
        }
    }

    internal static class TokenInspector
    {
        public static string GetAuthenticationId(IntPtr token)
        {
            int required;
            NativeMethods.GetTokenInformation(token, 10, IntPtr.Zero, 0, out required);
            IntPtr buffer = Marshal.AllocHGlobal(required);
            try
            {
                if (!NativeMethods.GetTokenInformation(token, 10, buffer, required, out required))
                {
                    throw new InvalidOperationException("Windows token statistics are unavailable.");
                }

                var statistics = (TokenStatistics)Marshal.PtrToStructure(buffer, typeof(TokenStatistics));
                return statistics.AuthenticationId.HighPart.ToString("X8") +
                       statistics.AuthenticationId.LowPart.ToString("X8");
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Luid
    {
        public uint LowPart;
        public int HighPart;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct TokenStatistics
    {
        public Luid TokenId;
        public Luid AuthenticationId;
        public long ExpirationTime;
        public int TokenType;
        public int ImpersonationLevel;
        public uint DynamicCharged;
        public uint DynamicAvailable;
        public uint GroupCount;
        public uint PrivilegeCount;
        public Luid ModifiedId;
    }

    internal static class NativeMethods
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetNamedPipeClientProcessId(IntPtr pipe, out uint clientProcessId);

        [DllImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetTokenInformation(
            IntPtr tokenHandle,
            int tokenInformationClass,
            IntPtr tokenInformation,
            int tokenInformationLength,
            out int returnLength);
    }

    public sealed class BootstrapDescriptor
    {
        public string ProtocolVersion { get; set; }
        public string PipeName { get; set; }
        public string HostInstance { get; set; }
        public string RuntimeMode { get; set; }
        public long SessionGeneration { get; set; }
        public string Secret { get; set; }
        public long ExpiresAtEpochMs { get; set; }
    }

    public sealed class BootstrapStore : IDisposable
    {
        private readonly string path;
        private readonly Dictionary<string, object> document;
        private bool disposed;

        private BootstrapStore(string path, Dictionary<string, object> document)
        {
            this.path = path;
            this.document = document;
        }

        public string Path => path;

        public static string DefaultDirectory => System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SapB1AngularTauri",
            "bootstrap");

        public static BootstrapStore Write(BootstrapDescriptor descriptor, string testDirectory = null)
        {
            if (descriptor == null || string.IsNullOrWhiteSpace(descriptor.HostInstance))
            {
                throw new ArgumentException("Bootstrap descriptor is invalid.", nameof(descriptor));
            }

            string directory = testDirectory ?? DefaultDirectory;
            Directory.CreateDirectory(directory);
            ApplyDirectorySecurity(directory);
            string path = System.IO.Path.Combine(directory, descriptor.HostInstance + ".json");
            var document = new Dictionary<string, object>
            {
                { "protocolVersion", descriptor.ProtocolVersion },
                { "pipeName", descriptor.PipeName },
                { "hostInstance", descriptor.HostInstance },
                { "runtimeMode", descriptor.RuntimeMode },
                { "sessionGeneration", descriptor.SessionGeneration },
                { "secret", descriptor.Secret },
                { "expiresAtEpochMs", descriptor.ExpiresAtEpochMs }
            };
            var security = CurrentUserFileSecurity();
            WriteProtectedFile(path, StrictJson.Serialize(document), security);
            return new BootstrapStore(path, document);
        }

        public void RefreshExpiry()
        {
            if (disposed)
            {
                throw new ObjectDisposedException(nameof(BootstrapStore));
            }

            document["expiresAtEpochMs"] = DateTimeOffset.UtcNow.AddMinutes(10).ToUnixTimeMilliseconds();
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                WriteProtectedFile(temporary, StrictJson.Serialize(document), CurrentUserFileSecurity());
                File.Replace(temporary, path, null);
            }
            finally
            {
                if (File.Exists(temporary))
                {
                    File.Delete(temporary);
                }
            }
        }

        public static string GetFileSddl(string path)
        {
            return File.GetAccessControl(path).GetSecurityDescriptorSddlForm(AccessControlSections.All);
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }

        private static FileSystemAccessRule CurrentUserRule(FileSystemRights rights)
        {
            SecurityIdentifier user = WindowsIdentity.GetCurrent().User;
            if (user == null)
            {
                throw new InvalidOperationException("Current Windows user SID is unavailable.");
            }

            return new FileSystemAccessRule(user, rights, AccessControlType.Allow);
        }

        private static void ApplyDirectorySecurity(string directory)
        {
            var security = new DirectorySecurity();
            security.SetAccessRuleProtection(true, false);
            security.SetOwner(WindowsIdentity.GetCurrent().User);
            security.AddAccessRule(CurrentUserRule(FileSystemRights.FullControl));
            Directory.SetAccessControl(directory, security);
        }

        private static FileSecurity CurrentUserFileSecurity()
        {
            var security = new FileSecurity();
            security.SetAccessRuleProtection(true, false);
            security.SetOwner(WindowsIdentity.GetCurrent().User);
            security.AddAccessRule(CurrentUserRule(FileSystemRights.FullControl));
            return security;
        }

        private static void WriteProtectedFile(string file, string json, FileSecurity security)
        {
            byte[] bytes = new UTF8Encoding(false).GetBytes(json);
            using (var stream = new FileStream(
                file, FileMode.CreateNew, FileSystemRights.Write, FileShare.None,
                4096, FileOptions.None, security))
            {
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush();
            }
        }
    }
}
