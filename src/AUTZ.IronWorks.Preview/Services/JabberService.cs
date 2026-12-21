using System.Globalization;
using System.IO;
using System.Reactive.Linq;
using XmppDotNet;
using XmppDotNet.Transport.Socket;
using XmppDotNet.Extensions.Client.Presence;
using XmppDotNet.Xmpp;
using XmppDotNet.Xmpp.Base;
using XmppDotNet.Xmpp.MessageCarbons;
using System.Net.Security;
using System.Runtime.InteropServices;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using AUTZ.IronWorks.Preview.Core;
namespace AUTZ.IronWorks.Preview.Services;
internal sealed record JabberPing(DateTime Time, string Sender, string Channel, string Body, bool Read = false);
// Month is the yyyy-MM of the report itself, so saved counts can be recognised as last month's.
internal sealed record ParticipationStats(int Strat, int Pct, string LastPap, string Month = "");
internal sealed record JabberContact(string Jid, string Name, bool Online, string Group = "Contacts");
internal sealed record JabberChatMessage(DateTime Time, string Peer, string Body, bool Outgoing = false, string Author = "");
internal sealed class JabberConfig
{
    public string Login { get; set; } = "";
    public string Resource { get; set; } = "";
    public bool RememberPassword { get; set; } = true;
    public bool AutoConnect { get; set; }
    /// <summary>Windows balloons for incoming Jabber pings. Off until the user asks for them.</summary>
    public bool Notify { get; set; } = false;
    /// <summary>Jabber rooms shown as tabs when the chat window opens.</summary>
    public List<string> Tabs { get; set; } = new();
    /// <summary>Friendly room names, so channel labels never show a full JID.</summary>
    public Dictionary<string, string> RoomNames { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Contacts removed from the dropdown; the server roster must not add them back.</summary>
    public List<string> HiddenContacts { get; set; } = new();
    public string PasswordProtected { get; set; } = "";
}
internal sealed class JabberService : IDisposable
{
    private static readonly string Folder = Path.Combine(AppInfo.DataFolder, "jabber");
    private static readonly string ConfigFile = Path.Combine(Folder, "config.json");
    private static readonly string HistoryFile = Path.Combine(Folder, "history.json");
    private static readonly string ParticipationFile = Path.Combine(Folder, "participation.json");
    public ParticipationStats? Participation { get; private set; }
    public DateTime ParticipationAt => _participationAt;
    public bool IsConnected => Status == "Connected";
    /// <summary>True while the first connection or an automatic reconnect is still in progress.</summary>
    public bool IsBusy => Status is "Connecting..." or "Reconnecting...";
    /// <summary>✔ connected, … while connecting or reconnecting, ✖ when the connection is really down.</summary>
    public string StatusGlyph => IsConnected ? "\u2714" : IsBusy ? "\u2026" : "\u2716";
    private static readonly System.Text.RegularExpressions.Regex MonthPattern = new(
        @"(?im)^[ \t]*(?:->[ \t]*)?This\s+Month\s*:(?<v>[^\r\n]*)$");
    private static readonly System.Text.RegularExpressions.Regex StrCount = new(@"(?i)(\d+)\s*STR\b");
    private static readonly System.Text.RegularExpressions.Regex PctCount = new(@"(?i)(\d+)\s*PCT\b");
    private static readonly System.Text.RegularExpressions.Regex LastPattern = new(
        @"(?im)^\s*(?:->\s*)?Last\s+strat[- ](?:op|pap)\s*:\s*(.+?)\s*$");
    private static readonly System.Text.RegularExpressions.Regex DatePattern = new(
        @"(?i)\b(?:Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Sept|Oct|Nov|Dec)[a-z]*\s+\d{1,2}\b");
    private static readonly System.Text.RegularExpressions.Regex BroadcastPattern = new(
        @"(?im)\bthis\s+was\s+(?:an?\s+)?(?:[\w-]+\s+)*broadcast\s+from\b",
        System.Text.RegularExpressions.RegexOptions.Compiled);
    private DateTime _participationAt = DateTime.MinValue;
    private string? _latestAccountInfo;
    private bool ReadParticipation(string body, DateTime receivedAt)
    {
        // Only account reports are authoritative; fleet broadcasts must never change PAP totals.
        if (!body.Contains("This Month", StringComparison.OrdinalIgnoreCase))
        {
            if (body.Contains("Account Info", StringComparison.OrdinalIgnoreCase))
                Log.Write("Jabber PAPs: Account Info received from directorbot but it has no 'This Month' participation line.");
            return false;
        }
        var counts = MonthPattern.Match(body);
        var strHit = counts.Success ? StrCount.Match(counts.Groups["v"].Value) : System.Text.RegularExpressions.Match.Empty;
        var pctHit = counts.Success ? PctCount.Match(counts.Groups["v"].Value) : System.Text.RegularExpressions.Match.Empty;
        int strat = 0, pct = 0;
        // Accept either count missing (treated as 0) so a month with only STR or only PCT still reads.
        if (!counts.Success || (!strHit.Success && !pctHit.Success) ||
            (strHit.Success && !int.TryParse(strHit.Groups[1].Value, out strat)) ||
            (pctHit.Success && !int.TryParse(pctHit.Groups[1].Value, out pct)))
        {
            Log.Write("Jabber PAPs: 'This Month' line found but the STR/PCT counts were not recognised.");
            return false;
        }
        if (receivedAt <= _participationAt) return true;
        var last = LastPattern.Match(body);
        var date = last.Success ? DatePattern.Match(last.Groups[1].Value) : System.Text.RegularExpressions.Match.Empty;
        string lastText = date.Success ? date.Value : "--";
        Log.Debug("JABBER", $"participation parsed: STR={strat} PCT={pct} last={lastText}");
        Participation = new ParticipationStats(strat, pct, lastText, receivedAt.ToString("yyyy-MM", CultureInfo.InvariantCulture));
        _participationAt = receivedAt;
        _latestAccountInfo = body;
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(ParticipationFile, JsonSerializer.Serialize(Participation));
            File.WriteAllText(Path.Combine(Folder, "latest-account-info.json"),
                JsonSerializer.Serialize(new AccountInfoCache(receivedAt, body)));
        }
        catch (Exception ex) { Log.Debug("JABBER", "participation save failed: " + ex.GetType().Name); }
        Log.Debug("JABBER", "participation report updated from received account info");
        try { Changed?.Invoke(); } catch { }
        return true;
    }
    private sealed record AccountInfoCache(DateTime ReceivedAt, string Body);
    public void RefreshParticipation()
    {
        // Refresh only locally available account information. Never send a directorbot command.
        AccountInfoCache? cached = null;
        try
        {
            string path = Path.Combine(Folder, "latest-account-info.json");
            if (File.Exists(path)) cached = JsonSerializer.Deserialize<AccountInfoCache>(File.ReadAllText(path));
        }
        catch { }
        var messages = Chats.Where(x => !x.Outgoing &&
            x.Peer.Split('@')[0].Equals("directorbot", StringComparison.OrdinalIgnoreCase) &&
            x.Body.Contains("Participation", StringComparison.OrdinalIgnoreCase))
            .Select(x => new AccountInfoCache(x.Time, x.Body));
        var latest = messages.Concat(cached is null ? Array.Empty<AccountInfoCache>() : new[] { cached })
            .OrderByDescending(x => x.ReceivedAt).FirstOrDefault();
        if (latest is not null) ReadParticipation(latest.Body, latest.ReceivedAt);
        else Log.Write("Jabber PAPs: no Account Info received or saved by IronWorks. The server archive is not available through this reader.");
        try { Changed?.Invoke(); } catch { }
    }

    private const string DirectorBotJid = "directorbot@goonfleet.com";
    public static readonly TimeSpan ParticipationRequestCooldown = TimeSpan.FromSeconds(60);
    private DateTime _lastParticipationRequest = DateTime.MinValue;
    /// <summary>Time left before another manual !me may be sent to directorbot.</summary>
    public TimeSpan ParticipationRequestCooldownRemaining
    {
        get
        {
            lock (_gate)
            {
                var remaining = ParticipationRequestCooldown - (DateTime.UtcNow - _lastParticipationRequest);
                return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
            }
        }
    }
    // Manual refresh only. Shows the saved report straight away, then asks directorbot for fresh Account Info
    // with "!me". The reply comes back through the normal directorbot path or a carbon copy, and ReadParticipation
    // updates the header. Rate limited to once a minute so repeated clicks can never spam the bot.
    // Returns false when no request was sent.
    public async Task<bool> RequestParticipationAsync()
    {
        RefreshParticipation();
        if (!IsConnected) return false;
        DateTime sentAt = DateTime.UtcNow;
        lock (_gate)
        {
            if (sentAt - _lastParticipationRequest < ParticipationRequestCooldown) return false;
            _lastParticipationRequest = sentAt;
        }
        try
        {
            await SendChat(DirectorBotJid, "!me");
            Log.Debug("JABBER", "manual !me sent to directorbot");
            return true;
        }
        catch
        {
            lock (_gate) _lastParticipationRequest = DateTime.MinValue;
            throw;
        }
    }

    private CancellationTokenSource _stop = new();
    private Task? _runner;
    private int _generation;      // identifies the current session, so an old runner can't change the live status
    private string _sessionPassword = "";
    private readonly object _gate = new();
    private List<JabberPing> _history = new();
    private static readonly TimeSpan BroadcastDedupeWindow = TimeSpan.FromMinutes(5);
    private const int BroadcastDedupeLimit = 200;
    private readonly Dictionary<string, DateTime> _recentBroadcasts = new(StringComparer.Ordinal);
    private static readonly TimeSpan ChatDedupeWindow = TimeSpan.FromSeconds(5);
    private const int ChatDedupeLimit = 200;
    private readonly Dictionary<string, DateTime> _recentChats = new(StringComparer.Ordinal);
    private List<JabberChatMessage> _chats = new();
    // A replayed room line (the server sends the last messages again every time we join) can carry the server's time, which differs
    // from the time we stored when the same line arrived live. A replay is matched to the saved line within this window, and each saved
    // line can be matched once per replay batch, so two real identical lines are still both kept.
    private static readonly TimeSpan ReplayTolerance = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan ReplayBatchGap = TimeSpan.FromSeconds(30);
    private readonly HashSet<JabberChatMessage> _replayMatched = new(ReferenceEqualityComparer.Instance);
    private DateTime _replayLastAt = DateTime.MinValue;
    private long _chatRevision = 1;                         // bumped whenever the saved chat list changes
    private readonly Dictionary<string,JabberContact> _contacts = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _rooms = new(StringComparer.OrdinalIgnoreCase);
    private static readonly string ChatFile = Path.Combine(Folder, "chats.json");
    private static readonly string ContactsFile = Path.Combine(Folder, "contacts.json");
    private static readonly string RoomsFile = Path.Combine(Folder, "rooms.json");
    public IReadOnlyList<JabberContact> Contacts { get { lock (_gate) return _contacts.Values.OrderBy(x => x.Name).ToArray(); } }
    private void ReadRoster(string xml)
    {
        try
        {
            var document = System.Xml.Linq.XElement.Parse(xml);
            var query = document.Descendants().FirstOrDefault(x => x.Name.LocalName == "query" && x.Name.NamespaceName == "jabber:iq:roster");
            if (query is null) { Log.Debug("JABBER", "roster response did not contain roster query"); return; }
            var received = new Dictionary<string,JabberContact>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in query.Elements().Where(x => x.Name.LocalName == "item"))
            {
                string jid = ((string?)item.Attribute("jid") ?? "").Trim();
                if (!jid.Contains('@') || (string?)item.Attribute("subscription") == "remove") continue;
                if (Config.HiddenContacts.Any(x => x.Equals(jid, StringComparison.OrdinalIgnoreCase))) continue;
                string name = ((string?)item.Attribute("name") ?? "").Trim();
                if (name.Length == 0) name = jid.Split('@')[0];
                string group = item.Elements().FirstOrDefault(x => x.Name.LocalName == "group")?.Value?.Trim() ?? "Contacts";
                if (group.Length == 0) group = "Contacts";
                received[jid] = new JabberContact(jid, name, false, group);
            }
            lock (_gate)
            {
                // The server roster is authoritative. Preserve the last known presence while updating it.
                foreach (var contact in received.Values)
                    _contacts[contact.Jid] = contact with { Online = _contacts.TryGetValue(contact.Jid, out var old) && old.Online };
            }
            SaveChatData(); ChatChanged?.Invoke();
            Log.Debug("JABBER", "roster loaded: " + received.Count + " contacts");
        }
        catch (Exception ex) { Log.Debug("JABBER", "roster parsing failed: " + ex.GetType().Name); }
    }
    private void ReadPresence(System.Xml.Linq.XElement presence)
    {
        string jid = ((string?)presence.Attribute("from") ?? "").Split('/')[0];
        if (jid.Length == 0) return;
        bool online = !string.Equals((string?)presence.Attribute("type"), "unavailable", StringComparison.OrdinalIgnoreCase);
        lock (_gate)
        {
            if (!_contacts.TryGetValue(jid, out var contact)) return;
            _contacts[jid] = contact with { Online = online };
        }
        ChatChanged?.Invoke();
    }

    public IReadOnlyList<string> Rooms { get { lock (_gate) return _rooms.OrderBy(x => x).ToArray(); } }
    private readonly Dictionary<string,string> _roomTopics = new(StringComparer.OrdinalIgnoreCase);
    private static readonly string TopicsFile = Path.Combine(Folder, "topics.json");
    public string RoomTopic(string room) { lock (_gate) return _roomTopics.TryGetValue(room, out var topic) ? topic : ""; }
    public string RoomName(string jid)
    {
        lock (_gate)
        {
            foreach (var pair in Config.RoomNames)
                if (pair.Key.Equals(jid, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(pair.Value))
                    return pair.Value.Trim();
        }
        return "";
    }
    /// <summary>Remembers a friendly room name quietly: this must not re-trigger a chat refresh.</summary>
    public void RememberRoomName(string jid, string name)
    {
        if (string.IsNullOrWhiteSpace(jid) || string.IsNullOrWhiteSpace(name)) return;
        lock (_gate)
        {
            if (Config.RoomNames.TryGetValue(jid, out var old) &&
                old.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase)) return;
            Config.RoomNames[jid] = name.Trim();
        }
        try { SaveConfigFile(); }
        catch (Exception ex) { Log.Debug("JABBER", "room name save failed: " + ex.GetType().Name); }
    }
    private void ReadRoomTopic(System.Xml.Linq.XElement message)
    {
        string room = ((string?)message.Attribute("from") ?? "").Split('/')[0];
        if (room.Length == 0) return;
        var subject = message.Elements().FirstOrDefault(x => x.Name.LocalName == "subject");
        if (subject is null) return;
        lock (_gate) _roomTopics[room] = subject.Value;
        SaveChatData();
        try { ChatChanged?.Invoke(); } catch { }
    }

    private void SaveChatData()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            lock (_gate)
            {
                File.WriteAllText(ChatFile, JsonSerializer.Serialize(_chats));
                File.WriteAllText(ContactsFile, JsonSerializer.Serialize(_contacts.Values.ToArray()));
                File.WriteAllText(RoomsFile, JsonSerializer.Serialize(_rooms.ToArray()));
                File.WriteAllText(TopicsFile, JsonSerializer.Serialize(_roomTopics));
            }
        }
        catch (Exception ex) { Log.Debug("JABBER", "chat save error=" + ex.GetType().Name); }
    }
    public void AddContact(string jid)
    {
        jid = jid.Trim(); if (!jid.Contains('@')) throw new InvalidOperationException("Enter a full Jabber address.");
        bool unhidden = Config.HiddenContacts.RemoveAll(x => x.Equals(jid, StringComparison.OrdinalIgnoreCase)) > 0;
        lock (_gate) _contacts.TryAdd(jid, new JabberContact(jid, jid.Split('@')[0], false));
        if (unhidden) { try { SaveConfigFile(); } catch { } }
        SaveChatData(); ChatChanged?.Invoke();
    }
    public async Task JoinRoom(string room)
    {
        room = room.Trim(); if (!room.Contains('@')) throw new InvalidOperationException("Enter a full room address.");
        lock (_gate) _rooms.Add(room);
        SaveChatData(); ChatChanged?.Invoke();
        await JoinRoomPresence(room);
    }
    private async Task JoinRoomPresence(string room)
    {
        XmppDotNet.XmppClient? client; lock (_connectionGate) client = _client;
        if (client is null || !IsConnected) return;
        string nickname = Config.Login.Split('@')[0];
        await client.SendAsync(new XmppDotNet.Xmpp.Client.Presence { To = room + "/" + nickname });
    }
    /// <summary>Removes a room locally and tells the server, so it is not re-joined after the next reconnect.</summary>
    public async Task LeaveRoom(string room)
    {
        room = room.Trim();
        if (room.Length == 0) return;
        XmppDotNet.XmppClient? client; lock (_connectionGate) client = _client;
        if (client is not null && IsConnected)
        {
            try
            {
                string nickname = Config.Login.Split('@')[0];
                await client.SendAsync(new XmppDotNet.Xmpp.Client.Presence
                {
                    To = room + "/" + nickname,
                    Type = PresenceType.Unavailable
                });
            }
            catch (Exception ex) { Log.Debug("JABBER", "leave room presence failed: " + ex.GetType().Name); }
        }
        lock (_gate) { _rooms.Remove(room); _roomTopics.Remove(room); }
        SaveChatData(); ChatChanged?.Invoke();
        Log.Debug("JABBER", "room removed; " + _rooms.Count + " rooms remain");
    }
    /// <summary>Removes a contact from the dropdown and remembers it, so the server roster doesn't add it back.</summary>
    public void RemoveContact(string jid)
    {
        jid = jid.Trim();
        if (jid.Length == 0) return;
        bool removed;
        lock (_gate) removed = _contacts.Remove(jid);
        if (!Config.HiddenContacts.Any(x => x.Equals(jid, StringComparison.OrdinalIgnoreCase)))
            Config.HiddenContacts.Add(jid);
        try { SaveConfigFile(); } catch (Exception ex) { Log.Debug("JABBER", "hidden contact save failed: " + ex.GetType().Name); }
        if (!removed) return;
        SaveChatData(); ChatChanged?.Invoke();
        Log.Debug("JABBER", "contact removed");
    }
    public async Task SendRoom(string room, string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return;
        XmppDotNet.XmppClient? client; lock (_connectionGate) client = _client;
        if (client is null || !IsConnected) throw new InvalidOperationException("Jabber is disconnected.");
        await client.SendAsync(new XmppDotNet.Xmpp.Client.Message { To = room, Type = MessageType.GroupChat, Body = body });
        lock (_gate) { _chats.Add(new JabberChatMessage(DateTime.Now, room, body, true)); _chatRevision++; TrimChats(); }
        SaveChatData(); ChatChanged?.Invoke();
    }
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    public event Action? ChatChanged;
    public IReadOnlyList<JabberChatMessage> Chats { get { lock (_gate) return _chats.ToArray(); } }
    /// <summary>Changes when the saved chat list changes; roster, topic and status events leave it alone.</summary>
    public long ChatRevision { get { lock (_gate) return _chatRevision; } }
    public async Task SendChat(string peer, string body)
    {
        peer = peer.Trim();
        if (!peer.Contains('@') || peer.Any(c => char.IsWhiteSpace(c) || c == '<' || c == '>' || c == '\'' || c == '"'))
            throw new InvalidOperationException("Enter a full Jabber address (name@domain).");
        if (string.IsNullOrWhiteSpace(body)) return;
        XmppDotNet.XmppClient? client;
        lock (_connectionGate) client = _client;
        if (client is null || !IsConnected) throw new InvalidOperationException("Jabber is disconnected.");
        await client.SendAsync(new XmppDotNet.Xmpp.Client.Message
        {
            To = peer,
            Type = MessageType.Chat,
            Body = body
        });
        lock (_gate) { _chats.Add(new JabberChatMessage(DateTime.Now, peer, body, true)); _chatRevision++; TrimChats(); }
        SaveChatData(); ChatChanged?.Invoke();
    }
    private void TrimChats()
    {
        if (_chats.Count <= 1000) return;
        _chats.RemoveRange(0, _chats.Count - 1000);
        _chatRevision++;
    }
    public JabberConfig Config { get; private set; } = new();
    private readonly object _statusGate = new();
    private string _status = "Disconnected";
    public string Status { get { lock (_statusGate) return _status; } }
    public event Action? Changed;
    public event Action<JabberPing>? Received;
    public IReadOnlyList<JabberPing> History { get { lock (_gate) return _history.ToArray(); } }
    public JabberService()
    {
        try { if (File.Exists(ChatFile)) _chats.AddRange(JsonSerializer.Deserialize<List<JabberChatMessage>>(File.ReadAllText(ChatFile)) ?? new()); } catch { }
        try { if (File.Exists(ContactsFile)) foreach (var c in JsonSerializer.Deserialize<List<JabberContact>>(File.ReadAllText(ContactsFile)) ?? new()) _contacts[c.Jid] = c; } catch { }
        try { if (File.Exists(RoomsFile)) foreach (var room in JsonSerializer.Deserialize<List<string>>(File.ReadAllText(RoomsFile)) ?? new()) _rooms.Add(room); } catch { }
        try { if (File.Exists(TopicsFile)) foreach (var pair in JsonSerializer.Deserialize<Dictionary<string,string>>(File.ReadAllText(TopicsFile)) ?? new()) _roomTopics[pair.Key] = pair.Value; } catch { }
        try { if (File.Exists(ConfigFile)) Config = JsonSerializer.Deserialize<JabberConfig>(File.ReadAllText(ConfigFile)) ?? new(); } catch { }
        Config.RoomNames ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Config.HiddenContacts ??= new List<string>();
        try { if (File.Exists(HistoryFile)) _history = JsonSerializer.Deserialize<List<JabberPing>>(File.ReadAllText(HistoryFile)) ?? new(); } catch { }
        PruneChats();
        PruneHistory();
        try { if (File.Exists(ParticipationFile)) Participation = JsonSerializer.Deserialize<ParticipationStats>(File.ReadAllText(ParticipationFile)); } catch { }
        try
        {
            string path = Path.Combine(Folder, "latest-account-info.json");
            if (File.Exists(path))
            {
                var saved = JsonSerializer.Deserialize<AccountInfoCache>(File.ReadAllText(path));
                if (saved is not null) ReadParticipation(saved.Body, saved.ReceivedAt);
            }
        }
        catch { }

        if (Config.AutoConnect) Connect();
    }
    private void SaveConfigFile()
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(ConfigFile, JsonSerializer.Serialize(Config));
    }
    public void Save(JabberConfig config, string? password)
    {
        if (password is { Length: > 0 }) _sessionPassword = password;
        config.PasswordProtected = config.RememberPassword
            ? (password is { Length: > 0 }
                ? Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(password), null, DataProtectionScope.CurrentUser))
                : Config.PasswordProtected)
            : "";
        config.RoomNames ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in Config.RoomNames) config.RoomNames.TryAdd(pair.Key, pair.Value);
        // The settings form doesn't edit the hidden-contact list; keep what the dropdown removal saved.
        config.HiddenContacts ??= new List<string>();
        if (config.HiddenContacts.Count == 0) config.HiddenContacts = Config.HiddenContacts.ToList();
        Config = config;
        SaveConfigFile();
        Changed?.Invoke();
    }
    /// <summary>Saves just the chat tabs, leaving the saved login and password untouched.</summary>
    public void SaveTabs(IEnumerable<string> tabs)
    {
        Config.Tabs = tabs.Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(12).ToList();
        try { SaveConfigFile(); }
        catch (Exception ex) { Log.Debug("JABBER", "tab settings save failed: " + ex.GetType().Name); }
    }
    private string Password()
    {
        if (_sessionPassword.Length > 0) return _sessionPassword;
        if (Config.PasswordProtected.Length == 0) return "";
        return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(Config.PasswordProtected), null, DataProtectionScope.CurrentUser));
    }
    public void Connect()
    {
        int generation;
        CancellationTokenSource source;
        lock (_connectionGate)
        {
            if (_runner is { IsCompleted: false })
            {
                // While connected or still coming up, a second click must not replace the live session.
                // A session that is stuck reconnecting is replaced by a fresh one instead.
                if (!_stop.IsCancellationRequested && Status != "Reconnecting...")
                {
                    Log.Debug("JABBER", "connect ignored: a session is already running");
                    return;
                }
                // The old runner keeps its own cancelled token, so give the new one its own source.
                if (!_stop.IsCancellationRequested) { _client = null; _stop.Cancel(); }
                source = new CancellationTokenSource();
                _stop = source;
            }
            else
            {
                if (_stop.IsCancellationRequested) _stop = new CancellationTokenSource();
                source = _stop;
            }
            generation = ++_generation;
            _runner = Task.Run(() => Run(source.Token, generation));
        }
    }
    public void Disconnect()
    {
        // Make the in-flight session stale first, so no late "Binded" event can turn the tick green again,
        // then cancel it and report the user's intent straight away.
        CancellationTokenSource source;
        lock (_connectionGate) { _client = null; source = _stop; }
        source.Cancel();
        SetStatus("Disconnected");
        Log.Debug("JABBER", "disconnect requested");
    }
    public void MarkRead(bool all, int index = -1)
    {
        lock (_gate)
        {
            if (all) _history = _history.Select(p => p with { Read = true }).ToList();
            else if (index >= 0 && index < _history.Count) _history[index] = _history[index] with { Read = true };
            SaveHistory();
        }
        Changed?.Invoke();
    }
    public void Clear() { lock (_gate) { _history.Clear(); SaveHistory(); } Changed?.Invoke(); }
    private void SaveHistory()
    {
        try { Directory.CreateDirectory(Folder); File.WriteAllText(HistoryFile, JsonSerializer.Serialize(_history)); } catch { }
    }
    private void SetStatus(string value)
    {
        lock (_statusGate)
        {
            if (_status == value) return;
            _status = value;
        }
        Log.Debug("JABBER", "state=" + (value.StartsWith("Disconnected:", StringComparison.Ordinal) ? "connection failed" : value));
        if (value.StartsWith("Disconnected:", StringComparison.Ordinal)) Log.Write("Jabber connection failed (see connection status).");
        Changed?.Invoke();
    }
      // XmppDotNet owns the XML stream, TLS, SASL, resource binding and reconnection.
      // Never replace XmlReader instances on the live XMPP socket.
      private XmppDotNet.XmppClient? _client;
      private readonly object _connectionGate = new();
      private async Task Run(CancellationToken token, int generation)
      {
          XmppDotNet.XmppClient? client = null;
          IDisposable? messageSubscription = null;
          IDisposable? stateSubscription = null;
          IDisposable? pingSubscription = null;
          try
          {
              // Disconnect or a replacement Connect may have happened before this task got to run.
              if (token.IsCancellationRequested) return;
              string login = Config.Login.Trim();
              if (login.Split('@').Length != 2) throw new InvalidOperationException("Enter a Jabber login (name@domain).");
              string password = Password();
              if (password.Length == 0) throw new InvalidOperationException("Enter a Jabber password.");
              SetStatus("Connecting...");
              client = new XmppDotNet.XmppClient(conf =>
              {
                  conf.UseSocketTransport();
                  conf.AutoReconnect = true;
              })
              {
                  Jid = login,
                  Password = password,
                  Resource = string.IsNullOrWhiteSpace(Config.Resource) ? null : Config.Resource,
                  Tls = true
              };
              var session = client;
              lock (_connectionGate) _client = session;
              bool bound = false;
              stateSubscription = session.StateChanged.Subscribe(state =>
              {
                  // A superseded session (Disconnect, or Connect again) must never change the live status.
                  if (token.IsCancellationRequested) return;
                  lock (_connectionGate) if (generation != _generation || !ReferenceEquals(_client, session)) return;
                  string name = state.ToString();
                  Log.Debug("JABBER", "session=" + name);
                  if (name.Equals("Binded", StringComparison.OrdinalIgnoreCase))
                  {
                      bound = true;
                      SetStatus("Connected");
                      _ = Task.Run(async () =>
                      {
                          try
                          {
                              await session.SendPresenceAsync(Show.Chat, "Available");
                              Log.Debug("JABBER", "presence sent; message listener active");
                              // Carbon copies let the app see directorbot replies delivered to Pidgin without
                              // changing Jabber priority or stealing messages away from the other client.
                              try
                              {
                                  var result = await session.SendIqAsync(new XmppDotNet.Xmpp.Client.IqQuery<Enable>(IqType.Set));
                                  if (result?.Type == IqType.Error)
                                      Log.Write("Jabber: Message Carbons were refused by the server; directorbot replies sent to Pidgin will not reach IronWorks.");
                                  else Log.Debug("JABBER", "message carbons enabled");
                              }
                              catch (Exception ex)
                              {
                                  Log.Write("Jabber: could not enable Message Carbons (" + ex.GetType().Name + ").");
                                  Log.Debug("JABBER", "message carbons error=" + ex.GetType().Name);
                              }
                              foreach (var room in Rooms) { try { await JoinRoomPresence(room); } catch { } }
                          }
                          catch (Exception ex) { Log.Debug("JABBER", "presence error=" + ex.GetType().Name); }
                      });
                  }
                  else if (name.Contains("Disconnect", StringComparison.OrdinalIgnoreCase))
                  {
                      // Before the first bind this is the library's initial state or a failed attempt;
                      // Run's catch reports real failures. After a bind it is a drop the library reconnects from.
                      if (!bound || Status == "Reconnecting...") return;
                      Log.Write("Jabber connection dropped; reconnecting in the background.");
                      SetStatus("Reconnecting...");
                  }
              });
              // Subscribe before ConnectAsync. All message types arrive here, including normal and headline.
              messageSubscription = session.XmppXElementReceived
                  .Where(element => element is Message)
                  .Subscribe(element =>
                  {
                      // Messages from a connection that is being replaced must not be stored twice.
                      if (token.IsCancellationRequested) return;
                      lock (_connectionGate) if (generation != _generation) return;
                      try { ProcessIncoming(System.Xml.Linq.XElement.Parse(element.ToString())); }
                      catch (Exception ex) { Log.Debug("JABBER", "message processing error=" + ex.GetType().Name); }
                  });
              Log.Debug("JABBER", "message handler registered before connect");
              // XEP-0199: the server pings about once a minute and kills the connection when no reply
              // comes - that was the leave/enter churn in every room. XmppDotNet has no built-in
              // responder, so answer here; any other IQ-get is logged by name so it can be found.
              pingSubscription = session.XmppXElementReceived
                  .Where(element => element is XmppDotNet.Xmpp.Base.Iq)
                  .Subscribe(element =>
                  {
                      if (token.IsCancellationRequested) return;
                      lock (_connectionGate) if (generation != _generation) return;
                      _ = AnswerServerIqAsync(session, (XmppDotNet.Xmpp.Base.Iq)element);
                  });
              await session.ConnectAsync();
              // Keep the service alive while the library manages the connection and reconnects.
              await Task.Delay(Timeout.Infinite, token);
          }
          catch (OperationCanceledException) when (token.IsCancellationRequested) { }
          catch (Exception ex)
          {
              Log.Debug("JABBER", "connection error=" + ex.GetType().Name);
              bool current;
              lock (_connectionGate) current = generation == _generation;
              if (current) SetStatus("Disconnected: " + ex.Message);
          }
          finally
          {
              messageSubscription?.Dispose();
              stateSubscription?.Dispose();
              pingSubscription?.Dispose();
              lock (_connectionGate) { if (ReferenceEquals(_client, client)) _client = null; }
              if (client is not null)
              {
                  try { await client.DisconnectAsync(); } catch { }
              }
              // An old, cancelled runner must not report Disconnected over a newer session.
              bool current;
              lock (_connectionGate) current = generation == _generation;
              if (current && token.IsCancellationRequested) SetStatus("Disconnected");
          }
      }

      /// <summary>Answers an incoming server IQ-get: XEP-0199 pings must be replied to (no reply means
      /// the server drops the connection about once a minute and AutoReconnect rejoins every room -
      /// the leave/enter churn). Anything else is logged by name so it can be identified.</summary>
      private async Task AnswerServerIqAsync(XmppDotNet.XmppClient session, XmppDotNet.Xmpp.Base.Iq iq)
      {
          try
          {
              if (iq.Query is XmppDotNet.Xmpp.Ping.Ping)
              {
                  await session.SendAsync(new XmppDotNet.Xmpp.Client.Iq
                  {
                      Id = iq.Id,
                      To = iq.From,
                      Type = IqType.Result
                  });
                  Log.Debug("JABBER", "answered server ping id=" + iq.Id);
              }
              else Log.Debug("JABBER", "unanswered server IQ-get: " + (iq.Query?.GetType().Name ?? "empty"));
          }
          catch (Exception ex) { Log.Debug("JABBER", "ping reply error=" + ex.GetType().Name); }
      }
      private static string DelayStamp(System.Xml.Linq.XElement message) =>
          message.Elements().FirstOrDefault(x => x.Name.LocalName == "delay")?.Attribute("stamp")?.Value ?? "";
      private static DateTime MessageTime(System.Xml.Linq.XElement message, DateTime fallback)
      {
          string stamp = DelayStamp(message);
          if (string.IsNullOrWhiteSpace(stamp)) return fallback;
          return DateTimeOffset.TryParse(stamp, CultureInfo.InvariantCulture,
              DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var when)
              ? when.ToLocalTime().LocalDateTime
              : fallback;
      }
      private static string Fingerprint(string value) =>
          Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)), 0, 16);
      private static string HistoryKey(JabberPing ping) => "body=" + Fingerprint(ping.Channel + "\0" + ping.Body);
      private static string BroadcastKey(string stanzaId, string stamp, string peer, string body)
      {
          string digest = Fingerprint(peer + "\0" + body);
          if (string.IsNullOrWhiteSpace(stanzaId) && string.IsNullOrWhiteSpace(stamp)) return "body=" + digest;
          return "msg=" + (stanzaId.Length == 0 ? "-" : stanzaId) +
                 "|stamp=" + (stamp.Length == 0 ? "-" : stamp) + "|" + digest;
      }
      private bool SeenBroadcast(string key, DateTime now)
      {
          lock (_gate)
          {
              if (_recentBroadcasts.TryGetValue(key, out DateTime seen) && now - seen <= BroadcastDedupeWindow) return true;
              _recentBroadcasts[key] = now;
              if (_recentBroadcasts.Count > BroadcastDedupeLimit)
              {
                  DateTime cutoff = now - BroadcastDedupeWindow;
                  foreach (string old in _recentBroadcasts.Where(x => x.Value < cutoff).Select(x => x.Key).ToArray())
                      _recentBroadcasts.Remove(old);
                  while (_recentBroadcasts.Count > BroadcastDedupeLimit)
                  {
                      var oldest = _recentBroadcasts.OrderBy(x => x.Value).FirstOrDefault();
                      if (oldest.Key is null) break;
                      _recentBroadcasts.Remove(oldest.Key);
                  }
              }
              return false;
          }
      }
      private void PruneHistory()
      {
          var kept = new List<JabberPing>(_history.Count);
          var seen = new Dictionary<string, DateTime>(StringComparer.Ordinal);
          bool changed = false;
          foreach (JabberPing ping in _history)
          {
              if (!BroadcastPattern.IsMatch(ping.Body))
              {
                  kept.Add(ping);
                  continue;
              }
              string key = HistoryKey(ping);
              if (seen.TryGetValue(key, out DateTime first) && (first - ping.Time).Duration() <= BroadcastDedupeWindow)
              {
                  changed = true;
                  continue;
              }
              seen[key] = ping.Time;
              kept.Add(ping);
          }
          if (!changed) return;
          _history = kept;
          SaveHistory();
          Log.Debug("JABBER", "duplicate broadcasts pruned from saved ping history");
      }
      // An exact replay copy can differ only by Author (real sender vs empty replayed copy).
      private static string ChatMergeKey(JabberChatMessage chat) =>
          Fingerprint(chat.Peer + "\0" + chat.Time.Ticks.ToString(CultureInfo.InvariantCulture) + "\0" + chat.Body);
      private static bool HasAuthor(JabberChatMessage chat) => !string.IsNullOrWhiteSpace(chat.Author);
      private static JabberChatMessage PreferAuthored(JabberChatMessage a, JabberChatMessage b)
      {
          if (HasAuthor(a) == HasAuthor(b)) return a;
          return HasAuthor(a) ? a : b;
      }
      // Server replays can store the same room line again with the receive time and no author.
      // Peer+body matches those rows to the original message even when the replay time differs.
      private static string ReplayKey(string peer, string body) =>
          Fingerprint(peer.Trim().ToLowerInvariant() + "\0" + body);
      private static string ReplayKey(JabberChatMessage chat) => ReplayKey(chat.Peer, chat.Body);
      private void PruneChats()
      {
          bool changed = MergeExactChatCopies();
          changed |= MergeNearChatCopies();
          changed |= RepairReplayedChatAuthors();
          if (!changed) return;
          SaveChatData();
          Log.Debug("JABBER", "saved chat history repaired: exact duplicates merged and replayed authors recovered");
      }
      /// <summary>
      /// Saved lines that are the same message stored twice: same room, sender and text, up to two minutes apart (the live copy and
      /// a server replay of it). Each line is merged at most once, so a real pair of identical lines is not collapsed further.
      /// </summary>
      private bool MergeNearChatCopies()
      {
          var drop = new HashSet<int>();
          var groups = new Dictionary<string, List<int>>(StringComparer.Ordinal);
          for (int i = 0; i < _chats.Count; i++)
          {
              var chat = _chats[i];
              if (chat.Outgoing || string.IsNullOrWhiteSpace(chat.Body)) continue;
              string key = Fingerprint(chat.Peer.ToLowerInvariant() + "\0" + (chat.Author ?? "").ToLowerInvariant() + "\0" + chat.Body);
              if (!groups.TryGetValue(key, out var list)) groups[key] = list = new List<int>();
              list.Add(i);
          }
          foreach (var list in groups.Values)
          {
              if (list.Count < 2) continue;
              var ordered = list.OrderBy(i => _chats[i].Time).ToList();
              for (int k = 0; k + 1 < ordered.Count; k++)
              {
                  if ((_chats[ordered[k + 1]].Time - _chats[ordered[k]].Time).Duration() > TimeSpan.FromMinutes(2)) continue;
                  drop.Add(ordered[k + 1]);
                  k++;                                                   // both lines of this pair are used up
              }
          }
          if (drop.Count == 0) return false;
          _chats = _chats.Where((_, i) => !drop.Contains(i)).ToList();
          _chatRevision++;
          Log.Debug("JABBER", "saved chat history repaired: live and replayed copies merged: " + drop.Count);
          return true;
      }
      private bool MergeExactChatCopies()
      {
          var kept = new List<JabberChatMessage>(_chats.Count);
          var positions = new Dictionary<string, int>(StringComparer.Ordinal);
          bool changed = false;
          foreach (JabberChatMessage chat in _chats)
          {
              string key = ChatMergeKey(chat);
              if (positions.TryGetValue(key, out int position))
              {
                  // Drop the duplicate and, when only one copy carries the sender, keep that one.
                  changed = true;
                  kept[position] = PreferAuthored(kept[position], chat);
                  continue;
              }
              positions[key] = kept.Count;
              kept.Add(chat);
          }
          if (!changed) return false;
          _chats = kept;
          _chatRevision++;
          return true;
      }
      /// <summary>
      /// Consumes authored rows in order so repeated bodies such as "x" are paired with the
      /// correct replay copy. The authored row keeps its original timestamp and sender.
      /// </summary>
      private bool RepairReplayedChatAuthors()
      {
          var authored = new Dictionary<string, Queue<int>>(StringComparer.Ordinal);
          for (int i = 0; i < _chats.Count; i++)
          {
              var chat = _chats[i];
              if (chat.Outgoing || !HasAuthor(chat) || string.IsNullOrWhiteSpace(chat.Body)) continue;
              string key = ReplayKey(chat);
              if (!authored.TryGetValue(key, out var queue)) authored[key] = queue = new Queue<int>();
              queue.Enqueue(i);
          }
          var remove = new HashSet<int>();
          for (int i = 0; i < _chats.Count; i++)
          {
              var chat = _chats[i];
              if (chat.Outgoing || HasAuthor(chat) || string.IsNullOrWhiteSpace(chat.Body)) continue;
              if (!authored.TryGetValue(ReplayKey(chat), out var queue) || queue.Count == 0) continue;
              queue.Dequeue();
              remove.Add(i);
          }
          if (remove.Count == 0) return false;
          _chats = _chats.Where((_, i) => !remove.Contains(i)).ToList();
          _chatRevision++;
          Log.Debug("JABBER", "replayed chat rows merged into authored messages: " + remove.Count);
          return true;
      }
      private bool TryAddChat(DateTime when, string peer, string author, string body, bool groupChat,
                              string stanzaId, string stamp, DateTime now)
      {
          lock (_gate)
          {
              // SendRoom already stored our own room message as an outgoing row, so the server's
              // echo of it (same room, same words, our nick still on it) must not become a second
              // row — the sent message is shown once.
              if (groupChat)
              {
                  string nick = Config.Login.Split('@')[0];
                  bool ours = string.IsNullOrWhiteSpace(author) ||
                      author.Equals(nick, StringComparison.OrdinalIgnoreCase);
                  if (ours)
                  {
                      int floor = Math.Max(0, _chats.Count - 300);
                      for (int i = _chats.Count - 1; i >= floor; i--)
                      {
                          var sent = _chats[i];
                          if (!sent.Outgoing || !sent.Peer.Equals(peer, StringComparison.OrdinalIgnoreCase)) continue;
                          if (sent.Body != body || (sent.Time - when).Duration() > ReplayTolerance) continue;
                          return false;
                      }
                  }
              }
              // Delayed stanzas are MUC history. The server replays them each time the room is joined, so they must only be stored once.
              // The saved copy may have come in live (our own clock) or from an earlier replay (the server's clock), so the time is
              // matched within a few minutes, not exactly. Author is matched too, but an empty one (a replayed copy) matches any.
              bool replay = !string.IsNullOrWhiteSpace(stamp);
              if (replay)
              {
                  if (now - _replayLastAt > ReplayBatchGap) _replayMatched.Clear();
                  _replayLastAt = now;
                  int twin = -1;
                  TimeSpan best = TimeSpan.MaxValue;
                  for (int i = 0; i < _chats.Count; i++)
                  {
                      var saved = _chats[i];
                      if (saved.Outgoing || _replayMatched.Contains(saved)) continue;
                      if (!saved.Peer.Equals(peer, StringComparison.OrdinalIgnoreCase) || saved.Body != body) continue;
                      if (HasAuthor(saved) && !string.IsNullOrWhiteSpace(author) && !saved.Author.Equals(author, StringComparison.OrdinalIgnoreCase)) continue;
                      var gap = (saved.Time - when).Duration();
                      if (gap <= ReplayTolerance && gap < best) { best = gap; twin = i; }
                  }
                  if (twin >= 0)
                  {
                      var saved = _chats[twin];
                      _replayMatched.Add(saved);
                      if (string.IsNullOrWhiteSpace(saved.Author) && !string.IsNullOrWhiteSpace(author))
                      {
                          var withAuthor = saved with { Author = author };
                          _replayMatched.Remove(saved);
                          _replayMatched.Add(withAuthor);
                          _chats[twin] = withAuthor;
                          _chatRevision++;
                          return true; // the caller saves and notifies, so the history shows the real name
                      }
                      return false;
                  }
              }
              if (groupChat && string.IsNullOrWhiteSpace(author))
              {
                  // An unattributed room replay must not become a second "unknown" row when
                  // the authored original is already saved.
                  string replayKey = ReplayKey(peer, body);
                  if (_chats.Any(x => !x.Outgoing && HasAuthor(x) && ReplayKey(x) == replayKey)) return false;
              }
              string key = (string.IsNullOrWhiteSpace(stamp) ? "" : "stamp=" + stamp + "\0") +
                  (string.IsNullOrWhiteSpace(stanzaId)
                      ? "body=" + Fingerprint(peer + "\0" + body)
                      : "id=" + stanzaId);
              if (_recentChats.TryGetValue(key, out DateTime seen) && now - seen <= ChatDedupeWindow) return false;
              _recentChats[key] = now;
              if (_recentChats.Count > ChatDedupeLimit)
              {
                  DateTime cutoff = now - ChatDedupeWindow;
                  foreach (string old in _recentChats.Where(x => x.Value < cutoff).Select(x => x.Key).ToArray())
                      _recentChats.Remove(old);
                  while (_recentChats.Count > ChatDedupeLimit)
                  {
                      var oldest = _recentChats.OrderBy(x => x.Value).FirstOrDefault();
                      if (oldest.Key is null) break;
                      _recentChats.Remove(oldest.Key);
                  }
              }
              var added = new JabberChatMessage(when, peer, body, false, author);
              _chats.Add(added);
              if (replay) _replayMatched.Add(added);          // a second identical line in the same replay is a real second line
              _chatRevision++;
              TrimChats();
              if (!groupChat) _contacts.TryAdd(peer, new JabberContact(peer, peer.Split('@')[0], false));
              else _rooms.Add(peer);
              return true;
          }
      }
      private static string MessageAuthor(string sender, string peer, string type)
      {
          if (!type.Equals("groupchat", StringComparison.OrdinalIgnoreCase)) return peer;
          int slash = sender.IndexOf('/');
          return slash >= 0 && slash + 1 < sender.Length ? sender[(slash + 1)..] : peer;
      }
      private void ProcessIncoming(System.Xml.Linq.XElement message)
    {
        const string CarbonNamespace = "urn:xmpp:carbons:2";
        var carbon = message.Elements().FirstOrDefault(x => x.Name.NamespaceName == CarbonNamespace &&
            (x.Name.LocalName == "received" || x.Name.LocalName == "sent"));
        bool carbonReceived = carbon?.Name.LocalName == "received";
        if (carbon is not null && !carbonReceived)
        {
            // A "sent" carbon is a copy of this account's own outgoing message (including our !me).
            Log.Debug("JABBER", "ignored carbon copy of an outgoing message");
            return;
        }
        string type = (string?)message.Attribute("type") ?? "normal";
        string sender = (string?)message.Attribute("from") ?? "Unknown";
        string peer = sender.Split('/')[0];
        var forwarded = (carbon ?? message).Descendants().FirstOrDefault(x => x.Name.LocalName == "forwarded");
        var inner = forwarded?.Descendants().FirstOrDefault(x => x.Name.LocalName == "message");
        if (inner is not null)
        {
            message = inner;
            sender = (string?)inner.Attribute("from") ?? sender;
            peer = sender.Split('/')[0];
            type = (string?)inner.Attribute("type") ?? type;
        }
        // MUC topics arrive as groupchat messages with only a <subject> and no <body>.
        if (type.Equals("groupchat", StringComparison.OrdinalIgnoreCase) &&
            message.Elements().Any(x => x.Name.LocalName == "subject"))
            ReadRoomTopic(message);
        string body = message.Elements().FirstOrDefault(x => x.Name.LocalName == "body")?.Value ?? "";
        if (string.IsNullOrWhiteSpace(body)) return;
        DateTime when = MessageTime(message, DateTime.Now);
        string stanzaId = (string?)message.Attribute("id") ?? "";
        string stamp = DelayStamp(message);
        string author = MessageAuthor(sender, peer, type);
        bool director = peer.Split('@')[0].Equals("directorbot", StringComparison.OrdinalIgnoreCase);
        if (director)
        {
            bool hasMonth = body.Contains("This Month", StringComparison.OrdinalIgnoreCase);
            string source = carbonReceived ? "; carbon copy" : "";
            Log.Write($"Jabber PAPs: directorbot message received ({body.Length} chars; 'This Month' {(hasMonth ? "found" : "missing")}{source}).");
        }
        bool broadcast = director && BroadcastPattern.IsMatch(body);
        if (broadcast && SeenBroadcast(BroadcastKey(stanzaId, stamp, peer, body), DateTime.Now))
        {
            Log.Debug("JABBER", "duplicate directorbot broadcast skipped");
            return;
        }
        if (!director)
        {
            bool added = TryAddChat(when, peer, author, body,
                type.Equals("groupchat", StringComparison.OrdinalIgnoreCase), stanzaId, stamp, DateTime.Now);
            if (!added)
            {
                Log.Debug("JABBER", "duplicate chat message skipped");
                return;
            }
            SaveChatData();
            try { ChatChanged?.Invoke(); } catch { }
        }
        else
        {
            // All directorbot messages are examined independently of the normal Jabber chat list.
            ReadParticipation(body, DateTime.Now);
        }
        if (!broadcast) return;
        var ping = new JabberPing(when, "directorbot", peer, body);
        lock (_gate) { _history.Insert(0, ping); if (_history.Count > 500) _history.RemoveRange(500, _history.Count - 500); SaveHistory(); }
        try { Received?.Invoke(ping); } catch { }
        try { Changed?.Invoke(); } catch { }
    }
    public void Dispose() { _stop.Cancel(); _stop.Dispose(); }
}

