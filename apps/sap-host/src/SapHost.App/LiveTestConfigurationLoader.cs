using System;
using System.IO;
using SapHost.Core;

namespace SapHost.App
{
    internal static class LiveTestConfigurationLoader
    {
        public static HostResult<LiveTestAuthorization> Load()
        {
            string path = Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory,
                LiveTestAuthorization.ConfigurationFileName);
            if (!File.Exists(path))
            {
                return Failure("LIVE_TEST_CONFIG_MISSING");
            }

            try
            {
                return LiveTestAuthorization.Parse(File.ReadAllLines(path));
            }
            catch (IOException)
            {
                return Failure("LIVE_TEST_CONFIG_UNREADABLE");
            }
            catch (UnauthorizedAccessException)
            {
                return Failure("LIVE_TEST_CONFIG_UNREADABLE");
            }
        }

        private static HostResult<LiveTestAuthorization> Failure(string diagnosticCode)
        {
            return HostResult<LiveTestAuthorization>.Failure(new HostError(
                HostErrorCode.UnauthorizedLiveStartup,
                "Live SAP startup is not authorized.",
                diagnosticCode));
        }
    }
}
