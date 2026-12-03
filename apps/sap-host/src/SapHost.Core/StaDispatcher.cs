using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace SapHost.Core
{
    public sealed class StaDispatcher : IDisposable
    {
        private readonly object gate = new object();
        private readonly ManualResetEventSlim ready = new ManualResetEventSlim(false);
        private readonly Thread thread;
        private Control control;
        private ApplicationContext applicationContext;
        private int ownerThreadId;
        private bool stopping;
        private bool disposed;

        public StaDispatcher(string threadName)
        {
            thread = new Thread(RunMessageLoop)
            {
                IsBackground = true,
                Name = string.IsNullOrWhiteSpace(threadName) ? "SAP COM STA" : threadName
            };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            if (!ready.Wait(TimeSpan.FromSeconds(10)))
            {
                throw new TimeoutException("The STA dispatcher did not initialize.");
            }
        }

        public int OwnerThreadId => ownerThreadId;

        public Task<T> InvokeAsync<T>(Func<T> operation)
        {
            if (operation == null)
            {
                throw new ArgumentNullException(nameof(operation));
            }

            var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (gate)
            {
                if (stopping || disposed)
                {
                    throw new InvalidOperationException("The STA dispatcher is shutting down.");
                }

                control.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        AssertAccess();
                        completion.SetResult(operation());
                    }
                    catch (Exception exception)
                    {
                        completion.SetException(exception);
                    }
                }));
            }

            return completion.Task;
        }

        public void AssertAccess()
        {
            if (Thread.CurrentThread.ManagedThreadId != ownerThreadId)
            {
                throw new InvalidOperationException("SAP SDK access is restricted to the owning STA thread.");
            }
        }

        public void Shutdown()
        {
            lock (gate)
            {
                if (stopping || disposed)
                {
                    return;
                }

                stopping = true;
                control.BeginInvoke(new Action(() => applicationContext.ExitThread()));
            }

            if (!thread.Join(TimeSpan.FromSeconds(10)))
            {
                throw new TimeoutException("The STA dispatcher did not stop cleanly.");
            }
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            Shutdown();
            disposed = true;
            ready.Dispose();
        }

        private void RunMessageLoop()
        {
            ownerThreadId = Thread.CurrentThread.ManagedThreadId;
            applicationContext = new ApplicationContext();
            control = new Control();
            control.CreateControl();
            ready.Set();
            Application.Run(applicationContext);
            control.Dispose();
        }
    }
}
