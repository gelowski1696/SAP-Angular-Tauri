using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading.Tasks;

namespace SapHost.Core
{
    public enum CompanionProcessState
    {
        NotRunning, Launching, Running, Failed, Exited, ShuttingDown
    }

    public interface ICompanionProcess : IDisposable
    {
        bool HasExited { get; }
        event EventHandler Exited;
    }

    public interface ICompanionProcessStarter
    {
        ICompanionProcess Start(string executable, string hostInstance, long sessionGeneration);
    }

    // Both layouts are fixed. The digest is pinned by a separate local launch approval.
    public sealed class CompanionExecutablePolicy
    {
        private const string WorkspaceRelativePath = @"apps\desktop\src-tauri\target\release\sap-b1-companion.exe";
        private const string PackageRelativePath = @"companion\sap-b1-companion.exe";
        private readonly string trustedRoot;
        private readonly string relativePath;
        private readonly string expectedSha256;

        public CompanionExecutablePolicy(string workspaceRoot, string expectedSha256)
            : this(workspaceRoot, WorkspaceRelativePath, expectedSha256)
        {
        }

        public static CompanionExecutablePolicy ForStagedPackage(string hostDirectory, string expectedSha256)
        {
            return new CompanionExecutablePolicy(hostDirectory, PackageRelativePath, expectedSha256);
        }

        private CompanionExecutablePolicy(string root, string fixedRelativePath, string expectedSha256)
        {
            if (string.IsNullOrWhiteSpace(root) || !Path.IsPathRooted(root))
                throw new ArgumentException("An absolute root is required.", nameof(root));
            if (expectedSha256 == null || expectedSha256.Length != 64 || !IsHex(expectedSha256))
                throw new ArgumentException("A SHA-256 digest is required.", nameof(expectedSha256));
            trustedRoot = Path.GetFullPath(root);
            relativePath = fixedRelativePath;
            this.expectedSha256 = expectedSha256.ToUpperInvariant();
        }

        public string ExpectedPath => Path.GetFullPath(Path.Combine(trustedRoot, relativePath));

        public string Verify()
        {
            string path = ExpectedPath;
            if (!File.Exists(path)) throw new FileNotFoundException("Companion Release artifact is missing.");
            for (string directory = Path.GetDirectoryName(path); directory != null;
                 directory = Path.GetDirectoryName(directory.TrimEnd(Path.DirectorySeparatorChar)))
            {
                if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidOperationException("Companion executable directory is a reparse point.");
                if (string.Equals(directory.TrimEnd(Path.DirectorySeparatorChar),
                    trustedRoot.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)) break;
            }
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("Companion executable is a reparse point.");
            using (var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var hash = SHA256.Create())
            {
                string actual = BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "");
                if (!string.Equals(actual, expectedSha256, StringComparison.Ordinal))
                    throw new InvalidOperationException("Companion executable hash mismatch.");
            }
            return path;
        }

        private static bool IsHex(string text)
        {
            foreach (char character in text)
                if (!Uri.IsHexDigit(character)) return false;
            return true;
        }
    }

    public sealed class CompanionLaunchCoordinator : ICompanionLauncher, IDisposable
    {
        private readonly object gate = new object();
        private readonly CompanionExecutablePolicy policy;
        private readonly ICompanionProcessStarter starter;
        private readonly Func<bool> sessionIsCurrent;
        private readonly string hostInstance;
        private readonly long sessionGeneration;
        private readonly Action<string> report;
        private ICompanionProcess process;
        private CompanionProcessState state = CompanionProcessState.NotRunning;
        private string diagnosticCode;

        public CompanionLaunchCoordinator(CompanionExecutablePolicy policy,
            ICompanionProcessStarter starter, Func<bool> sessionIsCurrent,
            string hostInstance, long sessionGeneration, Action<string> report = null)
        {
            this.policy = policy ?? throw new ArgumentNullException(nameof(policy));
            this.starter = starter ?? throw new ArgumentNullException(nameof(starter));
            this.sessionIsCurrent = sessionIsCurrent ?? throw new ArgumentNullException(nameof(sessionIsCurrent));
            if (string.IsNullOrWhiteSpace(hostInstance) || sessionGeneration <= 0)
                throw new ArgumentException("A host instance and generation are required.");
            this.hostInstance = hostInstance;
            this.sessionGeneration = sessionGeneration;
            this.report = report ?? (_ => { });
        }

        public CompanionProcessState State { get { lock (gate) return state; } }
        public string DiagnosticCode { get { lock (gate) return diagnosticCode; } }

        // Called on the SAP STA. The only work here is a bounded state transition and queueing.
        public void RequestOpen()
        {
            lock (gate)
            {
                if (state == CompanionProcessState.ShuttingDown ||
                    state == CompanionProcessState.Launching ||
                    state == CompanionProcessState.Running) return;
                if (!sessionIsCurrent()) { diagnosticCode = "COMPANION_SESSION_INVALID"; return; }
                state = CompanionProcessState.Launching;
                diagnosticCode = null;
                Task.Run((Action)LaunchWorker);
            }
        }

        private void LaunchWorker()
        {
            ICompanionProcess started = null;
            bool verifiedExecutable = false;
            try
            {
                if (!sessionIsCurrent()) { Fail("COMPANION_SESSION_INVALID"); return; }
                string path = policy.Verify();
                verifiedExecutable = true;
                if (!sessionIsCurrent()) { Fail("COMPANION_SESSION_INVALID"); return; }
                lock (gate) if (state == CompanionProcessState.ShuttingDown) return;
                started = starter.Start(path, hostInstance, sessionGeneration);
                if (started == null) throw new InvalidOperationException("Process start returned no handle.");
                lock (gate)
                {
                    if (state == CompanionProcessState.ShuttingDown)
                    {
                        started.Dispose();
                        return;
                    }
                    process = started;
                    started.Exited += OnExited;
                    state = started.HasExited ? CompanionProcessState.Exited : CompanionProcessState.Running;
                    Report(state == CompanionProcessState.Running ?
                        "Companion launch: PASS." : "Companion launch: EXITED_DURING_STARTUP.");
                    if (state == CompanionProcessState.Exited) ReleaseProcess();
                }
            }
            catch (Exception exception)
            {
                started?.Dispose();
                Fail(!verifiedExecutable
                    ? (exception is FileNotFoundException ? "COMPANION_EXECUTABLE_MISSING" : "COMPANION_EXECUTABLE_UNTRUSTED")
                    : "COMPANION_PROCESS_START_FAILED");
            }
        }

        private void Fail(string code)
        {
            lock (gate)
            {
                if (state == CompanionProcessState.ShuttingDown) return;
                state = CompanionProcessState.Failed;
                diagnosticCode = code;
                Report("Companion launch: FAIL (" + code + ").");
            }
        }

        private void OnExited(object sender, EventArgs args)
        {
            lock (gate)
            {
                if (state != CompanionProcessState.ShuttingDown) state = CompanionProcessState.Exited;
                Report("Companion process: EXITED.");
                ReleaseProcess();
            }
        }

        private void ReleaseProcess()
        {
            if (process == null) return;
            process.Exited -= OnExited;
            process.Dispose();
            process = null;
        }

        public void Invalidate()
        {
            lock (gate)
            {
                state = CompanionProcessState.ShuttingDown;
                diagnosticCode = "COMPANION_SESSION_INVALID";
                ReleaseProcess(); // Never terminate the companion; IPC loss makes it LIVE DISCONNECTED.
            }
        }

        public void Dispose() => Invalidate();

        private void Report(string message)
        {
            try { report(message); }
            catch (Exception) { /* Reporting must never break process ownership. */ }
        }
    }
}
