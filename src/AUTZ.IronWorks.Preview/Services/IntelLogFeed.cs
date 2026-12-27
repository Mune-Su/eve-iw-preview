using System.IO;
using System.Text;
using AUTZ.IronWorks.Preview.Models;
using AUTZ.IronWorks.Preview.Views;

namespace AUTZ.IronWorks.Preview.Services;

internal sealed record IntelLogRow(long Serial, string Channel, string Line, DateTime Time)
{
    private IntelSyntax? _syntax;
    internal IntelSyntax Syntax => LazyInitializer.EnsureInitialized(ref _syntax, () => IntelParser.Parse(Line));
}

internal sealed class IntelLogFeed
{
    private static readonly Dictionary<string, IntelLogFeed> Feeds = new(StringComparer.OrdinalIgnoreCase);
    private readonly AppSettings _settings;
    private readonly List<IntelLogRow> _rows = new();
    private long _serial;
    private DateTime _nextRead;
    public static IntelLogFeed For(AppSettings settings)
    {
        var key = (settings.ChatLogFolder ?? "").Trim() + "|" + string.Join("|", settings.IntelChannels ?? new());
        if (!Feeds.TryGetValue(key, out var feed)) Feeds[key] = feed = new(settings);
        return feed;
    }
    private IntelLogFeed(AppSettings settings)
    {
        _settings = settings;
        _channels.AddRange((settings.IntelChannels ?? new()).Where(x => !string.IsNullOrWhiteSpace(x)).OrderByDescending(x => x.Length));
    }
    public IReadOnlyList<IntelLogRow> Read()
    {
        if (DateTime.UtcNow >= _nextRead)
        {
            _nextRead = DateTime.UtcNow.AddSeconds(2);
            try { ReadFiles(); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return _rows;
    }
    private void ReadFiles()
    {
        string folder = string.IsNullOrWhiteSpace(_settings.ChatLogFolder)
            ? LogMonitorService.DefaultChatFolder
            : _settings.ChatLogFolder.Trim();
        if (!Directory.Exists(folder) || _channels.Count == 0) return;
        var files = Directory.EnumerateFiles(folder, "*.txt").Select(x => new FileInfo(x))
            .Where(x => x.LastWriteTimeUtc > DateTime.UtcNow.AddDays(-2) && Selected(x.Name))
            .OrderByDescending(x => x.LastWriteTimeUtc).Take(250);
        var pending = _rows;
        foreach (var file in files)
        {
            try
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
                    string line = raw.TrimEnd('\r').TrimStart('\uFEFF');
                    if (!IntelWindow.LogTime.IsMatch(line) || !line.Contains('>')) continue;
                    // The channel MOTD names real systems ("PR-8CA - 1st Taj Mahgoon"), so reading it as
                    // intel lights a ring on a system nobody reported, every time a client logs in.
                    if (IntelWindow.Sender(line) == "EVE System") continue;
                    // The same report can be written into several clients' channel logs.
                    string key = channel.ToLowerInvariant() + "|" + line.Trim();
                    if (!_seen.Add(key)) continue;
                    _seenOrder.Enqueue(key);
                    while (_seenOrder.Count > 10000) _seen.Remove(_seenOrder.Dequeue());
                    var time = IntelWindow.ParseTime(line);
                    // The clients' clocks drift, so the same message lands with timestamps a second or two
                    // apart and the exact-line check above cannot see it. The message without its time
                    // prefix, seen again within a few seconds, is the same report.
                    string content = channel.ToLowerInvariant() + "|" + IntelWindow.LogTime.Replace(line, "", 1).Trim();
                    if (_recentContent.TryGetValue(content, out var previous) && (time - previous).Duration() <= ContentWindow)
                        continue;
                    _recentContent[content] = time;
                    _recentContentOrder.Enqueue(content);
                    while (_recentContentOrder.Count > 5000) _recentContent.Remove(_recentContentOrder.Dequeue());
                    pending.Add(new(++_serial, channel, line, time));
                    if (pending.Count > 2000) pending.RemoveAt(0);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
    private readonly Dictionary<string, long> _offsets = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
    private readonly Queue<string> _seenOrder = new();
    /// <summary>How far apart two clients' log timestamps may sit and still count as one report.</summary>
    private static readonly TimeSpan ContentWindow = TimeSpan.FromSeconds(5);
    private readonly Dictionary<string, DateTime> _recentContent = new(StringComparer.Ordinal);
    private readonly Queue<string> _recentContentOrder = new();
    private readonly List<string> _channels = new();
    private bool Selected(string filename)
    {
        string stem = Path.GetFileNameWithoutExtension(filename);
        return _channels.Any(c => stem.Equals(c, StringComparison.OrdinalIgnoreCase) || stem.StartsWith(c + "_", StringComparison.OrdinalIgnoreCase));
    }
}
