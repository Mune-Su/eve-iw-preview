using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Threading;
using AUTZ.IronWorks.Preview.Core;
using AUTZ.IronWorks.Preview.Models;
using AUTZ.IronWorks.Preview.Services;
namespace AUTZ.IronWorks.Preview.Views;
internal sealed class IntelWindow : Window
{
    private sealed class IdLink
    {
        public string Category { get; set; } = "";
        public int Id { get; set; }
    }
    private static readonly string CacheFile = Path.Combine(AppInfo.DataFolder, "intel-id-cache.json");
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(25) };
    // EVE writes "[ 2026.11.30 10:05:41 ] Sender > ..." into chat logs.
    private static readonly Regex LogTime = new(@"^[^\w\[]*\[\s*(?<t>\d{4}\.\d{2}\.\d{2}\s+\d{2}:\d{2}:\d{2})\s*\]");
    private static readonly Regex Tokens = new(@"[A-Za-z0-9][A-Za-z0-9'’._-]*");
    private static readonly Regex Urls = new(@"https?://[^\s<>]+", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex CodeSystem = new(@"(?<system>[A-Z0-9]{2,8}-[A-Z0-9]{1,4}\*?)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "the", "and", "for", "with", "from", "this", "that", "has", "have", "was", "were", "are", "not", "new", "no",
        "green", "blue", "yellow", "red", "intel", "local", "beacons", "beacon", "threats", "incoming", "system",
        "systems", "jump", "jumps", "gate", "gates", "hip", "fleet", "ping", "pings", "fc", "pap", "status",
        "doctrine", "formup", "location", "current", "comm", "comms", "message", "broadcast", "report", "clr", "clear"
    };
    private readonly AppSettings _settings;
    private readonly SemaphoreSlim _limit = new(8);
    private readonly Dictionary<string, long> _offsets = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
    private readonly Queue<string> _seenOrder = new();
    private readonly List<string> _channels = new();
    private readonly Dictionary<string, IdLink?> _ids = new(StringComparer.OrdinalIgnoreCase);
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private const int FeedLimit = 500;
    private readonly StackPanel _feedRows = new();
    private readonly ScrollViewer _feed = new()
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
    };
    private bool _polling;
    public IntelWindow(AppSettings? settings = null)
    {
        _settings = settings ?? ProfileStore.LoadActive().Settings;
        Title = "Intel Scanner"; Width = 850; Height = 650;
        Background = IronTheme.Get("BrushBg", Brushes.Black); Foreground = IronTheme.Text;
        _channels.AddRange((_settings.IntelChannels ?? new List<string>()).Where(x => !string.IsNullOrWhiteSpace(x)));
        try
        {
            if (File.Exists(CacheFile))
                foreach (var pair in JsonSerializer.Deserialize<Dictionary<string, IdLink?>>(File.ReadAllText(CacheFile)) ?? new())
                    _ids[pair.Key] = pair.Value;
        }
        catch { }
        var root = new DockPanel { Margin = new Thickness(12) };
        _feed.Background = IronTheme.Get("BrushInput", Brushes.Black);
        _feed.Content = _feedRows;
        root.Children.Add(_feed); Content = root;
        Loaded += (_, _) => { if (Tag as string != "iron-chrome") { Tag = "iron-chrome"; IronWindowChrome.Attach(this, "Intel Scanner"); } };
        PopoutLayout.Track("Intel", this);
        _timer.Tick += async (_, _) => await Poll();
        Loaded += (_, _) => { _ = Poll(); _timer.Start(); };
        Closed += (_, _) => { _timer.Stop(); SaveCache(); };
    }
    private void SaveCache()
    {
        try
        {
            Directory.CreateDirectory(AppInfo.DataFolder);
            File.WriteAllText(CacheFile, JsonSerializer.Serialize(_ids.ToDictionary(x => x.Key, x => x.Value)));
        }
        catch (Exception ex) { Log.Debug("INTEL", "ID cache save failed: " + ex.GetType().Name); }
    }
    private bool Selected(string filename)
    {
        string stem = Path.GetFileNameWithoutExtension(filename);
        return _channels.Any(c => stem.Equals(c, StringComparison.OrdinalIgnoreCase) || stem.StartsWith(c + "_", StringComparison.OrdinalIgnoreCase));
    }
    private static DateTime ParseTime(string line)
    {
        var match = LogTime.Match(line);
        // EVE chat logs write UTC timestamps. Convert to local time before display.
        return match.Success && DateTime.TryParseExact(match.Groups["t"].Value, "yyyy.MM.dd HH:mm:ss",
            CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out DateTime time) ? time.ToLocalTime() : DateTime.Now;
    }
    private static string Body(string line)
    {
        int at = line.IndexOf('>');
        return at < 0 ? line : line[(at + 1)..].Trim();
    }
    private static string Sender(string line)
    {
        int at = line.IndexOf('>');
        if (at < 0) return "?";
        string left = line[..at].Trim();
        int close = left.LastIndexOf(']');
        if (close >= 0) left = left[(close + 1)..].Trim();
        return left.Length == 0 ? "?" : left;
    }
    private static string? FindSystem(string body)
    {
        string cleaned = Urls.Replace(body, " ");
        var code = CodeSystem.Match(cleaned);
        if (code.Success) return code.Value.TrimEnd('*');
        foreach (Match token in Tokens.Matches(cleaned))
            if (UniverseData.SystemsByName.TryGetValue(token.Value.TrimEnd('*'), out var known))
                return known.Name;
        return null;
    }
    private static IEnumerable<string> Candidates(string body)
    {
        string cleaned = Urls.Replace(body, " ");
        var tokens = Tokens.Matches(cleaned);
        for (int i = 0; i < tokens.Count; i++)
        {
            for (int length = Math.Min(4, tokens.Count - i); length >= 1; length--)
            {
                var group = tokens.Skip(i).Take(length).ToArray();
                if (group.Any(x => StopWords.Contains(x.Value))) continue;
                string candidate = string.Join(" ", group.Select(x => x.Value));
                if (candidate.Length >= 2) yield return candidate;
            }
        }
    }
    private async Task ResolveAsync(IEnumerable<string> names)
    {
        var pending = names.Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(x => !_ids.ContainsKey(x)).ToList();
        foreach (var chunk in pending.Chunk(40))
        {
            try
            {
                await _limit.WaitAsync();
                string json;
                try
                {
                    using var response = await Http.PostAsync("https://esi.evetech.net/latest/universe/ids/?datasource=tranquility",
                        new StringContent(JsonSerializer.Serialize(chunk), Encoding.UTF8, "application/json"));
                    if (!response.IsSuccessStatusCode) continue;
                    json = await response.Content.ReadAsStringAsync();
                }
                finally { _limit.Release(); }
                using var doc = JsonDocument.Parse(json);
                var wanted = new HashSet<string>(chunk, StringComparer.OrdinalIgnoreCase);
                // Character names win over ships; then systems, corporations and alliances.
                foreach (var (property, category) in new[]
                {
                    ("characters", "character"), ("systems", "system"), ("corporations", "corporation"),
                    ("alliances", "alliance"), ("inventory_types", "ship")
                })
                {
                    if (!doc.RootElement.TryGetProperty(property, out var rows)) continue;
                    foreach (var row in rows.EnumerateArray())
                    {
                        string name = row.TryGetProperty("name", out var nameElement) ? nameElement.GetString() ?? "" : "";
                        if (!wanted.Contains(name) || _ids.ContainsKey(name)) continue;
                        int id = row.TryGetProperty("id", out var idElement) ? idElement.GetInt32() : 0;
                        if (id > 0) _ids[name] = new IdLink { Category = category, Id = id };
                    }
                }
                foreach (string name in chunk.Where(x => !_ids.ContainsKey(x))) _ids[name] = null;
            }
            catch (Exception ex) { Log.Debug("INTEL", "ESI name lookup failed: " + ex.GetType().Name); }
        }
    }
    private static Uri KillUri(IdLink link) => link.Category switch
    {
        "character" => new Uri($"https://zkillboard.com/character/{link.Id}/"),
        "corporation" => new Uri($"https://zkillboard.com/corporation/{link.Id}/"),
        "alliance" => new Uri($"https://zkillboard.com/alliance/{link.Id}/"),
        "system" => new Uri($"https://zkillboard.com/system/{link.Id}/"),
        "ship" => new Uri($"https://zkillboard.com/ship/{link.Id}/"),
        _ => new Uri("https://zkillboard.com/")
    };
    private static Run TextRun(string text, IBrush? brush = null, FontWeight weight = default)
    {
        var run = new Run { Text = text };
        if (brush is not null) run.Foreground = brush;
        if (weight != default) run.FontWeight = weight;
        return run;
    }
    // LinkUi.Link returns a clickable Avalonia Control (HyperlinkButton/TextBlock). If it ever
    // returns an Inline instead, Inline also derives from Control, so InlineCollection.Add works.
    private static void AddLink(InlineCollection inlines, string text, Uri uri)
    {
        object link = LinkUi.Link(text, uri);
        if (link is Control control) inlines.Add(control);
        else inlines.Add(TextRun(text, IronTheme.Info));
    }
    private void AddLinkedText(TextBlock target, string text)
    {
        var inlines = target.Lines();
        var tokens = Tokens.Matches(Urls.Replace(text, " "));
        int position = 0;
        for (int i = 0; i < tokens.Count;)
        {
            int start = tokens[i].Index;
            if (start > position) inlines.Add(TextRun(text[position..start]));
            int end = tokens[i].Index + tokens[i].Length;
            IdLink? found = null;
            int used = 0;
            for (int length = Math.Min(4, tokens.Count - i); length >= 1; length--)
            {
                var group = tokens.Skip(i).Take(length).ToArray();
                if (group.Any(x => StopWords.Contains(x.Value))) continue;
                string candidate = string.Join(" ", group.Select(x => x.Value));
                if (candidate.Length < 2 || !_ids.TryGetValue(candidate, out var link) || link is null) continue;
                found = link; used = length;
                end = tokens[i + length - 1].Index + tokens[i + length - 1].Length;
                break;
            }
            if (found is not null)
            {
                AddLink(inlines, text[start..end], KillUri(found));
                i += used; position = end;
            }
            else
            {
                inlines.Add(TextRun(text[start..end]));
                i++; position = end;
            }
        }
        if (position < text.Length) inlines.Add(TextRun(text[position..]));
    }
    private IdLink? SystemLink(string? system)
    {
        if (string.IsNullOrWhiteSpace(system)) return null;
        if (_ids.TryGetValue(system, out var resolved) && resolved is not null &&
            resolved.Category.Equals("system", StringComparison.OrdinalIgnoreCase))
            return resolved;
        return UniverseData.SystemsByName.TryGetValue(system, out var known)
            ? new IdLink { Category = "system", Id = known.Id }
            : null;
    }
    private void InsertEntry(string channel, string line, DateTime time)
    {
        string body = Body(line);
        string? system = FindSystem(body);
        string intel = system is null ? body
            : Regex.Replace(body, Regex.Escape(system), " ", RegexOptions.IgnoreCase).Replace("*", " ").Trim();
        if (intel.EndsWith("clr", StringComparison.OrdinalIgnoreCase) || intel.Length == 0) intel = "clear";

        var block = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = IronTheme.Text, Margin = new Thickness(0, 0, 0, 5) };
        block.Lines().Add(TextRun($"[{time:HH:mm:ss}] {Sender(line)}  ", IronTheme.Muted));
        block.Lines().Add(TextRun(channel, IronTheme.Accent, FontWeight.SemiBold));
        if (system is not null)
        {
            block.Lines().Add(TextRun("  SYSTEM: ", IronTheme.Info, FontWeight.SemiBold));
            var systemLink = SystemLink(system);
            if (systemLink is not null)
                AddLink(block.Lines(), system, KillUri(systemLink));
            else
                block.Lines().Add(TextRun(system, IronTheme.Info, FontWeight.SemiBold));
        }
        block.Lines().Add(TextRun("  INTEL: ", IronTheme.Muted));
        AddLinkedText(block, intel);
        _feedRows.Children.Add(block); // Oldest first, as in the log.
        if (_feedRows.Children.Count > FeedLimit) _feedRows.Children.RemoveAt(0);
    }
    private async Task Poll()
    {
        if (_polling) return;
        _polling = true;
        try
        {
            string folder = string.IsNullOrWhiteSpace(_settings.ChatLogFolder)
                ? LogMonitorService.DefaultChatFolder
                : _settings.ChatLogFolder.Trim();
            if (!Directory.Exists(folder) || _channels.Count == 0) return;
            var files = Directory.EnumerateFiles(folder, "*.txt").Select(x => new FileInfo(x))
                .Where(x => x.LastWriteTimeUtc > DateTime.UtcNow.AddDays(-2) && Selected(x.Name))
                .OrderByDescending(x => x.LastWriteTimeUtc).Take(250);
            var pending = new List<(string Channel, string Line, DateTime Time)>();
            foreach (var file in files)
            {
                long offset = _offsets.TryGetValue(file.FullName, out long saved) ? saved : 0;
                if (file.Length < offset) offset = 0;
                long available = file.Length - offset;
                if (available < 2) continue;
                using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                stream.Seek(offset, SeekOrigin.Begin);
                int readSize = (int)Math.Min(available, 512 * 1024);
                if (readSize % 2 != 0) readSize--;
                if (readSize <= 0) continue;
                byte[] bytes = new byte[readSize]; int read = stream.Read(bytes, 0, readSize); read -= read % 2;
                if (read <= 0) continue;
                string text = Encoding.Unicode.GetString(bytes, 0, read);
                int end = text.LastIndexOf('\n');
                if (end < 0) continue;
                string complete = text[..(end + 1)];
                _offsets[file.FullName] = offset + Encoding.Unicode.GetByteCount(complete);
                string channel = _channels.First(c => Path.GetFileNameWithoutExtension(file.Name).Equals(c, StringComparison.OrdinalIgnoreCase) ||
                    Path.GetFileNameWithoutExtension(file.Name).StartsWith(c + "_", StringComparison.OrdinalIgnoreCase));
                foreach (string raw in complete.Split('\n'))
                {
                    string line = raw.Trim().TrimStart('\uFEFF');
                    if (!LogTime.IsMatch(line) || !line.Contains('>')) continue;
                    // The same report can be written into several clients' channel logs.
                    string key = channel.ToLowerInvariant() + "|" + line;
                    if (!_seen.Add(key)) continue;
                    _seenOrder.Enqueue(key);
                    while (_seenOrder.Count > 10000) _seen.Remove(_seenOrder.Dequeue());
                    pending.Add((channel, line, ParseTime(line)));
                }
            }
            if (pending.Count == 0) return;
            var names = pending.SelectMany(x => Candidates(Body(x.Line))).ToList();
            foreach (var item in pending)
            {
                string? system = FindSystem(Body(item.Line));
                if (!string.IsNullOrWhiteSpace(system)) names.Add(system);
            }
            await ResolveAsync(names);
            bool followLatest = _feedRows.Children.Count == 0 ||
                _feed.Offset.Y >= _feed.Extent.Height - _feed.Viewport.Height - 8;
            foreach (var item in pending.OrderBy(x => x.Time).TakeLast(FeedLimit))
                InsertEntry(item.Channel, item.Line, item.Time);
            if (followLatest)
                Dispatcher.UIThread.Post(new Action(() => _feed.ScrollToEnd()), DispatcherPriority.Loaded);
            SaveCache();
            Log.Debug("INTEL", "new unique chat lines=" + pending.Count);
        }
        catch (Exception ex)
        {
            Log.Debug("INTEL", "poll failed: " + ex.GetType().Name + " " + ex.Message);
        }
        finally { _polling = false; }
    }
}
