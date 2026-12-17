// EVE-IW-Preview
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
// This program is free software, licensed under the GNU GPL version 3. It comes with NO WARRANTY. See the LICENSE file.
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using AUTZ.IronWorks.Preview.Core;

namespace AUTZ.IronWorks.Preview.Services;

/// <summary>
/// Named EVE UI templates: one character's core_char file plus one account's core_user file, saved under
/// %LOCALAPPDATA%\EVE-IronWorks-Preview\templates\&lt;name&gt;\ - deliberately separate from the automatic
/// settings-backups. EVE stores no char -> account mapping on disk, so which core_user is saved is chosen
/// when saving and which one it replaces is chosen when applying. Every write is backed up first and
/// hash-verified; the caller must have checked that no EVE client is running.
/// </summary>
internal static class EveUiTemplateStore
{
    /// <summary>One saved template.</summary>
    public sealed record Template(string Name, string Path, long CharId, long UserId, DateTime Saved);

    /// <summary>template.json inside a template folder.</summary>
    private sealed record Manifest(long CharId, long UserId, string SourceFolder, string SavedUtc);

    public static string Folder => Path.Combine(AppInfo.DataFolder, "templates");
    private const string CharFile = "core_char.dat";
    private const string UserFile = "core_user.dat";

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>Every saved template, newest first. Unreadable folders are skipped.</summary>
    public static IReadOnlyList<Template> List()
    {
        var list = new List<Template>();
        try
        {
            foreach (var dir in Directory.EnumerateDirectories(Folder))
            {
                try
                {
                    string manifestPath = Path.Combine(dir, "template.json");
                    if (!File.Exists(manifestPath)) continue;
                    var m = JsonSerializer.Deserialize<Manifest>(File.ReadAllText(manifestPath));
                    if (m is null) continue;
                    string name = Path.GetFileName(dir);
                    if (!File.Exists(Path.Combine(dir, CharFile))) continue;
                    list.Add(new Template(name, dir, m.CharId, m.UserId,
                        DateTime.TryParse(m.SavedUtc, out var when) ? when : File.GetLastWriteTime(dir)));
                }
                catch { }                       // one broken folder must not hide the rest
            }
        }
        catch { }
        return list.OrderByDescending(t => t.Saved).ToList();
    }

    /// <summary>The account (core_user) ids present in a settings folder, most recently used first.</summary>
    public static IReadOnlyList<long> ListUserIds(string folder)
    {
        var ids = new List<long>();
        foreach (var file in SafeFiles(folder, "core_user_*.dat"))
        {
            string raw = Path.GetFileNameWithoutExtension(file)["core_user_".Length..];
            if (long.TryParse(raw, out long id) && id > 0) ids.Add(id);
        }
        return ids.OrderByDescending(id => File.GetLastWriteTime(Path.Combine(folder, $"core_user_{id}.dat"))).ToList();
    }

    /// <summary>Saves the source character's file and one account's file under a template name. The name is
    /// sanitised into a folder name. Returns null on success, otherwise a short message for a status line.</summary>
    public static string? Save(string name, EveSettingsService.CharFile source, long userId, string sourceFolder)
    {
        name = (name ?? "").Trim();
        if (name.Length == 0) return "Give the template a name.";
        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        name = name.Trim('.', ' ');
        if (name.Length == 0) return "That name cannot be used as a folder name.";
        try
        {
            string userSource = Path.Combine(sourceFolder, $"core_user_{userId}.dat");
            if (userId <= 0 || !File.Exists(userSource)) return "Choose an account whose settings file exists in this folder.";

            string dir = Path.Combine(Folder, name);
            Directory.CreateDirectory(dir);
            CopyVerified(source.Path, Path.Combine(dir, CharFile));
            CopyVerified(userSource, Path.Combine(dir, UserFile));
            var manifest = new Manifest(source.CharacterId, userId, sourceFolder, DateTime.UtcNow.ToString("o"));
            File.WriteAllText(Path.Combine(dir, "template.json"), JsonSerializer.Serialize(manifest, Json));
            Log.Write($"EVE UI template '{name}' saved: character {source.CharacterId}, account {userId}");
            return null;
        }
        catch (Exception ex)
        {
            Log.Write($"EVE UI template save failed: {ex.Message}");
            return "Couldn't save the template: " + ex.Message;
        }
    }

    /// <summary>What happened to one apply target.</summary>
    public sealed record ApplyResult(long CharacterId, bool Ok, string Message);

    /// <summary>Writes the template's character file over each target character, and - when targetUserId &gt; 0 -
    /// the template's account file over that account's. Targets are backed up first and every copy is
    /// hash-verified. The caller must have checked that no EVE client is running.</summary>
    public static IReadOnlyList<ApplyResult> ApplyTo(Template template, IEnumerable<long> targetCharIds,
        long targetUserId, string folder)
    {
        var results = new List<ApplyResult>();
        string templateChar = Path.Combine(template.Path, CharFile);
        if (!File.Exists(templateChar))
        {
            results.Add(new ApplyResult(0, false, "the template's character file is missing"));
            return results;
        }
        string wantedHash = Hash(templateChar);

        foreach (long id in targetCharIds.Distinct())
        {
            if (id == template.CharId) { results.Add(new ApplyResult(id, false, "that is the character the template was saved from")); continue; }
            string targetPath = Path.Combine(folder, $"core_char_{id}.dat");
            if (!File.Exists(targetPath))
            {
                results.Add(new ApplyResult(id, false, "no settings file yet - log this character in once first"));
                continue;
            }
            try
            {
                EveSettingsService.BackupFile(targetPath, id);           // back the target up before it is overwritten
                File.Copy(templateChar, targetPath, overwrite: true);
                if (Hash(targetPath) != wantedHash) throw new IOException("the copied file does not match the template");
                results.Add(new ApplyResult(id, true, "applied"));
                Log.Debug("EVEUI", $"template '{template.Name}' applied to character {id}");
            }
            catch (Exception ex)
            {
                Log.Write($"EVE UI template apply to {id} failed: {ex.Message}");
                results.Add(new ApplyResult(id, false, ex.Message));
            }
        }

        if (targetUserId > 0) results.Add(ApplyAccount(template, targetUserId, folder));
        return results;
    }

    /// <summary>Puts the template's account file over one account's own (backed up first, hash-verified).</summary>
    private static ApplyResult ApplyAccount(Template template, long userId, string folder)
    {
        string templateUser = Path.Combine(template.Path, UserFile);
        string targetPath = Path.Combine(folder, $"core_user_{userId}.dat");
        if (!File.Exists(templateUser)) return new ApplyResult(userId, false, "the template has no account settings file");
        if (!File.Exists(targetPath)) return new ApplyResult(userId, false, "that account has no settings file here yet - log it in once first");
        try
        {
            // back the account file up under its own name (EveSettingsService.BackupFile names backups core_char_*)
            Directory.CreateDirectory(EveSettingsService.BackupFolder);
            string stamp = DateTime.Now.ToString("yyyyMMddHHmmssfff");
            string profile = new DirectoryInfo(folder).Name;
            File.Copy(targetPath, Path.Combine(EveSettingsService.BackupFolder, $"core_user_{userId}_{stamp}_{profile}.dat"), overwrite: true);

            string wanted = Hash(templateUser);
            File.Copy(templateUser, targetPath, overwrite: true);
            if (Hash(targetPath) != wanted) throw new IOException("the copied file does not match the template");
            Log.Write($"EVE UI template '{template.Name}' applied to account {userId}");
            return new ApplyResult(userId, true, "applied");
        }
        catch (Exception ex)
        {
            Log.Write($"EVE UI template account apply to {userId} failed: {ex.Message}");
            return new ApplyResult(userId, false, ex.Message);
        }
    }

    /// <summary>Deletes a template folder. Returns null on success, otherwise a short message.</summary>
    public static string? Delete(Template template)
    {
        try
        {
            Directory.Delete(template.Path, recursive: true);
            Log.Write($"EVE UI template '{template.Name}' deleted");
            return null;
        }
        catch (Exception ex) { return "Couldn't delete the template: " + ex.Message; }
    }

    private static void CopyVerified(string from, string to)
    {
        string wanted = Hash(from);
        File.Copy(from, to, overwrite: true);
        if (Hash(to) != wanted) throw new IOException("the copied file does not match its source");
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
