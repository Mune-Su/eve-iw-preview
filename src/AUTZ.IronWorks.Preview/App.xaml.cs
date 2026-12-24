// EVE-IW-Preview
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
// This program is free software, licensed under the GNU GPL version 3. It comes with NO WARRANTY. See the LICENSE file.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using AUTZ.IronWorks.Preview.Core;
using AUTZ.IronWorks.Preview.Models;
using AUTZ.IronWorks.Preview.Services;
using AUTZ.IronWorks.Preview.Views;

namespace AUTZ.IronWorks.Preview;

public partial class App : Application
{
    private Mutex? _mutex;
    private bool _ownsMutex;
    private PreviewManager? _manager;
    private NotifyIconService? _tray;
    private IClassicDesktopStyleApplicationLifetime? _lifetime;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        base.OnFrameworkInitializationCompleted();
        _lifetime = ApplicationLifetime as IClassicDesktopStyleApplicationLifetime;
        if (_lifetime is not null)
        {
            _lifetime.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            _lifetime.MainWindow = null;
            _lifetime.Exit += (_, _) => Cleanup();
        }

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex) Log.TraceException("AppDomain unhandled exception", ex);
            else Log.Trace("EXCEPT", "AppDomain unhandled exception: " + args.ExceptionObject);
        };
        TaskScheduler.UnobservedTaskException += (_, args) => Log.TraceException("Unobserved task exception", args.Exception);
        Dispatcher.UIThread.UnhandledException += (_, args) =>
        {
            Log.Write("Unhandled error: " + args.Exception);
            args.Handled = true;
        };

        WaitForPreviousInstance(Environment.GetCommandLineArgs());

        // "Always start as administrator": a normal start hands over to the scheduled task (no Windows prompt) and closes itself.
        string[] args = Environment.GetCommandLineArgs();
        if (ProfileStore.LoadState().AlwaysAdmin && !MemoryCleaner.IsAdministrator && !HasArg(args, AdminTaskService.TaskArgument) && !HasArg(args, "--after-pid"))
        {
            if (!AdminTaskService.PointsAtThisExe(out string taskExe))
            {
                Log.Write("Always start as administrator: the scheduled task " + (taskExe.Length == 0 ? "is missing" : "points at a different copy of the app") +
                          ", so the app starts normally. Restart as administrator once to fix it.");
            }
            else if (AdminTaskService.RunNow(out string why))
            {
                Shutdown();
                return;
            }
            else
            {
                Log.Write("Always start as administrator: the scheduled task couldn't be started (" + why + "), so the app starts normally.");
            }
        }

        _mutex = new Mutex(true, "AUTZ.IronWorks.Preview.SingleInstance", out bool created);
        if (!created)
        {
            _mutex.Dispose();
            _mutex = null;
            // the message waits for OK before this copy closes
            _ = Dispatcher.UIThread.InvokeAsync(async () =>
            {
                await Dialogs.InfoAsync(null, AppInfo.Name + " is already running (look for its icon in the system tray).");
                Shutdown();
            });
            return;
        }
        _ownsMutex = true;

        var (settings, state) = ProfileStore.LoadActive();

        bool stateChanged = false;
        if (string.IsNullOrEmpty(state.LogSalt)) { state.LogSalt = Guid.NewGuid().ToString("N"); stateChanged = true; }
        Log.Salt = state.LogSalt;
        if (!state.LogsScrubbed) { Log.DeleteOldLogs(); state.LogsScrubbed = true; stateChanged = true; }
        if (HasArg(args, "--always-admin") && MemoryCleaner.IsAdministrator && !state.AlwaysAdmin) { state.AlwaysAdmin = true; stateChanged = true; }
        if (stateChanged) ProfileStore.SaveState(state);

        Log.PerSessionFiles = state.DebugLogMode == "PerSession";
        Log.DebugToMain = state.DebugLogs;
        Log.Verbose = state.DebugLogging;
        UiWatchdog.Start();
        FlashWatch.Install();
        Log.Trace("APP", $"startup: args={string.Join(" ", args.Select(Log.ArgCode))}; admin={MemoryCleaner.IsAdministrator}; switcher={state.SwitcherEnabled}; memoryCleaner={state.MemoryCleanerEnabled}");
        _manager = new PreviewManager(settings, state);

        // No main window and no taskbar button: the app lives in the system tray (right-click the icon).
        _tray = new NotifyIconService(_manager);
        _manager.Start();
        Dispatcher.UIThread.Post(() =>
        {
            // A disabled intel stays closed after a restart; the tray's Enable Intel brings the windows back.
            if (state.IntelEnabled && PopoutLayout.WasOpen("Pings")) JabberHub.OpenWindow(false);
            if (state.IntelEnabled && PopoutLayout.WasOpen("Chat")) JabberHub.OpenChat(false);
            if (PopoutLayout.WasOpen("Settings")) _manager.OpenSettings(false);
            if (state.IntelEnabled && PopoutLayout.WasOpen("Intel")) PreviewWindows.OpenIntel(activate: false);
            if (state.IntelEnabled && PopoutLayout.WasOpen("Map")) PreviewWindows.OpenMap(_manager, activate: false);
            if (PopoutLayout.WasOpen("Memory")) PreviewWindows.OpenMemory(_manager, activate: false);
            PopoutLayout.RestoreStacking();        // reopen order is fixed; put the popouts back in the order the user left them
        }, DispatcherPriority.ApplicationIdle);

        UpdateService.RememberVersionChange();      // so Roll back can return to the version you had before this one
        bool updated = UpdateService.ConsumeUpdatedLaunch();
        if (updated)
        {
            state.LastSeenVersion = AppInfo.Version;
            ProfileStore.SaveState(state);
        }
        else
        {
            _ = ShowAvailableUpdateAsync();
            ShowWhatsNew(state);
        }
    }

    internal static void Shutdown()
    {
        // write the window bounds and stacking order while every window is still open: the Exit-time
        // cleanup runs after the windows are closed and can no longer snapshot them
        PopoutLayout.Flush();
        var lifetime = Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime;
        if (lifetime is not null) lifetime.Shutdown();
        else Environment.Exit(0);
    }

    private static bool HasArg(string[] args, string name) =>
        args.Any(a => a.Equals(name, StringComparison.OrdinalIgnoreCase));

    private static void WaitForPreviousInstance(string[] args)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (!args[i].Equals("--after-pid", StringComparison.OrdinalIgnoreCase) || !int.TryParse(args[i + 1], out int pid)) continue;
            try
            {
                using var previous = System.Diagnostics.Process.GetProcessById(pid);
                previous.WaitForExit(15000);
            }
            catch
            {
                // it has already gone
            }
        }
    }

    private void ShowWhatsNew(AppState state)
    {
        string version = AppInfo.Version;
        // Always shown when the version changed: there is no option to turn the pop-up off any more.
        bool show = !state.LastSeenVersion.Equals(version, StringComparison.OrdinalIgnoreCase);

        if (!state.LastSeenVersion.Equals(version, StringComparison.OrdinalIgnoreCase))
        {
            state.LastSeenVersion = version;
            ProfileStore.SaveState(state);
        }
        if (!show) return;

        Dispatcher.UIThread.Post(() =>
        {
            try { new ChangelogWindow(version).Show(); }
            catch (Exception ex) { Log.Write("What's new window: " + ex.Message); }
        }, DispatcherPriority.ApplicationIdle);
    }

    private async Task ShowAvailableUpdateAsync()
    {
        var latest = await UpdateService.CheckLatestAsync();
        if (!latest.Available) return;
        if (UpdateService.RollbackSuppresses(latest.Version)) return;   // just rolled back from this one: stay quiet
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            var existing = _lifetime?.Windows.OfType<ChangelogWindow>().FirstOrDefault();
            if (existing is not null) { existing.ShowUpdate(latest.Version, latest.Title, latest.Items); return; }
            var popup = new ChangelogWindow(AppInfo.Version);
            popup.ShowUpdate(latest.Version, latest.Title, latest.Items);
            popup.Show();
        });
    }

    private void Cleanup()
    {
        Log.Trace("APP", "shutdown");
        PopoutLayout.Shutdown();
        UpdateService.Stop();
        _tray?.Dispose();
        _manager?.Dispose();
        if (_ownsMutex && _mutex is not null)
        {
            _mutex.ReleaseMutex();
            _mutex.Dispose();
            _mutex = null;
            _ownsMutex = false;
        }
    }
}


