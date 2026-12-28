// EVE-IW-Preview
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
// This program is free software, licensed under the GNU GPL version 3. It comes with NO WARRANTY. See the LICENSE file.
namespace AUTZ.IronWorks.Preview.Services;

internal sealed record ChangelogEntry(string Version, string Title, string[] Items);

/// <summary>What changed in each version. The newest entry comes first and is what the start-up pop-up shows.
/// NEVER mention owner/admin-key-gated features here: normal users cannot reach them, so naming them in the
/// what's-new pop-up just advertises something they do not have. (Windows "administrator"/UAC wording is fine.)</summary>
internal static class Changelog
{
    public static readonly ChangelogEntry[] Entries =  
      {
        new("0.20.52", "Intel rings and pilot hulls", new[] { "Sectioned rings only; retain pilot hulls within ten stargate jumps; NV is ordinary text.", "Pilot hover cards show Danger as loading, No zKill data, or retrying instead of Unavailable, and refresh as soon as the answer arrives." }),
        new("0.20.51", "Intel cyno and pod tracking", new[] { "Group follow-up pod losses with their ship loss; count standalone pods normally.", "Pink tactical colour for selected cyno-capable hulls." }),
        new("0.20.50", "Intel pilot validation", new[] { "Validate Intel pilots against zKill and preserve original report expiry. Correct zero danger display." }),
        new("0.20.49", "Intel map details", new[] { "Pilot details, tactical ship colours and class tooltips; grouped zKill reports." }),
        new("0.20.47", "Map report expiry", new[] { "Map intel and zKill reports expire with their five-minute rings; the skull retains its rolling 60-minute count." }),
        new("0.20.46", "Attacker ship icons", new[] { "Attacker ship tooltips use existing EVE ship class icons in aligned columns instead of placeholder diamonds." }),
        new("0.20.43", "Map intel refinements", new[] { "Updated pilot candidate matching and compact zKill labels.", "Map ages show minutes; attacker hulls are grouped by quantity." }),
        new("0.20.42", "Compact map killmail cards", new[] { "Compact zKillboard map cards with floating ship, pilot, and alliance tooltips.", "Map panels grow to ten visible rows, then scroll beneath the fixed heading.", "Map rings expire five minutes after the original report. Clear turns the intel ring white for the remaining time. The skull still counts 60 minutes." }),
        new("0.20.41", "zKillboard map history", new[] { "Fixed zKillboard killmail parsing for the live feed and startup backfill.", "The map skull counts the last 60 minutes for the hovered system, combining history and live kills without duplicates.", "Individual zKillboard reports and rings use the same 10-minute window as map intel. Intel Scanner is unchanged." }),
        new("0.20.40", "Recent kills and map intel", new[] { "The map checks zKillboard for kills from up to 15 minutes before opening.", "Exact-case lowercase pilot names are recognised in structured sightings.", "Map hover cards show all reported pilots instead of stopping at four." }),
        new("0.20.39", "Structured map intel", new[] { "Intel Scanner preserves the full message; the map shows verified pilots, ships, resolved gates and supported report details only.", "Pilot links require exact capitalisation, and gate-only chatter does not create a sighting.", "Removed inferred NV from map hover cards and ship badges." }),
        new("0.20.38", "Intel Scanner display fix", new[] { "Fixed: Intel Scanner shows the feed again instead of opening to a black screen." }),
        new("0.20.37", "Clearer map labels and intel links", new[] { "The map focuses on your active system at 70% zoom and places system names below their dots.", "System names take priority over optional details when space is tight.", "Intel links stay aligned after D-scan URLs, and systemless lines no longer inherit the previous system.", "Gate destinations and bubble statuses stay with the reported system. Plain killmail text only links the pilot." }),
        new("0.20.36", "System logos and tidier intel cards", new[] { "New: a system's hover card now shows who holds it - the alliance or corporation logo sits beside the security status, and hovering the logo names the holder.", "The map card's last-hour zKillboard count is now a skull and the number (= 4); hover it to read \"Zkillboard kills last 1hr = 4\".", "Intel hover cards are tidier: each report just shows its age instead of repeating \"Intel report\", ships are listed by hull name alone (\"Thrasher\"), and unnamed pilots show as \"+5\".", "Fixed: intel hover cards no longer show empty reports or fake \"cleared\" markers for systems nobody was ever reported in.", "Fixed: the pilot and ship rows on intel hover cards show the reported names again.", "Fixed: Configuration opens the Intel page inside its own group, and the Alerts page no longer unfolds Intel." }),
        new("0.20.35", "Windows come back where you left them", new[] { "Fixed: Configuration remembers its size and position again - it reopens where you left it, and it can never open taller than the screen any more.", "Fixed: reopened popouts (Jabber, Pings, Memory, the map) come back in the stacking order you left them in, instead of Jabber and Pings ending up behind the map.", "Fixed: the same intel report no longer shows twice - the duplicate caused by your clients' clocks drifting a second apart is gone, a pilot reported again has their timer restarted from the newest report, and a pilot seen in another system now clears their old system completely, like a clr.", "Fixed: the channel MOTD is no longer read as intel - it used to light a ring on whichever system it named each time a client logged in.", "Fixed: when two systems are pinged at the same time, their map cards push apart instead of overlapping.", "Fixed: intel and kill rings now sit against the edge of the system dot instead of floating away from it.", "New: a second ring style for the map - turn on Sectioned rings in the Filter menu and each system gets one tight band on its dot instead of the big halos: red for intel and enemy kills, a blue section for kills your own side got, split like a pie and slowly turning. The band is wider the more ships and kills are reported, it pulses like the old rings, hovering it opens the usual card with the pilots and ships, and a cleared system shows a grey pulsing band. The classic halos stay the default.", "New: the map's hover card is leaner - it is two columns now (pilots left, ships right, a report with no ships shows NV), the raw chat line and the region line are gone, and killmail cards use the same layout with the loss line reduced to the ISK value.", "New: a system's card header centres the security status and shows the last-hour zKillboard count on the right (\"1hr zkill = N\") whenever the zKillboard feed is running.", "New: \"+6\" in an intel line - the reporter plus six pilots the line never named - now counts toward the sectioned ring's weight.", "Fixed: Top Programs no longer shows Windows' own core processes (svchost and the like) - they used to appear with a Trim button even though the trimmer never touches them; they are now hidden from the list and never trimmed.", "Fixed: Disable Intel now switches off the whole Intel menu - the Intel settings page, Scanner, Map, Pings and Jabber all dim and do nothing, the Pings and Jabber windows close and come back exactly as they were when you turn intel back on, Jabber ping notifications stay quiet while it is off, and none of those windows come back on their own after a restart." }),
        new("0.20.34", "One character sorter on the EVE UI page", new[] { "Configuration > EVE UI is one Character Sorter now: the sort board, the copy buttons and the remove buttons sit together in a single card, and Backups has its own card below it that starts collapsed.", "Copying is a two-step flow: click a character to ring it, press Copy From, click the characters to copy to (they light up), then press Copy To. Cancel backs out at any time without copying anything; the usual choice popup and confirm still follow.", "Characters can now be positioned inside their own account column: drop a chip between two others and it stays exactly where you drop it.", "The unsorted pool and the Backups list have a filter box (type a character's name) and an A-Z / Z-A sort toggle, like an Excel filter. The pool and the account columns scroll on their own, and the account columns fill the width of the window.", "New buttons: Remove characters (removes every selected character's settings file) and Remove account (removes the settings of every character sorted under it plus the account's own file). The confirmation spells out that it deletes files only, backups included, and that CCP creates brand-new files the next time they log in - the same as for a new character.", "Removed the separate Copy Settings and Remove a Character's File cards; everything they did is on the sorter (the copy popup still asks character and/or account settings).", "The grey helper texts under the options are gone from the settings pages - the controls speak for themselves now (About keeps its short summary)." }),
        new("0.20.33", "Cards open expanded, kill alerts, EVE trimmed like any program", new[] { "Settings cards open expanded now, so a page shows its options straight away. Cards you closed before stay as you left them.", "Clients, Diagnostics and Admin are single boxes that can't be collapsed any more, so a page can never end up empty. Diagnostics combines Files and Logs into one card.", "Configuration > EVE UI sits above Performance in the left menu; the bottom four entries stay Performance, Diagnostics, Admin, About.", "New: a \"Kill nearby\" alert for when a ship is destroyed in a system within the intel jump range of one of your characters. Every kill in range counts - blue and NPC losses too. Off by default; it has its own row in the alerts list with its own sound, volume and cooldown, uses the jump range set on the intel alert, and comes from zKillboard rather than EVE's own logs.", "The memory bar on the Performance page shows the percentage inside the bar now, the same as the popout.", "The memory cleaner trims EVE clients and whichever window is in front like any other program - automatic cleaning, Trim Now, Trim Programs and each program's own Trim button all do it. Windows' own core processes, this app and anything under 30 MB are still never trimmed.", "Fixed: the client order card can no longer fill up with remembered window titles that aren't characters (\"EVE - Excel\", \"Test Client 1\"). Stale remembered slots are cleaned out of the profile automatically, and the card lists only characters the app knows plus the clients running now.", "Roll back now tells you when the version you were on before isn't available any more, and which version it will install instead.", "A client that isn't logged in yet is labelled \"Client 3\" instead of \"Login screen 3\" - on its thumbnail and in the switcher list." }),
        new("0.20.32", "Jabber stops dropping, a - button to leave channels", new[] { "Fixed: the Jabber connection no longer drops every minute. The app now answers the server's ping the way every Jabber client must - the drops had been leaving and re-entering every channel over and over.", "Jabber chat has a - button beside +: it leaves the selected room or removes the selected contact or tab, the same as right-clicking the row, and is greyed out when nothing is selected. Both buttons sit centred now.", "Fixed: the thumbnail-region selection box follows the cursor exactly while you drag.", "The thumbnail region now starts off: new profiles don't have it on, and existing profiles get switched off once - turn it back on if you use it.", "With Debug Logs on, the log shows each answered server ping and names anything else the server asks that goes unanswered." }),
        new("0.20.31", "Hotkeys keep to their own combination", new[] { "Fixed: a hotkey no longer fires while a modifier that isn't part of it is held. With the cycle key set to x, Shift+x now types an x instead of switching. The hotkeys check the real key state now, so this also holds after pausing and resuming them or when another program presses the modifier.", "With Debug Logs on, the log says why a press did nothing (\"Shift is held and isn't part of it\").", "Set screen region is now \"Set thumbnail region\": drag out the area, choose how many thumbnails go across (the rows follow), preview the grid as ghost cells, then Apply resizes and positions every thumbnail to fill it. A switch turns the arrangement off - the thumbnails go back to where they were - and on again, remembering the region.", "Configuration > EVE UI: the Copy To list is grouped by account." }),
        new("0.20.30", "Popout stacking, tidier Pings, map names from 40%", new[] { "Popouts remember their stacking order as well as their positions: reopen and the windows come back in the order you left them instead of all jumbled.", "Pings header is compact: the month, refresh button and Jabber status moved into the title bar, STRAT/PCT/LAST PAP sit beside their values, and the fonts now match Jabber chat.", "New Eden map: system names show from 40% zoom - centred on each system with a faint chip between 40% and 60%, sliding over to their usual spot as you zoom in.", "Configuration > EVE UI is open to everyone now.", "The Keywords alert is gone; the dedicated alerts already cover those log lines.", "What's New lists only the last 5 versions." }),
        new("0.20.29", "Hotkeys act at once", new[] { "A hotkey press now acts immediately instead of waiting for every other program on the PC to finish with the keyboard first. With many clients open that wait was the lag between pressing a key and the switch.", "The log now records how long that wait was." }),
        new("0.20.28", "Roll back to your previous version, shorter notes", new[] { "Roll back (About) now returns you to the version you had before your last update, even if you skipped several releases.", "The Memory popout is now just the bar.", "Update notes are much shorter." }),
        new("0.20.27", "Copy one character's EVE UI to others", new[] { "Configuration > EVE UI copies one character's EVE UI settings to other characters. Backed up and checked first; EVE must be logged out.", "Fixed: characters you removed from the saved client order no longer come back.", "Map: your characters now show in their own box above the hover card instead of beside their rings. Dimmed sov icons now have a tooltip.", "Alerts moved below Intel in the settings menu. About has a new Roll back button. The Memory popout shows the % inside the bar." }),
        new("0.20.26", "Character and client switching modes", new[] { "New Switching mode in Hotkey Options: Character (default) or Client. Only the chosen mode's keys are active; the other mode's settings are kept.", "Several characters can share one jump-to key; it jumps to whichever is logged in, and warns if two are.", "\"Login N\" is now \"Client N\" in the per-client hotkey rows." }),
        new("0.20.25", "EVE UI tools, alert sound fix", new[] { "Fixed: your chosen alert sound never played - the built-in chime played instead.", "New Export button next to Import in the profile bar.", "Uninstall asks whether to keep your settings and profiles.", "Popout layouts survive updates, and settings cards remember whether they were open or closed." }),
        new("0.20.24", "Intel timing, disable intel, memory popout", new[] { "Intel rings last 10 minutes: red (or blue) for 5, white for 5. \"clr\" clears a system at once. Only the latest report per pilot stays on the map.", "New tray items: Disable / Enable Intel, and a Performance menu with a Memory popout.", "Thumbnails can fill a chosen screen area (Grouping > Client order and positions).", "The update pop-up now lists what's in the version you're about to install." }),
        new("0.20.23", "Mining stopped, one alert per miner", new[] { "Mining stopped now alerts only when the game says a miner stopped, once per miner. The guessing timer and its option are gone.", "Alert sounds play off the main thread, and a sound the player can't open is refused when you add it.", "Asks before two hotkeys share the same keys.", "The log now records when the app stops responding." }),
        new("0.20.22", "Intel alert, blue rings, scanner fixes", new[] { "New alert: \"Intel report nearby\", within a jump range you set of any logged-in character.", "Map rings recoloured: red = intel or neut/NPC kill, blue = a kill by someone blue to you, white = a fresh \"clr\".", "Scanner and map: ship names in any language show the English hull name; the scanner shows the last 30 minutes in EVE time.", "Per-client hotkeys: \"+ Add client\" at the top and no 20-row limit. Saved Order is editable and no longer grows by itself." }),
        new("0.20.21", "Settings menu restructure", new[] { "Alerts is its own item in the left menu, between Switcher and Intel.", "General: Startup and tray icon and Features are now one box. The What's New card is gone." }),
        new("0.20.10", "Intel and zKillboard map markers", new[] { "Map: show recent Intel Scanner reports with ship brackets and hover details without the reporter name.", "Map: show zKillboard losses with one marker style for player and NPC kills; hover for the cause and killmail details." }),
        new("0.20.9", "Intel Scanner and map fixes", new[] { "Intel Scanner: show each report on its own row and scroll once per update.", "New Eden Map: darken system dots and show zoom from 0% to 100%.", "Sov upgrades: prioritize existing icons and accept pasted left arrows." }),
        new("0.20.8", "Jabber status build fix", new[] { "Jabber: fix the room status build error." }),
        new("0.20.7", "Jabber status", new[] { "Jabber: show No New Beacons status variants in the existing yellow." }),
        new("0.20.6", "Hammer Fleet link", new[] { "Doctrine links: \"Hammer Fleet\" (with a space) now links to the HammerFleet strategy thread, like \"HammerFleet\" and \"FNI\" already did." }),
        new("0.20.5", "Jabber duplicate lines", new[] { "Jabber chat: a room line is no longer shown twice. When the server replayed it on joining, its time differed slightly from the copy that came in live, so it was saved again. Replays are now matched to the saved line by room, sender and text within a few minutes.", "Duplicates already saved are merged when the app starts. Two identical lines from the same person within two minutes of each other count as one." }),
        new("0.20.4", "Jabber tabs removed", new[] { "Jabber: the row of tabs across the top of the window is gone. Everything you picked or added is in the drop-down list.", "Jabber: the header no longer overlaps when the window is narrow. The drop-down shrinks first, then the add box.", "Empty space in a window's header (next to the Jabber drop-down) now drags the window." }),
        new("0.20.3", "Settings layout fix", new[] { "Fixed the Performance page failing to load: a quote mark in a Top Programs note broke the settings layout." }),
        new("0.20.2", "Client speed options", new[] { "Memory and Client speed are now one card. The Exclusions card and the per-program limit option are gone.", "Client speed: choose how high the focused client is raised and how low background clients go.", "New: pause Game Bar capture and turn off network adapter power saving while EVE runs." }),
        new("0.20.1", "Window resize and active top line fixes", new[] { "Fixed the orange top line on the active window (Configuration, Pings, Jabber, Intel and the map): it was never turning on, because the window wasn't marked active yet when the app checked.", "Fixed resizing those windows: the edges and corners now resize them directly, since a window with no Windows frame can't use Windows' own resize." }),
        new("0.20.0", "Memory cleaner restrictions removed, trace warning", new[] { "Removed the \"don't auto-trim programs used in the last X minutes\" setting. Memory-use trims no longer wait between passes, and the memory check runs every 5 seconds.", "Memory trace: a blocked older recording now shows an orange warning, and saving waits up to 3 minutes." }),
        new("0.19.98", "Cache size in GB, trace timer", new[] { "The standby cache size for the memory-use cache clear is now set in GB (1 GB by default, decimals like 1.5 allowed) instead of MB.", "The memory trace shows a live timer while it records (time so far, total and seconds left), then the result once it has saved. Start is greyed out while a trace runs." }),
        new("0.19.97", "Smarter memory cleaner, channel list", new[] { "Trim when memory use exceeds: the biggest programs are trimmed first and it stops once you're under your limit. Checks every 5 seconds.", "New Aggressive option clears the whole standby cache. The memory trace saves more detail.", "Intel chat channels are now a list with Add and Remove. Jabber has a single Connect / Disconnect button." }),
        new("0.19.96", "Ansiblex network and sov upgrades", new[] { "Intel > Settings has new Ansiblex Network and Sov Upgrades cards: paste the list, press Read, then Import.", "Bridges draw on the map as lines (with a Show on map switch and opacity slider). Sov upgrades show as icons under each system.", "New built-in alert sound: Hostile." }),
        new("0.19.95", "HISA native map data", new[] { "Map V5.0 and V5.1 now draw HISA's own map data, shipped with the app (about 21 MB).", "The map loads in the background and keeps your zoom and position when Activity is toggled.", "The Jabber title bar no longer overlaps on narrow windows." }),
        new("0.19.94", "HISA map layouts", new[] { "The HISA map styles now place systems the way HISA does: the universe and region overview use CCP's flat 2D map, and each region uses HISA's hand-made region layout (with the neighbouring systems around it). Wormhole systems, which have no 2D position, are left off the universe view as in HISA.", "HISA's map positions and region layouts ship inside the app (MIT, credited in THIRD-PARTY-NOTICES.md)." }),
        new("0.19.93", "Build warning clean-up", new[] { "Cleaned up the build warnings: empty text boxes, the Jabber message box and the map status line are handled safely, and the map search no longer runs as an empty async task." }),
        new("0.19.92", "Window outline, Jabber drop-down and map fixes", new[] { "The orange outline and the orange top line on the active window are back on Configuration, Pings, Jabber, Intel and the map: these windows no longer use the Windows frame, and their edges and corners resize them.", "The Jabber channel drop-down (and the add-address box) are compact again, and the drop-down list rows are smaller.", "Fixed the New Eden map showing nothing in the HISA styles: systems are now placed on the map's own scale, with north at the top. The map's search box and drop-downs are compact too." }),
        new("0.19.91", "Avalonia build fixes", new[] { "Build fixes for the Avalonia interface: the app's colour palette is now IronTheme (Theme clashed with Avalonia's own Theme property on every window), plus missing usings and Avalonia API differences.", "Added the missing HISA map adapter, so the HISA map styles build their universe, region and region-overview graphs from the bundled snapshot.", "The saved Jabber password keeps using Windows encryption (DPAPI) now that WPF no longer brings it in." }),
        new("0.19.90", "Build fix for the HISA map renderer", new[] { "Fixed the build: the app no longer compiles the bundled HISA map renderer's files a second time (\"Duplicate attribute\" errors). HISA is built only as its own project." }),
        new("0.19.89", "Full Avalonia interface", new[] { "The whole interface now runs on Avalonia: every window, the tray icon, dialogs, hotkey recording and thumbnail overlays.", "Dialogs no longer freeze the app. Colours use a built-in picker; folders, sounds and imports use the standard Windows file dialogs.", "The tray menu is a native Windows menu and comes back by itself if Explorer restarts." }),
        new("0.19.88", "Jabber channel removal, links and connection status", new[] { "Right-click a chat in the Jabber drop-down to leave a room, remove a contact or drop a saved tab.", "URLs in chat messages, topics and doctrine fields are clickable. Added doctrine links for TFI and Crusaders.", "The Jabber indicator no longer flips to disconnected while connecting." }),
        new("0.19.87", "Intel settings and Jabber chat polish", new[] { "Windows notifications now stay off when saved; Jabber ping balloons have their own checkbox (off by default).", "Configuration > Intel has a Settings page plus Scanner, Map, Pings and Jabber buttons. Settings holds the Jabber login and the chat-log channel list.", "The Intel scanner resolves names through ESI, links to zKillboard and shows each line's age. The map opens from an offline universe snapshot.", "Jabber chat is simpler: one header drop-down, readable channel names, coloured status words and dated history." }),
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
          new("0.19.41", "Complete Settings cleanup", new[] { "Removed obsolete download handlers that broke GitHub validation.", "Removed unused automatic-update fields." }),
          new("0.19.40", "Fix update button build", new[] { "Resolve the Update button at runtime to avoid missing generated XAML field." }),
          new("0.19.39", "Manual updates and settings cleanup", new[] { "Updates require a click and show release notes.", "About and General menus simplified.", "Disable Switcher submenu stays open for multiple selections." }),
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
        new("0.9.4", "Detailed logging", new[]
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
            "Log Monitoring (reads the EVE logs): alerts for incoming damage and mining that has gone quiet, plus the solar system shown on each thumbnail.",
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





