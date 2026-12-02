using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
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
internal sealed class JabberChatWindow : Window
{
    private enum ChannelKind { Room, Contact, Tab }
    private sealed class ChannelChoice
    {
        public string Jid { get; init; } = "";
        public string Label { get; init; } = "";
        public ChannelKind Kind { get; init; }
        public override string ToString() => Label;
    }
    private const int HistoryLimit = 400;
    private readonly JabberService _service;
    // One selectable text block per message: chat bodies can contain http(s) links, which sit inline as clickable text.
    private readonly StackPanel _historyLines = new();
    private readonly ScrollViewer _history = new()
    {
        Background = Brushes.Transparent,
        Padding = new Thickness(0),
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
    };
    private readonly TextBlock _topic = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.LightGray, FontSize = 11.5, LineHeight = 15 };
    private readonly ScrollViewer _topicHost = new()
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        MaxHeight = 60, Margin = new Thickness(0, 0, 0, 5)
    };
    private readonly TextBox _message = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 30, MaxHeight = 85, Margin = new Thickness(0,0,6,0) };
    private readonly TextBlock _connection = new() { FontFamily = new FontFamily("Segoe UI Symbol"), FontSize = 12,
        Foreground = IronTheme.Muted, VerticalAlignment = VerticalAlignment.Center, Cursor = new Cursor(StandardCursorType.Help), Margin = new Thickness(2, 0, 0, 0) };
    private readonly DispatcherTimer _noticeTimer = new() { Interval = TimeSpan.FromSeconds(4) };
    // Reconnect/replay can fire many service events in a row. Coalesce them into one UI pass.
    private readonly DispatcherTimer _refreshTimer = new() { Interval = TimeSpan.FromMilliseconds(180) };
    private bool _refreshPending;
    private string _topicText = "";
    private string? _displayedTopic;
    private string? _channelSignature;
    private string? _tabSignature;
    private string? _conversationSignature;
    private long _chatRevision = -1;
    private string _conversationPeer = "";
    private bool _noticeActive;
    private readonly ComboBox _channelBox = new() { Width = 170, Height = 22, FontSize = 11, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), Classes = { "compact" } };
    private readonly TextBox _newAddress = new() { Width = 112, Height = 22, FontSize = 11, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0), [ToolTip.TipProperty] = "Full Jabber address or room", Classes = { "compact" } };
    private readonly StackPanel _tabPanel = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly ScrollViewer _tabScroll = new() { Content = null, Height = 22, MinWidth = 0, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private readonly List<string> _tabJids = new();
    private readonly HashSet<string> _roomJids = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Regex TopicFields = new(
        @"(?<key>FC|Status|Doctrine)\s*:\s*(?<value>.*?)(?=\s+(?:FC|Status|Doctrine)\s*:|$)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex StatusWords = new(
        @"\b(?<status>NO NEW BEACONS|THREATS INCOMING|OFFLINE|GREEN|BLUE|YELLOW|RED)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex WelcomeName = new(@"^Welcome to\s+(?<name>[^!]+)!", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly HashSet<string> ShortWords = new(StringComparer.OrdinalIgnoreCase) { "gs", "gsf", "isk", "fc", "pap", "sir", "c-j", "dreads", "fax" };
    private string _selected = "";
    private bool _updatingChannels;
    public JabberChatWindow(JabberService service)
    {
        _service = service; Title = "Jabber"; Width = 560; Height = 550; MinWidth = 400; MinHeight = 330;
        Background = IronTheme.Get("BrushBg", Brushes.Gray); Foreground = Brushes.White;
        _topicHost.Content = _topic;
        _tabScroll.Content = _tabPanel;

        // Header: dropdown, saved tabs, and a compact add-address control. No separate contacts pane.
        // A Grid keeps the fixed-width dropdown and add-address box apart: a DockPanel let them overlap
        // once the window was narrow enough that the two fixed widths exceeded the title bar.
        var headerSlot = new Grid { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) };
        headerSlot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        headerSlot.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerSlot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var addButton = new Button { Content = "+", Width = 22, Height = 22, Padding = new Thickness(0), FontSize = 12, [ToolTip.TipProperty] = "Add full Jabber address" };
        addButton.Click += async (_, _) => await AddAddressAsync();
        _newAddress.AddHandler(KeyDownEvent, async (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; await AddAddressAsync(); }
        }, RoutingStrategies.Tunnel);
        _connection.PointerReleased += (_, _) => Dialogs.Info(this, _service.Status, "Jabber connection");
        var addRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        addRow.Children.Add(_newAddress);
        addRow.Children.Add(addButton);
        addRow.Children.Add(_connection);
        Grid.SetColumn(_channelBox, 0);
        Grid.SetColumn(_tabScroll, 1);
        Grid.SetColumn(addRow, 2);
        headerSlot.Children.Add(_channelBox);
        headerSlot.Children.Add(_tabScroll);
        headerSlot.Children.Add(addRow);
        // Shrink the fixed-width header controls on narrow windows instead of letting them collide.
        void FitHeader()
        {
            double width = headerSlot.Bounds.Width;
            if (width <= 0) return;
            if (width < 300) { _channelBox.Width = 120; _newAddress.Width = 78; }
            else if (width < 360) { _channelBox.Width = 140; _newAddress.Width = 92; }
            else { _channelBox.Width = 170; _newAddress.Width = 112; }
        }
        headerSlot.SizeChanged += (_, _) => FitHeader();
        _channelBox.SelectionChanged += (_, _) =>
        {
            if (_updatingChannels || _channelBox.SelectedItem is not ChannelChoice choice) return;
            SelectConversation(choice.Jid, true);
        };
        // Right-click a dropdown row to leave a room, remove a contact or drop a saved tab.
        // (the dropdown's rows route their pointer events through the combo box, so one tunnel handler sees them all)
        _channelBox.AddHandler(PointerPressedEvent, ChannelRightClick, RoutingStrategies.Tunnel);

        var root = new DockPanel { Margin = new Thickness(7,3,7,7) };
        DockPanel.SetDock(_topicHost, Dock.Top); root.Children.Add(_topicHost);
        var composer = new DockPanel { Margin = new Thickness(0,6,0,0) };
        var send = new Button { Content = "Send", MinWidth = 50 };
        async Task Send()
        {
            if (_selected.Length == 0) { ShowNotice("Select a contact or room."); return; }
            try
            {
                if (_roomJids.Contains(_selected)) await _service.SendRoom(_selected, _message.Text ?? "");
                else await _service.SendChat(_selected, _message.Text ?? "");
                _message.Text = ""; ShowConversation(true);
            }
            catch (Exception ex) { ShowNotice(ex.Message); }
        }
        send.Click += async (_, _) => await Send();
        _message.AddHandler(KeyDownEvent, async (_, e) =>
        {
            if (e.Key == Key.Enter && (e.KeyModifiers & KeyModifiers.Shift) == 0)
            { e.Handled = true; await Send(); }
        }, RoutingStrategies.Tunnel);
        DockPanel.SetDock(send, Dock.Right); composer.Children.Add(send); composer.Children.Add(_message);
        DockPanel.SetDock(composer, Dock.Bottom); root.Children.Add(composer);
        _history.Content = _historyLines;
        root.Children.Add(_history);
        Content = root;
        IronWindowChrome.Attach(this, "Jabber", headerSlot); PopoutLayout.Track("Chat",this);
        _tabJids.AddRange((_service.Config.Tabs ?? new()).Where(x => !string.IsNullOrWhiteSpace(x)).Take(12));
        if (_tabJids.Count > 0) _selected = _tabJids[0];
        _noticeTimer.Tick += (_, _) =>
        {
            _noticeTimer.Stop();
            _noticeActive = false;
            ShowTopic(_topicText);
            _displayedTopic = _topicText;
        };
        _refreshTimer.Tick += (_, _) =>
        {
            _refreshTimer.Stop();
            if (!_refreshPending) return;
            _refreshPending = false;
            Refresh();
        };
        _service.ChatChanged += RefreshSafe; _service.Changed += RefreshSafe;
        Closed += (_,_) =>
        {
            _noticeTimer.Stop();
            _refreshTimer.Stop();
            _service.ChatChanged -= RefreshSafe;
            _service.Changed -= RefreshSafe;
        };
        Refresh();
    }
    private async Task AddAddressAsync()
    {
        string jid = (_newAddress.Text ?? "").Trim();
        if (jid.Length == 0) return;
        try
        {
            if (jid.Contains("@conference.", StringComparison.OrdinalIgnoreCase) || jid.Contains("@muc.", StringComparison.OrdinalIgnoreCase))
                await _service.JoinRoom(jid);
            else _service.AddContact(jid);
            SelectConversation(jid, true);
            _newAddress.Text = "";
            _newAddress.Focus();
        }
        catch (Exception ex) { ShowNotice(ex.Message); }
    }
    private void RefreshSafe()
    {
        // Service events can arrive on the XMPP thread; touch the DispatcherTimer only on the UI thread.
        if (Dispatcher.UIThread.CheckAccess()) QueueRefresh();
        else Dispatcher.UIThread.Post(new Action(QueueRefresh), DispatcherPriority.Background);
    }
    private void QueueRefresh()
    {
        _refreshPending = true;
        if (!_refreshTimer.IsEnabled) _refreshTimer.Start();
    }
    private void Refresh()
    {
        bool linked = _service.IsConnected;
        _connection.Text = _service.StatusGlyph;
        _connection.Foreground = linked ? IronTheme.Success : _service.IsBusy ? IronTheme.Muted : IronTheme.Danger;
        ToolTip.SetTip(_connection, _service.Status);
        _roomJids.Clear();
        foreach (string room in _service.Rooms) _roomJids.Add(room);
        RefreshChannels();
        DrawTabs();
        ShowConversation();
    }
    private void RefreshChannels()
    {
        var choices = new List<ChannelChoice>();
        foreach (string room in _service.Rooms.OrderBy(x => DisplayName(x), StringComparer.OrdinalIgnoreCase))
            choices.Add(new ChannelChoice { Jid = room, Label = "# " + DisplayName(room), Kind = ChannelKind.Room });
        foreach (var contact in _service.Contacts.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
            choices.Add(new ChannelChoice { Jid = contact.Jid, Label = (contact.Online ? "● " : "○ ") + DisplayName(contact.Jid), Kind = ChannelKind.Contact });
        foreach (string jid in _tabJids.Where(j => !choices.Any(c => c.Jid.Equals(j, StringComparison.OrdinalIgnoreCase))))
            choices.Add(new ChannelChoice { Jid = jid, Label = TabLabel(jid), Kind = ChannelKind.Tab });

        string signature = string.Join("\n", choices.Select(c => c.Kind + "|" + c.Jid + "|" + c.Label));
        string selectedJid = choices.FirstOrDefault(c => c.Jid.Equals(_selected, StringComparison.OrdinalIgnoreCase))?.Jid ?? "";
        string shownJid = (_channelBox.SelectedItem as ChannelChoice)?.Jid ?? "";
        if (signature == _channelSignature && _channelBox.Items.Count == choices.Count &&
            shownJid.Equals(selectedJid, StringComparison.OrdinalIgnoreCase)) return;

        _channelSignature = signature;
        _updatingChannels = true;
        try
        {
            _channelBox.Items.Clear();
            foreach (var choice in choices) _channelBox.Items.Add(choice);
            _channelBox.SelectedItem = choices.FirstOrDefault(c => c.Jid.Equals(_selected, StringComparison.OrdinalIgnoreCase));
        }
        finally { _updatingChannels = false; }
    }
    private bool IsRoom(string jid) => _roomJids.Contains(jid) ||
        jid.Contains("@conference.", StringComparison.OrdinalIgnoreCase) ||
        jid.Contains("@muc.", StringComparison.OrdinalIgnoreCase);
    private string DisplayName(string jid)
    {
        string remembered = _service.RoomName(jid);
        if (remembered.Length > 0) return remembered;
        var contact = _service.Contacts.FirstOrDefault(x => x.Jid.Equals(jid, StringComparison.OrdinalIgnoreCase));
        if (contact is not null && !string.IsNullOrWhiteSpace(contact.Name) &&
            !contact.Name.Contains('@', StringComparison.Ordinal)) return contact.Name.Trim();

        string local = jid.Split('@')[0].Trim();
        string fallback = FriendlyName(local, jid);
        if (!IsRoom(jid)) return fallback;

        string name = fallback;
        string topic = _service.RoomTopic(jid);
        if (!string.IsNullOrWhiteSpace(topic))
        {
            string title = topic.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? "";
            var welcome = WelcomeName.Match(title);
            if (welcome.Success) name = welcome.Groups["name"].Value.Trim();
            else
            {
                int split = title.IndexOf(" is ", StringComparison.OrdinalIgnoreCase);
                if (split > 0 && split <= 28) name = title[..split].Trim();
            }
        }
        name = name.Trim(' ', '-', '|');
        if (name.Length == 0 || name.Contains('@') || name.Length > 28) name = fallback;
        _service.RememberRoomName(jid, name);
        return name;
    }
    private static string FriendlyName(string local, string jid)
    {
        string source = local.Length == 0 ? jid.Split('@').LastOrDefault() ?? jid : local;
        if (source.StartsWith('@')) source = source[1..];
        source = source.Split('@')[0];
        string[] words = source.Split(new[] { '_', '-', '.', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0) return "Channel";
        for (int i = 0; i < words.Length; i++)
            words[i] = ShortWords.Contains(words[i]) ? words[i].ToUpperInvariant()
                : char.ToUpperInvariant(words[i][0]) + words[i][1..].ToLowerInvariant();
        return string.Join(" ", words);
    }
    private string TabLabel(string jid) => (IsRoom(jid) ? "# " : "") + DisplayName(jid);
    private void DrawTabs()
    {
        string signature = string.Join("\n", _tabJids.Select(jid =>
            jid + "|" + TabLabel(jid) + "|" + (jid.Equals(_selected, StringComparison.OrdinalIgnoreCase) ? "active" : "")));
        if (signature == _tabSignature && _tabPanel.Children.Count == _tabJids.Count) return;
        _tabSignature = signature;
        _tabPanel.Children.Clear();
        foreach (string jid in _tabJids.ToList())
        {
            var button = new Button { Content = TabLabel(jid), Tag = jid, FontSize = 11, Padding = new Thickness(7, 2, 7, 2),
                Margin = new Thickness(0, 0, 4, 0), [ToolTip.TipProperty] = jid + "  (right-click to remove)",
                Background = jid.Equals(_selected, StringComparison.OrdinalIgnoreCase) ? IronTheme.Selected : IronTheme.Card };
            button.Click += (_,_) => SelectConversation(jid, false);
            button.PointerReleased += (_, e) => { if (e.InitialPressMouseButton == MouseButton.Right) RemoveTab(jid); };
            _tabPanel.Children.Add(button);
        }
    }
    private void AddTab(string jid)
    {
        if (_tabJids.Any(x => x.Equals(jid, StringComparison.OrdinalIgnoreCase))) { DrawTabs(); return; }
        if (_tabJids.Count >= 12) _tabJids.RemoveAt(0);
        _tabJids.Add(jid);
        _service.SaveTabs(_tabJids);
        DrawTabs();
    }
    private void RemoveTab(string jid)
    {
        _tabJids.RemoveAll(x => x.Equals(jid, StringComparison.OrdinalIgnoreCase));
        _service.SaveTabs(_tabJids);
        DrawTabs();
        RefreshChannels();
    }
    private void SelectConversation(string jid, bool addTab)
    {
        _selected = jid;
        if (addTab) AddTab(jid); else DrawTabs();
        RefreshChannels();
        ShowConversation(true);
    }
    private string ConversationSignature()
    {
        if (_selected.Length == 0) return "none";
        var signature = new StringBuilder(_selected).Append('\n');
        foreach (var message in _service.Chats
            .Where(x => x.Peer.Equals(_selected, StringComparison.OrdinalIgnoreCase))
            .OrderBy(x => x.Time)
            .ThenBy(x => x.Author, StringComparer.Ordinal)
            .ThenBy(x => x.Body, StringComparer.Ordinal)
            .TakeLast(HistoryLimit))
        {
            signature.Append(message.Time.Ticks).Append('\t')
                .Append(message.Outgoing ? '1' : '0').Append('\t')
                .Append(message.Author).Append('\t')
                .Append(message.Body.Length).Append(':').Append(message.Body).Append('\n');
        }
        return signature.ToString();
    }
    private void ShowConversation(bool force = false)
    {
        _topicText = _roomJids.Contains(_selected) ? _service.RoomTopic(_selected) : "";
        if (!_noticeActive && !string.Equals(_displayedTopic, _topicText, StringComparison.Ordinal))
        {
            ShowTopic(_topicText);
            _displayedTopic = _topicText;
        }

        // Status, roster and topic events are frequent but do not touch the saved chat list.
        // Skip the expensive message scan entirely unless chats changed or another peer was picked.
        if (!force && _service.ChatRevision == _chatRevision &&
            _selected.Equals(_conversationPeer, StringComparison.OrdinalIgnoreCase))
            return;

        _chatRevision = _service.ChatRevision;
        _conversationPeer = _selected;
        string signature = ConversationSignature();
        // Leave the visible document alone when this conversation's message set has not changed,
        // so reconnect bursts do not flicker.
        if (!force && signature == _conversationSignature) return;
        _conversationSignature = signature;

        _historyLines.Children.Clear();
        var messages = _service.Chats
            .Where(x => x.Peer.Equals(_selected, StringComparison.OrdinalIgnoreCase))
            .OrderBy(x => x.Time)
            .ThenBy(x => x.Author, StringComparer.Ordinal)
            .ThenBy(x => x.Body, StringComparer.Ordinal)
            .TakeLast(HistoryLimit);
        foreach (var message in messages)
        {
            string speaker = message.Outgoing ? "You"
                : !string.IsNullOrWhiteSpace(message.Author) ? AuthorName(message.Author.Trim())
                : IsRoom(message.Peer) ? "unknown" : FriendlyName(message.Peer.Split('@')[0], message.Peer);
            var paragraph = new SelectableTextBlock
            {
                Margin = new Thickness(0, 0, 0, 2),
                TextWrapping = TextWrapping.Wrap,
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 12,
                Foreground = IronTheme.Text,
                // The equivalent of the old TextBox line tooltip: the full date and time of this message.
                [ToolTip.TipProperty] = message.Time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
            };
            paragraph.Lines().Add(new Run(TimeStamp(message.Time) + " ") { Foreground = IronTheme.Muted });
            paragraph.Lines().Add(new Run(speaker + ": ")
                { FontWeight = FontWeight.Bold, Foreground = message.Outgoing ? IronTheme.Accent : Brushes.LightGray });
            AddBody(paragraph, message.Body);
            _historyLines.Children.Add(paragraph);
        }
        Dispatcher.UIThread.Post(new Action(() => _history.ScrollToEnd()), DispatcherPriority.Background);
    }
    // Chat bodies can span lines: explicit breaks, and each segment still linkifies URLs.
    private static void AddBody(TextBlock paragraph, string body)
    {
        string[] lines = body.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            if (i > 0) paragraph.Lines().Add(new LineBreak());
            LinkUi.AddLinkedText(paragraph.Lines(), lines[i]);
        }
    }
    private void ChannelRightClick(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(_channelBox).Properties.IsRightButtonPressed) return;
        var item = (e.Source as Visual)?.FindAncestorOfType<ComboBoxItem>(true);
        if (item is null || item.DataContext is not ChannelChoice choice) return;
        e.Handled = true;
        _channelBox.IsDropDownOpen = false;
        string header = choice.Kind switch
        {
            ChannelKind.Room => "Leave #" + DisplayName(choice.Jid),
            ChannelKind.Contact => "Remove " + DisplayName(choice.Jid),
            _ => "Remove tab " + TabLabel(choice.Jid)
        };
        var menu = new ContextMenu
        {
            Placement = PlacementMode.Pointer,
            Background = IronTheme.Get("BrushCard", Brushes.Gray),
            Foreground = IronTheme.Get("BrushText", Brushes.Gray),
            BorderBrush = IronTheme.Get("BrushLine", Brushes.Gray)
        };
        var remove = new MenuItem { Header = header, Foreground = IronTheme.Get("BrushText", Brushes.Gray) };
        remove.Click += async (_, _) => await RemoveChannelAsync(choice);
        menu.Items.Add(remove);
        // Open after the dropdown has closed, so its own click handling can't dismiss the menu.
        Dispatcher.UIThread.Post(() => menu.Open(_channelBox), DispatcherPriority.Input);
    }
    private async Task RemoveChannelAsync(ChannelChoice choice)
    {
        try
        {
            switch (choice.Kind)
            {
                case ChannelKind.Room: await _service.LeaveRoom(choice.Jid); break;
                case ChannelKind.Contact: _service.RemoveContact(choice.Jid); break;
            }
        }
        catch (Exception ex) { ShowNotice(ex.Message); return; }

        bool wasTab = _tabJids.Any(x => x.Equals(choice.Jid, StringComparison.OrdinalIgnoreCase));
        if (wasTab) RemoveTab(choice.Jid); else RefreshChannels();
        if (!_selected.Equals(choice.Jid, StringComparison.OrdinalIgnoreCase)) return;

        // The removed chat was on screen: fall back to the next tab, room or contact, or clear the view.
        string fallback = _tabJids.FirstOrDefault()
            ?? _service.Rooms.FirstOrDefault()
            ?? _service.Contacts.FirstOrDefault()?.Jid
            ?? "";
        SelectConversation(fallback, false);
    }
    private static string TimeStamp(DateTime time) => time.Date == DateTime.Today
        ? time.ToString("[HH:mm]", CultureInfo.InvariantCulture)
        : time.ToString("[MMM dd HH:mm]", CultureInfo.InvariantCulture);
    private string AuthorName(string author)
    {
        // Room nicks are already the real username; keep their exact spelling (e.g. xiopa_charante).
        if (!author.Contains('@')) return author;
        string jid = author.Split('/')[0];
        var contact = _service.Contacts.FirstOrDefault(x => x.Jid.Equals(jid, StringComparison.OrdinalIgnoreCase));
        if (contact is not null && !string.IsNullOrWhiteSpace(contact.Name) &&
            !contact.Name.Contains('@', StringComparison.Ordinal)) return contact.Name.Trim();
        return FriendlyName(jid.Split('@')[0], jid);
    }
    private void ShowNotice(string message)
    {
        _noticeActive = true;
        _topicHost.IsVisible = true;
        _topic.Lines().Clear();
        _topic.Lines().Add(new Run(message) { Foreground = IronTheme.Danger });
        _noticeTimer.Stop();
        _noticeTimer.Start();
    }
    private void ShowTopic(string topic)
    {
        _topic.Lines().Clear();
        if (string.IsNullOrWhiteSpace(topic))
        {
            _topicHost.IsVisible = false;
            return;
        }
        _topicHost.IsVisible = true;
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in TopicFields.Matches(topic))
            fields[match.Groups["key"].Value] = match.Groups["value"].Value.Trim();
        if (fields.Count == 0)
        {
            // Plain room topics still get status words coloured (e.g. "Beehive is OFFLINE.").
            AddTopicText(topic);
            return;
        }
        bool first = true;
        foreach (string key in new[] { "FC", "Status", "Doctrine" })
        {
            if (!fields.TryGetValue(key, out string? value) || value.Length == 0) continue;
            if (!first) _topic.Lines().Add(new Run("   "));
            first = false;
            _topic.Lines().Add(new Run(key + ": ") { Foreground = IronTheme.Muted });
            if (key.Equals("Doctrine", StringComparison.OrdinalIgnoreCase)) LinkUi.AddDoctrine(_topic, value);
            else if (key.Equals("FC", StringComparison.OrdinalIgnoreCase))
                _topic.Lines().Add(new Run(value) { FontWeight = FontWeight.Bold, Foreground = IronTheme.Accent });
            else _topic.Lines().Add(new Run(value) { Foreground = StatusBrush(value) });
        }
    }
    private void AddTopicText(string text)
    {
        int cursor = 0;
        foreach (Match match in StatusWords.Matches(text))
        {
            if (match.Index > cursor) LinkUi.AddLinkedText(_topic.Lines(), text[cursor..match.Index]);
            _topic.Lines().Add(new Run(match.Value) { Foreground = StatusBrush(match.Value) });
            cursor = match.Index + match.Length;
        }
        if (cursor < text.Length) LinkUi.AddLinkedText(_topic.Lines(), text[cursor..]);
    }
    private static IBrush StatusBrush(string value) => value.Trim().ToUpperInvariant() switch
    {
        "GREEN" => IronTheme.Success,
        "THREATS INCOMING" or "BLUE" => IronTheme.Info,
        "NO NEW BEACONS" => IronTheme.Accent,
        "YELLOW" => IronTheme.Yellow,
        "OFFLINE" or "RED" => IronTheme.Danger,
        _ => Brushes.LightGray
    };
}

