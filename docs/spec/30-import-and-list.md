# 30 - Import and list

### Import
- Drag & drop of single files, multiple files and folders (folders scanned recursively), mixed selections allowed.
- Sidebar sub-items under Files and Conversion (spec/20) and menu File > Import files... (Ctrl+O, multi-selection of files) and File > Import folder... (multi-selection of folders):
  the standard Windows dialogs cannot pick files and folders in the same dialog. Drag & drop accepts mixed selections.
  These windows and Watch folders > Add folder... open on the folder last chosen in this session when it answers within 2 s (checked in the
  background), otherwise on Documents: Windows' own memory of the last folder is not used, as its window hangs on a share that does not answer
  (user report 2026-11-16).
- Menu File > Import path...: a text box where the user types or pastes a path. Accepted forms (normalised in Core):
  `\\server\share\...`, `server\share` / `10.0.10.100\share` (leading backslashes missing), `//server/share/...`,
  drive paths (`D:\Media`, mapped drives), surrounding quotes (as copied from Explorer). Unreachable paths show a clear reason.
  A "Saved servers" list above the box, always there (user 2026-11-06; with nothing saved it says "No server saved: add one in Settings > Network shares"), fills it with `\\server\` (the user adds the
  share name). "Browse..." opens the Windows folder dialog (its own STA thread, never the UI thread) at the valid path in the box, otherwise
  at the picked saved server (`\\server`: Windows lists its shares), otherwise at its usual place; the chosen folder goes in the box.
  "Save path" stores the (valid, normalised) path in `Import.SavedPaths` (newest first, no duplicates, at most 50; reset to defaults clears
  them); a "Saved paths" list, always there too (with nothing saved "No path saved: use Save path below"), puts a saved path back in the box, "Remove" forgets the picked one.
- Accepted types: video, image, audio (extension list editable in Settings, with sensible defaults).
- Unsupported files are skipped; show a summary ("12 files skipped") with the details (path and reason) available on demand.
  Unreadable folders (access denied, network path gone, link loop, link that cannot be resolved) are listed in the same summary. Hidden files are imported; protected system files and folders (hidden + system, as Explorer hides them, e.g. Thumbs.db, $RECYCLE.BIN) are skipped. Junctions and folder links are followed after the real folders, so a link never takes the place of the folder it points to.
- The same full path imported twice is ignored (case-insensitive comparison of the normalised full path). Known limit: the same share
  imported once through a mapped drive and once through its UNC path counts as two different paths.
- Files imported on their own (not inside a dropped/chosen folder) appear under a root node for their parent folder; files from the same
  folder share that node.

### Network folders
- UNC paths by server name or IP (`\\10.0.10.100\share`), mapped drives and long paths (> 260 characters) work like local folders.
- The scan runs in the background and fills the list in batches; the status bar shows "Scanning... N files found" with a Cancel button.
  Cancel frees the UI at once even when Windows is still waiting on a slow or dead server.
- A server that disappears mid-scan, a missing share or access denied: that folder goes into the skipped summary with the reason;
  files already found stay in the list. Never a crash.
- When a share needs a login that Windows does not have yet, the app shows the standard Windows credential prompt (with "Remember my credentials"),
  then scans again only the folders that failed; the import summary covers both passes. Clear or Cancel while the prompt is open stops
  the retry. Windows 11 blocks guest (no password) access to shares by default: the error message says so.
- Settings > Network shares: a list of servers (name or IP) with user name and password; Add / Edit / Remove / Test connection.
- Settings > Network shares > "Force analysis timeout on network disks" (user 2026-11-06), hint "0 to 50 seconds. 0 = no analysis.": check box, off by default, and a value from 0 to 50 seconds in steps of 0.5 (another value is corrected to the nearest step). Off: the normal 30 s, and the value is always 30, also in a saved file; it goes back to 30 when the option is switched off. 0: files on network disks are not analysed, no ffprobe starts; they show empty cells, no icon, a neutral status bar count ("12 files not analysed") and filters count them ("12 not analysed"); they are analysed as soon as the value is no longer 0 or the option is off. Waiting files follow a change; files already running keep their time. Local disks are never affected.
  Server = IP address or computer name (OFFICE-PC, nas.local; a pasted \\server\share keeps only the server); Windows keeps one login per
  name, so the IP and the computer name are two different servers. User name = an account on the target: user or COMPUTER\user for a local
  account, the account email for a Windows PC with a Microsoft account, DOMAIN\user or user@domain for a company domain. Both boxes explain
  this in their placeholder and tooltip.
  The PASSWORD is stored ONLY in Windows Credential Manager (encrypted per Windows user): never in settings.json, never logged, never shown again.
  settings.json keeps only server and user name. Removing an entry also deletes its Windows credential. A credential remembered from the login
  prompt adds the server to this list. Windows itself uses the saved credential, so Explorer also opens that share without asking.
  Export settings carries server and user name but NOT the password (it must be typed again on another PC).
  Reset to defaults keeps this list (it mirrors credentials stored in Windows, which can only be removed here). "Test connection" checks
  the typed user name and password. An empty password box means the account has no password (requests 9, as in the Windows login prompt: a server that asks for a login to an account without a password failed the test, which tried the Windows user instead): Save stores the login with no password, Test tries it with no password; only for the user name already saved for that server does Test with an empty box try the saved login. Without a user name Test tries the login Windows has for the server.
  "Ping connection" opens a Command Prompt window running `ping -t <server>` (cmd /k, so it stays open after Ctrl+C); only plain names and
  IPv4 addresses are passed to cmd (letters, digits, dot, hyphen, underscore), anything else is refused with a message.

### Watch folders (decisions R1-4, R1-7, R1-7b, R2-1, R2-5, R2-6)
- Every watched folder has a number, its ID (WF1, WF2...): a new folder takes the lowest free number from 1 (`Watch.Folders[].Id`); it shows
  in the panel row ("WF1") and in the eye of its folder row.
- Button "Watch folders" (eye icon) in the toolbar of the Files window, right of Toolbar (requests 7; it was a sidebar sub-item): opens and closes the Watch folders panel, pressed while it is open
  (the open state is remembered, `Ui.ShowWatchPanel`). It shows the number of new files not seen yet as a badge, also on the collapsed rail.
- The panel is a band above the list like the Filter rows (title "Watched folders", "Add folder...", "Mark all seen"), one row per folder:
  state dot and word, path, "Watching" check box, "Subfolders", "Notify", number of listed files, how it is watched, Refresh, Remove.
  At most 5 rows show, then it scrolls. Kept in settings (`Watch.Folders`: path, subfolders, notify, watching).
  - State: "Watching" in green (box on: watched automatically), "Stopped" in red (box off: read again only with Refresh), "Not reachable" in amber
    (tried again every 60 s while Watching), "Reading..." with an animated indicator while it is read.
    A watched folder on a share that asks for a login or refuses a permission (requests 9) opens the standard Windows login prompt, once for each share while it stays refused: a cancelled prompt does not come back at every reading, Refresh asks again; after a login every watched folder of that share is read again at once; a failed login is written in the folder tooltip and the log. A local folder never opens it.
  - How, shown while Watching: "live" on local disks (Windows change events; a burst is read 2 s after the last change, at most 10 s after the first);
    "live + every 60 s" on network folders (UNC and mapped network drives): Windows change events as on local disks, plus a full safety reading every 60 s,
    right after the change events report an error and right after the folder is reachable again. When Windows refuses the change events of a network folder
    (some NAS), it shows "every 60 s" and the tooltip says why.
  - Refresh reads the folder again now, Watching or Stopped. Every reading compares the files with the last one: new files are added, files that are gone
    leave the list, files with another size or date are analysed again.
  - Add folder... opens the same folder window as Import folder... (decision R5-2); several folders can be chosen at once and are added in order
    (network paths work). A folder already watched, inside a watched folder or containing one is refused with a message (the next ones are not added).
    A new folder starts Watching, with Subfolders and Notify on, and is read at once; its files are not "new".
  - Remove asks "Stop watching <name>?" with "Remove from list" (its files leave the list), "Keep in list" (they stay as normal imported files) and Cancel;
    a folder with no file in the list is removed without asking.
  - Switching Subfolders off removes the files of the subfolders from the list (no "gone" message); on reads the folder again.
- At start every watched folder is read again (Stopped ones too, once); only Watching folders are then watched.
- In the list a watched folder's open/close arrow sits in the column under the Open/Close all folders icon (right of its check box), and in the
  name cell, where other folders have their arrow, it shows an open green eye (Watching) or a crossed-out red eye (Stopped) (decision R5-2: swapped)
  with the folder's ID as a bold number at its bottom right in the same colour, without a background (decision R2-7), and the state as tooltip.
  Its subfolders, when it watches them, show a grey eye without ID after their folder icon (open while Watching, crossed out while Stopped;
  the nearest watched folder above counts) and keep their own arrow (requests 6).
  Watched folders go down by ID, WF1 first: the top-level folders of the list (watched ones first, then the others by name), the panel rows and the
  Log buttons (decision R2-7).
  Files added by a reading after the first are "new": a 3 px bar in the theme colour at the left of the row until the row is selected or "Mark all seen" is used.
  A new file still being written (its size or date changed within 2 s, or it cannot be opened for reading) waits with an hourglass and the tooltip
  "Still being copied"; it is analysed once it is stable, or after 60 s even if it never opens for reading (some programs keep their files open).
- Clear list removes only the files that are not in a watched folder (the question says how many stay). Remove from list works on watched files as on others;
  a later reading brings a removed file back only if it changed.
- Messages: new and gone files are collected in their own message bar above the normal one, e.g. "Watched folders: Delivery 12 new, 3 gone"; it stays until Close
  (like an error), "Details" lists the files in columns: when, name, folder, new or gone (newest first, at most 500; decision R3-1). For folders with Notify on, a Windows notification "12 new files in Delivery" (one per folder every 10 s at most,
  none while the app is the active window); a click on it brings the app to the front on the Files page.
  Settings > Notifications "Play a sound for new files in watched folders" (off by default) with its own sound row: the Windows sound
  "Windows Foreground" by default, or the user's WAV (Browse, Default, Test).
- History of a folder: one "Log WF<id>" button per watched folder in the menu bar, left of Log, green while Watching, red while Stopped, amber while not
  reachable. It opens "WF<id> <name>: history" over the Files page: a table When (date and time) / Name / Folder / What happened (Added, Gone, Changed),
  newest first, the last 1000 events of that folder, kept between sessions (`watch-log.json` next to the settings); "Clear" empties it. The first reading
  of a folder (what was there already) is not logged. Removing the folder deletes its history.
- View "WF updates" in the view drop-down: only the files marked new and not seen yet, of every watched folder, without folders like "Files only"
  (each row's tooltip has the full path). A file selected in this view loses its mark but stays shown until the view changes or Mark all seen;
  Mark all seen empties the view, and an empty view says "No new files in watched folders". Filters and commands work as usual on the files shown.
- Settings > Storage "Keep the analysis of watched folders between sessions" (on by default), separate from "Save analysis cache": the results of watched
  files go in their own file (`watch-cache.bin`, same rules: same path, size, date and ffprobe), so at start they show their values without a new analysis.
  "Delete" next to it empties that file. Files in watched folders never go in the normal analysis cache.

### List view
- Hierarchical tree: root folder > subfolders > files, collapsible. Subfolder names are shown as nodes.
- Implemented as a flattened, virtualised list of the visible rows (indentation + expand arrows), not a tree control. Every row is 24 px high;
  the controls of a row are built once and reused for the rows that scroll into view (user report 2026-11-15: building them again for every row
  made scrolling with the wheel or the bar slow and Open all folders block the app). Page Up and Page Down scroll the list a page and leave the selection.
- The selected row has an outline of 2 px in the colour of the text, drawn above the row so nothing moves (user 2026-11-06): no group can have that colour, so it never looks like the highlight of another group. The light selection fill stays under it.
- Sort (user 2026-11-05): a click on a column title sorts by that column: lowest first, again highest first, again the original order (natural order of the names); an arrow on the title shows the column in use (saved; dropped when that column is turned off). Numbers compare as numbers (resolution by total pixels, aspect ratio by its value), texts in natural order, and a file without a value (- or ?) goes last in both directions; equal values keep the order of the names. Files sort inside each folder and folders stay by name; in "Files only" all the files sort together. While the analysis runs the rows move at most once a second, the selected row stays selected, the list does not jump to it, and nothing moves while a name is being edited.
- View of the list (user 2026-11-05, drop-down since 2026-11-06): a drop-down in the toolbar (saved, default Full Path; a settings file saved with the old "File folders only" switch on opens in File folders): "Full Path" (the whole tree; user 2026-11-06, it was "Tree"), "File folders" (below), "Files only" (only the files, no folder rows, each row's tooltip has the full path; filters, name alerts, checks and commands work as usual) "By group" (below) and "WF updates" (the new files of the watched folders, see "Watch folders").
- "Selected" view (decision R5-2): the files without any folder (like "Files only"), the checked ones on top and the others below, each part in
  the column sort (or the list's own order); checking or unchecking a file moves its row at once.
- "By group" view (user 2026-11-06): the files without any folder, divided by the groups of Accepted files (spec/40), in the order of the groups, then "Rejected" (their rows are red) and "Not decided" (no colour: waiting, stopped, timeout, not analysed, unreadable, or no group could accept or reject it as the values its rules test are "-" or "?"). A file shows once, under the first group it matches. Each section is a row that closes with its arrow or Left/Right, with the colour of the group, a check box for all its files (with the "2/5" count of a partly checked section), and in its title the number of files and their size, which also shows in the Size column; its tooltip lists the rules. Inside a section files follow the chosen order. A section with no file to show is left out. Files move between sections as their analysis ends and as the groups change; filters and "Not analysed" apply as usual, and Analyse again on a section reads all its files. Without an active group the view is the same as Files only (auto-decided).
- "Not analysed" (user 2026-11-05): was an on/off switch that hid the files without values. Out of the UI since 2026-11-06 and its code removed in M6 (decision M6-4): every file is listed; a settings file with the old `hideNotAnalysed` key still loads and the key is ignored. Files waiting for their analysis are only left out by a filter on a technical value ("Values not known yet").
- "File folders" view: the list leaves out
  the tree: only the folders that directly contain files are shown, each under its own name at the top level (in tree order; the tooltip
  has the full path; a drive root or bare share shows its path), with their files below. Such a folder row stands for its OWN files only:
  check box, "2/5" count and size leave out the subfolders, which have rows of their own. Collapsing hides only its files. Filters, name
  alerts and list commands work as usual; checks stay when the switch changes.
- Size column: the size of each file (taken from the directory listing, no extra request per file, also on network shares); folder nodes show
  the total of the files they contain. Units like Windows Explorer (base 1024, "KB", "MB", "GB"); the tooltip shows the exact byte count.
- Status bar: number and total size of all files in the list ("1,234 files - 12.4 GB"), plus number and size of the checked files when any
  are checked ("37 checked - 1.8 GB"); updated on import, remove and clear.
- A checkbox is ALWAYS visible on every file row (and on folder nodes: checking a folder checks all its files).
- Range checking (user 2026-11-03): Shift + click on a checkbox gives every visible row between the anchor and that row the clicked row's
  new state (checked or unchecked); the anchor is the last row checked or unchecked without Shift and does not move on Shift+click (like
  Explorer). Shift+Space does the same from the keyboard on the selected row. In the range, files and collapsed folders (all their files)
  count; an expanded folder row is skipped, so a range ending inside it never reaches its files below the range.
- Partly checked folder (user 2026-11-03): its check box is empty with a theme-coloured border and a dash, and the count "checked/files"
  (e.g. "2/5") is shown next to the folder name in the theme text colour, with a tooltip "2 of 5 files checked". Fully checked or
  unchecked folders show no count.
- Header controls: "Select all / Deselect all" checkbox, then (decision R1-3) an icon that opens every folder when one is closed and otherwise closes them all (two chevrons down / up, tooltip "Open all folders" / "Close all folders"); both sit in the locked area at the left (64 px: check box 36 + icon 28) and never scroll sideways; the columns start after it, the row check boxes stay under the header one. A "Clear list" button in the toolbar removes ALL files from the list (ask confirmation).
- Bottom of the list (decision R1-1): the scroll bars of the list never hide (visible without moving the pointer over the list), and 24 px of empty space after the last row keep the last file above the sideways scroll bar when scrolled to the end, also with the Render Queue open.
- Edit menu (user 2026-11-03): Check all (Ctrl+A), Uncheck all (Ctrl+Shift+A), Invert checks, Expand all folders, Collapse all folders,
  Remove checked from list... (Delete). Remove asks confirmation ("Remove the N checked files from the list? Nothing is deleted from
  disk.") and only drops them from the list; with nothing checked it does nothing. The shortcuts work on the Files page, not while typing
  in a text box and not while a dialog of the page is open.
- Rename (user 2026-11-03): "Rename" first in the Toolbar row (requests 9; it was first on the left of the top bar) and "Fix names...", Edit > Rename selected file (Enter; also double click or right click > Rename on the row), Rename checked files...,
  Fix names of checked files..., Undo last rename (Ctrl+Z). Behaviour and safety rules: spec/35.
- Filter (user 2026-11-03):
  - Search, always in the Files window (decision R1-1, 2026-11-14; it replaced a Search button in the sidebar whose closing rebuilt a long list in seconds):
    in the toolbar row at the left of "Clear list": the search box, "Folders", the "Filter" button and "Clear" (clears the search and the conditions).
    Ctrl+F puts the focus in the box and selects its text. A row under the toolbar shows "Showing N of M files" while a filter hides files, and the conditions while Filter is open.
  - Quick search box (Ctrl+F): the name contains the text (case-insensitive); with `*` or `?` the whole name must match the
    pattern. "Folders" (decision R1-2): the folder names are searched too; a folder whose name matches is shown with everything inside it
    (a root folder counts by its own name, not its full path). Clear keeps the Folders choice; it is not saved between sessions.
  - Clearing a search on 50,000 files takes well under a second (UI test with a 1.5 s budget).
  - "Filter" button (next to the search box) opens the advanced panel in the row below (the button shows "Filter (N)" with N usable conditions). Each condition is
    field / operator / value: Name (contains, does not contain, starts with, ends with, is, matches pattern, matches regular expression),
    Extension (is / is not, a list such as "mp4, mov"), Type (is / is not video, image, audio), Folder (contains, does not contain,
    starts with: the parent folder path), Size (at least, at most, between; "700 MB", "1.5 GB", base 1024), Name alerts (yes/no),
    Checked (yes/no). "Match all conditions" or "Match any condition", and "Show files that do not match" (invert). A condition without a
    value hides nothing; a bad regular expression or size is reported under the conditions and skipped.
    In a text value (Name, Extension, Folder and the text fields of the media, also in the highlight rules of spec/40) `*` stands for any characters, also none (user 2026-11-16): "Video codec is NotchLC*", "Name starts with *_v2"; every other character means itself. The value box says so in its tooltip. "matches pattern" keeps `*` and `?`; the quick search already took both.
  - Media parameters become filter fields with M3 (probing; user 2026-11-03): video codec (HAP, HAP Alpha, HAP Q, NotchLC, ProRes incl.
    4444, H.264, HEVC, DNxHR, VP9, AV1...), alpha channel (yes/no), audio (yes/no, channels, audio codec), resolution, frame rate,
    duration, bit depth, interlaced, and every other media column (width, height, total pixels, aspect ratio, bitrate, sample rate). Files whose value is not known (not analysed yet, unreadable, timeout, or not known from the metadata, spec/40) are left out and counted: "Showing 12 of 500 files - 40 not analysed yet, 2 could not be read, 3 not known from the metadata"; the list updates by itself as the analysis goes on. This also applies to negative conditions ("is not HAP" does not include a file not analysed yet). User 2026-11-05.
  - Fields offered (user 2026-11-06): the field box of a condition lists Name, Extension, Resolution, Frame rate, Video codec, Size by default. Settings > Filter fields turns each field of the list above on or off (at least one stays on; "Default fields" goes back). A condition or saved filter using a field turned off keeps working and keeps that field in its box. Reset to defaults restores them.
  - Quick search AND advanced filter. A folder shows only when files below it match. "Showing N of M files" + "Clear" while active;
    "No files match the filter" when nothing matches.
  - Scope: while a filter (or "Show only files with name alerts") hides files, folder check boxes, the header check box, Check all,
    Uncheck all, Invert checks and Remove checked act only on the files shown; hidden checked files stay checked.
  - Saved filters: a name + Save filter stores the panel's conditions (Settings, newest first, same name replaces, at most 50); the
    "Saved filters" list loads one; Delete removes it. Reset to defaults clears them (like saved paths).
- Right click on a row (user 2026-11-05): Rename, then "Copy <column>" for the value of the cell under the pointer as shown (not offered on an empty cell or on the Name cell), "Copy name", "Copy full path", "Copy row" (the name and every column shown, separated by tabs, ready for a spreadsheet). The copy items are disabled outside a row. The menu acts on the row under the pointer.
- Right click on a row also has (M4), after Analyse again: Show in Explorer, Open in MediaInfo, Open in player, Convert, for the row under the pointer, grey in the same cases as the icons.
- Toolbar with the functions (user 2026-11-06): the button "Toolbar" first on the left of the top bar (requests 7, it was in the sidebar; Rename moved into the row by requests 9; then
  "Watch folders", a divider and the view of the list; saved, default on), pressed while open, opens a row under the toolbar. While off the row is not there at all and takes no room; the button stays.
  Order (requests 9): the title "Toolbar", then Rename, Name alerts (spec/45), Versioning | Convert, Copy to..., Move to... | Compare frames, Analyse selected (spec/40),
  Remove from list, Export list (spec/40); | is a divider. Open in player has no button any more (requests 9): a row opens in the player from its icon or its right click menu.
  Rows under the top bar (requests 9): Toolbar, Name alerts, Watch folders, Filter, in this order. A 2 px line in the theme colour runs under the last open row, just above the column titles (under the top bar when no row is open; the size of the closed Render Queue line, also while the queue is open; user 2026-11-17); between two open rows the line is dashed; a grey line divides the top bar from the first open row. The Name alerts row belongs to the Toolbar row: it shows while name alerts are on and the Toolbar row is open, and closes with it (user 2026-11-17; the alerts stay on, "Show only files with name alerts" goes off). The Toolbar, Watch folders and Filter rows start with their title.
  Its functions apply to the files with a check mark that are shown (checked files hidden by a filter stay out, like Remove checked), not to the highlighted row; the list stays single-selection:
  - Convert: loads the checked files into the Render Queue panel and opens it (spec/60); grey while no file is checked.
  - Copy to... and Move to...: copy or move the checked files to another folder, with preview and confirmation (spec/35 "Copy and Move").
  - Remove from list (same confirmation as Remove checked; does not delete anything from disk).
  - Versioning ("Older versions" until decision R5-2; after the file versioning of PIXERA; works on the files shown, checked or not, enabled
    while the list has files): a version tag is the suffix begin and a number at the end of the name, before the extension, optionally
    followed by ONE of the suffix ends (requests 6; defaults "_v" and "_frame<n>", so clip_v1, clip_v01, clip_V001, clip_v02_frame784;
    "<n>" in a suffix end is any whole number). Any other text after the number means no tag (clip_v8bit, clip_v03_take2). With two tags
    the last counts (clip_v2_v03: version 3 of clip_v2). A name without a tag is version 0 (clip.png is older than clip_v01.mov). Files are
    versions of one file when the name before the tag is the same and they are in the same folder, or anywhere with Across folders on
    (requests 6); the extension does not count (clip_v1.mov and clip_v2.mp4: user report R5-1), except the extensions kept apart
    (requests 6, default "wav, mp3" in the field): a file with one of them is a version only of files with the same extension. Numbers
    compare as numbers (v10 after v9; leading zeros do not count; more than 9 digits is no version). A set counts when it has at least two
    different numbers, or two tagged files with the same number. The button checks each older version and unchecks the latest, or, with
    "Check only the latest version", the other way round; other files keep their check mark. Tagged files of a set with the same number
    (_V2 and _v02: twins, requests 6) are all checked, whatever the choice, and get an alert icon after the name with the names of the
    others as tooltip, until the next Versioning (files without a tag are never twins). A message gives the count ("2 older versions of
    1 file checked; the latest version of each is left unchecked." / "1 latest version of 1 file checked; the older versions are left
    unchecked.", plus "N files share their version number with another one: all checked and marked with an alert."), says none was found,
    or that Versioning is off. The tooltip says what the button will do.
  - Settings > Versioning (decision R5-2, requests 6), saved at every change: Suffix begin (default "_v"; empty turns Versioning off),
    Suffix end boxes (default one box "_frame<n>"; Add suffix end adds a box, up to 8, each with Remove; empty boxes are not saved; a name
    ends with one or the other, never two), Kept apart (extensions, default "wav, mp3"; typed with spaces, commas or semicolons, saved
    lower case without dot; empty: every extension counts as one), Across folders (default off), Case sensitive (default off: capital
    letters count neither in the suffixes nor in the names; folders never), "The Versioning button": Check the older versions (default) /
    Check only the latest version, a "Try a name" box that says what the settings find in a name (not saved), and Reset to defaults.
    Suffixes are cut at 32 characters.
- Per-row action icons live in a dedicated "Actions" column PINNED at the right edge of the list (always visible, never scrolled away
  by horizontal scrolling or hidden by column settings). Order, left to right: Show in Explorer, MediaInfo, Player, Inspect frames, Convert.
  Icons are always visible (not only on hover), with tooltips; unavailable actions are shown greyed out with an explanatory tooltip. Convert loads that file into the Render Queue panel and opens it (spec/60).
  A folder row has only Show in Explorer; a section of the By group view has no icon. The title "Actions" is pinned above them. A row leaves room at its end, so scrolling sideways brings the last column out from under the icons.
  A small > button fixed at the right of the title closes the column (decisions M4b-8, M4b-12): only the Convert icon stays, lit (accent colour) while the
  file is in the Render Queue, and < above it opens the column again. Open by default; the choice is saved in the settings. A 1 px white line marks the
  left edge of the column, on the title and on every row; the title stays exactly above the icons whether the vertical scroll bar shows or not
  (the titles leave room for the bar only while it is there; user report 2026-11-15).
  A launch runs off the UI thread; if it takes more than 300 ms the status bar shows an indicator and what is running. A file or folder gone from the disk, or a program that does not start, gives a message, not a crash.
  The checkbox sits at the far LEFT of the row, before the name.
- Show in Explorer: opens Windows Explorer with the file selected (SHOpenFolderAndSelectItems,
  not a hand-built command string, so paths with commas, spaces and accents work). On a folder node it opens that folder through the shell, never creating it; on the command line of explorer.exe a comma would split the path.
- Per-row Convert icon converts only that file; the toolbar Convert converts all checked files.

### Converted files shown under their source
- After a conversion finishes successfully, the output file is added to the list as a CHILD row directly under its source file,
  even if it was saved in a different folder (the relation is logical, not folder-based).
- Clear visual relation: indented under the source, a connector line / left accent bar, a "link" arrow icon instead of the folder icon,
  and a small tag with the conversion target (e.g. "HAP Q", "MP4 Standard", "WAV"). Tooltip shows the full output path.
- The source row gets an expand/collapse arrow when it has converted children; children are expanded by default and can be collapsed.
- Children are normal rows: probed with ffprobe (columns, highlight rules apply), checkbox, action icons, removable from the list
  (removing a child never deletes the file). Converting a child creates a nested child under it.
- Removing a source row from the list also removes its children from the list (ask confirmation); files on disk are never touched.
- Skipped or failed conversions add nothing. If an existing output is overwritten, update the existing child row instead of duplicating it; a listed original overwritten with "Allow overwriting files" on (decision R2-3) keeps its row, with the new size, and is analysed again (also when a Display Builder save replaced it).
- Same full path is never listed twice (duplicate import rule applies to children too).
- The visual style of "converted child" rows must be clearly different from folder-hierarchy nodes.
- As built (M5): an accent line on the left ties the row to its source, an accent arrow replaces the file icon, and a small accent tag after the name names the target
  (e.g. "HAP Q", "ProRes 422 HQ", "MP4 Standard", "WAV"). The row counts in its source's folder (totals, check box, Remove checked).
  With a filter, a source that does not pass is still shown when a file converted from it passes. "Files only" keeps converted rows under their source;
  "By group" lists every file in its own group, converted ones included. The output size is read off the UI thread.
- Files that cannot be probed show an error state with the reason, never a crash.

## File name alerts in the list
- Rows whose file name triggers a filename-alert criterion show a warning icon and the offending characters in the alert color. Full rules, settings and tests: `45-filename-alerts.md`.
