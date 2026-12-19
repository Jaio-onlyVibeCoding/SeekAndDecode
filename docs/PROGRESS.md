# Progress (keep this file current; it is how a fresh session knows where we are)

Short by design: it is read at the start of every session. Keep the current state, what is open and the notes that still apply; move the detail of closed work to `docs/PROGRESS-archive.md` (evidence, measurements and history up to M4, read it only when needed).

## Current state
- M6 "Settings transfer, diagnostics, release" IN PROGRESS (decisions M6-1 .. M6-5; steps in docs/milestones.md). Steps 1-7 DONE:
  1 Core SettingsTransfer + SettingsImportCatalog; 2 Infrastructure SettingsTransferFile + SettingsPathChecker (share root asked once);
  3 File > Export / Import / Undo settings import dialog, Guide, spec/10; 4 version 1.0.0, notices current; 5 "Not analysed" code removed;
  6 reviewer stability pass (7 findings fixed: dialog never stuck busy, undo before apply and only when idle, watched folders matched by path,
  menu off + error/close overlays on top, offline shares asked once); 7 release build PASSED with selftest (settings export/import line),
  SHA-256 14372FA3...CADD8. Full verify after step 6: all green except the import-settings screenshot (new labels), baseline updated and looked at, screenshots rerun green (UI 786 + 1 skipped).
  Step 8 (Guide and UI review, decision M6-7) in progress: import dialog Expand all; Settings keeps its scroll place; Toolbar icon-only with bold-name
  tooltips; Cutter "Fade out + fade in" (wider Join after column); Guide rewritten in 8 chapters with submenus (build SHA-256 6EC54E7F...E724).
  Second round (same day): Help without Guide and About, "Your files are safe" highlighted, Settings in the user's order, Rename icon, Export list height.
  Step 9 minigame (decision M6-8, spec/90 rewritten): Corrupt Sector in Core (rules, six heroes, saved runs, screens, 8-bit drawing),
  child process --minigame (shared memory + named pipe, watchdog, kill-on-close job), panel at the right (sidebar Minigame, View, Ctrl+7, Settings >
  Appearance "Show minigame panel"), Guide (Getting started + Help > Minigame), selftest "minigame process" OK in 437 ms; full verify green;
  release build PASSED (SHA-256 C410EFC4...4AE4). Clean machine checked in
  Windows Sandbox (scripts/sandbox.ps1, M6-6); network not tested (no device). Checkpoint 2026-12-10 (M6-9): rules, Rules screen, stairs,
  last sidebar button, process SeekAndDecode-Minigame.exe, watchdog 15 s; build PASSED (SHA-256 8BE621C5...35F5). Then (M6-10): note over the
  whole panel, always closed at start; Kenney CC0 art (8bit/ git-ignored, scripts/import-minigame-art.ps1), hex map 7x11 with water/trees/rocks
  and 2-level hills, scene in Core drawn by Skia in the game process at the real panel size, retro font and buttons, Rules 5 pages, About credit;
  full verify green, build PASSED (SHA-256 D0F19544...5817). Then (M6-11) 3D: GLB reader + software rasterizer in the game process, square grid
  8 directions (diagonal 2), compact irregular maps with a sod, 8 Kenney themes, one glitch kind per sector, base + die, Range, chest (3 upgrades),
  plumes per hero, UI pack + board game icons + Kenney fonts; style approved by the user on test renders; full verify green, build PASSED
  (SHA-256 8225B57C...664C, exe 120.8 MB, +0.65 MB).
  2026-12-19/20 (M6-12): the user removed the game; the framework stays hidden (MinigameFeature.Enabled = false, placeholder game,
  panel/process/watchdog tests and selftest kept); About links the public source. Full verify PASSED (Core 1812, Integration 451 + 7
  skipped, UI 807 + 1 skipped; screenshots without the sidebar Minigame button looked at); build PASSED (SHA-256 5B866A42...376D, 113.8 MB).
  Step 10 (M6-13): README, publish-source.ps1 committed, private names made generic; dry run: branch "public" 1 commit, 746 files.
  Next: push to https://github.com/Jaio-onlyVibeCoding/SeekAndDecode and public Release v1.0.0 (exe, SHA256.txt, FFmpeg 9.0.2 + mpv
  0.42.0 source archives), each push confirmed by the user. Manual spec/80 items still for the user: clean machine, real 150/200% scaling, unplug destination drive,
  kill during a job and restart. Auto-decided in M6-5 to confirm at review: sound files in the path check, 3 s limit, repeated headings hidden,
  Reset also restarts watched folders and reloads the Render Queue panel; "Keep the analysis of watched folders" item sits under Storage.
- M5f "Cutter" CLOSED by the user on 2026-12-09 ("procedi") after one round of checkpoint changes (decisions M5f-1 .. M5f-11; spec/59 is current). Steps: 1 Core parts math + validation + segments; 2 Core
  commands (Exact / Fast, each part, audio only, tracks); 3 Infrastructure (Cut job, waveform, keyframes, child row "Cut", integration tests);
  4 Cutter page; 5 Send to Cutter + Preview in player (mpv EDL); 6 Guide, spec, UI tests, selftest, verify, build, reviewer.
  Step 1 DONE (Core/Cutter: CutModel, CutParts, CutTimeline; 22 Core tests; decision M5f-5). Step 2 DONE (CutExport + CutFormats: Same as source,
  size/rate from the source; CutCommand: Exact through SlideshowCommandBuilder.PlanSegments, Fast = copy per part (-ss on the key frame) + concat
  list; SegmentGraph all audio tracks; FrameIndex.KeyframeTimes; Core/Queue/CutJob, one job per part for "Each part"; 31 Core tests).
  Step 3 DONE (StepJobRunner replaces SlideshowJobRunner and runs Cut jobs; free space for cuts; waveform: Core WaveformBuilder + Infrastructure
  FfmpegWaveformReader; decision M5f-6 and the fixes the integration tests found; 22 integration tests on H.264, HEVC, VFR, TS offset, HAP,
  ProRes, WAV, Fast key frames, tracks, audio only, each part, source refused, cancel).
  Step 4 DONE (Cutter page Ctrl+6, decisions M5f-7, M5f-8; commit 1983ff6). Step 4b DONE (held-arrow sound, decision M5f-9: Core ScrubCommand,
  Infrastructure WinmmAudioScrubber with winmm waveOut, 350 ms hold; commit 501a187). Step 5 DONE (Send to Cutter: scissors in the Actions column,
  now 166 px, and the right-click menu, disabled for images, the open file keeps its parts; Preview in player: bundled mpv with an edl:// URL, parts
  at the file's own timestamps (mpv's EDL reads them, checked with real mpv); commit 8bb9e50). Step 6: Guide section "Cutter", spec/59, selftest
  cut (Exact, same as source, two parts reordered); verify PASSED (Core 1764, Integration 442 + 7 skipped, UI 768 + 1 skipped), build +
  `--selftest` PASSED on the published exe (SHA-256 1C779B9F...DBE8); screenshots files-*, cutter*, guide looked at and accepted.
  Reviewer fixes: I/O while the sound plays mark the cursor (not the frame on screen) and stop it; Alt+Tab stops the sound; the waveform of a
  video is shifted to its first frame; Add to queue, Preview and the sound wait for the first frame; the Fast free-space estimate counts the
  float sound of copied parts; Fast frame counts by binary search.
  Not verifiable here: hearing the scrub sound, real clips, mpv preview window (human checkpoint).
  Checkpoint round 1 (user, 2026-12-09: scrub sound and mpv window OK on a 4K stereo file; decisions M5f-10, M5f-11) DONE: Fast mode removed
  (7a91a95; Exact only, old settings with "mode" still load); every time hh:mm:ss:ff (sound: hundredths), digits filled from the right
  (Core CutTime), Go to too (f250 = frame); Start / End / Length typed in the table, second click on a selected row (Core CutParts.Edit;
  5401d1a); zoom of the bar: - / + / Fit, Ctrl+wheel, scroll bar row, view follows the cursor, waveform 100 peaks a second up to 1,000,000
  (Core CutZoom; ab47210). Guide topics Times, Zoom, Typing a start, end or length; spec/59. Evidence: verify PASSED (Core 1792, Integration
  436 + 7 skipped, UI 771 + 1 skipped), build + `--selftest` PASSED (SHA-256 60ECB5D8...C341); cutter and cutter-audio (zoomed, Length
  being typed) screenshots looked at and accepted. Reviewer fixes: a typed time updates its row in place (no rebuild: a click on another row
  selects it, the cursor stays); the zoom survives a video's index finding it longer; the end of the file as shown is accepted; a drag does not
  open the editor; the bar caches the waveform per column; FrameIndex.KeyframeTimes (Fast only) removed; spec notes the rounded-rate label limit.
  Round 2 (user screenshot tests/user/ui cutter.png: small window, everything on top of each other): the page scrolls instead (ScrollViewer,
  least width 600 + 16 + 430, the grid as wide as the window shows), smaller - / + / Fit buttons; new screenshot cutter 1100x700; verify PASSED
  (Core 1792, Integration 436 + 7 skipped, UI 772 + 1 skipped). Not rebuilt on request: dist/SeekAndDecode.exe (60ECB5D8) lacks round 2.
- M4b "Frame viewer" CLOSED by the user on 2026-11-09 (evidence, speed, review and the three rounds of changes in `docs/PROGRESS-archive.md`). M4 closed on 2026-11-07.
- M5 "Conversion" CLOSED by the user on 2026-11-10 after three rounds of checkpoint changes (decisions M5-9, M5-10, M5-11: group rules on the same column are alternatives; Start/Pause queue, one job at a time, icon buttons with short tooltips and Yes/No on the four removing buttons; compact panel and rows that never overlap; Select in the list on done jobs; film frame icon for Inspect frames; a click on an empty part of the queue clears the selection).
- M5e "Slideshow Builder" CLOSED by the user on 2026-12-09 after one round of changes ("procedi"; decisions M5e-1 .. M5e-8; spec/57 is current). User check round 1 fixed (M5e-8: conflict question on the page, scroll bar room, own setting off shows the sequence value, alpha codecs tick Transparent + amber warning, Windows colour dialog; build SHA-256 6A2402B5...A3DB). All 8 steps plus the
  reviewer's fixes (M5e-7). Page Slideshow Builder (Ctrl+5): item table (drop, Add files..., drag / Alt+arrows, remove; times hh:mm:ss:ff at the
  output rate; tooltip with the join used and a grey note when whole frames change a typed crossfade or gap), Own settings card, Sequence and
  Output cards (HAP / HAP Alpha / HAP Q / ProRes / MP4 H.264 / H.265; WAV / MP3 / AAC; transparent background), presets (page + Settings >
  Slideshow), folder + name, Add to queue (shared Render Queue, Slideshow icon), output imported into Files. "Add to Slideshow" from Files:
  toolbar, right-click menu, Actions column. Long lists rendered in groups into FFV1 files (M5e-4: 50 x 4K HAP to 1080p peak 1.8 GB instead of
  8.2 GB). Blocked with the reason: an output with the path of an item; an ffmpeg command too long for Windows (a sound export of hundreds of
  files with long paths). Evidence: verify on 2026-12-09: Core 1682, Integration 411 + 7 skipped, UI 738 + 1 skipped (the two 50,000-file
  timing tests and the fixed frame test failed under heavy load, all pass alone); build + `--selftest` PASSED (includes a short Slideshow
  export, SHA-256 7DD147BA...63F9); screenshots slideshow (3 sizes), slideshow-audio-queue, guide looked at.
  Not verified: real material in the user's tools (fades, sync, fill modes, alpha in a media server), long lists with real 4K files on the
  published exe, the real file dialogs, decimals typed with a comma (machine culture, as in the rest of the app).
  M5d2-4 (Timecoder Generate / Read as sidebar sub-items) DONE on 2026-12-09, accepted by the user on 2026-12-09 (M5f-4): no tab strip, the sub-items switch the tool,
  the last one is remembered (TimecoderSettings.LastTool), the line under the title says which tool is shown; Guide, spec/20, spec/58, tests, screenshots.
  Evidence: verify Core 1683, Integration 415 + 7 skipped, UI 744 + 1 skipped (the three large-list timing tests fail now also on the previous
  commit: machine load); build + `--selftest` PASSED (SHA-256 00114165...F9B4); timecoder and timecoder-read screenshots looked at.
- M5d2 "Timecode reader" CLOSED by the user on 2026-12-08 (real files read OK; decisions M5d2-3, M5d2-4). Generate / Read as sidebar sub-items (M5d2-4) done and accepted.
- M5d "Timecoder" CLOSED by the user on 2026-12-08 (default level -6 dBFS, M5d-8; a Rosendahl MIF4 reads the file, Reaper reads the metadata, the folder picker works).
- M5c "Screen Builder" CLOSED by the user on 2026-12-08 (details below).
- M5b "Display Builder" CLOSED by the user on 2026-11-14 (decisions M5b-1 .. M5b-10, spec/55 is current; step 6, the file-list compatibility check, postponed: M5b-9, under M7).
  Human checkpoint passed: the PNG works on the user's media server; a 1000 x 1000 display of 16 px tiles stays fluid (typing and preview drag) on the published exe.
  Page (pixl Grid look): preview on top (Fit, 1:1, wheel zoom, drag pan); toolbar (Add, Duplicate, Delete, Text colour, Drop shadow, borders, numbering, start corner/direction, zoom);
  flat table tileX, tileY, cols, rows, Name, Background, Grid, IDs, Name, Circle, Cross, Logo Corner/Centre (box + %), Stats, mm W, mm H; Save Display As / Save All Displays / Save Canvas As.
  Measured: 16384 x 16384 export 3.9 s, 9.7 MB, managed memory growth about 12 MB. `--selftest` exports a 384x256 display and reads it back.
  Not verified: the real Windows colour, open and folder dialogs beyond the user's use.
- User requests batch 1 (2026-11-14, decisions R1-1 .. R1-4): group A (Files window: search box always at the left of Clear list, Ctrl+F focuses it, imports first in
  the sidebar, expand/collapse-all icon, scroll bars never hide, 24 px under the last row, folder name search) checked and accepted by the user on 2026-11-14.
  Group B (compact look, R1-5; icons and sidebar, R1-6) accepted by the user on 2026-11-14.
  Group C "Watch folders" (spec/30 "Watch folders", decisions R1-7, R1-7b, R1-7c) done on 2026-11-14 (5ba5499 spec, 570731e Core, 20c96a0 Infrastructure, f1b84b1 App):
  panel under the sidebar button Watch folders (counter of new files), per folder Watching (green) / Stopped (red), Subfolders, Notify, Refresh, Remove
  (asks Remove from list / Keep in list); local folders live (change events), network folders every 30 s; new files marked, copies in progress wait (hourglass);
  gone files leave the list; persistent message with Details; Windows notification (tray balloon, no new dependency); Clear list keeps watched files;
  separate watch cache with its own Settings option; optional sound; Controlled folder access message on refused saves. Evidence: verify PASSED
  (1218 Core, 341 integration, 609 UI), build + `--selftest` PASSED (SHA-256 63ED1353...53FD); 14 UI tests and the `files-watch` screenshot looked at.
  Not verified: the real Windows notification and its click, a real network share watched for hours, a large real copy into a watched folder,
  Controlled folder access on the user's PC. Seen by the user: their changes are in requests batch 2. The `files-rename` screenshot flake is fixed.
- User requests batch 2 (2026-11-15, decision R2-1 has the full list and the answers). Work order: (1) bugs P2: list slow with 215 files on a network share, Expand folders reloading the list and blocking for seconds, Action column misaligned without a vertical scroll bar; (2) P1 "Allow overwriting files" setting; (3) watch folder changes (ID, eye in the folder-icon column with the ID, Log WF<id> buttons, WF updates view, foreground.wav, network events + 60 s safety reading); (4) file date column, version search, Copy/Move, frame rate in exports (clarify first), equal Delete Cache buttons; (5) batch 1 group D (audio icon in the player, SemVer) last.
  Step 1, the three P2 bugs, DONE on 2026-11-15 (decision R2-2), checked and accepted by the user on 2026-11-15:
  slow vertical scrolling (wheel and bar, every view) and Open all folders blocking had one cause, measured with dotnet-trace on a headless
  test of 215 files in 6 folders on a share: Avalonia 12 builds a row again from its template (and attaches its styles and bindings again)
  every time a row scrolls into view. Fix: FixedRowsPanel + FileListBox (rows built once, containers kept, only the data changes).
  Measured (Release, headless, warm rows): a scroll step of 3 rows 22.7 -> 1.6 ms of layout, Open all folders 226 -> 21 ms, Close all 52 -> 2 ms.
  Action column: the titles kept a fixed 16 px for the vertical scroll bar; now the room is the bar's real width (0 without it).
  Evidence: verify PASSED (1218 Core, 341 integration, 615 UI incl. 6 new: ListScrollTests 5, Actions title 1; 4 of them fail on the old code),
  build + `--selftest` PASSED (SHA-256 7A5901BA...24E3), screenshot files-highlight looked at.
  Not verified: smoothness in the published exe with a real mouse on the user's share (headless only; the headless render of the whole window,
  about 20 ms a frame, is software and not representative); the screenshot baselines were not regenerated (the 16 px title shift is under the tolerance).
  Step 2, "Allow overwriting files" (decisions R2-3, R2-4), and user requests 3 (decisions R3-1, R3-2: split file paths, _2 names,
  ffmpeg blocked by Windows, status bar tooltips above) DONE and accepted by the user on 2026-11-15 (R2-5).
  Not verified: the real Windows save window with ShowOverwritePrompt off, a real conversion overwriting a listed file, tooltips with a real mouse,
  a real Defender block of ffmpeg (Win32 codes faked in tests).
  Step 3, watch folder changes (R2-1 (4), decisions R2-5, R2-6), DONE on 2026-11-15, waiting for the user's check: IDs WF1, WF2... (lowest free,
  saved, shown in the panel); the eye moved under the Open/Close all folders icon with the ID in a small square of the state colour; "Log WF<id>"
  buttons in the menu bar left of Log (green/red/amber) open the folder's history (Added/Gone/Changed, newest first, last 1000, `watch-log.json`,
  Clear; deleted with the folder); "WF updates" view (new files only, a seen one stays until the view changes, "No new files in watched folders");
  network folders use change events + a reading every 60 s, at once after an event error (watched again) and after a reconnection, "every 60 s"
  when the share refuses events; own "New files" sound row (Windows Foreground). Guide updated.
  Evidence: verify PASSED (1235 Core, 351 integration + 7 skipped, 628 UI + 1 skipped; 8 Core, 1 integration, 7 UI tests new), build + `--selftest`
  PASSED (SHA-256 ECDD99EC...F42A); screenshots files-watch, settings-notifications, settings-players regenerated and looked at (the ID square of a
  Stopped folder was green, fixed and checked by a test).
  Not verified: change events on a real share or NAS (fakes only: FileSystemWatcher on UNC, its Error after a lost connection, a share refusing it),
  the menu bar with many folders (no wrap: 50 buttons do not fit), the eye and ID square at 150 % / 200 % scaling, the Foreground sound heard.
  Step 3 changes from the user (decision R2-7) DONE on 2026-11-15: watched folders go down by ID, WF1 first (MediaList.RootsInOrder for the
  top-level folders; panel rows inserted in ID order; watch marks set before Flatten in RefreshRows); the ID is a bold coloured number without a
  background (TextBlock#WatchIdBadge). Evidence: verify PASSED (1236 Core, 351 integration + 7 skipped, 629 UI + 1 skipped), build + `--selftest`
  PASSED (SHA-256 19A72007...CB64), files-watch screenshot regenerated and looked at. Waiting for the user's check of step 3.
  Step 4 (decision R2-8) DONE on 2026-11-15, waiting for the user's check (afc070e, 0e6b7ef, 1a41f1a, f385fb2, a3ed882):
  4.1 Delete Cache / Delete Watch Cache same width; 4.2 "Date modified" / "Date created" columns (off by default, local time, sortable,
  dates from the listing, also on converted and watched files); 4.3 "Older versions" in the Toolbar row (checks lower _V<n>, unchecks the highest,
  notice); 4.4 "Copy to..." / "Move to..." (toolbar and Edit menu: dialog with target folder, preview per file, name taken Skip / Number /
  Replace (only with Allow overwriting), confirmation, copy to a `~sad-copy-N~` temporary then rename, size checked, date kept, cross-disk Move
  deletes the original only after the copy, Cancel, the list follows, "Undo last move"; files used by the Render Queue refused);
  4.5 "Frame rate" option for HAP, ProRes and MP4 from a video (Same as source, presets, typed 1-240; fps filter, duration kept; tag "25 fps").
  Reviewer findings fixed: the queue is checked again when Copy/Move and Undo run; Undo with the window closed opens it (progress, Cancel);
  files not moved back stay for another Undo; the same file under another path (mapped drive, \\localhost\c$: volume serial + file index) is
  refused; an unexpected error deletes the temporary copy; `~sad-` names are never imported (watched folders too).
  Evidence: verify PASSED (1284 Core, 362 integration + 7 skipped, 644 UI + 1 skipped), build + `--selftest` PASSED (SHA-256 80019A0E...D545);
  screenshots files-transfer (new), files-queue and the settings/toolbars regenerated and looked at.
  Not verified: Copy/Move of large files across real disks and to a network share (fakes and small real files only), the real folder picker,
  Windows file locks by other programs during a move, the frame rate change on long real footage (a 2 s test clip halved), dates on a share.
  Steps 3 and 4 checked and accepted by the user on 2026-11-16 (R5-1), except "Older versions", redone as Versioning in requests 5.
- Version, icon, licenses and tester package (decisions V-1, V-2, V-3) DONE on 2026-11-15, accepted by the user on 2026-11-16 (R5-1): version 0.5.0 (one source,
  exe properties FileVersion 0.5.0.0 / ProductVersion 0.5.0, no commit hash), "SeD" icon (scripts/make-icon.ps1) on the exe and every window,
  About with the GPL line, the source on request by email (no public repository yet) and a Licenses list (app, libraries, FFmpeg/mpv),
  scripts/package.ps1 -> artifacts/package/SeekAndDecode-0.5.0-win-x64.zip with tools-source/ (patch, where the sources are).
  Evidence: verify PASSED (1284 Core, 362 integration + 7 skipped, 645 UI + 1 skipped; again at the 2026-11-16 handoff), build + `--selftest`
  PASSED (SHA-256 214D8672...7DA8, zip D2CF588F...2437), about screenshot looked at,
  the icon extracted from the published exe and looked at, package built and checked by the script.
  scripts/test-in-sandbox.ps1 PASSED on 2026-11-16 after the user enabled Windows Sandbox (selftest of the published exe on a clean Windows). Not verified: the icon in the real taskbar and
  Explorer at 150 / 200 %, the zip on another PC. scripts/publish-source.ps1 (GitHub) stays uncommitted: publishing is set aside.
- User requests 5 (2026-11-16, decisions R5-1 .. R5-4) DONE on 2026-11-16, waiting for the user's check (ce146ad, 5021611, 1fdb515, db09da9,
  aa077be, 17d778e): app icon "S/D"; the top edge of the Render Queue in the theme colour, open or closed; a watched folder's open/close arrow
  under the Open/Close all icon, its eye in the name cell; WF Add folder uses the Import folder window, several folders at once; list view
  "Selected" (files only, checked on top, each part in the column order, a check moves the row at once); Lock Left / Lock Right (mirrored,
  both at once, the right block next to Actions, Unlock columns takes both); "Older versions" renamed "Versioning" with Settings > Versioning
  (PIXERA-style suffix begin "_v" / suffix end, case sensitive, extension ignored, numbers as numbers, check older or only the latest, Try a name).
  Evidence: verify PASSED (1306 Core, 362 integration + 7 skipped, 650 UI + 1 skipped), build + `--selftest` PASSED (SHA-256 FEADF9AA...C51A, after the review fixes; verify 1308 Core, 652 UI);
  screenshots files-locked, files-*, settings-players, settings-notifications and the icon looked at.
  Measured: a check in Selected on 50,000 files (rows built again) 120-140 ms, new timing test. Not verified: Lock Right with a real mouse and at 150 / 200 % (headless only),
  Versioning on the user's real file names, the Watch folders window picking several network folders.
  Reviewer findings fixed: a check in Selected moves only that row (ListDiff takes out and puts back only the rows whose order changed, row
  models kept: 50,000 files 120-140 -> 88 ms); Shift + click in Selected takes the range in the order seen at the first click; dragging a locked
  column into the other block no longer drops the other lock.
  Checked by the user on 2026-11-16 (requests 6): all OK except the changes below.
- User requests 6 (2026-11-16) DONE on 2026-11-16, waiting for the user's check (5923814, 37318ff and the commit of this entry):
  Versioning: a name without a tag is version 0, the tag is the last "_v<number>" not followed by a letter or digit and the text after it
  does not count (bug: on the user's list, tests/user/list.txt, only 4 sets were found; now 36 with all files in one folder); new setting
  "Kept apart" (default ".wav, .mp3": those make sets of their own extension). Lock Right moves the column to the far right (a second one
  joins at the right of the locked ones; disabled on a column already locked right); Unlock columns is a submenu: Unlock all / left / right.
  WF: subfolders of a watched folder (when it watches them) show a grey eye after their folder icon, crossed out while it is Stopped.
  Evidence: verify PASSED (1319 Core, 362 integration + 7 skipped, 658 UI + 1 skipped); screenshots settings-players, settings-notifications,
  files-locked looked at. Not verified: the grey eye seen in a screenshot (UI test checks it is shown and grey), real folders of the user's list.
  Checked by the user on 2026-11-16: Lock Right / Unlock submenu, grey eye, test-server Add folder and WF by IP OK; Versioning changed again below.
- User requests 6b (2026-11-16) DONE, waiting for the user's check: Versioning tag back at the end of the name (suffix begin + number,
  then optionally ONE of the suffix ends; the "text after the tag" exception removed); suffix ends are a list (default "_frame<n>",
  <n> any whole number; Add suffix end / Remove, up to 8); Kept apart default "wav, mp3" written in the field (saved without dots);
  new Across folders (default off); tagged files with the same number (_V2, _v02) are all checked and get an alert icon after the name.
  On the user's list (one folder): 36 sets, 40 older, 4 twins (SHOW10/SHOW11 MASCHERA_LIVE _V2 / _v02).
  Evidence: verify (1331 Core, 362 integration, 659 UI), screenshots settings-players / settings-notifications looked at.
  Checked by the user on 2026-11-16: suffix end optional and twins only for tagged files confirmed (requests 7 feedback).
- User requests 7 (2026-11-16) DONE, waiting for the user's check: Export list button in the Toolbar row with a menu Export selected /
  Export group / Export rejected (decision R7-1); selected and group write the visible columns in their order, files in the order of
  the list, group adds a Group column and leaves the rejected out. Toolbar and Watch folders moved from the sidebar to the Files toolbar
  right of Rename; Name alerts, Analyse selected and Export list moved into the Toolbar row.
- User requests 7b (2026-11-16, decision R7-2) DONE, waiting for the user's check: Open folder button in the message after Save .csv
  (the message still closes by itself); Export group leaves the Not decided files out too; * stands for any characters in the text values
  of the filter conditions and of the highlight rules.
  Evidence (ac6a43c): verify PASSED (1360 Core, 362 integration, 668 UI), build + `--selftest` PASSED (SHA-256 E112C0C8...6950),
  new screenshot files-notice-action looked at and accepted. Not verified: the real Explorer opened by Open folder, Excel opening the .csv,
  the Export list menu with a real mouse.
  Checked by the user on 2026-11-17: requests 7 and 7b work (Open folder, Excel, the menu with a real mouse).
- User requests 9 (2026-11-17, decision R9-1): DONE and waiting for the user's check: Toolbar row order (Rename inside, no Open in player,
  dividers, title), theme line under the Files top bar dashed between open rows, Filter title (78ff404); empty password = no password,
  watched share login prompt (952ec4d). Evidence: verify PASSED after accepting the guide-search baseline (1365 Core, 363 integration,
  672 UI), build + `--selftest` PASSED (SHA-256 4D99B62F...2013); screenshots files-watch, files-filter, files 960 looked at.
  Not verified: a real NAS account without a password, the real Windows login prompt from a watched folder.
  Requests 9b (decision R9-2): DONE and waiting for the user's check: theme line under the last open row, Name alerts row closes with
  the Toolbar row (6a8af70); 8-bit sidebar artwork A (4 DIP pixels, three theme inks) and 8-bit logo L2 in SeD.ico, icons unchanged.
  Evidence: verify (1365 Core, 363 integration), all UI tests 677 passed after accepting 62 looked-at baselines, build + `--selftest`
  PASSED (SHA-256 B8A3CE5C...6E49). Not verified: the icon in the real taskbar and Explorer at 125%/150%.
  Checked by the user on 2026-12-08: everything in requests 9 and 9b works, except the network items (not tried yet).
  Then (d675433, R10-1): Screen Builder stats without the redundant pixels; the Screen and Name fields stay grey while typing. Exe not rebuilt.
  R10-2 DONE: the Screen Builder "Blend masks" list keeps its place and width (the gamma box room stays empty with Linear); UI test at 4 widths.
- Batch 1 group D, audio picture in the player (2026-12-07, decision D-1, spec/50 "Audio picture"): DONE, checked and accepted by the user on 2026-12-08.
  The bundled mpv shows an audio file's own cover, or an 8-bit loudspeaker on black (640 x 360, scripts/make-audio-icon.ps1, embedded,
  written to `%LOCALAPPDATA%\SeekAndDecode\player\audio.png`), as a per-file option (`--{ --}`, loadfile options) for audio and video files,
  never images; also on the files the next/previous buttons load. The version number part of group D was V-1. Batch 1 is now complete.
  Evidence: verify PASSED (1375 Core, 367 integration + 7 skipped, 677 UI + 1 skipped; 4 integration tests with the real mpv/PNG,
  1 UI test, Core tests new; the real-mpv test fails when an image gets the picture), build + `--selftest` PASSED (SHA-256 D7F1CE9B...BD0E);
  the published exe wrote the picture (same bytes as the asset) and its extracted mpv window, captured by mpv itself, was looked at.
  Not verified: the full click path in the app with a real mouse (rows -> mpv window), the control bar over the picture, full screen.
- M5d2 "Timecode reader" (spec/58 "Read tab", decisions M5d2-1, M5d2-2; plan of 5 tasks approved 2026-12-08): CLOSED by the user on 2026-12-08.
  bc018a9 spec; 3614986 Core streaming reader (forward and backward, learned bit length, drift), segments, rate match, back count to sample 0;
  7075f14 ffprobe/ffmpeg engine (stream, Left/Right/mix, cancel), report texts; 96e702c Generate/Read tabs, drop or Browse, track and channel,
  progress and Cancel, start of file, segments, declared timecode, Copy report; a72b96b Guide, selftest, reviewer fixes (parity check adaptive
  for devices that never set it, a single damaged frame does not split a segment, exact rational rate for the back count, last backward frame
  at end of file, read races, Reset reloads the channel).
  Evidence: verify 1589 Core, 389 + 7 skipped integration, 723 UI + 1 skipped; build + `--selftest` on the published exe PASSED
  (SHA-256 6FA65FDE...D74D), "timecode reader: 01:00:59;28 +0.0 ms, declared 01:00:59;28, 1 segment"; the user's three WAVs in tests/user
  read with start = bext reference, 0.3-0.6 s each; screenshots timecoder-read at 1920@100, 1920@150, 3840@200 looked at. Reader speed:
  10 min at 48 kHz in 0.68 s.
  Not verified (human checkpoint): real camera/recorder files (MOV, MXF, MP4 with LTC on an audio channel), LTC from a tape or an old device,
  drag and drop and the clipboard with a real mouse.
- M5d "Timecoder" (spec/58, decisions M5d-1 .. M5d-8; plan of 5 tasks approved 2026-12-08): CLOSED by the user on 2026-12-08.
  Core (ecc7643, 4c41df7): rates 23.976/24/25/29.97 NDF/29.97 DF/30 with exact rational timing, DF counting, timecode parsing (digits filled
  from the right), Duration/End spans with midnight wrap, LTC frame bits (polarity, sync word, user bits group 1 = last digit), biphase-mark
  encoder with 25 us raised-cosine edges at exact sub-sample times (M5d-1, M5d-5), read-back decoder. 281570b: Broadcast WAV (bext v1,
  TimeReference = start in samples since midnight) and RF64 above 4 GB, TimecodeJob + LtcJobRunner in the shared Render Queue (JobOutput
  shared with conversions: .part, journal, publish rules, Allow overwriting files). 4f026fc: the page (one card, Batch expander counting
  only while open with start-to-start offset and one job per file (M5d-7), Advanced, summary, Add N to queue), RenderQueueCard and
  RenderQueueConflictDialog shared with Files, square-wave job icon, Show in folder on done Timecode jobs, "No jobs queued".
  311a07a + reviewer fixes: Guide section "Timecoder", About no longer lists it as planned, `--selftest` writes 2 s of 29.97 DF through the
  queue and reads every frame back; a "Folder not found" is asked again on page shown / field left / Browse; one add at a time (Files and
  Timecoder) and a left-open name question ends as Skip instead of hanging.
  Evidence: verify 1545 Core, 381 + 7 skipped integration (the known real-mpv flake failed once, passes alone), 714 UI + 1 skipped;
  build + `--selftest` on the published exe PASSED (SHA-256 C098F39F...70B4), "60 frames 01:00:59;28 .. 01:01:01;29"; integration tests
  check the WAV with ffprobe (codec, rate, duration, time_reference, comment) and decode it back; screenshots timecoder at 1920@100,
  1920@150, 3840@200 and timecoder-batch looked at. Encoder speed: 10 min at 48 kHz in 0.29 s.
  Not verified (human checkpoint): a real DAW placing the file at its start (Reaper/Pro Tools/Resolve), a real LTC reader or show controller
  locking to it, the real folder dialog, the page with a real mouse.
- M5c "Screen Builder" (spec/56, decisions M5c-1, M5c-2, M5c-3, R10-1, R10-2; plan of 6 tasks approved 2026-12-07): CLOSED by the user on 2026-12-08
  (all 6 tasks done; the user checked the page and the exports: everything OK).
  Task 6 (73234ae, 35aa958, 60f5db7): Blend masks list fixed in place (R10-2); Guide section "Screen Builder"; `--selftest` writes a 2x1
  canvas, the P1 crop and the P1 mask and reads them back (mask 255/183/39); reviewer fixes (M5c-3): the px/% switch converts the typed
  values and keeps every pixel (shortest % up to 3 decimals), the % error names 50%; new Core tests (gamma crossing, portrait, overlap of
  half with 3 projectors, round trip on every pixel up to 16384) and UI tests (list place at 4 widths, unit switch).
  Evidence: verify 1445 Core, 371 integration + 7 skipped, 698 of 701 UI + 1 skipped: the 2 failures are the 50,000-files timing tests
  (565 / 291 ms over budget) on battery; they fail the same way on 15a9cda (before this work), so not caused by it.
  build + `--selftest` on the published exe PASSED (SHA-256 21B41365...18C6); screenshots mapbuilder-screen-options and guide-search looked at.
  The Task 6 list and the first evidence below are kept for history.
  Done: Core ScreenLayout / ScreenCanvas (from projectors or fit to target with residual, zones, warnings, stats, scene, crops, greyscale
  blend masks, PngStreamWriter grey mode, PatternPng), PatternFileExporter for crops and masks, settings (ScreenCanvas, ProjectorPresets),
  shared PixelmapToolViewModel base (Display Builder moved onto it, cc44443), ScreenBuilderViewModel and the page (c5358fb): preview,
  problems and data text, field rows, presets, Save Canvas As / Save Projectors / Save Masks with the conflict question.
  Evidence: verify PASSED 2026-12-08 (1431 Core, 371 integration + 7 skipped, 691 UI + 1 skipped; 11 UI tests and 4 integration tests new),
  build + `--selftest` PASSED (SHA-256 A2A95FAE...559B); screenshots mapbuilder-screen at 1280/1920/3840 and mapbuilder-screen-options looked at.
  Measured: canvas 16384x3920 0.9 s, heap growth 4.4 MB; 10 masks 3840x2160 1.1 s (`artifacts/screen-16k-export.txt`).
  Task 6 still to do: Guide section "Screen Builder" (GuideContent), spec/20 sub-item text if needed, `--selftest` exporting a small 2x1
  canvas + crop + mask and reading them back, `reviewer` subagent and fixes, verify, build + selftest, this entry closed, review for the user.
  Not verified: patterns and masks on real projectors (gamma 2.2 blend evenness), the real save and folder dialogs, the page with a real mouse.
- The M5 detail below moves to `docs/PROGRESS-archive.md` once the user's pending edits to that file are committed.
- M5 works: Convert on a row, right click and Toolbar row (checked files) loads the Render Queue panel: per-file planned output or reason, target per type (HAP, HAP Alpha, HAP Q, ProRes, MP4, WAV, PNG, TIFF), options (HAP chunks, MP4 quality, ProRes profile, image to video duration and fps, audio tracks), source folder or chosen folder, suffix; names already on disk ask Overwrite / Rename automatically / Skip with Apply to all (checked off the UI thread). Shared queue: Start/Pause, one at a time, Top/Up/Down/Bottom, Alt+Up/Down, drag with insertion line, Remove (Delete), Cancel, Cancel all, Clear finished, per-job x, progress, details; overall bar and summary in the Render Queue bar; close asks while jobs are active; Windows kept awake. Runner: preflight (source, folder, permission, free space), name.ext.part with -n, ffprobe check, publish never replacing a file unless Overwrite; journal deletes .part of crashed runs. Converted files appear under their source (accent line, arrow, tag), removable, convertible again. Completion sounds and Settings > Notifications. Guide page "Convert files". `--selftest` runs a real conversion.
- M5 not verified: Pause on a real long conversion in the published exe (integration test suspends a real ffmpeg); sounds heard for real (fake player in tests; the Test button on the published exe is the check), drag and drop of jobs with a real mouse, the folder and WAV pickers, a real long conversion with the PC going idle (keep awake), conversions to or from a network share, ProRes/HAP output opened in other programs, the close question with a real Alt+F4.
- M5 review, open (low, two app instances at once only): the .part journal is locked per process, not across instances (a named mutex would fix it); a .part created by another instance between the name choice and ffmpeg start could be deleted by this run (create it with CreateNew, then ffmpeg -y).
- M4b works: Inspect frames (row icon, right click; no longer in the Toolbar row, R1-6), Compare frames (two checked), one viewer window; Home/Left/Right/End, Go to, timeline with keyframe preview and exact frame on release; Fit, 1:1, wheel zoom, drag pan; Normal, alpha over checkerboard, alpha mask; A/B linked with offset or unlinked, side by side and difference; Export PNG (A, B, A and B, side by side, difference, custom size). Decisions M4b-1..4 in DECISIONS.md, auto-decisions logged there too. Guide section "Frame viewer", spec/50 updated.
- M4b not verified: real mouse and keys on the published exe (headless tests only), 4K and long-GOP HEVC speed, real files with unusual timestamps beyond the assets, the export dialog's Browse with a real folder picker, full screen on a real monitor, the viewer toolbar wraps to two lines below about 1300 px in A/B.

## Still open or not verified
- Every ffmpeg input must go through Core `FfmpegInput` (`-f image2 -pattern_type none` for images: ffmpeg refuses the option without -f): an image with % in its path otherwise reads another file next to it. Conversions use `file:` paths too.
- M6: publishing and license, clean-machine test (Windows 10/11 with Defender). The NotchLC patch is not proposed to FFmpeg without the user's agreement.
- Player and tools: the fallback on a PC without MediaInfo (tests with fakes only); arrows on real media keys and mouse side buttons; NVENC and AMF on their hardware; bar buttons in a very small window or in full screen; on a 160x90 video the bar has no room.
- Network: Explorer and the player on UNC paths; a real NAS or slow share, the rising limit on a really slow link (fakes only); the real Windows login prompt on a password-protected share; Stop with a really dead disk.
- App: the Settings pages with a real mouse and the Browse dialog; the question above 5 files with real input; a real program failing to start on the published exe; Excel on the exported rejected list; a very long By group list during an analysis; the lit sidebar colour with themes other than the default; 50,000 real files with rules and a sort during a real analysis; the analysis cache at its 200 MB limit on real data.
- First impressions not judged by the user: look on the real monitors; live Windows accent change (fake source only); Ctrl+1/2/J/, through real key presses.
- Causes never found (the log now shows more if they return): a slow start after a reboot; the block at 148 of 149 files (disk D: reporting USB resets at those minutes); one 200 s run with a stall of about 2 minutes on the network.
- Known issues: a title click on a very long list has no busy indicator (sort on the UI thread, 170-275 ms at 50,000 files in a debug build); a settings file missing `conversionPanelHeight` gets the minimum height rather than 280; a pointer-over tint is missing on the pinned part of the list (cosmetic); a mapped drive and its UNC path count as different paths (spec/30).
- Timing tests: `Fifty_thousand_files_keep_list_updates_and_check_clicks_short` (250 ms budget) and `A_check_in_the_selected_view_of_fifty_thousand_files_is_quick` can fail under load or on battery; they pass alone. Load, limit not changed.

## Bug reports
No list of handled reports was kept. Those handled so far are described in `docs/PROGRESS-archive.md`; add new ones here when they are handled.
- 2026-11-16, "on the test server the process starts but the window never opens": the log of the test server stops after "Settings: Main." at every start since
  13:32; its settings watch `\\server-off\Projects\client\objects` (added 11:33), and that server is off. Asking Windows for the
  change events of a share ran on the UI thread while the window was built and waits for the network. Fixed: network folders start
  watching in the background (local ones as before); UI test with a share that does not answer (the old code held the start 31 s).
  Build A659D93D...7C36 checked by the user: the window opens. Then Add folder froze: Windows' folder window reopened the remembered
  share and hung (the server answers by IP, not by the name server-off). Fixed: the Import and Watch windows always get a
  start folder (last chosen in this session if it answers within 2 s, otherwise Documents). Not verified yet on the test server.
- 2026-11-14, "Save Display As replaced a listed PNG": not a bug. The user's log shows the listed file was `...\Pictures\Screenshots\test.png` and the replaced one an unlisted copy in another folder (Windows asked "replace?"); M5b-10 protects listed files only. The Guide said `name_2.png`, the app wrote `name (2).png` like the Render Queue: Guide text corrected; since requests 3 (R3-1) every numbered name is `name_2`.

## Notes for the next session
- FFmpeg 9.0.2 (with `scripts/patches/ffmpeg-notchlc-alpha.patch`) and mpv 0.42.0 are built here from source (`scripts/build-tools.ps1`), the official MediaInfo 26.10 is added unchanged; the package in `tools/downloads/` cannot be downloaded, so a fresh machine must build it. Delete `tools/build/work` after changing a patch. `tools/ffmpeg/` and `tests/assets/` are git-ignored, regenerated by scripts.
- build.ps1 creates `artifacts/payload/` and publishes with `-p:SadToolPayloadDir=...`; debug builds use tools/ffmpeg. Extracted tools live in a versioned folder under `%LOCALAPPDATA%\SeekAndDecode\bin`; each running instance keeps `.complete` open (folder lock).
- UI screenshots: baselines in `tests/ui-snapshots/`, rendered images in `tests/ui-snapshots/actual/` (git-ignored); update baselines on purpose with env `SAD_UPDATE_SNAPSHOTS=1` and look at them first.
- UI tests use TestHost (in-memory file system, fake tools/shell, fixed paths, fixed seed 2024, fake accent #B7410E) so screenshots are machine independent. Call `host.Settle()` so the artwork render has finished before a frame is captured; captured frames are Rgba8888. TestHost closes the previous window: windows left open slow every headless click. Headless tests do not wait for timers (they call the tick). The headless font has no emoji glyphs. Failed tests leave details in `artifacts/test-results/failures.txt`.
- FakeDirectoryLister (integration tests, linked into UI tests) fakes slow, denied and login shares; `Missing` = root not reachable, `Fail` = listing error; `Unlock` clears both. Never use the user's example share 10.0.10.100 for real network calls.
- Scripts target Windows PowerShell 5.1; tests get paths via env `SAD_FFMPEG_DIR` and `SAD_ASSETS_DIR`.
- xUnit v3 3.2.2; CommunityToolkit.Mvvm 8.4.2 (partial properties); MS.Extensions.DependencyInjection 10.0.14. CA1822 is disabled for App/ViewModels only (bindable instance properties).
- ffmpeg `drawtext` crashes without an explicit `fontfile` (no fontconfig in the build): always pass a Windows font path.
- Avalonia parses a bare digit in `InputGesture` ("Ctrl+1") as the enum value (Key.Cancel): always write `Ctrl+D1` (displayed as "Ctrl+1"); covered by a UI test.
- ffprobe: `-nofind_stream_info`, a small `-frame_size` and `-probesize` were studied and rejected (they lose values or save nothing); see the archive before trying again.
- Claude Code sound on finish and on questions is a hook in the user settings (`~/.claude/settings.json`), not in the repo.
- Avalonia 12 lists: VirtualizingStackPanel removes recycled rows from the logical tree and a plain ItemTemplate is rebuilt for every row that scrolls in; for a long list with heavy rows use FixedRowsPanel + FileListBox (Files list). Profiling: dotnet-trace in the scratchpad, `collect -- <UI tests exe> -method <test>`, convert to speedscope.
- Avalonia Fluent: TextBox (also inside NumericUpDown) has MinWidth 64; narrow table fields need MinWidth 0 or they overflow their column. Grid columns can measure 1 px wider than defined (layout rounding): tests allow it.
- Avalonia styles: a selector with a class or pseudo-class (activator) wins over one without, whatever the order; to override a style in
  a page, keep both name-based or both class-based (MapBuilderPageView). A command-bound Button shows CanExecute in IsEffectivelyEnabled, not IsEnabled.
- Timing / real-player tests that fail now and then under load (pass alone): the 50,000-files test above and
  `ExternalToolsTests.Going_back_to_an_audio_file_after_a_file_that_cannot_be_read_keeps_its_picture` (real mpv, "mpv never played").
- To resume: `/clear`, then `/next`: M6 step 10 (push and Release, if not done), then the M6 close and the human checkpoint.
  Still not tried by the user: the network folder items of requests 9/9b (watched share login, NAS without password) and the test-server Add folder fix.
  Publishing: delete the local branch "public" before the first push only if it was never pushed; later releases add one commit on top of it.
