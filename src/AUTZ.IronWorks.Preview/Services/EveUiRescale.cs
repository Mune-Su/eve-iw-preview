// EVE-IW-Preview
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
// This program is free software, licensed under the GNU GPL version 3. It comes with NO WARRANTY. See the LICENSE file.
using AUTZ.IronWorks.Preview.Core;

namespace AUTZ.IronWorks.Preview.Services;

/// <summary>
/// Rescales EVE's saved window layouts to the current display resolution, so windows don't come back off-screen
/// after a resolution change (e.g. 3440x1440 -> 1920x1080). EVE stores every window as
/// (x, y, w, h, savedResW, savedResH) under windows/windowSizesAndPositions_* in core_char_*.dat; only the
/// windows saved at the file's own (most common) resolution are touched - windows saved on a different monitor
/// are left alone. Every file is decoded with BlueMarshal, round-trip verified, backed up and only then
/// overwritten; the caller must have checked that no EVE client is running (the client rewrites these files
/// when a character logs out).
/// </summary>
internal static class EveUiRescale
{
    /// <summary>What one AdaptAll run did.</summary>
    public sealed record Stats(int FilesScanned, int FilesAdapted, int WindowsMoved, int Failed, int FromW, int FromH, int ToW, int ToH)
    {
        public string Summary =>
            FilesAdapted == 0
                ? Failed == 0
                    ? "Nothing to adapt: the layouts already match this display."
                    : $"No file could be read ({Failed} failed) - see preview.log."
                : $"Adapted {FilesAdapted} character file(s), {WindowsMoved} window(s), {FromW}x{FromH} -> {ToW}x{ToH}" +
                  (Failed > 0 ? $". {Failed} file(s) failed - see preview.log." : ".");
    }

    /// <summary>The resolution most saved windows were written at (across the first ten files), or null when
    /// nothing could be read. This is the layout's own resolution.</summary>
    public static (int W, int H)? DominantResolution(IEnumerable<string> paths)
    {
        var counts = new Dictionary<(int W, int H), int>();
        int files = 0;
        foreach (var path in paths)
        {
            if (++files > 10) break;
            try
            {
                foreach (var res in RowResolutions(File.ReadAllBytes(path)))
                {
                    counts.TryGetValue(res, out int n);
                    counts[res] = n + 1;
                }
            }
            catch { }                                   // unreadable file: leave it out of the vote
        }
        if (counts.Count == 0) return null;
        return counts.OrderByDescending(kv => kv.Value).First().Key;
    }

    /// <summary>The display to adapt layouts to: the manual override if that monitor is still connected, else
    /// wherever EVE's window was last seen, else the primary display. Returns its size and device name.</summary>
    public static (int W, int H, string Device) TargetDisplay(string overrideDevice, string lastEveDevice)
    {
        var all = Win32Host.Monitors();
        Win32Host.Monitor? found = null;
        if (!string.IsNullOrWhiteSpace(overrideDevice))
            foreach (var m in all)
                if (m.Device.Equals(overrideDevice, StringComparison.OrdinalIgnoreCase)) { found = m; break; }
        if (found is null && !string.IsNullOrWhiteSpace(lastEveDevice))
            foreach (var m in all)
                if (m.Device.Equals(lastEveDevice, StringComparison.OrdinalIgnoreCase)) { found = m; break; }
        if (found is null)
            foreach (var m in all)
                if (m.Primary) { found = m; break; }
        var pick = found ?? all[0];
        return (pick.Bounds.Width, pick.Bounds.Height, pick.Device);
    }

    /// <summary>Adapts every character file in every settings folder to toW x toH. Never throws for a single bad
    /// file - those are counted in Failed. The caller must have checked that no EVE client is running.</summary>
    public static Stats AdaptAll(int toW, int toH)
    {
        int scanned = 0, adapted = 0, moved = 0, failed = 0, fromW = 0, fromH = 0;
        foreach (var folder in EveSettingsService.FindProfileFolders())
        {
            foreach (var file in EveSettingsService.ListCharacters(folder))
            {
                scanned++;
                try
                {
                    int n = AdaptFile(file.Path, file.CharacterId, toW, toH, out int fw, out int fh);
                    if (n > 0)
                    {
                        adapted++;
                        moved += n;
                        if (fromW == 0) { fromW = fw; fromH = fh; }   // the resolution the adapted files were saved at
                    }
                }
                catch (Exception ex)
                {
                    failed++;
                    Log.Write($"EVE UI layout adapt failed for {file.CharacterId}: {ex.Message}");
                }
            }
        }
        return new Stats(scanned, adapted, moved, failed, fromW, fromH, toW, toH);
    }

    /// <summary>Rewrites one file's window positions. Returns how many windows were changed, and the resolution
    /// the file's layouts were saved at (0 when the file has no layout table).</summary>
    private static int AdaptFile(string path, long characterId, int toW, int toH, out int fromW, out int fromH)
    {
        fromW = fromH = 0;
        byte[] original = File.ReadAllBytes(path);
        if (BlueMarshal.Decode(original) is not BmDict root) return 0;
        if (BlueMarshal.Get(root, "windows") is not BmDict windows) return 0;

        var tables = PositionTables(windows).ToList();

        // the file's own resolution = what most of its windows were saved at
        var counts = new Dictionary<(int W, int H), int>();
        foreach (var table in tables)
            foreach (var pair in table.Pairs)
                if (Row(pair.Value, out var items) && Res(items, out int rw, out int rh))
                {
                    counts.TryGetValue((rw, rh), out int n);
                    counts[(rw, rh)] = n + 1;
                }
        if (counts.Count == 0) return 0;
        var from = counts.OrderByDescending(kv => kv.Value).First().Key;
        fromW = from.W; fromH = from.H;
        if (fromW == toW && fromH == toH) return 0;           // already matches this display: leave the file alone

        int changed = 0;
        foreach (var table in tables)
        {
            foreach (var pair in table.Pairs)
            {
                if (!Row(pair.Value, out var items) || !Res(items, out int rw, out int rh)) continue;
                // same monitor = same screen width (heights can differ slightly, e.g. a taskbar-era capture);
                // windows saved on a differently-sized monitor are left alone
                if (rw != fromW || Math.Abs(rh - fromH) > fromH / 10) continue;
                double x = Num(items[0]), y = Num(items[1]), w = Num(items[2]), h = Num(items[3]);
                if (double.IsNaN(x) || double.IsNaN(y) || double.IsNaN(w) || double.IsNaN(h)) continue;

                // each row's saved resolution is its own coordinate space; sizes scale uniformly (the smaller
                // of the two axis factors) so windows keep their shape - scaling X and Y by different factors
                // distorts them - and the smaller factor keeps a fully-inside window fully inside without
                // clamping. Positions map per axis so a window keeps its relative spot on the screen.
                // only pull a window fully into view when it was fully in view before (a window EVE itself left
                // hanging over the edge keeps its proportional overhang, which also keeps a later switch back
                // drift-free)
                double sxr = (double)toW / rw, syr = (double)toH / rh;
                double scale = Math.Min(sxr, syr);
                bool inside = x >= 0 && y >= 0 && x + w <= rw && y + h <= rh;
                int nw = Math.Clamp((int)Math.Round(w * scale), 1, toW);
                int nh = Math.Clamp((int)Math.Round(h * scale), 1, toH);
                int nx = (int)Math.Round(x * sxr);
                int ny = (int)Math.Round(y * syr);
                if (inside)
                {
                    nx = Math.Clamp(nx, 0, Math.Max(0, toW - nw));
                    ny = Math.Clamp(ny, 0, Math.Max(0, toH - nh));
                }
                items[0] = new BmInt(nx);
                items[1] = new BmInt(ny);
                items[2] = new BmInt(nw);
                items[3] = new BmInt(nh);
                items[4] = new BmInt(toW);
                items[5] = new BmInt(toH);
                changed++;
            }
        }
        if (changed == 0) return 0;

        // gate: what we are about to write must decode back to exactly this tree
        byte[] rewritten = BlueMarshal.Encode(root);
        if (BlueMarshal.DumpJson(BlueMarshal.Decode(rewritten)) != BlueMarshal.DumpJson(root))
            throw new IOException("the rewritten layout did not round-trip");

        EveSettingsService.BackupFile(path, characterId);
        File.WriteAllBytes(path, rewritten);
        Log.Write($"EVE UI layout: {changed} window(s) in {Path.GetFileName(path)} rescaled {fromW}x{fromH} -> {toW}x{toH}");
        return changed;
    }

    /// <summary>All windowSizesAndPositions_* tables in the windows section.</summary>
    private static IEnumerable<BmDict> PositionTables(BmDict windows) =>
        windows.Pairs
            .Where(p => BlueMarshal.AsText(p.Key)?.StartsWith("windowSizesAndPositions", StringComparison.Ordinal) == true)
            .Select(p => p.Value).OfType<BmTuple>()
            .Where(t => t.Items.Count >= 2)
            .Select(t => t.Items[1]).OfType<BmDict>();

    /// <summary>A window row: the (x, y, w, h, resW, resH) tuple.</summary>
    private static bool Row(BmValue value, out List<BmValue> items)
    {
        if (value is BmTuple t && t.Items.Count >= 6) { items = t.Items; return true; }
        items = null!;
        return false;
    }

    private static bool Res(List<BmValue> items, out int w, out int h)
    {
        double dw = Num(items[4]), dh = Num(items[5]);
        w = (int)Math.Round(dw);
        h = (int)Math.Round(dh);
        return !double.IsNaN(dw) && !double.IsNaN(dh) && w >= 320 && h >= 240;
    }

    private static double Num(BmValue v) => v switch
    {
        BmInt i => i.Value,
        BmFloat f => f.Value,
        BmLong l => (double)l.Value,
        _ => double.NaN
    };

    private static IEnumerable<(int W, int H)> RowResolutions(byte[] bytes)
    {
        BmValue? root = null;
        try { root = BlueMarshal.Decode(bytes); }
        catch { }
        if (root is not BmDict dict || BlueMarshal.Get(dict, "windows") is not BmDict windows) yield break;
        foreach (var table in PositionTables(windows))
            foreach (var pair in table.Pairs)
                if (Row(pair.Value, out var items) && Res(items, out int w, out int h))
                    yield return (w, h);
    }
}
