using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AUTZ.IronWorks.Preview.Services;
namespace AUTZ.IronWorks.Preview.Views;
internal sealed class JabberChatWindow : Window
{
    private readonly JabberService _service;
    private readonly TreeView _list = new() { Background = Brushes.Transparent, Foreground = Brushes.White, BorderThickness = new Thickness(0) };
    private readonly TextBox _history = new() { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly TextBox _topic = new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
        MaxHeight = 90, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0,0,0,5) };
    private readonly TextBox _message = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 30, MaxHeight = 85, Margin = new Thickness(0,0,6,0) };
    private readonly TextBlock _status = new() { Foreground = Brushes.LightGray, FontSize = 11 };
    private readonly TextBlock _heading = new() { Foreground = Brushes.White, FontWeight = FontWeights.SemiBold };
    private static readonly string DividerFile = Path.Combine(AUTZ.IronWorks.Preview.Core.AppInfo.DataFolder, "jabber", "divider.json");
    private readonly ColumnDefinition _leftColumn = new() { Width = new GridLength(170) };
    private readonly HashSet<string> _roomJids = new(StringComparer.OrdinalIgnoreCase);
    private string _selected = "";
    public JabberChatWindow(JabberService service)
    {
        _service = service; Title = "Jabber"; Width = 560; Height = 550; MinWidth = 400; MinHeight = 330;
        Background = (Brush)FindResource("BrushBg"); Foreground = Brushes.White;
        var root = new DockPanel { Margin = new Thickness(7,3,7,7) };
        DockPanel.SetDock(_status, Dock.Top); root.Children.Add(_status);
        var grid = new Grid(); grid.ColumnDefinitions.Add(_leftColumn);
    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var splitter = new GridSplitter { Width = 5, HorizontalAlignment = HorizontalAlignment.Stretch,
        VerticalAlignment = VerticalAlignment.Stretch, Background = AUTZ.IronWorks.Preview.Core.Theme.Line,
        ResizeBehavior = GridResizeBehavior.PreviousAndNext, ResizeDirection = GridResizeDirection.Columns };
    Grid.SetColumn(splitter, 1); grid.Children.Add(splitter);
    try { if (File.Exists(DividerFile) && double.TryParse(File.ReadAllText(DividerFile),
        System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double saved))
        _leftColumn.Width = new GridLength(Math.Clamp(saved, 110, 420)); } catch { }
    splitter.DragCompleted += (_,_) => SaveDivider();
    var left = new DockPanel { Margin = new Thickness(0,0,4,0) };
        var addRow = new DockPanel { Margin = new Thickness(0,5,0,0) };
        var newAddress = new TextBox { MinWidth = 90 };
        var add = new Button { Content = "+", ToolTip = "Add full Jabber address" };
        async Task AddAddress()
        {
            string jid = newAddress.Text.Trim(); if (jid.Length == 0) return;
            try { if (jid.Contains("@conference.", StringComparison.OrdinalIgnoreCase) || jid.Contains("@muc.", StringComparison.OrdinalIgnoreCase)) await _service.JoinRoom(jid); else _service.AddContact(jid); _selected = jid; newAddress.Clear(); Refresh(); newAddress.Focus(); }
            catch (Exception ex) { _status.Text = ex.Message; }
        }
        newAddress.PreviewKeyDown += async (_,e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; await AddAddress(); }
        };
        add.Click += async (_,_) => await AddAddress();
        DockPanel.SetDock(add, Dock.Right); addRow.Children.Add(add); addRow.Children.Add(newAddress);
        DockPanel.SetDock(addRow, Dock.Bottom); left.Children.Add(addRow);
        _list.SelectedItemChanged += (_,_) =>
        {
            if (_list.SelectedItem is TreeViewItem { Tag: string jid }) { _selected = jid; ShowConversation(); }
        };
        left.Children.Add(_list); grid.Children.Add(left);
        var right = new DockPanel();
        _heading.Margin = new Thickness(0,0,0,5); DockPanel.SetDock(_heading, Dock.Top); right.Children.Add(_heading);
        DockPanel.SetDock(_topic, Dock.Top); right.Children.Add(_topic);
        var composer = new DockPanel { Margin = new Thickness(0,6,0,0) };
        var send = new Button { Content = "Send", MinWidth = 50 };
        async Task Send()
        {
            if (_selected.Length == 0) { _status.Text = "Select a contact or room."; return; }
            try
            {
                if (_roomJids.Contains(_selected)) await _service.SendRoom(_selected, _message.Text);
                else await _service.SendChat(_selected, _message.Text);
                _message.Clear(); ShowConversation();
            }
            catch (Exception ex) { _status.Text = ex.Message; }
        }
        send.Click += async (_,_) => await Send();
        _message.PreviewKeyDown += async (_,e) =>
        {
            if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
            { e.Handled = true; await Send(); }
        };
        DockPanel.SetDock(send, Dock.Right); composer.Children.Add(send); composer.Children.Add(_message);
        DockPanel.SetDock(composer, Dock.Bottom); right.Children.Add(composer);
        right.Children.Add(_history); Grid.SetColumn(right,2); grid.Children.Add(right);
        root.Children.Add(grid); Content = root;
        IronWindowChrome.Attach(this, "Jabber"); PopoutLayout.Track("Chat",this);
        _service.ChatChanged += RefreshSafe; _service.Changed += RefreshSafe;
        Closed += (_,_) => { _service.ChatChanged -= RefreshSafe; _service.Changed -= RefreshSafe; };
        Refresh();
    }
    private void SaveDivider()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(DividerFile)!);
            File.WriteAllText(DividerFile, _leftColumn.ActualWidth.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        catch (Exception ex) { AUTZ.IronWorks.Preview.Services.Log.Debug("JABBER", "divider save failed: " + ex.GetType().Name); }
    }
    private void RefreshSafe() => Dispatcher.BeginInvoke(new Action(Refresh));
    private void Refresh()
    {
        bool linked = _service.IsConnected;
        _status.Inlines.Clear();
        _status.Inlines.Add(new System.Windows.Documents.Run(linked ? "\u2714 " : "\u2716 ")
            { FontFamily = new FontFamily("Segoe UI Symbol"), Foreground = (Brush)FindResource(linked ? "BrushSuccess" : "BrushDanger") });
        _status.Inlines.Add(new System.Windows.Documents.Run(_service.Status));
        _list.Items.Clear();
    _roomJids.Clear();
    foreach (var group in _service.Contacts.GroupBy(x => x.Group).OrderBy(x => x.Key))
    {
      var parent = new TreeViewItem { Header = group.Key, Foreground = Brushes.LightGray, IsExpanded = true };
      foreach (var contact in group.OrderByDescending(x => x.Online).ThenBy(x => x.Name))
      {
        var item = new TreeViewItem { Header = (contact.Online ? "● " : "○ ") + contact.Name,
          Tag = contact.Jid, ToolTip = contact.Jid, Foreground = contact.Online ? Brushes.LightGreen : Brushes.LightGray,
          IsSelected = contact.Jid.Equals(_selected, StringComparison.OrdinalIgnoreCase) };
        parent.Items.Add(item);
      }
      _list.Items.Add(parent);
    }
    foreach (string room in _service.Rooms.OrderBy(x => x))
    {
      _roomJids.Add(room);
      _list.Items.Add(new TreeViewItem { Header = "# " + room.Split('@')[0], Tag = room,
        Foreground = Brushes.White, IsSelected = room.Equals(_selected, StringComparison.OrdinalIgnoreCase) });
    }
    ShowConversation();
    }
    private void ShowConversation()
    {
        _heading.Text = _selected;
        string topic = _roomJids.Contains(_selected) ? _service.RoomTopic(_selected) : "";
        _topic.Text = topic;
        _topic.Visibility = topic.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        _history.Text = string.Join("\n", _service.Chats.Where(x => x.Peer.Equals(_selected,StringComparison.OrdinalIgnoreCase))
            .OrderBy(x => x.Time).Select(x => $"[{x.Time:HH:mm}] {(x.Outgoing ? "You" : x.Peer)}: {x.Body}"));
        _history.ScrollToEnd();
    }
}
