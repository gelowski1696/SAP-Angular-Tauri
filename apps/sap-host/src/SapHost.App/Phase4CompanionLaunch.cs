using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using SapHost.Core;

namespace SapHost.App
{
    internal sealed class Phase4LaunchAuthorization
    {
        private Phase4LaunchAuthorization(CompanionExecutablePolicy policy) { Policy = policy; }
        public CompanionExecutablePolicy Policy { get; }

        public static Phase4LaunchAuthorization FromPackagedProfile(PackagedLiveProfile profile)
        {
            if (profile == null) return null;
            try
            {
                var policy = CompanionExecutablePolicy.ForStagedPackage(
                    AppDomain.CurrentDomain.BaseDirectory, profile.CompanionSha256);
                policy.Verify();
                return new Phase4LaunchAuthorization(policy);
            }
            catch (Exception) { return null; }
        }

        public static Phase4LaunchAuthorization FromAssignedPackage(AssignedPackagePolicy policy)
        {
            if (policy == null) return null;
            try
            {
                var executable = CompanionExecutablePolicy.ForStagedPackage(
                    AppDomain.CurrentDomain.BaseDirectory, policy.CompanionSha256);
                executable.Verify();
                return new Phase4LaunchAuthorization(executable);
            }
            catch (Exception) { return null; }
        }

        public static Phase4LaunchAuthorization Load()
        {
            HostResult<LiveTestAuthorization> live = LiveTestConfigurationLoader.Load();
            if (!live.IsSuccess || !live.Value.TemporaryMenuApproved) return null;
            string[] approvalLines =
            {
                "Mode=PHASE4A_MENU_LIVE",
                "ExpectedCompany=" + live.Value.ExpectedCompany,
                "ExpectedItemCode=" + live.Value.ExpectedItemCode,
                "UiDiAttachmentApproved=true",
                "TemporaryMenuApproved=true",
                "CompanionLaunchApproved=true",
                "LocalAuthenticatedIpcApproved=true",
                "ReadOnlyItemApproved=true",
                "TemporaryMenuRemovalApproved=true"
            };
            string baseDirectory = AppDomain.CurrentDomain.BaseDirectory;
            string developmentFile = Path.Combine(baseDirectory, "SapHost.Phase4.local.config");
            string packageFile = Path.Combine(baseDirectory, "SapHost.Phase4B.local.config");
            if (File.Exists(packageFile)) return null;
            string file = developmentFile;
            if (!File.Exists(file)) return null;
            string[] lines;
            try { lines = File.ReadAllLines(file).Select(value => value.Trim()).ToArray(); }
            catch (Exception) { return null; }
            if (lines.Length != approvalLines.Length + 2) return null;
            for (int index = 0; index < approvalLines.Length; index++)
                if (!string.Equals(lines[index], approvalLines[index], StringComparison.Ordinal)) return null;
            const int hashIndex = 10;
            if (!lines[9].StartsWith("WorkspaceRoot=", StringComparison.Ordinal) ||
                !lines[hashIndex].StartsWith("CompanionSha256=", StringComparison.Ordinal)) return null;
            try
            {
                var policy = new CompanionExecutablePolicy(
                    lines[9].Substring(14), lines[hashIndex].Substring(16));
                policy.Verify();
                return new Phase4LaunchAuthorization(policy);
            }
            catch (Exception) { return null; }
        }
    }

    internal sealed class CompanionProcessStarter : ICompanionProcessStarter
    {
        public ICompanionProcess Start(string executable, string hostInstance, long sessionGeneration)
        {
            var info = new ProcessStartInfo(executable)
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(executable),
                CreateNoWindow = false,
                WindowStyle = ProcessWindowStyle.Normal
            };
            info.EnvironmentVariables.Clear();
            foreach (string name in new[] { "SystemRoot", "WINDIR", "USERPROFILE", "LOCALAPPDATA", "APPDATA", "TEMP", "TMP" })
            {
                string value = Environment.GetEnvironmentVariable(name);
                if (!string.IsNullOrEmpty(value)) info.EnvironmentVariables[name] = value;
            }
            info.EnvironmentVariables["SAP_B1_COMPANION_HOST_INSTANCE"] = hostInstance;
            info.EnvironmentVariables["SAP_B1_COMPANION_SESSION_GENERATION"] =
                sessionGeneration.ToString(CultureInfo.InvariantCulture);
            Process process = Process.Start(info);
            if (process == null) throw new InvalidOperationException("Companion process was not created.");
            process.EnableRaisingEvents = true;
            return new CompanionProcessHandle(process);
        }

        private sealed class CompanionProcessHandle : ICompanionProcess
        {
            private readonly Process process;
            public CompanionProcessHandle(Process process) { this.process = process; }
            public bool HasExited => process.HasExited;
            public event EventHandler Exited
            {
                add { process.Exited += value; }
                remove { process.Exited -= value; }
            }
            public void Dispose() { process.Dispose(); }
        }
    }

    internal sealed class MenuLaunchSink : ICompanionLauncher
    {
        public ICompanionLauncher Target { get; set; }
        public void RequestOpen() { Target?.RequestOpen(); }
    }
}
