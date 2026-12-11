using System;
using System.IO;
using SapHost.Core;

namespace SapHost.App
{
    internal static class Program
    {
        private const string AddonIdentifierEnvironmentVariable = "SAP_B1_ADDON_IDENTIFIER";

        [STAThread]
        private static int Main(string[] args)
        {
#if SAP_HOST_WINDOWLESS
            try
            {
                using (HostDiagnosticLog log = HostDiagnosticLog.Open())
                {
                    Console.SetOut(log.Writer);
                    Console.SetError(log.Writer);
                    return Run(args);
                }
            }
            catch (IOException) { return (int)HostExitCode.UnauthorizedLiveStartup; }
            catch (UnauthorizedAccessException) { return (int)HostExitCode.UnauthorizedLiveStartup; }
#else
            return Run(args);
#endif
        }

        private static int Run(string[] args)
        {
            StartupParseResult parsed = StartupParser.Parse(args);
            if (!parsed.IsSuccess)
            {
                Console.Error.WriteLine($"Startup rejected ({parsed.Error.DiagnosticCode}).");
                return (int)HostExitCode.InvalidArguments;
            }

            if (parsed.Request.Mode == StartupMode.OfflineSelfTest)
            {
                return OfflineSelfTest.Run();
            }
            if (parsed.Request.Mode == StartupMode.OfflineProfileCheck)
            {
                if (AssignedPackagePolicyLoader.Exists)
                {
                    HostResult<AssignedPackagePolicy> assigned = AssignedPackagePolicyLoader.Load();
                    if (!assigned.IsSuccess ||
                        Phase4LaunchAuthorization.FromAssignedPackage(assigned.Value) == null)
                    {
                        Console.Error.WriteLine("Assigned package offline verification: FAIL.");
                        return (int)HostExitCode.UnauthorizedLiveStartup;
                    }
                    Console.WriteLine("Assigned package offline verification: PASS; scope=SAP assignment.");
                }
                else
                {
                    HostResult<PackagedLiveProfile> checkedProfile = PackagedLiveProfileLoader.Load();
                    if (!checkedProfile.IsSuccess ||
                        Phase4LaunchAuthorization.FromPackagedProfile(checkedProfile.Value) == null)
                    {
                        Console.Error.WriteLine("Packaged profile offline verification: FAIL.");
                        return (int)HostExitCode.UnauthorizedLiveStartup;
                    }
                    Console.WriteLine("Packaged profile offline verification: PASS; scope=" +
                        (checkedProfile.Value.RuntimeCompanyScope
                            ? "runtime allowlist; UI identifier omitted"
                            : checkedProfile.Value.LiveAuthorization.ExpectedCompany + "/" +
                              checkedProfile.Value.LiveAuthorization.ExpectedItemCode) + ".");
                }
                Console.WriteLine("SAP COM activation: NOT PERFORMED");
                return (int)HostExitCode.Success;
            }

            bool assignedPackage = AssignedPackagePolicyLoader.Exists;
            bool packaged = assignedPackage || PackagedLiveProfileLoader.Exists;
            PackagedLiveProfile profile = null;
            AssignedPackagePolicy assignedPolicy = null;
            if (packaged)
            {
                string baseDirectory = AppDomain.CurrentDomain.BaseDirectory;
                foreach (string conflictingFile in new[]
                {
                    LiveTestAuthorization.ConfigurationFileName,
                    "SapHost.Phase3.local.config",
                    "SapHost.Phase4.local.config",
                    "SapHost.Phase4B.local.config"
                })
                {
                    if (File.Exists(Path.Combine(baseDirectory, conflictingFile)))
                    {
                        Console.Error.WriteLine("Packaged startup is disabled (PACKAGED_PROFILE_CONFLICT).");
                        return (int)HostExitCode.UnauthorizedLiveStartup;
                    }
                }
                if (assignedPackage)
                {
                    HostResult<AssignedPackagePolicy> loaded = AssignedPackagePolicyLoader.Load();
                    if (!loaded.IsSuccess)
                    {
                        Console.Error.WriteLine("Assigned package startup is disabled (" +
                            loaded.Error.DiagnosticCode + ").");
                        return (int)HostExitCode.UnauthorizedLiveStartup;
                    }
                    assignedPolicy = loaded.Value;
                }
                else
                {
                    HostResult<PackagedLiveProfile> loaded = PackagedLiveProfileLoader.Load();
                    if (!loaded.IsSuccess)
                    {
                        Console.Error.WriteLine("Packaged startup is disabled (" +
                            loaded.Error.DiagnosticCode + ").");
                        return (int)HostExitCode.UnauthorizedLiveStartup;
                    }
                    profile = loaded.Value;
                }
            }

            HostResult<LiveTestAuthorization> authorization = assignedPackage
                ? HostResult<LiveTestAuthorization>.Success(
                    LiveTestAuthorization.ForAssignedPackage(assignedPolicy))
                : packaged
                ? HostResult<LiveTestAuthorization>.Success(profile.LiveAuthorization)
                : LiveTestConfigurationLoader.Load();
            if (!authorization.IsSuccess)
            {
                Console.Error.WriteLine(
                    "Live SAP startup is disabled (" + authorization.Error.DiagnosticCode + ").");
                return (int)HostExitCode.UnauthorizedLiveStartup;
            }

            if (!parsed.Request.UsesVerifiedSapLaunchContract)
            {
                Console.Error.WriteLine(
                    "Live SAP startup is disabled (SAP_STARTUP_MECHANISM_NOT_AUTHORIZED).");
                return (int)HostExitCode.UnauthorizedLiveStartup;
            }

            Phase4LaunchAuthorization phase4 = assignedPackage
                ? Phase4LaunchAuthorization.FromAssignedPackage(assignedPolicy)
                : packaged
                ? Phase4LaunchAuthorization.FromPackagedProfile(profile)
                : Phase4LaunchAuthorization.Load();
            if ((packaged ||
                 File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "SapHost.Phase4.local.config")) ||
                 File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "SapHost.Phase4B.local.config"))) &&
                 phase4 == null)
            {
                Console.Error.WriteLine("Companion startup is disabled (PHASE4_LAUNCH_CONFIG_INVALID).");
                return (int)HostExitCode.UnauthorizedLiveStartup;
            }

            if (File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "SapHost.Phase3.local.config")))
            {
                Console.Error.WriteLine("Obsolete IPC authorization is not accepted (PHASE3_CONFIG_UNSUPPORTED).");
                return (int)HostExitCode.UnauthorizedLiveStartup;
            }

            if (phase4 != null && !authorization.Value.TemporaryMenuApproved)
            {
                Console.Error.WriteLine("Phase 4A startup is disabled (PHASE4_APPROVAL_CONFLICT).");
                return (int)HostExitCode.UnauthorizedLiveStartup;
            }

            bool omitUiIdentifier = assignedPackage || (packaged && profile.OmitUiIdentifier);
            HostResult<string> addonIdentifier = omitUiIdentifier
                ? HostResult<string>.Success(null)
                : SapAddonIdentifierValidator.Validate(packaged ? profile.AddonIdentifier :
                    Environment.GetEnvironmentVariable(AddonIdentifierEnvironmentVariable));
            if (!addonIdentifier.IsSuccess)
            {
                Console.Error.WriteLine(
                    "Live SAP startup is disabled (" + addonIdentifier.Error.DiagnosticCode + ").");
                return (int)HostExitCode.UnauthorizedLiveStartup;
            }

            try
            {
                return AuthorizedSapHostRunner.Run(
                    parsed.Request,
                    authorization.Value,
                    addonIdentifier.Value,
                    phase4,
                    packaged,
                    profile,
                    assignedPolicy);
            }
            catch (Exception exception) when (
                exception is FileNotFoundException ||
                exception is FileLoadException ||
                exception is TypeLoadException)
            {
                Console.Error.WriteLine("A required SAP SDK dependency is unavailable (SDK_DEPENDENCY_MISSING).");
                return (int)HostExitCode.SdkDependencyMissing;
            }
        }
    }
}
