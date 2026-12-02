// EVE-IW-Preview: owner-only, on-demand Windows Performance Recorder capture.
// The ETL contains system-wide kernel events and is private: never upload it without review.
using System.Diagnostics;
using System.IO;
using System.Text;
using AUTZ.IronWorks.Preview.Core;

namespace AUTZ.IronWorks.Preview.Services;

internal static class OwnerMemoryTrace
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    public static bool Running { get; private set; }
    public static readonly TimeSpan Length = TimeSpan.FromSeconds(60);
    /// <summary>When the running trace started (UTC).</summary>
    public static DateTime StartedUtc { get; private set; }
    /// <summary>What the last stop said, including the automatic stop at 60 seconds.</summary>
    public static string LastResult { get; private set; } = "";
    /// <summary>True when the last Start failed because an older Windows recording is still running. Stop trace clears it.</summary>
    public static bool NeedsClear { get; private set; }

    /// <summary>WPR's "the profiles are already running" error (0xc5583001).</summary>
    private static bool IsStuck(string text) =>
        text.Contains("already running", StringComparison.OrdinalIgnoreCase) || text.Contains("c5583001", StringComparison.OrdinalIgnoreCase);
    public static string LastFolder { get; private set; } = "";
    private static string? _folder;
    private static CancellationTokenSource? _cancel;
    private static Task? _capture;
    private static bool _etw;      // true = Windows Performance Recorder is recording too; false = memory CSVs only

    private static async Task<(bool Ok, string Text)> Wpr(string args, int timeoutSeconds = 35)
    {
        using var process = new Process { StartInfo = new ProcessStartInfo("wpr.exe", args)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
            RedirectStandardError = true
        }};
        try
        {
            if (!process.Start()) return (false, "Windows Performance Recorder did not start.");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                return (false, "Windows Performance Recorder timed out.");
            }
            string output = (await process.StandardOutput.ReadToEndAsync() + " " +
                             await process.StandardError.ReadToEndAsync()).Trim();
            return (process.ExitCode == 0, output.Length > 300 ? output[..300] : output);
        }
        catch (Exception ex) { return (false, ex.Message); }
    }

    public static async Task<string> StartAsync()
    {
        if (!AdminAccess.IsOwner) return "Owner access is required.";
        if (!MemoryCleaner.IsAdministrator) return "Restart as administrator first.";
        await Gate.WaitAsync();
        try
        {
            if (Running) return "A memory trace is already running.";
            string folder = Path.Combine(AppInfo.DataFolder, "memory-traces",
                DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss"));
            Directory.CreateDirectory(folder);
            // WPR's GeneralProfile is a Microsoft-defined ETW profile. It records system-wide
            // kernel activity; precise event coverage varies with the installed WPR version.
            var started = await Wpr("-start GeneralProfile -filemode");
            if (!started.Ok)
            {
                try { Directory.Delete(folder); } catch { }       // nothing was recorded: don't leave an empty folder
                NeedsClear = IsStuck(started.Text);
                return NeedsClear
                    ? "WARNING: an old Windows recording is still running, so a new one can't start. Press Stop trace to clear it, then Start again."
                    : "ETW could not start: " + started.Text;
            }
            NeedsClear = false;
            _etw = true;
            _folder = folder;
            LastFolder = folder;
            _cancel = new CancellationTokenSource();
            StartedUtc = DateTime.UtcNow;
            LastResult = "";
            Running = true;
            File.WriteAllText(Path.Combine(folder, "readme.txt"),
                "Owner-only ETW capture. The ETL may contain private system paths and process information. " +
                "Open with Windows Performance Analyzer. Do not share without reviewing it.\r\n" +
                "Captured with WPR GeneralProfile; exact kernel events depend on Windows/WPR.\r\n");
            _capture = Task.Run(() => SampleAsync(folder, _cancel.Token));
            _ = Task.Run(async () =>
            {
                await Task.Delay(Length);
                if (Running) await StopAsync();
            });
            return "Windows trace started for 60 seconds. Play and switch clients as normal, with the memory cleaner on.";
        }
        finally { Gate.Release(); }
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct PROCESS_MEMORY_COUNTERS
    {
        public uint cb;
        public uint PageFaultCount;
        public nuint PeakWorkingSetSize, WorkingSetSize, QuotaPeakPagedPoolUsage, QuotaPagedPoolUsage,
            QuotaPeakNonPagedPoolUsage, QuotaNonPagedPoolUsage, PagefileUsage, PeakPagefileUsage;
    }
    [System.Runtime.InteropServices.DllImport("psapi.dll", SetLastError = true)]
    private static extern bool GetProcessMemoryInfo(nint process, out PROCESS_MEMORY_COUNTERS counters, uint size);
    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint OpenProcess(uint access, bool inherit, int processId);
    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);

    private static long PageFaults(int pid)
    {
        nint handle = OpenProcess(0x1000 | 0x0010, false, pid);       // query limited information + read memory
        if (handle == 0) return -1;
        try
        {
            uint size = (uint)System.Runtime.InteropServices.Marshal.SizeOf<PROCESS_MEMORY_COUNTERS>();
            return GetProcessMemoryInfo(handle, out var c, size) ? c.PageFaultCount : -1;
        }
        finally { CloseHandle(handle); }
    }

    /// <summary>
    /// Three files: eve-memory.csv (every EVE client each second, with page faults and the system cache lists),
    /// top-programs.csv (the 15 biggest other programs every 5 seconds) and cleaner-actions.csv (every trim and cache clear).
    /// </summary>
    private static async Task SampleAsync(string folder, CancellationToken token)
    {
        string file = Path.Combine(folder, "eve-memory.csv");
        string topFile = Path.Combine(folder, "top-programs.csv");
        string actionFile = Path.Combine(folder, "cleaner-actions.csv");
        var actionLock = new object();
        StreamWriter? actions = null;
        void OnAction(string text)
        {
            lock (actionLock)
            {
                try { actions?.WriteLine($"{DateTime.UtcNow:O},\"{text.Replace("\"", "'")}\""); actions?.Flush(); } catch { }
            }
        }
        try
        {
            await using var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            await using var writer = new StreamWriter(stream, Encoding.UTF8);
            await using var topStream = new FileStream(topFile, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            await using var top = new StreamWriter(topStream, Encoding.UTF8);
            lock (actionLock)
            {
                actions = new StreamWriter(new FileStream(actionFile, FileMode.CreateNew, FileAccess.Write, FileShare.Read), Encoding.UTF8);
                actions.WriteLine("utc,action");
                actions.Flush();
            }
            MemoryCleaner.Acted += OnAction;

            await writer.WriteLineAsync("utc,pid,working_set_bytes,private_bytes,page_faults,page_faults_per_s,memory_load_percent,available_ram_bytes,standby_bytes,modified_bytes");
            await top.WriteLineAsync("utc,rank,program,processes,working_set_bytes");
            var lastFaults = new Dictionary<int, long>();
            int tick = 0;
            while (!token.IsCancellationRequested)
            {
                var ram = MemoryCleaner.Read();
                var lists = MemoryCleaner.ReadCacheLists();
                string now = DateTime.UtcNow.ToString("O");
                foreach (var p in Process.GetProcessesByName("exefile"))
                {
                    using (p)
                    {
                        try
                        {
                            long faults = PageFaults(p.Id);
                            string delta = faults >= 0 && lastFaults.TryGetValue(p.Id, out long before) ? Math.Max(0, faults - before).ToString() : "";
                            if (faults >= 0) lastFaults[p.Id] = faults;
                            await writer.WriteLineAsync($"{now},{p.Id},{p.WorkingSet64},{p.PrivateMemorySize64},{(faults >= 0 ? faults.ToString() : "")},{delta}," +
                                                        $"{ram.LoadPercent},{ram.AvailPhys},{(lists.Ok ? lists.StandbyBytes.ToString() : "")},{(lists.Ok ? lists.ModifiedBytes.ToString() : "")}");
                        }
                        catch { } // Process may have exited.
                    }
                }
                await writer.FlushAsync();

                if (tick++ % 5 == 0)
                {
                    var rank = MemoryCleaner.Usage()
                        .Where(x => !x.Key.Equals("exefile", StringComparison.OrdinalIgnoreCase))
                        .OrderByDescending(x => x.Value.Bytes).Take(15).ToList();
                    for (int i = 0; i < rank.Count; i++)
                        await top.WriteLineAsync($"{now},{i + 1},{rank[i].Key.Replace(",", " ")},{rank[i].Value.Count},{rank[i].Value.Bytes}");
                    await top.FlushAsync();
                }
                try { await Task.Delay(1000, token); } catch (OperationCanceledException) { break; }
            }
        }
        catch (Exception ex) { Log.Write("Memory trace sampling: " + ex.Message); }
        finally
        {
            MemoryCleaner.Acted -= OnAction;
            lock (actionLock)
            {
                try { actions?.Dispose(); } catch { }
                actions = null;
            }
        }
    }

    public static async Task<string> StopAsync()
    {
        if (!AdminAccess.IsOwner) return "Owner access is required.";
        await Gate.WaitAsync();
        try
        {
            if (!Running || _folder is null)
            {
                // nothing of ours is recording, but Windows may still hold an old recording: clear it
                var cleared = await Wpr("-cancel");
                bool wasStuck = NeedsClear;
                NeedsClear = false;
                LastResult = cleared.Ok ? "Cleared the old Windows recording. You can start a trace now."
                    : wasStuck ? "Couldn't clear it: " + cleared.Text + " Run the app as administrator and try again."
                    : "No trace is running.";
                return LastResult;
            }
            Running = false;
            _cancel?.Cancel();
            if (_capture is not null) await _capture;
            string etl = Path.Combine(_folder, "windows-memory.etl");
            (bool Ok, string Text) stopped = (true, "");
            if (_etw)
            {
                // saving the ETL can take a while on a busy PC
                stopped = await Wpr("-stop \"" + etl + "\"", 180);
                if (!stopped.Ok) await Wpr("-cancel");          // never leave a recording running
            }
            _cancel?.Dispose(); _cancel = null; _capture = null; _folder = null;
            LastResult = !_etw ? "Memory CSVs saved (no Windows trace this time). Open the trace folder."
                : stopped.Ok ? "Trace saved. Open the trace folder to view it."
                : "Memory CSVs saved. The Windows trace could not be saved: " + stopped.Text;
            _etw = false;
            return LastResult;
        }
        finally { Gate.Release(); }
    }
}

