// EVE-IW-Preview
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
// This program is free software, licensed under the GNU GPL version 3. It comes with NO WARRANTY. See the LICENSE file.
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using AUTZ.IronWorks.Preview.Core;

namespace AUTZ.IronWorks.Preview.Services;

/// <summary>
/// Finds EVE's own settings files (core_char_*.dat / core_user_*.dat under %LOCALAPPDATA%\CCP\EVE) and copies one
/// character's complete UI profile to others - the community "rename the core_char file" method, with backups.
/// EVE rewrites these files when a client logs out, so every write here only happens while no client is running.
/// </summary>
internal static class EveSettingsService
{
    /// <summary>One settings profile folder EVE has used (settings_Default, settings_Multibox, ...).</summary>
    public sealed record ProfileFolder(string Path, string Name, DateTime LastWrite);

    /// <summary>One character's settings file.</summary>
    public sealed record CharFile(string Path, long CharacterId, long Size, DateTime LastWrite);

    /// <summary>One backup we took before overwriting a target.</summary>
    public sealed record Backup(string Path, long CharacterId, string ProfileName, DateTime Taken, long Size);

    private const string CharPrefix = "core_char_";

    public static string EveRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CCP", "EVE");

    public static string BackupFolder => Path.Combine(AppInfo.DataFolder, "settings-backups");

    /// <summary>True while any EVE client process is running: the files must not be touched then.</summary>
    public static bool AnyClientRunning()
    {
        try { return Process.GetProcessesByName("exefile").Length > 0; }
        catch { return false; }      // can't tell: refuse would be safer, but a scan failure shouldn't lock the page
    }

    /// <summary>Every settings folder EVE has used here, most recently written first. Empty when EVE has never run.</summary>
    public static IReadOnlyList<ProfileFolder> FindProfileFolders()
    {
        var list = new List<ProfileFolder>();
        try
        {
            if (!Directory.Exists(EveRoot)) return list;
            foreach (var cache in Directory.EnumerateDirectories(EveRoot))
            {
                IEnumerable<string> profiles;
                try { profiles = Directory.EnumerateDirectories(cache); }
                catch { continue; }
                foreach (var folder in profiles)
                {
                    string name = Path.GetFileName(folder);
                    if (!name.StartsWith("settings_", StringComparison.OrdinalIgnoreCase)) continue;
                    DateTime newest = DateTime.MinValue;
                    foreach (var file in SafeFiles(folder, "core_char_*.dat"))
                    {
                        DateTime written = File.GetLastWriteTime(file);
                        if (written > newest) newest = written;
                    }
                    if (newest > DateTime.MinValue) list.Add(new ProfileFolder(folder, name, newest));
                }
            }
        }
        catch (Exception ex) { Log.Write("EVE settings folder scan failed: " + ex.Message); }
        return list.OrderByDescending(f => f.LastWrite).ToList();
    }

    /// <summary>Every core_char file in a settings folder, most recently used first.</summary>
    public static IReadOnlyList<CharFile> ListCharacters(ProfileFolder folder)
    {
        var list = new List<CharFile>();
        foreach (var file in SafeFiles(folder.Path, CharPrefix + "*.dat"))
        {
            string stem = Path.GetFileNameWithoutExtension(file);          // core_char_123456789
            string raw = stem[CharPrefix.Length..];
            if (!long.TryParse(raw, out long id) || id <= 0) continue;
            try
            {
                var info = new FileInfo(file);
                list.Add(new CharFile(file, id, info.Length, info.LastWriteTime));
            }
            catch { }
        }
        return list.OrderByDescending(c => c.LastWrite).ToList();
    }

    /// <summary>The backups we have taken, newest first. Name: core_char_&lt;id&gt;_&lt;timestamp&gt;_&lt;profile folder&gt;.dat</summary>
    public static IReadOnlyList<Backup> ListBackups()
    {
        var list = new List<Backup>();
        foreach (var file in SafeFiles(BackupFolder, "core_char_*.dat"))
        {
            string raw = Path.GetFileName(file)[CharPrefix.Length..];
            int first = raw.IndexOf('_');
            int last = raw.LastIndexOf('_');
            if (first <= 0 || last <= first) continue;
            if (!long.TryParse(raw[..first], out long id)) continue;
            string profile = raw[(last + 1)..];
            try
            {
                var info = new FileInfo(file);
                list.Add(new Backup(file, id, profile, info.LastWriteTime, info.Length));
            }
            catch { }
        }
        return list.OrderByDescending(b => b.Taken).ToList();
    }

    /// <summary>Copies a character file into the backup folder under its canonical name
    /// (core_char_&lt;id&gt;_&lt;timestamp&gt;_&lt;profile folder&gt;.dat) and returns the backup path.
    /// ListBackups/Restore parse that name back apart.</summary>
    public static string BackupFile(string targetPath, long characterId)
    {
        Directory.CreateDirectory(BackupFolder);
        string stamp = DateTime.Now.ToString("yyyyMMddHHmmssfff");
        string profile = new DirectoryInfo(Path.GetDirectoryName(targetPath)!).Name;
        string dest = Path.Combine(BackupFolder, $"{CharPrefix}{characterId}_{stamp}_{profile}.dat");
        File.Copy(targetPath, dest, overwrite: true);
        return dest;
    }

    /// <summary>What happened to one target.</summary>
    public sealed record CopyResult(long CharacterId, bool Ok, string Message);

    /// <summary>Copies the source character's file over each target's own file. Every target is backed up first and
    /// the copy is hash-verified. The caller must have checked that no EVE client is running.</summary>
    public static IReadOnlyList<CopyResult> CopyToTargets(CharFile source, IEnumerable<long> targetIds)
    {
        var results = new List<CopyResult>();
        string sourceHash = Hash(source.Path);
        Directory.CreateDirectory(BackupFolder);

        foreach (long id in targetIds.Distinct())
        {
            if (id == source.CharacterId) { results.Add(new CopyResult(id, false, "that is the source character")); continue; }
            string targetPath = Path.Combine(Path.GetDirectoryName(source.Path) ?? "", CharPrefix + id + ".dat");
            if (!File.Exists(targetPath))
            {
                results.Add(new CopyResult(id, false, "no settings file yet - log this character in once first"));
                continue;
            }
            try
            {
                BackupFile(targetPath, id);                 // back the target up before it is overwritten

                File.Copy(source.Path, targetPath, overwrite: true);
                if (Hash(targetPath) != sourceHash)
                    throw new IOException("the copied file does not match the source");
                results.Add(new CopyResult(id, true, "copied"));
                Log.Debug("EVEUI", $"UI profile copied: {source.CharacterId} -> {id}");
            }
            catch (Exception ex)
            {
                Log.Write($"EVE settings copy to {id} failed: {ex.Message}");
                results.Add(new CopyResult(id, false, ex.Message));
            }
        }
        return results;
    }

    /// <summary>Puts a backup back over the character file it came from (the current file is backed up first).
    /// The caller must have checked that no EVE client is running.</summary>
    public static CopyResult Restore(Backup backup)
    {
        try
        {
            var folders = FindProfileFolders();
            // the folder the backup came from, or the first folder that still has this character's file
            ProfileFolder? folder = folders.FirstOrDefault(f => f.Name == backup.ProfileName)
                                   ?? folders.FirstOrDefault(f => File.Exists(Path.Combine(f.Path, CharPrefix + backup.CharacterId + ".dat")));
            if (folder is null) return new CopyResult(backup.CharacterId, false, "the profile folder is gone");
            string targetPath = Path.Combine(folder.Path, CharPrefix + backup.CharacterId + ".dat");
            if (!File.Exists(targetPath)) return new CopyResult(backup.CharacterId, false, "the character's settings file is gone");

            BackupFile(targetPath, backup.CharacterId);     // the file about to be replaced is backed up first
            File.Copy(backup.Path, targetPath, overwrite: true);
            Log.Debug("EVEUI", $"settings restored for {backup.CharacterId} from {Path.GetFileName(backup.Path)}");
            return new CopyResult(backup.CharacterId, true, "restored");
        }
        catch (Exception ex)
        {
            Log.Write($"EVE settings restore failed: {ex.Message}");
            return new CopyResult(backup.CharacterId, false, ex.Message);
        }
    }

    /// <summary>Character name -> id, through public ESI (one call for every name). Names EVE doesn't know are left out.</summary>
    public static async Task<Dictionary<string, long>> ResolveIdsAsync(IEnumerable<string> names, CancellationToken ct)
    {
        var wanted = names.Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var found = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        if (wanted.Length == 0) return found;
        try
        {
            using var http = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All })
            {
                Timeout = TimeSpan.FromSeconds(10)
            };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("EVE-IW-Preview/" + AppInfo.Version);
            using var content = new StringContent(JsonSerializer.Serialize(wanted), System.Text.Encoding.UTF8);
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
            using var response = await http.PostAsync("https://esi.evetech.net/latest/universe/ids/", content, ct);
            response.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            if (!doc.RootElement.TryGetProperty("characters", out var rows) || rows.ValueKind != JsonValueKind.Array) return found;
            foreach (var row in rows.EnumerateArray())
            {
                if (!row.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.Number) continue;
                if (!row.TryGetProperty("name", out var name) || name.ValueKind != JsonValueKind.String) continue;
                found[name.GetString() ?? ""] = id.GetInt64();
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex) { Log.Debug("EVEUI", "character id lookup failed: " + ex.GetType().Name); }
        return found;
    }

    private static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static IEnumerable<string> SafeFiles(string folder, string pattern)
    {
        try { return Directory.EnumerateFiles(folder, pattern); }
        catch { return []; }
    }
}
