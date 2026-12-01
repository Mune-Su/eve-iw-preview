using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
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
    // A RichTextBox, not a TextBox: chat bodies can contain http(s) links, and only rich text can host Hyperlinks.
    private readonly RichTextBox _history = new()
    {
        IsReadOnly = true,
        IsDocumentEnabled = true,
        IsReadOnlyCaretVisible = false,
        AllowDrop = false,
        Background = Brushes.Transparent,
        BorderThickness = new Thickness(0),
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
        Foreground = Theme.Muted, VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Help, Margin = new Thickness(2, 0, 0, 0) };
    private readonly DispatcherTimer _noticeTimer = new() { Interval = TimeSpan.FromSeconds(4) };
    // Reconnect/replay can fire many service events in a row. Coalesce them into one UI pass.
    private readonly DispatcherTimer _refreshTimer = new() { Interval = TimeSpan.FromMilliseconds(180) };
    private bool _refreshPending;
    private string _topicText = "";
    private string? _displayedTopic;
    private string? _channelSignature;
    private string? _tabSignature;
    private string? _conversationSignature;
    private bool _noticeActive;
    private readonly ComboBox _channelBox = new() { Width = 170, Height = 22, FontSize = 11, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
    private readonly TextBox _newAddress = new() { Width = 112, Height = 22, FontSize = 11, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0), ToolTip = "Full Jabber address or room" };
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
        Background = (Brush)FindResource("BrushBg"); Foreground = Brushes.White;
        _topicHost.Content = _topic;
        _tabScroll.Content = _tabPanel;

        // Header: dropdown, saved tabs, and a compact add-address control. No separate contacts pane.
        var headerSlot = new DockPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) };
        var addButton = new Button { Content = "+", Width = 22, Height = 22, Padding = new Thickness(0), FontSize = 12, ToolTip = "Add full Jabber address" };
        addButton.Click += async (_, _) => await AddAddressAsync();
        _newAddress.PreviewKeyDown += async (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; await AddAddressAsync(); }
        };
        _connection.MouseLeftButtonUp += (_, _) => MessageBox.Show(this, _service.Status, "Jabber connection", MessageBoxButton.OK, MessageBoxImage.Information);
        var addRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        addRow.Children.Add(_newAddress);
        addRow.Children.Add(addButton);
        addRow.Children.Add(_connection);
        DockPanel.SetDock(addRow, Dock.Right);
        headerSlot.Children.Add(addRow);
        DockPanel.SetDock(_channelBox, Dock.Left);
        headerSlot.Children.Add(_channelBox);
        headerSlot.Children.Add(_tabScroll);
        _channelBox.SelectionChanged += (_, _) =>
        {
            if (_updatingChannels || _channelBox.SelectedItem is not ChannelChoice choice) return;
            SelectConversation(choice.Jid, true);
        };
        // Right-click a dropdown row to leave a room, remove a contact or drop a saved tab.
        var channelItemStyle = new Style(typeof(ComboBoxItem));
        if (TryFindResource(typeof(ComboBoxItem)) is Style baseItemStyle) channelItemStyle.BasedOn = baseItemStyle;
        channelItemStyle.Setters.Add(new EventSetter(UIElement.PreviewMouseRightButtonDownEvent,
            new MouseButtonEventHandler(ChannelRightClick)));
        _channelBox.ItemContainerStyle = channelItemStyle;

        var root = new DockPanel { Margin = new Thickness(7,3,7,7) };
        DockPanel.SetDock(_topicHost, Dock.Top); root.Children.Add(_topicHost);
        var composer = new DockPanel { Margin = new Thickness(0,6,0,0) };
        var send = new Button { Content = "Send", MinWidth = 50 };
        async Task Send()
        {
            if (_selected.Length == 0) { ShowNotice("Select a contact or room."); return; }
            try
            {
                if (_roomJids.Contains(_selected)) await _service.SendRoom(_selected, _message.Text);
                else await _service.SendChat(_selected, _message.Text);
                _message.Clear(); ShowConversation(true);
            }
            catch (Exception ex) { ShowNotice(ex.Message); }
        }
        send.Click += async (_, _) => await Send();
        _message.PreviewKeyDown += async (_, e) =>
        {
            if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
            { e.Handled = true; await Send(); }
        };
        DockPanel.SetDock(send, Dock.Right); composer.Children.Add(send); composer.Children.Add(_message);
        DockPanel.SetDock(composer, Dock.Bottom); root.Children.Add(composer);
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
        string jid = _newAddress.Text.Trim();
        if (jid.Length == 0) return;
        try
        {
            if (jid.Contains("@conference.", StringComparison.OrdinalIgnoreCase) || jid.Contains("@muc.", StringComparison.OrdinalIgnoreCase))
                await _service.JoinRoom(jid);
            else _service.AddContact(jid);
            SelectConversation(jid, true);
            _newAddress.Clear();
            _newAddress.Focus();
        }
        catch (Exception ex) { ShowNotice(ex.Message); }
    }
    private void RefreshSafe()
    {
        // Service events can arrive on the XMPP thread; touch the DispatcherTimer only on the UI thread.
        if (Dispatcher.CheckAccess()) QueueRefresh();
        else Dispatcher.BeginInvoke(new Action(QueueRefresh), DispatcherPriority.Background);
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
        _connection.Foreground = linked ? Theme.Success : _service.IsBusy ? Theme.Muted : Theme.Danger;
        _connection.ToolTip = _service.Status;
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
                Margin = new Thickness(0, 0, 4, 0), ToolTip = jid + "  (right-click to remove)",
                Background = jid.Equals(_selected, StringComparison.OrdinalIgnoreCase) ? Theme.Selected : Theme.Card };
            button.Click += (_,_) => SelectConversation(jid, false);
            button.MouseRightButtonUp += (_,_) => RemoveTab(jid);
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

        string signature = ConversationSignature();
        // Status, roster and topic events are frequent. Leave the visible document alone when
        // this conversation's message set has not changed, so reconnect bursts do not flicker.
        if (!force && signature == _conversationSignature) return;
        _conversationSignature = signature;

        var document = new FlowDocument
        {
            PagePadding = new Thickness(0),
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = 12,
            Foreground = Theme.Text
        };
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
            var paragraph = new Paragraph
            {
                Margin = new Thickness(0, 0, 0, 2),
                // The equivalent of the old TextBox line tooltip: the full date and time of this message.
                ToolTip = message.Time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
            };
            paragraph.Inlines.Add(new Run(TimeStamp(message.Time) + " ") { Foreground = Theme.Muted });
            paragraph.Inlines.Add(new Run(speaker + ": ")
                { FontWeight = FontWeights.Bold, Foreground = message.Outgoing ? Theme.Accent : Brushes.LightGray });
            AddBody(paragraph, message.Body);
            document.Blocks.Add(paragraph);
        }
        _history.Document = document;
        _history.ToolTip = null;
        Dispatcher.BeginInvoke(new Action(() => _history.ScrollToEnd()), DispatcherPriority.Background);
    }
    // Chat bodies can span lines; FlowDocument needs explicit breaks, and each segment still linkifies URLs.
    private static void AddBody(Paragraph paragraph, string body)
    {
        string[] lines = body.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            if (i > 0) paragraph.Inlines.Add(new LineBreak());
            LinkUi.AddLinkedText(paragraph.Inlines, lines[i]);
        }
    }
    private void ChannelRightClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not ComboBoxItem item || item.Content is not ChannelChoice choice) return;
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
            PlacementTarget = this,
            Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint,
            Background = (Brush)FindResource("BrushCard"),
            Foreground = (Brush)FindResource("BrushText"),
            BorderBrush = (Brush)FindResource("BrushLine")
        };
        var remove = new MenuItem { Header = header, Foreground = (Brush)FindResource("BrushText") };
        remove.Click += async (_, _) => await RemoveChannelAsync(choice);
        menu.Items.Add(remove);
        // Open after the dropdown has closed, so its own click handling can't dismiss the menu.
        Dispatcher.BeginInvoke(new Action(() => menu.IsOpen = true), DispatcherPriority.Input);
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
        _topicHost.Visibility = Visibility.Visible;
        _topic.Inlines.Clear();
        _topic.Inlines.Add(new Run(message) { Foreground = Theme.Danger });
        _noticeTimer.Stop();
        _noticeTimer.Start();
    }
    private void ShowTopic(string topic)
    {
        _topic.Inlines.Clear();
        if (string.IsNullOrWhiteSpace(topic))
        {
            _topicHost.Visibility = Visibility.Collapsed;
            return;
        }
        _topicHost.Visibility = Visibility.Visible;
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
            if (!first) _topic.Inlines.Add(new Run("   "));
            first = false;
            _topic.Inlines.Add(new Run(key + ": ") { Foreground = Theme.Muted });
            if (key.Equals("Doctrine", StringComparison.OrdinalIgnoreCase)) LinkUi.AddDoctrine(_topic, value);
            else if (key.Equals("FC", StringComparison.OrdinalIgnoreCase))
                _topic.Inlines.Add(new Run(value) { FontWeight = FontWeights.Bold, Foreground = Theme.Accent });
            else _topic.Inlines.Add(new Run(value) { Foreground = StatusBrush(value) });
        }
    }
    private void AddTopicText(string text)
    {
        int cursor = 0;
        foreach (Match match in StatusWords.Matches(text))
        {
            if (match.Index > cursor) LinkUi.AddLinkedText(_topic.Inlines, text[cursor..match.Index]);
            _topic.Inlines.Add(new Run(match.Value) { Foreground = StatusBrush(match.Value) });
            cursor = match.Index + match.Length;
        }
        if (cursor < text.Length) LinkUi.AddLinkedText(_topic.Inlines, text[cursor..]);
    }
    private static Brush StatusBrush(string value) => value.Trim().ToUpperInvariant() switch
    {
        "GREEN" => Theme.Success,
        "THREATS INCOMING" or "BLUE" => Theme.Info,
        "NO NEW BEACONS" => Theme.Accent,
        "YELLOW" => Theme.Yellow,
        "OFFLINE" or "RED" => Theme.Danger,
        _ => Brushes.LightGray
    };
}
