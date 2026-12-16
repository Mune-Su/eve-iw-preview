// EVE-IW-Preview
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
// This program is free software, licensed under the GNU GPL version 3. It comes with NO WARRANTY. See the LICENSE file.
using Avalonia.Threading;

namespace AUTZ.IronWorks.Preview.Services;

/// <summary>
/// Notices when the UI thread stops running. A timer beats once a second from the UI thread, and a background
/// thread complains when the beats stop, so a hang that used to be invisible ("the app stopped responding for
/// three minutes, and the log said nothing") becomes a line in preview.log while it is still happening.
/// </summary>
internal static class UiWatchdog
{
    private const int BeatMs = 1000;                // how often the UI thread says it is alive
    private const int WarnAfterMs = 2000;           // a gap longer than this is worth a line
    private const int RepeatMs = 30_000;            // during one long stall, one line at most every 30 s
    private const int GraceMs = 10_000;             // start-up gets time before anything is reported

    private static long _beat;                      // Log.Ms of the last heartbeat
    private static long _beatUtc;                   // DateTime.UtcNow.Ticks then: tells a sleeping PC from a hang
    private static long _reported = long.MinValue;
    private static long _graceUntil;

    /// <summary>Starts the heartbeat and the watching thread. Call once, from the UI thread, during start-up.</summary>
    public static void Start()
    {
        Beat();
        _graceUntil = Log.Ms + GraceMs;
        var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(BeatMs), DispatcherPriority.Default, (_, _) => Beat());
        timer.Start();
        new Thread(Watch) { IsBackground = true, Name = "ui-watchdog", Priority = ThreadPriority.BelowNormal }.Start();
    }

    private static void Beat()
    {
        Interlocked.Exchange(ref _beat, Log.Ms);
        Interlocked.Exchange(ref _beatUtc, DateTime.UtcNow.Ticks);
    }

    private static void Watch()
    {
        while (true)
        {
            Thread.Sleep(500);
            long gap = Log.Ms - Interlocked.Read(ref _beat);
            if (gap < WarnAfterMs)
            {
                _reported = long.MinValue;          // healthy again: the next stall is reported straight away
                continue;
            }

            // The wall clock moved much further than the program's own clock: the PC slept or hibernated, the UI thread didn't hang.
            long wallGap = (DateTime.UtcNow.Ticks - Interlocked.Read(ref _beatUtc)) / 10_000;
            if (wallGap - gap > 5000)
            {
                Beat();                             // wake-up, not a stall: start the clock again
                continue;
            }

            if (Log.Ms < _graceUntil) continue;     // still starting up
            if (Log.Ms - _reported < RepeatMs) continue;
            _reported = Log.Ms;
            Log.Write($"UI thread blocked for {gap / 1000.0:0.#} s (the app was not responding).");
        }
    }
}
