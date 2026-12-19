# 90 - Minigame framework (no game; decisions M6-8, M6-10, M6-12)

The game "Corrupt Sector" built in M6 step 9 (decisions M6-9 .. M6-11) was removed before publishing (user 2026-12-19, decision M6-12): its
rules, maps, 3D rasterizer, GLB reader, Kenney art and fonts, Rules screen, Guide chapters, About credit and saved records are gone (they stay
in the private git history). What stays is the framework a future game plugs into, hidden from the user.

### Hidden while no game exists
- `MinigameFeature.Enabled` (Core) is `false`. The app then gives the panel no game host: no Minigame button in the sidebar, no View > Minigame
  panel entry, no Ctrl+7, no Settings entry. The panel cannot open and no game process is started. The Guide says nothing about it.
- To bring a game back: implement `IMinigameGame` (Core), return it from `MinigameFeature.Create`, set `Enabled` to `true`, add its own scene
  items and their drawing in `SkiaSceneRenderer`, then write its Guide chapter, a Settings switch if wanted, and its spec here.
- Old settings files with the minigame keys of the removed game (`ui.hideMinigame`, `minigame.best`, `minigame.savedRun`) still load; the keys
  are ignored.

### The panel (as it works when enabled)
- An expandable/collapsible panel inside the main window (single-window rule), docked on the RIGHT side, COLLAPSED by default, resizable with a
  splitter (320 to 900 px, default 400). Opened and closed by the Minigame button of the sidebar (the last button, under Diagnostics), View >
  Minigame panel and Ctrl+7. When S/D starts the panel is always closed and the game process is not started until the user opens it;
  only the width is saved (`Ui.MinigameWidth`). The first opening after S/D starts shows a note over the whole panel, the game blurred and
  darkened behind it: "The minigame runs in its own process, SeekAndDecode-Minigame.exe: it never touches Seek and Decode, your files or your
  conversions." with OK; nothing reaches the game until OK.
- The game draws its picture at the real size of the panel in device pixels and the panel shows it 1:1 (decision M6-10): the 360 x 660 design is
  scaled to the largest size that fits, centred. While the panel has the focus it keeps the keys (the window shortcuts do nothing, except
  Ctrl+7); Esc gives the focus back to the file list (or the page).
- Performance: the game runs ONLY while the panel is open and the window active; otherwise it is paused (no drawing, one heartbeat a second).
  It draws only when the picture changes, at most 30 times a second, at BelowNormal priority. Once started the process stays alive (paused) until
  the app closes, so opening the panel again is immediate.
- Self-contained: no network, no ads, no analytics, no extra files, no sounds.
- The game state it asks to keep is saved in the settings (`Minigame.SavedState`, JSON, at most 64 KB) and given back at Start. It does not
  travel with Export/Import settings.

### Isolation (hard rule)
- The game is the same exe started as a child process with `--minigame <pipe> <map>`: no window, no log, no settings, no file access.
  It runs from `%LOCALAPPDATA%\SeekAndDecode\minigame\SeekAndDecode-Minigame.exe`, a hard link (on another drive a copy) of the app exe made
  again only when the app exe changes, so Task Manager shows it as the minigame; if that file cannot be made, from the app exe itself.
- The game (`IMinigameGame`) builds each screen as a scene of items in design units (now boxes and texts); the game process draws it with Skia
  (from Avalonia, given by the app; Segoe UI text) into shared memory (two frames used in turn, room for 2048 x 2400 BGRA each) and talks over a
  named pipe with small JSON messages with a length: app to game Start (saved state, panel size), Pause, Resume, Resize (panel size), Click
  (device pixels, turned into design units for the game), Key, Shutdown; game to app Heartbeat (every second), Frame (which frame and its size),
  Save. Messages from the app are sent in order by one writer; messages over 64 KB or not valid are refused.
- The child process is in the kill-on-close job of the app (it never outlives it). A watchdog ends it when no heartbeat came for 15 seconds
  (at BelowNormal priority it may get no CPU for some seconds while conversions use every core); if it ends, crashes or cannot start, only the
  panel shows "Minigame stopped. <reason>" with Restart. Imports, analysis and conversions are never affected.
- The app keeps global unhandled-exception handling; every background task of the host catches its own exceptions.

### The placeholder
- Until a real game exists, `MinigameFeature.Create` returns `PlaceholderGame`: a box with the gold title "Minigame" and "No game yet.", no
  input, nothing saved. The self-test of the published exe still starts the game process and checks its first frame and heartbeat, so the
  framework stays working while hidden.
