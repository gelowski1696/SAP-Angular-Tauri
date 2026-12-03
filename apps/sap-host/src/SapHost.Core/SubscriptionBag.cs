using System;
using System.Collections.Generic;

namespace SapHost.Core
{
    public sealed class SubscriptionBag : IDisposable
    {
        private readonly Stack<Action> unsubscribeActions = new Stack<Action>();
        private bool disposed;

        public void Add(Action unsubscribe)
        {
            if (unsubscribe == null)
            {
                throw new ArgumentNullException(nameof(unsubscribe));
            }

            if (disposed)
            {
                throw new ObjectDisposedException(nameof(SubscriptionBag));
            }

            unsubscribeActions.Push(unsubscribe);
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            Exception firstFailure = null;
            while (unsubscribeActions.Count > 0)
            {
                try
                {
                    unsubscribeActions.Pop()();
                }
                catch (Exception exception)
                {
                    if (firstFailure == null)
                    {
                        firstFailure = exception;
                    }
                }
            }

            disposed = true;
            if (firstFailure != null)
            {
                throw new InvalidOperationException("One or more subscription cleanup operations failed.", firstFailure);
            }
        }
    }
}
