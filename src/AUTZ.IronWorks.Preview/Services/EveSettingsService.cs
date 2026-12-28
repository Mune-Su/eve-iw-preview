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
/// character's UI profile to others, with backups. Character copies are selective: each target keeps its own
/// destination and Regional Market search, and its My Contracts owner filter is rewritten to its own name.
/// EVE rewrites these files when a client logs out, so every write here only happens while no client is running.
/// </summary>
internal static class EveSettingsService
{
    /// <summary>One settings profile folder EVE has used (settings_Default, settings_Multibox, ...).</summary>
    public sealed record ProfileFolder(string Path, string Name, DateTime LastWrite);

    /// <summary>One character's settings file.</summary>
    public sealed record CharFile(string Path, long CharacterId, long Size, DateTime LastWrite);

    /// <summary>One account's settings file (core_user_&lt;id&gt;.dat - the file EVE keeps per logged-in account).</summary>
    public sealed record UserFile(string Path, long AccountId, long Size, DateTime LastWrite);

    /// <summary>One backup we took before overwriting or deleting a file. IsAccount = it is a core_user backup.</summary>
    public sealed record Backup(string Path, long Id, string ProfileName, DateTime Taken, long Size, bool IsAccount);

    private const string CharPrefix = "core_char_";
    private const string UserPrefix = "core_user_";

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

    /// <summary>Every core_user file in a settings folder, most recently used first.</summary>
    public static IReadOnlyList<UserFile> ListAccounts(ProfileFolder folder)
    {
        var list = new List<UserFile>();
        foreach (var file in SafeFiles(folder.Path, UserPrefix + "*.dat"))
        {
            string stem = Path.GetFileNameWithoutExtension(file);          // core_user_123456789
            string raw = stem[UserPrefix.Length..];
            if (!long.TryParse(raw, out long id) || id <= 0) continue;
            try
            {
                var info = new FileInfo(file);
                list.Add(new UserFile(file, id, info.Length, info.LastWriteTime));
            }
            catch { }
        }
        return list.OrderByDescending(a => a.LastWrite).ToList();
    }

    /// <summary>The backups we have taken, newest first. Only one is kept per file (per character and per account):
    /// anything older - including the pile earlier versions left behind - is removed here. Name:
    /// &lt;core_char_ or core_user_&gt;&lt;id&gt;_&lt;timestamp&gt;_&lt;profile folder&gt;.dat</summary>
    public static IReadOnlyList<Backup> ListBackups()
    {
        var list = new List<Backup>();
        foreach (var (file, isAccount) in PrefixedFiles(CharPrefix, "core_user_*.dat"))
        {
            string raw = Path.GetFileName(file)[(isAccount ? UserPrefix : CharPrefix).Length..];
            int first = raw.IndexOf('_');
            int last = raw.LastIndexOf('_');
            if (first <= 0 || last <= first) continue;
            if (!long.TryParse(raw[..first], out long id)) continue;
            string profile = raw[(last + 1)..];
            try
            {
                var info = new FileInfo(file);
                list.Add(new Backup(file, id, profile, info.LastWriteTime, info.Length, isAccount));
            }
            catch { }
        }
        // one backup per file: the newest of each id stays, every older twin goes (a file we can't parse the
        // name of is left alone - better than guessing at a delete)
        var keep = new Dictionary<(long Id, bool IsAccount), Backup>();
        foreach (var backup in list.OrderByDescending(b => b.Taken))
            if (keep.ContainsKey((backup.Id, backup.IsAccount))) TryDelete(backup.Path);
            else keep[(backup.Id, backup.IsAccount)] = backup;
        return keep.Values.OrderByDescending(b => b.Taken).ToList();
    }

    /// <summary>Every core_char file in the backup folder, then every core_user file, each tagged with its kind.</summary>
    private static IEnumerable<(string Path, bool IsAccount)> PrefixedFiles(string prefix, string otherPattern)
    {
        foreach (var file in SafeFiles(BackupFolder, prefix + "*.dat")) yield return (file, false);
        foreach (var file in SafeFiles(BackupFolder, otherPattern)) yield return (file, true);
    }

    /// <summary>Copies a file into the backup folder under its own name plus a timestamp
    /// (core_char_&lt;id&gt;_&lt;timestamp&gt;_&lt;profile folder&gt;.dat) and returns the backup path. Only one
    /// backup per file is kept: every older backup of the same id is deleted, so the slot always holds the state
    /// right before the last write. ListBackups/Restore parse that name back apart.</summary>
    public static string BackupFile(string targetPath, long id)
    {
        Directory.CreateDirectory(BackupFolder);
        string stamp = DateTime.Now.ToString("yyyyMMddHHmmssfff");
        string profile = new DirectoryInfo(Path.GetDirectoryName(targetPath)!).Name;
        string stem = Path.GetFileNameWithoutExtension(targetPath);            // core_char_123 / core_user_456
        string dest = Path.Combine(BackupFolder, $"{stem}_{stamp}_{profile}.dat");
        File.Copy(targetPath, dest, overwrite: true);
        foreach (string old in SafeFiles(BackupFolder, stem + "_*.dat"))       // same id only: the "_" after it
            if (!old.Equals(dest, StringComparison.OrdinalIgnoreCase)) TryDelete(old);   // keeps core_char_1234 out
        return dest;
    }

    /// <summary>Deletes a file, ignoring a failure (a locked backup must not fail the write it was taken for).</summary>
    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) { Log.Debug("EVEUI", "old backup not removed: " + ex.GetType().Name); }
    }

    /// <summary>What happened to one target (the id is a character id or an account id, depending on the call).</summary>
    public sealed record CopyResult(long Id, bool Ok, string Message);

    /// <summary>Copies the source character's settings onto each target's own file, keeping the target's
    /// destination and Regional Market search/selection and replacing the My Contracts owner with the target's
    /// name. Every target is backed up first and the rebuilt file is written via a temp file and hash-verified.
    /// A target whose name is unknown or whose file cannot be decoded/rebuilt is skipped without being touched.
    /// The caller must have checked that no EVE client is running.</summary>
    public static IReadOnlyList<CopyResult> CopyToTargets(CharFile source, IEnumerable<long> targetIds,
        IReadOnlyDictionary<long, string> targetNames)
    {
        var results = new List<CopyResult>();
        Directory.CreateDirectory(BackupFolder);

        byte[] sourceBytes;
        try
        {
            sourceBytes = File.ReadAllBytes(source.Path);
        }
        catch (Exception ex)
        {
            Log.Write("EVE character settings source read failed: " + ex.Message);
            foreach (long id in targetIds.Distinct())
                results.Add(new CopyResult(id, false, "the source settings file could not be read"));
            return results;
        }

        foreach (long id in targetIds.Distinct())
        {
            if (id == source.CharacterId) { results.Add(new CopyResult(id, false, "that is the source character")); continue; }
            string targetPath = Path.Combine(Path.GetDirectoryName(source.Path) ?? "", CharPrefix + id + ".dat");
            if (!File.Exists(targetPath))
            {
                results.Add(new CopyResult(id, false, "no settings file yet - log this character in once first"));
                continue;
            }
            if (!targetNames.TryGetValue(id, out string? targetName) || string.IsNullOrWhiteSpace(targetName))
            {
                results.Add(new CopyResult(id, false, "its character name is not known yet - Refresh while online and try again"));
                continue;
            }

            byte[] rebuilt;
            try
            {
                rebuilt = EveSettingsSelective.BuildCopy(sourceBytes, File.ReadAllBytes(targetPath), targetName);
            }
            catch (Exception ex)
            {
                Log.Write($"EVE character settings rebuild for {id} failed: {ex.Message}");
                results.Add(new CopyResult(id, false, "could not update its settings file: " + ex.Message));
                continue;
            }
            results.Add(WriteVerified(rebuilt, targetPath, id, "character"));
        }
        return results;
    }

    /// <summary>Copies one account's core_user file over each target account's own file - the account half of the
    /// copy page. Backed up first, hash-verified. The caller must have checked that no EVE client is running.</summary>
    public static IReadOnlyList<CopyResult> CopyAccountsToTargets(ProfileFolder folder, long sourceAccountId, IEnumerable<long> targetIds)
    {
        var results = new List<CopyResult>();
        string sourcePath = Path.Combine(folder.Path, UserPrefix + sourceAccountId + ".dat");
        if (!File.Exists(sourcePath)) return [new CopyResult(sourceAccountId, false, "the account's settings file is gone")];
        string sourceHash = Hash(sourcePath);
        Directory.CreateDirectory(BackupFolder);

        foreach (long id in targetIds.Distinct())
        {
            if (id == sourceAccountId) { results.Add(new CopyResult(id, false, "that is the source account")); continue; }
            string targetPath = Path.Combine(folder.Path, UserPrefix + id + ".dat");
            if (!File.Exists(targetPath))
            {
                results.Add(new CopyResult(id, false, "no settings file yet - log into that account once first"));
                continue;
            }
            results.Add(CopyOne(sourcePath, sourceHash, targetPath, id, "account"));
        }
        return results;
    }

    /// <summary>One verified copy: back the target up, overwrite it, then compare hashes.</summary>
    private static CopyResult CopyOne(string sourcePath, string sourceHash, string targetPath, long id, string what)
    {
        try
        {
            BackupFile(targetPath, id);                     // back the target up before it is overwritten
            File.Copy(sourcePath, targetPath, overwrite: true);
            if (Hash(targetPath) != sourceHash)
                throw new IOException("the copied file does not match the source");
            Log.Debug("EVEUI", $"{what} settings copied: {id}");
            return new CopyResult(id, true, "copied");
        }
        catch (Exception ex)
        {
            Log.Write($"EVE {what} settings copy to {id} failed: {ex.Message}");
            return new CopyResult(id, false, ex.Message);
        }
    }

    /// <summary>Backs the target up, writes the rebuilt bytes to a temp file, swaps it over the target and
    /// hash-verifies the final file. The temp file is always removed.</summary>
    private static CopyResult WriteVerified(byte[] bytes, string targetPath, long id, string what)
    {
        string? tempPath = null;
        try
        {
            BackupFile(targetPath, id);                     // back the target up before it is overwritten
            string folder = Path.GetDirectoryName(targetPath) ?? "";
            tempPath = Path.Combine(folder, $".eve-iw-copy-{id}-{Guid.NewGuid():N}.tmp");
            File.WriteAllBytes(tempPath, bytes);
            string expectedHash = Convert.ToHexString(SHA256.HashData(bytes));
            if (Hash(tempPath) != expectedHash)
                throw new IOException("the rebuilt settings file did not write correctly");
            File.Move(tempPath, targetPath, overwrite: true);
            tempPath = null;
            if (Hash(targetPath) != expectedHash)
                throw new IOException("the written file does not match the rebuilt settings");
            Log.Debug("EVEUI", $"{what} settings copied: {id}");
            return new CopyResult(id, true, "copied");
        }
        catch (Exception ex)
        {
            Log.Write($"EVE {what} settings copy to {id} failed: {ex.Message}");
            return new CopyResult(id, false, ex.Message);
        }
        finally
        {
            if (tempPath is not null) TryDelete(tempPath);
        }
    }

    /// <summary>Removes a departed character's settings file completely: no backup of it is kept anywhere - not
    /// even one an earlier copy took - and if the character logs in again, CCP creates a brand-new file. The
    /// caller must have checked that no EVE client is running (EVE rewrites these files at logout).</summary>
    public static CopyResult DeleteCharacterFile(ProfileFolder folder, long characterId)
    {
        try
        {
            string path = Path.Combine(folder.Path, CharPrefix + characterId + ".dat");
            bool hadFile = File.Exists(path);
            if (hadFile) File.Delete(path);
            int purged = 0;                                     // backups of a removed character go too
            foreach (string old in SafeFiles(BackupFolder, CharPrefix + characterId + "_*.dat"))
            {
                TryDelete(old);
                if (!File.Exists(old)) purged++;
            }
            if (!hadFile && purged == 0) return new CopyResult(characterId, false, "no settings file in this folder");
            Log.Debug("EVEUI", $"character settings file removed for good: {characterId} (file: {hadFile}, backups: {purged})");
            return new CopyResult(characterId, true, "deleted");
        }
        catch (Exception ex)
        {
            Log.Write($"EVE settings delete for {characterId} failed: {ex.Message}");
            return new CopyResult(characterId, false, ex.Message);
        }
    }

    /// <summary>Removes an account's settings file (core_user_&lt;id&gt;.dat) completely, with every backup of it -
    /// the account half of "remove this account". Nothing else on disk belongs to the account: the characters'
    /// own files go through <see cref="DeleteCharacterFile"/>. The caller must have checked that no EVE client
    /// is running (EVE rewrites these files at logout).</summary>
    public static CopyResult DeleteUserFile(ProfileFolder folder, long accountId)
    {
        try
        {
            string path = Path.Combine(folder.Path, UserPrefix + accountId + ".dat");
            bool hadFile = File.Exists(path);
            if (hadFile) File.Delete(path);
            int purged = 0;                                     // backups of a removed account go too
            foreach (string old in SafeFiles(BackupFolder, UserPrefix + accountId + "_*.dat"))
            {
                TryDelete(old);
                if (!File.Exists(old)) purged++;
            }
            if (!hadFile && purged == 0) return new CopyResult(accountId, false, "no account file in this folder");
            Log.Debug("EVEUI", $"account settings file removed for good: {accountId} (file: {hadFile}, backups: {purged})");
            return new CopyResult(accountId, true, "deleted");
        }
        catch (Exception ex)
        {
            Log.Write($"EVE account settings delete for {accountId} failed: {ex.Message}");
            return new CopyResult(accountId, false, ex.Message);
        }
    }

    /// <summary>The private account code the app already uses for a running client (ClientDiagnostics reads it from
    /// the launcher's LauncherData argument, which is base64 of "eve-online:tranquility::&lt;account id&gt;:").
    /// Recomputed here from the core_user file name so an account can be matched to the character it last showed
    /// (State.ClientLabels) without a client running. The code is salted and never stored.</summary>
    public static string AccountSignature(long accountId)
    {
        string launcherData = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes($"eve-online:tranquility::{accountId}:"));
        return Log.ArgCode(launcherData);
    }

    /// <summary>Puts a backup back over the file it came from (the current file is backed up first; if the file was
    /// deleted, the backup simply becomes the file again). The caller must have checked that no EVE client is running.</summary>
    public static CopyResult Restore(Backup backup)
    {
        try
        {
            var folders = FindProfileFolders();
            string prefix = backup.IsAccount ? UserPrefix : CharPrefix;
            // the folder the backup came from, or the first folder that still has this file
            ProfileFolder? folder = folders.FirstOrDefault(f => f.Name == backup.ProfileName)
                                   ?? folders.FirstOrDefault(f => File.Exists(Path.Combine(f.Path, prefix + backup.Id + ".dat")));
            if (folder is null) return new CopyResult(backup.Id, false, "the profile folder is gone");
            string targetPath = Path.Combine(folder.Path, prefix + backup.Id + ".dat");

            if (File.Exists(targetPath))
            {
                // there is only one backup slot per file, so the backup being restored has to survive the new
                // backup: stage it aside first, then back the current file up (which clears the slot), then write.
                string staged = Path.Combine(Path.GetTempPath(), $"eve-iw-restore-{Guid.NewGuid():N}.dat");
                File.Copy(backup.Path, staged, overwrite: true);
                try
                {
                    BackupFile(targetPath, backup.Id);      // the file about to be replaced is backed up first
                    CopyVerified(staged, targetPath, backup.Id, "restored");
                }
                finally { TryDelete(staged); }
            }
            else                                            // the file was deleted: the backup becomes it again
            {
                CopyVerified(backup.Path, targetPath, backup.Id, "restored");
            }
            Log.Debug("EVEUI", $"settings restored for {backup.Id} from {Path.GetFileName(backup.Path)}");
            return new CopyResult(backup.Id, true, "restored");
        }
        catch (Exception ex)
        {
            Log.Write($"EVE settings restore failed: {ex.Message}");
            return new CopyResult(backup.Id, false, ex.Message);
        }
    }

    /// <summary>Copies a file and checks the copy by hash; throws when they don't match.</summary>
    private static void CopyVerified(string from, string to, long id, string what)
    {
        string expected = Hash(from);
        File.Copy(from, to, overwrite: true);
        if (Hash(to) != expected) throw new IOException($"the copied {what} file does not match its source ({id})");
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

    /// <summary>Character id -> name, through public ESI (one call for up to 100 ids). Ids ESI doesn't know are
    /// left out. The other direction of <see cref="ResolveIdsAsync"/> - used to name the settings files on the
    /// EVE UI page, which only know their id.</summary>
    public static async Task<Dictionary<long, string>> ResolveNamesAsync(IEnumerable<long> ids, CancellationToken ct)
    {
        var wanted = ids.Where(i => i > 0).Distinct().ToArray();
        var found = new Dictionary<long, string>();
        if (wanted.Length == 0) return found;
        try
        {
            using var http = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All })
            {
                Timeout = TimeSpan.FromSeconds(10)
            };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("EVE-IW-Preview/" + AppInfo.Version);
            for (int start = 0; start < wanted.Length; start += 100)          // ESI's limit per request
            {
                var chunk = wanted[start..Math.Min(start + 100, wanted.Length)];
                foreach (var pair in await PostNamesAsync(http, chunk, ct))
                    found[pair.Key] = pair.Value;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex) { Log.Debug("EVEUI", "character name lookup failed: " + ex.GetType().Name); }
        return found;
    }

    /// <summary>One batch to ESI. ESI answers 404 for a whole request containing any id it doesn't know, so a
    /// rejected batch is asked again one id at a time: an unknown id then simply drops out and every other
    /// character still gets its name. A failure that isn't an HTTP answer (no network, timeout) is not retried -
    /// every id would fail the same way.</summary>
    private static async Task<Dictionary<long, string>> PostNamesAsync(HttpClient http, long[] ids, CancellationToken ct)
    {
        try { return await PostNamesOnce(http, ids, ct); }
        catch (HttpRequestException ex) when (ex.StatusCode is not null && ids.Length > 1) { }

        var found = new Dictionary<long, string>();
        foreach (long id in ids)
        {
            try { foreach (var pair in await PostNamesOnce(http, [id], ct)) found[pair.Key] = pair.Value; }
            catch (HttpRequestException) { }               // this id is unknown to ESI (404): it stays unnamed
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (TaskCanceledException) { break; }       // timeout - the network is gone, stop asking
        }
        return found;
    }

    /// <summary>POSTs ids to ESI's universe/names and returns id -> name.</summary>
    private static async Task<Dictionary<long, string>> PostNamesOnce(HttpClient http, long[] ids, CancellationToken ct)
    {
        var found = new Dictionary<long, string>();
        using var content = new StringContent(JsonSerializer.Serialize(ids), System.Text.Encoding.UTF8);
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
        using var response = await http.PostAsync("https://esi.evetech.net/latest/universe/names/", content, ct);
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return found;
        foreach (var row in doc.RootElement.EnumerateArray())
        {
            if (!row.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.Number) continue;
            if (!row.TryGetProperty("name", out var name) || name.ValueKind != JsonValueKind.String) continue;
            found[id.GetInt64()] = name.GetString() ?? "";
        }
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
