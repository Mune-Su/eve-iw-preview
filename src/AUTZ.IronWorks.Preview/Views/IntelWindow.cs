using System.Globalization;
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
    // EVE writes "[ 2026.11.30 10:05:41 ] Sender > ..." into chat logs.
    internal static readonly Regex LogTime = new(@"^[^\w\[]*\[\s*(?<t>\d{4}\.\d{2}\.\d{2}\s+\d{2}:\d{2}:\d{2})\s*\]");
    private readonly IntelLogFeed _logFeed;
    private long _lastSerial;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private const int FeedLimit = 500;
    private readonly StackPanel _feedRows = new();
    private readonly ScrollViewer _feed = new()
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
    };
    private bool _polling;
    private readonly List<IntelLogRow> _visibleRows = new();
    private long _statsRevision = -1;
    public IntelWindow(AppSettings? settings = null)
    {
        Title = "Intel Scanner"; Width = 850; Height = 650;
        Background = IronTheme.Get("BrushBg", Brushes.Black); Foreground = IronTheme.Text;
        _logFeed = IntelLogFeed.For(settings ?? ProfileStore.LoadActive().Settings);
        var root = new DockPanel { Margin = new Thickness(12) };
        _feed.Background = IronTheme.Get("BrushInput", Brushes.Black);
        _feed.Content = _feedRows;
        root.Children.Add(_feed); Content = root;
        Loaded += (_, _) => { if (Tag as string != "iron-chrome") { Tag = "iron-chrome"; IronWindowChrome.Attach(this, "Intel Scanner"); } };
        PopoutLayout.Track("Intel", this);
        _timer.Tick += async (_, _) => await Poll();
        Loaded += (_, _) => { _ = Poll(); _timer.Start(); };
        Closed += (_, _) => _timer.Stop();
    }
    internal static DateTime ParseTime(string line)
    {
        var match = LogTime.Match(line);
        // EVE chat logs write UTC, and EVE time is what the scanner shows: no local conversion.
        return match.Success && DateTime.TryParseExact(match.Groups["t"].Value, "yyyy.MM.dd HH:mm:ss",
            CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out DateTime time) ? time : DateTime.UtcNow;
    }
    internal static string Sender(string line)
    {
        int at = line.IndexOf('>');
        if (at < 0) return "?";
        string left = line[..at].Trim();
        int close = left.LastIndexOf(']');
        if (close >= 0) left = left[(close + 1)..].Trim();
        return left.Length == 0 ? "?" : left;
    }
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
    private void InsertEntry(IntelLogRow row)
    {
        var report = row.Syntax;
        var block = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = IronTheme.Text, Margin = new Thickness(0, 0, 0, 5) };
        var inlines = block.Lines();
        inlines.Add(TextRun($"[{row.Time:HH:mm:ss}] ", IronTheme.Muted));
        inlines.Add(TextRun(row.Channel, IronTheme.Accent, FontWeight.SemiBold));
        inlines.Add(TextRun(": ", IronTheme.Muted));
        inlines.Add(TextRun(report.Sender, IronTheme.Muted));
        if (report.Body.Length > 0) inlines.Add(TextRun(" > ", IronTheme.Muted));
        int position = 0;
        foreach (var span in IntelPilotLookup.Resolve(report))
        {
            if (span.Start > position) inlines.Add(TextRun(report.Body[position..span.Start]));
            string text = report.Body[span.Start..span.End];
            Uri? uri = span.Kind switch
            {
                IntelKind.System or IntelKind.Gate => new Uri($"https://zkillboard.com/system/{span.Id}/"),
                IntelKind.Pilot => new Uri($"https://zkillboard.com/character/{span.Id}/"),
                IntelKind.Ship => new Uri($"https://zkillboard.com/ship/{span.Id}/"),
                IntelKind.Url => new Uri(text),
                _ => null
            };
            if (uri is not null) AddLink(inlines, text, uri);
            else inlines.Add(TextRun(text));
            position = span.End;
        }
        if (position < report.Body.Length) inlines.Add(TextRun(report.Body[position..]));
        _feedRows.Children.Add(block);
        if (_feedRows.Children.Count > FeedLimit) _feedRows.Children.RemoveAt(0);
    }
    private async Task Poll()
    {
        if (_polling) return;
        _polling = true;
        try
        {
            var rows = _logFeed.Read().Where(row => row.Serial > _lastSerial).ToArray();
            if (rows.Length > 0) _lastSerial = rows[^1].Serial;
            // The scanner is a live window: only the last 30 minutes (EVE time) ever appear, so an
            // afternoon opening never replays the morning's lines.
            var pending = rows.Where(row => row.Time >= DateTime.UtcNow.AddMinutes(-30))
                .OrderBy(row => row.Time).ThenBy(row => row.Serial).TakeLast(FeedLimit).ToArray();
            _visibleRows.AddRange(pending);
            if (_visibleRows.Count > FeedLimit) _visibleRows.RemoveRange(0, _visibleRows.Count - FeedLimit);
            await IntelPilotLookup.PrepareAsync(_visibleRows.Where(row => row.Time >= DateTime.UtcNow.AddMinutes(-30)).Select(row => row.Syntax));
            long revision = Hisa.Rendering.PilotZkillStats.Revision;
            if (pending.Length == 0 && revision == _statsRevision) return;
            bool followLatest = _feedRows.Children.Count == 0 ||
                _feed.Offset.Y >= _feed.Extent.Height - _feed.Viewport.Height - 8;
            if (revision != _statsRevision)
            {
                var offset = _feed.Offset;
                _feedRows.Children.Clear();
                foreach (var item in _visibleRows) InsertEntry(item);
                if (!followLatest) Dispatcher.UIThread.Post(() => _feed.Offset = offset, DispatcherPriority.Loaded);
                _statsRevision = revision;
            }
            else foreach (var item in pending) InsertEntry(item);
            if (followLatest)
                Dispatcher.UIThread.Post(new Action(() => _feed.ScrollToEnd()), DispatcherPriority.Loaded);
            Log.Debug("INTEL", "new unique chat lines=" + pending.Length);
        }
        catch (Exception ex)
        {
            Log.Debug("INTEL", "poll failed: " + ex.GetType().Name + " " + ex.Message);
        }
        finally { _polling = false; }
    }
}

