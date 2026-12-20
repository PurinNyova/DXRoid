// SPDX-License-Identifier: GPL-3.0-only
using System.Threading;

namespace PortRuntime
{
    public static class PortLoad
    {
        // Limit competing SD card reads while keeping DataManager's own thread list and completion counters.
        private static readonly SemaphoreSlim Readers = new SemaphoreSlim(4, 4);
        private static int _loading;

        internal static bool IsLoading => Volatile.Read(ref _loading) != 0;

        public static Thread CreateWorker(ThreadStart load)
        {
            return new Thread(() =>
            {
                Interlocked.Increment(ref _loading);
                try
                {
                    Readers.Wait();
                    try { load(); }
                    finally { Readers.Release(); }
                }
                finally { Interlocked.Decrement(ref _loading); }
            });
        }
    }
}
