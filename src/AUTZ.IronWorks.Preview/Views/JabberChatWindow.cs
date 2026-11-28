using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using AUTZ.IronWorks.Preview.Core;
using AUTZ.IronWorks.Preview.Services;
namespace AUTZ.IronWorks.Preview.Views;
internal sealed class JabberChatWindow : Window
{
    private readonly JabberService _service;
    private readonly TreeView _list = new() { Background = Brushes.Transparent, Foreground = Brushes.White, BorderThickness = new Thickness(0) };
    private readonly TextBox _history = new() { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly TextBox _topic = new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MaxHeight = 90, Margin = new Thickness(0,0,0,5) };
    private readonly TextBox _message = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 30, MaxHeight = 85, Margin = new Thickness(0,0,6,0) };
    private readonly TextBlock _status = new() { FontSize = 11 };
    private readonly TextBlock _heading = new() { Foreground = Brushes.White, FontWeight = FontWeights.SemiBold };
    private string _selected = "";
    private bool _selectedRoom;
    private bool _refreshing;
    private readonly ColumnDefinition _sidebar = new() { Width = new GridLength(170), MinWidth = 105 };
    private static readonly string WidthFile = Path.Combine(AppInfo.DataFolder, "jabber-sidebar.json");
    public JabberChatWindow(JabberService service)
    {
        _service = service; Title = "Jabber"; Width = 760; Height = 550; MinWidth = 440; MinHeight = 330;
        Background = (Brush)FindResource("BrushBg"); Foreground = Brushes.White;
        var root = new DockPanel { Margin = new Thickness(7,3,7,7) };
        _status.Margin = new Thickness(4,3,0,9);
        DockPanel.SetDock(_status, Dock.Top); root.Children.Add(_status);
        var grid = new Grid();
        try { if (File.Exists(WidthFile) && double.TryParse(File.ReadAllText(WidthFile), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double saved)) _sidebar.Width = new GridLength(Math.Clamp(saved, 105, 550)); } catch { }
        grid.ColumnDefinitions.Add(_sidebar);
        var splitter = new GridSplitter { Width = 6, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
            Background = Theme.Line, Cursor = Cursors.SizeWE, ResizeDirection = GridResizeDirection.Columns, ResizeBehavior = GridResizeBehavior.PreviousAndNext };
        splitter.MouseEnter += (_,_) => splitter.Background = Theme.Accent;
        splitter.MouseLeave += (_,_) => splitter.Background = Theme.Line;
        splitter.DragCompleted += (_,_) => SaveSidebarWidth();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 190 });
        var left = new DockPanel { Margin = new Thickness(0,0,3,0) };
        var addRow = new DockPanel { Margin = new Thickness(0,5,0,0) };
        var kind = new ComboBox { Width = 67, Margin = new Thickness(0,0,4,0), ItemsSource = new[] { "Buddy", "Room" }, SelectedIndex = 0, ToolTip = "Add buddy or chatroom" };
        var newAddress = new TextBox { MinWidth = 30, Margin = new Thickness(0) };
        var add = new Button { Content = "+", Padding = new Thickness(7,3,7,3), ToolTip = "Add full Jabber address" };
        async Task AddAddress()
        {
            string jid = newAddress.Text.Trim(); if (jid.Length == 0) return;
            try { if (kind.SelectedIndex == 1) await _service.JoinRoom(jid); else _service.AddContact(jid); _selected = jid; _selectedRoom = kind.SelectedIndex == 1; newAddress.Clear(); Refresh(); newAddress.Focus(); }
            catch (Exception ex) { _status.Text = ex.Message; }
        }
        newAddress.PreviewKeyDown += async (_,e) => { if (e.Key == Key.Enter) { e.Handled = true; await AddAddress(); } };
        add.Click += async (_,_) => await AddAddress();
        DockPanel.SetDock(add, Dock.Right); addRow.Children.Add(add);
        DockPanel.SetDock(kind, Dock.Left); addRow.Children.Add(kind); addRow.Children.Add(newAddress);
        DockPanel.SetDock(addRow, Dock.Bottom); left.Children.Add(addRow);
        _list.SelectedItemChanged += (_,_) =>
        {
            if (!_refreshing && _list.SelectedItem is TreeViewItem { Tag: string jid })
            { _selected = jid; _selectedRoom = _service.Rooms.Contains(jid, StringComparer.OrdinalIgnoreCase); ShowConversation(); }
        };
        left.Children.Add(_list); grid.Children.Add(left);
        Grid.SetColumn(splitter,1); grid.Children.Add(splitter);
        var right = new DockPanel { Margin = new Thickness(8,0,0,0) };
        _heading.Margin = new Thickness(0,0,0,5); DockPanel.SetDock(_heading,Dock.Top); right.Children.Add(_heading);
        DockPanel.SetDock(_topic,Dock.Top); right.Children.Add(_topic);
        var composer = new DockPanel { Margin = new Thickness(0,6,0,0) };
        var send = new Button { Content = "Send", MinWidth = 50, Style = (Style)FindResource("PrimaryButton") };
        async Task Send()
        {
            if (_selected.Length == 0) { _status.Text = "Select a buddy or room."; return; }
            try
            {
                if (_selectedRoom) await _service.SendRoom(_selected, _message.Text);
                else await _service.SendChat(_selected, _message.Text);
                _message.Clear(); ShowConversation();
            }
            catch (Exception ex) { _status.Text = ex.Message; }
        }
        send.Click += async (_,_) => await Send();
        _message.PreviewKeyDown += async (_,e) => { if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0) { e.Handled = true; await Send(); } };
        DockPanel.SetDock(send,Dock.Right); composer.Children.Add(send); composer.Children.Add(_message);
        DockPanel.SetDock(composer,Dock.Bottom); right.Children.Add(composer);
        right.Children.Add(_history); Grid.SetColumn(right,2); grid.Children.Add(right);
        root.Children.Add(grid); Content = root;
        IronWindowChrome.Attach(this,"Jabber"); PopoutLayout.Track("Chat",this);
        _service.ChatChanged += RefreshSafe; _service.Changed += RefreshSafe;
        Closed += (_,_) => { SaveSidebarWidth(); _service.ChatChanged -= RefreshSafe; _service.Changed -= RefreshSafe; };
        Loaded += (_,_) => { AutoHideScrollbars.Attach(_list); AutoHideScrollbars.Attach(_history); AutoHideScrollbars.Attach(_topic); };
        Refresh();
    }
    private void SaveSidebarWidth()
    {
        try { Directory.CreateDirectory(AppInfo.DataFolder); File.WriteAllText(WidthFile, _sidebar.ActualWidth.ToString(System.Globalization.CultureInfo.InvariantCulture)); }
        catch (Exception ex) { Log.Debug("JABBER", "sidebar save failed: " + ex.GetType().Name); }
    }
    private void RefreshSafe() => Dispatcher.BeginInvoke(new Action(Refresh));
    private void Refresh()
    {
        string status = _service.Status;
        _status.Text = (status == "Connected" ? "● " : "● ") + status;
        _status.Foreground = status == "Connected" ? Theme.Success : Theme.Danger;
        _refreshing = true;
        try
        {
            _list.Items.Clear();
            foreach (var contact in _service.Contacts.OrderByDescending(c => c.Online).ThenBy(c => c.Name))
            {
                var item = new TreeViewItem { Header = (contact.Online && status == "Connected" ? "●  " : "○  ") + contact.Name,
                    Tag = contact.Jid, ToolTip = contact.Jid, Foreground = contact.Online && status == "Connected" ? Brushes.LightGreen : Brushes.LightGray,
                    IsSelected = !_selectedRoom && contact.Jid.Equals(_selected,StringComparison.OrdinalIgnoreCase) };
                _list.Items.Add(item);
            }
            foreach (string room in _service.Rooms.OrderBy(x => x))
            {
                var item = new TreeViewItem { Header = "▢  " + room.Split('@')[0], Tag = room, ToolTip = room,
                    Foreground = Brushes.White, IsSelected = _selectedRoom && room.Equals(_selected,StringComparison.OrdinalIgnoreCase) };
                _list.Items.Add(item);
            }
        }
        finally { _refreshing = false; }
        ShowConversation();
    }
    private void ShowConversation()
    {
        _heading.Text = _selected.Length == 0 ? "" : _selected.Split('@')[0];
        string topic = _selectedRoom ? _service.RoomTopic(_selected) : "";
        _topic.Text = topic;
        _topic.Visibility = topic.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        _history.Text = string.Join("\n", _service.Chats.Where(x => x.Peer.Equals(_selected,StringComparison.OrdinalIgnoreCase))
            .OrderBy(x => x.Time).Select(x => $"[{x.Time:HH:mm}] {(x.Outgoing ? "You" : x.Peer)}: {x.Body}"));
        _history.ScrollToEnd();
    }
}
