using System;
using System.Globalization;
using System.Threading;
using SapHost.Ipc;

namespace SapHost.Ipc.TestHost
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            if (args.Length != 0)
            {
                Console.Error.WriteLine("Phase 3A fake host does not accept command-line configuration.");
                return 2;
            }

            var stopped = new ManualResetEventSlim(false);
            ConsoleCancelEventHandler cancel = (sender, eventArgs) =>
            {
                eventArgs.Cancel = true;
                stopped.Set();
            };
            Console.CancelKeyPress += cancel;
            try
            {
                int delay;
                string configuredDelay = Environment.GetEnvironmentVariable("PHASE3A_FAKE_DELAY_MS");
                if (!int.TryParse(configuredDelay ?? "0", NumberStyles.None,
                    CultureInfo.InvariantCulture, out delay) || delay < 0 || delay > 1000)
                {
                    Console.Error.WriteLine("Phase 3A fake delay is invalid.");
                    return 2;
                }
                using (var server = new SecureNamedPipeServer(new FakeIpcBackend(delay)))
                {
                    server.Start();
                    Console.WriteLine("PHASE3A_FAKE_HOST_READY");
                    Console.WriteLine("SAP COM activation: NOT PERFORMED");
                    Thread input = new Thread(() =>
                    {
                        if (Console.ReadLine() != null)
                        {
                            stopped.Set();
                        }
                    })
                    {
                        IsBackground = true,
                        Name = "Phase3A fake host control"
                    };
                    input.Start();
                    stopped.Wait();
                }

                Console.WriteLine("PHASE3A_FAKE_HOST_STOPPED");
                return 0;
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine("Phase 3A fake host failed (" + exception.GetType().Name + ").");
                return 1;
            }
            finally
            {
                Console.CancelKeyPress -= cancel;
                stopped.Dispose();
            }
        }
    }
}
