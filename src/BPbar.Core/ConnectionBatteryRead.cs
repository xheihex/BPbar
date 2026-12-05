// SPDX-License-Identifier: MIT
using System;
using System.Threading;
using System.Threading.Tasks;

namespace BPbar
{
    internal static class ConnectionBatteryRead
    {
        internal const int MaxAttempts = 3;

        // Newly connected devices and recoverable earbud reads share the same bounded schedule.
        public static async Task<T> Run<T>(Func<T> read, Func<T,bool> complete, Func<bool?> connected,
            CancellationToken token, Func<int,CancellationToken,Task> delay = null) where T : class
        {
            if(delay==null) delay=Task.Delay;
            T result = null;
            for (int attempt = 1; attempt <= MaxAttempts && !token.IsCancellationRequested; attempt++)
            {
                if(attempt>1 && connected()!=true) break;
                result = read();
                if (complete(result) || attempt == MaxAttempts || token.IsCancellationRequested || connected() != true)
                    break;
                try { await delay(2000 * attempt, token).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }
            return token.IsCancellationRequested ? null : result;
        }
    }
}
