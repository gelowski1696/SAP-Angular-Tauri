using System;
using System.Collections.Generic;

namespace SapHost.Core
{
    public enum HostLifecycleState
    {
        NotStarted,
        Starting,
        Disconnected,
        Connecting,
        Connected,
        SessionInvalidated,
        Faulted,
        ShuttingDown,
        Stopped
    }

    public sealed class HostLifecycle
    {
        private static readonly IReadOnlyDictionary<HostLifecycleState, HostLifecycleState[]> AllowedTransitions =
            new Dictionary<HostLifecycleState, HostLifecycleState[]>
            {
                { HostLifecycleState.NotStarted, new[] { HostLifecycleState.Starting } },
                { HostLifecycleState.Starting, new[] { HostLifecycleState.Disconnected, HostLifecycleState.Connecting, HostLifecycleState.Faulted, HostLifecycleState.ShuttingDown } },
                { HostLifecycleState.Disconnected, new[] { HostLifecycleState.Connecting, HostLifecycleState.Faulted, HostLifecycleState.ShuttingDown } },
                { HostLifecycleState.Connecting, new[] { HostLifecycleState.Connected, HostLifecycleState.Disconnected, HostLifecycleState.SessionInvalidated, HostLifecycleState.Faulted, HostLifecycleState.ShuttingDown } },
                { HostLifecycleState.Connected, new[] { HostLifecycleState.SessionInvalidated, HostLifecycleState.Faulted, HostLifecycleState.ShuttingDown } },
                { HostLifecycleState.SessionInvalidated, new[] { HostLifecycleState.Connecting, HostLifecycleState.Faulted, HostLifecycleState.ShuttingDown } },
                { HostLifecycleState.Faulted, new[] { HostLifecycleState.ShuttingDown } },
                { HostLifecycleState.ShuttingDown, new[] { HostLifecycleState.Stopped } },
                { HostLifecycleState.Stopped, new HostLifecycleState[0] }
            };

        private readonly object gate = new object();
        private HostLifecycleState state = HostLifecycleState.NotStarted;
        private string sessionId;
        private long generation;

        public HostLifecycleState State
        {
            get
            {
                lock (gate)
                {
                    return state;
                }
            }
        }

        public void TransitionTo(HostLifecycleState next)
        {
            lock (gate)
            {
                HostLifecycleState[] allowed = AllowedTransitions[state];
                if (Array.IndexOf(allowed, next) < 0)
                {
                    throw new InvalidOperationException($"Invalid lifecycle transition: {state} -> {next}.");
                }

                state = next;
                if (next == HostLifecycleState.Connected)
                {
                    generation++;
                    sessionId = Guid.NewGuid().ToString("N");
                }
                else if (next == HostLifecycleState.SessionInvalidated ||
                         next == HostLifecycleState.ShuttingDown ||
                         next == HostLifecycleState.Stopped)
                {
                    generation++;
                    sessionId = null;
                }
            }
        }

        public SessionContext GetCurrentSession()
        {
            lock (gate)
            {
                if (state != HostLifecycleState.Connected || sessionId == null)
                {
                    return null;
                }

                return new SessionContext(sessionId, generation);
            }
        }

        public bool IsCurrent(SessionContext context)
        {
            if (context == null)
            {
                return false;
            }

            lock (gate)
            {
                return state == HostLifecycleState.Connected &&
                       string.Equals(sessionId, context.SessionId, StringComparison.Ordinal) &&
                       generation == context.Generation;
            }
        }
    }
}
