// EVE-IW-Preview
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
// This program is free software, licensed under the GNU GPL version 3. It comes with NO WARRANTY. See the LICENSE file.
namespace AUTZ.IronWorks.Preview.Services;

internal sealed record ChangelogEntry(string Version, string Title, string[] Items);

/// <summary>What changed in each version. The newest entry comes first and is what the start-up pop-up shows.</summary>
internal static class Changelog
{
    public static readonly ChangelogEntry[] Entries =  
      {
        new("0.20.27", "Copy one character's EVE UI to others", new[] { "Configuration > EVE UI (owner only) now does one thing: copy a character's complete EVE UI settings - window layout, overview, chat channels, keys - to other characters, and optionally the account settings (core_user) of the accounts they are sorted under. The same as renaming EVE's files by hand, but every file that is overwritten is backed up first and every copy is hash-verified. Every character with a settings file in the chosen folder is offered as a target - the app doesn't need to have seen its client for it to appear there.", "EVE keeps no character-to-account link on disk, so the page starts with a one-time account sort: drag each character's chip into the account it belongs to - the pool on top holds the ones still to sort, one zone per account below - and every drop is saved straight away (there is no Save button). Only new accounts or characters have to be sorted later. Characters the app can already prove arrive in the right zone pre-filled - an account's last-shown character, matched through the same salted account code the app uses while a client runs - drag a chip elsewhere if one is wrong. Refresh (or reopening the page) picks up a character you logged in while the page was open, and the app quietly notes which character each account showed during a login even with the switcher off (it only watches window titles). An account holds at most 3 characters: if a sort ever puts more than 3 on one account, the page warns in orange until it's fixed by dragging - the app can't guess which chip is wrong, and it never suggests a 4th character for an account itself.", "Copy now opens a popup asking what to copy: character settings and/or account settings, each showing how many files it would overwrite. Apply stays disabled until at least one is ticked; Close copies nothing. Ticked characters you have not sorted yet are named in the popup instead of being skipped in silence.", "New on the page: \"Remove a character's file\". A departed character's core_char file is removed completely - no backup is kept, and any older backup of that character goes too; if the character logs in again, CCP creates a brand-new file. Only the file on this PC goes, never the character.", "The backups list now shows account backups as well as character backups, and Restore puts either kind back.", "Everything on the page is named: characters show their name everywhere - the id only as a tooltip, or as the text when a name genuinely isn't known yet. Names are looked up once and kept on this PC, so opening the page again (or being offline) needs no lookup at all; Refresh is the one deliberate re-check, for a character that has been renamed.", "Only one backup is kept per character and per account: a new backup replaces the previous one, and the older pile earlier versions left behind is cleaned up the first time this page is opened. The backup always holds the settings as they were right before the last change.", "Everything else that used to be on this page is gone: adapting saved window layouts to a display (and doing it automatically), Templates, fitting a running client's window to a display, and the \"Enable EVE UI tools\" switch. The page is owner only; every copy, restore and delete asks for confirmation first, copies and restores take a backup first, and deleting keeps no backup.", "EVE must be fully logged out for any of it: the app refuses to touch these files while a client is running, because the game rewrites them when a character logs out.", "The Account Sort board and the Copy To list now flow into columns instead of one long column: the sort board re-fits itself to as many drop zones as fit across (three or four, at whatever width the window is), and the Copy To ticks do the same.", "The tray's Memory popout puts the percentage inside the bar instead of a big number above it; the used / total line stays underneath.", "Fixed: characters you took out of the saved client order came back the next time you pressed Apply or Save. An edit to the saved order is now stored the moment you make it, so the live list can't put the old names back - no Apply or Save needed. (The junk names - File Explorer, Excel, 1 to 8, Test Client 1 to 10 - were added automatically by versions up to v0.20.22; the list hasn't grown by itself since.)", "Alerts now sits below Intel in the settings menu - it always applied to every page, not just the switcher.", "The map no longer prints your characters' names beside their rings all the time: hovering a system that holds one of them now shows a small box above the system's hover card, listing each character with their portrait and name (green border for the active character's system, orange for any other).", "Greyed-out sov icons on the map say what they are on hover: the dimmed icons are exploration-overlap markers, and they were the only sov icons without a tooltip - they now name the detector and what it covers (\"Exploration Detector 1 - covered by 3 detectors\", or \"- overlap source\" on the system that holds the detector). The tooltip also works while a system's hover card is open, and the card's own \"Exploration overlap\" row carries the same one.", "About page: a new Roll back button next to Check for Updates installs the previous release and restarts the app (installed copies only, and only once there is a previous release to go back to). The start-up update pop-up won't offer the version you just left again until you press Check for Updates yourself." }),
        new("0.20.26", "Character and client switching modes", new[] { "New \"Switching mode\" drop-down at the top of Hotkey Options: Character (the default) or Client. Character mode binds a jump-to key per character; Client mode binds the Client 1, Client 2… keys. Only the chosen mode's keys are registered and only its card can be edited — the other card is greyed out but every setting in it stays saved, so switching back restores it exactly.", "The same jump-to key may now be given to several characters. It is registered once and jumps to whichever of them is logged in. If two of them are logged in at the same time, pressing it does nothing and a warning says the key won't work until it's fixed — shown on every press, so a dead key can't be mistaken for a working one.", "The settings window tells you when you give a character a key another character already has: \"'F6' is already assigned to PILOT03 too. That's allowed…\" with an OK button, and both keep the key.", "Next / Previous Client cycling works the same in both modes, and so do the switching actions (maximise, minimise, inherit from character) — only jump-to keys change.", "\"Login N\" is now \"Client N\" in the per-client hotkey rows: row label, row count and tooltips. Login screen terminology (Next Login Screen keys, login-screen thumbnails) stays where it means the actual login screen.", "Existing profiles start in Character mode; any Client N keys they already had are saved but turned off until you switch the mode." }),
        new("0.20.25", "EVE UI tools, templates, alert sound fix", new[] { "Fixed: your chosen alert sound never played. Every sound failed to open with \"MCI error 266\" and the built-in chime answered for it instead — so \"Test plays fine\" was really the chime. Sounds now play on a dedicated thread that Windows' media player accepts, and the file you picked is the file you hear.", "The EVE UI page is now owner-only (it needs the admin key, like the Admin page) and has its own \"Enable EVE UI tools\" switch, off until you turn it on. Nothing on that page runs before both are on.", "\"Adapt layouts to this display\" actually works now: sizes are scaled by one factor (so window shapes and full-inside layouts survive) and positions map per axis. Your repro — 3440x1440, Win+Shift+Left to 1920x1080, then back — no longer leaves windows oversized or shifted. The log names the display it adapted for.", "The adapt target display is remembered automatically (where EVE's window last was) and can be overridden with a new \"Adapt target display\" drop-down on the page (Automatic + each display).", "\"Auto-adapt on display change\" is off by default from this version: existing profiles are switched off once, so nothing rewrites EVE's layouts unless you ask for it.", "The login-screen client (window title \"EVE\") no longer appears as a copy source or target: it has no character id and no settings file of its own.", "New on the page: Templates. Save the source character's core_char file together with an account's core_user file as a named template, kept apart from the automatic backups, and apply one later to any ticked characters and optionally an account. EVE stores no character-to-account link on disk, so you choose which account is saved and which one is replaced. EVE must be logged out; every file is backed up first and hash-verified, and templates can be deleted.", "New next to Import in the profile bar: Export. It writes the profile as it looks on screen to a .json you pick, and the file is read back before it claims success, so it round-trips through Import.", "Uninstall now asks whether to keep your settings and profiles (in %LOCALAPPDATA%\\EVE-IronWorks-Preview): Yes removes them too, No keeps them for a later reinstall. Silent uninstalls keep them.", "Popout windows keep their layout across updates: it is written to disk before an update installs, and a saved position that is off-screen or unreadable after a display change falls back to the default position with a log line instead of restoring something unusable.", "Settings cards remember whether you left them open or closed: expand a card's header, close the app, and it's still open next time. Saved the moment you click, on every page (cards the app opens by itself for a search or an error are not counted as your choice)." }),
        new("0.20.24", "Intel timing, disable intel, memory popout", new[] { "Intel rings last 10 minutes in total: red (or blue) for the first 5 minutes, white for the next 5, then gone. The ship / NV badge above the system drops out with the white phase, so an ageing ring can't be mistaken for a fresh one.", "\"clr\" clears a system completely: its rings disappear at once instead of turning white.", "Only the most recent intel per reported pilot stays on the map. If pilot X is reported in system A and then in system B, X's marker in A goes; A keeps its ring as long as other pilots or ship sightings are still there. Ship sightings are never dropped this way (the later report may not have named them).", "The map's hover box (system details) now appears at every zoom level, not only when zoomed in past 60%.", "The orange \"your characters\" ring shows the character's portrait and name beside it as soon as you are zoomed in enough to read them; the hover box now shows a portrait for every character in that system too.", "New tray item: Disable Intel / Enable Intel. It switches off everything intel at once — the feed behind the alerts, alerts, rings, the scanner and the map. The scanner and map windows close while it is off and come back the way they were when it is turned on again (and stay closed across a restart while it is off). The Scanner and Map links under Intel in Settings dim while it is off.", "The tray's Performance and Memory Cleaner are now one Performance menu: the two switches, Memory in Use (a new popout showing \"84%\" with used / total and a bar), Trim Programs, Clear System Cache and Restart Windows Explorer.", "The update pop-up now shows what's in the version you are about to update to: its changelog entry is added to the top of the list marked NEW, the version you are running is marked CURRENT instead of LATEST, and the header shows both versions with an arrow (0.20.23 → 0.20.25). Before, it could only ever list the versions already inside the app, so the new one was never there.", "Thumbnails can fill a chosen screen area: Grouping > Client order and positions > Set screen region drags out a rectangle of the desktop (it is remembered), and Arrange in region packs the thumbnails into a tidy grid inside it, in client order. Clear region goes back to the normal arranging.", "New settings page, EVE UI (between Performance and Diagnostics): copy one character's complete EVE UI settings — window layout, overview, chat channels, keybinds — to other characters. This is the same as renaming EVE's core_char files by hand, but every target file is backed up first, the copy is verified, and backups can be restored from the same page. EVE must be fully logged out first; the app refuses to touch the files while a client is running. Character names are matched to their character IDs through public ESI.", "Adapt layouts to this display (same page): after a resolution change (3440x1440 → 1920x1080 and back) every character's saved EVE window positions and sizes are rescaled to the new resolution, so windows don't come back off-screen. It runs automatically when the display changes or the last EVE client logs out (a tickbox turns that off), and there is a manual button for any other time. It only ever runs while EVE is fully logged out, every file is backed up first, and windows saved on a different monitor are left alone." }),
        new("0.20.23", "Mining stopped, one alert per miner", new[] { "Mining stopped now alerts only when the game itself says a miner stopped: the hold is full, the rock runs out, or a module turns itself off. Each announcement is its own alert, so two lasers stopping a couple of seconds apart give two alerts.", "Fixed: random \"mining stopped\" alerts while you were doing something else. The timer that waited for mining to go quiet is gone, and with it the \"Alert when I stop mining by hand\" option and the idle-seconds box on that row. Nothing is guessed at any more.", "Switching a miner off by hand gives no alert: the game writes nothing for that, so there is nothing to read.", "Every mining stopped alert is written to the normal log with the game line that caused it, so it explains itself without turning on detailed logging.", "The Mining stopped row now has a normal cooldown like every other alert (0–3600 s, 0 = every time).", "Alert sounds no longer play on the main thread: a slow or broken sound file can't freeze the app any more, and when one fails the log now carries Windows' own reason for it instead of only an error number.", "Adding a sound checks it straight away: a file the media player can't open is refused when you pick it, with the reason, instead of failing later at alert time.", "The settings window asks before two hotkeys share the same keys: \"'F6' is already assigned to PILOT03. Replacing it removes it from PILOT03.\" Replace takes it over, Cancel puts the box back. Every hotkey on the Hotkeys page is covered: jump-to keys, client rows, cycling, profiles, desktops and pause.", "The log notices when the app stops responding: \"UI thread blocked for N s\" is written to preview.log while the hang is happening, so a stall leaves evidence even with detailed logging off.", "Keystroke tracing no longer writes to the log from the keyboard hook thread. With Debug Logs on, every key press used to write to preview.log while Windows waited for the hook; the lines still arrive, just from the background log writer.", "When this app already holds a hot key another of your hotkeys needs, the log says which one holds it (\"already registered here for …\") instead of blaming another program, and only says it once instead of on every change.", "A hung window in the log now shows its process id and title, so an unresponsive window can be identified — before, it only said \"(NOT RESPONDING)\"." }),
        new("0.20.22", "Intel alert, blue rings, scanner fixes", new[] { "New alert: \"Intel report nearby\". A chat intel report within a jump range you set (0–25, default 5) of any of your logged-in characters raises it. Ansiblex bridges from your network count as one jump (can be turned off). Its cooldown (30 s by default) restarts as soon as the system is reported clear, and a system the map doesn't know never alerts.", "Map rings recoloured: red = an intel report, a neut kill or an NPC kill; blue = a kill struck by someone blue to you; white = a fresh \"clr\" on its own. Red draws inside blue when both are there, and every ring lasts 15 minutes.", "Blue works itself out: your own corp and alliance are resolved from the characters that are logged in (public ESI, no login), and Intel > Settings > Coalition Alliances takes alliance names, one per line, for the rest.", "The badge above a system now counts the real ships reported for it instead of dropping pilot names in.", "Scanner and map: a ship name written in any of the eight ESI languages shows its English hull name and still links to zkill.", "Map hover box: the system name and each ship line open zkillboard when clicked.", "Scanner: only the last 30 minutes are shown, the times are EVE time (UTC), and opening it in the afternoon no longer replays the morning's lines.", "Scanner and map: a follow-up line with no system of its own (\"2x caracal\") merges into the entry it follows.", "The map and the scanner are single windows: opening them again from the menu, tray or on start-up focuses the one already open.", "Jabber: a message you send to a room is shown once, not twice — the server's echo of your own line is dropped.", "Per-client hotkeys: \"+ Add client\" sits at the top with the login count, each row is Login 1..N with a tick and its own Remove button, and the 20-row limit is gone.", "Saved Order is editable: tick to keep a character, untick or press Remove to drop them. The list no longer grows by itself when a client logs in — \"Save current order\" overwrites it." }),
        new("0.20.21", "Settings menu restructure", new[] { "Alerts is now its own item in the left-hand menu, between Switcher and Intel, instead of living inside Switcher. The duplicate Alerts link under Intel is gone.", "General: \"Startup and tray icon\" and \"Features\" are now one box that can't be collapsed, and the View changelog button lives in it.", "The What's New card and its \"Show The Pop-Up\" option are gone. The pop-up now always appears when the app has been updated.", "The Sov Upgrades link in Intel > Settings now opens the current sov upgrades list.", "Map: an intel report with no ship named shows \"N× NV\" (no vision) instead of a capsule icon.", "Map: hover a sov upgrade icon under a system to see its name; the system hover box no longer lists the upgrades." }),
        new("0.20.10", "Intel and zKillboard map markers", new[] { "Map: show recent Intel Scanner reports with ship brackets and hover details without the reporter name.", "Map: show zKillboard losses with one marker style for player and NPC kills; hover for the cause and killmail details." }),
        new("0.20.9", "Intel Scanner and map fixes", new[] { "Intel Scanner: show each report on its own row and scroll once per update.", "New Eden Map: darken system dots and show zoom from 0% to 100%.", "Sov upgrades: prioritize existing icons and accept pasted left arrows." }),
        new("0.20.8", "Jabber status build fix", new[] { "Jabber: fix the room status build error." }),
        new("0.20.7", "Jabber status", new[] { "Jabber: show No New Beacons status variants in the existing yellow." }),
        new("0.20.6", "Hammer Fleet link", new[] { "Doctrine links: \"Hammer Fleet\" (with a space) now links to the HammerFleet strategy thread, like \"HammerFleet\" and \"FNI\" already did." }),
        new("0.20.5", "Jabber duplicate lines", new[] { "Jabber chat: a room line is no longer shown twice. When the server replayed it on joining, its time differed slightly from the copy that came in live, so it was saved again. Replays are now matched to the saved line by room, sender and text within a few minutes.", "Duplicates already saved are merged when the app starts. Two identical lines from the same person within two minutes of each other count as one." }),
        new("0.20.4", "Jabber tabs removed", new[] { "Jabber: the row of tabs across the top of the window is gone. Everything you picked or added is in the drop-down list.", "Jabber: the header no longer overlaps when the window is narrow. The drop-down shrinks first, then the add box.", "Empty space in a window's header (next to the Jabber drop-down) now drags the window." }),
        new("0.20.3", "Settings layout fix", new[] { "Fixed the Performance page failing to load: a quote mark in a Top Programs note broke the settings layout." }),
        new("0.20.2", "Client speed options", new[] { "The Exclusions card is gone. EVE clients, the program in front, Windows itself and programs under 30 MB are always left alone, and the Never trim buttons in Top Programs are gone with it.", "\"Trim a program when it goes over its own limit\" is gone.", "Every note on the Memory and Client Speed card was rewritten to match what each option does now.", "Memory and Client speed are now one card (Memory and client speed).", "The standby cache minimum for clearing the cache when memory use exceeds the limit is now fixed at 1 GB, shown as a note instead of a setting.", "Client speed: choose how high the focused client is raised (Above normal or High) and how low background clients go (Below normal or Idle).", "New: pause Game Bar background capture while EVE is running. It turns back on when the last client closes.", "New: turn off network adapter power saving while EVE is running (needs the app running as administrator). It is put back afterwards." }),
        new("0.20.1", "Window resize and active top line fixes", new[] { "Fixed the orange top line on the active window (Configuration, Pings, Jabber, Intel and the map): it was never turning on, because the window wasn't marked active yet when the app checked.", "Fixed resizing those windows: the edges and corners now resize them directly, since a window with no Windows frame can't use Windows' own resize." }),
        new("0.20.0", "Memory cleaner restrictions removed, trace warning", new[] { "Removed the \"Don't auto-trim programs used in the last X minutes\" setting and the check that watched which program was in front every 5 seconds.", "A \"trim when memory use exceeds\" pass no longer waits 20 seconds after another trim. Only the \"trim every X minutes\" option moves its own timer; the Trim button and the memory-use trim no longer reset it.", "A pass no longer blocks the next check: the memory check runs every 5 seconds even while a trim is still working.", "Fixed the cache timer: a skipped \"memory use exceeds\" cache check (standby under the size you set) no longer resets the \"every X minutes\" cache timer.", "A program over its own limit is no longer held back for 3 minutes between trims.", "Memory trace: if an older Windows recording is still running and blocks a new one, the status turns orange with a warning. Press Stop trace to clear it, then Start again. Stop trace also clears an old recording when no trace of ours is running.", "Saving a trace now waits up to 3 minutes (was 35 seconds) and cancels the recording if saving fails, so one is never left running." }),
        new("0.19.98", "Cache size in GB, trace timer", new[] { "The standby cache size for the memory-use cache clear is now set in GB (1 GB by default, decimals like 1.5 allowed) instead of MB.", "The memory trace shows a live timer while it records (time so far, total and seconds left), then the result once it has saved. Start is greyed out while a trace runs." }),
        new("0.19.97", "Smarter memory cleaner, channel list", new[] { "Intel chat channels are now a list: type a name and press Add (or Enter), click a channel and press Remove.", "Jabber has one button: Connect when disconnected, Disconnect when connected. The status line no longer shows two states at once.", "The Ansiblex Network and Sov Upgrades cards have links to the Goonfleet forum post on the right, next to Clear.", "Trim when memory use exceeds: the biggest programs are trimmed first, one at a time, and it stops as soon as memory use is back under your limit. It checks every 5 seconds instead of every 30, with no 3-minute wait.", "Programs you used in the last few minutes (5 by default) are left alone, so switching back to them stays smooth. A trimmed program isn't trimmed again for 3 minutes.", "Clear system cache when memory use exceeds: only clears when memory is still high after trimming and the standby cache is over a size you set (1024 MB by default). It also merges identical memory pages on Windows 10 and later.", "New option: Aggressive clears the whole standby cache, not only its low-priority part. Off by default.", "The memory trace now saves the 15 biggest other programs, the standby and modified cache sizes, EVE page faults, and every trim and cache clear." }),
        new("0.19.96", "Ansiblex network and sov upgrades", new[] { "Intel > Settings has two new cards: Ansiblex Network and Sov Upgrades. Copy the alliance list, paste it in, press Read, then Import. Apply or Save keeps it with the profile.", "The bridge list accepts the copied bridge page or in-game Ansiblex names. Both directions of a bridge count once, and offline bridges are skipped.", "Bridges draw on the map as their own lines, with a Show on map switch and a line opacity slider. Sov upgrades show as icons under each system on Map V5.0 and V5.1.", "The Intel menu now has an Alerts link next to Scanner, Map, Pings and Jabber.", "New built-in alert sound: Hostile." }),
        new("0.19.95", "HISA native map data", new[] { "Map V5.0 and V5.1 now draw HISA's own map: the universe, region list, region layouts and search come straight from HISA's SDE and layout databases instead of a converted copy of them. The databases (about 21 MB) ship with the app and are opened read-only.", "The renderer and data are updated to HISA main (December 2026), including the new NPC-station system markers.", "The map loads in the background, and turning Activity on or off keeps the current zoom and position. Map V1 to V4 keep the bundled IronWorks snapshots.", "The Jabber title bar no longer lets the chat channel drop-down overlap the add-address box on narrow windows: the drop-down, saved tabs and address box each keep their own space, and the fixed-width controls shrink instead of colliding." }),
        new("0.19.94", "HISA map layouts", new[] { "The HISA map styles now place systems the way HISA does: the universe and region overview use CCP's flat 2D map, and each region uses HISA's hand-made region layout (with the neighbouring systems around it). Wormhole systems, which have no 2D position, are left off the universe view as in HISA.", "HISA's map positions and region layouts ship inside the app (MIT, credited in THIRD-PARTY-NOTICES.md)." }),
        new("0.19.93", "Build warning clean-up", new[] { "Cleaned up the build warnings: empty text boxes, the Jabber message box and the map status line are handled safely, and the map search no longer runs as an empty async task." }),
        new("0.19.92", "Window outline, Jabber drop-down and map fixes", new[] { "The orange outline and the orange top line on the active window are back on Configuration, Pings, Jabber, Intel and the map: these windows no longer use the Windows frame, and their edges and corners resize them.", "The Jabber channel drop-down (and the add-address box) are compact again, and the drop-down list rows are smaller.", "Fixed the New Eden map showing nothing in the HISA styles: systems are now placed on the map's own scale, with north at the top. The map's search box and drop-downs are compact too." }),
        new("0.19.91", "Avalonia build fixes", new[] { "Build fixes for the Avalonia interface: the app's colour palette is now IronTheme (Theme clashed with Avalonia's own Theme property on every window), plus missing usings and Avalonia API differences.", "Added the missing HISA map adapter, so the HISA map styles build their universe, region and region-overview graphs from the bundled snapshot.", "The saved Jabber password keeps using Windows encryption (DPAPI) now that WPF no longer brings it in." }),
        new("0.19.90", "Build fix for the HISA map renderer", new[] { "Fixed the build: the app no longer compiles the bundled HISA map renderer's files a second time (\"Duplicate attribute\" errors). HISA is built only as its own project." }),
        new("0.19.89", "Full Avalonia interface", new[] { "The whole interface now runs on Avalonia: every window, the tray icon, dialogs, hotkey recording and the thumbnail overlays no longer use WPF or Windows Forms.", "Dialogs, the profile/group/layout name prompts and the unsaved-changes question on closing Configuration work the same way, but no longer freeze the app while open.", "Pick… on a colour opens a colour picker under the button instead of the Windows colour dialog. Folder, sound and profile-import pickers use the standard Windows file dialogs.", "The tray menu is a native Windows menu with the same items; the icon comes back by itself if Windows Explorer restarts.", "Alert sounds play through Windows' built-in player (.wav and .mp3; .m4a/.aac where Windows has the codec).", "Jabber chat history shows one selectable line per message with clickable links." }),
        new("0.19.88", "Jabber channel removal, links and connection status", new[] { "Right-click a chat in the Jabber channel dropdown to leave a room, remove a contact or drop a saved tab. Leaving a room also tells the server, so it is not joined again on reconnect; removing the open chat falls back to the next tab, room or contact.", "URLs in chat messages, room topics and doctrine fields are clickable links. Sentence punctuation after a link is kept as text instead of becoming part of the link.", "Added doctrine links for Thrasher Fleet Issue / TFI / Thrasher and Crusaders.", "The Jabber indicator no longer flips to disconnected while a connection is still being established or reconnected. It shows … while connecting or reconnecting, ✔ when connected, and ✖ only when the connection is really down; events from a replaced session are ignored.", "Detailed logging now records every window this app shows plus any new top-level window (class, process, monitor) for a few seconds around a tray notification, so the brief white flash can be identified from the debug log. Window titles of other programs are not written." }),
        new("0.19.87", "Intel settings and Jabber chat polish", new[] { "Windows notifications now stay off when saved: alert toasts have a safe default, the Test button respects the master switch, and Jabber ping balloons have their own saved checkbox (off by default).", "Configuration > Intel has a Settings page plus Scanner, Map, Pings and Jabber buttons in the left pane that open the windows directly. Settings holds the Jabber login, Remember password / Connect automatically controls and a free-text list of chat-log channels per profile. The chat-log folder remains under Alerts > Log Files, and the scanner uses the saved folder without a textbox at the top of its window.", "Settings content stretches with the window instead of being capped at a fixed width.", "The Intel scanner resolves names through ESI, caches them locally, links them to zKillboard and shows how long ago each line was received. The New Eden map now reads regions through their constellations, so the universe view loads instead of showing \"Universe data unavailable\".", "Jabber chat uses only the header channel dropdown and saved inline tabs to switch one conversation view; the old contacts pane and splitter were removed. Names replace full JIDs, the connection tick sits in the header, and the top Connected/JID line is gone. The topic scrolls up to four lines, FC is bold orange, and status words are coloured by exact value: GREEN, THREATS INCOMING/BLUE, NO NEW BEACONS, YELLOW, RED and OFFLINE, including in plain room topics.", "Framed windows have a thin orange border; buttons keep an orange outline and brighten on hover.", "Every Jabber channel now gets a readable name in the dropdown, tabs and history. Friendly names are remembered, so full @conference.goonfleet.com JIDs are only kept as tooltips.", "The New Eden map ships with an offline universe snapshot, so it opens without pulling fresh ESI data. Online thumbnail characters get orange rings on their current systems, with a green ring for the active character after a short delay; offline/saved characters are not shown. Local chat logs are watched for positions even when Show System Name is off, and the map status reports how many characters are tracked.", "The Intel window is now titled Intel Scanner with no channel/status header. It reads EVE chat-log lines with the real [ 2026.11.30 10:05:41 ] timestamp format, shows each report chronologically with system, intel, sender and age, and keeps zKillboard links. fareast.imperium is added once as a default channel and remains editable in Settings.", "Jabber history now shows a time-only prefix for today and a dated prefix such as [Nov 29 18:46] for older rows; the full date and time is in each line's tooltip. Replayed room copies stored later with an empty author are matched to the authored message by peer and body, keeping its original timestamp and real sender instead of showing unknown.", "The New Eden map has four bundled styles: MapV1 IronWorks, MapV2 DOTLAN-like, MapV3 EVE Nexus and MapV4 circuit neon. The selected style is saved per profile. The map pans with a left-click drag and zooms with the mouse wheel around the pointer while region clicks still work." }),
        new("0.19.86", "Jabber chat deduplication", new[] { "Chat history no longer shows the same message many times: replayed room history and duplicate stanza deliveries are stored once.", "Existing saved chat entries are cleaned up on startup, so current histories stop showing copies." }),
        new("0.19.85", "Ping card layout and PAP month", new[] { "Pings shows the report month above STRAT/PCT/Last PAP (for example \"Nov 26\") and flags saved counts from an earlier month, since PAPs reset monthly.", "Ping cards now have a fleet headline with an avatar, chips for FC and system, and a footer with PAP status, time and a copy button.", "Announcements show \"Announcement from <name>\" with the message below. PAP type (and its colour) is only shown when the broadcast has a \"PAP Type:\" field, never from words in the message.", "Broadcast text padded with invisible characters is cleaned up, so FC, Comms and Doctrine fields read correctly.", "Ping boxes are exactly as tall as their own lines: the faint emblem no longer sets a minimum height, and long pings are no longer cut off at a fixed number of lines." }),
        new("0.19.84", "Directorbot carbon PAP refresh", new[] { "Carbon copies let IronWorks read directorbot Account Info delivered to Pidgin without changing Jabber priority.", "Pings refresh now has a 60-second lockout with a radial countdown, and LAST PAP stays as the strat-op date.", "Settings > Diagnostics now has Debug Logs and Open Logs for preview.log." }),
        new("0.19.83", "Simpler refresh tooltip", new[] { "The Pings refresh tooltip reads \"Refresh PAPs\" when Jabber is connected." }),
        new("0.19.82", "Jabber login page status indicator", new[] { "Green tick or red cross beside the Jabber connection status on the Jabber settings page." }),
        new("0.19.81", "Live PAP refresh tooltip", new[] { "The Pings refresh tooltip follows the live Jabber connection instead of staying on \"disconnected\" after Jabber connects." }),
        new("0.19.80", "Jabber status indicator and PAP parsing", new[] { "Green tick or red cross for the Jabber connection in Pings and the Jabber window.", "PAP refresh waits for the directorbot reply and reports the result; Account Info with only STR or only PCT now reads, and unreadable replies are logged." }),
        new("0.19.79", "PAP refresh asks directorbot", new[] { "The Pings refresh icon now sends !me to directorbot@goonfleet.com and reads the Account Info reply (30 second cooldown).", "Saved PAPs still show immediately and when Jabber is disconnected." }),
          new("0.19.78", "Jabber divider build fix", new[] { "Restore the missing divider persistence method and initialize scrollbars after the window loads." }),
          new("0.19.77", "Jabber layout and ping notifications", new[] { "Combined contacts and rooms with a saved draggable divider.", "Disable Windows ping notifications by default, including existing installations." }),
          new("0.19.76", "Dark installer build correction", new[] { "Removed unreliable Inno Setup executable version detection; compiler now validates dark wizard support." }),
          new("0.19.75", "Dark installer", new[] { "Use the dark Inno Setup wizard for installation and uninstallation.", "Require Inno Setup 6.6 or newer when packaging." }),
          new("0.19.69", "Jabber room topics and roster", new[] { "Enter adds a chat room or contact.", "Show and save XMPP room topics; handle roster IQ and presence updates." }),
          new("0.19.68", "Server Jabber buddy list", new[] { "Load XMPP roster groups and display names from the server.", "Show presence and grouped contacts in the Jabber window." }),
          new("0.19.67", "Jabber contacts and rooms", new[] { "Contacts and Chat Rooms tabs with direct and group messaging.", "Use XmppDotNet MessageType.GroupChat and keep directorbot separate." }),
          new("0.19.65", "PAP capture and window restore", new[] { "Read account information received via direct or forwarded Jabber messages.", "Keep popouts open across application shutdown and restore their saved geometry." }),
          new("0.19.64", "Fix Account Info parser build", new[] { "Qualify Regex Match.Empty to resolve CS0103." }),
          new("0.19.63", "PAPs from Account Info", new[] { "Read the latest locally received directorbot Account Info instead of sending a command.", "Parse monthly STR/PCT and Last strat-op, save the latest values and refresh locally." }),
          new("0.19.62", "Compact Pings header and PAP refresh", new[] { "Single Pings header and compact Participation row with refresh icon.", "Comms shown between message and Doctrine.", "Consistent Jabber Chat chrome and navigation." }),
          new("0.19.61", "Restore Participation model", new[] { "Add missing Participation property and parse monthly STRAT/PCT reports.", "Persist last valid participation figures and preserve chronological ping feed." }),
          new("0.19.60", "Chronological ping feed", new[] { "Oldest pings first and newest at bottom.", "Auto-scroll for new pings when already at bottom, preserving position while reading history." }),
          new("0.19.59", "Participation and compact Pings fixes", new[] { "STRAT, PCT and LAST PAP from the latest directorbot Participation report.", "Restore Announcement from labels and compact Pings chrome.", "Simplify About and remove the duplicate Intel navigation heading." }),
          new("0.19.58", "Compact windows and saved layout", new[] { "Compact seamless title bars with orange active indicator.", "Remember open popouts and their positions across restarts.", "Clear Fleet Under, System and Doctrine labels on ping cards." }),
          new("0.19.57", "Compact broadcasts", new[] { "Receive GICE and other directorbot broadcast types without requiring fleet fields.", "Compact furnace-accented cards with STRAT/PCT labels and short timestamps." }),
          new("0.19.56", "Ping cards", new[] { "Single scrolling feed of complete fleet cards with FC, formup, doctrine, PAP and links.", "Keep unread status, copying and ping history without expandable panels." }),
          new("0.19.55", "Correct Jabber send API", new[] { "Use the documented XmppDotNet SendAsync message API and remove the unused send delegate." }),
          new("0.19.54", "Complete XmppDotNet dependencies", new[] { "Include socket transport and extension packages required by the Jabber client." }),
          new("0.19.53", "Jabber receiver and update check", new[] { "Use XmppDotNet for incoming Jabber messages and reconnects.", "Always available Check for Updates button under About." }),
          new("0.19.52", "Jabber Chat and Pings", new[] { "Jabber settings and separate Chat and Pings popouts.", "Send direct messages using the existing connection." }),
          new("0.19.51", "Intel channels and Jabber diagnostics", new[] { "Manually saved intel channels and duplicate-line filtering.", "Direct-message reception and notification diagnostics use existing logs." }),
          new("0.19.50", "Expanded New Eden map", new[] { "Universe region navigation, system stargates, search, zoom and activity overlays.", "No character tracking or SSO required." }),
          new("0.19.49", "Map, intel and ping diagnostics", new[] { "Public ESI region map and local chat-log intel viewer.", "All settings sections start collapsed; Jabber traces use existing Diagnostics logs." }),
          new("0.19.48", "Jabber connection fallback", new[] { "Try the documented Jabber fallback host after a connection failure.", "Keep TLS required and simplify authentication errors." }),
          new("0.19.47", "Jabber connection diagnostics", new[] { "Simplified Jabber settings and XMPP DNS discovery.", "More specific server authentication errors." }),
          new("0.19.46", "Jabber account and ping fixes", new[] { "Pidgin-style Jabber account fields and session password handling.", "More reliable ping viewer and suppress repeated update popups." }),
          new("0.19.45", "Jabber pings and update workflow", new[] { "Jabber connection and ping viewer under Pings.", "Update Available label and no repeat changelog after update." }),
          new("0.19.44", "Manual updates only", new[] { "No automatic startup download or install.", "Update Now appears only for a newer release and reports errors." }),
          new("0.19.43", "Remove unused update fields", new[] { "Remove two obsolete automatic-update fields and their compiler warnings." }),
          new("0.19.42", "Clean WPF build", new[] { "Refresh Settings XAML and clean generated WPF files before compilation." }),
          new("0.19.41", "Complete Settings cleanup", new[] { "Removed obsolete Admin download handlers that broke GitHub validation.", "Removed unused automatic-update fields." }),
          new("0.19.40", "Fix update button build", new[] { "Resolve the Update button at runtime to avoid missing generated XAML field." }),
          new("0.19.39", "Manual updates and settings cleanup", new[] { "Updates require a click and show release notes.", "About, General and Admin menus simplified.", "Disable Switcher submenu stays open for multiple selections." }),
          new("0.19.38", "Owner-only Windows memory tracing", new[] { "Admin-only 60-second ETW capture with Windows Performance Recorder.", "Local EVE memory samples and ETL for Windows Performance Analyzer." }),
          new("0.19.37", "Settings build fix", new[] { "Fixed missing settings control references." }),
        new("0.19.36", "Settings navigation", new[] { "Clients moved into Switcher.", "Expandable Switcher and Intel menus; map, intel and pings are not active yet." }),
        new("0.19.35", "Per-client switching", new[]
        {
            "Numbered clients now have their own switching options.",
            "Each option can inherit the character setting."
        }),
        new("0.19.34", "Credits", new[]
        {
            "Credit added for the instant-switching code. See About."
        }),
        new("0.19.33", "Open source", new[]
        {
            "Now free software under the GPL-3.0. See About > View license."
        }),
        new("0.19.32", "Switching that keeps up", new[]
        {
            "Hotkeys now run on their own thread. Keys and clicks never wait on the app.",
            "Mouse-button and combo hotkeys switch at once. No Alt tap, no waiting on Windows.",
            "A hotkey's key-up never reaches the client you switch to."
        }),
        new("0.19.31", "Minimised client timing, numpad keys", new[]
        {
            "Switching to a minimised client is now timed in the detailed log.",
            "Next / Previous wait until that client is back: at least 0.15 s, at most 1 s.",
            "Presses in that time are ignored, so clicks aren't lost on a half-restored client.",
            "Numpad arrows, Home, End, PgUp, PgDn, Ins, Del and Enter are now their own keys (NumLeft, NumEnter...).",
            "A hotkey set to the main arrow keys no longer fires from the numpad. Set it again if you want the numpad one.",
            "New Discord link."
        }),
        new("0.19.30", "Faster switching", new[]
        {
            "Faster switching: a client slowed down by Client Speed gets full speed back before it comes to the front, not after.",
            "Rapid cycling no longer waits on priority changes. The client you left is slowed down only once you stop switching.",
            "A switch Windows refuses now waits at most about 80 ms in total, not up to 240 ms.",
            "Mouse-button and key-combo hotkeys run ahead of everything else the app is doing.",
            "Less work per switch: client priorities are changed without listing every program on the PC."
        }),
        new("0.19.29", "New Discord invite", new[]
        {
            "The Discord link under About > Community and in the README has a new, working invite."
        }),
        new("0.19.28", "Alert sound gap", new[]
        {
            "New: Same Alert Sound Gap (Alerts page). The same alert on several clients inside this many seconds plays one sound.",
            "The default is 1.5 seconds, so quick compressing plays every sound. 0 = every alert plays its sound.",
            "Flashes and notifications are not affected."
        }),
        new("0.19.27", "Faster alerts, one Alerts switch", new[]
        {
            "Mining stopped now alerts the moment the hold is full or the rock runs out.",
            "New: Alert when I stop mining by hand. Off = only hold full and rock gone alert.",
            "Alerts and log monitoring are one switch now: Enable Alerts.",
            "Events To Watch now sits above the log files. The check interval box is gone.",
            "Faster: the game logs are checked 4 times a second, and new logs are found within a second.",
            "Add several sounds at once.",
            "An alert that isn't shown now says why in the normal log."
        }),
        new("0.19.26", "Fix: mining stopped alerts missing", new[]
        {
            "Fixed: mining stopped alerts could miss some characters when there were lots of EVE log files.",
            "Only the newest log of each character is watched, newest first.",
            "The detailed log now shows when mining is seen and the cycle learned."
        }),
        new("0.19.25", "Fix: Next Client stuck on the last client", new[]
        {
            "Fixed: Next / Previous Client could get stuck, pressing again and again on the same client.",
            "A switch now only counts once the client is really in front, and a client that is still in front is never minimised.",
            "If Windows refuses one client, the press now moves on to the next one."
        }),
        new("0.19.24", "Login screen hotkeys and Discord", new[]
        {
            "New: Next / Previous Login Screen hotkeys. They only go to clients that aren't logged in yet.",
            "Cycling now says which order it follows.",
            "Client Speed notes say when each option helps.",
            "About says the app is Windows only, and links to the Discord, website and GitHub."
        }),
        new("0.19.23", "Memory and Performance together", new[]
        {
            "Memory and Performance are now one page, called Performance. Everything from both is still there.",
            "The App Components card moved to the top of Performance and is now called Features.",
            "The Performance card is now called Client Speed.",
            "About is always the last menu."
        }),
        new("0.19.22", "One-start updates", new[]
        {
            "Updates now install in a single start. The app checks GitHub before it opens and installs a newer version straight away.",
            "A small window with the crucible shows the download. It only appears when there is an update.",
            "If there's no internet or GitHub is slow, the app opens as normal."
        }),
        new("0.19.21", "Smarter mining alert", new[]
        {
            "Mining stopped can be set to 0 (automatic). It alerts as soon as a mining cycle is missed.",
            "The app learns each character's mining cycle. A number above 0 still works as a fixed time."
        }),
        new("0.19.20", "Desktop icon option", new[]
        {
            "The installer now offers to create a desktop icon. It's unticked by default.",
            "Updates keep what you chose the first time.",
            "update-preview.ps1 now only checks the code builds."
        }),
        new("0.19.19", "Silent updates and alert cooldowns", new[]
        {
            "Updates install by themselves: a new version is downloaded in the background and installed silently the next time the app starts.",
            "Turn it off under About > Update automatically.",
            "Each alert has its own cooldown. Mining stopped keeps its own idle time.",
            "Simpler comments throughout the code."
        }),
        new("0.19.18", "Alerts, sounds, layouts and performance", new[]
        {
            "Fixed: the app didn't open from the Start menu when 'Always start as administrator' was on.",
            "Fixed: a File Explorer window for a folder called EVE showed up as a thumbnail.",
            "Alerts match EVE's real game-log text. New: warp scrambled / disrupted, warp bubble, cloak failed and fleet invite.",
            "Each alert has its own sound, volume and Test button. New built-in sounds, and you can add your own (.wav, .mp3, .m4a, .wma, .aac).",
            "Disable Switcher can now turn the switcher off for one client at a time.",
            "New hotkeys: Pause / Resume Hotkeys (so you can type), and Next / Previous Desktop.",
            "Saved layouts: save the client order and thumbnail positions, then swap between them.",
            "New thumbnails can stack down the left edge or along the top.",
            "New Performance page: High Performance power plan, client priority and efficiency mode. All off by default.",
            "Import reads more profile types.",
            "About and Diagnostics are now separate pages. Hover notes on drop-down options. Shorter notes everywhere.",
            "Detailed logging now records settings changes, tray clicks, thumbnail moves, alerts and more."
        }),
        new("0.19.17", "Proper installer", new[]
        {
            "EVE-IW-Preview now installs properly: a per-user Setup adds it to Start and to Programs and Features with its version number, includes an uninstaller, and upgrades in place. Your settings and profiles are kept.",
            "The portable exe is gone from the repo and from the GitHub release, which now ships EVE-IW-Preview-Setup.exe and its checksum.",
            "update-preview.ps1 builds the installer and opens it, still taking the newest ZIP from Downloads.",
            "The GitHub pipelines use the Node 24 versions of their actions, so the Node.js 20 warning is gone."
        }),
        new("0.19.16", "Lighter detailed logging and a working updater", new[]
        {
            "Detailed Logging costs nothing again while it is off: the keyboard and mouse hooks no longer build a log line on every key press and click.",
            "update-preview.ps1 accepts complete source packages as well as targeted overlay packages, checks the ZIP version matches the project before building, and moves the applied ZIP from Downloads into the versions folder."
        }),
        new("0.19.15", "Simplified automatic cache cleaning", new[]
        {
            "Removed the 'only while free memory is below' option from Memory settings.",
            "Scheduled system-cache cleaning now runs according to its enabled interval without that extra condition."
        }),
        new("0.19.14", "GitHub production release", new[]
        {
            "Published through the automated GitHub release pipeline for production use.",
            "Includes the complete named Events To Watch alert update and preserves all existing project files."
        }),
        new("0.19.14-rc.1", "Release candidate", new[]
        {
            "First GitHub prerelease produced by the automated release pipeline.",
            "Includes the complete v0.19.13 project and named Events To Watch alert changes."
        }),
        new("0.19.13", "Complete update package", new[]
        {
            "Reissued the named event alerts update as a complete project package.",
            "All existing project files are preserved, including Core/MemoryTrim.cs."
        }),
        new("0.19.11", "Full detailed logging", new[]
        {
            "Detailed Logging now records the complete operational trace while it is enabled, rather than only selected switching events.",
            "The trace includes every client scan, Windows focus and title event, raw hotkey input handled by the app, log-monitor file discovery and every new EVE game/chat log line read, memory-cleaner decisions, settings changes, start-up, shutdown and exceptions.",
            "Privacy scrubbing still applies to every line. Character and profile names, personal paths, email addresses, other-window titles and EVE log filenames remain protected.",
            "Full tracing is still written on the background log thread and stops immediately when Detailed Logging is turned off."
        }),
        new("0.19.10", "Group component controls in the tray", new[]
        {
            "Disable Switcher and Disable Memory Cleaner now appear together in the same tray-menu section.",
            "The separator now sits below both component controls and above the manual memory actions."
        }),
        new("0.19.9", "Component controls in Configuration", new[]
        {
            "The General page now has an App Components card with Enable or Disable Switcher and Enable or Disable Memory Cleaner controls.",
            "The configuration controls use the same saved state as the tray menu, so both locations stay consistent."
        }),
        new("0.19.8", "Enable or disable the memory cleaner independently", new[]
        {
            "Disable Memory Cleaner stops automatic memory cleaning and disables the manual Trim Programs and Clear System Cache commands while leaving the switcher running.",
            "The tray command changes to Enable Memory Cleaner and the choice is remembered after restart.",
            "No notification is shown when the memory cleaner is enabled or disabled."
        }),
        new("0.19.7", "Fix switcher-disable publish error", new[]
        {
            "Fixed the build failure caused by calling Clear on the read-only client list.",
            "Disabling the switcher now replaces the client snapshot with an empty read-only list while leaving the memory cleaner running."
        }),
        new("0.19.6", "Run as a memory cleaner without the switcher", new[]
        {
            "Disable Switcher turns off the complete switching side of the app while leaving the memory cleaner running.",
            "The choice is remembered after restart. The tray command changes to Enable Switcher when switching is disabled.",
            "No notification is shown when the switcher is enabled or disabled."
        }),  
          new("0.19.5", "Fully close thumbnails while switching is paused", new[]
          {
              "Hide All Thumbnails is now Pause Switching. It hides every thumbnail and disables client cycling, client-slot hotkeys, per-character jump hotkeys, profile hotkeys and tray profile switching until Resume Switching is selected.",
              "Pause Switching now fully closes every thumbnail window, including its border and label. Pause/resume and Detailed Logging no longer show tray notifications."
          }),  
        new("0.19.3", "Import profiles", new[]
        {
            "Configuration > Import now reads .ini and .json profiles, as well as EVE-IW profiles.",
            "Supported thumbnail appearance, character groups, saved positions, snapping, hiding, auto-minimise, log folders and hotkeys are converted into a new EVE-IW profile.",
            "A summary is shown before import. The source file and existing EVE-IW profiles are never changed.",
            "Settings with no genuine EVE-IW equivalent are safely ignored."
        }),
        new("0.18.7", "Saved login slots by EVE account", new[]
        {
            "Save current order stores each open EVE account's private launcher signature against its numbered slot. In Saved mode, the login screen returns to that slot immediately, even when accounts are reopened in a different order.",
            "The mapping belongs to the EVE account, not the character. A second or third character on the same account keeps the same client slot.",
            "Automatic mode is unchanged: clients remain in the order they were opened.",
            "The text beside radio buttons can now be selected and copied; only the selection circle changes the option.",
            "Configuration wording, capitalisation and punctuation have been cleaned up."
        }),
        new("0.18.6", "Client start-up details in the detailed log", new[]
        {
            "New: when Detailed logging is on, debug.log now has CLIENTINFO lines. For every EVE client it records which window and process it is, when it was started, which program started it (for example a launcher), and the start-up arguments it was given. It also records the moment a login screen turns into a character (window, process, and the old and new title).",
            "Why: a client on the login screen has no character name yet, so the app can't tell which saved character it will become. If something in the start-up arguments stays the same for each account, it could be used to match login screens automatically.",
            "Private: argument names are written as they are, but every argument value is only a short code (Arg-XXXXXX) and its length. The code is salted per install: the same value gives the same code every time on this PC, so you can compare two starts, but the value itself (a token, a name) can't be worked out from it.",
            "If a line says the arguments are not available with error 5, the client is running as administrator and this app isn't: use Restart as administrator.",
            "Nothing else changed."
        }),
        new("0.18.4", "Reset order works straight away", new[]
        {
            "Fixed: Reset order did nothing while your clients were running. It only set a flag and waited until every EVE client was closed. It now clears the saved order at once. The clients that are open right now are put back in the order they were opened (that is how the saved list always builds), and any character that isn't open is forgotten. The list on screen updates straight away.",
            "The Cancel reset button is gone, since there is no waiting any more. A reset that an older version left waiting is done the next time the app starts.",
            "To set the order yourself instead, open the clients in the order you want and press Save current order."
        }),
        new("0.18.3", "Save the client order", new[]
        {
            "New: a Save current order button (Grouping > Client Order And Positions, shown for Automatic and Saved). Open your clients in the order you want, press it, and that order is stored for the Saved option. It is saved straight away, and the card shows what is stored. Then choose Saved and press Apply or Save to use it.",
            "It stores the logged-in clients in the order they are in now (clients still on the login screen have no name yet, so log them in first). It replaces what was stored before, and cancels a pending Reset order."
        }),
        new("0.18.2", "Thumbnails work while Configuration is open", new[]
        {
            "Fixed: clicking a thumbnail did nothing while the Configuration window was open. The window was a modal dialog, and Windows disables every other window of the app while a modal dialog is open, thumbnails included. It is a normal window now, so thumbnails can be clicked to switch (and moved with Shift + right-drag) while you change settings. The Configuration window is still one-at-a-time, and it stays in the taskbar if EVE covers it.",
            "A click that is ignored because clicking is switched off for that kind of thumbnail now says so in the detailed log (Settings > Diagnostics > Logs)."
        }),
        new("0.18.1", "Resize corner only with Shift", new[]
        {
            "Changed: the orange resize triangle in a thumbnail's bottom-right corner now only shows, and only works, while Shift is held. Without Shift it is hidden and a click there switches clients like anywhere else on the thumbnail. So moving (Shift + right-drag) and resizing (Shift, then drag the triangle with the left button) both need Shift, and nothing moves or resizes by accident.",
            "The triangle appears as soon as you press Shift over a thumbnail, even if the mouse isn't moving, and disappears when you let go. The cursor changes to match. The check runs only while the mouse is over a thumbnail, so it costs nothing the rest of the time.",
            "Lock thumbnail positions and sizes still hides the triangle and blocks both."
        }),
        new("0.18.0", "Click to switch, Shift + right-drag to move", new[]
        {
            "Changed: the left mouse button only switches clients now. It can no longer move a thumbnail (a Shift + left-drag used to). To move a thumbnail, hold Shift and drag with the right mouse button. A plain right-click does nothing. The small triangle in the bottom-right corner still resizes with the left button.",
            "Changed: character thumbnails and login screen thumbnails now have two separate, independent options under Interaction: \"Character thumbnails are clickable\" and \"Login screen thumbnails are clickable\". Before, the login option only worked while the character option was on. Your existing profiles keep exactly the behaviour they had.",
            "Lock thumbnail positions and sizes still stops both moving and resizing."
        }),
        new("0.17.3", "Hotkeys while Configuration is open", new[]
        {
            "New: Hotkey Options > \"Keep the hotkeys working while this Configuration window is open\". Off by default (the hotkeys are paused while the window is open, as before). Tick it and your hotkeys keep switching clients while you change settings.",
            "While you are recording a key in one of the hotkey boxes the hotkeys still pause, so pressing a hotkey there records it instead of firing it. They come back the moment you click out of the box, and they stay on when you click over to EVE.",
            "With the window open the hotkeys in use are the ones you last applied or saved, not unsaved edits. \"Hotkeys only work while an EVE client is the window in front\" still applies, and the Configuration window is not an EVE client."
        }),
        new("0.17.2", "Check box text can be selected", new[]
        {
            "Fixed: the text beside a check box can be highlighted and copied again. Clicking the text selects it and does not tick the box; only the box itself ticks it. This covers every check box in Settings, including the character lists.",
            "The radio buttons (for example the EVE client choices on the Memory page) are unchanged."
        }),
        new("0.17.1", "Hotkeys when EVE isn't in front", new[]
        {
            "Fixed: Next / Previous did nothing while no EVE client was in front if the client you used last was the only one it could switch to (for example one client open, or every other client left out of cycling). It now brings that client back. When you are in another program the last client you used is no longer skipped.",
            "A press that switches nothing now says why in preview.log, and a press that is ignored because \"Hotkeys only work while an EVE client is the window in front\" is on says so too (at most once every few seconds).",
            "The Hotkey Options text now says hotkeys work from any window while that option is unticked, and that they are paused while the Configuration window is open."
        }),
        new("0.17.0", "Always start as administrator", new[]
        {
            "New: Restart as administrator now asks \"Always\" or \"Just this once\". Choose Always and the app is set to start as administrator every time after that, without a Windows prompt each time, so you only do it once.",
            "How it works: Windows only skips its prompt for a task that was set up once with administrator rights. The app creates a scheduled task for itself (it has no trigger and only runs when the app starts it). After that, a normal start of the app (the exe, Run on Startup, the update script) hands over to that task and closes itself, and the task's copy carries on as administrator.",
            "It is a setting: Settings > General > Startup And Tray Icon > Always start as administrator. It can be changed while the app is running as administrator, and Save sets up or removes the task. If the task can't be started for any reason, the app simply starts normally.",
            "The task is re-pointed at the current exe every time the app starts as administrator, so moving the app or updating it keeps working."
        }),
        new("0.16.2", "Estimates under the memory buttons", new[]
        {
            "New: a small grey line under Trim Programs, Clear system cache and Clear clipboard says roughly what pressing it would free. It refreshes while the Memory page is open.",
            "Trim Programs shows the memory held by the programs it would trim right now (your smallest-size rule, the never-trim list, the EVE client setting and the program in front all count), as \"up to\" that much. After you have trimmed once it switches to \"about\", using how much of the trimmed memory really came back last time, and gets closer with each trim.",
            "Clear system cache shows the cached files it can drop and the unsaved data it will write to disk (administrator rights needed). Windows already counts cached files as available memory, so the Memory in use figure barely moves when they go.",
            "Clear clipboard shows the size of the text or picture on the clipboard, and says so when it is empty.",
            "The result lines under the buttons take no room while they are empty, which closes the gap on the Memory page."
        }),
        new("0.16.1", "Client order and positions together", new[]
        {
            "Client Order and Positions are now one card, Client Order And Positions, on the Grouping page. It starts with a short explanation of what the order is used for, then two numbered steps: 1. How Clients Are Ordered (Automatic, Saved or Manual) and 2. Where Thumbnail Positions Are Remembered (by character or by client), with the Recover and Reset buttons. The wording of every option is clearer, and the warning about Automatic order and positions saved by client sits right under the position choice.",
            "On a wide window the settings no longer stretch edge to edge: the page content stops at a comfortable width and is centred, so text lines stay readable and there is no long empty strip inside each card. The window can still be resized freely.",
            "The Hotkeys page points to the new place for the client order. Nothing was removed and your saved settings are unchanged."
        }),
        new("0.16.0", "Tighter, simpler Settings", new[]
        {
            "Less empty space: every box, field, drop-down, button, tick box and slider is smaller, and the section cards have less padding, so a lot more fits on screen.",
            "Pages are now General, Thumbnails, Grouping, Hotkeys, Alerts, Memory and About. Appearance and Thumbnails are one page called Thumbnails, and Clients and Characters are gone as pages.",
            "Thumbnails holds everything about how a thumbnail looks and behaves: Size And Opacity, Text Label (the text background is part of it now), Borders (active, inactive and the alert flash colour), Per-Character Overrides, Positions, and Interaction And Hiding. Every colour setting is on this page.",
            "Text Label: Font, Font Size and Position are on one line, Show names and Bold share a line, and the text and background colours, opacities and offsets sit side by side.",
            "Grouping holds the character groups and Find Running Clients.",
            "General is Startup And Tray Icon and Clients (scan interval, auto-minimize and the never-minimize list).",
            "The per-character jump-to hotkey, and what happens when you switch to or away from a client, are on the Hotkeys page.",
            "Alerts is Notifications, Log Monitoring and Events To Watch. The alert flash colour moved to Thumbnails > Borders.",
            "Memory is now in the order Memory, Settings (automatic cleaning), Top Programs and Exclusions (what it leaves alone). Nothing was removed and your saved settings are unchanged."
        }),
        new("0.15.0", "Tidier Settings menus", new[]
        {
            "Appearance now holds every colour, size and opacity option in one place: Size and Opacity (thumbnail width, height and opacity), Text Label (font, size, colour, opacity, position), Text Background, Borders (active and inactive together) and Per-Character Overrides (each character's own label, colour, size, opacity and thumbnail size). The thumbnail size options moved here from General, and the per-character look options moved here from Characters.",
            "Thumbnails is now about how thumbnails behave: Positions, Interaction (clicking, locking, snapping, always on top) and Hiding.",
            "Characters is now about who gets a thumbnail: the character groups, Find Running Clients, and each character's jump-to hotkey and switch behaviour.",
            "General is down to the app itself: Startup, Tray Icon and Scanning.",
            "Notifications and Log Monitoring are now one page called Alerts. Hotkeys, Clients, Memory and About are unchanged.",
            "The two character pickers (Appearance and Characters) always show the same character, and a bad value takes you to the page that holds it. Nothing was removed and your saved settings are unchanged."
        }),
        new("0.14.2", "Check box and opacity tweaks", new[]
        {
            "Check boxes: only the box itself is clickable now. The text beside it, and the empty space across the window, no longer tick or untick it.",
            "The option under Interaction is now just \"Thumbnails of clients that aren't logged in yet are clickable\".",
            "Every opacity now starts at 60%: thumbnail opacity, text opacity and the text background opacity. This is the default for new profiles and for Reset; values you have already saved are kept."
        }),
        new("0.14.1", "Label text: colour, size and opacity", new[]
        {
            "New: Text Opacity (Settings > Appearance > Text Label). It sets how solid the text on the thumbnails is, from 10 to 100 percent. The box behind the text keeps its own opacity under Text Background.",
            "New: each character can have its own label size and label opacity on the Characters page, next to the label colour that was already there. Leave a value at 0 to use the default. The preview on that page shows the colour, size and opacity the thumbnail will get.",
            "The default text colour and size are still in Settings > Appearance > Text Label."
        }),
        new("0.14.0", "Memory cleaner upgrades", new[]
        {
            "New: Restart Windows Explorer, a button on the Memory page and an item in the tray menu. It asks first, then closes Explorer (the taskbar, the desktop and any File Explorer windows) and starts it again. Your programs keep running.",
            "The tray menu is shorter: Refresh Clients and Reset All Positions are gone. Reset all positions is still in Settings > General.",
            "\"Trim programs' working set\" is now called Trim Programs.",
            "New: a Top Programs card on the Memory page. It lists the 10 programs using the most memory (all the processes of a program added together), refreshed every 10 seconds while the page is open, and nothing is read while the page is closed or the window is minimised. Each program has a Trim button (trim just that one now) and a Never trim / Allow button (adds it to, or takes it off, the never-trim list). An arrow compares with about a minute ago, and a yellow \"growing\" tag marks a program whose memory has kept rising for several minutes, which can mean a leak. The trends build up only while the page is open.",
            "New: Smallest program to trim (default 30 MB). Programs using less are skipped because trimming them gains almost nothing; 0 trims everything. It doesn't apply to the Trim button next to a program.",
            "New: EVE clients have three choices: never trim them (the default), trim background clients once they have been idle for the time you set (the client you are in is never trimmed), or trim them like any other program.",
            "New: per-program limits. Add lines like chrome=1500 and a program using more than that is trimmed (at most once every 3 minutes each). The never-trim list and the program in front still win.",
            "New: scheduled cache clearing can wait until free memory is low (default: below 20%), so it doesn't run when there is plenty of free memory. The usage-limit option is separate.",
            "Stronger Clear system cache: as well as flushing Windows' file cache it now writes modified pages to disk and drops the low-priority cached pages (needs administrator rights, like before).",
            "Every clean now shows the available memory before and after, and the Memory page keeps a running total of what has been returned since the app started.",
            "Lower impact: cleaning runs on its own thread at below-normal priority so it doesn't compete with EVE, and the Windows audio engine is never trimmed. The log still records only counts and sizes, never program names."
        }),
        new("0.13.0", "Memory cleaner", new[]
        {
            "New: a Memory page in Configuration. It shows how much memory your PC is using (a bar, the committed memory, and the average, highest and lowest readings) and has the buttons Trim programs' working set, Clear system cache and Clear clipboard.",
            "New: automatic cleaning, all off until you switch it on: trim every N minutes, clear the system cache every N minutes, and either one when memory use goes over a limit you choose. When a limit is on, memory use is checked every 30 seconds and it cleans at most once every 3 minutes. Nothing runs in the background while all of it is off. Saved with the app, not with a profile.",
            "It never trims the program you are using at that moment, Windows' own core processes, or this app. EVE clients are left alone by default (a trimmed background client stutters for a moment when you switch to it); untick that to include them. A list lets you add programs that must never be trimmed.",
            "Trimming asks Windows to take back memory a program isn't actively using (the program gets it back on demand), and works for your own programs without administrator rights. Clearing the system cache flushes Windows' file cache and needs administrator rights: without them those controls are greyed out, and a Restart as administrator button restarts the app with them (Windows asks first).",
            "The log only records counts and sizes, never program names."
        }),
        new("0.12.0", "Lighter on resources", new[]
        {
            "The keyboard hook is now only installed when a hotkey really needs it. Plain-key hotkeys (like ` for Next client) are delivered by Windows itself, so with those the app no longer sees every key you press in every program, and typing anywhere is no longer routed through it. The mouse hook is likewise only installed for mouse hotkeys, and neither is installed while hotkeys are suspended.",
            "Title changes are now watched only inside the EVE client processes. Before, the app was told about every name change of every window and control on the PC (browser tabs, the clock, chat apps), which kept it waking up all the time.",
            "Detailed logging costs nothing while it is off: the text of each log line is no longer built, and the window lookups inside it no longer run, on every focus change and every switch.",
            "preview.log no longer gets a line on every successful hotkey press (holding the key wrote about 30 lines a second): it now records failures and problems. Successful switches are in the detailed log.",
            "The client scan skips almost every window without making a string for it, does nothing more when no client has opened, closed or changed, and slows to every 3 seconds while no EVE client is open.",
            "Log monitoring reads the EVE log folders much more cheaply (only recent files are turned into objects, so years of old game logs no longer cost anything), and the log regexes are no longer compiled at start-up.",
            "Memory is handed back to Windows ten seconds after start-up and after the Configuration window is closed. The list of installed fonts is only built when the font box is first opened, and the runtime no longer starts a background garbage-collection thread.",
            "Profile and settings files are written to a temporary file and swapped in, so an interrupted save can't leave a half-written file."
        }),
        new("0.11.3", "Collapsible sections", new[]
        {
            "Every section in the Configuration window (the cards with an orange heading) can now be collapsed: click its heading, or press Space on it, to fold it up or open it again. A small arrow on the right shows which way it is.",
            "All sections start open. A section opens by itself when a search matches it, or when a setting in it needs fixing, so nothing you're looking for is hidden."
        }),
        new("0.11.2", "Build fix for 0.11.1", new[]
        {
            "Fixed: 0.11.1 didn't build (a number type mismatch in the client-order code). Nothing else changed: everything in 0.11.1 is in this version."
        }),
        new("0.11.1", "Positions follow the client order; Configuration no longer always on top", new[]
        {
            "Positions saved by client now follow the client order. With Saved or Manual order, a client's numbered place belongs to its character: if you close the 3rd client, the ones after it stay where they are and place 3 stays empty, and when it reopens it takes place 3 again with its thumbnail position. The client hotkeys count the same places, so \"Client 3\" is the client in place 3.",
            "With positions saved by client and Automatic order, a client you close and reopen goes to the end and the ones after it move up a place. Settings > Hotkeys > Client order now says so, and points to Saved or Manual.",
            "The Configuration window is no longer always on top: other windows can come in front of it. It now has a taskbar button, and clicking Configuration in the tray menu brings it back to the front. The dialogs it opens follow the same rule.",
            "Thumbnails that are set to \"always on top\" now sit over the Configuration window where they overlap, like over any other window."
        }),
        new("0.11.0", "Groups for client hotkeys and thumbnails, selectable text", new[]
        {
            "Client hotkeys (Settings > Hotkeys) now show just the first line, \"Client 1\". Press + to add a line for another client (and - to take the last one off).",
            "Client hotkeys come in groups: keep several sets, and pick the group in use from the drop-down. New, Rename and Delete manage the groups. Your existing client hotkeys become the \"Default\" group.",
            "The characters that get a thumbnail (Settings > Thumbnails) use the same design: groups, one line per character (tick it to show its thumbnail), and + to add another line. The group in use decides which thumbnails show; tick \"Also show thumbnails for logged-in characters that aren't in this group\" to show the others too. Your existing character list becomes the \"Default\" group, and Add selected under Find running clients adds to the group in use.",
            "The red X on thumbnails that the next / previous hotkeys skip is no longer an option: it is always shown, and the Skipped clients card just says so.",
            "Text in the Configuration window can now be selected and copied (descriptions, notes, the folder paths, the status line and the version). The labels next to tick boxes and radio buttons still toggle when clicked, so they can't be selected."
        }),
        new("0.10.2", "Build fix for 0.10.1", new[]
        {
            "Fixed: 0.10.1 didn't build (an out parameter was used inside a local function in the client-order code). Nothing else changed: everything in 0.10.1 is in this version."
        }),
        new("0.10.1", "Reset order, private logs, tray profile switch", new[]
        {
            "New: Reset order (Settings > Hotkeys > Client order, in Saved mode). It clears the saved order the next time all your EVE clients are closed (or none are open), then the list builds up again in the order the clients are opened, like the first time. You can cancel it before it happens.",
            "The saved order now keeps the opening order while it builds: if the 3rd client you opened logs in first, it still goes 3rd.",
            "Private logs: debug.log and preview.log no longer contain anything personal, so a log can be sent to someone. Character and profile names show as a short code (for example Pilot-3FA9C1); the same name always gives the same code on this PC, but the name can't be worked out from it. The title of any window that isn't an EVE client is never written (browser tabs, documents), and your Windows user name, PC name, folder paths, e-mail addresses and game-log file names (they hold the character ID) are removed.",
            "Logs written by older versions did contain names, so they are deleted once, the first time this version starts.",
            "The tray Profiles menu now switches profile even while the Configuration window is open, and the window shows the new profile straight away."
        }),
        new("0.10.0", "Client order, tray profiles and per-run debug logs", new[]
        {
            "New: CLIENT ORDER (Settings > Hotkeys). Automatic is the order the clients were opened, as before. Saved remembers the order, so closing and reopening a client puts it back in the same place; new characters are added to the end by themselves. Manual lets you set the order with the arrows, and a new character shows up unticked and only counts once you tick it.",
            "A client still on the login screen takes the first free place in the saved or manual list, so it is already in position when the character logs in.",
            "Next / Previous, the numbered thumbnail positions and the client hotkeys all follow the client order. The order is saved per profile.",
            "New: the tray menu has a Profiles menu. Pick a profile to switch to it; the one in use is ticked.",
            "New: the tray icon is kept on the taskbar instead of the hidden-icons arrow (Windows 11). Settings > General > Tray icon turns this off, and has a shortcut to Windows' own taskbar settings.",
            "New: Settings > Diagnostics > Logs can write one continuous debug.log, or start a new debug-DATE_TIME.log every time detailed logging is turned on (the newest 20 are kept). Open debug log opens the newest."
        }),
        new("0.9.9", "Steady highlight while holding the hotkey", new[]
        {
            "Fixed: while holding Next / Previous, the active-client highlight could briefly jump back to a client you had already passed. Windows reports focus changes a little late when they come this fast, and those late reports were being treated as current.",
            "For 250 ms after each switch, late focus reports from earlier clients are now ignored. The client scan still re-checks the real front window every 1.5 seconds, so a genuine click on another client is picked up straight after."
        }),
        new("0.9.8", "Fast held-key cycling", new[]
        {
            "Holding the Next or Previous hotkey now repeats continuously at the Windows keyboard repeat rate. Releasing the key stops it.",
            "Removed the no-repeat flag from Windows-registered hotkeys. A normal tap still switches exactly once.",
            "An accepted direct switch now returns immediately instead of waiting up to 60 ms for the foreground event; the existing pending-switch tracking keeps the cycle order correct while Windows finishes each switch."
        }),
        new("0.9.7", "Hotkey switching allowed by Windows", new[]
        {
            "Fixed: switching from the last client back to the first with the Next hotkey kept bouncing back, so the hotkey looked stuck.",
            "Cause (found with the debug log): Windows only lets a program bring a window to the front if it received the last keypress. The hotkey key was swallowed before it reached the app, so Windows refused every switch and it had to be forced, which didn't always stick.",
            "A hotkey that is a plain key (optionally with Ctrl, Alt, Shift or Win) is now registered with Windows, so every switch is allowed straight away. Mouse buttons, key chords, left/right-only modifiers and modifier-only hotkeys still use the old method, as do all hotkeys while \"pass the key through\" or \"only while EVE is in front\" is on.",
            "Switching no longer freezes keyboard and mouse input for up to 0.2 seconds while it waits for Windows."
        }),
        new("0.9.6", "Hotkey switching lands on the right client", new[]
        {
            "Fixed: the Next / Previous client hotkey could get stuck on one client, or jump back to the client you had just left.",
            "Cause (found with the debug log): a switch takes a few milliseconds to land, and the app was reading the window in front before Windows had updated it. That stale answer was then used as \"where you are\", so the next press picked the same client again, and the client scan put the old client back as active every 1.5 seconds.",
            "Now the client a switch is heading to counts as the active one until Windows confirms it (or 400 ms pass). Late focus reports from the client you left are ignored, and the client scan no longer overwrites a switch in progress.",
            "One press = one switch: if Windows refuses a switch, the hotkey stops there instead of trying every other client.",
            "Auto-minimise never minimises the client a switch is heading to, and \"Hotkeys only work while EVE is in front\" keeps working during a switch."
        }),
        new("0.9.5", "Smooth hotkey switching", new[]
        {
            "Fixed: the Next / Previous client hotkey flashed through every other client and landed on the wrong one.",
            "Cause (found with the debug log): Windows accepts the switch but for a few milliseconds nothing is in front. The app read that gap as a refusal and tried the next client, then the next, so every client got activated in turn.",
            "Now an accepted switch counts as done (the app waits up to 40 ms for Windows to finish), so one press makes exactly one switch and no Alt keypress is sent to EVE."
        }),
        new("0.9.4", "Detailed (admin) logging", new[]
        {
            "New: Detailed Logging. Turn it on from the tray menu or Settings > Diagnostics > Logs, reproduce a problem, then use Open Debug Log.",
            "debug.log records every step with millisecond timestamps: each hotkey press and how long it took to run, each focus attempt and which method Windows accepted (including when an Alt tap or the last-resort switch was needed), every minimise, restore and maximise sent to a client and why, thumbnails shown, hidden, created and closed and why, every focus change Windows reports, the client list when it changes, and the settings that affect switching.",
            "It is written by a background thread, so it doesn't slow switching down, and it rolls over to debug.old.log at about 4 MB. preview.log is unchanged."
        }),
        new("0.9.3", "Website link", new[]
        {
            "\"by AUTZ IronWorks Â· From planets to profit\" in the Settings sidebar and on the About page is now a link to the AUTZ IronWorks website.",
            "The tray menu item is now just \"Configuration\".",
            "The update script also finds a versions folder inside Documents\\IronWorks, and it no longer keeps a second copy of itself in the versions folder (run it from the repo)."
        }),
        new("0.9.2", "Update script finds its own folders", new[]
        {
            "The update script now finds your repo and your versions folder by itself, so renaming either folder no longer breaks it.",
            "It keeps a copy of itself in the versions folder, so you can run it from there. Everything from 0.9.1 is included."
        }),
        new("0.9.1", "Name tweaks", new[]
        {
            "The name in the Settings sidebar and the what's-new window now uses the IronWorks casing: EVE-IronWorks.",
            "The tray icon tooltip now says EVE-IW-Preview."
        }),
        new("0.9.0", "Now EVE-IW-Preview (EVE-IronWorks-Preview)", new[]
        {
            "Renamed. EVE-IW-Preview is the short name for the exe file, the GitHub repository, Discord and Reddit. EVE-IronWorks-Preview is the name shown in the windows, the tray and About. Made by AUTZ IronWorks: from planets to profit.",
            "The program file is now EVE-IW-Preview.exe.",
            "Your settings move to %LOCALAPPDATA%\\EVE-IronWorks-Preview. Profiles, positions and hotkeys are copied across automatically the first time it starts, and the old folder is left untouched.",
            "The Run on Startup entry is renamed too. If you had it on, it carries over.",
            "The tray menu is down to five items: Configuration (Settings), Hide All Thumbnails, Refresh Clients, Reset All Positions and Exit. Lock positions and Recover off-screen thumbnails are in Settings > General."
        }),
        new("0.8.3", "Build fix", new[]
        {
            "Fixes the build error in 0.8.2 (a helper class was defined twice).",
            "Everything from 0.8.0, 0.8.1 and 0.8.2 is included."
        }),
        new("0.8.2", "Build fix", new[]
        {
            "Fixes the build errors in 0.8.0 and 0.8.1: missing references in the start-up code, the log monitor and the notification sounds, and the folder-picker helper used by the Log Monitoring page.",
            "Everything from 0.8.0 and 0.8.1 is included."
        }),
        new("0.8.1", "Settings now match the AUTZ IronWorks website", new[]
        {
            "The Settings window uses the exact colours of the AUTZ IronWorks website: near-black background, charcoal panels and the orange accent.",
            "Same menu style as the website: a sidebar with the logo and name on the left, orange-tinted active item with an orange bar, and a page heading with the profile controls on the right.",
            "Buttons, boxes, tick boxes, drop-downs and sliders follow the website's styling, with sharper corners.",
            "Your saved colours that were still the old defaults move over to the new palette automatically."
        }),
        new("0.8.0", "Fresh look, full hotkeys, alerts and log monitoring", new[]
        {
            "New Settings window with a left menu, section cards and a profile bar.",
            "Apply puts your changes into the running session without saving. Save writes them to the config file. Reset puts the profile's settings back to their defaults. Close asks before throwing away unsaved changes.",
            "Hotkeys have no restrictions now: any key, any mouse button (including the side buttons and the wheel), single keys with no modifier, and combinations. Right-side modifiers are saved as RCtrl, RAlt and so on.",
            "Assign a hotkey to a client slot (client 1, client 2, ...) as well as to a character.",
            "Cycle with the next / previous hotkeys never gets stuck: a client that is not responding is skipped, and nothing waits on it any more.",
            "Right-click on thumbnails is gone. Thumbnails are now non-activating overlays, so clicking one no longer pulls the taskbar up over a full-screen game.",
            "Thumbnails page: add characters by hand, remove them, or scan the running clients and pick which ones to add.",
            "Thumbnails of clients that aren't logged in can't be clicked (turn it back on in Settings > General).",
            "Auto-minimise now also covers clients that haven't been in front yet, so a fresh start-up no longer wastes resources. Optionally keep the last-used client visible.",
            "Per client: maximise or restore it when you switch to it, and minimise it when you switch away.",
            "Recover thumbnails that ended up off-screen (Settings > General, or the tray menu). It also runs by itself when your monitors change.",
            "Thumbnails can be turned off 'always on top'.",
            "Run on Startup.",
            "Notifications: flash the thumbnail border, a Windows notification, a sound, or a spoken alert.",
            "Log Monitoring (reads the EVE logs): alerts for incoming damage, mining that has gone quiet, and your own keywords, plus the solar system shown on each thumbnail.",
            "This what's-new window, and a way to open the full changelog from Settings > About."
        }),
        new("0.7.0", "New Settings window", new[]
        {
            "New Settings window with a profile bar, section cards, sliders and a search box.",
            "Pages: General, Appearance, Thumbnails, Characters, Hotkeys, Clients and About."
        }),
        new("0.6.0", "Profiles, borders and hiding", new[]
        {
            "Profiles: save whole layouts and switch with hotkeys.",
            "Positions saved by character or by client, and thumbnails kept the same size if you want.",
            "Borders for the active and inactive clients, text label styling, hide rules and auto-minimise.",
            "Skip chosen clients in next / previous, and new characters take over their login screen's position."
        }),
        new("0.5.0", "Tray-only app", new[]
        {
            "No control window and no taskbar button: tray icon only.",
            "Settings split into pages; choose which clients get a thumbnail.",
            "Shift + left-drag moves a thumbnail; thumbnails can be made unclickable; default opacity 60%."
        }),
        new("0.4.x", "Icons and resizing", new[]
        {
            "AUTZ IronWorks emblem for the exe, tray and windows.",
            "Drag the bottom-right corner to resize, colour pickers, and updates that never touch a running app."
        })
    };
}
