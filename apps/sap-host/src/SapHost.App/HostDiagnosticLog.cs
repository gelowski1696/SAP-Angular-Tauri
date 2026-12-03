using System;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;

namespace SapHost.App
{
    internal sealed class HostDiagnosticLog : IDisposable
    {
        private readonly StreamWriter writer;

        private HostDiagnosticLog(StreamWriter writer) { this.writer = writer; }

        public TextWriter Writer => TextWriter.Synchronized(writer);

        public static HostDiagnosticLog Open()
        {
            SecurityIdentifier user = WindowsIdentity.GetCurrent().User;
            if (user == null) throw new UnauthorizedAccessException("Windows user unavailable.");
            string path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "SapB1AngularTauri", "logs");
            var directorySecurity = new DirectorySecurity();
            directorySecurity.SetAccessRuleProtection(true, false);
            directorySecurity.SetOwner(user);
            directorySecurity.AddAccessRule(new FileSystemAccessRule(
                user, FileSystemRights.FullControl, AccessControlType.Allow));
            if (!Directory.Exists(path)) Directory.CreateDirectory(path, directorySecurity);
            var actual = Directory.GetAccessControl(path);
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0 ||
                !actual.AreAccessRulesProtected ||
                !actual.GetOwner(typeof(SecurityIdentifier)).Equals(user))
                throw new UnauthorizedAccessException("Diagnostic log directory is untrusted.");
            var rules = actual.GetAccessRules(true, false, typeof(SecurityIdentifier));
            if (rules.Count != 1 ||
                !rules[0].IdentityReference.Equals(user) ||
                ((FileSystemAccessRule)rules[0]).AccessControlType != AccessControlType.Allow ||
                (((FileSystemAccessRule)rules[0]).FileSystemRights & FileSystemRights.FullControl) != FileSystemRights.FullControl)
                throw new UnauthorizedAccessException("Diagnostic log directory is not current-user only.");

            string file = Path.Combine(path, "host-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") +
                "-" + Guid.NewGuid().ToString("N") + ".log");
            var fileSecurity = new FileSecurity();
            fileSecurity.SetAccessRuleProtection(true, false);
            fileSecurity.SetOwner(user);
            fileSecurity.AddAccessRule(new FileSystemAccessRule(
                user, FileSystemRights.FullControl, AccessControlType.Allow));
            var stream = new FileStream(file, FileMode.CreateNew, FileSystemRights.Write,
                FileShare.Read, 4096, FileOptions.None, fileSecurity);
            var writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
            writer.WriteLine("SAP B1 Companion host; UTC=" + DateTime.UtcNow.ToString("O"));
            return new HostDiagnosticLog(writer);
        }

        public void Dispose() { writer.Dispose(); }
    }
}
