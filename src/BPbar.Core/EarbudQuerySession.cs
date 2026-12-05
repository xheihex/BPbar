// SPDX-License-Identifier: MIT
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace BPbar;

// One session per address. Diagnostics and refreshes share its retry budget inside this process.
internal sealed class EarbudQuerySession
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private int failures;
    private long retryAfter;
    private string lastError;

    internal async Task<HuaweiBatteryResult> ReadAsync(bool newLink, CancellationToken token,
        Func<HuaweiBatteryResult> link, Func<HuaweiBatteryResult> query, Action<string> log,
        Func<int, CancellationToken, Task> delay = null, Func<long> milliseconds = null)
    {
        milliseconds ??= () => Environment.TickCount64;
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var state = link();
            if (newLink || (state.ConnectionKnown && !state.Connected)) Reset();
            if (!state.Connected) return state;
            long remaining = retryAfter - milliseconds();
            if (failures > 0 && remaining > 0)
            {
                state.Status = $"{lastError}；{(remaining + 999) / 1000} 秒后重试";
                return state;
            }

            int attempt = 0;
            HuaweiBatteryResult aggregate = null;
            HuaweiBatteryResult lostLink = null;
            HuaweiBatteryResult CheckLink()
            {
                var current = link();
                if (!current.Connected) lostLink = current;
                return current;
            }
            HuaweiBatteryResult Read()
            {
                var before = CheckLink();
                if (!before.Connected) return before;
                attempt++;
                try
                {
                    var sample = query();
                    sample.Connected = sample.ConnectionKnown = true;
                    if (sample.Aggregate.HasValue) aggregate = sample;
                    return sample;
                }
                catch (IOException error)
                {
                    lastError = error.Message;
                    log($"第 {attempt} 次读取失败：{lastError}");
                    before.Status = lastError;
                    return before;
                }
            }

            var result = await ConnectionBatteryRead.Run(Read,
                r => !r.Connected || r.HasComponentReport,
                () => CheckLink().Connected, token, delay).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            // The query socket is closed. Only the independent PC link permits publishing a sample.
            state = lostLink ?? link();
            if (!state.Connected)
            {
                if (state.ConnectionKnown) Reset();
                return state;
            }
            if (result.HasComponentReport || aggregate != null)
            {
                Reset();
                return result.HasComponentReport ? result : aggregate;
            }

            failures = Math.Min(4, failures + 1);
            int seconds = Math.Min(600, 120 << (failures - 1));
            retryAfter = milliseconds() + seconds * 1000L;
            state.Status = $"{lastError}；{seconds} 秒后重试";
            return state;
        }
        finally { gate.Release(); }
    }

    private void Reset()
    {
        failures = 0;
        retryAfter = 0;
        lastError = null;
    }
}
