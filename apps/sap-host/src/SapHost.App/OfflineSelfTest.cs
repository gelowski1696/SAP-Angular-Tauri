using System;
using System.Threading;
using SapHost.Core;

namespace SapHost.App
{
    internal static class OfflineSelfTest
    {
        public static int Run()
        {
            try
            {
                StartupParseResult parsed = StartupParser.Parse(new[] { "--self-test" });
                Require(parsed.IsSuccess && parsed.Request.Mode == StartupMode.OfflineSelfTest, "argument parsing");

                const string sensitive = "SENSITIVE-SAP-ARGUMENT";
                string redacted = SensitiveDataRedactor.Redact("value=" + sensitive, sensitive);
                Require(!redacted.Contains(sensitive), "sensitive value redaction");

                var lifecycle = new HostLifecycle();
                lifecycle.TransitionTo(HostLifecycleState.Starting);
                lifecycle.TransitionTo(HostLifecycleState.Connecting);
                lifecycle.TransitionTo(HostLifecycleState.Connected);
                Require(lifecycle.GetCurrentSession() != null, "lifecycle session creation");

                using (var dispatcher = new StaDispatcher("SAP host offline self-test STA"))
                {
                    ApartmentState apartment = dispatcher.InvokeAsync(
                        () => Thread.CurrentThread.GetApartmentState()).GetAwaiter().GetResult();
                    Require(apartment == ApartmentState.STA, "STA dispatcher");
                }

                Console.WriteLine("OFFLINE SELF-TEST: PASS");
                Console.WriteLine("SAP COM activation: NOT PERFORMED");
                Console.WriteLine("Live SAP attachment: NOT RUN");
                return (int)HostExitCode.Success;
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine("OFFLINE SELF-TEST: FAIL (" + exception.GetType().Name + ")");
                return (int)HostExitCode.SelfTestFailed;
            }
        }

        private static void Require(bool condition, string check)
        {
            if (!condition)
            {
                throw new InvalidOperationException("Self-test check failed: " + check);
            }
        }
    }
}
