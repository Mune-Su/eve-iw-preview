// EVE-IW-Preview
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
// This program is free software, licensed under the GNU GPL version 3. It comes with NO WARRANTY. See the LICENSE file.
using System.Diagnostics;
using Microsoft.Win32;
using System.Runtime.InteropServices;
using AUTZ.IronWorks.Preview.Core;
using AUTZ.IronWorks.Preview.Models;

namespace AUTZ.IronWorks.Preview.Services;

/// <summary>
/// Performance options, each with its own switch, all off by default:
/// High Performance power plan, client-in-front priority, background priority, background efficiency mode,
/// Game Bar background capture off, network card power saving off.
/// Turning one off puts things back straight away. After a crash, they're put back on the next start.
/// </summary>
internal sealed class PerformanceService
{
    [DllImport("powrprof.dll")] private static extern uint PowerGetActiveScheme(nint userRootPowerKey, out nint activePolicyGuid);
    [DllImport("powrprof.dll")] private static extern uint PowerSetActiveScheme(nint userRootPowerKey, ref Guid schemeGuid);
    [DllImport("kernel32.dll")] private static extern nint LocalFree(nint memory);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessInformation(nint process, int infoClass, ref PowerThrottlingState info, int size);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern uint GetPriorityClass(nint process);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetPriorityClass(nint process, uint priorityClass);
    private const uint ProcessSetInformation = 0x0200, ProcessQueryLimitedInformation = 0x1000;

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerThrottlingState
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    private const int ProcessPowerThrottling = 4;
    private const uint ThrottleExecutionSpeed = 1;
    private static readonly Guid HighPerformance = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");

    // what this app has set on each client process, so it can be put back
    private readonly Dictionary<uint, (ProcessPriorityClass Priority, bool Efficient)> _applied = new();
    private readonly HashSet<uint> _refused = new();         // processes Windows won't let us change (logged once)
    // v0.19.30: one open handle per client, kept while it runs. Process.GetProcessById lists every process on the PC each time,
    // which cost several ms per client on every switch.
    private readonly Dictionary<uint, nint> _handles = new();
    private bool _planFailedLogged;
    private bool _adapterBusy, _adapterNeedsAdminLogged;

    /// <summary>Raised (on the UI thread) when a background step changed the restore info, so the caller saves app.json.</summary>
    public event Action? RestoreInfoChanged;

    private static ProcessPriorityClass FrontLevel(PerformanceSettings p) =>
        p.FrontPriority == "High" ? ProcessPriorityClass.High : ProcessPriorityClass.AboveNormal;
    private static ProcessPriorityClass BackLevel(PerformanceSettings p) =>
        p.BackgroundPriority == "Idle" ? ProcessPriorityClass.Idle : ProcessPriorityClass.BelowNormal;

    /// <summary>
    /// Brings everything in line with the settings. Returns true when the saved restore info changed (the caller saves app.json).
    /// </summary>
    public bool Update(PerformanceSettings p, IReadOnlyCollection<uint> clientPids, uint frontPid)
    {
        bool any = clientPids.Count > 0;
        bool dirty = UpdatePowerPlan(p, any);
        dirty |= UpdateGameBar(p, any);
        dirty |= UpdateAdapters(p, any);

        bool raise = p.Enabled && p.RaiseFrontClient;
        bool lower = p.Enabled && p.LowerBackgroundClients;
        bool eco = p.Enabled && p.EfficiencyBackground;

        // clients no longer in the list (closed, or the switcher was turned off for them): put back if still running
        foreach (uint pid in _applied.Keys.Where(k => !clientPids.Contains(k)).ToList())
        {
            PutBackQuietly(pid, cachedOnly: true);               // only the handle we already hold: the id may belong to another program now
            _applied.Remove(pid);
        }
        foreach (uint pid in _handles.Keys.Where(k => !clientPids.Contains(k)).ToList()) CloseFor(pid);
        _refused.RemoveWhere(pid => !clientPids.Contains(pid));

        foreach (uint pid in clientPids)
        {
            if (_refused.Contains(pid)) continue;
            bool front = pid == frontPid;
            var priority = front ? (raise ? FrontLevel(p) : ProcessPriorityClass.Normal)
                                 : (lower ? BackLevel(p) : ProcessPriorityClass.Normal);
            bool efficient = !front && eco;
            bool known = _applied.TryGetValue(pid, out var now);
            if (!known && priority == ProcessPriorityClass.Normal && !efficient) continue;      // never touched, and nothing to do
            if (known && now.Priority == priority && now.Efficient == efficient) continue;
            if (Set(pid, priority, efficient))
            {
                if (priority == ProcessPriorityClass.Normal && !efficient) _applied.Remove(pid);
                else _applied[pid] = (priority, efficient);
            }
        }

        bool changed = _applied.Count > 0;
        if (p.PrioritiesChanged != changed)
        {
            p.PrioritiesChanged = changed;
            dirty = true;
        }
        return dirty;
    }

    /// <summary>
    /// v0.19.30: called just BEFORE a switch. A background client that was slowed down (lower priority or efficiency mode) gets its
    /// full speed back first, so it draws and takes your click at once instead of a moment after it comes to the front.
    /// Only touches a client this app slowed down; costs nothing otherwise.
    /// </summary>
    public void Boost(PerformanceSettings p, uint pid)
    {
        if (pid == 0 || !p.Enabled || _refused.Contains(pid)) return;
        var priority = p.RaiseFrontClient ? FrontLevel(p) : ProcessPriorityClass.Normal;
        bool known = _applied.TryGetValue(pid, out var now);
        if (!known && priority == ProcessPriorityClass.Normal) return;                 // never slowed down: nothing to do
        if (known && now.Priority == priority && !now.Efficient) return;
        if (Set(pid, priority, false))
        {
            if (priority == ProcessPriorityClass.Normal) _applied.Remove(pid);
            else _applied[pid] = (priority, false);
        }
    }

    /// <summary>Puts everything back (app closing, or the master switch turned off).</summary>
    public bool RestoreAll(PerformanceSettings p, bool wait = true)
    {
        foreach (uint pid in _applied.Keys.ToList()) PutBackQuietly(pid);
        _applied.Clear();
        foreach (uint pid in _handles.Keys.ToList()) CloseFor(pid);
        bool dirty = RestorePlan(p);
        dirty |= RestoreGameBar(p);
        dirty |= RestoreAdapters(p, wait);
        if (p.PrioritiesChanged)
        {
            p.PrioritiesChanged = false;
            dirty = true;
        }
        return dirty;
    }

    /// <summary>After a crash: clients that are still running may keep a changed priority. Put every EVE client back to normal.</summary>
    public bool CleanUpAfterCrash(PerformanceSettings p, IReadOnlyCollection<uint> clientPids)
    {
        if (!p.PrioritiesChanged) return false;
        Log.Write("Performance: the app didn't close normally last time. EVE client priorities were put back to normal.");
        foreach (uint pid in clientPids) PutBackQuietly(pid);
        p.PrioritiesChanged = false;
        return true;
    }

    private bool UpdatePowerPlan(PerformanceSettings p, bool anyClient)
    {
        bool want = p.Enabled && p.HighPerformancePlan && anyClient;
        if (!want) return RestorePlan(p);
        if (p.RestorePowerPlan.Length > 0) return false;           // already switched (or switched before a crash)

        Guid? current = ActivePlan();
        if (current is null || current.Value == HighPerformance) return false;
        Guid target = HighPerformance;
        uint error = PowerSetActiveScheme(0, ref target);
        if (error != 0)
        {
            if (!_planFailedLogged) Log.Write($"Performance: couldn't switch to the High Performance power plan (error {error}). This PC may not have it.");
            _planFailedLogged = true;
            return false;
        }
        p.RestorePowerPlan = current.Value.ToString();
        Log.Debug("PERF", "power plan -> High Performance");
        return true;
    }

    private static bool RestorePlan(PerformanceSettings p)
    {
        if (p.RestorePowerPlan.Length == 0) return false;
        if (Guid.TryParse(p.RestorePowerPlan, out Guid old))
        {
            // only put it back if the plan is still the one we set (you may have picked another one yourself since)
            if (ActivePlan() == HighPerformance)
            {
                uint error = PowerSetActiveScheme(0, ref old);
                if (error == 0) Log.Debug("PERF", "power plan put back");
                else Log.Write($"Performance: couldn't put the power plan back (error {error}).");
            }
        }
        p.RestorePowerPlan = "";
        return true;
    }

    private static Guid? ActivePlan()
    {
        if (PowerGetActiveScheme(0, out nint pointer) != 0 || pointer == 0) return null;
        try { return Marshal.PtrToStructure<Guid>(pointer); }
        finally { LocalFree(pointer); }
    }

    // ---------- Game Bar background capture ----------

    private const string GameConfigKey = @"System\GameConfigStore", GameConfigValue = "GameDVR_Enabled";
    private const string CaptureKey = @"Software\Microsoft\Windows\CurrentVersion\GameDVR", CaptureValue = "AppCaptureEnabled";

    private static int? ReadDword(string path, string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(path);
        return key?.GetValue(name) is int value ? value : null;
    }

    private static void WriteDword(string path, string name, int value)
    {
        using var key = Registry.CurrentUser.CreateSubKey(path);
        key.SetValue(name, value, RegistryValueKind.DWord);
    }

    /// <summary>Turns Game Bar recording off while a client runs. Only values that are on are touched, and they are put back as they were.</summary>
    private static bool UpdateGameBar(PerformanceSettings p, bool anyClient)
    {
        bool want = p.Enabled && p.PauseGameBar && anyClient;
        if (!want) return RestoreGameBar(p);
        if (p.RestoreGameBar.Length > 0) return false;             // already paused (or paused before a crash)
        try
        {
            bool gameConfigOn = ReadDword(GameConfigKey, GameConfigValue) == 1;
            bool captureOn = ReadDword(CaptureKey, CaptureValue) == 1;
            if (!gameConfigOn && !captureOn) return false;         // nothing is recording in the background
            p.RestoreGameBar = (gameConfigOn ? "1" : "0") + ";" + (captureOn ? "1" : "0");
            if (gameConfigOn) WriteDword(GameConfigKey, GameConfigValue, 0);
            if (captureOn) WriteDword(CaptureKey, CaptureValue, 0);
            Log.Debug("PERF", "Game Bar background capture paused");
            return true;
        }
        catch (Exception ex)
        {
            p.RestoreGameBar = "";
            Log.Write($"Performance: couldn't pause Game Bar background capture ({ex.Message}).");
            return false;
        }
    }

    private static bool RestoreGameBar(PerformanceSettings p)
    {
        if (p.RestoreGameBar.Length == 0) return false;
        try
        {
            var parts = p.RestoreGameBar.Split(';');
            // only put a value back if it is still the 0 we wrote (you may have changed it yourself since)
            if (parts.Length > 0 && parts[0] == "1" && ReadDword(GameConfigKey, GameConfigValue) == 0) WriteDword(GameConfigKey, GameConfigValue, 1);
            if (parts.Length > 1 && parts[1] == "1" && ReadDword(CaptureKey, CaptureValue) == 0) WriteDword(CaptureKey, CaptureValue, 1);
            Log.Debug("PERF", "Game Bar background capture put back");
        }
        catch (Exception ex)
        {
            Log.Write($"Performance: couldn't put Game Bar background capture back ({ex.Message}).");
        }
        p.RestoreGameBar = "";
        return true;
    }

    // ---------- network card power saving ----------

    private static string Quote(string name) => "'" + name.Replace("'", "''") + "'";

    /// <summary>Runs one PowerShell command with no window. Returns its output, or null when it failed or timed out.</summary>
    private static string? RunPowerShell(string command, int timeoutMs)
    {
        try
        {
            var info = new ProcessStartInfo("powershell.exe")
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            foreach (string a in new[] { "-NoProfile", "-NonInteractive", "-Command", command }) info.ArgumentList.Add(a);
            using var process = Process.Start(info);
            if (process is null) return null;
            var output = process.StandardOutput.ReadToEndAsync();
            process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(timeoutMs))
            {
                try { process.Kill(true); } catch { }
                return null;
            }
            return process.ExitCode == 0 ? output.Result.Trim() : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Turns off "Allow the computer to turn off this device" on the network cards that are up. Runs in the background (PowerShell takes a moment).</summary>
    private bool UpdateAdapters(PerformanceSettings p, bool anyClient)
    {
        bool want = p.Enabled && p.NoAdapterSleep && anyClient;
        if (!want) return RestoreAdapters(p, wait: false);
        if (p.RestoreAdapters.Length > 0 || _adapterBusy) return false;
        if (!MemoryCleaner.IsAdministrator)
        {
            if (!_adapterNeedsAdminLogged) Log.Write("Performance: network card power saving can only be changed while the app runs as administrator.");
            _adapterNeedsAdminLogged = true;
            return false;
        }
        _adapterBusy = true;
        Task.Run(() =>
        {
            const string script = "Get-NetAdapter -Physical | Where-Object { $_.Status -eq 'Up' } | ForEach-Object { " +
                "$m = Get-NetAdapterPowerManagement -Name $_.Name -ErrorAction SilentlyContinue; " +
                "if ($m -and $m.AllowComputerToTurnOffDevice -eq 'Enabled') { " +
                "Set-NetAdapterPowerManagement -Name $_.Name -AllowComputerToTurnOffDevice Disabled -ErrorAction Stop; $_.Name } }";
            string? result = RunPowerShell(script, 20000);
            Win32Host.OnUi(() =>
            {
                _adapterBusy = false;
                if (result is null) { Log.Write("Performance: couldn't turn off network card power saving."); return; }
                string names = string.Join("|", result.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
                if (names.Length == 0) return;                      // every card was already set that way
                p.RestoreAdapters = names;
                Log.Debug("PERF", "network card power saving off: " + names);
                RestoreInfoChanged?.Invoke();
            });
        });
        return false;
    }

    private bool RestoreAdapters(PerformanceSettings p, bool wait)
    {
        if (p.RestoreAdapters.Length == 0 || _adapterBusy) return false;
        if (!MemoryCleaner.IsAdministrator)
        {
            if (!_adapterNeedsAdminLogged) Log.Write("Performance: network card power saving will be put back the next time the app runs as administrator.");
            _adapterNeedsAdminLogged = true;
            return false;
        }
        string names = p.RestoreAdapters;
        string command = string.Join("; ", names.Split('|', StringSplitOptions.RemoveEmptyEntries).Select(n =>
            $"Set-NetAdapterPowerManagement -Name {Quote(n)} -AllowComputerToTurnOffDevice Enabled -ErrorAction SilentlyContinue"));
        if (wait)
        {
            RunPowerShell(command, 8000);                           // the app is closing: do it now
            p.RestoreAdapters = "";
            return true;
        }
        _adapterBusy = true;
        Task.Run(() =>
        {
            RunPowerShell(command, 20000);
            Win32Host.OnUi(() =>
            {
                _adapterBusy = false;
                if (p.RestoreAdapters == names) p.RestoreAdapters = "";
                Log.Debug("PERF", "network card power saving put back");
                RestoreInfoChanged?.Invoke();
            });
        });
        return false;
    }

    /// <summary>The client's process handle, opened once and kept. Throws when Windows refuses (e.g. EVE runs as administrator).</summary>
    private nint HandleFor(uint pid)
    {
        if (_handles.TryGetValue(pid, out nint h)) return h;
        h = OpenProcess(ProcessSetInformation | ProcessQueryLimitedInformation, false, pid);
        if (h == 0) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        _handles[pid] = h;
        return h;
    }

    private void CloseFor(uint pid)
    {
        if (_handles.Remove(pid, out nint h) && h != 0) CloseHandle(h);
    }

    private void PutBackQuietly(uint pid, bool cachedOnly = false)
    {
        try
        {
            if (cachedOnly && !_handles.ContainsKey(pid)) return;
            nint h = HandleFor(pid);
            SetPriorityClass(h, (uint)ProcessPriorityClass.Normal);
            var state = new PowerThrottlingState { Version = 1 };
            SetProcessInformation(h, ProcessPowerThrottling, ref state, Marshal.SizeOf<PowerThrottlingState>());
        }
        catch
        {
            // it has closed
        }
    }

    private bool Set(uint pid, ProcessPriorityClass priority, bool efficient)
    {
        try
        {
            nint h = HandleFor(pid);
            if (GetPriorityClass(h) != (uint)priority && !SetPriorityClass(h, (uint)priority))
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            var state = new PowerThrottlingState
            {
                Version = 1,
                ControlMask = efficient ? ThrottleExecutionSpeed : 0,      // 0 = let Windows decide again
                StateMask = efficient ? ThrottleExecutionSpeed : 0
            };
            SetProcessInformation(h, ProcessPowerThrottling, ref state, Marshal.SizeOf<PowerThrottlingState>());
            Log.Debug("PERF", $"client pid {pid}: priority {priority}, efficiency mode {(efficient ? "on" : "off")}");
            return true;
        }
        catch (Exception ex)
        {
            CloseFor(pid);
            if (_refused.Add(pid)) Log.Write($"Performance: couldn't change an EVE client's priority ({ex.Message}). If EVE runs as administrator, the app must too.");
            return false;
        }
    }
}

