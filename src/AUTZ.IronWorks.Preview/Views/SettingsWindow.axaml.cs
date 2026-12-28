
// EVE-IW-Preview
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
// This program is free software, licensed under the GNU GPL version 3. It comes with NO WARRANTY. See the LICENSE file.
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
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
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AUTZ.IronWorks.Preview.Core;
using AUTZ.IronWorks.Preview.Models;
using AUTZ.IronWorks.Preview.Services;

namespace AUTZ.IronWorks.Preview.Views;

public partial class SettingsWindow : Window
{
    // order matches the left-hand menu
    private const int PageGeneral_ = 0;
    private const int PageClients_ = 1;
    private const int PageThumbs_ = 2;          // appearance and behaviour of the thumbnails, together
    private const int PageGroups_ = 3;          // the character groups and Find Running Clients
    private const int PageHotkeys_ = 4;
    private const int PageIntelSettings_ = 5;   // Intel: Jabber login and chat-log channels
    private const int PageAlerts_ = 6;          // notifications and log monitoring
    private const int PageEveUi_ = 7;           // EVE UI profiles: copy one character's core_char settings to others
    private const int PageMemory_ = 8;          // the Performance page: features, memory, client speed, top programs, exclusions

    private const int MaxThumbRows = 60;

    private static readonly string[] Positions =
    {
        "TopLeft", "TopCenter", "TopRight", "LeftCenter", "Center", "RightCenter",
        "BottomLeft", "BottomCenter", "BottomRight"
    };

    private static readonly string[] BorderStyles = { "Solid", "Dashed", "Dotted", "DashDot", "Double", "CornerBrackets" };
    private static readonly string[] ActionTexts = { "Do nothing", "Maximise it", "Restore it (un-maximise)" };
    private static readonly string[] ActionValues = { "None", "Maximise", "Restore" };
    private static readonly string[] SlotActionTexts = { "Use character setting", "Do nothing", "Maximise it", "Restore it" };
    private static readonly string[] SlotLeaveTexts = { "Use character setting", "Minimise", "Do not minimise" };
    private static readonly string[] StackTexts = { "Down the left edge", "Along the top" };

    // hover notes for drop-down options
    private static readonly Dictionary<string, string> OptionTips = new()
    {
        ["TopLeft"] = "Top left corner.", ["TopCenter"] = "Top, in the middle.", ["TopRight"] = "Top right corner.",
        ["LeftCenter"] = "Left side, in the middle.", ["Center"] = "Centre of the thumbnail.", ["RightCenter"] = "Right side, in the middle.",
        ["BottomLeft"] = "Bottom left corner.", ["BottomCenter"] = "Bottom, in the middle.", ["BottomRight"] = "Bottom right corner.",
        ["Solid"] = "A plain line.", ["Dashed"] = "Long dashes.", ["Dotted"] = "Small dots.", ["DashDot"] = "Dash, dot, dash.",
        ["Double"] = "Two thin lines.", ["CornerBrackets"] = "Only the four corners.",
        ["Do nothing"] = "Leave the window as it is.", ["Maximise it"] = "Make it fill the screen.", ["Restore it (un-maximise)"] = "Turn off full-screen maximise.",
        ["Down the left edge"] = "New thumbnails stack downwards on the left.", ["Along the top"] = "New thumbnails line up across the top."
    };

    /// <summary>One row under Events To Watch: the alert, its tick box, its sound and volume.</summary>
    private sealed class AlertRow
    {
        public string Kind = "";
        public CheckBox? Enabled;
        public ComboBox Sound = null!;
        public Slider Volume = null!;
        public TextBox Cooldown = null!;     // for "mining" this is the seconds with no mining before the alert
    }
    private readonly List<AlertRow> _alertRows = new();
    private TextBox? _intelJumpsBox;               // how far away an intel report may be
    private CheckBox? _intelAnsiblexBox;            // count Ansiblex hops as one jump

    private sealed record PageDef(string Title, ScrollViewer Page, Control[] Cards);

    private readonly PreviewManager _manager;
    private readonly List<PageDef> _pages = new();
    private readonly List<Border> _navItems = new();
    private readonly List<Border> _navBars = new();
    private readonly List<TextBlock> _navTexts = new();
    private readonly Dictionary<string, StackPanel> _navGroups = new();
    private readonly Dictionary<string, TextBlock> _navGroupArrows = new();
    private int _pageIndex = -1;

    private readonly Dictionary<string, AppSettings> _edited = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _baseline = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<TextBlock> _intelNavTexts = new();        // the whole Intel group: dimmed while intel is off
    private readonly Dictionary<string, string> _profileHotkeys = new(StringComparer.OrdinalIgnoreCase);
    private sealed class ThumbRow
    {
        public Grid Panel = null!;
        public CheckBox Show = null!;
        public TextBox Name = null!;
    }
    private readonly List<ThumbRow> _thumbRows = new();
    private ThumbnailGroup? _shownThumbGroup;      // the thumbnail group on screen (it is in use)
    private SlotHotkeyGroup? _shownSlotGroup;      // the client-hotkey group on screen (it is in use)
    private bool _groupLoading;
    private readonly List<(string Name, CheckBox Box)> _scanBoxes = new();
    private readonly List<HotkeyField> _slotFields = new();
    private readonly List<(ComboBox OnEnter, ComboBox OnLeave)> _slotSwitchFields = new();
    private HashSet<string> _running;
    private bool _fontsLoaded;
    private readonly DispatcherTimer _memTimer = new() { Interval = TimeSpan.FromSeconds(2) };   // runs only while the Performance page is showing
    private readonly DispatcherTimer _progTimer = new() { Interval = TimeSpan.FromSeconds(10) };  // Top Programs: only while the Performance page is showing and the window isn't minimised
    private bool _progBusy;
    private TrimEstimate? _trimEstimate;
    private ClipboardInfo? _clipInfo;
    private bool _clipBusy;
    private IReadOnlyList<ProgramUsage> _programs = Array.Empty<ProgramUsage>();
    private readonly List<string> _runningList;    // the logged-in characters, in client order
    private bool _orderLoading;
    private List<string> _characters = new();
    private AppSettings _work;                 // the profile shown right now (a copy: nothing real changes until APPLY or SAVE)
    private AppState _state;
    private string _stateBaseline = "";
    private string _activeProfile;
    private string _shownProfile;
    private string? _currentCharacter;
    private int _charFailPage = PageThumbs_;           // the page holding the per-character field that failed to validate
    private bool _loading;
    private bool _quiet;                       // validate without showing messages or jumping pages
    private bool _closing;

    // ---------- EVE UI page: account sort, copy, remove a departed character's file ----------
    private IReadOnlyList<EveSettingsService.ProfileFolder> _eveFolders = Array.Empty<EveSettingsService.ProfileFolder>();
    private IReadOnlyList<EveSettingsService.CharFile> _eveFiles = Array.Empty<EveSettingsService.CharFile>();
    private IReadOnlyList<EveSettingsService.UserFile> _eveAccounts = Array.Empty<EveSettingsService.UserFile>();
    private readonly Dictionary<string, long> _eveIds = new(StringComparer.OrdinalIgnoreCase);      // character name -> id (ESI)
    private readonly Dictionary<long, string> _eveNames = new();                                   // the other way round, for labels
    private bool _eveIdsDone;                   // true once the ESI lookup has come back (known names or not)
    private bool _forceEveNameLookup;           // Refresh: ask ESI about every id once, even the names already stored (a rename)
    // the account sort board: which account each character settings file here is sorted under (0 = the unsorted
    // pool), the chips showing them and the columns they sit in - drag a chip between columns (and within one),
    // every drop saves
    private readonly Dictionary<long, long> _eveAssign = new();          // character id -> account id
    private readonly Dictionary<long, List<long>> _eveOrder = new();     // account id -> its chips, top to bottom
    private readonly List<(long CharId, TextBlock Label, Border Chip)> _eveSortChips = new();
    private readonly List<EveSortZone> _eveSortZones = new();
    private Point _dragFrom;                       // where a chip drag started (distance threshold for a drag)
    private bool _dragMoved;                       // the pointer crossed the threshold: this is a drag, not a click
    private bool _eveDragging;                     // one drag at a time: no second drag from the same press
    private long _eveDragCharId;                   // the chip being dragged
    private Border? _eveDragChip;                  // its visual, for pointer capture and lost-capture cleanup
    private IPointer? _eveDragPointer;             // the pointer captured by the drag
    private Border? _eveDragTargetBody;            // the column or pool box currently lit under the pointer
    private Point _eveDragBoardPoint;              // pointer in EveBoard coordinates, for edge auto-scroll
    private readonly DispatcherTimer _eveDragScrollTimer = new() { Interval = TimeSpan.FromMilliseconds(20) };
    private readonly Stopwatch _eveDragScrollWatch = new();
    private const double EveDragEdgeZone = 44;          // px from the top/bottom where auto-scroll starts
    private const double EveDragMinScrollSpeed = 90;    // px/s at the edge of the zone
    private const double EveDragMaxScrollSpeed = 720;   // px/s right at the edge
    private double _eveColWidthSeen;               // the width the account columns were last drawn at: a resize redraws them
    // selection and the copy flow: rings = selected characters, highlights = copy targets, the account heading
    // selected for Remove account. Rings and the account are mutually exclusive so the two Remove buttons
    // never disagree about what they act on; Copy From -> Copy To is a mode with Cancel to leave it.
    private readonly HashSet<long> _eveRings = new();
    private readonly HashSet<long> _eveHighlights = new();
    private long _eveSourceId;                     // the last ringed character: the one a copy would start from
    private bool _eveTargetMode;                   // true between Copy From and Copy To/Cancel
    private long _eveSelectedAccount;              // 0 = no account heading selected
    // the pool's filter/sort view and the Backups list's filter/sort view (Excel-filter style)
    private string _eveUnsortedFilter = "";
    private bool _eveUnsortedAsc = true;
    private string _eveBackupFilter = "";
    private int _eveBackupSort;                    // 0 = newest first, 1 = A-Z, 2 = Z-A

    /// <summary>What a highlighted (copy target) chip looks like: the orange wash under the ring's solid border.</summary>
    private static readonly IBrush EveHighlightBrush = new SolidColorBrush(Color.FromArgb(70, 0xF9, 0x73, 0x16));

    /// <summary>One column of the sort board: the account it stands for (0 = the unsorted pool), its border
    /// (lit while a chip is dragged over it, or while the account is selected), the panel its chips sit in,
    /// its clickable heading and the hint shown when it's empty.</summary>
    private sealed class EveSortZone
    {
        public long AccountId;
        public Border Body = null!;
        public Panel Chips = null!;
        public TextBlock Hint = null!;
        public TextBlock Header = null!;
    }

    public SettingsWindow(PreviewManager manager)
    {
        InitializeComponent();
        // Attach the chrome before Track, like every other popout (Pings, Jabber, Memory, Map): the frame
        // is part of the window by the time the saved size and position are applied, so nothing that
        // happens after the restore can put the window back at its default.
        IronWindowChrome.Attach(this, "Configuration");
        PopoutLayout.Track("Settings", this);
        _manager = manager;

        _state = manager.State.Clone();
        _state.RunOnStartup = StartupService.IsEnabled();
        _activeProfile = _state.ActiveProfile;
        _shownProfile = _activeProfile;
        _work = manager.Settings.Clone();
        _edited[_shownProfile] = _work;
        _runningList = manager.RunningCharacters().ToList();
        _running = new HashSet<string>(_runningList, StringComparer.OrdinalIgnoreCase);

        // drop-down contents
        // the list of every installed font is only built when the font box is first used (it takes time and memory)
        FontBox.AddHandler(PointerPressedEvent, (_, _) => EnsureFonts(), RoutingStrategies.Tunnel);
        FontBox.GotFocus += (_, _) => EnsureFonts();
        LabelPositionBox.ItemsSource = Positions;
        SwitchingModeBox.ItemsSource = new[] { "Character", "Client" };
        ActiveStyleBox.ItemsSource = BorderStyles;
        InactiveStyleBox.ItemsSource = BorderStyles;
        CharActionBox.ItemsSource = ActionTexts;
        StackDirectionBox.ItemsSource = StackTexts;
        NotifyVolumeSlider.ValueChanged += (_, _) => NotifyVolumeText.Text = $"{(int)NotifyVolumeSlider.Value}%";
        foreach (var box in new[] { LabelPositionBox, ActiveStyleBox, InactiveStyleBox, CharActionBox, StackDirectionBox, NotifySoundCombo })
            AddOptionTips(box);

        // the per-character colour falls back to the default colour, so keep them in step
        LabelColourBox.HexChanged += () =>
        {
            CharColourBox.FallbackHex = ColourField.TryParse(LabelColourBox.Hex, out _) ? LabelColourBox.Hex : "#FFFFFF";
            UpdatePreview();
        };
        CharColourBox.HexChanged += UpdatePreview;
        FontSizeBox.TextChanged += (_, _) => UpdatePreview();


        _memTimer.Tick += (_, _) => RefreshMemory();
        _progTimer.Tick += (_, _) => RefreshPrograms();
        HotkeyField.RecordingChanged += OnHotkeyRecording;
        foreach (var box in FixedHotkeyBoxes()) box.TextChanged += () => OnHotkeyFieldChanged(box);
        PropertyChanged += (_, e) => { if (e.Property == WindowStateProperty) UpdateMemoryTimers(); };
        MemTrack.SizeChanged += (_, _) => UpdateMemoryBar();
        // the sort board re-flows its account columns whenever the card gets wider or narrower; both chip
        // lists scroll while a chip is dragged (edge auto-scroll + the mouse wheel)
        EveBoard.SizeChanged += (_, _) => EveBoardResized();
        _eveDragScrollTimer.Tick += EveDragScrollTick;
        EveBoard.AddHandler(PointerWheelChangedEvent, EveBoardWheel, RoutingStrategies.Tunnel);
        Deactivated += (_, _) => { if (_eveDragging) EveStopDrag(); };
        LoadMemoryControls();

        foreach (var pair in _state.ProfileHotkeys) _profileHotkeys[pair.Key] = pair.Value;
        NextProfileBox.Text = _state.NextProfileHotkey;
        PrevProfileBox.Text = _state.PreviousProfileHotkey;
        SuspendKeyBox.Text = _state.SuspendHotkey;
        NextDesktopBox.Text = _state.NextDesktopHotkey;
        PrevDesktopBox.Text = _state.PreviousDesktopHotkey;
        LoadPerformance();
        BuildSwitcherClientRows();
        RunOnStartupBox.IsChecked = _state.RunOnStartup;
        DebugLogsBox.IsChecked = _state.DebugLogs;
        DebugLogBox.IsChecked = _state.DebugLogging;
        (_state.DebugLogMode == "PerSession" ? DebugSessionRadio : DebugContinuousRadio).IsChecked = true;
        PinTrayBox.IsChecked = _state.PinTrayIcon;
        AlwaysAdminBox.IsChecked = _state.AlwaysAdmin;
        UpdateAlwaysAdminControls();
        UpdateComponentToggleButtons();

        VersionText.Text = "v" + AppInfo.Version;
        SidebarVersion.Text = "Version " + AppInfo.Version;
        FolderText.Text = "Settings:  " + DataFolder + "\nLog:       " + LogPath;

        BuildNav();
        RestoreCardStates();            // cards remember open/closed across restarts
        FollowIntel(_manager.IntelEnabled);
        AutoHideScrollbars.Attach(this);
        foreach (var page in _pages) AutoHideScrollbars.Attach(page.Page);
        RefreshProfileBox();
        LoadFrom();
        CaptureBaseline(_shownProfile);
        _stateBaseline = StateSnapshot();
        var jabber = JabberHub.Instance;
        SetJabberStatus();
        LoadJabberFrom();
        jabber.Changed += JabberChanged;
        SelectPage(0);
        
    }

    private void UpdateComponentToggleButtons()
    {
        SwitcherToggleBtn.Content = _manager.SwitcherEnabled ? "Disable Switcher" : "Enable Switcher";
        MemoryCleanerToggleBtn.Content = _manager.MemoryCleanerEnabled ? "Disable Memory Cleaner" : "Enable Memory Cleaner";
    }

    private void SwitcherToggle_Click(object sender, RoutedEventArgs e)
    {
        _manager.ToggleSwitcher();
        _state.SwitcherEnabled = _manager.SwitcherEnabled;
        UpdateComponentToggleButtons();
        BuildSwitcherClientRows();
    }

    private void MemoryCleanerToggle_Click(object sender, RoutedEventArgs e)
    {
        _manager.ToggleMemoryCleaner();
        _state.MemoryCleanerEnabled = _manager.MemoryCleanerEnabled;
        UpdateComponentToggleButtons();
        UpdateMemoryTimers();
    }

    private static string DataFolder => AppInfo.DataFolder;

    private static string LogPath => Path.Combine(DataFolder, "preview.log");

    // ---------- left-hand menu ----------

    // Resolve newly introduced XAML controls by name, avoiding stale generated field references.
    private ScrollViewer NewPage(string name) =>
        this.FindControl<ScrollViewer>(name) ?? throw new InvalidOperationException("Missing settings page: " + name);

    private Control NewControl(string name) =>
        this.FindControl<Control>(name) ?? throw new InvalidOperationException("Missing settings card: " + name);

    private CheckBox JabberCheck(string name) =>
        this.FindControl<CheckBox>(name) ?? throw new InvalidOperationException("Missing Jabber checkbox: " + name);

    private void BuildNav()
    {
        _pages.Add(new PageDef("General", PageGeneral, new Control[] { CardGeneral }));
        _pages.Add(new PageDef("Clients", NewPage("PageClients"), new Control[] { NewControl("CardClients") }));
        _pages.Add(new PageDef("Thumbnails", PageThumbs, new Control[] { CardSize, CardLabel, CardActiveBorder, CardCharacter, CardInteraction }));
        _pages.Add(new PageDef("Grouping", PageGroups, new Control[] { CardRoster, CardScan, CardClientOrder }));
        _pages.Add(new PageDef("Hotkeys", PageHotkeys, new Control[] { CardCycling, CardHotkeyOptions, CardSlotKeys, CardCharActions, CardSkipped, CardProfileKeys, CardOtherKeys }));
        _pages.Add(new PageDef("Settings", NewPage("PageIntelSettings"), new Control[] { NewControl("CardIntelSettings") }.Concat(BuildIntelImportCards()).ToArray()));
        _pages.Add(new PageDef("Alerts", PageAlerts, new Control[] { CardNotifyMain, CardLogEvents, CardLogMain }));
        _pages.Add(new PageDef("EVE UI", NewPage("PageEveUi"), new Control[] { NewControl("CardEveSort"), NewControl("CardEveBackups") }));   // sorts accounts by hand, then copies or removes EVE's own files
        _pages.Add(new PageDef("Performance", PageMemory, new Control[] { CardMemoryNow, CardMemoryTop }));
        _pages.Add(new PageDef("Diagnostics", PageDiagnostics, new Control[] { CardDiagnostics }));
        if (AdminAccess.IsOwner) _pages.Add(new PageDef("Admin", PageAdmin, new Control[] { NewControl("CardOwnerTrace") }));
        _pages.Add(new PageDef("About", PageAbout, new Control[] { CardAbout }));
        AddNavPage(0, NavPanel, false);
        AddNavGroup("Switcher", 1, 4);
        AddNavGroup("Intel", 5, 5);
        var intel = _navGroups["Intel"];
        // Everything in the Intel group belongs to intel: it is dimmed and does nothing while the tray's
        // Disable Intel is on - the settings page as well as the Scanner, Map, Pings and Jabber links.
        _intelNavTexts.Add(_navTexts[PageIntelSettings_]);
        _intelNavTexts.Add(AddNavAction(intel, "Scanner", () => { if (_manager.IntelEnabled) OpenIntel_Click(this, new RoutedEventArgs()); }));
        _intelNavTexts.Add(AddNavAction(intel, "Map", () => { if (_manager.IntelEnabled) OpenMap_Click(this, new RoutedEventArgs()); }));
        _intelNavTexts.Add(AddNavAction(intel, "Pings", () => { if (_manager.IntelEnabled) JabberOpen_Click(this, new RoutedEventArgs()); }));
        _intelNavTexts.Add(AddNavAction(intel, "Jabber", () => { if (_manager.IntelEnabled) JabberChat_Click(this, new RoutedEventArgs()); }));
        AddNavPage(6, NavPanel, false);          // Alerts sits below Intel: it covers every page, not just the switcher
        // The bottom four menu entries are fixed: Performance, Diagnostics, Admin, About. New pages go above Performance.
        for (int i = 7; i < _pages.Count; i++) AddNavPage(i, NavPanel, false);
    }

    private void AddNavGroup(string title, int first, int last)
    {
        var holder = new StackPanel();
        var head = new Grid { Cursor = new Cursor(StandardCursorType.Hand), Margin = new Thickness(0, 2, 0, 4), Background = Brushes.Transparent };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var label = new TextBlock { Text = title, FontSize = 13.5, FontWeight = FontWeight.Bold,
            Foreground = IronTheme.Text, Margin = new Thickness(12, 9, 0, 9) };
        var arrow = new TextBlock { Text = "▸", Foreground = IronTheme.Accent, Margin = new Thickness(0, 9, 10, 9) };
        Grid.SetColumn(arrow, 1);
        head.Children.Add(label);
        head.Children.Add(arrow);
        var children = new StackPanel { IsVisible = false };
        head.PointerReleased += (_, _) =>
        {
            bool open = !children.IsVisible;
            children.IsVisible = open;
            arrow.Text = open ? "▾" : "▸";
        };
        holder.Children.Add(head);
        holder.Children.Add(children);
        NavPanel.Children.Add(holder);
        _navGroups[title] = children;
        _navGroupArrows[title] = arrow;
        for (int i = first; i <= last; i++) AddNavPage(i, children, true);
    }

    private void AddNavPage(int index, Panel parent, bool nested)
    {
        var bar = new Border { Width = 3, CornerRadius = new CornerRadius(2, 0, 0, 2), Background = Brushes.Transparent };
        var text = new TextBlock { Text = _pages[index].Title, FontSize = 13.5,
            FontWeight = FontWeight.Bold, Margin = new Thickness(nested ? 23 : 11, 9, 10, 9),
            VerticalAlignment = VerticalAlignment.Center };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(text, 1);
        grid.Children.Add(bar);
        grid.Children.Add(text);
        var item = new Border { Child = grid, Background = Brushes.Transparent, BorderBrush = Brushes.Transparent,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3),
            Margin = new Thickness(0, 0, 0, 3), Cursor = new Cursor(StandardCursorType.Hand) };
        item.PointerReleased += (_, _) => SelectPage(index);
        item.PointerEntered += (_, _) => { if (index != _pageIndex) { item.Background = IronTheme.Card; text.Foreground = IronTheme.Text; } };
        item.PointerExited += (_, _) => { if (index != _pageIndex) { item.Background = Brushes.Transparent; text.Foreground = IronTheme.Muted; } };
        parent.Children.Add(item);
        _navItems.Add(item);
        _navBars.Add(bar);
        _navTexts.Add(text);
    }
    /// <summary>A left-pane item that opens a popout instead of selecting a settings page. Returns its label so it can be dimmed.</summary>
    private TextBlock AddNavAction(Panel parent, string title, Action action)
    {
        var bar = new Border { Width = 3, CornerRadius = new CornerRadius(2, 0, 0, 2), Background = Brushes.Transparent };
        var text = new TextBlock { Text = title, FontSize = 13.5, FontWeight = FontWeight.Bold,
            Margin = new Thickness(23, 9, 10, 9), VerticalAlignment = VerticalAlignment.Center,
            Foreground = IronTheme.Muted };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(text, 1);
        grid.Children.Add(bar);
        grid.Children.Add(text);
        var item = new Border { Child = grid, Background = Brushes.Transparent, BorderBrush = Brushes.Transparent,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3),
            Margin = new Thickness(0, 0, 0, 3), Cursor = new Cursor(StandardCursorType.Hand) };
        item.PointerReleased += (_, _) => action();
        item.PointerEntered += (_, _) => { item.Background = IronTheme.Card; text.Foreground = IronTheme.Text; };
        item.PointerExited += (_, _) => { item.Background = Brushes.Transparent; text.Foreground = IronTheme.Muted; };
        parent.Children.Add(item);
        return text;
    }
    /// <param name="force">Only validation (Fail) uses it: it must reach the page with the bad value even when
    /// that page is one of the Intel entries the tray's Disable Intel has switched off.</param>
    private void SelectPage(int index, bool force = false)
    {
        if (index < 0 || index >= _pages.Count) return;
        if (!force && index == PageIntelSettings_ && !_manager.IntelEnabled) return;   // Disable Intel: the whole Intel menu is off
        bool leavingThumbs = _pageIndex == PageGroups_ && index != PageGroups_;     // the character list is on this page
        _pageIndex = index;
        // Which group to unfold so the page just selected is visible: only the Intel settings page sits
        // inside a group (Alerts and everything else are on their own), never a hard-coded page number.
        string? group = index >= 1 && index <= 4 ? "Switcher" : index == PageIntelSettings_ ? "Intel" : null;
        if (group is not null && _navGroups.TryGetValue(group, out var children))
        {
            children.IsVisible = true;
            _navGroupArrows[group].Text = "▾";
        }

        for (int i = 0; i < _pages.Count; i++)
        {
            bool on = i == index;
            _pages[i].Page.IsVisible = on;
            _navItems[i].Background = on ? IronTheme.Selected : Brushes.Transparent;       // accent-lo
            _navItems[i].BorderBrush = on ? IronTheme.AccentLine : Brushes.Transparent;    // accent-line
            _navBars[i].Background = on ? IronTheme.Accent : Brushes.Transparent;          // the orange left bar
            _navTexts[i].Foreground = on ? Brushes.White : IronTheme.Muted;
        }
        PageTitleText.Text = _pages[index].Title;
        _pages[index].Page.Offset = new Vector(0, 0);
        if (leavingThumbs) RefreshAfterThumbEdit();

        // the memory and program readings are only taken while the Performance page is showing
        if (index == PageMemory_) RefreshMemory();
        if (index == PageEveUi_) RefreshEveUi();   // EVE's settings files change outside the app
        UpdateMemoryTimers();
    }

    /// <summary>The memory readings and the Top Programs list run only while the Performance page is showing and the window isn't minimised.</summary>
    private void UpdateMemoryTimers()
    {
        if (_pageIndex == PageMemory_ && WindowState != WindowState.Minimized)
        {
            if (!_memTimer.IsEnabled) _memTimer.Start();
            if (!_progTimer.IsEnabled)
            {
                _progTimer.Start();
                RefreshPrograms();
            }
        }
        else
        {
            _memTimer.Stop();
            _progTimer.Stop();
        }
    }

    /// <summary>Opens a collapsed card (a card the user has collapsed would otherwise hide what the search or an error points at).
    /// The app opening a card is not the user's choice, so it is not written to the remembered card state.</summary>
    private void ExpandCard(Control card)
    {
        if (card is not Expander expander) return;
        bool was = _cardStateQuiet;
        _cardStateQuiet = true;
        try { expander.IsExpanded = true; }
        finally { _cardStateQuiet = was; }
    }

    private void ExpandCardsOnPage(int page)
    {
        if (page < 0 || page >= _pages.Count) return;
        foreach (var card in _pages[page].Cards) ExpandCard(card);
    }

    /// <summary>true while the app opens a card itself (search, error focus), so that isn't saved as the user's choice.</summary>
    private bool _cardStateQuiet;

    /// <summary>Puts every card back the way it was left last time and remembers the next click on a header.
    /// Called once after BuildNav, when every card (including the ones built in code) exists.</summary>
    private void RestoreCardStates()
    {
        foreach (var page in _pages)
            foreach (var card in page.Cards)
            {
                if (card is not Expander expander) continue;
                string key = CardKey(expander);
                if (SettingsCardState.Get(key) is bool open) expander.IsExpanded = open;
                expander.PropertyChanged += (_, e) =>
                {
                    if (e.Property == Expander.IsExpandedProperty && !_cardStateQuiet)
                        SettingsCardState.Set(key, expander.IsExpanded);
                };
            }
    }

    /// <summary>The card's x:Name (stable across reworded headers); cards built in code have no name, so they
    /// fall back to their header text.</summary>
    private static string CardKey(Expander expander) =>
        !string.IsNullOrEmpty(expander.Name) ? expander.Name : "hdr:" + (expander.Header?.ToString() ?? "");

    private static void ScrollToCard(ScrollViewer page, Control card)
    {
        try
        {
            page.UpdateLayout();
            if (page.Content is not Visual content) return;
            var at = card.TranslatePoint(new Point(0, 0), content);
            if (at is null) return;
            page.Offset = new Vector(page.Offset.X, Math.Max(0, at.Value.Y - 6));
        }
        catch { }
    }

    // ---------- status line ----------

    private void SetStatus(string text, bool good)
    {
        StatusText.Text = text;
        StatusText.Foreground = good ? IronTheme.Success : IronTheme.Accent;
    }

    // ---------- loading the shown profile into the controls ----------

    private void LoadFrom()
    {
        var s = _work;

        s.EnsureGroups();

        // remembered slots that no longer mean anything are dropped before they can seed the roster below
        s.PruneSlotCharacters(_running);

        // fill the group in use from the characters already known the first time a profile is opened
        if (!s.RosterInitialised)
        {
            var first = s.ActiveThumbGroup() ?? s.ThumbnailGroups[0];
            foreach (string name in s.Characters.Keys.Where(AppSettings.IsCharacterKey)
                         .Concat(s.SlotCharacters.Values.Where(v => !string.IsNullOrWhiteSpace(v)))
                         .Concat(_running))
            {
                if (!first.Characters.Contains(name, StringComparer.OrdinalIgnoreCase)) first.Characters.Add(name);
            }
            s.RosterInitialised = true;
        }

        // General
        (s.PositionMode == AppSettings.ModeClient ? ModeClientRadio : ModeCharacterRadio).IsChecked = true;
        InheritBox.IsChecked = s.NewCharactersInheritPosition;
        StackDirectionBox.SelectedIndex = s.StackDirection == "Across" ? 1 : 0;
        RefreshLayoutBox();
        RefreshRegionNote();
        SameSizeBox.IsChecked = s.SameSizeForAll;
        WidthBox.Text = s.PreviewWidth.ToString();
        HeightBox.Text = s.PreviewHeight.ToString();
        ClickableBox.IsChecked = s.ThumbnailsClickable;
        LoginClickableBox.IsChecked = s.LoginScreensClickable;
        LockBox.IsChecked = s.LockPositions;
        SnapBox.IsChecked = s.SnapEnabled;
        OnTopBox.IsChecked = s.AlwaysOnTop;
        SnapDistBox.Text = s.SnapDistance.ToString();
        RefreshBox.Text = s.RefreshMilliseconds.ToString();

        // Appearance
        OpacitySlider.Value = Math.Clamp(s.ThumbnailOpacityPercent, 10, 100);
        LabelsBox.IsChecked = s.ShowLabels;
        if (_fontsLoaded)
        {
            var fonts = (FontBox.ItemsSource as IEnumerable<string>) ?? Array.Empty<string>();
            FontBox.SelectedItem =
                fonts.FirstOrDefault(f => f.Equals(s.LabelFontName, StringComparison.OrdinalIgnoreCase)) ??
                fonts.FirstOrDefault(f => f.Equals("Segoe UI", StringComparison.OrdinalIgnoreCase));
        }
        else
        {
            FontBox.ItemsSource = new List<string> { string.IsNullOrWhiteSpace(s.LabelFontName) ? "Segoe UI" : s.LabelFontName };
            FontBox.SelectedIndex = 0;
        }
        FontSizeBox.Text = s.LabelFontSize.ToString();
        BoldBox.IsChecked = s.LabelBold;
        LabelColourBox.Hex = s.DefaultLabelColourHex;
        LabelOpacitySlider.Value = Math.Clamp(s.LabelOpacityPercent, 10, 100);
        LabelBgBox.Hex = s.LabelBackgroundHex;
        LabelBgOpacitySlider.Value = Math.Clamp(s.LabelBackgroundOpacityPercent, 0, 100);
        LabelPositionBox.SelectedItem = Positions.Contains(s.LabelPosition) ? s.LabelPosition : "TopLeft";
        OffsetXBox.Text = s.LabelOffsetX.ToString();
        OffsetYBox.Text = s.LabelOffsetY.ToString();
        HighlightBox.IsChecked = s.HighlightActive;
        ColourBox.Hex = s.ActiveBorderHex;
        ActiveWidthBox.Text = s.ActiveBorderWidth.ToString();
        ActiveStyleBox.SelectedItem = BorderStyles.Contains(s.ActiveBorderStyle) ? s.ActiveBorderStyle : "Solid";
        InactiveBox.IsChecked = s.ShowInactiveBorder;
        InactiveColourBox.Hex = s.InactiveBorderHex;
        InactiveWidthBox.Text = s.InactiveBorderWidth.ToString();
        InactiveStyleBox.SelectedItem = BorderStyles.Contains(s.InactiveBorderStyle) ? s.InactiveBorderStyle : "Solid";
        UpdateSliderLabels();

        // Thumbnails
        LoginScreensBox.IsChecked = s.ShowLoginScreens;
        LoadThumbGroups();
        HideActiveBox.IsChecked = s.HideActiveThumbnail;
        HideUnfocusedBox.IsChecked = s.HideWhenEveNotFocused;
        HideDelayBox.Text = s.HideDelayMs.ToString();

        // Hotkeys
        ForwardBox.Text = s.CycleForwardHotkey;
        BackBox.Text = s.CycleBackHotkey;
        LoginForwardBox.Text = s.CycleLoginForwardHotkey;
        LoginBackBox.Text = s.CycleLoginBackHotkey;
        CycleLoginBox.IsChecked = s.CycleIncludeLoginScreens;
        _orderLoading = true;
        try
        {
            (s.ClientOrderMode == AppSettings.OrderManual ? OrderManualRadio :
             s.ClientOrderMode == AppSettings.OrderSaved ? OrderSavedRadio : OrderAutoRadio).IsChecked = true;
        }
        finally { _orderLoading = false; }
        UpdateOrderNote();
        HotkeysOnlyEveBox.IsChecked = s.HotkeysOnlyInEve;
        PassThroughBox.IsChecked = s.HotkeyPassThrough;
        HotkeysInConfigBox.IsChecked = s.HotkeysInConfig;
        SwitchingModeBox.SelectedIndex = s.SwitchingMode == AppSettings.ModeClient ? 1 : 0;
        ApplySwitchingModeUi();
        LoadSlotGroups();
        ProfileHotkeyBox.Text = _profileHotkeys.TryGetValue(_shownProfile, out var hotkey) ? hotkey : "";

        // Clients
        AutoMinBox.IsChecked = s.AutoMinimiseInactive;
        KeepLastBox.IsChecked = s.AutoMinimiseKeepLastActive;
        MinOnStartBox.IsChecked = s.AutoMinimiseOnStart;
        AutoMinDelayBox.Text = s.AutoMinimiseDelaySeconds.ToString();

        // Notifications
        NotifyEnabledBox.IsChecked = s.NotificationsEnabled;
        NotifySkipActiveBox.IsChecked = s.NotifySkipActiveClient;
        NotifyFlashBox.IsChecked = s.NotifyFlashBorder;
        NotifyColourBox.Hex = s.NotifyBorderHex;
        NotifySecondsBox.Text = s.NotifyBorderSeconds.ToString();
        SoundGapBox.Text = s.AlertSoundGapSeconds.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        NotifyToastBox.IsChecked = s.NotifyToast;
        NotifySoundBox.IsChecked = s.NotifySound;
        MoveOldCustomSound(s);
        FillSoundCombo(NotifySoundCombo, false, s.NotifySoundName);
        NotifyVolumeSlider.Value = Math.Clamp(s.NotifyVolume, 0, 100);
        NotifyVolumeText.Text = $"{(int)NotifyVolumeSlider.Value}%";
        NotifySpeakBox.IsChecked = s.NotifySpeak;

        // Log monitoring
        GameFolderBox.Text = s.GameLogFolder;
        ChatFolderBox.Text = s.ChatLogFolder;
        BuildAlertRows(s);
        LoadChannels(s);
        LoadIntelImport(s);
        LogSystemBox.IsChecked = s.ShowSystemName;
        LogStatusText.Text = _manager.LogStatus;

        CharColourBox.FallbackHex = ColourField.TryParse(LabelColourBox.Hex, out _) ? LabelColourBox.Hex : "#FFFFFF";
        RebuildCharacterLists();
        UpdatePreview();
    }

    /// <summary>Builds the list of installed fonts the first time the font box is used.</summary>
    private void EnsureFonts()
    {
        if (_fontsLoaded) return;
        _fontsLoaded = true;
        string? current = FontBox.SelectedItem as string;
        var fonts = FontManager.Current.SystemFonts.Select(f => f.Name).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        FontBox.ItemsSource = fonts;
        FontBox.SelectedItem =
            fonts.FirstOrDefault(f => f.Equals(current, StringComparison.OrdinalIgnoreCase)) ??
            fonts.FirstOrDefault(f => f.Equals("Segoe UI", StringComparison.OrdinalIgnoreCase));
    }

    private void UpdateSliderLabels()
    {
        if (OpacityLabel is null || OpacitySlider is null || BgOpacityLabel is null || LabelBgOpacitySlider is null) return;
        if (LabelOpacityLabel is not null && LabelOpacitySlider is not null)
            LabelOpacityLabel.Text = "Text Opacity: " + (int)Math.Round(LabelOpacitySlider.Value) + "%";
        OpacityLabel.Text = "Thumbnail Opacity: " + (int)Math.Round(OpacitySlider.Value) + "%";
        BgOpacityLabel.Text = "Background Opacity: " + (int)Math.Round(LabelBgOpacitySlider.Value) + "%";
    }

    private void OpacitySlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e) => UpdateSliderLabels();
    private void LabelOpacitySlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        UpdateSliderLabels();
        UpdatePreview();
    }
    private void CharLabelStyle_TextChanged(object sender, TextChangedEventArgs e) => UpdatePreview();
    private void BgOpacitySlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e) => UpdateSliderLabels();

    // ---------- client hotkey groups ----------

    private async Task<string?> AskGroupName(string title, string initial, IEnumerable<string> existing, string current = "")
    {
        string? raw = await PromptWindow.AskAsync(this, title, "Group name:", initial);
        if (raw is null) return null;
        string name = raw.Trim();
        if (name.Length == 0)
        {
            Warn("Please type a name.");
            return null;
        }
        if (name.Length > 40)
        {
            Warn("Please keep the name to 40 characters or fewer.");
            return null;
        }
        if (existing.Any(n => n.Equals(name, StringComparison.OrdinalIgnoreCase) && !n.Equals(current, StringComparison.OrdinalIgnoreCase)))
        {
            Warn("There's already a group called \"" + name + "\".");
            return null;
        }
        return name;
    }

    /// <summary>Fills the group drop-down, shows the group in use and builds its lines.</summary>
    private void LoadSlotGroups()
    {
        _work.EnsureGroups();
        _groupLoading = true;
        try
        {
            SlotGroupBox.Items.Clear();
            foreach (var g in _work.ClientHotkeyGroups) SlotGroupBox.Items.Add(g.Name);
            _shownSlotGroup = _work.FindSlotGroup(_work.ActiveClientHotkeyGroup);
            SlotGroupBox.SelectedItem = _shownSlotGroup is null
                ? null
                : SlotGroupBox.Items.Cast<string>().FirstOrDefault(n => n.Equals(_shownSlotGroup.Name, StringComparison.OrdinalIgnoreCase));
        }
        finally { _groupLoading = false; }
        DeleteSlotGroupBtn.IsEnabled = _work.ClientHotkeyGroups.Count > 1;
        BuildSlotRows();
    }

    /// <summary>One row per client, with its jump-to key and optional switching options. The list is as long as
    /// the player runs: "+ Add client" appends a row, and any row can be unticked or removed.</summary>
    private void BuildSlotRows()
    {
        SlotHotkeyHost.Children.Clear();
        _slotFields.Clear();
        _slotSwitchFields.Clear();
        var group = _shownSlotGroup;
        if (group is null) return;

        int highest = 0;
        foreach (string key in group.Hotkeys.Keys.Concat(group.Switching.Keys))
        {
            if (int.TryParse(key, out int n) && n > highest) highest = n;
        }
        int rows = Math.Max(group.Rows, highest);

        for (int i = 1; i <= rows; i++)
        {
            int index = i - 1;
            string slot = i.ToString();
            group.Switching.TryGetValue(slot, out var saved);
            var row = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            for (int col = 0; col < 3; col++)
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var tick = new CheckBox
            {
                IsChecked = true,
                Margin = new Thickness(0, 14, 8, 0),
                VerticalAlignment = VerticalAlignment.Center,
                [ToolTip.TipProperty] = "Untick to drop this client and move the ones after it up"
            };
            tick.Click += (_, _) => { if (tick.IsChecked != true) RemoveSlotRow(index); };

            var name = new TextBlock
            {
                Text = "Client " + slot,
                FontWeight = FontWeight.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 14, 8, 0)
            };
            Grid.SetColumn(name, 1);
            row.Children.Add(tick);
            row.Children.Add(name);

            var field = new HotkeyField { Text = group.Hotkeys.TryGetValue(slot, out var key) ? key : "" };
            var enter = new ComboBox
            {
                ItemsSource = SlotActionTexts,
                SelectedIndex = Array.IndexOf(ActionValues, saved?.ActivateAction) + 1
            };
            var leave = new ComboBox
            {
                ItemsSource = SlotLeaveTexts,
                SelectedIndex = saved?.MinimiseOnLeave switch { true => 1, false => 2, null => 0 }
            };
            AddSlotField("Jump-To Hotkey", field, 2);
            AddSlotField("On switch to", enter, 3);
            AddSlotField("On switch away", leave, 4);

            var remove = new Button
            {
                Content = "Remove",
                FontSize = 11,
                Padding = new Thickness(10, 3, 10, 3),
                Margin = new Thickness(8, 14, 0, 0),
                [ToolTip.TipProperty] = "Drop this client and move the ones after it up"
            };
            remove.Click += (_, _) => RemoveSlotRow(index);
            Grid.SetColumn(remove, 5);
            row.Children.Add(remove);

            SlotHotkeyHost.Children.Add(row);
            _slotFields.Add(field);
            _slotSwitchFields.Add((enter, leave));
            field.TextChanged += () => OnHotkeyFieldChanged(field);

            void AddSlotField(string title, Control control, int column)
            {
                var stack = new StackPanel { Margin = new Thickness(0, 0, column < 5 ? 8 : 0, 0) };
                var label = new SelectableTextBlock { Classes = { "fieldLabel" }, Text = title };
                Avalonia.Automation.AutomationProperties.SetName(control, $"Client {slot}: {title}");
                stack.Children.Add(label);
                stack.Children.Add(control);
                Grid.SetColumn(stack, column);
                row.Children.Add(stack);
            }
        }

        SlotCountText.Text = rows == 1 ? "1 client" : $"{rows} clients";
    }

    /// <summary>Drops one row: the hotkeys and switching options of the rows after it move up a place.</summary>
    private void RemoveSlotRow(int index)
    {
        var group = _shownSlotGroup;
        if (group is null) return;
        CommitSlotGroup();
        int count = _slotFields.Count;
        if (count <= 1) { BuildSlotRows(); return; }      // one row is kept so the card is never empty
        if (index < 0 || index >= count) index = count - 1;

        for (int j = index; j < count - 1; j++)
        {
            string from = (j + 2).ToString(), to = (j + 1).ToString();
            if (group.Hotkeys.TryGetValue(from, out var key)) group.Hotkeys[to] = key; else group.Hotkeys.Remove(to);
            if (group.Switching.TryGetValue(from, out var sw)) group.Switching[to] = sw; else group.Switching.Remove(to);
        }
        group.Hotkeys.Remove(count.ToString());
        group.Switching.Remove(count.ToString());
        group.Rows = count - 1;
        BuildSlotRows();
    }

    /// <summary>Stores what is typed in the lines into the group on screen.</summary>
    private void CommitSlotGroup()
    {
        var group = _shownSlotGroup;
        if (group is null) return;
        group.Hotkeys = new Dictionary<string, string>();
        group.Switching = new Dictionary<string, ClientSwitchSettings>();
        for (int i = 0; i < _slotFields.Count; i++)
        {
            string slot = (i + 1).ToString();
            if (_slotFields[i].Text.Length > 0) group.Hotkeys[slot] = _slotFields[i].Text;
            var (enter, leave) = _slotSwitchFields[i];
            int action = enter.SelectedIndex - 1;
            string? activate = action >= 0 && action < ActionValues.Length ? ActionValues[action] : null;
            bool? minimise = leave.SelectedIndex switch { 1 => true, 2 => false, _ => null };
            if (activate is not null || minimise.HasValue)
                group.Switching[slot] = new ClientSwitchSettings { ActivateAction = activate, MinimiseOnLeave = minimise };
        }
        group.Rows = Math.Max(1, _slotFields.Count);
    }

    private void SlotGroup_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_groupLoading || _work is null || SlotGroupBox.SelectedItem is not string name) return;
        var group = _work.FindSlotGroup(name);
        if (group is null || ReferenceEquals(group, _shownSlotGroup)) return;
        CommitSlotGroup();
        _work.ActiveClientHotkeyGroup = group.Name;
        _shownSlotGroup = group;
        BuildSlotRows();
        SetStatus($"Client hotkey group “{group.Name}” is in use. Press Apply or Save to use it.", false);
    }

    private void AddSlot_Click(object sender, RoutedEventArgs e)
    {
        var group = _shownSlotGroup;
        if (group is null) return;
        CommitSlotGroup();
        group.Rows++;
        BuildSlotRows();
        if (_slotFields.Count > 0) _slotFields[_slotFields.Count - 1].Focus();
    }

    private async void NewSlotGroup_Click(object sender, RoutedEventArgs e)
    {
        string? name = await AskGroupName("New client hotkey group", "", _work.ClientHotkeyGroups.Select(g => g.Name));
        if (name is null) return;
        CommitSlotGroup();
        _work.ClientHotkeyGroups.Add(new SlotHotkeyGroup { Name = name });
        _work.ActiveClientHotkeyGroup = name;
        LoadSlotGroups();
        SetStatus($"Group “{name}” created and in use. Press Apply or Save to use it.", false);
    }

    private async void RenameSlotGroup_Click(object sender, RoutedEventArgs e)
    {
        var group = _shownSlotGroup;
        if (group is null) return;
        string? name = await AskGroupName("Rename client hotkey group", group.Name, _work.ClientHotkeyGroups.Select(g => g.Name), group.Name);
        if (name is null) return;
        CommitSlotGroup();
        group.Name = name;
        _work.ActiveClientHotkeyGroup = name;
        LoadSlotGroups();
    }

    private async void DeleteSlotGroup_Click(object sender, RoutedEventArgs e)
    {
        var group = _shownSlotGroup;
        if (group is null) return;
        if (_work.ClientHotkeyGroups.Count <= 1)
        {
            Warn("There has to be at least one group.");
            return;
        }
        if (await Dialogs.AskAsync(this, "Delete group", "Delete the client hotkey group \"" + group.Name + "\" and its hotkeys?", "Delete", "Cancel") != 0) return;
        CommitSlotGroup();
        _work.ClientHotkeyGroups.Remove(group);
        _work.ActiveClientHotkeyGroup = _work.ClientHotkeyGroups[0].Name;
        LoadSlotGroups();
        SetStatus("Group deleted. Press Apply or Save to use it.", false);
    }

    // ---------- the character lists ----------

    /// <summary>Rebuilds every list that shows characters: the Thumbnails list, the skip and never-minimise ticks and the Characters picker.</summary>
    private void RebuildCharacterLists()
    {
        _characters = _work.AllGroupCharacters()
            .Concat(_work.Characters.Keys.Where(AppSettings.IsCharacterKey))
            .Concat(_running)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        SkipChecks.Children.Clear();
        MinChecks.Children.Clear();
        BuildThumbRows(0);

        RebuildOrderList();
        BuildTickList(SkipChecks, c => c.ExcludeFromCycling, (c, v) => c.ExcludeFromCycling = v);
        BuildTickList(MinChecks, c => c.NeverMinimise, (c, v) => c.NeverMinimise = v);

        bool any = _characters.Count > 0;
        NoSkipText.IsVisible = !(any);
        NoMinText.IsVisible = !(any);
        NoCharText.IsVisible = !(any);
        NoCharText2.IsVisible = !(any);

        _loading = true;
        _currentCharacter = null;
        CharBox.Items.Clear();
        CharBox2.Items.Clear();
        foreach (string name in _characters)
        {
            CharBox.Items.Add(name);
            CharBox2.Items.Add(name);
        }
        _loading = false;

        CharBox.IsEnabled = any;
        CharBox2.IsEnabled = any;
        SetCharacterFieldsEnabled(any);
        if (any)
        {
            CharBox.SelectedIndex = 0;
        }
        else
        {
            LabelBox.Text = "";
            CharColourBox.Hex = "";
            CharLabelSizeBox.Text = "";
            CharLabelOpacityBox.Text = "";
            CharWidthBox.Text = "";
            CharHeightBox.Text = "";
            CharHotkeyBox.Text = "";
            CharActionBox.SelectedIndex = 0;
            CharMinLeaveBox.IsChecked = false;
        }
    }

    // ---------- client order ----------

    private static string ModeOfRadios(bool manual, bool saved) =>
        manual ? AppSettings.OrderManual : saved ? AppSettings.OrderSaved : AppSettings.OrderAutomatic;

    private void OrderMode_Changed(object sender, RoutedEventArgs e)
    {
        UpdateOrderNote();
        if (_orderLoading || _work is null) return;
        _work.ClientOrderMode = ModeOfRadios(OrderManualRadio.IsChecked == true, OrderSavedRadio.IsChecked == true);
        RebuildOrderList();
    }

    private void PositionMode_Changed(object sender, RoutedEventArgs e) => UpdateOrderNote();

    /// <summary>Positions by client + Automatic order is the one pairing where thumbnails change place when a client closes and reopens: say so.</summary>
    private void UpdateOrderNote()
    {
        if (OrderPositionNote is null || ModeClientRadio is null || OrderAutoRadio is null) return;
        OrderPositionNote.IsVisible = ModeClientRadio.IsChecked == true && OrderAutoRadio.IsChecked == true;
    }

    /// <summary>Known characters that aren't in the order yet: the logged-in ones first (in client order), then the rest A-Z.
    /// The remembered slot map is deliberately not a source here: it holds slot → character guesses that go stale
    /// (and used to fill this list with junk titles).</summary>
    private List<string> PendingOrderCharacters()
    {
        var cmp = StringComparer.OrdinalIgnoreCase;
        var order = _work.ClientOrder;
        var others = _work.AllGroupCharacters()
            .Concat(_work.Characters.Keys.Where(AppSettings.IsCharacterKey))
            .Except(_runningList, cmp)
            .Distinct(cmp)
            .OrderBy(n => n, cmp);
        return _runningList.Concat(others)
            .Distinct(cmp)
            .Where(n => !order.Contains(n, cmp))
            .ToList();
    }

    private void RebuildOrderList()
    {
        if (OrderChecks is null || _work is null) return;
        OrderChecks.Children.Clear();
        OrderListPanel.IsVisible = _work.ClientOrderMode == AppSettings.OrderManual;
        OrderSavedPanel.IsVisible = _work.ClientOrderMode == AppSettings.OrderSaved;
        UpdateCapturePanel();
        if (_work.ClientOrderMode == AppSettings.OrderSaved) UpdateSavedOrderPanel();
        if (_work.ClientOrderMode != AppSettings.OrderManual) return;

        var order = _work.ClientOrder;
        for (int i = 0; i < order.Count; i++)
        {
            int index = i;
            string name = order[i];
            var row = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var box = new CheckBox
            {
                Content = Ui.SelectableLabel($"{i + 1}.  {name}" + (_running.Contains(name) ? "   (logged in)" : "")),
                IsChecked = true,
                Margin = new Thickness(0),
                VerticalAlignment = VerticalAlignment.Center,
                [ToolTip.TipProperty] = "Untick to take this character out of the order"
            };
            box.Click += (_, _) =>
            {
                if (box.IsChecked != true) order.RemoveAt(index);
                RebuildOrderList();
            };

            var up = new Button { Content = "▲", FontSize = 11, Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(8, 0, 0, 0), IsEnabled = index > 0, [ToolTip.TipProperty] = "Move up" };
            up.Click += (_, _) => MoveInOrder(index, -1);
            var down = new Button { Content = "▼", FontSize = 11, Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(4, 0, 0, 0), IsEnabled = index < order.Count - 1, [ToolTip.TipProperty] = "Move down" };
            down.Click += (_, _) => MoveInOrder(index, 1);

            Grid.SetColumn(up, 1);
            Grid.SetColumn(down, 2);
            row.Children.Add(box);
            row.Children.Add(up);
            row.Children.Add(down);
            OrderChecks.Children.Add(row);
        }

        // known characters that aren't part of the order yet: shown unticked, and only counted once ticked
        foreach (string name in PendingOrderCharacters())
        {
            string chosen = name;
            var box = new CheckBox
            {
                Content = Ui.SelectableLabel(name + (_running.Contains(name) ? "   (logged in)" : "") + "   (not in the order)"),
                IsChecked = false,
                Margin = new Thickness(0, 0, 0, 6),
                [ToolTip.TipProperty] = "Tick to add this character to the end of the order"
            };
            box.Click += (_, _) =>
            {
                if (box.IsChecked == true && !order.Contains(chosen, StringComparer.OrdinalIgnoreCase)) order.Add(chosen);
                RebuildOrderList();
            };
            OrderChecks.Children.Add(box);
        }

        NoOrderText.IsVisible = OrderChecks.Children.Count == 0;
    }

    /// <summary>The saved order as editable entries: tick to keep a character in it, untick or Remove to take them out.
    /// The list no longer grows by itself, and for the running profile an edit is stored straight away - there is
    /// nothing to press afterwards.</summary>
    private void UpdateSavedOrderPanel()
    {
        if (SavedOrderList is null || SavedOrderText is null || _work is null) return;
        bool isActive = _shownProfile.Equals(_activeProfile, StringComparison.OrdinalIgnoreCase);
        var order = _work.ClientOrder;

        SavedOrderList.Children.Clear();
        SavedOrderText.IsVisible = order.Count == 0;
        SavedOrderText.Text = "Nothing saved yet. Open your clients in order, then press Save current order.";
        for (int i = 0; i < order.Count; i++)
        {
            int index = i;
            string name = order[i];
            var row = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var box = new CheckBox
            {
                Content = Ui.SelectableLabel($"{i + 1}.  {name}" + (_running.Contains(name) ? "   (logged in)" : "")),
                IsChecked = true,
                Margin = new Thickness(0),
                VerticalAlignment = VerticalAlignment.Center,
                [ToolTip.TipProperty] = "Untick to take this character out of the saved order"
            };
            box.Click += (_, _) =>
            {
                if (box.IsChecked != true) RemoveFromSavedOrder(index);
            };

            var remove = new Button
            {
                Content = "Remove",
                FontSize = 11,
                Padding = new Thickness(10, 3, 10, 3),
                Margin = new Thickness(8, 0, 0, 0),
                [ToolTip.TipProperty] = "Take this character out of the saved order"
            };
            remove.Click += (_, _) => RemoveFromSavedOrder(index);

            Grid.SetColumn(remove, 1);
            row.Children.Add(box);
            row.Children.Add(remove);
            SavedOrderList.Children.Add(row);
        }

        ResetOrderBtn.IsEnabled = isActive;
        OrderResetNote.IsVisible = !(isActive);
        OrderResetNote.Text = "Switch to this profile first: Reset order works on the profile that is running.";
    }

    /// <summary>One entry was unticked or removed in the saved order list. For the running profile the change is
    /// stored straight away: MergeLiveGeometry keeps the live list over the window's copy on every Apply/Save,
    /// so anything that waited here would be silently reverted the next time anything else was applied.</summary>
    private void RemoveFromSavedOrder(int index)
    {
        var order = _work.ClientOrder;
        if (index < 0 || index >= order.Count) return;
        string name = order[index];
        order.RemoveAt(index);
        RebuildOrderList();
        bool running = _shownProfile.Equals(_activeProfile, StringComparison.OrdinalIgnoreCase);
        if (running)
        {
            _manager.ReplaceClientOrder(order);
            RebaselineOrder();
            SetStatus($"“{name}” was taken out of the saved order. Saved straight away.", true);
        }
        else
        {
            SetStatus($"“{name}” was taken out of the saved order. Press Apply or Save to keep the change.", false);
        }
    }

    /// <summary>The order was edited in place: the "nothing unsaved" snapshot follows, so closing the window
    /// doesn't offer to save a change that is already stored.</summary>
    private void RebaselineOrder()
    {
        if (!_baseline.TryGetValue(_shownProfile, out var json)) return;
        try
        {
            var baseline = JsonSerializer.Deserialize<AppSettings>(json);
            if (baseline is null) return;
            baseline.ClientOrder = new List<string>(_work.ClientOrder);
            baseline.SavedAccountSlots = new Dictionary<string, int>(_work.SavedAccountSlots, StringComparer.OrdinalIgnoreCase);
            _baseline[_shownProfile] = ToJson(baseline);
        }
        catch { }
    }

    /// <summary>The order was changed in the running app (Save current order / Reset order): this window's copy and its "nothing unsaved" baseline follow.</summary>
    private void SyncOrderFromManager(IReadOnlyList<string> order)
    {
        _work.ClientOrder = new List<string>(order);
        _work.SavedAccountSlots = new Dictionary<string, int>(_manager.Settings.SavedAccountSlots, StringComparer.OrdinalIgnoreCase);
        if (!_baseline.TryGetValue(_shownProfile, out var json)) return;
        try
        {
            var baseline = JsonSerializer.Deserialize<AppSettings>(json);
            if (baseline is null) return;
            baseline.ClientOrder = new List<string>(order);
            baseline.SavedAccountSlots = new Dictionary<string, int>(_manager.Settings.SavedAccountSlots, StringComparer.OrdinalIgnoreCase);
            _baseline[_shownProfile] = ToJson(baseline);
        }
        catch { }
    }

    /// <summary>"Save current order" (Automatic and Saved mode): what is stored right now, and whether the button can be used.</summary>
    private void UpdateCapturePanel()
    {
        if (OrderCapturePanel is null || _work is null) return;
        OrderCapturePanel.IsVisible = !(_work.ClientOrderMode == AppSettings.OrderManual);
        bool isActive = _shownProfile.Equals(_activeProfile, StringComparison.OrdinalIgnoreCase);
        var stored = isActive ? _manager.Settings.ClientOrder : _work.ClientOrder;
        SaveOrderBtn.IsEnabled = isActive;
        SaveOrderNote.Text = !isActive
            ? "Switch to this profile first: Save current order works on the profile that is running."
            : stored.Count == 0
                ? "Nothing is stored yet."
                : "Stored right now:  " + string.Join(",  ", stored.Select((n, i) => $"{i + 1}. {n}"));
    }

    private void SaveCurrentOrder_Click(object sender, RoutedEventArgs e)
    {
        var saved = _manager.SaveCurrentClientOrder();
        if (saved.Count == 0)
        {
            SetStatus("No logged-in EVE clients are open, so there is no order to save. Log your characters in, then try again.", false);
            return;
        }
        SyncOrderFromManager(saved);
        RebuildOrderList();
        SetStatus(_work.ClientOrderMode == AppSettings.OrderSaved
            ? $"Saved the order of {saved.Count} client(s)."
            : $"Saved the order of {saved.Count} client(s). Choose Saved above and press Apply or Save to use it.", true);
    }

    private async void ResetOrder_Click(object sender, RoutedEventArgs e)
    {
        if (await Dialogs.AskAsync(this, "Reset client order",
                "Clear the saved client order now?\n\nThe clients that are open right now are put back in the order they were opened. Any character that isn't open is forgotten.",
                "Reset", "Cancel") != 0) return;
        int cleared = _manager.ClearClientOrder();
        var now = _manager.Settings.ClientOrder;
        SyncOrderFromManager(now);
        _running = new HashSet<string>(_manager.RunningCharacters(), StringComparer.OrdinalIgnoreCase);
        RebuildOrderList();
        SetStatus(now.Count == 0
            ? $"Saved order cleared ({cleared} name(s) removed). No clients are open, so it builds again as they open."
            : $"Saved order cleared ({cleared} name(s) removed). The saved order stays empty until you press Save current order.", true);
    }

    private void MoveInOrder(int index, int direction)
    {
        var order = _work.ClientOrder;
        int to = index + direction;
        if (index < 0 || index >= order.Count || to < 0 || to >= order.Count) return;
        (order[index], order[to]) = (order[to], order[index]);
        RebuildOrderList();
    }

    private void OrderTickAll_Click(object sender, RoutedEventArgs e)
    {
        _work.ClientOrder.AddRange(PendingOrderCharacters());
        RebuildOrderList();
    }

    private void OrderUntickAll_Click(object sender, RoutedEventArgs e)
    {
        _work.ClientOrder.Clear();
        RebuildOrderList();
    }

    private void BuildTickList(StackPanel host, Func<CharacterSettings, bool> get, Action<CharacterSettings, bool> set)
    {
        foreach (string name in _characters)
        {
            string chosen = name;
            var existing = _work.TryGetCharacter(name);
            var box = new CheckBox
            {
                Content = Ui.SelectableLabel(_running.Contains(name) ? name + "   (logged in)" : name),
                IsChecked = existing is not null && get(existing)
            };
            box.Click += (_, _) => set(_work.GetOrAddCharacter(chosen), box.IsChecked == true);
            host.Children.Add(box);
        }
    }

    /// <summary>Keeps what was typed for the current character before the lists are rebuilt (invalid input is ignored).</summary>
    private void CommitCurrentQuietly()
    {
        bool before = _quiet;
        _quiet = true;
        try { CommitCharacter(); }
        finally { _quiet = before; }
    }

    private void SelectAll_Click(object sender, RoutedEventArgs e) => SetAllShown(true);
    private void SelectNone_Click(object sender, RoutedEventArgs e) => SetAllShown(false);

    private void SetAllShown(bool shown)
    {
        LoginScreensBox.IsChecked = shown;
        foreach (var row in _thumbRows) row.Show.IsChecked = shown;       // stored when you press Apply or Save
    }

    // ---------- thumbnail groups ----------

    /// <summary>Fills the group drop-down and shows the group in use. (The lines are built by RebuildCharacterLists.)</summary>
    private void LoadThumbGroups()
    {
        _work.EnsureGroups();
        _groupLoading = true;
        try
        {
            ThumbGroupBox.Items.Clear();
            foreach (var g in _work.ThumbnailGroups) ThumbGroupBox.Items.Add(g.Name);
            _shownThumbGroup = _work.FindThumbGroup(_work.ActiveThumbnailGroup);
            ThumbGroupBox.SelectedItem = _shownThumbGroup is null
                ? null
                : ThumbGroupBox.Items.Cast<string>().FirstOrDefault(n => n.Equals(_shownThumbGroup.Name, StringComparison.OrdinalIgnoreCase));
        }
        finally { _groupLoading = false; }
        ShowUnlistedBox.IsChecked = _shownThumbGroup?.ShowOthers ?? true;
        DeleteThumbGroupBtn.IsEnabled = _work.ThumbnailGroups.Count > 1;
    }

    /// <summary>One line per character in the group. A group with nobody in it starts with a single empty line; + adds more.</summary>
    private void BuildThumbRows(int extraBlank)
    {
        ClientChecks.Children.Clear();
        _thumbRows.Clear();
        var group = _shownThumbGroup;
        if (group is null) return;

        foreach (string name in group.Characters) AddThumbRow(name);
        int blanks = Math.Max(extraBlank, group.Characters.Count == 0 ? 1 : 0);
        for (int i = 0; i < blanks; i++) AddThumbRow("");
        AddThumbBtn.IsEnabled = _thumbRows.Count < MaxThumbRows;
    }

    private ThumbRow AddThumbRow(string name)
    {
        var existing = name.Length == 0 ? null : _work.TryGetCharacter(name);

        var panel = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        panel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        panel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        panel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var show = new CheckBox
        {
            IsChecked = !(existing?.Hidden ?? false),
            Margin = new Thickness(0, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center,
            [ToolTip.TipProperty] = "Show this character's thumbnail"
        };
        var box = new TextBox { Text = name, Margin = new Thickness(0), [ToolTip.TipProperty] = "Character name" };
        var tag = new TextBlock
        {
            Text = name.Length > 0 && _running.Contains(name) ? "logged in" : "",
            FontSize = 11,
            Foreground = IronTheme.Success,
            Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        var remove = new Button
        {
            Content = "✕",
            Padding = new Thickness(10, 3, 10, 3),
            Margin = new Thickness(8, 0, 0, 0),
            [ToolTip.TipProperty] = "Take this character out of the group"
        };

        var row = new ThumbRow { Panel = panel, Show = show, Name = box };
        remove.Click += (_, _) => RemoveThumbRow(row);

        Grid.SetColumn(box, 1);
        Grid.SetColumn(tag, 2);
        Grid.SetColumn(remove, 3);
        panel.Children.Add(show);
        panel.Children.Add(box);
        panel.Children.Add(tag);
        panel.Children.Add(remove);
        ClientChecks.Children.Add(panel);
        _thumbRows.Add(row);
        return row;
    }

    /// <summary>Saves the character lines into the group. validate = true reports a bad name; otherwise it's skipped.</summary>
    private bool CommitThumbRows(bool validate)
    {
        var group = _shownThumbGroup;
        if (group is null) return true;

        var names = new List<string>();
        foreach (var row in _thumbRows)
        {
            string name = (row.Name.Text ?? "").Trim();
            if (name.Length == 0) continue;
            if (name.Length > 60 || name.StartsWith('['))
            {
                if (validate) return Fail(PageGroups_, "“" + name + "” isn't a valid character name.");
                continue;
            }
            if (names.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
            names.Add(name);

            if (row.Show.IsChecked != true) _work.GetOrAddCharacter(name).Hidden = true;
            else if (_work.TryGetCharacter(name) is { } known) known.Hidden = false;
        }

        group.Characters = names;
        group.ShowOthers = ShowUnlistedBox.IsChecked == true;
        return true;
    }

    private void AddThumb_Click(object sender, RoutedEventArgs e)
    {
        if (_thumbRows.Count >= MaxThumbRows) return;
        var row = AddThumbRow("");
        AddThumbBtn.IsEnabled = _thumbRows.Count < MaxThumbRows;
        row.Name.Focus();
    }

    private void RemoveThumbRow(ThumbRow row)
    {
        _thumbRows.Remove(row);
        ClientChecks.Children.Remove(row.Panel);
        CommitThumbRows(false);
        CommitCurrentQuietly();
        RebuildCharacterLists();
        SetStatus("Taken out of the group. Press Apply or Save to use it.", false);
    }

    private string ThumbSignature() => string.Join("|", _work.AllGroupCharacters());

    /// <summary>Leaving the Characters page: if the names changed, the other lists (skip, never minimise, characters, order) follow.</summary>
    private void RefreshAfterThumbEdit()
    {
        string before = ThumbSignature();
        CommitThumbRows(false);
        if (ThumbSignature() == before) return;
        CommitCurrentQuietly();
        RebuildCharacterLists();
    }

    private void ThumbGroup_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_groupLoading || _work is null || ThumbGroupBox.SelectedItem is not string name) return;
        var group = _work.FindThumbGroup(name);
        if (group is null || ReferenceEquals(group, _shownThumbGroup)) return;
        CommitThumbRows(false);
        _work.ActiveThumbnailGroup = group.Name;
        _shownThumbGroup = group;
        ShowUnlistedBox.IsChecked = group.ShowOthers;
        CommitCurrentQuietly();
        RebuildCharacterLists();
        SetStatus($"Thumbnail group “{group.Name}” is in use. Press Apply or Save to use it.", false);
    }

    private async void NewThumbGroup_Click(object sender, RoutedEventArgs e)
    {
        string? name = await AskGroupName("New thumbnail group", "", _work.ThumbnailGroups.Select(g => g.Name));
        if (name is null) return;
        CommitThumbRows(false);
        _work.ThumbnailGroups.Add(new ThumbnailGroup { Name = name });
        _work.ActiveThumbnailGroup = name;
        LoadThumbGroups();
        CommitCurrentQuietly();
        RebuildCharacterLists();
        SetStatus($"Group “{name}” created and in use. Add its characters, then press Apply or Save.", false);
    }

    private async void RenameThumbGroup_Click(object sender, RoutedEventArgs e)
    {
        var group = _shownThumbGroup;
        if (group is null) return;
        string? name = await AskGroupName("Rename thumbnail group", group.Name, _work.ThumbnailGroups.Select(g => g.Name), group.Name);
        if (name is null) return;
        CommitThumbRows(false);
        group.Name = name;
        _work.ActiveThumbnailGroup = name;
        LoadThumbGroups();
        CommitCurrentQuietly();
        RebuildCharacterLists();
    }

    private async void DeleteThumbGroup_Click(object sender, RoutedEventArgs e)
    {
        var group = _shownThumbGroup;
        if (group is null) return;
        if (_work.ThumbnailGroups.Count <= 1)
        {
            Warn("There has to be at least one group.");
            return;
        }
        if (await Dialogs.AskAsync(this, "Delete group", "Delete the thumbnail group \"" + group.Name + "\"? The characters' own settings are kept.", "Delete", "Cancel") != 0) return;
        _work.ThumbnailGroups.Remove(group);
        _work.ActiveThumbnailGroup = _work.ThumbnailGroups[0].Name;
        LoadThumbGroups();
        CommitCurrentQuietly();
        RebuildCharacterLists();
        SetStatus("Group deleted. Press Apply or Save to use it.", false);
    }

    // ---------- scanning for running clients ----------

    private bool AddToShownGroup(string name)
    {
        var group = _shownThumbGroup;
        if (group is null || name.Length == 0 || name.Length > 60 || name.StartsWith('[')) return false;
        if (group.Characters.Contains(name, StringComparer.OrdinalIgnoreCase)) return false;
        group.Characters.Add(name);
        return true;
    }

    private void Scan_Click(object sender, RoutedEventArgs e) => RunScan();

    private void RunScan()
    {
        CommitThumbRows(false);                       // keep what is typed in the lines
        var found = _manager.ScanCharacters();
        _running = new HashSet<string>(found, StringComparer.OrdinalIgnoreCase);

        ScanHost.Children.Clear();
        _scanBoxes.Clear();
        foreach (string name in found)
        {
            bool already = _shownThumbGroup?.Characters.Contains(name, StringComparer.OrdinalIgnoreCase) ?? false;
            var box = new CheckBox
            {
                Content = Ui.SelectableLabel(already ? name + "   (already in the group)" : name),
                IsChecked = !already,
                IsEnabled = !already,
                Margin = new Thickness(0, 0, 0, 8)
            };
            ScanHost.Children.Add(box);
            _scanBoxes.Add((name, box));
        }

        // refresh the "(logged in)" markers on the lists
        CommitCurrentQuietly();
        RebuildCharacterLists();
    }

    private void ScanSelectAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var (_, box) in _scanBoxes)
        {
            if (box.IsEnabled) box.IsChecked = true;
        }
    }

    private void AddScanned_Click(object sender, RoutedEventArgs e)
    {
        int added = 0;
        CommitThumbRows(false);
        foreach (var (name, box) in _scanBoxes)
        {
            if (box.IsEnabled && box.IsChecked == true && AddToShownGroup(name)) added++;
        }
        if (added == 0)
        {
            SetStatus(_scanBoxes.Count == 0 ? "Press Scan first." : "Nothing ticked to add.", false);
            return;
        }

        CommitCurrentQuietly();
        RebuildCharacterLists();
        RunScan();
        SetStatus($"Added {added} character(s) to the group. Press Apply or Save to use them.", false);
    }

    // ---------- characters page ----------

    private void SetCharacterFieldsEnabled(bool enabled)
    {
        LabelBox.IsEnabled = enabled;
        CharColourBox.IsEnabled = enabled;
        CharLabelSizeBox.IsEnabled = enabled;
        CharLabelOpacityBox.IsEnabled = enabled;
        CharWidthBox.IsEnabled = enabled;
        CharHeightBox.IsEnabled = enabled;
        CharHotkeyBox.IsEnabled = enabled;
        CharActionBox.IsEnabled = enabled;
        CharMinLeaveBox.IsEnabled = enabled;
    }

    /// <summary>Shows the label the way it will look: its text in its colour.</summary>
    private void UpdatePreview()
    {
        if (LabelPreview is null || LabelBox is null || CharColourBox is null || LabelColourBox is null || CharLabelSizeBox is null || CharLabelOpacityBox is null || LabelOpacitySlider is null || FontSizeBox is null) return;
        string text = (LabelBox.Text ?? "").Trim();
        if (text.Length == 0) text = _currentCharacter ?? "Character name";
        LabelPreview.Text = text;
        string hex = CharColourBox.Hex.Length > 0 ? CharColourBox.Hex : LabelColourBox.Hex;
        // the size and opacity this character will really get: its own value if it has one, otherwise the default
        int ownOpacity = int.TryParse((CharLabelOpacityBox.Text ?? "").Trim(), out int o) && o >= 10 && o <= 100 ? o : 0;
        int opacity = ownOpacity > 0 ? ownOpacity : (int)Math.Round(LabelOpacitySlider.Value);
        int ownSize = int.TryParse((CharLabelSizeBox.Text ?? "").Trim(), out int z) && z >= 6 && z <= 72 ? z : 0;
        int size = ownSize > 0 ? ownSize : (int.TryParse((FontSizeBox.Text ?? "").Trim(), out int d) && d >= 6 && d <= 72 ? d : 13);
        LabelPreview.FontSize = Math.Min(size, 40);                // the preview box stays a sensible size for very large text
        LabelPreview.Foreground = ColourField.TryParse(hex, out var colour)
            ? Ui.BrushWithOpacity(hex, opacity, Brushes.White)
            : Brushes.White;
    }

    private void LabelBox_TextChanged(object sender, TextChangedEventArgs e) => UpdatePreview();

    private void CharBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;

        // the Thumbnails page and the Hotkeys page each have a character picker; they always show the same character
        var box = sender as ComboBox ?? CharBox;
        var other = ReferenceEquals(box, CharBox) ? CharBox2 : CharBox;

        // keep what was typed for the previous character; if it's invalid, stay on it (and go to the page with the bad field)
        if (_currentCharacter is not null && !CommitCharacter())
        {
            _loading = true;
            box.SelectedItem = _currentCharacter;
            _loading = false;
            if (!_quiet) SelectPage(_charFailPage);
            return;
        }

        _currentCharacter = box.SelectedItem as string;
        _loading = true;
        other.SelectedItem = _currentCharacter;
        _loading = false;
        if (_currentCharacter is null) return;
        var c = _work.TryGetCharacter(_currentCharacter) ?? new CharacterSettings();
        LabelBox.Text = c.Label;
        CharColourBox.Hex = c.LabelColourHex;
        CharLabelSizeBox.Text = c.LabelSize.ToString();
        CharLabelOpacityBox.Text = c.LabelOpacityPercent.ToString();
        CharWidthBox.Text = c.Width.ToString();
        CharHeightBox.Text = c.Height.ToString();
        CharHotkeyBox.Text = c.Hotkey;
        int action = Array.IndexOf(ActionValues, c.ActivateAction);
        CharActionBox.SelectedIndex = action < 0 ? 0 : action;
        CharMinLeaveBox.IsChecked = c.MinimiseOnLeave;
        UpdatePreview();
    }

    /// <summary>Validates and stores the per-character fields into the working copy.</summary>
    private bool CommitCharacter()
    {
        if (_currentCharacter is null) return true;
        string who = _currentCharacter + ": ";
        _charFailPage = PageThumbs_;

        if (!int.TryParse(string.IsNullOrWhiteSpace(CharWidthBox.Text) ? "0" : (CharWidthBox.Text ?? "").Trim(), out int width) ||
            (width != 0 && (width < 80 || width > 1600)))
        {
            Warn(who + "width must be 0 (default) or 80 to 1600.");
            return false;
        }
        if (!int.TryParse(string.IsNullOrWhiteSpace(CharHeightBox.Text) ? "0" : (CharHeightBox.Text ?? "").Trim(), out int height) ||
            (height != 0 && (height < 45 || height > 1200)))
        {
            Warn(who + "height must be 0 (automatic) or 45 to 1200.");
            return false;
        }
        if (!int.TryParse(string.IsNullOrWhiteSpace(CharLabelSizeBox.Text) ? "0" : (CharLabelSizeBox.Text ?? "").Trim(), out int labelSize) ||
            (labelSize != 0 && (labelSize < 6 || labelSize > 72)))
        {
            Warn(who + "label size must be 0 (default) or 6 to 72.");
            return false;
        }
        if (!int.TryParse(string.IsNullOrWhiteSpace(CharLabelOpacityBox.Text) ? "0" : (CharLabelOpacityBox.Text ?? "").Trim(), out int labelOpacity) ||
            (labelOpacity != 0 && (labelOpacity < 10 || labelOpacity > 100)))
        {
            Warn(who + "label opacity must be 0 (default) or 10 to 100.");
            return false;
        }
        if (!CharColourBox.IsValid)
        {
            Warn(who + "that isn't a valid colour. Use the Pick button, or type something like #F97316, or clear it.");
            return false;
        }
        if (!CharHotkeyBox.IsValid)
        {
            _charFailPage = PageHotkeys_;
            Warn(who + "that hotkey isn't supported. Click the box and press the keys again.");
            return false;
        }

        var c = _work.GetOrAddCharacter(_currentCharacter);
        c.Width = width;
        c.Height = height;
        c.Label = (LabelBox.Text ?? "").Trim();
        c.LabelColourHex = CharColourBox.Hex;
        c.LabelSize = labelSize;
        c.LabelOpacityPercent = labelOpacity;
        c.Hotkey = (CharHotkeyBox.Text ?? "").Trim();
        c.ActivateAction = CharActionBox.SelectedIndex is >= 0 and < 3 ? ActionValues[CharActionBox.SelectedIndex] : "None";
        c.MinimiseOnLeave = CharMinLeaveBox.IsChecked == true;
        return true;
    }

    // ---------- messages ----------

    private void Warn(string message)
    {
        if (!_quiet) Dialogs.Info(this, message);
    }

    // ---------- profile bar ----------

    private void RefreshProfileBox()
    {
        _loading = true;
        ProfileBox.Items.Clear();
        foreach (string name in ProfileStore.List()) ProfileBox.Items.Add(name);
        ProfileBox.SelectedItem = ProfileBox.Items.Cast<string>()
            .FirstOrDefault(n => n.Equals(_shownProfile, StringComparison.OrdinalIgnoreCase));
        _loading = false;
        ProfileNote.IsVisible = !(_shownProfile.Equals(_activeProfile, StringComparison.OrdinalIgnoreCase));
    }

    private void StoreProfileHotkeyEdit()
    {
        string text = (ProfileHotkeyBox.Text ?? "").Trim();
        if (text.Length == 0) _profileHotkeys.Remove(_shownProfile);
        else _profileHotkeys[_shownProfile] = text;
    }

    /// <summary>Loads a profile into the controls without keeping anything from the one that was shown.</summary>
    private void ShowProfile(string name)
    {
        _shownProfile = name;
        if (!_edited.TryGetValue(name, out var settings))
        {
            settings = ProfileStore.Load(name);
            _edited[name] = settings;
        }
        _work = settings;
        LoadFrom();
        if (!_baseline.ContainsKey(name)) CaptureBaseline(name);
        RefreshProfileBox();
    }

    /// <summary>Checks and keeps the edits to the profile on screen, then shows another one.</summary>
    private bool SwitchShown(string name)
    {
        if (!TryApply()) return false;
        StoreProfileHotkeyEdit();
        _edited[_shownProfile] = _work;
        ShowProfile(name);
        return true;
    }

    /// <summary>The tray switched profile: show the same one here. Unsaved edits on screen are kept.</summary>
    public void FollowActiveProfile(string name)
    {
        bool before = _quiet;
        _quiet = true;
        try { TryApply(); }                      // an invalid field is simply not kept: the switch never waits on it
        finally { _quiet = before; }
        StoreProfileHotkeyEdit();
        _edited[_shownProfile] = _work;

        _activeProfile = name;
        ShowProfile(name);
        SetStatus($"Switched to profile “{name}” from the tray menu.", true);
    }

    private void ProfileBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ProfileBox.SelectedItem is not string name) return;
        if (name.Equals(_shownProfile, StringComparison.OrdinalIgnoreCase)) return;
        if (!SwitchShown(name)) RefreshProfileBox();   // invalid edits: stay on the current profile
    }

    private async Task<string?> AskProfileName(string title, string initial)
    {
        string? raw = await PromptWindow.AskAsync(this, title, "Profile name:", initial);
        if (raw is null) return null;
        string name = ProfileStore.CleanName(raw);
        if (name.Length == 0)
        {
            Warn("Please type a name.");
            return null;
        }
        if (ProfileStore.Exists(name))
        {
            Warn("There's already a profile called \"" + name + "\".");
            return null;
        }
        return name;
    }

    private async void NewProfile_Click(object sender, RoutedEventArgs e)
    {
        string? name = await AskProfileName("New profile", "");
        if (name is null) return;
        ProfileStore.Save(name, new AppSettings());
        if (!SwitchShown(name)) RefreshProfileBox();
    }

    private async void CopyProfile_Click(object sender, RoutedEventArgs e)
    {
        string? name = await AskProfileName("Copy profile", _shownProfile + " copy");
        if (name is null) return;
        if (!TryApply()) return;                        // copy what's on screen now, not what was last saved
        ProfileStore.Save(name, _work.Clone());
        if (!SwitchShown(name)) RefreshProfileBox();
    }

    private async void RenameProfile_Click(object sender, RoutedEventArgs e)
    {
        string old = _shownProfile;
        string? name = await AskProfileName("Rename profile", old);
        if (name is null) return;

        if (!ProfileStore.Rename(old, name))
        {
            Warn("Couldn't rename that profile.");
            return;
        }
        if (_edited.Remove(old, out var settings)) _edited[name] = settings;
        if (_baseline.Remove(old, out var baseline)) _baseline[name] = baseline;
        if (_profileHotkeys.Remove(old, out var hotkey)) _profileHotkeys[name] = hotkey;
        if (_activeProfile.Equals(old, StringComparison.OrdinalIgnoreCase)) _activeProfile = name;
        _shownProfile = name;
        _manager.NotifyProfileRenamed(old, name);
        RefreshProfileBox();
    }

    private async void DeleteProfile_Click(object sender, RoutedEventArgs e)
    {
        string name = _shownProfile;
        if (name.Equals(_activeProfile, StringComparison.OrdinalIgnoreCase))
        {
            Warn("You can't delete the active profile. Switch to another profile and save first.");
            return;
        }
        if (await Dialogs.AskAsync(this, "Delete profile", "Delete the profile \"" + name + "\"? This can't be undone.", "Delete", "Cancel") != 0) return;

        ProfileStore.Delete(name);
        _edited.Remove(name);
        _baseline.Remove(name);
        _profileHotkeys.Remove(name);
        ShowProfile(_activeProfile);
    }

    private async void ImportProfile_Click(object sender, RoutedEventArgs e)
    {
        var picked = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import a profile",
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("Profiles") { Patterns = new[] { "*.json", "*.ini" } } }
        });
        string? fileName = picked.Count > 0 ? picked[0].TryGetLocalPath() : null;
        if (fileName is null) return;
        if (!ProfileImportService.TryImport(fileName, out var imported, out string error) || imported is null)
        {
            Warn(error.Length > 0 ? error : "That profile format isn't supported.");
            return;
        }
        string summary = $"Found: {imported.Source} profile.\n\n" +
                         $"Characters: {imported.Characters}\n" +
                         $"Saved positions: {imported.Positions}\n" +
                         $"Groups: {imported.Groups}\n\n" +
                         "This makes a new profile. Nothing else changes.";
        if (await Dialogs.AskAsync(this, "Import profile", summary, "Import", "Cancel") != 0) return;
        string? name = await AskProfileName("Import profile", imported.SuggestedName);
        if (name is null) return;
        ProfileStore.Save(name, imported.Settings);
        if (!SwitchShown(name)) RefreshProfileBox();
        else SetStatus($"Imported as “{name}”. Press Save to use it.", true);
    }

    private async void ExportProfile_Click(object sender, RoutedEventArgs e)
    {
        if (!TryApply()) return;                        // export what's on screen now, not what was last saved
        var picked = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export a profile",
            SuggestedFileName = _shownProfile + ".json",
            DefaultExtension = "json",
            FileTypeChoices = new[] { new FilePickerFileType("Profile (json)") { Patterns = new[] { "*.json" } } }
        });
        string? fileName = picked?.TryGetLocalPath();
        if (fileName is null) return;
        try
        {
            ProfileStore.WriteTo(fileName, _work.Clone());
            // prove the file reads back before claiming success: the export must survive a round trip
            if (!ProfileImportService.TryImport(fileName, out var check, out string error) || check is null)
            {
                Warn("Exported, but it doesn't read back: " + (error.Length > 0 ? error : "unknown format"));
                return;
            }
            SetStatus($"Profile “{_shownProfile}” exported to {fileName}.", true);
        }
        catch (Exception ex) { Warn("Couldn't export the profile: " + ex.Message); }
    }

    // ---------- general page buttons ----------

    private void Recover_Click(object sender, RoutedEventArgs e)
    {
        int moved = _manager.RecoverOffscreen(false);
        SetStatus(moved == 0 ? "No thumbnails were off-screen." : $"Moved {moved} thumbnail(s) back on screen.", true);
    }

    private async void ResetPositions_Click(object sender, RoutedEventArgs e)
    {
        if (await Dialogs.AskAsync(this, "Reset positions", "Put every thumbnail back in a stack down the left edge of the screen? This is saved straight away.", "Reset", "Cancel") != 0) return;
        _manager.ResetPositions();
        foreach (var c in _work.Characters.Values)
        {
            c.Left = null;
            c.Top = null;
        }
        SetStatus("Thumbnail positions were reset.", true);
    }

    // ---------- thumbnail region ----------

    /// <summary>Set while the enable box is being filled from the profile, so its handlers don't run a region operation.</summary>
    private bool _loadingRegion;

    private async void SetRegion_Click(object sender, RoutedEventArgs e)
    {
        var rect = await new RegionSelectWindow().ShowDialog<PixelRect?>(this);
        if (rect is null) { SetStatus("Region selection cancelled.", false); return; }
        var region = new ScreenRegion { Left = rect.Value.X, Top = rect.Value.Y, Width = rect.Value.Width, Height = rect.Value.Height };

        int count = _manager.ThumbnailCount;
        if (count == 0)
        {
            // no thumbnails to lay out yet: just remember the region (and the editor's copy of it)
            _manager.SetRegion(region);
            MirrorRegion(PreviewManager.RegionOutcome.NoKeys);
            RefreshRegionNote();
            SetStatus($"Region set to {region.Width}x{region.Height} px.", true);
            return;
        }

        // ask how many across, previewing the grid as ghost cells over the region while you decide
        int initial = _work.ThumbRegionColumns > 0 ? _work.ThumbRegionColumns : ThumbGrid.SuggestColumns(region, count);
        int? columns = await RegionPromptWindow.AskAsync(this, region, count, initial);
        if (columns is null) { SetStatus("Region selection cancelled.", false); return; }

        var outcome = _manager.ApplyRegion(region, columns.Value, captureSnapshot: true);
        MirrorRegion(outcome.ChangedKeys);
        RefreshRegionNote();
        SetStatus(outcome.Message, outcome.Ok);
    }

    private void ArrangeRegion_Click(object sender, RoutedEventArgs e)
    {
        var outcome = _manager.ArrangeInRegion();
        MirrorRegion(outcome.ChangedKeys);
        RefreshRegionNote();
        SetStatus(outcome.Message, outcome.Ok);
    }

    private void ClearRegion_Click(object sender, RoutedEventArgs e)
    {
        _manager.SetRegion(null);
        SavedStraightAway(() =>
        {
            _work.ThumbRegion = null;
            _work.ThumbRegionColumns = 0;
            _work.ThumbRegionSnapshot = null;
        });
        RefreshRegionNote();
        SetStatus("Region cleared.", true);
    }

    /// <summary>The region switch at the top of the section: off puts every thumbnail back where it sat
    /// before the grid, on lays them out in the remembered region again.</summary>
    private void RegionEnabled_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingRegion) return;
        var outcome = _manager.SetRegionEnabled(RegionEnabledBox.IsChecked == true);
        MirrorRegion(outcome.ChangedKeys);
        RefreshRegionNote();
        SetStatus(outcome.Message, outcome.Ok);
    }

    /// <summary>The region work is saved straight away by the manager; copy what it touched (the region
    /// fields and the thumbnails' new boxes) into the editor's copy so a later Apply/Save can't put the
    /// old positions back. Kept invisible to the window's clean/dirty state.</summary>
    private void MirrorRegion(IReadOnlyList<string> changedKeys)
    {
        SavedStraightAway(() =>
        {
            _work.ThumbRegion = _manager.Settings.ThumbRegion;
            _work.ThumbRegionColumns = _manager.Settings.ThumbRegionColumns;
            _work.ThumbRegionEnabled = _manager.Settings.ThumbRegionEnabled;
            _work.ThumbRegionSnapshot = _manager.Settings.ThumbRegionSnapshot;
            if (_manager.Settings.SameSizeForAll)                  // the arrange writes the shared size too
            {
                _work.PreviewWidth = _manager.Settings.PreviewWidth;
                _work.PreviewHeight = _manager.Settings.PreviewHeight;
            }
            foreach (string key in changedKeys)
            {
                var src = _manager.Settings.TryGetCharacter(key);
                if (src is null) continue;
                var c = _work.GetOrAddCharacter(key);
                c.Left = src.Left;
                c.Top = src.Top;
                c.Width = src.Width;
                c.Height = src.Height;
            }
        });
    }

    private void RefreshRegionNote()
    {
        var region = _work.ThumbRegion;
        if (region is null)
        {
            RegionNote.Text = "No region set. Press Set thumbnail region and drag out the area thumbnails should fill.";
        }
        else
        {
            string grid = _work.ThumbRegionColumns > 0 ? $"{_work.ThumbRegionColumns} across" : "no grid yet";
            RegionNote.Text = $"Region: {region.Left},{region.Top} - {region.Width}x{region.Height} px ({grid}). " +
                (_work.ThumbRegionEnabled
                    ? "Arrange in region packs the thumbnails into a grid inside it, in client order."
                    : "Turned off: the thumbnails are back where they were before the region.");
        }
        ArrangeRegionBtn.IsEnabled = region is not null && _work.ThumbRegionEnabled;
        ClearRegionBtn.IsEnabled = region is not null;
        _loadingRegion = true;
        try { RegionEnabledBox.IsChecked = _work.ThumbRegionEnabled; }
        finally { _loadingRegion = false; }
    }

    // ---------- EVE UI page: account sort, copy, remove a departed character's file ----------

    private void RefreshEveUi()
    {
        // the manager keeps seeing clients while this window is open: pull its live account sort and remembered
        // names in, or a character logged in after the page was opened never reaches this page
        _state.EveAccountMap = _manager.State.EveAccountMap;
        _state.ClientLabels = _manager.State.ClientLabels;
        foreach (var pair in _state.EveCharacterNames)        // names this PC already knows come up instantly,
            if (!_eveNames.ContainsKey(pair.Key)) _eveNames[pair.Key] = pair.Value;   // no ESI needed
        _eveFolders = EveSettingsService.FindProfileFolders();
        EveFolderBox.ItemsSource = _eveFolders.Select(f => $"{f.Name}  (last used {f.LastWrite:yyyy-MM-dd HH:mm})").ToList();
        if (_eveFolders.Count == 0)
        {
            _eveFiles = Array.Empty<EveSettingsService.CharFile>();
            _eveAccounts = Array.Empty<EveSettingsService.UserFile>();
            EveAccountCols.Children.Clear();
            EveUnsortedChips.Children.Clear();
            _eveAssign.Clear();
            _eveOrder.Clear();
            _eveSortChips.Clear();
            _eveSortZones.Clear();
            ResetEveSelection();
            EveSortNote.Text = "";
            EveSortWarn.IsVisible = false;
            EveSortStatus.Text = "";
            EveStatusText.Text = "EVE's settings folder wasn't found - has EVE run on this PC?";
            UpdateEveToolbar();
        }
        else if (EveFolderBox.SelectedIndex < 0) EveFolderBox.SelectedIndex = 0;   // fires EveFolder_Changed
        else LoadEveFolder();
        RefreshEveBackups();
    }

    private void EveFolder_Changed(object? sender, SelectionChangedEventArgs e) => LoadEveFolder();

    private void LoadEveFolder()
    {
        int index = EveFolderBox.SelectedIndex;
        if (index < 0 || index >= _eveFolders.Count) return;
        var folder = _eveFolders[index];
        _eveFiles = EveSettingsService.ListCharacters(folder);
        _eveAccounts = EveSettingsService.ListAccounts(folder);
        EveStatusText.Text = _eveFiles.Count == 0 ? "No character settings in this folder." : "";
        EveSortStatus.Text = "";
        ResetEveSelection();                            // a new folder starts a fresh selection and copy flow
        BuildEveSort();
        _ = ResolveEveIdsAsync();                           // remembered account labels -> ids, for the pre-fill
        _ = ResolveEveNamesAsync(_eveFiles.Select(f => f.CharacterId).ToList());   // ids the store doesn't know yet
    }

    /// <summary>One character as a drop-down line: its name once known, always its last use. The id only shows
    /// when the name genuinely isn't known yet (ESI unreachable for a character never seen before).</summary>
    private string EveSourceItem(EveSettingsService.CharFile f)
    {
        string name = EveNameOf(f.CharacterId);
        return name.Length > 0
            ? $"{name}   (last used {f.LastWrite:yyyy-MM-dd HH:mm})"
            : $"{f.CharacterId}   (last used {f.LastWrite:yyyy-MM-dd HH:mm})";
    }

    private string EveNameOf(long id) => _eveNames.TryGetValue(id, out var name) ? name : "";

    /// <summary>How to say a character in a sentence: the name when it's known, the id when it isn't.</summary>
    private string EveWho(long id)
    {
        string name = EveNameOf(id);
        return name.Length > 0 ? name : $"character {id}";
    }

    private string EveSortLabel(long id)
    {
        string name = EveNameOf(id);
        return name.Length > 0 ? name : id.ToString();
    }

    /// <summary>A remembered character name -> its id: first what the target list resolved, then anything this PC
    /// has stored. 0 when neither knows it.</summary>
    private long EveIdOfName(string name)
    {
        if (_eveIds.TryGetValue(name, out long id) && id > 0) return id;
        foreach (var pair in _eveNames)
            if (string.Equals(pair.Value, name, StringComparison.OrdinalIgnoreCase)) return pair.Key;
        return 0;
    }

    /// <summary>Builds the account sort board: the saved sort seeds which account each character here belongs to
    /// (and the order of the chips inside each account), then the columns and chips are drawn from that. Runs on
    /// every folder change and Refresh.</summary>
    private void BuildEveSort()
    {
        _eveAssign.Clear();
        _eveOrder.Clear();
        if (_eveFiles.Count == 0)
        {
            EveAccountCols.Children.Clear();
            EveUnsortedChips.Children.Clear();
            _eveSortChips.Clear();
            _eveSortZones.Clear();
            EveSortNote.Text = "No character settings in this folder.";
            UpdateEveToolbar();
            return;
        }
        var inFolder = _eveFiles.Select(f => f.CharacterId).ToHashSet();
        foreach (var pair in _state.EveAccountMap)            // only this folder's characters land on this board;
            foreach (long id in pair.Value)                   // the rest of the saved map is carried through untouched
                if (inFolder.Contains(id))
                {
                    _eveAssign[id] = pair.Key;
                    if (!_eveOrder.TryGetValue(pair.Key, out var order)) _eveOrder[pair.Key] = order = new List<long>();
                    if (!order.Contains(id)) order.Add(id);   // the saved list order is the order the chips are drawn in
                }
        BuildEveBoard();
        RefreshEveSortNote();
        ApplyEveSortPrefill();                             // only does anything once the character ids are known
    }

    /// <summary>Account column width: sized so as many columns as fit across the board are drawn (never narrower
    /// than a chip needs to keep its name), recomputed whenever the board is resized.</summary>
    private double EveAccountColWidth()
    {
        double available = EveAccountCols.Bounds.Width;
        if (available <= 0) return 250;                // not laid out yet: the resize handler redraws once it is
        int cols = Math.Max(1, (int)(available / 248));    // ~240 per column plus the 8px gap between them
        return Math.Floor((available - 8 * cols) / cols);
    }

    /// <summary>The board's width changed: redraw the account columns at the width that fits now. Only a width
    /// change counts - redrawing changes the panel's height, and that must not feed back into a redraw.</summary>
    private void EveBoardResized()
    {
        double width = EveAccountColWidth();
        if (Math.Abs(width - _eveColWidthSeen) < 1) return;
        if (_eveFiles.Count > 0) BuildEveBoard();
        else _eveColWidthSeen = width;
    }

    /// <summary>Draws the board: the unsorted pool on the left, then one column per core_user file in this
    /// folder (in number order), then any account a character here is already sorted under whose file lives in
    /// another profile folder. One chip per character settings file - the pool in its filter/sort view, the
    /// account columns in their saved order. Rebuilt after every drop and whenever names arrive, so a chip is
    /// always in the column its model says it is; the ring/highlight/selected-account visuals are re-applied
    /// from state at the end.</summary>
    private void BuildEveBoard()
    {
        var poolOffset = EvePoolScroll.Offset;
        var accountOffset = EveAccountScroll.Offset;
        EveUnsortedChips.Children.Clear();
        EveAccountCols.Children.Clear();
        _eveSortZones.Clear();
        _eveSortChips.Clear();
        if (_eveFiles.Count == 0)
        {
            EvePoolHint.IsVisible = false;
            EveRestoreScrollOffsets(poolOffset, accountOffset);
            return;
        }
        _eveColWidthSeen = EveAccountColWidth();
        double colWidth = _eveColWidthSeen;

        var inFolder = _eveAccounts.Select(a => a.AccountId).ToHashSet();
        var colIds = new List<long>();
        colIds.AddRange(_eveAccounts.Select(a => a.AccountId).OrderBy(id => id));
        colIds.AddRange(_eveAssign.Values.Where(id => id != 0 && !inFolder.Contains(id)).Distinct().OrderBy(id => id));
        foreach (long id in colIds) EveMakeColumn(id, colWidth);

        // the pool: this folder's unsorted characters, in the view's sort order, minus what the filter hides
        var pool = _eveFiles
            .Where(f => !_eveAssign.TryGetValue(f.CharacterId, out long account) || account == 0)
            .ToList();
        pool = _eveUnsortedAsc
            ? pool.OrderBy(f => EveSortLabel(f.CharacterId), StringComparer.OrdinalIgnoreCase).ToList()
            : pool.OrderByDescending(f => EveSortLabel(f.CharacterId), StringComparer.OrdinalIgnoreCase).ToList();
        int shownPool = 0;
        foreach (var file in pool)
        {
            if (_eveUnsortedFilter.Length > 0 &&
                !EveSortLabel(file.CharacterId).Contains(_eveUnsortedFilter, StringComparison.OrdinalIgnoreCase)) continue;
            var (chip, label) = EveMakeChip(file.CharacterId, colWidth);
            EveUnsortedChips.Children.Add(chip);
            _eveSortChips.Add((file.CharacterId, label, chip));
            shownPool++;
        }
        EvePoolHint.IsVisible = pool.Count == 0 || shownPool == 0;
        EvePoolHint.Text = pool.Count == 0
            ? "drag a character here to take it off an account"
            : "no character matches the filter";

        // the account columns: their saved order first, then anything the model knows that the order doesn't
        var byCol = _eveSortZones.ToDictionary(z => z.AccountId);
        foreach (long id in colIds)
        {
            var zone = byCol[id];
            var placed = new HashSet<long>();
            if (_eveOrder.TryGetValue(id, out var order))
                foreach (long cid in order)
                    if (_eveAssign.TryGetValue(cid, out long a) && a == id && placed.Add(cid))
                        EveAddChipTo(zone, cid, colWidth);
            foreach (var file in _eveFiles
                .Where(f => _eveAssign.TryGetValue(f.CharacterId, out long a) && a == id && !placed.Contains(f.CharacterId))
                .OrderBy(f => EveSortLabel(f.CharacterId), StringComparer.OrdinalIgnoreCase))
                EveAddChipTo(zone, file.CharacterId, colWidth);
        }
        foreach (var zone in _eveSortZones) zone.Hint.IsVisible = zone.Chips.Children.Count == 0;

        ApplyEveSelectionVisuals();
        UpdateEveToolbar();
        EveRestoreScrollOffsets(poolOffset, accountOffset);
    }

    /// <summary>Put both chip lists back where they were scrolled after a board rebuild. The new columns
    /// are measured after the rebuild returns, so the offsets are applied on the next layout pass (a stale
    /// request is harmless: the newest rebuild posts last and the offsets are clamped to the new extent).</summary>
    private void EveRestoreScrollOffsets(Vector poolOffset, Vector accountOffset)
    {
        Dispatcher.UIThread.Post(() =>
        {
            EvePoolScroll.Offset = EveClampScrollOffset(EvePoolScroll, poolOffset);
            EveAccountScroll.Offset = EveClampScrollOffset(EveAccountScroll, accountOffset);
        }, DispatcherPriority.Loaded);
    }

    private static Vector EveClampScrollOffset(ScrollViewer scroll, Vector offset)
    {
        double max = Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height);
        return new Vector(offset.X, Math.Clamp(offset.Y, 0, max));
    }

    /// <summary>One chip added to one account column, tracked for name updates and selection visuals.</summary>
    private void EveAddChipTo(EveSortZone zone, long charId, double width)
    {
        var (chip, label) = EveMakeChip(charId, width);
        zone.Chips.Children.Add(chip);
        _eveSortChips.Add((charId, label, chip));
    }

    /// <summary>One column of the board: its clickable account heading (click = select that account for Remove
    /// account), the single list of chips it holds and the empty-state hint. The column is added to the board
    /// as it is made; drop hit-testing is done against its border while a chip is dragged.</summary>
    private EveSortZone EveMakeColumn(long accountId, double width)
    {
        string header = _eveAccounts.Any(a => a.AccountId == accountId) ? $"account {accountId}"
            : $"account {accountId}  (not in this folder)";
        var hint = new TextBlock
        {
            Text = "drop characters here",
            Foreground = IronTheme.Muted,
            IsVisible = false,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 2)
        };
        var chips = new StackPanel();
        var head = new TextBlock
        {
            Text = header,
            Foreground = IronTheme.Muted,
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 6),
            Cursor = new Cursor(StandardCursorType.Hand)
        };
        head.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(head).Properties.IsLeftButtonPressed) return;
            EveSelectAccount(accountId);
            e.Handled = true;
        };
        var stack = new StackPanel();
        stack.Children.Add(head);
        stack.Children.Add(chips);
        stack.Children.Add(hint);
        var body = new Border
        {
            Child = stack,
            Background = IronTheme.Input,
            BorderBrush = IronTheme.Line,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 8, 10, 8),
            Width = width,                              // fixed so the columns wrap into as many as fit
            Margin = new Thickness(0, 0, 8, 8)
        };
        EveAccountCols.Children.Add(body);
        var zone = new EveSortZone { AccountId = accountId, Body = body, Chips = chips, Hint = hint, Header = head };
        _eveSortZones.Add(zone);
        return zone;
    }

    /// <summary>One draggable character on the board: its name (the id only as the tooltip, or as the text when
    /// no name is known yet), starting a drag once the pointer has moved far enough to be one - and a click
    /// (a press that never moved) selects it, or toggles it as a copy target while Copy To is pending.</summary>
    private (Border Chip, TextBlock Label) EveMakeChip(long charId, double width)
    {
        string shown = EveSortLabel(charId);
        var label = new TextBlock
        {
            Text = shown,
            Foreground = IronTheme.Text,
            VerticalAlignment = VerticalAlignment.Center,
            MaxWidth = Math.Max(80, width - 40),      // a long name trims instead of bursting the column
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        // the id lives here, out of the text; the full name rides along so a trimmed chip can still be read
        ToolTip.SetTip(label, shown == charId.ToString() ? $"character id {charId}" : $"{shown}  ·  character id {charId}");
        var chip = new Border
        {
            Child = label,
            Background = IronTheme.Panel,
            BorderBrush = IronTheme.Line,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(9, 3, 9, 3),
            Margin = new Thickness(0, 0, 6, 6),
            Cursor = new Cursor(StandardCursorType.Hand)
        };
        chip.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(chip).Properties.IsLeftButtonPressed)
            {
                _dragFrom = e.GetPosition(chip);
                _dragMoved = false;
            }
        };
        chip.PointerMoved += (_, e) =>
        {
            if (_eveDragging)
            {
                if (ReferenceEquals(_eveDragChip, chip))
                {
                    EveUpdateDrag(e.GetPosition(EveBoard));
                    e.Handled = true;
                }
                return;
            }
            if (!e.GetCurrentPoint(chip).Properties.IsLeftButtonPressed) return;
            var delta = e.GetPosition(chip) - _dragFrom;
            if (Math.Abs(delta.X) < 4 && Math.Abs(delta.Y) < 4) return;   // a click, not a drag
            _dragMoved = true;
            _eveDragging = true;
            _eveDragCharId = charId;
            _eveDragChip = chip;
            _eveDragPointer = e.Pointer;
            _eveDragScrollWatch.Restart();
            EveUpdateDrag(e.GetPosition(EveBoard));
            if (!_eveDragScrollTimer.IsEnabled) _eveDragScrollTimer.Start();
            e.Pointer.Capture(chip);
            e.Handled = true;
        };
        chip.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton != MouseButton.Left) return;
            if (_eveDragging && ReferenceEquals(_eveDragChip, chip))
            {
                EveCompleteDrag(e.GetPosition(EveBoard));
                e.Handled = true;
                return;
            }
            if (_dragMoved || _eveDragging) return;
            EveChipClicked(charId);
        };
        chip.PointerCaptureLost += (_, _) =>
        {
            if (_eveDragging && ReferenceEquals(_eveDragChip, chip)) EveStopDrag();
        };
        EveApplyChipVisual(chip, charId);
        return (chip, label);
    }

    /// <summary>What a chip looks like right now: an orange ring for a selected character, an orange wash for a
    /// copy target, plain otherwise.</summary>
    private void EveApplyChipVisual(Border chip, long charId)
    {
        if (_eveRings.Contains(charId))
        {
            chip.BorderBrush = IronTheme.Accent;
            chip.BorderThickness = new Thickness(2);
            chip.Background = IronTheme.Panel;
        }
        else if (_eveHighlights.Contains(charId))
        {
            chip.BorderBrush = IronTheme.Accent;
            chip.BorderThickness = new Thickness(1);
            chip.Background = EveHighlightBrush;
        }
        else
        {
            chip.BorderBrush = IronTheme.Line;
            chip.BorderThickness = new Thickness(1);
            chip.Background = IronTheme.Panel;
        }
    }

    /// <summary>Re-applies the ring/highlight wash and the selected account's border after a rebuild, so the
    /// selection survives every redraw of the board.</summary>
    private void ApplyEveSelectionVisuals()
    {
        foreach (var (charId, _, chip) in _eveSortChips) EveApplyChipVisual(chip, charId);
        foreach (var zone in _eveSortZones) ApplyEveColumnVisual(zone);
    }

    /// <summary>One column's border and heading: accent while its account is selected, plain otherwise. The
    /// drag-over highlight borrows the same border and always falls back through here.</summary>
    private void ApplyEveColumnVisual(EveSortZone zone)
    {
        bool selected = zone.AccountId != 0 && zone.AccountId == _eveSelectedAccount;
        zone.Body.BorderBrush = selected ? IronTheme.Accent : IronTheme.Line;
        zone.Body.BorderThickness = selected ? new Thickness(2) : new Thickness(1);
        zone.Header.Foreground = selected ? IronTheme.Accent : IronTheme.Muted;
    }

    /// <summary>Lights the column or pool box under the drag pointer and remembers the pointer position
    /// for the wheel and edge auto-scroll handlers.</summary>
    private void EveUpdateDrag(Point boardPoint)
    {
        _eveDragBoardPoint = boardPoint;
        var target = EveDropTargetAt(boardPoint);
        Border? body = target is { } hit ? hit.Body : null;
        if (ReferenceEquals(body, _eveDragTargetBody)) return;
        if (_eveDragTargetBody is { } previous) EveResetColumnBorder(previous);
        _eveDragTargetBody = body;
        if (body is not null) body.BorderBrush = IronTheme.Accent;
    }

    /// <summary>Ends a drag and, if the pointer is over a column or the pool, moves the character there -
    /// at the position it was dropped at, so a chip can be reordered inside its own column too - and saves
    /// straight away. The board rebuild is posted so the release event finishes on the old tree first.</summary>
    private void EveCompleteDrag(Point boardPoint)
    {
        long charId = _eveDragCharId;
        var target = EveDropTargetAt(boardPoint);
        if (target is not { } hit)
        {
            EveStopDrag();
            return;
        }
        var at = EveBoard.TranslatePoint(boardPoint, hit.Chips) ?? new Point();
        int index = EveInsertIndex(hit.Chips, at, charId);
        EveStopDrag();
        Dispatcher.UIThread.Post(() => EveMoveChar(charId, hit.AccountId, index));
    }

    /// <summary>Ends a drag without dropping: stops auto-scroll, unlights the target and releases pointer
    /// capture. Safe to call when no drag is in progress.</summary>
    private void EveStopDrag()
    {
        _eveDragScrollTimer.Stop();
        _eveDragScrollWatch.Reset();
        if (_eveDragTargetBody is { } body)
        {
            _eveDragTargetBody = null;
            EveResetColumnBorder(body);
        }
        var pointer = _eveDragPointer;
        _eveDragPointer = null;
        _eveDragging = false;
        _dragMoved = false;
        _eveDragChip = null;
        _eveDragCharId = 0;
        pointer?.Capture(null);
    }

    /// <summary>The column or pool box under a point in board coordinates, with the account and chip panel
    /// a drop into it would use.</summary>
    private (Border Body, long AccountId, Panel Chips)? EveDropTargetAt(Point boardPoint)
    {
        if (EveVisualContains(EveUnsortedBox, boardPoint))
            return (EveUnsortedBox, 0L, EveUnsortedChips);
        if (!EveVisualContains(EveAccountScroll, boardPoint)) return null;
        foreach (var zone in _eveSortZones)
            if (EveVisualContains(zone.Body, boardPoint))
                return (zone.Body, zone.AccountId, zone.Chips);
        return null;
    }

    private bool EveVisualContains(Visual visual, Point boardPoint)
    {
        if (visual.TranslatePoint(new Point(0, 0), EveBoard) is not { } topLeft) return false;
        return new Rect(topLeft, visual.Bounds.Size).Contains(boardPoint);
    }

    private ScrollViewer? EveScrollUnderPoint(Point boardPoint)
    {
        if (EveVisualContains(EvePoolScroll, boardPoint)) return EvePoolScroll;
        if (EveVisualContains(EveAccountScroll, boardPoint)) return EveAccountScroll;
        return null;
    }

    /// <summary>While a chip is dragged, the mouse wheel scrolls whichever chip list is under the pointer
    /// instead of the settings page.</summary>
    private void EveBoardWheel(object? sender, PointerWheelEventArgs e)
    {
        if (!_eveDragging) return;
        _eveDragBoardPoint = e.GetPosition(EveBoard);
        var scroll = EveScrollUnderPoint(_eveDragBoardPoint);
        if (scroll is null) return;
        EveScrollBy(scroll, -e.Delta.Y * 48);
        EveUpdateDrag(_eveDragBoardPoint);
        e.Handled = true;
    }

    /// <summary>Auto-scrolls a chip list while the drag pointer rests near its top or bottom edge; the speed
    /// rises as the pointer gets closer to the edge.</summary>
    private void EveDragScrollTick(object? sender, EventArgs e)
    {
        if (!_eveDragging)
        {
            _eveDragScrollTimer.Stop();
            return;
        }
        double dt = Math.Clamp(_eveDragScrollWatch.Elapsed.TotalSeconds, 0, 0.1);
        _eveDragScrollWatch.Restart();
        if (dt <= 0) return;
        var scroll = EveScrollUnderPoint(_eveDragBoardPoint);
        if (scroll is null || scroll.TranslatePoint(new Point(0, 0), EveBoard) is not { } topLeft) return;
        double y = _eveDragBoardPoint.Y - topLeft.Y;
        double height = scroll.Bounds.Height;
        double distanceTop = y;
        double distanceBottom = height - y;
        double distance = Math.Min(distanceTop, distanceBottom);
        if (distance >= EveDragEdgeZone) return;
        double speed = EveDragMinScrollSpeed + (EveDragMaxScrollSpeed - EveDragMinScrollSpeed)
            * (1 - Math.Clamp(distance / EveDragEdgeZone, 0, 1));
        if (EveScrollBy(scroll, (distanceTop <= distanceBottom ? -speed : speed) * dt))
            EveUpdateDrag(_eveDragBoardPoint);
    }

    private static bool EveScrollBy(ScrollViewer scroll, double delta)
    {
        double max = Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height);
        if (max <= 0) return false;
        double next = Math.Clamp(scroll.Offset.Y + delta, 0, max);
        if (Math.Abs(next - scroll.Offset.Y) < 0.01) return false;
        scroll.Offset = new Vector(scroll.Offset.X, next);
        return true;
    }

    /// <summary>Puts a column's border back to what it should be when nothing is dragging over it: accent when
    /// its account is selected, plain otherwise.</summary>
    private void EveResetColumnBorder(Border body)
    {
        var zone = _eveSortZones.Find(z => z.Body == body);
        if (zone != null) ApplyEveColumnVisual(zone);
        else body.BorderBrush = IronTheme.Line;             // the pool has no zone record
    }

    /// <summary>Where in a chip list a drop lands: the position of the first chip whose middle is below the
    /// pointer. The dragged chip's own current position is compensated for, so dropping a chip back where it
    /// already was - or just past itself - leaves it where it was.</summary>
    private int EveInsertIndex(Panel chips, Point at, long charId)
    {
        int index = 0;
        foreach (var child in chips.Children)
        {
            if (child.Bounds.Height <= 0) continue;
            if (at.Y < child.Bounds.Y + child.Bounds.Height / 2) break;
            index++;
        }
        foreach (var (id, _, chip) in _eveSortChips)
        {
            if (id != charId) continue;
            int current = chips.Children.IndexOf(chip);
            if (current >= 0 && index > current) index--;
            break;
        }
        return index;
    }

    /// <summary>Moves a character to another account on the board (0 = back into the unsorted pool), keeps it
    /// at the position it was dropped at inside the column, and writes the sort to disk immediately - the drop
    /// is the save, there is no Save button to remember. An over-3 account is saved too: the warning above
    /// stays up until the board is fixed by hand.</summary>
    private void EveMoveChar(long charId, long accountId, int index = -1)
    {
        foreach (var list in _eveOrder.Values) list.Remove(charId);
        if (accountId == 0) _eveAssign.Remove(charId);
        else
        {
            _eveAssign[charId] = accountId;
            if (!_eveOrder.TryGetValue(accountId, out var list)) _eveOrder[accountId] = list = new List<long>();
            if (index < 0 || index > list.Count) list.Add(charId);
            else list.Insert(index, charId);
        }
        var map = SaveEveSort();
        BuildEveBoard();
        RefreshEveSortNote();
        EveSortStatus.Text = $"Saved: {map.Values.Sum(v => v.Count)} character(s) sorted across {map.Count} account(s).";
        Log.Debug("EVEUI", $"account sort: {charId} -> {(accountId == 0 ? "not sorted yet" : "account " + accountId)}");
    }

    /// <summary>The sort as it stands: the saved map with this folder's board applied over it - what gets written
    /// to disk, and what the over-3 warning counts (characters sorted in other profile folders count against
    /// their account too). Inside an account the order is the visual order on the board.</summary>
    private Dictionary<long, List<long>> EveSortMap()
    {
        var shown = _eveAssign.Keys.ToHashSet();
        var map = _state.EveAccountMap.ToDictionary(p => p.Key, p => p.Value.Where(id => !shown.Contains(id)).ToList());
        foreach (var (accountId, order) in _eveOrder)
        {
            if (accountId == 0) continue;
            if (!map.TryGetValue(accountId, out var list)) map[accountId] = list = new List<long>();
            foreach (long id in order)
                if (_eveAssign.TryGetValue(id, out long a) && a == accountId && !list.Contains(id)) list.Add(id);
        }
        foreach (var (charId, accountId) in _eveAssign)
        {
            if (accountId == 0) continue;                   // in the pool: sorted under no account
            if (!map.TryGetValue(accountId, out var list)) map[accountId] = list = new List<long>();
            if (!list.Contains(charId)) list.Add(charId);    // defensive: an assignment the visual order doesn't know
        }
        foreach (long empty in map.Where(p => p.Value.Count == 0).Select(p => p.Key).ToList()) map.Remove(empty);
        return map;
    }

    /// <summary>Writes the sort to disk and returns the map that was written: the saved map with this folder's
    /// board over it, so an assignment made in another profile folder survives. Every drop and every pre-fill
    /// goes through here - this page has no Save button.</summary>
    private Dictionary<long, List<long>> SaveEveSort()
    {
        var map = EveSortMap();
        _state.EveAccountMap = map;
        _manager.SaveEveAccountMap(map);
        Log.Debug("EVEUI", $"account sort saved: {map.Count} account(s), {map.Values.Sum(v => v.Count)} character(s)");
        return map;
    }

    /// <summary>How many characters here still have no account, and what that blocks. An EVE account holds at
    /// most 3 characters, so an account with more than 3 cannot be right: the page says so in orange until it's
    /// fixed by dragging - the app can't guess which chip is the wrong one.</summary>
    private void RefreshEveSortNote()
    {
        var over = EveSortMap().Where(p => p.Value.Count > 3).OrderBy(p => p.Key).ToList();
        EveSortWarn.IsVisible = over.Count > 0;
        EveSortWarn.Foreground = IronTheme.Warn;
        EveSortWarn.Text = over.Count == 0 ? ""
            : "Warning: " + string.Join(", ", over.Select(p => $"account {p.Key} has {p.Value.Count} characters sorted under it"))
              + " - an account holds at most 3 characters, so this cannot be right. Drag a character back to Not sorted until it is.";
        int unsorted = _eveFiles.Count(f => !_eveAssign.TryGetValue(f.CharacterId, out long account) || account == 0);
        EveSortNote.Text = _eveFiles.Count == 0 ? ""
            : unsorted == 0 ? $"All {_eveFiles.Count} character(s) here are sorted to an account."
            : $"{unsorted} of {_eveFiles.Count} character(s) here are not sorted yet - account settings can't be copied to or from them.";
    }

    /// <summary>First-time seeding of the sort. An account's last-shown character is provable without a client
    /// running: the salted account code recomputed from the core_user file name matches a remembered ClientLabels
    /// entry, and that name resolves to a character in this folder - so that chip arrives in the right zone and
    /// the result is saved with everything else (there is no Save button). Anything already on the board is left
    /// alone, an account that already holds 3 is never suggested a 4th, and a character the chain can't prove
    /// (new account, stale label) stays in the pool until it's dragged by hand.</summary>
    private void ApplyEveSortPrefill()
    {
        if (!_eveIdsDone || _eveFiles.Count == 0) return;
        var map = _state.EveAccountMap;
        var claimed = map.Values.SelectMany(v => v).ToHashSet();
        var perAccount = map.ToDictionary(p => p.Key, p => p.Value.Count);   // an account holds at most 3
        bool changed = false;
        foreach (var file in _eveFiles)
        {
            long charId = file.CharacterId;
            if (_eveAssign.TryGetValue(charId, out long sorted) && sorted != 0) continue;
            if (claimed.Contains(charId)) continue;
            foreach (var account in _eveAccounts)
            {
                if (perAccount.GetValueOrDefault(account.AccountId) >= 3) continue;   // never suggest a 4th
                string key = "acct:" + EveSettingsService.AccountSignature(account.AccountId);
                if (!_state.ClientLabels.TryGetValue(key, out var name) || string.IsNullOrEmpty(name)) continue;
                if (EveIdOfName(name) != charId) continue;      // from the target list or the local name store
                _eveAssign[charId] = account.AccountId;
                if (!_eveOrder.TryGetValue(account.AccountId, out var order)) _eveOrder[account.AccountId] = order = new List<long>();
                if (!order.Contains(charId)) order.Add(charId);
                claimed.Add(charId);
                perAccount[account.AccountId] = perAccount.GetValueOrDefault(account.AccountId) + 1;
                changed = true;
                break;
            }
        }
        if (!changed) return;
        SaveEveSort();
        BuildEveBoard();
        RefreshEveSortNote();
        EveSortStatus.Text = "Filled in from what the app remembers - drag a chip elsewhere if one is wrong.";
    }

    // ---------- selection and the copy flow ----------

    /// <summary>Clears every selection and leaves the copy flow: what a folder change or a Refresh does, so a
    /// half-finished flow never points at characters from another folder.</summary>
    private void ResetEveSelection()
    {
        _eveRings.Clear();
        _eveHighlights.Clear();
        _eveSourceId = 0;
        _eveTargetMode = false;
        _eveSelectedAccount = 0;
        UpdateEveToolbar();
    }

    /// <summary>Leaves the copy flow: back to Copy From, the target highlights cleared. The rings stay - the
    /// user put them there and they are also what Remove acts on.</summary>
    private void EveExitTargetMode()
    {
        _eveTargetMode = false;
        _eveHighlights.Clear();
        ApplyEveSelectionVisuals();
        UpdateEveToolbar();
    }

    /// <summary>What the toolbar offers right now: Copy From needs a ringed character, Copy To at least one
    /// highlighted target, Cancel only inside the flow, Remove characters the rings and Remove account the
    /// selected account heading - and neither Remove while a copy is pending, so the two never overlap.</summary>
    private void UpdateEveToolbar()
    {
        EveCopyBtn.Content = _eveTargetMode ? "Copy To" : "Copy From";
        EveCopyBtn.IsEnabled = _eveTargetMode
            ? _eveHighlights.Count > 0
            : _eveRings.Count > 0 && _eveSourceId != 0;
        EveSelectAllBtn.IsVisible = _eveTargetMode;
        EveSelectAllBtn.IsEnabled = _eveTargetMode && _eveFiles.Any(f => f.CharacterId != _eveSourceId);
        EveCancelBtn.IsEnabled = _eveTargetMode;
        EveRemoveCharsBtn.IsEnabled = !_eveTargetMode && _eveRings.Count > 0;
        EveRemoveAccountBtn.IsEnabled = !_eveTargetMode && _eveSelectedAccount != 0;
    }

    /// <summary>A chip was clicked: outside the copy flow it toggles the character in or out of the ringed
    /// selection (the last one clicked is the one a copy would start from) and drops any account selection;
    /// inside the flow it toggles the character as a copy target - the source itself can never be one.</summary>
    private void EveChipClicked(long charId)
    {
        if (_eveTargetMode)
        {
            if (charId == _eveSourceId) return;             // copying a character over itself is a no-op
            if (!_eveHighlights.Remove(charId)) _eveHighlights.Add(charId);
            EveSortStatus.Text = _eveHighlights.Count == 0
                ? $"Copying from {EveWho(_eveSourceId)} - click the characters to copy to."
                : $"Copying from {EveWho(_eveSourceId)} to {_eveHighlights.Count} character(s).";
        }
        else
        {
            if (!_eveRings.Remove(charId)) _eveRings.Add(charId);
            if (!_eveRings.Contains(charId))                 // un-ringed: it can't be the source any more
            {
                if (_eveSourceId == charId) _eveSourceId = _eveRings.Count > 0 ? _eveRings.First() : 0;
            }
            else _eveSourceId = charId;                      // the last clicked ring is the copy source
            if (_eveRings.Count > 0) _eveSelectedAccount = 0; // rings and the account selection never both
            EveSortStatus.Text = _eveRings.Count == 0 ? ""
                : $"{_eveRings.Count} character(s) selected" + (_eveSourceId != 0 ? $" - copy from {EveWho(_eveSourceId)}." : ".");
        }
        ApplyEveSelectionVisuals();
        UpdateEveToolbar();
    }

    /// <summary>Selects every character in this settings folder as a copy target, except the Copy From source.</summary>
    private void EveSelectAll_Click(object sender, RoutedEventArgs e)
    {
        if (!_eveTargetMode) return;
        _eveHighlights.Clear();
        foreach (var file in _eveFiles)
            if (file.CharacterId != _eveSourceId) _eveHighlights.Add(file.CharacterId);
        EveSortStatus.Text = _eveHighlights.Count == 0
            ? $"Copying from {EveWho(_eveSourceId)} - there are no other characters in this folder."
            : $"Copying from {EveWho(_eveSourceId)} to all {_eveHighlights.Count} other character(s).";
        ApplyEveSelectionVisuals();
        UpdateEveToolbar();
    }

    /// <summary>An account heading was clicked: select that account (click again to let go) for Remove account.
    /// The account selection and the character rings are mutually exclusive, so the two Remove buttons always
    /// know exactly what they act on. Headings stop selecting while a copy is pending.</summary>
    private void EveSelectAccount(long accountId)
    {
        if (_eveTargetMode || accountId == 0) return;
        _eveSelectedAccount = _eveSelectedAccount == accountId ? 0 : accountId;
        if (_eveSelectedAccount != 0)
        {
            _eveRings.Clear();
            _eveSourceId = 0;
            EveSortStatus.Text = $"Account {accountId} selected.";
        }
        else EveSortStatus.Text = "";
        ApplyEveSelectionVisuals();
        UpdateEveToolbar();
    }

    /// <summary>The names remembered for accounts (acct:...) -> their character ids through public ESI, so the
    /// pre-fill can prove a sort row. The local name store is asked before ESI is; nothing here is needed for
    /// the lists themselves - those are named from the settings files' own ids.</summary>
    private async Task ResolveEveIdsAsync()
    {
        try
        {
            var wanted = _state.ClientLabels
                .Where(p => p.Key.StartsWith("acct:", StringComparison.OrdinalIgnoreCase))
                .Select(p => p.Value).Where(v => !string.IsNullOrEmpty(v))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var missing = new List<string>();
            foreach (string name in wanted)
            {
                if (_eveIds.ContainsKey(name)) continue;
                long known = EveIdOfName(name);                 // the local store may already have this one
                if (known > 0) _eveIds[name] = known;
                else missing.Add(name);
            }
            if (missing.Count > 0)
            {
                var found = await EveSettingsService.ResolveIdsAsync(missing, CancellationToken.None);
                foreach (string name in missing) _eveIds[name] = found.GetValueOrDefault(name);   // 0 = ESI doesn't know it
            }
            LearnEveNames(_eveIds.Where(p => p.Value > 0).Select(p => new KeyValuePair<long, string>(p.Value, p.Key)));
            _eveIdsDone = true;
            UpdateEveCharLabels();
            ApplyEveSortPrefill();
        }
        catch { }
    }

    /// <summary>Character ids -> names: whatever this PC already has stored first, ESI only for the rest (a first
    /// run or a genuinely new character), then the new names are saved so no lookup ever happens twice. Refresh
    /// on this page sets <see cref="_forceEveNameLookup"/> to deliberately ask again about a rename.</summary>
    private async Task ResolveEveNamesAsync(IReadOnlyCollection<long> ids)
    {
        bool force = _forceEveNameLookup;
        _forceEveNameLookup = false;
        var missing = ids.Where(id => id > 0 && (force || !_eveNames.ContainsKey(id))).Distinct().ToList();
        if (missing.Count == 0) { ApplyEveSortPrefill(); return; }
        try
        {
            var found = await EveSettingsService.ResolveNamesAsync(missing, CancellationToken.None);
            if (found.Count == 0) return;
            LearnEveNames(found);
            BuildEveBoard();                              // names arrived: retitle and re-order the board
            ApplyEveSortPrefill();
        }
        catch { }
    }

    /// <summary>Puts newly learned id -> name pairs into the page's labels and into the local store, saving the
    /// store when it gained anything - the point where "asked once, kept on this PC" actually happens.</summary>
    private void LearnEveNames(IEnumerable<KeyValuePair<long, string>> pairs)
    {
        bool added = false;
        foreach (var pair in pairs)
        {
            if (pair.Key <= 0 || string.IsNullOrEmpty(pair.Value)) continue;
            _eveNames[pair.Key] = pair.Value;
            if (!_state.EveCharacterNames.TryGetValue(pair.Key, out var known) || known != pair.Value)
            {
                _state.EveCharacterNames[pair.Key] = pair.Value;
                added = true;
            }
        }
        if (added) _manager.SaveEveCharacterNames(_state.EveCharacterNames);
    }

    /// <summary>Fills the character names onto the sort chips once ids are known. Text only - no selection or
    /// column placement is touched.</summary>
    private void UpdateEveCharLabels()
    {
        foreach (var (charId, label, _) in _eveSortChips)
        {
            string shown = EveSortLabel(charId);
            label.Text = shown;
            ToolTip.SetTip(label, shown == charId.ToString() ? $"character id {charId}" : $"{shown}  ·  character id {charId}");
        }
    }

    /// <summary>Refresh: the one deliberate way to re-check ESI - forget the name-to-id answers so a renamed
    /// character comes back right, and make the next name lookup ask about every id even the stored ones.</summary>
    private void EveRefresh_Click(object sender, RoutedEventArgs e)
    {
        _eveIds.Clear();
        _eveIdsDone = false;                            // the pre-fill waits for the fresh label answers
        _forceEveNameLookup = true;
        RefreshEveUi();
    }

    /// <summary>Copy From / Copy To. Idle: arms the flow around the last clicked ringed character and asks for
    /// the targets. Pending: copies the source's settings onto every highlighted character through the same
    /// safety path as always - EVE-logged-out guard, the character/account choice popup, the confirm, then the
    /// hash-verified copy. Declining a dialog keeps the picks; finishing clears the highlights and goes back to
    /// Copy From.</summary>
    private async void EveCopy_Click(object sender, RoutedEventArgs e)
    {
        if (!_eveTargetMode)
        {
            if (_eveRings.Count == 0 || _eveSourceId == 0) { SetStatus("Click a character to copy from first.", false); return; }
            _eveTargetMode = true;
            _eveHighlights.Clear();
            ApplyEveSelectionVisuals();
            UpdateEveToolbar();
            EveSortStatus.Text = $"Copying from {EveWho(_eveSourceId)} - click the characters to copy to or press Select All, then Copy To.";
            return;
        }

        var source = _eveFiles.FirstOrDefault(f => f.CharacterId == _eveSourceId);
        if (source is null) { EveExitTargetMode(); SetStatus("The source character's settings file is gone - Refresh the page.", false); return; }
        int folderIndex = EveFolderBox.SelectedIndex;
        if (folderIndex < 0 || folderIndex >= _eveFolders.Count) { SetStatus("Choose a settings folder first.", false); return; }
        var folder = _eveFolders[folderIndex];

        var targets = _eveHighlights.Where(id => id != source.CharacterId).Distinct().ToList();
        if (targets.Count == 0) { SetStatus("Click at least one character to copy to.", false); return; }

        if (EveSettingsService.AnyClientRunning())
        {
            await Dialogs.InfoAsync(this, "EVE is running. Log out of every client first: the game rewrites its settings files when a character logs out, so a copy made now would be thrown away.", "EVE must be logged out");
            return;                                         // stay in the flow: the picks are still on the board
        }

        // what the popup can offer: character settings always (a target only lights up when its file exists),
        // account settings only for characters the sort has placed, and only if the source's own account is sorted too
        var charToAccount = new Dictionary<long, long>();
        foreach (var (accountId, chars) in _state.EveAccountMap)
            foreach (long c in chars) charToAccount[c] = accountId;

        bool sourceSorted = charToAccount.TryGetValue(source.CharacterId, out long sourceAccount);
        // the source's own account is never a target (copying it over itself is a no-op, not a failure)
        var accountFiles = targets.Where(charToAccount.ContainsKey)
            .Select(c => charToAccount[c]).Distinct()
            .Where(a => a != sourceAccount && _eveAccounts.Any(f => f.AccountId == a)).ToList();
        int unsorted = targets.Count(c => !charToAccount.ContainsKey(c));

        var notes = new List<string>();
        if (!sourceSorted)
            notes.Add("The source character is not sorted to an account yet, so account settings can't be copied. Sort it on this page first.");
        else if (accountFiles.Count == 0)
            notes.Add(unsorted == targets.Count
                ? "None of the chosen characters is sorted to an account yet - sort them on this page first."
                : "No account settings are available for the chosen characters: they share the source's own account, or their account's file is missing from this folder.");
        if (sourceSorted && unsorted > 0)
            notes.Add($"{unsorted} chosen character(s) are not sorted to an account yet - they are skipped for account settings.");
        string note = string.Join(" ", notes);
        bool accountAvailable = sourceSorted && accountFiles.Count > 0;

        var choice = await EveCopyWindow.AskAsync(this, EveSourceItem(source), targets.Count,
            accountFiles.Count, accountAvailable, note);
        if (choice is null) return;                         // closed without ticking anything: nothing copied, picks kept
        var (copyCharacter, copyAccount) = choice.Value;

        if (copyCharacter)
        {
            var missingNames = targets.Where(id => string.IsNullOrWhiteSpace(EveNameOf(id))).Distinct().ToList();
            if (missingNames.Count > 0)
            {
                var found = await EveSettingsService.ResolveNamesAsync(missingNames, CancellationToken.None);
                if (found.Count > 0)
                {
                    LearnEveNames(found);
                    BuildEveBoard();
                }
            }
        }

        string question = $"Copy the settings of {EveWho(source.CharacterId)} to {targets.Count} character(s)?" +
                          (copyCharacter ? "\n\n- Character settings (core_char): every chosen character's file." : "") +
                          (copyAccount ? $"\n- Account settings (core_user): {accountFiles.Count} account(s)." : "") +
                          (copyCharacter
                              ? "\n\nThe copied character settings include window layout, overview, chat channels and keys. " +
                                "Each character keeps its own destination and Regional Market search, and its My Contracts owner filter is set to that character's name."
                              : "") +
                          "\n\nEach file that is overwritten is backed up first (only the newest backup of each character is kept) and every copy is verified.";
        if (await Dialogs.AskAsync(this, "Copy settings", question, "Copy", "Cancel") != 0) return;

        EveCopyBtn.IsEnabled = false;
        EveSelectAllBtn.IsEnabled = false;
        EveCancelBtn.IsEnabled = false;
        try
        {
            bool allOk = true;
            var parts = new List<string>();
            if (copyCharacter)
            {
                var targetNames = new Dictionary<long, string>(_eveNames);
                var results = await Task.Run(() => EveSettingsService.CopyToTargets(source, targets, targetNames));
                int ok = results.Count(r => r.Ok);
                allOk &= ok == results.Count;
                parts.Add(ok == results.Count
                    ? $"character settings copied to {ok} character(s)"
                    : "character copy failed: " + string.Join("; ", results.Where(r => !r.Ok).Select(r => $"{EveWho(r.Id)}: {r.Message}")));
            }
            if (copyAccount && accountAvailable)
            {
                var results = await Task.Run(() => EveSettingsService.CopyAccountsToTargets(folder, sourceAccount, accountFiles));
                int ok = results.Count(r => r.Ok);
                allOk &= ok == results.Count;
                parts.Add(ok == results.Count
                    ? $"account settings copied to {ok} account(s)"
                    : "account copy failed: " + string.Join("; ", results.Where(r => !r.Ok).Select(r => $"{r.Id}: {r.Message}")));
            }
            RefreshEveBackups();
            SetStatus(string.Join("; ", parts), allOk);
        }
        finally
        {
            EveExitTargetMode();                            // done: back to Copy From, highlights cleared
            EveSortStatus.Text = "Copy finished - the target highlights are cleared.";
        }
    }

    /// <summary>Cancel: leaves the copy flow without copying anything. The rings stay as they were.</summary>
    private void EveCancel_Click(object sender, RoutedEventArgs e)
    {
        EveExitTargetMode();
        EveSortStatus.Text = "Copy cancelled - nothing was copied.";
    }

    private async void EveRestore_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: EveSettingsService.Backup backup }) return;
        if (EveSettingsService.AnyClientRunning())
        {
            await Dialogs.InfoAsync(this, "EVE is running. Log out of every client first - the game rewrites its settings files when a character logs out.", "EVE must be logged out");
            return;
        }
        string who = backup.IsAccount ? $"account {backup.Id}" : EveWho(backup.Id);
        string question = $"Put the backup of {who} taken {backup.Taken:yyyy-MM-dd HH:mm} back?\n\n" +
                          "Its current settings are overwritten (and backed up first).";
        if (await Dialogs.AskAsync(this, "Restore backup", question, "Restore", "Cancel") != 0) return;
        var result = await Task.Run(() => EveSettingsService.Restore(backup));
        SetStatus(result.Ok ? $"The settings of {who} were restored." : "Restore failed: " + result.Message, result.Ok);
        RefreshEveBackups();
    }

    // ---------- removing a departed character's (or account's) settings files ----------

    /// <summary>Remove characters: every ringed character's settings file in the selected folder goes - files
    /// only, including their backups, with the CCP-recreates-them note in the confirm. The caller never keeps a
    /// backup of a deleted file: that is the product decision behind this button.</summary>
    private async void EveRemoveChars_Click(object sender, RoutedEventArgs e)
    {
        var ids = _eveRings.Where(id => _eveFiles.Any(f => f.CharacterId == id)).ToList();
        if (ids.Count == 0) { SetStatus("Click the character(s) to remove first.", false); return; }
        int folderIndex = EveFolderBox.SelectedIndex;
        if (folderIndex < 0 || folderIndex >= _eveFolders.Count) { SetStatus("Choose a settings folder first.", false); return; }
        var folder = _eveFolders[folderIndex];

        if (EveSettingsService.AnyClientRunning())
        {
            await Dialogs.InfoAsync(this, "EVE is running. Log out of every client first - the game rewrites its settings files when a character logs out.", "EVE must be logged out");
            return;
        }

        string list = string.Join(", ", ids.Take(8).Select(EveWho)) + (ids.Count > 8 ? $" and {ids.Count - 8} more" : "");
        string question = $"Delete the settings file of {ids.Count} character(s)?\n\n{list}\n\n" +
                          "Files only: each of those characters' settings files is removed completely, along with any backups of them - " +
                          "nothing else is touched. The characters themselves are untouched: the next time each one logs in, " +
                          "CCP creates a brand-new settings file, the same as for a new character.";
        if (await Dialogs.AskAsync(this, "Delete settings files", question, "Delete", "Cancel") != 0) return;

        EveCopyBtn.IsEnabled = false;
        EveRemoveCharsBtn.IsEnabled = false;
        EveRemoveAccountBtn.IsEnabled = false;
        try
        {
            var results = await Task.Run(() => ids.Select(id => EveSettingsService.DeleteCharacterFile(folder, id)).ToList());
            int ok = results.Count(r => r.Ok);
            SetStatus(ok == results.Count
                ? $"Deleted {ok} settings file(s) completely - no backups were kept."
                : "Delete failed: " + string.Join("; ", results.Where(r => !r.Ok).Select(r => $"{EveWho(r.Id)}: {r.Message}")),
                ok == results.Count);
            if (ok > 0)
            {
                EveForgetSort(ids, accountId: 0);           // their ids must not linger in the saved sort
                RefreshEveBackups();
                ResetEveSelection();
                LoadEveFolder();                            // the file list and board are now stale
            }
        }
        finally { UpdateEveToolbar(); }
    }

    /// <summary>Remove account: every character sorted under the selected account has its settings file removed
    /// in this folder, the account's own core_user file goes too, and all of their backups with them. The
    /// account also leaves the sort board - it has nothing left to be sorted under.</summary>
    private async void EveRemoveAccount_Click(object sender, RoutedEventArgs e)
    {
        long accountId = _eveSelectedAccount;
        if (accountId == 0) { SetStatus("Click an account's heading to select it first.", false); return; }
        int folderIndex = EveFolderBox.SelectedIndex;
        if (folderIndex < 0 || folderIndex >= _eveFolders.Count) { SetStatus("Choose a settings folder first.", false); return; }
        var folder = _eveFolders[folderIndex];

        var charIds = _eveFiles
            .Where(f => _eveAssign.TryGetValue(f.CharacterId, out long a) && a == accountId)
            .Select(f => f.CharacterId).ToList();
        bool hasAccountFile = _eveAccounts.Any(a => a.AccountId == accountId);
        if (charIds.Count == 0 && !hasAccountFile)
        {
            SetStatus($"Nothing of account {accountId} is left in this folder.", false);
            return;
        }

        if (EveSettingsService.AnyClientRunning())
        {
            await Dialogs.InfoAsync(this, "EVE is running. Log out of every client first - the game rewrites its settings files when a character logs out.", "EVE must be logged out");
            return;
        }

        string chars = charIds.Count == 0 ? "none are sorted under it in this folder"
            : string.Join(", ", charIds.Take(8).Select(EveWho)) + (charIds.Count > 8 ? $" and {charIds.Count - 8} more" : "");
        string question = $"Delete the settings of account {accountId}?\n\n" +
                          $"- Account settings file (core_user_{accountId})" + (hasAccountFile ? "" : " - not in this folder") + "\n" +
                          $"- {charIds.Count} character settings file(s): {chars}\n" +
                          "- every backup of those files\n\n" +
                          "Files only - nothing else is touched. The account and the characters themselves are untouched: " +
                          "the next time each one logs in, CCP creates brand-new settings files, the same as for a new character.";
        if (await Dialogs.AskAsync(this, "Delete account settings", question, "Delete", "Cancel") != 0) return;

        EveCopyBtn.IsEnabled = false;
        EveRemoveCharsBtn.IsEnabled = false;
        EveRemoveAccountBtn.IsEnabled = false;
        try
        {
            var results = await Task.Run(() =>
            {
                var list = new List<EveSettingsService.CopyResult>();
                foreach (long id in charIds) list.Add(EveSettingsService.DeleteCharacterFile(folder, id));
                return (CharResults: list, UserResult: EveSettingsService.DeleteUserFile(folder, accountId));
            });
            bool charOk = results.CharResults.All(r => r.Ok);
            // no core_user file here is not a failure: the characters' files still went
            bool userOk = results.UserResult.Ok || results.UserResult.Message == "no account file in this folder";
            bool allOk = charOk && userOk;
            var parts = new List<string>();
            if (charIds.Count > 0) parts.Add(charOk
                ? $"{results.CharResults.Count} character settings file(s) deleted"
                : "character delete failed: " + string.Join("; ", results.CharResults.Where(r => !r.Ok).Select(r => $"{EveWho(r.Id)}: {r.Message}")));
            parts.Add(results.UserResult.Ok
                ? $"account file of {accountId} deleted"
                : userOk ? "no account file in this folder"
                : $"account file failed: {results.UserResult.Message}");
            SetStatus(string.Join("; ", parts) + " - no backups were kept.", allOk);
            if (charOk || results.UserResult.Ok)
            {
                EveForgetSort(charIds, accountId);          // the account and its characters leave the board
                RefreshEveBackups();
                ResetEveSelection();
                LoadEveFolder();
            }
        }
        finally { UpdateEveToolbar(); }
    }

    /// <summary>Takes deleted characters - and optionally their whole account - out of the saved sort so their
    /// ids never come back on a later load, then saves the pruned map.</summary>
    private void EveForgetSort(IEnumerable<long> charIds, long accountId)
    {
        var gone = new HashSet<long>(charIds);
        foreach (long key in _state.EveAccountMap.Keys.ToList())
        {
            if (key == accountId && accountId != 0) { _state.EveAccountMap.Remove(key); continue; }
            var list = _state.EveAccountMap[key];
            list.RemoveAll(gone.Contains);
            if (list.Count == 0) _state.EveAccountMap.Remove(key);
        }
        foreach (long id in gone)
        {
            _eveAssign.Remove(id);
            foreach (var order in _eveOrder.Values) order.Remove(id);
        }
        if (accountId != 0) _eveOrder.Remove(accountId);
        _manager.SaveEveAccountMap(_state.EveAccountMap);
        Log.Debug("EVEUI", $"sort pruned after delete: {gone.Count} character(s), account {(accountId == 0 ? "-" : accountId.ToString())}");
    }

    private void RefreshEveBackups()
    {
        var backups = EveSettingsService.ListBackups();
        var rows = backups.Take(30).ToList();
        var shown = rows
            .Where(b => _eveBackupFilter.Length == 0 ||
                EveBackupRowText(b).Contains(_eveBackupFilter, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (_eveBackupSort == 1) shown = shown.OrderBy(EveBackupWho, StringComparer.OrdinalIgnoreCase).ToList();
        else if (_eveBackupSort == 2) shown = shown.OrderByDescending(EveBackupWho, StringComparer.OrdinalIgnoreCase).ToList();

        EveBackupNote.Text = backups.Count == 0
            ? "No backups yet."
            : shown.Count == rows.Count
                ? $"{backups.Count} backup(s) - only one is kept per character and per account."
                : $"{shown.Count} of {rows.Count} shown - only one backup is kept per character and per account.";
        EveBackupList.Children.Clear();
        foreach (var backup in shown)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            row.Children.Add(new SelectableTextBlock
            {
                Text = EveBackupRowText(backup),
                Foreground = IronTheme.Muted,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0)
            });
            var restore = new Button { Content = "Restore", Padding = new Thickness(10, 2, 10, 2), Tag = backup };
            restore.Click += EveRestore_Click;
            row.Children.Add(restore);
            EveBackupList.Children.Add(row);
        }
    }

    /// <summary>One backup row as it is shown: who it belongs to, when, how big and from which profile folder.</summary>
    private string EveBackupRowText(EveSettingsService.Backup backup) =>
        $"{EveBackupWho(backup)}  -  {backup.Taken:yyyy-MM-dd HH:mm}  -  {backup.Size / 1024} KB  -  {backup.ProfileName}";

    /// <summary>Who a backup belongs to, for the row text, the filter and the A-Z sort.</summary>
    private string EveBackupWho(EveSettingsService.Backup backup) =>
        backup.IsAccount ? $"account {backup.Id}" : EveWho(backup.Id);

    private void EveBackupFilter_Changed(object? sender, TextChangedEventArgs e)
    {
        _eveBackupFilter = (sender as TextBox)?.Text ?? "";
        RefreshEveBackups();
    }

    /// <summary>Cycles the Backups sort: newest first (the default) -> A-Z -> Z-A -> back.</summary>
    private void EveBackupSort_Click(object sender, RoutedEventArgs e)
    {
        _eveBackupSort = (_eveBackupSort + 1) % 3;
        EveBackupSortBtn.Content = _eveBackupSort == 0 ? "Newest" : _eveBackupSort == 1 ? "A→Z" : "Z→A";
        RefreshEveBackups();
    }

    private void EveUnsortedFilter_Changed(object? sender, TextChangedEventArgs e)
    {
        _eveUnsortedFilter = (sender as TextBox)?.Text ?? "";
        if (_eveFiles.Count > 0) BuildEveBoard();
    }

    /// <summary>Toggles the pool's sort between A-Z (the default) and Z-A - an Excel-filter style toggle on the
    /// column header. Only the view changes; the account columns keep the order the user dropped them into.</summary>
    private void EveUnsortedSort_Click(object sender, RoutedEventArgs e)
    {
        _eveUnsortedAsc = !_eveUnsortedAsc;
        EveUnsortedSortBtn.Content = _eveUnsortedAsc ? "A→Z" : "Z→A";
        if (_eveFiles.Count > 0) BuildEveBoard();
    }

    // ---------- notifications and log monitoring ----------

    private void TestNotify_Click(object sender, RoutedEventArgs e)
    {
        if (!TryApply()) return;
        bool sent = _manager.TestNotification(_work.Clone());
        SetStatus(sent ? "Test alert sent." : "Turn on Enable Alerts before sending a test.", false);
    }

    private async Task<string?> BrowseFolder(string current)
    {
        IStorageFolder? start = null;
        try { if (Directory.Exists(current)) start = await StorageProvider.TryGetFolderFromPathAsync(current); }
        catch { }
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { AllowMultiple = false, SuggestedStartLocation = start });
        return picked.Count > 0 ? picked[0].TryGetLocalPath() : null;
    }

    private async void BrowseGame_Click(object sender, RoutedEventArgs e)
    {
        string? folder = await BrowseFolder(string.IsNullOrWhiteSpace(GameFolderBox.Text) ? LogMonitorService.DefaultGameFolder : GameFolderBox.Text);
        if (folder is not null) GameFolderBox.Text = folder;
    }

    private async void BrowseChat_Click(object sender, RoutedEventArgs e)
    {
        string? folder = await BrowseFolder(string.IsNullOrWhiteSpace(ChatFolderBox.Text) ? LogMonitorService.DefaultChatFolder : ChatFolderBox.Text);
        if (folder is not null) ChatFolderBox.Text = folder;
    }

    private void OpenMap_Click(object sender, RoutedEventArgs e) => PreviewWindows.OpenMap(_manager);
    private void OpenIntel_Click(object sender, RoutedEventArgs e) => PreviewWindows.OpenIntel(_work.Clone());
    private void JabberChanged() => Dispatcher.UIThread.Post(new Action(() => SetJabberStatus()));
    // Green tick or red cross for the live Jabber connection, followed by the status text.
    private void SetJabberStatus(string? text = null)
    {
        var jabber = JabberHub.Instance;
        bool ok = jabber.IsConnected;
        JabberStatus.Text = null;
        JabberStatus.Lines().Clear();
        JabberStatus.Lines().Add(new Run(jabber.StatusGlyph + " ")
            { FontFamily = new FontFamily("Segoe UI Symbol"), Foreground = IronTheme.Get(ok ? "BrushSuccess" : jabber.IsBusy ? "BrushMuted" : "BrushDanger", Brushes.Gray) });
        JabberStatus.Lines().Add(new Run(text ?? jabber.Status));
        UpdateJabberToggle();
    }
    private void LoadJabberFrom()
    {
        var config = JabberHub.Instance.Config;
        string[] parts = config.Login.Split('@', 2);
        JabberUsername.Text = parts[0];
        JabberDomain.Text = parts.Length == 2 ? parts[1] : "";
        JabberCheck("JabberRememberBox").IsChecked = config.RememberPassword;
        JabberCheck("JabberAutoConnectBox").IsChecked = config.AutoConnect;
        JabberCheck("JabberNotifyBox").IsChecked = config.Notify;
    }
    /// <summary>Saves the Jabber form. Quiet mode is used by the main Apply / Save buttons.</summary>
    private bool SaveJabberSettings(bool report)
    {
        try
        {
            var existing = JabberHub.Instance.Config;
            string username = (JabberUsername.Text ?? "").Trim();
            string domain = (JabberDomain.Text ?? "").Trim();
            string login;
            if (username.Length == 0 && domain.Length == 0 && existing.Login.Length == 0) login = "";
            else if (username.Length == 0 || domain.Length == 0 || username.Contains('@') || domain.Contains('@'))
            {
                if (report) Dialogs.Info(this, "Enter a username and domain separately.");
                return false;
            }
            else login = username + "@" + domain;

            bool remember = JabberCheck("JabberRememberBox").IsChecked == true;
            JabberHub.Instance.Save(new JabberConfig
            {
                Login = login,
                Resource = existing.Resource,
                RememberPassword = remember,
                AutoConnect = JabberCheck("JabberAutoConnectBox").IsChecked == true,
                Notify = JabberCheck("JabberNotifyBox").IsChecked == true,
                Tabs = existing.Tabs.ToList(),
                PasswordProtected = existing.PasswordProtected
            }, JabberPassword.Text ?? "");
            JabberPassword.Text = "";
            if (report) SetJabberStatus("Saved");
            return true;
        }
        catch (Exception ex)
        {
            if (report) Dialogs.Info(this, "Jabber settings could not be saved: " + ex.Message);
            return false;
        }
    }
    private void JabberSave_Click(object sender, RoutedEventArgs e) => SaveJabberSettings(true);
    private void JabberConnect_Click(object sender, RoutedEventArgs e)
    {
        if (!SaveJabberSettings(false))
        {
            Dialogs.Info(this, "Enter a username and domain separately.");
            return;
        }
        JabberHub.Instance.Connect();
    }
    private void JabberDisconnect_Click(object sender, RoutedEventArgs e) => JabberHub.Instance.Disconnect();
    private void JabberChat_Click(object sender, RoutedEventArgs e) => JabberHub.OpenChat();
    private void JabberOpen_Click(object sender, RoutedEventArgs e) => JabberHub.OpenWindow();
    // ---------- about ----------

    private void ViewChangelog_Click(object sender, RoutedEventArgs e) =>
        new ChangelogWindow(AppInfo.Version) { Topmost = false }.Show();

    private static void OpenPath(Window owner, string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Dialogs.Info(owner, "Couldn't open " + path + "\n\n" + ex.Message);
        }
    }


    private Button UpdateButton => NewControl("UpdateNowBtn") as Button ?? throw new InvalidOperationException("Update button missing");
      private async void UpdateNow_Click(object sender, RoutedEventArgs e)
      {
          var button = UpdateButton;
          button.IsEnabled = false;
          button.Content = "Checking...";
          try
          {
              UpdateService.ClearRollbackSuppression();   // a deliberate check: every version may be offered again
              var status = await UpdateService.CheckLatestAsync();
              if (status.Error) { Dialogs.Info(this, "Unable to check for updates."); return; }
              if (!status.Available) { Dialogs.Info(this, "You're running the latest version."); return; }
              var notes = new ChangelogWindow(AppInfo.Version) { Topmost = false };
              notes.ShowUpdate(status.Version, status.Title, status.Items);
              notes.Show();
          }
          catch (Exception ex) { Log.Debug("UPDATE", "check failed: " + ex.GetType().Name); Dialogs.Info(this, "Unable to check for updates."); }
          finally { button.Content = "Check for Updates"; button.IsEnabled = true; }
      }

    private Button RollbackButton => NewControl("RollbackBtn") as Button ?? throw new InvalidOperationException("Roll back button missing");

    /// <summary>About page: go back to the version you were on before your last update (or, when that isn't known,
    /// the newest older release). Confirms the version first, then downloads it and hands over to the installer
    /// the moment the app closes.</summary>
    private async void Rollback_Click(object sender, RoutedEventArgs e)
    {
        var button = RollbackButton;
        button.IsEnabled = false;
        button.Content = "Checking...";
        try
        {
            var target = await UpdateService.CheckRollbackAsync();
            if (target is null) { Dialogs.Info(this, "There's no older release to roll back to."); return; }
            string which = target.IsYourPrevious ? "the version you had before your last update" : "the previous release";
            // The remembered version may be unusable (deleted release, or one that shipped without a Setup):
            // say what will actually be installed instead of letting the user assume they get their old one.
            string note = "";
            if (!target.IsYourPrevious)
            {
                string? remembered = UpdateService.RememberedPrevious();
                if (remembered is not null && !remembered.Equals(target.Version, StringComparison.OrdinalIgnoreCase))
                    note = $"\n\nv{remembered} isn't available to return to, so this installs v{target.Version} instead.";
            }
            string question = $"Install v{target.Version} and restart?\n\nEVE-IW-Preview goes back to {which}." +
                             note + " You can update again at any time.";
            if (await Dialogs.AskAsync(this, "Roll back", question, "Roll back", "Cancel") != 0) return;
            button.Content = "Rolling back...";
            var (started, message) = await UpdateService.RollbackOnDemandAsync();
            if (!started) { Dialogs.Info(this, message); return; }
            App.Shutdown();                     // the installer waits for this process to close, then takes over
        }
        catch (Exception ex) { Log.Debug("UPDATE", "rollback failed: " + ex.GetType().Name); Dialogs.Info(this, "Couldn't roll back. Check the log."); }
        finally { button.Content = "Roll back"; button.IsEnabled = true; }
    }

    private void Discord_Click(object sender, RoutedEventArgs e) => OpenPath(this, AppInfo.Discord);

    private void WebsiteButton_Click(object sender, RoutedEventArgs e) => OpenPath(this, AppInfo.Website);

    private void GitHub_Click(object sender, RoutedEventArgs e) => OpenPath(this, AppInfo.GitHub);

    private void License_Click(object sender, RoutedEventArgs e) => OpenPath(this, AppInfo.License);

    private void OpenTaskbarSettings_Click(object sender, RoutedEventArgs e) => OpenPath(this, "ms-settings:taskbar");

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        try { Directory.CreateDirectory(DataFolder); } catch { }
        OpenPath(this, DataFolder);
    }

    private void OpenDebugLog_Click(object sender, RoutedEventArgs e)
    {
        string? latest = Log.LatestDebugPath();
        if (latest is null)
        {
            Dialogs.Info(this, "No debug log yet. Tick Detailed logging, press Apply, then use the app.");
            return;
        }
        OpenPath(this, latest);
    }

    private void ClearDebugLog_Click(object sender, RoutedEventArgs e)
    {
        Log.ClearDebug();
        SetStatus("Debug log cleared.", true);
    }

    private void OpenLog_Click(object sender, RoutedEventArgs e)
    {
        if (File.Exists(LogPath))
        {
            OpenPath(this, LogPath);
            return;
        }
        try { Directory.CreateDirectory(DataFolder); } catch { }
        OpenPath(this, DataFolder);
    }

    // ---------- selectable text ----------

    // ---------- search ----------

    private static string TextOf(Avalonia.LogicalTree.ILogical root)
    {
        var sb = new StringBuilder();

        void Walk(object? node)
        {
            switch (node)
            {
                case null:
                    return;
                case string s:
                    sb.Append(s).Append(' ');
                    return;
                case TextBlock tb:
                    sb.Append(tb.Text).Append(' ');
                    break;
                case TextBox box:
                    sb.Append(box.Text).Append(' ');
                    break;
                case HeaderedContentControl h when h.Header is string header:
                    sb.Append(header).Append(' ');
                    break;
                case ContentControl c when c.Content is string content:      // check boxes, radio buttons, buttons
                    sb.Append(content).Append(' ');
                    break;
            }
            if (node is Avalonia.LogicalTree.ILogical d)
            {
                foreach (var child in d.LogicalChildren) Walk(child);
            }
        }

        Walk(root);
        return sb.ToString();
    }

    /// <summary>Outlines every section that mentions the search text and jumps to the first one.</summary>
    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        string query = (SearchBox.Text ?? "").Trim();
        SearchHint.IsVisible = (SearchBox.Text ?? "").Length == 0;

        IBrush accent = IronTheme.Accent;
        IBrush normal = IronTheme.Line;
        int firstPage = -1;
        Control? firstCard = null;

        for (int i = 0; i < _pages.Count; i++)
        {
            foreach (var card in _pages[i].Cards)
            {
                bool match = query.Length >= 2 && TextOf(card).Contains(query, StringComparison.OrdinalIgnoreCase);
                if (card is TemplatedControl styled) styled.BorderBrush = match ? accent : normal;
                else if (card is Border panel) panel.BorderBrush = match ? accent : normal;   // Border cards aren't TemplatedControls, so they need the outline set directly
                if (match) ExpandCard(card);                  // a collapsed section that matches opens so the match can be seen
                if (match && firstCard is null)
                {
                    firstPage = i;
                    firstCard = card;
                }
            }
        }

        if (firstCard is not null)
        {
            SelectPage(firstPage);
            ScrollToCard(_pages[firstPage].Page, firstCard);
        }
    }

    // ---------- change tracking (for the unsaved-changes prompt) ----------

    private static string ToJson(AppSettings s) => JsonSerializer.Serialize(s);

    private void CaptureBaseline(string name)
    {
        bool before = _quiet;
        _quiet = true;
        try { TryApply(); }
        finally { _quiet = before; }
        _baseline[name] = ToJson(_work);
    }

    private string StateSnapshot() => string.Join("|",
        _state.NextProfileHotkey, _state.PreviousProfileHotkey, _state.RunOnStartup, _state.DebugLogs, _state.DebugLogging, _state.DebugLogMode, _state.PinTrayIcon, _state.AlwaysAdmin, _state.AutoUpdate,
        _state.SuspendHotkey, _state.NextDesktopHotkey, _state.PreviousDesktopHotkey,
        _state.Performance.Enabled, _state.Performance.HighPerformancePlan, _state.Performance.RaiseFrontClient, _state.Performance.LowerBackgroundClients, _state.Performance.EfficiencyBackground,
        _state.Performance.FrontPriority, _state.Performance.BackgroundPriority, _state.Performance.PauseGameBar, _state.Performance.NoAdapterSleep,
        JsonSerializer.Serialize(_state.Memory),
        string.Join(",", _profileHotkeys.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase)
            .Where(p => p.Value.Length > 0).Select(p => p.Key + "=" + p.Value)));

    /// <summary>The app-wide values (profile hotkeys, startup) as they are on screen.</summary>
    private void ReadGlobalState()
    {
        var existing = new HashSet<string>(ProfileStore.List(), StringComparer.OrdinalIgnoreCase);
        _state.NextProfileHotkey = (NextProfileBox.Text ?? "").Trim();
        _state.PreviousProfileHotkey = (PrevProfileBox.Text ?? "").Trim();
        _state.ProfileHotkeys = _profileHotkeys
            .Where(p => p.Value.Length > 0 && existing.Contains(p.Key))
            .ToDictionary(p => p.Key, p => p.Value);
        _state.RunOnStartup = RunOnStartupBox.IsChecked == true;
        _state.DebugLogs = DebugLogsBox.IsChecked == true;
        _state.DebugLogging = DebugLogBox.IsChecked == true;
        _state.DebugLogMode = DebugSessionRadio.IsChecked == true ? "PerSession" : "Continuous";
        _state.PinTrayIcon = PinTrayBox.IsChecked == true;
        _state.AlwaysAdmin = AlwaysAdminBox.IsChecked == true;
        _state.Memory = ReadMemorySettings();
        _state.SuspendHotkey = (SuspendKeyBox.Text ?? "").Trim();
        _state.NextDesktopHotkey = (NextDesktopBox.Text ?? "").Trim();
        _state.PreviousDesktopHotkey = (PrevDesktopBox.Text ?? "").Trim();
        _state.Performance.Enabled = PerfEnabledBox.IsChecked == true;
        _state.Performance.HighPerformancePlan = PerfPlanBox.IsChecked == true;
        _state.Performance.RaiseFrontClient = PerfRaiseBox.IsChecked == true;
        _state.Performance.LowerBackgroundClients = PerfLowerBox.IsChecked == true;
        _state.Performance.EfficiencyBackground = PerfEcoBox.IsChecked == true;
        _state.Performance.FrontPriority = PerfFrontCombo.SelectedIndex == 1 ? "High" : "AboveNormal";
        _state.Performance.BackgroundPriority = PerfBackCombo.SelectedIndex == 1 ? "Idle" : "BelowNormal";
        _state.Performance.PauseGameBar = PerfGameBarBox.IsChecked == true;
        _state.Performance.NoAdapterSleep = PerfAdapterBox.IsChecked == true;
    }

    private bool IsDirty()
    {
        bool before = _quiet;
        _quiet = true;
        bool ok;
        try { ok = TryApply(); }
        finally { _quiet = before; }
        if (!ok) return true;          // something on screen isn't valid, so it can't match what's saved

        StoreProfileHotkeyEdit();
        ReadGlobalState();
        _edited[_shownProfile] = _work;
        foreach (var pair in _edited)
        {
            if (_baseline.TryGetValue(pair.Key, out var saved) && ToJson(pair.Value) != saved) return true;
        }
        return StateSnapshot() != _stateBaseline;
    }

    private void Rebaseline()
    {
        foreach (var pair in _edited) _baseline[pair.Key] = ToJson(pair.Value);
        _stateBaseline = StateSnapshot();
    }

    // ---------- the buttons ----------

    /// <summary>APPLY (save = false) or SAVE (save = true). Returns false if something on screen isn't valid.</summary>
    private bool Push(bool save)
    {
        if (!TryApply()) return false;
        if (!SaveJabberSettings(false)) return false;
        StoreProfileHotkeyEdit();
        ReadGlobalState();
        _edited[_shownProfile] = _work;

        if (save)
        {
            var all = _edited.ToDictionary(p => p.Key, p => p.Value.Clone(), StringComparer.OrdinalIgnoreCase);
            _manager.SaveFromDialog(all, _shownProfile, _state.Clone());
            _activeProfile = _shownProfile;
            Rebaseline();
            SetStatus($"✓ Saved to profile “{_shownProfile}” at {DateTime.Now:HH:mm:ss}.", true);
        }
        else
        {
            _manager.ApplyFromDialog(_shownProfile, _work.Clone(), _state.Clone());
            _activeProfile = _shownProfile;
            SetStatus($"Applied to this session at {DateTime.Now:HH:mm:ss}. Not saved yet: press Save to keep it.", false);
        }

        RefreshProfileBox();
        LogStatusText.Text = _manager.LogStatus;
        return true;
    }

    private void Apply_Click(object sender, RoutedEventArgs e) => Push(false);

    private void Save_Click(object sender, RoutedEventArgs e) => Push(true);

    private async void Reset_Click(object sender, RoutedEventArgs e)
    {
        if (await Dialogs.AskAsync(this, "Reset settings",
                $"Put every setting in the profile “{_shownProfile}” back to its default? Your character list, positions and per-character settings are kept. Nothing changes until you press Apply or Save.",
                "Reset", "Cancel") != 0) return;

        var fresh = new AppSettings
        {
            ThumbnailGroups = _work.ThumbnailGroups,
            ActiveThumbnailGroup = _work.ActiveThumbnailGroup,
            RosterInitialised = true,
            Characters = _work.Characters,
            SlotCharacters = _work.SlotCharacters,
            ClientOrder = _work.ClientOrder,
            SavedAccountSlots = _work.SavedAccountSlots
        };
        _work = fresh;
        _edited[_shownProfile] = _work;
        LoadFrom();
        SetStatus("Settings reset to their defaults. Press Apply or Save to use them.", false);
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private bool _askingClose;

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (_closing || e.Cancel) return;

        if (!IsDirty())
        {
            _closing = true;
            return;
        }

        // keep the window open, ask, then close it again if the answer allows
        e.Cancel = true;
        if (_askingClose) return;
        _askingClose = true;
        Dispatcher.UIThread.Post(async () =>
        {
            try
            {
                int choice = await Dialogs.AskAsync(this, "Unsaved changes",
                    "You have changes that aren't saved to the config file. Save them before closing?",
                    "Save", "Discard", "Cancel");
                if (choice == 0)
                {
                    if (Push(true)) { _closing = true; Close(); }
                }
                else if (choice == 1)
                {
                    _manager.RevertToSaved();
                    _closing = true;
                    Close();
                }
            }
            finally { _askingClose = false; }
        });
    }

    // ---------- memory page ----------

    private static int ParseOr(string? text, int min, int max, int fallback) =>
        int.TryParse((text ?? "").Trim(), out int value) && value >= min && value <= max ? value : fallback;

    /// <summary>A size in GB (0 to 64, decimals allowed, e.g. 1 or 1.5) stored as MB. Anything else keeps the saved value.</summary>
    private TextBox MemBox(string name) => this.FindControl<TextBox>(name) ?? throw new InvalidOperationException("Missing memory box: " + name);
    private CheckBox MemCheck(string name) => this.FindControl<CheckBox>(name) ?? throw new InvalidOperationException("Missing memory checkbox: " + name);

    /// <summary>Puts the saved memory-cleaner settings on screen.</summary>
    private void LoadMemoryControls()
    {
        var m = _state.Memory;
        MemTrimEveryBox.IsChecked = m.TrimEveryMinutes;
        MemTrimMinutesBox.Text = m.TrimMinutes.ToString();
        MemCacheEveryBox.IsChecked = m.ClearCacheEvery;
        MemCacheMinutesBox.Text = m.CacheMinutes.ToString();
        MemTrimAboveBox.IsChecked = m.TrimAboveUsage;
        MemTrimPercentBox.Text = m.TrimUsagePercent.ToString();
        MemCacheAboveBox.IsChecked = m.ClearCacheAboveUsage;
        MemCachePercentBox.Text = m.CacheUsagePercent.ToString();
        MemCheck("MemCacheAggressiveBox").IsChecked = m.CacheAggressive;
        MemNotifyBox.IsChecked = m.ShowNotification;

        // clearing the system cache needs administrator rights: without them those controls are greyed out (their values are kept)
        bool admin = PreviewManager.IsAdministrator;
        MemCacheBtn.IsEnabled = admin;
        MemCacheEveryBox.IsEnabled = admin;
        MemCacheMinutesBox.IsEnabled = admin;
        MemCacheAboveBox.IsEnabled = admin;
        MemCachePercentBox.IsEnabled = admin;
        MemCheck("MemCacheAggressiveBox").IsEnabled = admin;
        MemAdminNote.IsVisible = !(admin);
        MemAdminPanel.IsVisible = !(admin);
    }

    /// <summary>The memory-cleaner settings as they are on screen (a value that isn't a valid number keeps its saved value here; TryApply reports it).</summary>
    private MemoryCleanerSettings ReadMemorySettings()
    {
        var old = _state.Memory;
        return new MemoryCleanerSettings
        {
            TrimEveryMinutes = MemTrimEveryBox.IsChecked == true,
            TrimMinutes = ParseOr(MemTrimMinutesBox.Text, 1, 1440, old.TrimMinutes),
            ClearCacheEvery = MemCacheEveryBox.IsChecked == true,
            CacheMinutes = ParseOr(MemCacheMinutesBox.Text, 1, 1440, old.CacheMinutes),
            TrimAboveUsage = MemTrimAboveBox.IsChecked == true,
            TrimUsagePercent = ParseOr(MemTrimPercentBox.Text, 50, 99, old.TrimUsagePercent),
            ClearCacheAboveUsage = MemCacheAboveBox.IsChecked == true,
            CacheUsagePercent = ParseOr(MemCachePercentBox.Text, 50, 99, old.CacheUsagePercent),
            CacheMinStandbyMb = 1024,
            CacheAggressive = MemCheck("MemCacheAggressiveBox").IsChecked == true,
            // fixed: programs under 30 MB are never trimmed; there is no never-trim list or per-program limit
            MinTrimMb = 30,
            UseProgramLimits = false,
            ProgramLimits = "",
            ExcludedPrograms = "",
            ShowNotification = MemNotifyBox.IsChecked == true
        };
    }

    private static string Mb(ulong bytes) => (bytes / 1048576UL).ToString("N0") + " MB";

    private void RefreshMemory()
    {
        var s = _manager.SampleMemory();
        if (!s.IsValid)
        {
            MemUsageText.Text = "Couldn't read the memory use.";
            _memPercent = -1;
            MemPercent.Text = "";
            return;
        }

        MemUsageText.Text = $"Memory in use:  {Mb(s.UsedPhys)} of {Mb(s.TotalPhys)}";
        MemCommitText.Text = $"Committed:  {Mb(s.UsedCommit)} of {Mb(s.TotalCommit)}   ({s.CommitPercent}%)";

        var st = _manager.MemoryStats;
        MemStatsText.Text = st.Samples == 0 ? "" :
            $"Average:  {Mb(st.AvgUsed)} ({st.AvgPercent}%)     Highest:  {Mb(st.MaxUsed)} ({st.MaxPercent}%)     Lowest:  {Mb(st.MinUsed)} ({st.MinPercent}%)";
        if (_manager.LastMemoryResult.Length > 0) MemResultText.Text = _manager.LastMemoryResult;
        MemSessionText.Text = _manager.SessionSummary;
        MemAutoNote.Text = _manager.AutoCleanNote;

        _memPercent = s.LoadPercent;
        UpdateMemoryBar();
        RefreshClipboardEstimate();
        UpdateEstimates();
    }

    /// <summary>The clipboard size is read on a background thread, and only again when the clipboard has changed.</summary>
    private async void RefreshClipboardEstimate()
    {
        if (_clipBusy) return;
        _clipBusy = true;
        try
        {
            _clipInfo = await _manager.ReadClipboardAsync();
            UpdateEstimates();
        }
        catch
        {
            _clipInfo = new ClipboardInfo(2, 0);
        }
        finally
        {
            _clipBusy = false;
        }
    }

    /// <summary>The small grey line under each button: what pressing it would free (an estimate, not a promise).</summary>
    private void UpdateEstimates()
    {
        if (MemTrimEstimate is null || MemCacheEstimate is null || MemClipEstimate is null) return;
        var t = _trimEstimate;
        MemTrimEstimate.Text =
            t is null ? "Estimating..." :
            t.Programs == 0 || t.Bytes < 5L * 1048576 ? "Nothing worth trimming right now" :
            t.Ratio > 0
                ? $"Estimate: about {MemoryCleaner.FormatMb((long)(t.Bytes * t.Ratio))} (from {t.Programs} programs)"
                : $"Estimate: up to {MemoryCleaner.FormatMb(t.Bytes)} (from {t.Programs} programs)";
        if (!PreviewManager.IsAdministrator)
        {
            MemCacheEstimate.Text = "Needs administrator rights";
        }
        else
        {
            var cache = MemoryCleaner.ReadCacheLists();
            MemCacheEstimate.Text = !cache.Ok
                ? "Couldn't read the cache size"
                : $"Cached files: up to {MemoryCleaner.FormatSize(cache.StandbyBytes)}; {MemoryCleaner.FormatSize(cache.ModifiedBytes)} to disk";
        }
        var clip = _clipInfo;
        MemClipEstimate.Text =
            clip is null ? "Estimating..." :
            clip.Value.State == 0 ? "The clipboard is empty" :
            clip.Value.State == 1 ? $"Frees about {MemoryCleaner.FormatSize(clip.Value.Bytes)}" :
            clip.Value.State == 3 ? "Another program is using it" :
            "Holds data (size not measured)";
    }

    private int _memPercent = -1;

    private void UpdateMemoryBar()
    {
        double room = Math.Max(0, MemTrack.Bounds.Width - 2);
        MemFill.Width = room * Math.Clamp(_memPercent, 0, 100) / 100.0;
        MemPercent.Text = _memPercent >= 0 ? _memPercent + "%" : "";
    }

    private async void MemTrim_Click(object sender, RoutedEventArgs e)
    {
        MemTrimBtn.IsEnabled = false;
        MemResultText.Text = "Trimming...";
        try
        {
            var result = await _manager.TrimNowAsync(ReadMemorySettings());
            MemResultText.Text = _manager.LastMemoryResult.Length > 0 ? _manager.LastMemoryResult : result.Message;
        }
        catch (Exception ex)
        {
            MemResultText.Text = "Couldn't trim: " + ex.Message;
        }
        finally
        {
            MemTrimBtn.IsEnabled = true;
            RefreshMemory();
            RefreshPrograms();
        }
    }

    private async void MemCache_Click(object sender, RoutedEventArgs e)
    {
        MemCacheBtn.IsEnabled = false;
        MemResultText.Text = "Clearing the system cache...";
        try
        {
            var result = await _manager.ClearCacheNowAsync();
            MemResultText.Text = _manager.LastMemoryResult.Length > 0 ? _manager.LastMemoryResult : result.Message;
        }
        catch (Exception ex)
        {
            MemResultText.Text = "Couldn't clear the system cache: " + ex.Message;
        }
        finally
        {
            MemCacheBtn.IsEnabled = PreviewManager.IsAdministrator;
            RefreshMemory();
        }
    }

    private void MemClipboard_Click(object sender, RoutedEventArgs e)
    {
        for (int attempt = 0; attempt < 4; attempt++)
        {
            try
            {
                long held = _clipInfo is { State: 1 } info ? info.Bytes : 0;
                _ = Clipboard?.ClearAsync();
                MemResultText.Text = $"{DateTime.Now:HH:mm:ss}  Clipboard cleared" + (held > 0 ? $" ({MemoryCleaner.FormatSize(held)})." : ".");
                RefreshClipboardEstimate();
                return;
            }
            catch
            {
                System.Threading.Thread.Sleep(60);          // another program has the clipboard open for a moment
            }
        }
        MemResultText.Text = "Couldn't clear the clipboard (another program is using it). Try again.";
    }

    private async void RestartExplorer_Click(object sender, RoutedEventArgs e)
    {
        if (await Dialogs.AskAsync(this, "Restart Windows Explorer",
                "Close and restart Windows Explorer?\n\nThe taskbar and desktop disappear for a moment, and any open File Explorer windows close. Your programs keep running.",
                "Restart", "Cancel") != 0) return;
        MemExplorerBtn.IsEnabled = false;
        MemResultText.Text = "Restarting Windows Explorer...";
        try
        {
            var result = await _manager.RestartExplorerAsync();
            MemResultText.Text = _manager.LastMemoryResult.Length > 0 ? _manager.LastMemoryResult : result.Message;
        }
        catch (Exception ex)
        {
            MemResultText.Text = "Couldn't restart Windows Explorer: " + ex.Message;
        }
        finally
        {
            MemExplorerBtn.IsEnabled = true;
        }
    }

    // ----- Top Programs -----

    private async void RefreshPrograms()
    {
        if (_progBusy) return;
        _progBusy = true;
        try
        {
            var list = await _manager.SampleProgramsAsync(10);
            if (_pageIndex != PageMemory_) return;                 // the page was left while the programs were being read
            _programs = list;
            BuildProgramRows();
            _trimEstimate = await _manager.EstimateTrimAsync(ReadMemorySettings());
            UpdateEstimates();
        }
        catch (Exception ex)
        {
            TopProgsNote.Text = "Couldn't read the programs: " + ex.Message;
        }
        finally
        {
            _progBusy = false;
        }
    }

    /// <summary>One line per program: name, size, trend, and a Trim button.</summary>
    private void BuildProgramRows()
    {
        if (TopProgsHost is null) return;
        TopProgsHost.Children.Clear();
        foreach (var program in _programs)
        {
            string name = program.Name;
            var row = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(86) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var label = new TextBlock
            {
                Text = name + (program.Count > 1 ? $"  ×{program.Count}" : ""),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = IronTheme.Text
            };
            var size = new TextBlock
            {
                Text = MemoryCleaner.FormatMb(program.Bytes),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 0, 14, 0),
                FontWeight = FontWeight.SemiBold
            };
            string trendText = program.Growing ? "▲ growing" : program.Trend;
            var trend = new TextBlock
            {
                Text = trendText,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = program.Growing ? IronTheme.Get("BrushWarn", Brushes.Gray) : IronTheme.Muted,
                FontWeight = program.Growing ? FontWeight.SemiBold : FontWeight.Normal,
                [ToolTip.TipProperty] = program.Growing ? "This program's memory has kept rising for several minutes" : "Compared with about a minute ago"
            };
            var trim = new Button { Content = "Trim", Padding = new Thickness(10, 4, 10, 4), FontSize = 12, Margin = new Thickness(0, 0, 6, 0), [ToolTip.TipProperty] = "Trim this program's memory now" };
            trim.Click += (_, _) => TrimOne(name, trim);
            Grid.SetColumn(size, 1);
            Grid.SetColumn(trend, 2);
            Grid.SetColumn(trim, 3);
            row.Children.Add(label);
            row.Children.Add(size);
            row.Children.Add(trend);
            row.Children.Add(trim);
            TopProgsHost.Children.Add(row);
        }
        TopProgsNote.Text = _programs.Count == 0 ? "Reading programs..." : $"Updated {DateTime.Now:HH:mm:ss}.";
    }

    private async void TrimOne(string name, Button button)
    {
        button.IsEnabled = false;
        MemResultText.Text = "Trimming...";
        try
        {
            var result = await _manager.TrimProgramAsync(name, ReadMemorySettings());
            MemResultText.Text = _manager.LastMemoryResult.Length > 0 ? _manager.LastMemoryResult : result.Message;
        }
        catch (Exception ex)
        {
            MemResultText.Text = "Couldn't trim: " + ex.Message;
        }
        finally
        {
            button.IsEnabled = true;
            RefreshMemory();
            RefreshPrograms();
        }
    }

    /// <summary>"Always start as administrator" can only be changed while running as admin. Otherwise the box is greyed out.</summary>
    private void UpdateAlwaysAdminControls()
    {
        AlwaysAdminBox.IsEnabled = PreviewManager.IsAdministrator;
    }

    /// <summary>The scheduled task couldn't be made after all: untick the box and say why.</summary>
    internal void ShowAdminTaskFailed(string reason)
    {
        AlwaysAdminBox.IsChecked = false;
        _state.AlwaysAdmin = false;
        SetStatus("Couldn't set up starting as administrator: " + reason, false);
    }

    private async void RestartAdmin_Click(object sender, RoutedEventArgs e)
    {
        int choice = await Dialogs.AskAsync(this, "Restart as administrator",
            "Restart EVE-IronWorks-Preview with administrator rights?\n\nWindows will ask you to allow it.\n\nAlways: you only do this once. The app is set to start as administrator every time after that, without asking again (including with Windows). You can turn it off under General.\n\nJust this once: nothing is remembered.\n\nChanges in this window that you haven't saved are lost, so press Save first if you need them. Your EVE clients are not affected.",
            "Always", "Just this once", "Cancel");
        if (choice != 0 && choice != 1) return;
        if (!_manager.RestartAsAdministrator(out string error, always: choice == 0))
        {
            MemResultText.Text = error;
            return;
        }
        _closing = true;                                    // the new copy is starting: close this one without the unsaved-changes question
        App.Shutdown();
    }

    private void OnHotkeyRecording(bool recording) => _manager.SetRecordingHotkey(recording);

    // ---------- duplicate hotkey warnings ----------

    /// <summary>The fixed hotkey boxes on the page (the client-hotkey rows are made as the rows are built).</summary>
    private IEnumerable<HotkeyField> FixedHotkeyBoxes()
    {
        yield return ForwardBox;
        yield return BackBox;
        yield return LoginForwardBox;
        yield return LoginBackBox;
        yield return CharHotkeyBox;
        yield return ProfileHotkeyBox;
        yield return NextProfileBox;
        yield return PrevProfileBox;
        yield return SuspendKeyBox;
        yield return NextDesktopBox;
        yield return PrevDesktopBox;
    }

    /// <summary>Which jump-to keys are live: only the chosen mode's card can be edited; the other is greyed out
    /// but keeps every value, so switching back restores it exactly. The value itself is saved with the profile
    /// through the normal Save/OK flow (TryApply).</summary>
    private void SwitchingMode_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        ApplySwitchingModeUi();
    }

    private void ApplySwitchingModeUi()
    {
        bool clientMode = SwitchingModeBox.SelectedIndex == 1;
        CardSlotKeys.IsEnabled = clientMode;        // Client N keys: live only in Client mode
        CardCharActions.IsEnabled = !clientMode;    // per-character keys: live only in Character mode
    }

    /// <summary>A hotkey was recorded in a box: when another hotkey on this page already uses the same keys, one of them
    /// would silently stop working, so ask before taking it. Covers every source the app binds (characters, client rows,
    /// cycling, profiles, desktops and pause). Two characters sharing one key is allowed in Character mode: it is
    /// reported with an OK button and both are kept.</summary>
    private async void OnHotkeyFieldChanged(HotkeyField field)
    {
        if (_loading) return;
        string key = field.Text;
        if (key.Length == 0) return;
        var conflict = FindHotkeyConflict(field, key);
        if (conflict is null) return;
        string owner = conflict.Value.Owner;

        // character <-> character: legal (the key jumps to whichever of them is logged in), so only say so
        if (ReferenceEquals(field, CharHotkeyBox) && _work.Characters.ContainsKey(owner))
        {
            Log.Debug("HOTKEY", $"'{key}' given to two characters ({owner} and {_currentCharacter}) in the settings window");
            await Dialogs.InfoAsync(this,
                $"'{key}' is already assigned to {owner} too. That's allowed - the key jumps to whichever of them is logged in." +
                $"{Environment.NewLine}{Environment.NewLine}If both are logged in it won't work until you change one.",
                "Same key for two characters");
            return;                                 // both values are kept
        }

        int answer = await Dialogs.AskAsync(this, "Hotkey already used",
            $"'{key}' is already assigned to {owner}.{Environment.NewLine}{Environment.NewLine}Replacing it removes it from {owner}.",
            "Replace", "Cancel");
        if (answer == 0)
        {
            conflict.Value.Clear();
            Log.Debug("HOTKEY", $"'{key}' taken from {owner} in the settings window");
        }
        else
        {
            field.Text = field.TextBeforeRecording;      // put the box back the way it was
        }
    }

    /// <summary>The other hotkey on this page that already uses these keys, with a way to clear it. Null when there isn't one.</summary>
    private (string Owner, Action Clear)? FindHotkeyConflict(HotkeyField field, string key)
    {
        foreach (var (box, owner, other, clear) in HotkeyAssignments())
        {
            if (ReferenceEquals(box, field)) continue;
            if (HotkeyParser.SameKeys(key, other)) return (owner, clear);
        }
        return null;
    }

    /// <summary>Every hotkey the app would bind from this page, with its owner and a way to clear it.</summary>
    private IEnumerable<(HotkeyField? Box, string Owner, string Key, Action Clear)> HotkeyAssignments()
    {
        static (HotkeyField? Box, string Owner, string Key, Action Clear)? One(HotkeyField box, string owner)
        {
            string key = box.Text;
            return key.Length == 0 ? null : (box, owner, key, () => box.Text = "");
        }

        foreach (var entry in new[]
        {
            One(ForwardBox, "Next Client"),
            One(BackBox, "Previous Client"),
            One(LoginForwardBox, "Next Login Screen"),
            One(LoginBackBox, "Previous Login Screen"),
            One(CharHotkeyBox, _currentCharacter ?? ""),
            One(ProfileHotkeyBox, "profile " + _shownProfile),
            One(NextProfileBox, "Next Profile"),
            One(PrevProfileBox, "Previous Profile"),
            One(SuspendKeyBox, "Pause / Resume"),
            One(NextDesktopBox, "Next Desktop"),
            One(PrevDesktopBox, "Previous Desktop")
        })
        {
            if (entry is not null && entry.Value.Owner.Length > 0)
            {
                // only the chosen mode's jump-to keys are registered, so the greyed-out card's keys are not a conflict
                if (ReferenceEquals(entry.Value.Box, CharHotkeyBox) && SwitchingModeBox.SelectedIndex == 1) continue;
                yield return entry.Value;
            }
        }

        if (SwitchingModeBox.SelectedIndex == 1)      // Client mode: the client rows speak, the character entries don't
        {
            for (int i = 0; i < _slotFields.Count; i++)
            {
                var entry = One(_slotFields[i], "Client " + (i + 1));
                if (entry is not null) yield return entry.Value;
            }
        }

        // characters other than the one on screen (its box above speaks for it)
        if (SwitchingModeBox.SelectedIndex != 1)      // Character mode
        {
            foreach (var pair in _work.Characters)
            {
                if (!AppSettings.IsCharacterKey(pair.Key)) continue;
                if (pair.Key.Equals(_currentCharacter ?? "\0", StringComparison.OrdinalIgnoreCase)) continue;
                string key = pair.Value.Hotkey;
                if (key.Length == 0) continue;
                string name = pair.Key;
                yield return (null, name, key, () => _work.Characters[name].Hotkey = "");
            }
        }

        // profile hotkeys other than the one on screen
        foreach (var pair in _profileHotkeys)
        {
            if (pair.Key.Equals(_shownProfile, StringComparison.OrdinalIgnoreCase)) continue;
            if (pair.Value.Length == 0) continue;
            string name = pair.Key;
            yield return (null, "profile " + name, pair.Value, () => _profileHotkeys.Remove(name));
        }

        // the client-hotkey group in use, when a different group is on screen
        var active = _work.FindSlotGroup(_work.ActiveClientHotkeyGroup);
        if (active is not null && !ReferenceEquals(active, _shownSlotGroup))
        {
            foreach (var pair in active.Hotkeys)
            {
                if (!int.TryParse(pair.Key, out int slot) || slot < 1 || pair.Value.Length == 0) continue;
                yield return (null, $"Client {slot} of group “{active.Name}”", pair.Value, () => active.Hotkeys.Remove(pair.Key));
            }
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        JabberHub.Instance.Changed -= JabberChanged;
        HotkeyField.RecordingChanged -= OnHotkeyRecording;
        if (_eveDragging) EveStopDrag();
        _eveDragScrollTimer.Stop();
        _memTimer.Stop();
        _progTimer.Stop();
        base.OnClosed(e);
    }

    // ---------- drop-down hover notes ----------

    /// <summary>Gives each option in a drop-down a hover note, and the drop-down itself the note of the option picked.</summary>
    private static void AddOptionTips(ComboBox box)
    {
        static string? TipOf(object? item) =>
            item is SoundChoice sound ? sound.Tip : OptionTips.TryGetValue(item?.ToString() ?? "", out var tip) ? tip : null;

        box.DropDownOpened += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            foreach (var item in box.Items)
            {
                if (item is not null && box.ContainerFromItem(item) is ComboBoxItem container && TipOf(item) is string tip)
                    ToolTip.SetTip(container, tip);
            }
        }, DispatcherPriority.Loaded);
        box.SelectionChanged += (_, _) => ToolTip.SetTip(box, TipOf(box.SelectedItem));
    }

    // ---------- alert sounds ----------

    private static readonly (string Kind, string Text, string Tip)[] AlertKinds =
    {
        ("attack", "Taking damage", "Incoming damage (or a miss) in the combat log."),
        ("warp-scram", "Warp scrambled / disrupted", "Someone is pointing you."),
        ("warp-bubble", "In a warp bubble", "You're inside a warp disruption field."),
        ("decloak", "Decloaked", "Your cloak dropped."),
        ("cloak-failed", "Cloak failed", "Your cloak couldn't turn on."),
        ("crystal", "Mining crystal broke", "A mining crystal was used up."),
        ("mining", "Mining stopped", "The game says a miner stopped: the hold is full, the rock is gone, or a module turned itself off."),
        ("compression", "Compression done", "Ore was compressed."),
        ("fleet-follow", "Warp follow", "You're following a fleet warp."),
        ("regroup", "Fleet regroup", "Your fleet is regrouping."),
        ("fleet-invite", "Fleet invite", "You were invited to a fleet."),
        ("conversation", "Conversation request", "Someone wants to start a chat."),
        ("intel", "Intel report nearby", "A chat intel report within the jump range below, close to one of your characters."),
        ("killmail", "Kill nearby", "A kill in a system within the jump range set on the intel alert above, close to one of your characters. Every kill counts - blue and NPC losses too.")
    };

    private static bool GetWatch(AppSettings s, string kind) => kind switch
    {
        "attack" => s.LogWatchAttack,
        "warp-scram" => s.LogWatchWarpScram,
        "warp-bubble" => s.LogWatchWarpBubble,
        "decloak" => s.LogWatchDecloak,
        "cloak-failed" => s.LogWatchCloakFailed,
        "crystal" => s.LogWatchCrystalBroke,
        "mining" => s.LogWatchMiningIdle,
        "compression" => s.LogWatchMiningCompression,
        "fleet-follow" => s.LogWatchFleetFollow,
        "regroup" => s.LogWatchFleetRegroup,
        "fleet-invite" => s.LogWatchFleetInvite,
        "conversation" => s.LogWatchConversationInvite,
        "intel" => s.LogWatchIntel,
        "killmail" => s.LogWatchKillmail,
        _ => true
    };

    private static void SetWatch(AppSettings s, string kind, bool on)
    {
        switch (kind)
        {
            case "attack": s.LogWatchAttack = on; break;
            case "warp-scram": s.LogWatchWarpScram = on; break;
            case "warp-bubble": s.LogWatchWarpBubble = on; break;
            case "decloak": s.LogWatchDecloak = on; break;
            case "cloak-failed": s.LogWatchCloakFailed = on; break;
            case "crystal": s.LogWatchCrystalBroke = on; break;
            case "mining": s.LogWatchMiningIdle = on; break;
            case "compression": s.LogWatchMiningCompression = on; break;
            case "fleet-follow": s.LogWatchFleetFollow = on; break;
            case "regroup": s.LogWatchFleetRegroup = on; break;
            case "fleet-invite": s.LogWatchFleetInvite = on; break;
            case "conversation": s.LogWatchConversationInvite = on; break;
            case "intel": s.LogWatchIntel = on; break;
            case "killmail": s.LogWatchKillmail = on; break;
        }
    }

    /// <summary>Fills a sound drop-down and picks the saved sound. sameAsMain: the list for one alert.</summary>
    private static void FillSoundCombo(ComboBox box, bool sameAsMain, string selectedId)
    {
        var choices = SoundLibrary.Choices(sameAsMain);
        string id = selectedId ?? "";
        if (!(sameAsMain && id.Length == 0) && id != SoundLibrary.NoneId) id = SoundLibrary.Normalise(id);
        box.ItemsSource = choices;
        box.SelectedItem = choices.FirstOrDefault(c => c.Id.Equals(id, StringComparison.OrdinalIgnoreCase))
                           ?? choices.First(c => c.Id == (sameAsMain ? "" : SoundLibrary.DefaultId));
    }

    /// <summary>An older profile's custom .wav is copied into the sounds folder, so it shows in the list like any added sound.</summary>
    private static void MoveOldCustomSound(AppSettings s)
    {
        if (!s.NotifySoundName.Equals("Custom", StringComparison.OrdinalIgnoreCase)) return;
        if (File.Exists(s.NotifySoundFile) && SoundLibrary.TryAdd(s.NotifySoundFile, out string id, out _))
            s.NotifySoundName = id;
        else
            s.NotifySoundName = SoundLibrary.DefaultId;
        s.NotifySoundFile = "";
    }

    private void BuildAlertRows(AppSettings s)
    {
        AlertRows.Children.Clear();
        _alertRows.Clear();
        foreach (var (kind, text, tip) in AlertKinds)
        {
            var row = new AlertRow { Kind = kind };
            var grid = new Grid { Margin = new Thickness(0, 0, 0, 4) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Control label;
            row.Enabled = new CheckBox { Content = text, [ToolTip.TipProperty] = tip, IsChecked = GetWatch(s, kind), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0) };
            label = row.Enabled;

            row.Sound = new ComboBox { Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            FillSoundCombo(row.Sound, true, s.AlertSounds.TryGetValue(kind, out var id) ? id : "");
            AddOptionTips(row.Sound);

            row.Volume = new Slider
            {
                Minimum = 0, Maximum = 100, Width = 90, IsSnapToTickEnabled = true, TickFrequency = 5,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), [ToolTip.TipProperty] = "Volume",
                Value = Math.Clamp(s.AlertVolumes.TryGetValue(kind, out int volume) ? volume : s.NotifyVolume, 0, 100)
            };
            var volumeText = new TextBlock { Width = 38, Margin = new Thickness(6, 0, 0, 0), Foreground = IronTheme.Muted, VerticalAlignment = VerticalAlignment.Center, Text = $"{(int)row.Volume.Value}%" };
            var slider = row.Volume;
            slider.ValueChanged += (_, _) => volumeText.Text = $"{(int)slider.Value}%";
            var volumePanel = new StackPanel { Orientation = Orientation.Horizontal };
            volumePanel.Children.Add(row.Volume);
            volumePanel.Children.Add(volumeText);

            var test = new Button { Content = "Test", Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(6, 0, 0, 0), [ToolTip.TipProperty] = "Play this alert's sound" };
            test.Click += (_, _) => TestRowSound(row);

            row.Cooldown = new TextBox
            {
                Width = 56,
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Text = s.CooldownFor(kind).ToString(),
                [ToolTip.TipProperty] = "Cooldown (s). 0 = every time."
            };
            var unit = new TextBlock { Text = "s", Width = 34, Margin = new Thickness(5, 0, 0, 0), Foreground = IronTheme.Muted, VerticalAlignment = VerticalAlignment.Center };
            var cooldownPanel = new StackPanel { Orientation = Orientation.Horizontal };
            cooldownPanel.Children.Add(row.Cooldown);
            cooldownPanel.Children.Add(unit);

            Grid.SetColumn(row.Sound, 1);
            Grid.SetColumn(volumePanel, 2);
            Grid.SetColumn(cooldownPanel, 3);
            Grid.SetColumn(test, 4);
            grid.Children.Add(label);
            grid.Children.Add(row.Sound);
            grid.Children.Add(volumePanel);
            grid.Children.Add(cooldownPanel);
            grid.Children.Add(test);
            AlertRows.Children.Add(grid);
            _alertRows.Add(row);

            // the range controls belong to the intel alert: how many jumps away still counts, and whether
            // the saved Ansiblex bridges are used to work it out
            if (kind == "intel")
            {
                _intelJumpsBox = new TextBox
                {
                    Width = 48,
                    Margin = new Thickness(6, 0, 6, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Text = Math.Clamp(s.IntelAlertMaxJumps, 0, 25).ToString(),
                    [ToolTip.TipProperty] = "0–25 jumps. 0 = only the system your character is in."
                };
                _intelAnsiblexBox = new CheckBox
                {
                    Content = "Ansiblex bridges count as one jump",
                    IsChecked = s.IntelAlertAnsiblexJumps,
                    Margin = new Thickness(14, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    [ToolTip.TipProperty] = "Uses the pairs saved under Ansiblex Network. Off = only stargates are counted."
                };
                var sub = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(27, 0, 0, 8) };
                sub.Children.Add(new TextBlock
                {
                    Text = "Alert up to",
                    Foreground = IronTheme.Muted,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 6, 0)
                });
                sub.Children.Add(_intelJumpsBox);
                sub.Children.Add(new TextBlock
                {
                    Text = "jumps from one of your characters",
                    Foreground = IronTheme.Muted,
                    VerticalAlignment = VerticalAlignment.Center
                });
                sub.Children.Add(_intelAnsiblexBox);
                AlertRows.Children.Add(sub);
            }
        }
    }

    private void ReadAlertRows(AppSettings s)
    {
        s.AlertSounds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        s.AlertVolumes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        s.AlertCooldowns = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        s.AlertCooldownsMigrated = true;
        int main = (int)Math.Round(NotifyVolumeSlider.Value);
        foreach (var row in _alertRows)
        {
            if (row.Enabled is not null) SetWatch(s, row.Kind, row.Enabled.IsChecked == true);
            string id = (row.Sound.SelectedItem as SoundChoice)?.Id ?? "";
            if (id.Length > 0) s.AlertSounds[row.Kind] = id;
            int volume = (int)Math.Round(row.Volume.Value);
            if (volume != main) s.AlertVolumes[row.Kind] = volume;
            if (!int.TryParse((row.Cooldown.Text ?? "").Trim(), out int seconds)) continue;
            s.AlertCooldowns[row.Kind] = seconds;
        }
        if (_intelJumpsBox is not null && int.TryParse((_intelJumpsBox.Text ?? "").Trim(), out int jumps))
            s.IntelAlertMaxJumps = Math.Clamp(jumps, 0, 25);
        if (_intelAnsiblexBox is not null) s.IntelAlertAnsiblexJumps = _intelAnsiblexBox.IsChecked == true;
    }

    /// <summary>A short message for the first alert time that isn't valid, or null when they all are.</summary>
    private string? AlertRowError()
    {
        foreach (var row in _alertRows)
        {
            string name = AlertKinds.First(k => k.Kind == row.Kind).Text;
            if (!InRange(row.Cooldown.Text, 0, 3600, out _)) return name + ": cooldown 0–3600 seconds.";
        }
        if (_intelJumpsBox is not null && !InRange(_intelJumpsBox.Text, 0, 25, out _))
            return "Intel report nearby: 0–25 jumps.";
        return null;
    }

    private string MainSoundId() => (NotifySoundCombo.SelectedItem as SoundChoice)?.Id ?? SoundLibrary.DefaultId;

    private void TestRowSound(AlertRow row)
    {
        string id = (row.Sound.SelectedItem as SoundChoice)?.Id ?? "";
        _manager.TestSound(id.Length == 0 ? MainSoundId() : id, (int)Math.Round(row.Volume.Value));
    }

    private void TestMainSound_Click(object sender, RoutedEventArgs e) =>
        _manager.TestSound(MainSoundId(), (int)Math.Round(NotifyVolumeSlider.Value));

    private async void AddSound_Click(object sender, RoutedEventArgs e)
    {
        var picked = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Add sounds",
            AllowMultiple = true,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Sounds") { Patterns = new[] { "*.wav", "*.mp3", "*.m4a", "*.wma", "*.aac" } },
                new FilePickerFileType("All files") { Patterns = new[] { "*.*" } }
            }
        });
        var fileNames = picked.Select(f => f.TryGetLocalPath()).Where(f => f is not null).Select(f => f!).ToList();
        if (fileNames.Count == 0) return;

        var added = new List<string>();
        var skipped = new List<string>();
        foreach (string file in fileNames)
        {
            // try the file with the same player the alerts use, so a broken one is refused now instead of failing at alert time
            string? reason = NotificationService.ValidateFile(file);
            if (reason is not null)
            {
                skipped.Add(Path.GetFileName(file) + ": " + reason);
                continue;
            }
            if (SoundLibrary.TryAdd(file, out string id, out string error)) added.Add(id);
            else skipped.Add(Path.GetFileName(file) + ": " + error);
        }

        if (added.Count > 0)
        {
            // one file becomes the main sound; several are just added to every list
            string main = added.Count == 1 ? added[0] : MainSoundId();
            var rows = _alertRows.Select(r => (r, (r.Sound.SelectedItem as SoundChoice)?.Id ?? "")).ToList();
            FillSoundCombo(NotifySoundCombo, false, main);
            foreach (var (row, chosen) in rows) FillSoundCombo(row.Sound, true, chosen);
            SetStatus(added.Count == 1 ? "Sound added and set as the main sound." : $"{added.Count} sounds added.", true);
        }
        if (skipped.Count > 0) Dialogs.Info(this, "Skipped:" + Environment.NewLine + string.Join(Environment.NewLine, skipped));
    }

    // ---------- switcher per client ----------

    private void BuildSwitcherClientRows()
    {
        SwitcherClientRows.Children.Clear();
        var clients = _manager.SwitcherClientList();
        if (clients.Count == 0)
        {
            SwitcherClientRows.Children.Add(new TextBlock { Text = "No clients open.", Foreground = IronTheme.Muted, Margin = new Thickness(0, 0, 0, 6) });
            return;
        }
        foreach (var client in clients)
        {
            string key = client.Key;
            var box = new CheckBox
            {
                Content = client.Text,
                IsChecked = client.Disabled,
                IsEnabled = key.Length > 0 && _manager.SwitcherEnabled,
                [ToolTip.TipProperty] = client.Disabled ? "Off for this client." : "On for this client."
            };
            box.Click += (_, _) => _manager.SetClientDisabled(key, box.IsChecked == true);
            SwitcherClientRows.Children.Add(box);
        }
    }

    /// <summary>The tray (or a tick here) changed which clients the switcher leaves alone.</summary>
    internal void FollowDisabledClients(List<string> disabled)
    {
        _state.DisabledClients = new List<string>(disabled);
        Dispatcher.UIThread.Post(new Action(BuildSwitcherClientRows));
    }

    // ---------- performance ----------

    private void LoadPerformance()
    {
        var p = _state.Performance;
        PerfEnabledBox.IsChecked = p.Enabled;
        PerfPlanBox.IsChecked = p.HighPerformancePlan;
        PerfRaiseBox.IsChecked = p.RaiseFrontClient;
        PerfLowerBox.IsChecked = p.LowerBackgroundClients;
        PerfEcoBox.IsChecked = p.EfficiencyBackground;
        PerfFrontCombo.SelectedIndex = p.FrontPriority == "High" ? 1 : 0;
        PerfBackCombo.SelectedIndex = p.BackgroundPriority == "Idle" ? 1 : 0;
        PerfGameBarBox.IsChecked = p.PauseGameBar;
        PerfAdapterBox.IsChecked = p.NoAdapterSleep;
        // changing the network card's power saving needs administrator
        bool admin = PreviewManager.IsAdministrator;
        PerfAdapterBox.IsEnabled = admin;
        PerfAdapterNote.Text = admin ? "Stops Windows switching the network card off to save power." : "Needs the app running as administrator.";
    }

    /// <summary>The tray switched the performance options on or off.</summary>
    internal void FollowPerformance(bool enabled)
    {
        bool clean = StateSnapshot() == _stateBaseline;
        _state.Performance.Enabled = enabled;
        PerfEnabledBox.IsChecked = enabled;
        if (clean) _stateBaseline = StateSnapshot();
    }

    /// <summary>The tray's Disable Intel went on or off: the whole Intel group (settings page, Scanner, Map,
    /// Pings, Jabber) dims to match, and sitting on the Intel settings page when it switches off moves you
    /// to General rather than leaving an inert page open.</summary>
    internal void FollowIntel(bool enabled)
    {
        foreach (var text in _intelNavTexts) text.Opacity = enabled ? 1 : 0.4;
        if (!enabled && _pageIndex == PageIntelSettings_) SelectPage(0);
    }

    // ---------- saved layouts ----------

    private void RefreshLayoutBox(string? select = null)
    {
        var names = _work.Layouts.Select(l => l.Name).ToList();
        LayoutCombo.ItemsSource = names;
        LayoutCombo.SelectedItem = select is not null && names.Contains(select) ? select : names.FirstOrDefault();
    }

    private SavedLayout? SelectedLayout() =>
        LayoutCombo.SelectedItem is string name ? _work.Layouts.FirstOrDefault(l => l.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) : null;

    /// <summary>Layouts use the live thumbnails, so they only work on the profile in use.</summary>
    private bool LayoutsAllowed()
    {
        if (_shownProfile.Equals(_manager.State.ActiveProfile, StringComparison.OrdinalIgnoreCase)) return true;
        Warn("Layouts only work on the profile in use. Press Save first.");
        return false;
    }

    /// <summary>Runs a layout change that is saved straight away, without making the window think there are unsaved changes.</summary>
    private void SavedStraightAway(Action change)
    {
        bool clean = _baseline.TryGetValue(_shownProfile, out var before) && before == ToJson(_work);
        change();
        if (clean) _baseline[_shownProfile] = ToJson(_work);
    }

    private async Task<string?> AskLayoutName(string title, string initial, string current = "")
    {
        string? raw = await PromptWindow.AskAsync(this, title, "Layout name:", initial);
        if (raw is null) return null;
        string name = raw.Trim();
        if (name.Length == 0 || name.Length > 40)
        {
            Warn("Use a name of 1 to 40 characters.");
            return null;
        }
        if (_work.Layouts.Any(l => l.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && !l.Name.Equals(current, StringComparison.OrdinalIgnoreCase)))
        {
            Warn("There's already a layout called \"" + name + "\".");
            return null;
        }
        return name;
    }

    private async void SaveLayout_Click(object sender, RoutedEventArgs e)
    {
        if (!LayoutsAllowed()) return;
        string? name = await AskLayoutName("Save layout", $"Layout {_work.Layouts.Count + 1}");
        if (name is null) return;
        SavedStraightAway(() =>
        {
            _work.Layouts.Add(_manager.CaptureLayout(name));
            _manager.StoreLayouts(_work.Layouts);
        });
        RefreshLayoutBox(name);
        SetStatus($"Layout “{name}” saved.", true);
    }

    private async void UpdateLayout_Click(object sender, RoutedEventArgs e)
    {
        var layout = SelectedLayout();
        if (layout is null || !LayoutsAllowed()) return;
        if (await Dialogs.AskAsync(this, "Update layout", $"Replace “{layout.Name}” with the current order and positions?", "Replace", "Cancel") != 0) return;
        SavedStraightAway(() =>
        {
            int index = _work.Layouts.IndexOf(layout);
            _work.Layouts[index] = _manager.CaptureLayout(layout.Name);
            _manager.StoreLayouts(_work.Layouts);
        });
        RefreshLayoutBox(layout.Name);
        SetStatus($"Layout “{layout.Name}” updated.", true);
    }

    private async void DeleteLayout_Click(object sender, RoutedEventArgs e)
    {
        var layout = SelectedLayout();
        if (layout is null) return;
        if (await Dialogs.AskAsync(this, "Delete layout", $"Delete “{layout.Name}”?", "Delete", "Cancel") != 0) return;
        SavedStraightAway(() =>
        {
            _work.Layouts.Remove(layout);
            if (_shownProfile.Equals(_manager.State.ActiveProfile, StringComparison.OrdinalIgnoreCase)) _manager.StoreLayouts(_work.Layouts);
            else ProfileStore.Save(_shownProfile, _work.Clone());
        });
        RefreshLayoutBox();
        SetStatus($"Layout “{layout.Name}” deleted.", true);
    }

    private void LoadLayout_Click(object sender, RoutedEventArgs e)
    {
        var layout = SelectedLayout();
        if (layout is null || !LayoutsAllowed()) return;
        SavedStraightAway(() =>
        {
            _manager.ApplyLayout(layout);
            _work.ClientOrderMode = layout.ClientOrderMode;
            _work.ClientOrder = new List<string>(layout.ClientOrder);
            _work.SavedAccountSlots = new Dictionary<string, int>(layout.SavedAccountSlots, StringComparer.OrdinalIgnoreCase);
            _work.PositionMode = layout.PositionMode;
            _work.ClientOrderResetPending = false;
            foreach (var pair in layout.Boxes)
            {
                var c = _work.GetOrAddCharacter(pair.Key);
                c.Left = pair.Value.Left;
                c.Top = pair.Value.Top;
                c.Width = pair.Value.Width;
                c.Height = pair.Value.Height;
            }
        });
        _orderLoading = true;
        try
        {
            (layout.ClientOrderMode == AppSettings.OrderManual ? OrderManualRadio :
             layout.ClientOrderMode == AppSettings.OrderSaved ? OrderSavedRadio : OrderAutoRadio).IsChecked = true;
            (layout.PositionMode == AppSettings.ModeClient ? ModeClientRadio : ModeCharacterRadio).IsChecked = true;
        }
        finally { _orderLoading = false; }
        UpdateOrderNote();
        RebuildOrderList();
        UpdateSavedOrderPanel();
        SetStatus($"Layout “{layout.Name}” loaded.", true);
    }

    // ---------- admin (only on the owner's PC) ----------

    private async void OwnerTraceStart_Click(object sender, RoutedEventArgs e)
    {
        if (!AdminAccess.IsOwner) return;
        OwnerTraceStartBtn.IsEnabled = false;
        OwnerTraceStatus.Text = "Starting...";
        string result = await OwnerMemoryTrace.StartAsync();
        if (OwnerMemoryTrace.Running) { SetTraceWarning(false); StartTraceClock(); }
        else
        {
            OwnerTraceStatus.Text = result;
            SetTraceWarning(OwnerMemoryTrace.NeedsClear);
            OwnerTraceStartBtn.IsEnabled = true;
        }
    }

    /// <summary>Shows the trace status in the warning colour while an old Windows recording is blocking a new one.</summary>
    private void SetTraceWarning(bool warn)
    {
        if (warn) OwnerTraceStatus.Foreground = IronTheme.Warn;
        else OwnerTraceStatus.ClearValue(TextBlock.ForegroundProperty);
        if (warn && !OwnerTraceStopBtn.Classes.Contains("primary")) OwnerTraceStopBtn.Classes.Add("primary");
        else if (!warn) OwnerTraceStopBtn.Classes.Remove("primary");
    }

    private DispatcherTimer? _traceClock;

    /// <summary>Counts the trace down on screen, then shows the result once it has saved.</summary>
    private void StartTraceClock()
    {
        _traceClock?.Stop();
        _traceClock = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _traceClock.Tick += (_, _) => TraceClockTick();
        _traceClock.Start();
        TraceClockTick();
    }

    private void TraceClockTick()
    {
        if (OwnerMemoryTrace.Running)
        {
            var elapsed = DateTime.UtcNow - OwnerMemoryTrace.StartedUtc;
            var left = OwnerMemoryTrace.Length - elapsed;
            OwnerTraceStatus.Text = left > TimeSpan.Zero
                ? $"Recording  {elapsed:m\\:ss} / {OwnerMemoryTrace.Length:m\\:ss}   ({Math.Ceiling(left.TotalSeconds):0}s left)"
                : "Saving the trace...";
            OwnerTraceStartBtn.IsEnabled = false;
            return;
        }
        _traceClock?.Stop();
        _traceClock = null;
        OwnerTraceStartBtn.IsEnabled = true;
        OwnerTraceStatus.Text = OwnerMemoryTrace.LastResult.Length > 0 ? OwnerMemoryTrace.LastResult : "Tracing is off.";
    }
    private async void OwnerTraceStop_Click(object sender, RoutedEventArgs e)
    {
        if (!AdminAccess.IsOwner) return;
        OwnerTraceStopBtn.IsEnabled = false;
        OwnerTraceStatus.Text = OwnerMemoryTrace.Running ? "Saving the trace..." : "Clearing...";
        try { OwnerTraceStatus.Text = await OwnerMemoryTrace.StopAsync(); SetTraceWarning(OwnerMemoryTrace.NeedsClear); }
        finally
        {
            OwnerTraceStopBtn.IsEnabled = true;
            if (!OwnerMemoryTrace.Running) { _traceClock?.Stop(); _traceClock = null; OwnerTraceStartBtn.IsEnabled = true; }
        }
    }
    private void OwnerTraceFolder_Click(object sender, RoutedEventArgs e)
    {
        if (!AdminAccess.IsOwner) return;
        string folder = Path.Combine(AppInfo.DataFolder, "memory-traces");
        Directory.CreateDirectory(folder);
        OpenPath(this, folder);
    }
    // ---------- validation ----------

    private bool Fail(int page, string message)
    {
        if (!_quiet)
        {
            SelectPage(page, force: true);
            ExpandCardsOnPage(page);                          // so the field that needs fixing isn't hidden in a collapsed section
            Warn(message);
        }
        return false;
    }

    private static bool InRange(string? text, int min, int max, out int value) =>
        int.TryParse((text ?? "").Trim(), out value) && value >= min && value <= max;

    /// <summary>Checks every field (jumping to the page with a bad value) and writes them into the working copy.</summary>
    private bool TryApply()
    {
        // Appearance, Thumbnails, General
        if (!InRange(WidthBox.Text, 120, 1200, out int width))
            return Fail(PageThumbs_, "Thumbnail width must be 120 to 1200.");
        if (!InRange(HeightBox.Text, 0, 1200, out int height) || (height != 0 && height < 45))
            return Fail(PageThumbs_, "Thumbnail height must be 0 (automatic) or 45 to 1200.");
        if (!InRange(SnapDistBox.Text, 1, 100, out int snap))
            return Fail(PageThumbs_, "Snap distance must be 1 to 100 pixels.");
        if (!InRange(RefreshBox.Text, 500, 10000, out int refresh))
            return Fail(PageClients_, "Scan interval must be 500 to 10000 ms.");

        // Appearance
        if (!InRange(FontSizeBox.Text, 6, 72, out int fontSize))
            return Fail(PageThumbs_, "Font size must be 6 to 72.");
        if (!InRange(OffsetXBox.Text, -300, 300, out int offsetX) || !InRange(OffsetYBox.Text, -300, 300, out int offsetY))
            return Fail(PageThumbs_, "Text offsets must be between -300 and 300 pixels.");
        if (!InRange(ActiveWidthBox.Text, 1, 20, out int activeWidth) || !InRange(InactiveWidthBox.Text, 1, 20, out int inactiveWidth))
            return Fail(PageThumbs_, "Border widths must be 1 to 20 pixels.");
        if (!LabelColourBox.IsValid || !LabelBgBox.IsValid || !ColourBox.IsValid || !InactiveColourBox.IsValid)
            return Fail(PageThumbs_, "One of the colours isn't valid. Use the Pick button, or type something like #F97316.");

        // Thumbnails / clients
        if (!InRange(HideDelayBox.Text, 0, 5000, out int hideDelay))
            return Fail(PageThumbs_, "The hide delay must be 0 to 5000 ms.");
        if (!InRange(AutoMinDelayBox.Text, 0, 600, out int minDelay))
            return Fail(PageClients_, "The minimise delay must be 0 to 600 seconds.");

        // Hotkeys
        if (!ForwardBox.IsValid || !BackBox.IsValid || !LoginForwardBox.IsValid || !LoginBackBox.IsValid || _slotFields.Any(f => !f.IsValid))
            return Fail(PageHotkeys_, "One of the hotkeys isn't supported. Click the box and press the keys again, or use ✕ to clear it.");
        if (!ProfileHotkeyBox.IsValid || !NextProfileBox.IsValid || !PrevProfileBox.IsValid)
            return Fail(PageHotkeys_, "A profile hotkey isn't supported. Press the keys again, or clear it with ✕.");
        if (!SuspendKeyBox.IsValid || !NextDesktopBox.IsValid || !PrevDesktopBox.IsValid)
            return Fail(PageHotkeys_, "One of the other hotkeys isn't supported. Press the keys again, or clear it with ✕.");

        // Thumbnail group: the characters typed in its lines
        if (!CommitThumbRows(true)) return false;

        // Memory cleaner
        if (!InRange(MemTrimMinutesBox.Text, 1, 1440, out _) || !InRange(MemCacheMinutesBox.Text, 1, 1440, out _))
            return Fail(PageMemory_, "The minutes for automatic memory cleaning must be 1 to 1440.");
        if (!InRange(MemTrimPercentBox.Text, 50, 99, out _) || !InRange(MemCachePercentBox.Text, 50, 99, out _))
            return Fail(PageMemory_, "The memory-use limits must be 50 to 99 percent.");

        // Notifications
        if (AlertRowError() is string alertError)
            return Fail(PageAlerts_, alertError);
        if (!InRange(NotifySecondsBox.Text, 1, 120, out int flashSeconds))
            return Fail(PageAlerts_, "The flash time must be 1 to 120 seconds.");
        if (!double.TryParse((SoundGapBox.Text ?? "").Trim().Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double soundGap) ||
            soundGap < 0 || soundGap > 30)
            return Fail(PageAlerts_, "The same-alert sound gap must be 0 to 30 seconds.");
        if (!NotifyColourBox.IsValid)
            return Fail(PageThumbs_, "The flash colour isn't valid. Use the Pick button, or type something like #F87171.");

        // Characters
        if (!CommitCharacter())
        {
            if (!_quiet)
            {
                SelectPage(_charFailPage);
                ExpandCardsOnPage(_charFailPage);
            }
            return false;
        }

        _work.PositionMode = ModeClientRadio.IsChecked == true ? AppSettings.ModeClient : AppSettings.ModeCharacter;
        _work.ClientOrderMode = ModeOfRadios(OrderManualRadio.IsChecked == true, OrderSavedRadio.IsChecked == true);
        _work.NewCharactersInheritPosition = InheritBox.IsChecked == true;
        _work.StackDirection = StackDirectionBox.SelectedIndex == 1 ? "Across" : "Down";
        _work.SameSizeForAll = SameSizeBox.IsChecked == true;
        _work.PreviewWidth = width;
        _work.PreviewHeight = height;
        _work.ThumbnailsClickable = ClickableBox.IsChecked == true;
        _work.LoginScreensClickable = LoginClickableBox.IsChecked == true;
        _work.LockPositions = LockBox.IsChecked == true;
        _work.SnapEnabled = SnapBox.IsChecked == true;
        _work.AlwaysOnTop = OnTopBox.IsChecked == true;
        _work.SnapDistance = snap;
        _work.RefreshMilliseconds = refresh;

        _work.ThumbnailOpacityPercent = (int)Math.Round(OpacitySlider.Value);
        _work.ShowLabels = LabelsBox.IsChecked == true;
        _work.LabelFontName = FontBox.SelectedItem as string ?? "Segoe UI";
        _work.LabelFontSize = fontSize;
        _work.LabelBold = BoldBox.IsChecked == true;
        _work.DefaultLabelColourHex = LabelColourBox.Hex.Length > 0 ? LabelColourBox.Hex : "#FFFFFF";
        _work.LabelOpacityPercent = (int)Math.Round(LabelOpacitySlider.Value);
        _work.LabelBackgroundHex = LabelBgBox.Hex.Length > 0 ? LabelBgBox.Hex : "#0C0C0E";
        _work.LabelBackgroundOpacityPercent = (int)Math.Round(LabelBgOpacitySlider.Value);
        _work.LabelPosition = LabelPositionBox.SelectedItem as string ?? "TopLeft";
        _work.LabelOffsetX = offsetX;
        _work.LabelOffsetY = offsetY;
        _work.HighlightActive = HighlightBox.IsChecked == true;
        _work.ActiveBorderHex = ColourBox.Hex.Length > 0 ? ColourBox.Hex : "#F97316";
        _work.ActiveBorderWidth = activeWidth;
        _work.ActiveBorderStyle = ActiveStyleBox.SelectedItem as string ?? "Solid";
        _work.ShowInactiveBorder = InactiveBox.IsChecked == true;
        _work.InactiveBorderHex = InactiveColourBox.Hex.Length > 0 ? InactiveColourBox.Hex : "#6F6F7D";
        _work.InactiveBorderWidth = inactiveWidth;
        _work.InactiveBorderStyle = InactiveStyleBox.SelectedItem as string ?? "Solid";

        _work.ShowLoginScreens = LoginScreensBox.IsChecked == true;
        _work.HideActiveThumbnail = HideActiveBox.IsChecked == true;
        _work.HideWhenEveNotFocused = HideUnfocusedBox.IsChecked == true;
        _work.HideDelayMs = hideDelay;

        _work.CycleForwardHotkey = ForwardBox.Text;
        _work.CycleBackHotkey = BackBox.Text;
        _work.CycleLoginForwardHotkey = LoginForwardBox.Text;
        _work.CycleLoginBackHotkey = LoginBackBox.Text;
        _work.CycleIncludeLoginScreens = CycleLoginBox.IsChecked == true;
        _work.HotkeysOnlyInEve = HotkeysOnlyEveBox.IsChecked == true;
        _work.HotkeyPassThrough = PassThroughBox.IsChecked == true;
        _work.HotkeysInConfig = HotkeysInConfigBox.IsChecked == true;
        _work.SwitchingMode = SwitchingModeBox.SelectedIndex == 1 ? AppSettings.ModeClient : AppSettings.ModeCharacter;
        CommitSlotGroup();

        _work.AutoMinimiseInactive = AutoMinBox.IsChecked == true;
        _work.AutoMinimiseKeepLastActive = KeepLastBox.IsChecked == true;
        _work.AutoMinimiseOnStart = MinOnStartBox.IsChecked == true;
        _work.AutoMinimiseDelaySeconds = minDelay;

        _work.NotificationsEnabled = NotifyEnabledBox.IsChecked == true;
        _work.NotifySkipActiveClient = NotifySkipActiveBox.IsChecked == true;
        _work.NotifyFlashBorder = NotifyFlashBox.IsChecked == true;
        _work.NotifyBorderHex = NotifyColourBox.Hex.Length > 0 ? NotifyColourBox.Hex : "#F87171";
        _work.NotifyBorderSeconds = flashSeconds;
        _work.AlertSoundGapSeconds = Math.Round(soundGap, 2);
        _work.NotifyToast = NotifyToastBox.IsChecked == true;
        _work.NotifySound = NotifySoundBox.IsChecked == true;
        _work.NotifySoundName = (NotifySoundCombo.SelectedItem as SoundChoice)?.Id ?? SoundLibrary.DefaultId;
        _work.NotifyVolume = (int)Math.Round(NotifyVolumeSlider.Value);
        _work.NotifySpeak = NotifySpeakBox.IsChecked == true;

        _work.LogMonitoringEnabled = NotifyEnabledBox.IsChecked == true || LogSystemBox.IsChecked == true;   // alerts on = log monitoring on
        _work.LogPollMilliseconds = 250;
        _work.GameLogFolder = (GameFolderBox.Text ?? "").Trim();
        _work.ChatLogFolder = (ChatFolderBox.Text ?? "").Trim();
        ReadAlertRows(_work);
        var channels = ReadChannels();
        if (channels.Any(c => c.Length > 100 || c.Contains('/') || c.Contains('\\')))
            return Fail(PageIntelSettings_, "Each Intel channel must be 1 to 100 characters and can't contain a path separator.");
        _work.IntelChannels = channels.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        _work.IntelChannelsMigrated = true;
        ReadIntelImport(_work);
        _work.ShowSystemName = LogSystemBox.IsChecked == true;

        // drop per-character entries that hold nothing (saved positions of "[client N]" entries are kept)
        foreach (string key in _work.Characters.Keys.ToList())
        {
            var c = _work.Characters[key];
            bool empty = c.Width == 0 && c.Height == 0 && c.Label.Length == 0 && c.LabelColourHex.Length == 0 && c.LabelSize == 0 && c.LabelOpacityPercent == 0 &&
                         c.Hotkey.Length == 0 && c.Left is null && c.Top is null &&
                         !c.Hidden && !c.ExcludeFromCycling && !c.NeverMinimise && !c.MinimiseOnLeave &&
                         c.ActivateAction == "None";
            if (empty) _work.Characters.Remove(key);
        }
        return true;
    }
}





