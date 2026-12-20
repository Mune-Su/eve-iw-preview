
using System.Globalization;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using ShapePath = Avalonia.Controls.Shapes.Path;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AUTZ.IronWorks.Preview.Core;
using AUTZ.IronWorks.Preview.Services;
namespace AUTZ.IronWorks.Preview.Views;
internal sealed class PingsWindow : Window
{
    private readonly JabberService _service;
    private readonly StackPanel _feed = new();
    private readonly ScrollViewer _scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private int _lastPingCount = -1;
    private DateTime _lastNewestPing = DateTime.MinValue;
    private bool _firstDisplay = true;
    private readonly TextBlock[] _papValues = new TextBlock[3];
    private readonly TextBlock _papMonth = new() { FontSize = 10, Margin = new Thickness(8,0,0,1) };
    private readonly DispatcherTimer _copyFeedback = new() { Interval = TimeSpan.FromSeconds(1.5) };
    private TextBlock? _copiedIcon;
    private Button? _refreshButton;
    private readonly TextBlock _link = new() { FontFamily = new FontFamily("Segoe UI Symbol"), FontSize = 14,
        Margin = new Thickness(0,0,8,0), VerticalAlignment = VerticalAlignment.Center };
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMinutes(1) };
    private readonly DispatcherTimer _refreshCooldown = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly ShapePath _refreshArc = new() { StrokeThickness = 2, StrokeLineCap = PenLineCap.Round, Width = 26, Height = 26, HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false, IsVisible = false };
    private readonly TextBlock _refreshIcon = new() { Text = "↻", FontSize = 16, Padding = new Thickness(0),
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        IsHitTestVisible = false };
    private readonly IBrush _refreshAccent;
    private readonly IBrush _refreshReadyBrush;
    private readonly IBrush _refreshCoolingBrush;
    private string? _refreshResultTip;
    private static readonly Regex Field = new(@"^\s*(?<name>FC(?:\s*Name)?|Formup Location|Current System|Doctrine|PAP Type|PAP|Comms)\s*:\s*(?<value>.*)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Footer = new(@"(?i)^\s*[~=-]*\s*this was an? .*broadcast from\b", RegexOptions.Compiled);
    private static readonly Regex EveStamp = new(@"(?i)\bat\s+(?<stamp>\d{4}-\d{2}-\d{2}\s+\d{2}:\d{2}:\d{2}(?:\.\d+)?)\s+EVE\b", RegexOptions.Compiled);
    private static readonly Regex BroadcastTail = new(@"(?im)^\s*[~=-]*\s*this was an?\s+(?<kind>[\w-]+)\s+broadcast\s+from\s+(?<from>\S+)\s+to\s+(?<to>[\w-]+)\b", RegexOptions.Compiled);
    private static readonly Regex JumpsLine = new(@"(?i)^\s*(?<n>\d+)\s+jumps\b", RegexOptions.Compiled);
    public PingsWindow(JabberService service)
    {
        _service = service; Title = "Pings - " + AppInfo.Name;
        Width = 520; Height = 650; MinWidth = 370; MinHeight = 300;
        Background = IronTheme.Get("BrushBg", Brushes.Gray); Foreground = IronTheme.Get("BrushText", Brushes.Gray);
        _papMonth.Foreground = IronTheme.Get("BrushMuted", Brushes.Gray);
        _copyFeedback.Tick += (_,_) => { ResetCopiedIcon(); _copyFeedback.Stop(); };
        var root = new DockPanel { Margin = new Thickness(8,3,8,8) };
        var participation = new Grid { Margin = new Thickness(0,0,0,8) };
        for (int i = 0; i < 3; i++) participation.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int i = 0; i < 3; i++)
        {
            string label = i == 0 ? "STRAT" : i == 1 ? "PCT" : "LAST PAP";
            // value beside its label on one line: the stacked pair cost a whole row of vertical space
            var cell = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8,3,5,3),
                VerticalAlignment = VerticalAlignment.Center };
            var value = new TextBlock { Text = "--", FontSize = 19, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White };
            _papValues[i] = value;
            cell.Children.Add(value);
            cell.Children.Add(new TextBlock { Text = label, FontSize = 10, Margin = new Thickness(4,0,0,3),
                VerticalAlignment = VerticalAlignment.Bottom, Foreground = IronTheme.Get("BrushMuted", Brushes.Gray) });
            var border = new Border { BorderBrush = IronTheme.Get("BrushAccentLine", Brushes.Gray), BorderThickness = new Thickness(2,0,0,0), Child = cell };
            Grid.SetColumn(border, i); participation.Children.Add(border);
        }
        // Title bar carries the report month, the PAP refresh and the jabber glyph, like the Jabber window's header;
        // the content keeps only the three stat cells. The header is 27 px tall, so the button shrinks to fit.
        _refreshAccent = IronTheme.Get("BrushAccentLine", Brushes.Gray);
        _refreshReadyBrush = Brushes.White;
        _refreshCoolingBrush = IronTheme.Get("BrushMuted", Brushes.Gray);
        _refreshArc.Stroke = _refreshAccent;
        _refreshIcon.Foreground = _refreshReadyBrush;
        _refreshArc.Width = _refreshArc.Height = 24;
        _refreshIcon.FontSize = 13;
        var face = new Grid { Width = 24, Height = 24 };
        face.Children.Add(_refreshArc);
        face.Children.Add(_refreshIcon);
        var refresh = new Button { Content = face, Width = 26, Height = 26, FontSize = 13,
            Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center,
            [ToolTip.TipProperty] = "Refresh PAPs via !me" };
        ToolTip.SetShowOnDisabled(refresh, true);
        refresh.Click += async (_,_) =>
        {
            _refreshResultTip = null;
            UpdateRefreshVisual();
            if (_service.ParticipationRequestCooldownRemaining > TimeSpan.Zero) return;
            refresh.IsEnabled = false;
            try
            {
                DateTime before = DateTime.Now;
                bool sent = await _service.RequestParticipationAsync();
                if (!sent)
                    _refreshResultTip = !_service.IsConnected ? "Jabber is disconnected - showing saved Account Info"
                        : _service.Participation is null ? "No Account Info received yet" : "Latest saved Account Info";
                else
                {
                    _refreshResultTip = "Waiting for directorbot...";
                    for (int i = 0; i < 16 && _service.ParticipationAt <= before; i++) await Task.Delay(500);
                    _refreshResultTip = _service.ParticipationAt > before ? "Account Info updated" : "No directorbot reply seen";
                    if (_refreshResultTip == "No directorbot reply seen")
                        Log.Write("Jabber PAPs: !me was sent but no directorbot reply was seen before the Pings refresh timeout.");
                }
            }
            catch (Exception ex) { _refreshResultTip = ex.Message; }
            finally { UpdateRefreshVisual(); }
        };
        _refreshButton = refresh;
        _refreshCooldown.Tick += (_,_) => UpdateRefreshVisual();
        // Header slot: month on the left, refresh + jabber glyph on the right (mirrors the Jabber window's header).
        var headerSlot = new DockPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0,0,4,0) };
        DockPanel.SetDock(refresh, Dock.Right); headerSlot.Children.Add(refresh);
        DockPanel.SetDock(_link, Dock.Right); headerSlot.Children.Add(_link);
        _papMonth.Margin = new Thickness(0,0,0,0);
        headerSlot.Children.Add(_papMonth);
        DockPanel.SetDock(participation, Dock.Top); root.Children.Add(participation);
        _scroll.Content = _feed;
        root.Children.Add(_scroll);
        Content = root;
        _service.Changed += RefreshSafe;
                  _clock.Tick += (_,_) => Refresh();
          IronWindowChrome.Attach(this, "Pings", headerSlot);
          PopoutLayout.Track("Pings", this);
Loaded += (_,_) => _clock.Start();
        Closed += (_,_) => { _clock.Stop(); _refreshCooldown.Stop(); _copyFeedback.Stop(); _service.Changed -= RefreshSafe; };
        Refresh();
    }
    private void RefreshSafe() => Dispatcher.UIThread.Post(new Action(Refresh));
    private void UpdateLink()
    {
        bool ok = _service.IsConnected;
        _link.Text = _service.StatusGlyph;
        _link.Foreground = IronTheme.Get(ok ? "BrushSuccess" : _service.IsBusy ? "BrushMuted" : "BrushDanger", Brushes.Gray);
        ToolTip.SetTip(_link, "Jabber: " + _service.Status);
        UpdateRefreshVisual();
    }
    private void UpdateRefreshVisual()
    {
        if (_refreshButton is null) return;
        TimeSpan remaining = _service.ParticipationRequestCooldownRemaining;
        bool cooling = remaining > TimeSpan.Zero;
        if (cooling && !_refreshCooldown.IsEnabled) _refreshCooldown.Start();
        else if (!cooling && _refreshCooldown.IsEnabled) _refreshCooldown.Stop();

        _refreshArc.IsVisible = cooling;
        _refreshArc.Data = cooling ? CooldownArc(remaining.TotalSeconds / JabberService.ParticipationRequestCooldown.TotalSeconds)
            : null;
        _refreshIcon.Foreground = cooling ? _refreshCoolingBrush : _refreshReadyBrush;
        _refreshButton.IsEnabled = !cooling;

        string tip = _refreshResultTip ?? "Refresh PAPs via !me";
        if (!_service.IsConnected && !cooling)
            tip = "Jabber is disconnected - showing saved Account Info";
        if (cooling) tip = tip + " - next !me in " + (int)Math.Ceiling(remaining.TotalSeconds) + "s";
        ToolTip.SetTip(_refreshButton, tip);
    }
    private static Geometry? CooldownArc(double fraction)
    {
        fraction = Math.Clamp(fraction, 0, 1);
        if (fraction <= 0) return null;
        const double radius = 10.5;
        var center = new Point(13,13);
        if (fraction >= 0.999)
        {
            var full = new EllipseGeometry { Center = center, RadiusX = radius, RadiusY = radius };
            return full;
        }
        double sweep = fraction * 360.0;
        Point At(double degrees)
        {
            double radians = degrees * Math.PI / 180.0;
            return new Point(center.X + radius * Math.Cos(radians), center.Y + radius * Math.Sin(radians));
        }
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(At(-90), false);
            context.ArcTo(At(-90 + sweep), new Size(radius,radius), 0, sweep > 180, SweepDirection.Clockwise);
            context.EndFigure(false);
        }
        return geometry;
    }
    private void Refresh()
    {
        UpdateLink();
        var pap = _service.Participation;
        _papValues[0].Text = pap?.Strat.ToString() ?? "--";
        _papValues[1].Text = pap?.Pct.ToString() ?? "--";
        _papValues[2].Text = pap?.LastPap ?? "--";
        UpdatePapMonth(pap);
        var history = _service.History;
        double oldOffset = _scroll.Offset.Y;
        bool nearBottom = (_scroll.Extent.Height - _scroll.Viewport.Height) - oldOffset <= 36;
        var newest = history.Count == 0 ? DateTime.MinValue : history.Max(x => x.Time);
        bool newPing = history.Count > _lastPingCount && newest > _lastNewestPing;
        _lastPingCount = history.Count;
        _lastNewestPing = newest;
        _feed.Children.Clear();
        if (history.Count == 0)
        {
            _feed.Children.Add(new TextBlock { Text = "No pings received yet.", Foreground = IronTheme.Get("BrushMuted", Brushes.Gray) });
            return;
        }
        foreach (var ping in history.OrderBy(x => x.Time)) _feed.Children.Add(Card(ping));
        bool scrollToNewest = _firstDisplay || (newPing && nearBottom);
        _firstDisplay = false;
        Dispatcher.UIThread.Post(() =>
        {
            if (scrollToNewest) _scroll.ScrollToEnd();
            else _scroll.Offset = new Vector(_scroll.Offset.X, oldOffset);
        }, DispatcherPriority.Loaded);
    }
    private void UpdatePapMonth(ParticipationStats? pap)
    {
        string stored = pap?.Month ?? "";
        if (stored.Length == 0 && _service.ParticipationAt != DateTime.MinValue)
            stored = _service.ParticipationAt.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        if (!DateTime.TryParseExact(stored, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var month))
        {
            _papMonth.Text = "??";
            _papMonth.Foreground = IronTheme.Get("BrushMuted", Brushes.Gray);
            ToolTip.SetTip(_papMonth, "Report date unknown - press refresh to ask directorbot.");
            return;
        }
        _papMonth.Text = month.ToString("MMM yy", CultureInfo.InvariantCulture);
        bool stale = month < new DateTime(DateTime.Now.Year, DateTime.Now.Month, 1);
        _papMonth.Foreground = IronTheme.Get(stale ? "BrushWarn" : "BrushMuted", Brushes.Gray);
        ToolTip.SetTip(_papMonth, stale
            ? "Saved from " + month.ToString("MMMM yyyy", CultureInfo.InvariantCulture) +
              ". STRAT and PCT reset monthly - press refresh for this month."
            : "STRAT and PCT are " + month.ToString("MMMM yyyy", CultureInfo.InvariantCulture) + "'s figures.");
    }
    private void ResetCopiedIcon()
    {
        if (_copiedIcon is null) return;
        _copiedIcon.Text = "\uE8C8";
        _copiedIcon.Foreground = IronTheme.Get("BrushMuted", Brushes.Gray);
        _copiedIcon = null;
    }
    private static string When(DateTime fallback, string body)
    {
        DateTime local = fallback;
        var stamp = EveStamp.Match(body);
        if (stamp.Success && DateTimeOffset.TryParse(stamp.Groups["stamp"].Value, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var eve))
            local = eve.ToLocalTime().LocalDateTime;
        var age = DateTime.Now - local;
        if (age >= TimeSpan.Zero && age < TimeSpan.FromMinutes(30))
        {
            int mins = Math.Max(1, (int)age.TotalMinutes);
            return mins + (mins == 1 ? " min ago" : " mins ago");
        }
        return local.ToString("HH:mm") + " " + TimeZoneLabel.Abbreviation(local);
    }
    // Broadcast text is padded with zero-width joiners, which are invisible but break field and doctrine matching.
    private static string Clean(string value) => value.Replace("\u200D", "").Replace("\uFEFF", "").Trim();
    private static string TitleCase(string value) => value.Length == 0 ? value : char.ToUpperInvariant(value[0]) + value[1..];
    private static string CopyText(string body) => string.Join("\n", body.Replace("\r", "").Split('\n')
        .Select(Clean).Where(entry => entry.Length > 0 && !Footer.IsMatch(entry) && !entry.StartsWith("~~~", StringComparison.Ordinal)));
    private Control Card(JabberPing ping)
    {
        var fields = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        var prose = new List<string>();
        foreach (string raw in ping.Body.Replace("\r", "").Split('\n'))
        {
            string line = Clean(raw);
            if (line.Length == 0 || Footer.IsMatch(line) || line.StartsWith("~~~")) continue;
            var match = Field.Match(line);
            if (match.Success)
            {
                string name = match.Groups["name"].Value;
                if (name.Equals("FC", StringComparison.OrdinalIgnoreCase)) name = "FC Name";
                fields[name] = Clean(match.Groups["value"].Value);
            }
            else prose.Add(line);
        }
        var tail = BroadcastTail.Match(ping.Body);
        string sender = tail.Success ? Clean(tail.Groups["from"].Value.TrimEnd('.', '~')) : "";
        string room = tail.Success ? Clean(tail.Groups["to"].Value) : "";
        bool named = room.Length > 0 && !room.Equals("all", StringComparison.OrdinalIgnoreCase) &&
            !room.Equals("opt-all", StringComparison.OrdinalIgnoreCase);
        string fc = fields.TryGetValue("FC Name", out var fromField) ? fromField : "";
        // PAP type is only relayed from an explicit "PAP Type:" field, never from words in the message.
        string papType = fields.TryGetValue("PAP Type", out var typeField) && typeField.Length > 0 ? typeField
            : fields.TryGetValue("PAP", out var papField) && papField.Length > 0 ? papField : "";
        bool announcement = fc.Length == 0 && papType.Length == 0;
        Color accent = papType.Contains("strategic", StringComparison.OrdinalIgnoreCase) ? Color.FromRgb(249,115,22)
            : papType.Contains("peacetime", StringComparison.OrdinalIgnoreCase) ? Color.FromRgb(184,113,65)
            : Color.FromRgb(106,121,137);
        var frame = new Border { Margin = new Thickness(0,0,0,6), BorderThickness = new Thickness(ping.Read ? 2 : 3,0,0,0),
            BorderBrush = new SolidColorBrush(accent), Background = new SolidColorBrush(Color.FromRgb(17,23,29)),
            CornerRadius = new CornerRadius(4) };
        var backdrop = new Grid();
        // Existing AUTZ lava-furnace emblem, deliberately faint; variations follow PAP type only.
        // It sits in a Canvas, which measures nothing, so the card is exactly as tall as its own lines.
        try
        {
            var logo = new Image { Source = new Bitmap(AssetLoader.Open(new Uri("avares://EVE-IW-Preview/Assets/logo.png"))),
                Width = 155, Height = 155, Stretch = Stretch.Uniform, Opacity = papType.Length == 0 ? .055
                    : papType.Contains("strategic", StringComparison.OrdinalIgnoreCase) ? .085 : .065,
                IsHitTestVisible = false };
            var stage = new Canvas { IsHitTestVisible = false };
            if (papType.Contains("peacetime", StringComparison.OrdinalIgnoreCase)) Canvas.SetLeft(logo, 0);
            else Canvas.SetRight(logo, 0);
            stage.Children.Add(logo);
            stage.SizeChanged += (_,_) => Canvas.SetTop(logo, Math.Max(0, (stage.Bounds.Height - 155) / 2));
            backdrop.Children.Add(stage);
        }
        catch { }
        var content = new StackPanel { Margin = new Thickness(11,8,11,9) };
        IBrush muted = IronTheme.Get("BrushMuted", Brushes.Gray);
        IBrush panel = IronTheme.Get("BrushPanel", Brushes.Gray);
        IBrush lineBrush = IronTheme.Get("BrushLine", Brushes.Gray);
        var chips = new WrapPanel { Margin = new Thickness(0,5,0,0) };
        void AddChip(string text, IBrush foreground, IBrush background, IBrush border) => chips.Children.Add(new Border
        {
            Margin = new Thickness(0,0,5,4), Padding = new Thickness(6,2,6,2), CornerRadius = new CornerRadius(3),
            Background = background, BorderBrush = border, BorderThickness = new Thickness(1),
            Child = new TextBlock { Text = text, FontSize = 10.5, Foreground = foreground }
        });
        Border Avatar() => new() { Width = 28, Height = 28, Margin = new Thickness(8,0,0,0),
            VerticalAlignment = VerticalAlignment.Top, CornerRadius = new CornerRadius(14), Background = panel,
            BorderBrush = lineBrush, BorderThickness = new Thickness(1),
            Child = new TextBlock { Text = "\uE77B", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 15,
                Foreground = IronTheme.Get("BrushDim", Brushes.Gray), HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center } };
        var jump = prose.Select(entry => JumpsLine.Match(entry)).FirstOrDefault(m => m.Success);
        if (jump is not null) AddChip(jump.Groups["n"].Value + " jumps", muted, panel, lineBrush);

        if (announcement)
        {
            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var header = new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center };
            header.Lines().Add(new Run("Announcement from ") { Foreground = muted });
            header.Lines().Add(new Run(sender.Length > 0 ? sender : "directorbot") { Foreground = Brushes.White,
                FontWeight = FontWeight.SemiBold });
            Grid.SetColumn(header, 0); head.Children.Add(header);
            var avatar = Avatar();
            Grid.SetColumn(avatar, 1); head.Children.Add(avatar);
            content.Children.Add(head);
            if (chips.Children.Count > 0) content.Children.Add(chips);
            int shown = 0;
            foreach (string entry in prose.Where(item => !JumpsLine.IsMatch(item)))
            {
                var row = new TextBlock { FontSize = 11.5, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap,
                    Foreground = Brushes.White, Margin = new Thickness(0, shown++ == 0 ? 7 : 4, 0, 0) };
                LinkUi.AddLinkedText(row, entry); content.Children.Add(row);
            }
        }
        else
        {
            string headline = named && fc.Length > 0 ? TitleCase(room) + " fleet under " + fc
                : prose.Count > 0 ? prose[0] : fc;
            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var titles = new StackPanel();
            titles.Children.Add(new TextBlock { Text = headline, FontSize = 12, FontWeight = FontWeight.SemiBold,
                Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap });
            Grid.SetColumn(titles, 0); head.Children.Add(titles);
            var avatar = Avatar();
            Grid.SetColumn(avatar, 1); head.Children.Add(avatar);
            content.Children.Add(head);
            if (fc.Length > 0 && !headline.Contains(fc, StringComparison.OrdinalIgnoreCase))
                AddChip("FC: " + fc, IronTheme.Get("BrushText", Brushes.Gray), panel, lineBrush);
            if (papType.Length > 0)
                AddChip(papType, new SolidColorBrush(accent), new SolidColorBrush(Color.FromArgb(42, accent.R, accent.G, accent.B)),
                    new SolidColorBrush(accent));
            if (fields.TryGetValue("Formup Location", out var system) || fields.TryGetValue("Current System", out system))
                if (system.Length > 0) AddChip(system, IronTheme.Get("BrushText", Brushes.Gray), panel, lineBrush);
            if (chips.Children.Count > 0) content.Children.Add(chips);

            var bodyLines = prose.Where(entry => !JumpsLine.IsMatch(entry)).ToList();
            int start = named && fc.Length > 0 ? 0 : 1;
            for (int i = start; i < bodyLines.Count; i++)
            {
                var row = new TextBlock { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.White,
                    Margin = new Thickness(0, i == start ? 6 : 2, 0, 0) };
                LinkUi.AddLabeledUrl(row, bodyLines[i]); content.Children.Add(row);
            }
            if (fields.TryGetValue("Comms", out var comms) && comms.Length > 0)
            {
                var row = new TextBlock { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,4,0,0) };
                row.Lines().Add(new Run("Comms: ") { Foreground = muted });
                LinkUi.AddLabeledUrl(row, comms);
                content.Children.Add(row);
            }
            if (fields.TryGetValue("Doctrine", out var doctrine) && doctrine.Length > 0)
            {
                var row = new TextBlock { FontSize = 11, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.White,
                    Margin = new Thickness(0,2,0,0) };
                row.Lines().Add(new Run("Doctrine: ") { Foreground = muted });
                LinkUi.AddDoctrine(row, doctrine);
                content.Children.Add(row);
            }
        }

        var footer = new Border { Margin = new Thickness(-11,7,-11,-9), Padding = new Thickness(10,5,10,5),
            Background = new SolidColorBrush(Color.FromArgb(145,31,37,43)) };
        var footerRow = new DockPanel();
        var icon = new TextBlock { Text = "\uE8C8", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 12,
            Foreground = muted, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var copy = new Button { Content = icon, Width = 24, Height = 24, Padding = new Thickness(0),
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), [ToolTip.TipProperty] = "Copy ping text" };
        copy.Click += (_,_) =>
        {
            try
            {
                _ = Clipboard?.SetTextAsync(CopyText(ping.Body));
                ResetCopiedIcon();
                icon.Text = "\uE8A5";
                icon.Foreground = IronTheme.Get("BrushSuccess", Brushes.Gray);
                ToolTip.SetTip(copy, "Copied");
                _copiedIcon = icon;
                _copyFeedback.Stop();
                _copyFeedback.Start();
            }
            catch (Exception ex) { Log.Debug("PINGS", "copy failed: " + ex.GetType().Name); }
        };
        DockPanel.SetDock(copy, Dock.Right); footerRow.Children.Add(copy);
        var time = Line(When(ping.Time, ping.Body), 10.5, muted);
        time.Margin = new Thickness(0,0,6,0);
        time.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(time, Dock.Right); footerRow.Children.Add(time);
        var status = Line(papType.Length > 0 ? "PAP: " + papType : "No PAP", 10.5, muted);
        status.VerticalAlignment = VerticalAlignment.Center;
        footerRow.Children.Add(status);
        footer.Child = footerRow;
        content.Children.Add(footer);
        backdrop.Children.Add(content); frame.Child = backdrop;
        return frame;
    }
    private static TextBlock Line(string text, double size, IBrush color) => new()
    { Text = text, FontSize = size, Foreground = color, TextWrapping = TextWrapping.Wrap };
}

