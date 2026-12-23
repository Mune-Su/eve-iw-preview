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
    private const string RepoApi = "https://api.github.com/repos/Mune-Su/eve-iw-preview";
    private const string LatestApi = RepoApi + "/releases/latest";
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
            PopoutLayout.Flush();           // popout windows only save on events: write their layout to disk before closing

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

    /// <summary>Checks release metadata only. Never downloads or installs. Title and Items are the new version's own
    /// changelog entry, so the pop-up can show what is in the version you are about to update to.</summary>
    public sealed record UpdateStatus(bool Available, bool Error, string Version, string Notes, string Title, string[] Items);
    private static Release? _latest;
    public static void StartChecks(Func<bool> enabled) { }
    public static void Stop() { }
    public static async Task<UpdateStatus> CheckLatestAsync()
  {
      var current = Parse(AppInfo.Version);
      if (current is null) return new(false, true, "", "", "", []);
      try
      {
          using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(12));
          using var http = NewClient(TimeSpan.FromSeconds(12));
          using var doc = JsonDocument.Parse(await http.GetStringAsync(LatestApi, cts.Token));
          var root = doc.RootElement;
          string tag = (root.GetProperty("tag_name").GetString() ?? "").Trim();
          var remote = Parse(tag.TrimStart('v', 'V'));
          if (remote is null) return new(false, true, "", "", "", []);
          if (remote <= current) { _latest = null; return new(false, false, remote.ToString(), "", "", []); }
          string notes = root.TryGetProperty("body", out var body) ? body.GetString() ?? "" : "";
          _latest = await FindNewerAsync(current, cts.Token);
          if (_latest is null) return new(false, true, remote.ToString(), "", "", []);
          var (title, items) = await ChangelogSectionAsync(http, tag, remote.ToString(), cts.Token);
          if (items.Length == 0) items = BodyItems(notes);      // no changelog at that tag: the release's own notes
          return new(true, false, remote.ToString(), notes, title, items);
      }
      catch (Exception ex)
      {
          Log.Write("Update check failed: " + ex.Message);
          return new(false, true, "", "", "", []);
      }
  }

    /// <summary>The new version's own entry from the CHANGELOG.md published with its tag: its title and bullet points.
    /// This is the same text the What's-new pop-up shows after updating. Never throws.</summary>
    private static async Task<(string Title, string[] Items)> ChangelogSectionAsync(HttpClient http, string tag, string version, CancellationToken token)
    {
        try
        {
            using var doc = JsonDocument.Parse(await http.GetStringAsync(
                RepoApi + "/contents/CHANGELOG.md?ref=" + Uri.EscapeDataString(tag), token));
            string text = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(doc.RootElement.GetProperty("content").GetString() ?? ""));
            var lines = text.Replace("\r\n", "\n").Split('\n');
            string marker = "## v" + version;
            int start = -1;
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (!line.StartsWith(marker, StringComparison.OrdinalIgnoreCase)) continue;
                // "## v0.20.2" must not match "## v0.20.24": the heading has to end there or carry " - title".
                string rest = line[marker.Length..];
                if (rest.Length == 0 || rest.StartsWith(" - ") || rest.StartsWith('-')) { start = i; break; }
            }
            if (start < 0) return ("", []);
            string heading = lines[start].Trim();
            int dash = heading.IndexOf(" - ", StringComparison.Ordinal);
            string title = dash >= 0 ? heading[(dash + 3)..].Trim() : "";
            var items = new List<string>();
            for (int i = start + 1; i < lines.Length && !lines[i].TrimStart().StartsWith("## "); i++)
            {
                string line = lines[i].Trim();
                if (line.StartsWith("- ")) items.Add(line[2..].Trim());
            }
            return (title, items.ToArray());
        }
        catch (Exception ex)
        {
            Log.Debug("UPDATE", "couldn't read the new version's changelog: " + ex.GetType().Name);
            return ("", []);
        }
    }

    /// <summary>The release's own notes as bullet points (GitHub writes "What's Changed" lines there).</summary>
    private static string[] BodyItems(string notes)
    {
        if (string.IsNullOrWhiteSpace(notes)) return [];
        var items = new List<string>();
        foreach (string raw in notes.Replace("\r\n", "\n").Split('\n'))
        {
            string line = raw.Trim();
            if (!line.StartsWith("* ") && !line.StartsWith("- ")) continue;
            string text = line[2..].Trim().Replace("**", "");
            if (text.Length == 0 || text.StartsWith("Full Changelog", StringComparison.OrdinalIgnoreCase)) continue;
            items.Add(text);
        }
        return items.ToArray();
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

  // ---------- roll back ----------

    /// <summary>The version we deliberately went back from: while this marker exists the start-up check won't
    /// offer that exact version again (a genuinely newer release still shows). The next deliberate
    /// "Check for Updates" clears it.</summary>
    private static string RollbackMarker => Path.Combine(Folder, "rolled-back-from");

    /// <summary>True when this version was just rolled back from and must not be offered again on its own.</summary>
    public static bool RollbackSuppresses(string version)
    {
        try
        {
            return File.Exists(RollbackMarker) &&
                   File.ReadAllText(RollbackMarker).Trim().Equals(version, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    /// <summary>Called by a deliberate "Check for Updates": the user wants to hear about every version again.</summary>
    public static void ClearRollbackSuppression()
    {
        try { if (File.Exists(RollbackMarker)) File.Delete(RollbackMarker); } catch { }
    }

    // ---------- the version you were on before your last update ----------

    private static string LastRunMarker => Path.Combine(Folder, "last-run-version");
    private static string PreviousVersionMarker => Path.Combine(Folder, "previous-version");

    /// <summary>Called once at every start. Remembers which version you were running before the one that is running
    /// now, so "Roll back" can return you to it even when you skipped several releases in between. Going back
    /// leaves the remembered version alone (it is still older than the one you are on). Never throws.</summary>
    public static void RememberVersionChange()
    {
        try
        {
            var current = Parse(AppInfo.Version);
            if (current is null) return;
            Directory.CreateDirectory(Folder);
            var last = File.Exists(LastRunMarker) ? Parse(File.ReadAllText(LastRunMarker).Trim()) : null;
            if (last is null || last == current)
            {
                if (last is null) File.WriteAllText(LastRunMarker, current.ToString());
                return;
            }
            if (last < current)
            {
                File.WriteAllText(PreviousVersionMarker, last.ToString());   // an update: the version we just left
                Log.Write($"Version changed v{last} -> v{current}: v{last} is the roll-back version.");
            }
            else
            {
                var kept = RememberedPreviousVersion();                       // a roll-back: keep it only if it is still older
                if (kept is null || kept >= current) { try { File.Delete(PreviousVersionMarker); } catch { } }
            }
            File.WriteAllText(LastRunMarker, current.ToString());
        }
        catch (Exception ex) { Log.Debug("UPDATE", "couldn't remember the version change: " + ex.GetType().Name); }
    }

    /// <summary>The version you ran before your last update, when it is older than this one. Null when unknown.</summary>
    private static Version? RememberedPreviousVersion()
    {
        try
        {
            var current = Parse(AppInfo.Version);
            if (current is null || !File.Exists(PreviousVersionMarker)) return null;
            var previous = Parse(File.ReadAllText(PreviousVersionMarker).Trim());
            return previous is not null && previous < current ? previous : null;
        }
        catch { return null; }
    }

    /// <summary>The same version as a string for the roll-back confirm dialog, or null when it isn't known.</summary>
    public static string? RememberedPrevious() => RememberedPreviousVersion()?.ToString();

    /// <summary>What "Roll back" would install: the version, and whether it is the one you were on before your
    /// last update (true) or just the newest older release (false: nothing was remembered, or it can't be fetched).</summary>
    public sealed record RollbackTarget(string Version, bool IsYourPrevious);

    /// <summary>The release "Roll back" would install, or null when there is nothing to go back to (never throws).</summary>
    public static async Task<RollbackTarget?> CheckRollbackAsync()
    {
        var found = await FindRollbackReleaseAsync();
        return found is null ? null : new RollbackTarget(found.Value.Release.Version.ToString(), found.Value.IsYourPrevious);
    }

    /// <summary>The release to go back to: the version you were on before your last update when it is still
    /// published with a Setup and checksum; otherwise the newest older release that has them.</summary>
    private static async Task<(Release Release, bool IsYourPrevious)?> FindRollbackReleaseAsync()
    {
        var current = Parse(AppInfo.Version);
        if (current is null) return null;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            using var http = NewClient(TimeSpan.FromSeconds(12));

            var previous = RememberedPreviousVersion();
            if (previous is not null)
            {
                try
                {
                    using var one = JsonDocument.Parse(await http.GetStringAsync(RepoApi + "/releases/tags/v" + previous, cts.Token));
                    var release = await OlderReleaseAsync(one.RootElement, current, http, cts.Token);
                    if (release is not null) return (release, true);
                }
                catch (Exception ex)
                {
                    Log.Debug("UPDATE", $"v{previous} isn't available to roll back to: {ex.GetType().Name}");
                }
            }

            using var doc = JsonDocument.Parse(await http.GetStringAsync(RepoApi + "/releases?per_page=30", cts.Token));
            foreach (var entry in doc.RootElement.EnumerateArray())
            {
                if (entry.TryGetProperty("draft", out var draft) && draft.GetBoolean()) continue;
                if (entry.TryGetProperty("prerelease", out var pre) && pre.GetBoolean()) continue;
                var release = await OlderReleaseAsync(entry, current, http, cts.Token);
                if (release is not null) return (release, false);
            }
        }
        catch (Exception ex)
        {
            Log.Debug("UPDATE", "rollback check failed: " + ex.Message);
        }
        return null;
    }

    /// <summary>One release-list entry as a Release, when it is older than <paramref name="current"/> and
    /// ships the Setup together with the checksum file that lists it.</summary>
    private static async Task<Release?> OlderReleaseAsync(JsonElement entry, Version current, HttpClient http, CancellationToken token)
    {
        var version = Parse((entry.GetProperty("tag_name").GetString() ?? "").Trim().TrimStart('v', 'V'));
        if (version is null || version >= current) return null;

        string? setupUrl = null, sumsUrl = null;
        foreach (var asset in entry.GetProperty("assets").EnumerateArray())
        {
            string name = asset.GetProperty("name").GetString() ?? "";
            string url = asset.GetProperty("browser_download_url").GetString() ?? "";
            if (name.Equals(SetupName, StringComparison.OrdinalIgnoreCase)) setupUrl = url;
            else if (name.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase)) sumsUrl = url;
        }
        if (setupUrl is null || sumsUrl is null) return null;

        string sums = await http.GetStringAsync(sumsUrl, token);
        string? expected = sums.Split('\n')
            .Select(l => l.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .Where(p => p.Length >= 2 && p[^1].TrimStart('*').Equals(SetupName, StringComparison.OrdinalIgnoreCase))
            .Select(p => p[0]).FirstOrDefault();
        return expected is null ? null : new Release(version, setupUrl, expected);
    }

    /// <summary>Only called by the Roll back button: downloads the previous release's Setup, checks it against
    /// its checksum, and starts it the moment this app closes. Returns a user-visible outcome.</summary>
    public static async Task<(bool Started, string Message)> RollbackOnDemandAsync()
    {
        string? exe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exe) || !IsInstalledCopy(exe))
            return (false, "Rolling back requires the installed copy of EVE-IW-Preview.");
        if (OtherCopyRunning()) return (false, "Close the other EVE-IW-Preview copy first.");
        var target = await FindRollbackReleaseAsync();
        if (target is null) return (false, "There's no older release to roll back to.");
        var release = target.Value.Release;

        bool downloaded = false;
        string failure = "Couldn't download or verify the older release. Check the log.";
        var window = new UpdateWindow(release.Version.ToString());
        window.Opened += async (_, _) =>
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(3));
                downloaded = await DownloadAsync(release, new Progress<double>(window.SetProgress), cts.Token);
                if (downloaded) { window.SetInstalling(); await Task.Delay(500); }
            }
            catch (Exception ex) { failure = ex.Message; Log.Write("Rollback download failed: " + ex.Message); }
            finally { window.Finish(); }
        };
        await AUTZ.IronWorks.Preview.Views.Dialogs.ShowModalAsync(window, null);
        if (!downloaded) return (false, failure);

        string setup = Path.Combine(Folder, Prefix + release.Version + ".exe");
        File.WriteAllText(SkipChangelogMarker, release.Version.ToString());   // no What's-new for the version we go back to
        File.WriteAllText(RollbackMarker, AppInfo.Version);                  // and don't offer the version we just left
        PopoutLayout.Flush();           // popout windows only save on events: write their layout to disk before closing

        // Same hand-off as an update, but the Setup is the older one: wait for this app to close, install
        // silently (Inno Setup replaces the newer files in place), then reopen the app.
        string script =
            $"Wait-Process -Id {Environment.ProcessId} -Timeout 30 -ErrorAction SilentlyContinue; " +
            $"Start-Process -FilePath '{Quote(setup)}' -ArgumentList '/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/SP-' -Wait; " +
            $"Start-Process -FilePath '{Quote(exe)}'";
        var start = new ProcessStartInfo("powershell.exe",
            "-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -Command \"" + script + "\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };
        Process.Start(start)?.Dispose();
        Log.Write($"Rolling back to v{release.Version} (from v{AppInfo.Version}).");
        return (true, $"Rolling back to v{release.Version}.");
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







