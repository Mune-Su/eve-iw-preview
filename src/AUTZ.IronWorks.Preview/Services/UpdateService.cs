// EVE-IW-Preview
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
// This program is free software, licensed under the GNU GPL version 3. It comes with NO WARRANTY. See the LICENSE file.
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using AUTZ.IronWorks.Preview.Core;
using AUTZ.IronWorks.Preview.Views;
using Microsoft.Win32;

namespace AUTZ.IronWorks.Preview.Services;

/// <summary>
/// Silent updates.
/// At every start, before anything shows, the app checks GitHub's Latest release for up to a few seconds.
/// A newer Setup is downloaded (the crucible window shows the progress), checked, installed silently, and the new version opens.
/// While the app keeps running it checks again every 6 hours and leaves the download for the next start.
/// </summary>
internal static class UpdateService
{
    private const string LatestApi = "https://api.github.com/repos/Mune-Su/eve-iw-preview/releases/latest";
    private const string SetupName = "EVE-IW-Preview-Setup.exe";
    private const string Prefix = "EVE-IW-Preview-Setup-";
    private const string InstallerKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{B6D8F1E4-2A7C-4C0E-9E55-6C4F7A1D2B93}_is1";

    /// <summary>What the start-up check waits for GitHub before it gives up and opens the app normally.</summary>
    private static readonly TimeSpan StartupWait = TimeSpan.FromSeconds(6);

    /// <summary>A newer release: its version, the Setup's address and the Setup's expected checksum.</summary>
    private sealed record Release(Version Version, string SetupUrl, string Sha256);

    public static string Folder => Path.Combine(AppInfo.DataFolder, "updates");
      private static string SkipChangelogMarker => Path.Combine(Folder, "skip-changelog-once");
      public static bool ConsumeUpdatedLaunch()
      {
          try
          {
              if (!File.Exists(SkipChangelogMarker)) return false;
                string target = File.ReadAllText(SkipChangelogMarker).Trim();
                if (!target.Equals(AppInfo.Version, StringComparison.OrdinalIgnoreCase)) return false;
                File.Delete(SkipChangelogMarker);
                return true;
          }
          catch { return false; }
      }



    // ---------- start-up ----------

    /// <summary>
    /// Called at every start, before anything shows. Checks GitHub; if a newer version is there it downloads it (with the
    /// progress window), installs it silently and reopens the app. True = close now. False = carry on starting.
    /// </summary>
    // ---------- install a Setup that is waiting ----------

    /// <summary>
    /// If a newer Setup is waiting, starts a hidden helper that waits for this app to close, installs the Setup silently
    /// and opens the new version. Returns true when the app should close now.
    /// </summary>
    public static bool InstallPendingUpdate(bool enabled)
    {
        try
        {
            var current = Parse(AppInfo.Version);
            var pending = PendingSetups();
            if (pending.Count == 0 || current is null) return false;

            // anything not newer than this version is done with
            foreach (var old in pending.Where(p => p.Version <= current)) Remove(old.Path, old.Version);
            var newest = pending.Where(p => p.Version > current).OrderByDescending(p => p.Version).FirstOrDefault();
            if (newest.Path is null) return false;
            if (!enabled)
            {
                Log.Debug("UPDATE", $"v{newest.Version} is waiting, but automatic updates are off");
                return false;
            }

            string? exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe) || !IsInstalledCopy(exe))
            {
                Log.Debug("UPDATE", "not an installed copy: update left waiting");
                return false;
            }
            if (OtherCopyRunning())
            {
                Log.Debug("UPDATE", "another copy is running: update left for the next start");
                return false;
            }

            // one try per version: if it is still the old version next time, give up on that Setup
            string marker = Path.Combine(Folder, "tried-" + newest.Version);
            if (File.Exists(marker))
            {
                Log.Write($"Update to v{newest.Version} didn't install. It was removed; the next release will try again.");
                Remove(newest.Path, newest.Version);
                return false;
            }
            File.WriteAllText(marker, DateTime.Now.ToString("s"));
              File.WriteAllText(SkipChangelogMarker, newest.Version.ToString());

            string script =
                $"Wait-Process -Id {Environment.ProcessId} -Timeout 30 -ErrorAction SilentlyContinue; " +
                $"Start-Process -FilePath '{Quote(newest.Path)}' -ArgumentList '/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/SP-' -Wait; " +
                $"Start-Process -FilePath '{Quote(exe)}'";
            var start = new ProcessStartInfo("powershell.exe",
                "-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -Command \"" + script + "\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            Process.Start(start)?.Dispose();
            Log.Write($"Installing update v{newest.Version}.");
            return true;
        }
        catch (Exception ex)
        {
            Log.Write("Update couldn't be installed: " + ex.Message);
            return false;
        }
    }

    // ---------- while the app runs ----------

    /// <summary>Checks release metadata only. Never downloads or installs.</summary>
    public sealed record UpdateStatus(bool Available, bool Error, string Version, string Notes);
    private static Release? _latest;
    public static void StartChecks(Func<bool> enabled) { }
    public static void Stop() { }
    public static async Task<UpdateStatus> CheckLatestAsync()
  {
      var current = Parse(AppInfo.Version);
      if (current is null) return new(false, true, "", "");
      try
      {
          using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(12));
          using var http = NewClient(TimeSpan.FromSeconds(12));
          using var doc = JsonDocument.Parse(await http.GetStringAsync(LatestApi, cts.Token));
          var root = doc.RootElement;
          var remote = Parse((root.GetProperty("tag_name").GetString() ?? "").TrimStart('v', 'V'));
          if (remote is null) return new(false, true, "", "");
          if (remote <= current) { _latest = null; return new(false, false, remote.ToString(), ""); }
          string notes = root.TryGetProperty("body", out var body) ? body.GetString() ?? "" : "";
          _latest = await FindNewerAsync(current, cts.Token);
          return _latest is null ? new(false, true, remote.ToString(), "") : new(true, false, remote.ToString(), notes);
      }
      catch (Exception ex)
      {
          Log.Write("Update check failed: " + ex.Message);
          return new(false, true, "", "");
      }
  }
  /// <summary>Only called by a deliberate button click. Returns a user-visible outcome.</summary>
  public static async Task<(bool Started, string Message)> InstallOnDemandAsync()
  {
      var status = await CheckLatestAsync();
      if (status.Error) return (false, "Couldn't check the latest release. Try again later.");
      if (!status.Available || _latest is null) return (false, "You're already running the latest release.");
      string? exe = Environment.ProcessPath;
      if (string.IsNullOrWhiteSpace(exe) || !IsInstalledCopy(exe))
          return (false, "Updates require the installed copy of EVE-IW-Preview.");
      if (OtherCopyRunning()) return (false, "Close the other EVE-IW-Preview copy first.");
      var release = _latest;
      var pending = PendingSetups().FirstOrDefault(p => p.Version == release.Version);
      bool downloaded = false;
      string failure = "Couldn't download or verify the update. Check the log.";
      var window = new UpdateWindow(release.Version.ToString());
      window.Opened += async (_, _) =>
      {
          try
          {
              if (pending.Path is not null && File.Exists(pending.Path))
              {
                  await using var file = File.OpenRead(pending.Path);
                  string hash = Convert.ToHexString(await SHA256.HashDataAsync(file));
                  downloaded = hash.Equals(release.Sha256, StringComparison.OrdinalIgnoreCase);
                  if (!downloaded) Remove(pending.Path, pending.Version);
              }
              if (!downloaded)
              {
                  using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(3));
                  downloaded = await DownloadAsync(release, new Progress<double>(window.SetProgress), cts.Token);
              }
              if (downloaded) { window.SetInstalling(); await Task.Delay(500); }
          }
          catch (Exception ex) { failure = ex.Message; Log.Write("Update download failed: " + ex.Message); }
          finally { window.Finish(); }
      };
      await AUTZ.IronWorks.Preview.Views.Dialogs.ShowModalAsync(window, null);
      if (!downloaded) return (false, failure);
      if (!InstallPendingUpdate(true)) return (false, "The installer couldn't start. Check the update log.");
      return (true, "Update installer started.");
  }
  // ---------- GitHub ----------

    /// <summary>The Latest release if it is newer than this version and has a Setup with a checksum. Null otherwise (never throws).</summary>
    private static async Task<Release?> FindNewerAsync(Version current, CancellationToken token)
    {
        try
        {
            using var http = NewClient(TimeSpan.FromSeconds(5));
            using var doc = JsonDocument.Parse(await http.GetStringAsync(LatestApi, token));
            var root = doc.RootElement;
            var latest = Parse((root.GetProperty("tag_name").GetString() ?? "").TrimStart('v', 'V'));
            if (latest is null || latest <= current) return null;

            string? setupUrl = null, sumsUrl = null;
            foreach (var asset in root.GetProperty("assets").EnumerateArray())
            {
                string name = asset.GetProperty("name").GetString() ?? "";
                string url = asset.GetProperty("browser_download_url").GetString() ?? "";
                if (name.Equals(SetupName, StringComparison.OrdinalIgnoreCase)) setupUrl = url;
                else if (name.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase)) sumsUrl = url;
            }
            if (setupUrl is null || sumsUrl is null)
            {
                Log.Debug("UPDATE", $"v{latest} has no Setup or checksum file");
                return null;
            }

            string sums = await http.GetStringAsync(sumsUrl, token);
            string? expected = sums.Split('\n')
                .Select(l => l.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                .Where(p => p.Length >= 2 && p[^1].TrimStart('*').Equals(SetupName, StringComparison.OrdinalIgnoreCase))
                .Select(p => p[0]).FirstOrDefault();
            if (expected is null)
            {
                Log.Write($"Update v{latest}: the checksum file doesn't list the Setup. Skipped.");
                return null;
            }
            return new Release(latest, setupUrl, expected);
        }
        catch (Exception ex)
        {
            Log.Debug("UPDATE", "couldn't check GitHub: " + ex.Message);
            return null;
        }
    }

    /// <summary>Downloads a release's Setup, checks it against its checksum and keeps it in the updates folder. Progress is 0 to 1.</summary>
    private static async Task<bool> DownloadAsync(Release release, IProgress<double>? progress, CancellationToken token)
    {
        string temp = Path.Combine(Folder, "download.tmp");
        try
        {
            Directory.CreateDirectory(Folder);
            using var http = NewClient(TimeSpan.FromMinutes(2));
            using var response = await http.GetAsync(release.SetupUrl, HttpCompletionOption.ResponseHeadersRead, token);
            response.EnsureSuccessStatusCode();
            long total = response.Content.Headers.ContentLength ?? 0;

            await using (var stream = await response.Content.ReadAsStreamAsync(token))
            await using (var file = File.Create(temp))
            {
                var buffer = new byte[81920];
                long done = 0;
                int read;
                while ((read = await stream.ReadAsync(buffer, token)) > 0)
                {
                    await file.WriteAsync(buffer.AsMemory(0, read), token);
                    done += read;
                    if (total > 0) progress?.Report(Math.Min(1.0, done / (double)total));
                }
            }

            string actual;
            await using (var file = File.OpenRead(temp)) actual = Convert.ToHexString(await SHA256.HashDataAsync(file, token));
            if (!actual.Equals(release.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                Log.Write($"Update v{release.Version}: the download didn't match its checksum. Skipped.");
                return false;
            }

            File.Move(temp, Path.Combine(Folder, Prefix + release.Version + ".exe"), overwrite: true);
            foreach (var old in PendingSetups().Where(p => p.Version < release.Version)) Remove(old.Path, old.Version);
            progress?.Report(1.0);
            return true;
        }
        catch (Exception ex)
        {
            Log.Write($"Update v{release.Version}: the download failed ({ex.Message}).");
            return false;
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
        }
    }

    private static HttpClient NewClient(TimeSpan timeout)
    {
        var http = new HttpClient { Timeout = timeout };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("EVE-IW-Preview/" + AppInfo.Version);
        return http;
    }

    // ---------- helpers ----------

    private static List<(string Path, Version Version)> PendingSetups()
    {
        var list = new List<(string, Version)>();
        if (!Directory.Exists(Folder)) return list;
        foreach (string file in Directory.GetFiles(Folder, Prefix + "*.exe"))
        {
            var version = Parse(Path.GetFileNameWithoutExtension(file)[Prefix.Length..]);
            if (version is not null) list.Add((file, version));
        }
        return list;
    }

    private static void Remove(string path, Version version)
    {
        try { File.Delete(path); } catch { }
        try { File.Delete(Path.Combine(Folder, "tried-" + version)); } catch { }
    }

    /// <summary>"0.19.22" (a "-rc.1" ending is ignored). Null if it isn't a version.</summary>
    private static Version? Parse(string text)
    {
        int dash = text.IndexOf('-');
        if (dash >= 0) text = text[..dash];
        return Version.TryParse(text.Trim(), out var v) ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : null;
    }

    /// <summary>
    /// True only for the copy the Setup installed. A copy run from anywhere else (the repo's build folders, Downloads) is never
    /// replaced: the update would install somewhere else and reopen the old copy, over and over.
    /// </summary>
    private static bool IsInstalledCopy(string exe)
    {
        try
        {
            foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
            {
                using var key = hive.OpenSubKey(InstallerKey);
                string? location = key?.GetValue("InstallLocation") as string;
                if (string.IsNullOrWhiteSpace(location)) continue;
                string folder = Path.GetFullPath(location).TrimEnd('\\');
                string mine = Path.GetDirectoryName(Path.GetFullPath(exe))?.TrimEnd('\\') ?? "";
                if (string.Equals(folder, mine, StringComparison.OrdinalIgnoreCase)) return true;
            }
        }
        catch
        {
            // can't tell: treat it as not installed
        }
        return false;
    }

    private static bool OtherCopyRunning()
    {
        string name = Path.GetFileNameWithoutExtension(Environment.ProcessPath ?? "EVE-IW-Preview");
        var others = Process.GetProcessesByName(name);
        bool any = others.Any(p => p.Id != Environment.ProcessId);
        foreach (var p in others) p.Dispose();
        return any;
    }

    private static string Quote(string path) => path.Replace("'", "''");
}






