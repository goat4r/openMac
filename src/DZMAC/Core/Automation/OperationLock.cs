using System;
using System.IO;
using System.Threading;

namespace Dzmac.Core.Automation
{
    /// <summary>
    ///     One MAC change or restore at a time on this computer, across OpenMAC, the command line and the background
    ///     agent. Two changes to one adapter at once (a rule and a click, say) would otherwise race.
    /// </summary>
    internal static class OperationLock
    {
        private const string MutexName = @"Global\OpenMAC.Operation";

        /// <summary>The lock that keeps the resident agent and one-off agent runs from overlapping.</summary>
        public const string AgentPassName = @"Global\OpenMAC.AgentPass";

        /// <summary>The lock held for the life of the resident agent, so only one runs.</summary>
        public const string AgentInstanceName = @"Global\OpenMAC.Agent";

        /// <summary>Waits up to <paramref name="timeout"/> for the lock. Null means another operation is still running.</summary>
        public static IDisposable? Acquire(TimeSpan timeout, string name = MutexName, bool requireLock = false)
        {
            Mutex? mutex = null;
            try
            {
                mutex = new Mutex(false, name);
                bool acquired;
                try
                {
                    acquired = mutex.WaitOne(timeout);
                }
                catch (AbandonedMutexException)
                {
                    // The previous owner ended without releasing it; the lock is ours now.
                    acquired = true;
                }

                if (acquired)
                {
                    return new Releaser(mutex);
                }

                mutex.Dispose();
                return null;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException || ex is WaitHandleCannotBeOpenedException)
            {
                // The mutex belongs to a process this one cannot open: carry on without the lock rather than refuse the change.
                mutex?.Dispose();
                Diagnostics.Debug("operation_lock_unavailable", ("detail", ex.Message));
                return requireLock ? null : new NoLock();
            }
        }

        private sealed class Releaser : IDisposable
        {
            private Mutex? _mutex;

            public Releaser(Mutex mutex) => _mutex = mutex;

            public void Dispose()
            {
                var mutex = Interlocked.Exchange(ref _mutex, null);
                if (mutex is null)
                {
                    return;
                }

                try
                {
                    mutex.ReleaseMutex();
                }
                catch (ApplicationException)
                {
                    // Released from another thread than the one that acquired it: nothing more to do.
                }

                mutex.Dispose();
            }
        }

        private sealed class NoLock : IDisposable
        {
            public void Dispose()
            {
            }
        }
    }
}
