# 50 - External tools

### Players
- Default player: the bundled **mpv** (user 2026-11-06, instead of ffplay, which cannot have a control bar; built by `scripts/build-tools.ps1` on the FFmpeg below, needing no Visual C++ runtime; in the embedded package, extracted with it). Works out of the box: on first run the
  player action is enabled for all supported media types (video, audio, image) and uses mpv. The user never has to configure anything.
- mpv opens as a separate window (it is NOT in-app playback): one process per file, with an argument array (Core `PlayerCommand`), without the user's own mpv settings. The window stays open at the end and until the user closes it; an image stays on the screen; the title is the file name. The window opens at most at 60% of the width and height of the monitor it opens on (user 2026-11-06), keeping the proportions; a smaller file opens at one window pixel per video pixel, at any Windows scale. The user can resize it or go full screen.
- Audio picture (user 2026-12-07, batch 1 group D, decision D-1): a file with no picture of its own shows, in the bundled mpv, a 640 x 360 opaque picture: an 8-bit loudspeaker in the colours of the app icon, centred on black (`scripts/make-audio-icon.ps1`, embedded in the exe, written in the background to `%LOCALAPPDATA%\SeekAndDecode\player\audio.png`; if it cannot be written the window stays black). mpv takes it as cover art (`--cover-art-files-append`), so a picture inside the file comes first and a real video track always wins; it is given to audio and video files (an .mp4 may hold audio only), never to image files, where mpv would show it instead of the image. It is an option of that file only (`--{ ... --}` on the command line, the options of `loadfile` for the files of the next and previous buttons), so a file loaded later in the same window does not keep it. External players never get it.
- Control bar: mpv's own, shown when the mouse moves in the lower part of the window, also in full screen, at a constant size. Full screen: its button, double click or F. Left and right arrows: one frame back or forward, pausing, repeating while held (user 2026-11-07); nothing on audio files. A file that cannot be read leaves an empty mpv window with no message.
- Buttons added to the bar (user 2026-11-07, through mpv's own options, no script of ours): 1:1 and back (also key 1); loop on and off; first frame and last frame, both pausing (the last frame turns the loop off, since with the loop on a seek to the end lands on the first frame); alpha on (checkerboard behind transparent parts, the default) and alpha off (black behind them).
- The bar's own previous and next arrows, and the keys `<`, `>`, Enter, the media keys and the side buttons of the mouse, play the file above or below in the list of the app, in the same window: the list as shown at that moment (filters, sorting, closed folders), only rows that can open in a player. At the ends or for a file no longer shown, a message on the video. A file that cannot be read is skipped in the same direction, with a message, so that these buttons never leave an empty window with no bar: if nothing readable is left in that direction, the window goes back to the file that played (a file opened from its row and not readable still shows the empty window). The window is linked to the app through mpv's IPC pipe (a random name per window); once the app is closed, these two do nothing and the rest of the window keeps working. A row with its own external player still plays in mpv here. External players have no such link.
- A player, mpv or external, stays open when the app closes: it is a window of the user's, not a background job (user 2026-11-06). The rule on orphan processes in spec/70 is for ffmpeg and ffprobe.
- Above 5 player windows the app asks first (decision 11, user 2026-11-06): it counts the players it started that are still running, plus those being opened, also when files are opened one at a time. A window closed lowers the count; a player that hands the file to an instance already open ends at once and does not count; MediaInfo does not count.
- External players are optional: Settings > Players and MediaInfo lets the user pick a "Default player" (mpv or an external executable + optional arguments)
  and per-extension overrides (`extension -> player executable (+ optional arguments)`) plus a per-extension enable/disable switch.
  When disabled for an extension the icon is grey with a tooltip saying so. An override with no program uses the default player; its arguments go with its own program only. A program must be the full path of an .exe: a script would need a command line, which the app never builds. External players also get one process per file, their arguments first, then the file.
- If a configured external player executable is missing, the action falls back to nothing silently: icon disabled with a tooltip
  ("Player not found: <path>"), no popups. "Reset to defaults" restores mpv for everything.
  Programs are looked for in the background at the start and when the settings change, never for each row; a program that does not start gives an error message and is looked for again.
- The row icon/action for "Open in player" is the SAME whether the player is mpv or an external one; the tooltip names the player that will be used.

### Frame viewer (in-app frame inspector, NOT a player)
- Purpose: frame-accurate inspection of a single file. Watching in real time stays in the player (mpv or external).
- Opened from its own row action (icon "Inspect frames") for video and image rows and from the right click menu; not from the toolbar with the functions (removed, user 2026-11-14).
- Navigation buttons: **First frame**, **Previous frame**, **Next frame**, **Last frame** (keyboard: Home, Left, Right, End). Frame-accurate in both directions,
  also for long-GOP codecs (H.264/HEVC) and variable frame rate.
- Always shows the current **frame number** (1-based display, "F N/M", decision M4b-14) and **timecode** (hh:mm:ss.mmm) computed from the real frame timestamps.
- View modes: **Normal**, **Alpha over checkerboard**, **Alpha mask** (grayscale). The alpha modes are enabled only when the stream has an alpha channel;
  otherwise disabled with a tooltip ("No alpha channel"). When it is not known whether the stream has alpha, they stay enabled with a tooltip saying so (decision M4b-2).
  The view mode buttons (and Side by side / Difference) work like radio buttons: a click on the one already on keeps it on (decision M4b-5).
- **Zoom** (decision M4b-1): opens in **Fit** (whole frame in the window); **1:1** shows one screen pixel per frame pixel; the mouse wheel zooms around the pointer
  and dragging pans. Above 2x pixels are drawn sharp (nearest). In A/B, zoom and pan are linked.
- **One window** (decision M4b-3): inspecting another row while the viewer is open changes file A, keeping the frame number (clamped) and the view mode.
- **Frame index** (decision M4b-4): the viewer never waits for the full index. While it is being read, frame numbers and the total are estimated and shown
  with "~"; Last frame is enabled once the index is complete.
- **Go to** (decision M4b-5): a field accepting a time as `hh:mm:ss.mmm` or `mm:ss.mmm`, as digits `hhmmss` read from the right (`5` = 5 s, `250` = 2:50,
  `013000` = 1:30:00, optional `.mmm`; seconds alone may pass 59), or a frame number after an f (`f250`, `f2000`, also `f2,000` or `f2.000`; 1-based like the display; numbers are shown without a thousands separator, F 2000/4000, decision M4b-16);
  Enter jumps there (time -> frame shown at that time) and empties the field (decision M4b-14). Invalid input: field turns red with a tooltip, no jump, the text stays. Out of range: clamps to first/last frame.
- **Timeline** slider over the whole duration for fast movement: while dragging it shows a fast approximate preview (nearest keyframe) and the
  timecode under the cursor; on release it lands on the exact frame. Clicking the timeline jumps there.
- **Full screen** toggle (button right of 1:1 + F11; Esc leaves full screen). Toolbar and control buttons are compact (decision M4b-14).
- **Compare two files (A/B)**: open with the toolbar with the functions when exactly two files are checked ("Compare frames"),
  or from an open viewer ("Compare" picks another row of the list; decision M4b-5).
  - View modes: **Side by side** (default: A left, B right, each with its own frame number/timecode and file name)
    and **Difference** (selectable: one image where identical pixels are black and differences are bright; for checking conversions).
    The alpha view modes apply to both sides.
  - Timelines (decisions M4b-5, M4b-10): the main timeline covers the longer file; under it A and B have their own thin timelines, all drawn with ONE
    time scale (the same second is at the same place on every bar): the longer one as wide as the main one, the shorter one ending at its real duration.
    Each cursor shows the time of the frame its file shows, so past the end of the shorter file its cursor stays on its last frame. An image has no timeline: its place says "Image: no timeline" and its own
    buttons are grey (decision M4b-7).
  - Controls (decision M4b-13): linked, ONE set of controls (buttons, frame number, timecode, Go to) named "Main (A)" or "Main (B)", the file whose
    frames they count: the longer one, A when both last as long. Not linked, the same controls are named "A" and B's own controls appear next to
    them (under them when the window is narrow).
  - Navigation is **linked by time** by default (decisions M4b-6, M4b-10): the position is a frame of the longer file; the main timeline and the
    Main controls (buttons, keys, Go to; f+number counts the longer file's frames) move it, up to the end of the longer file, and each file shows its
    frame on screen at that time. A and B timelines only show where each file is.
    "F x/y" counts the frames of the longer file. If one file ends earlier it stays on its last frame and shows "end of file".
    The Linked toggle unlinks them: the main timeline turns grey without a cursor and each file moves with its own timeline and controls; linking
    again brings B to the moment A shows. There is no offset.
  - Different frame rates: navigation stays in step by time; a warning icon shows both frame rates.
  - Different resolutions: side by side shows each file at its own aspect ratio; Difference scales B to A's size and shows a notice ("B scaled from WxH").
- **View on list A** / **View on list B** (B only with two files; decision M4b-11), next to Full screen: the main window comes to the front with that file
  selected (the row highlight, not the check mark) and scrolled into view. Closed folders and By group sections around it open; a filter or search that
  hides it stays, and the list shows "<name> is hidden by the filter or the search: clear them to see it in the list."; a file removed from the list
  gives "This file is no longer in the list." in the viewer.
- **Export frame as PNG** (button + Ctrl+E) for the current frame:
  - Folder: defaults to the SOURCE file's folder; the export dialog shows it and lets the user browse to another one.
    If the folder is not writable, the dialog says so and asks for another folder. Never overwrite anything: on a name conflict add `_2`, `_3`... (decision R3-1)
  - File name: `<source name>_f<frame number, 1-based, 6 digits>.png` (e.g. `clip_f000150.png`).
  - Same specs as the source: displayed size (rotation and non-square pixels applied, consistent with decision 2), correct YUV->RGB conversion using
    the source color matrix and range, bit depth follows the source (8-bit source -> 8-bit PNG; 10/12/16-bit -> 16-bit PNG), alpha kept when the source has it.
    The checkerboard view is never baked into an export: it is the real frame. Exception, Alpha mask (decision M4b-15): while it is on, every export
    (A, B, both, composites) writes what it shows, the alpha as grey (white opaque, black transparent; an opaque file gives white): grey PNG with the
    depth of the source (8 or 16 bit), composites 8-bit grey, the name ending in `_alpha.png` (`clip_f000150_alpha.png`, `..._diff_alpha.png`).
  - Browse... opens the folder dialog over the viewer, which stays in front when the dialog closes.
  - Custom resolution (optional): width and height fields with the aspect ratio LOCKED to the source displayed aspect ratio; editing one updates the other
    (rounded to the nearest integer, minimum 16 px, maximum 16384 px; upscaling allowed). Scaling uses a high-quality filter (lanczos). "Reset" returns to source size.
  - Compare mode: the dialog offers **A**, **B**, **A and B** (two separate PNGs, each at its own current frame and specs; no custom resolution) or the **composite view**:
    side by side (A and B scaled to A's displayed height, placed left/right) or difference (at A's size), named `<A>_vs_<B>_f<A frame>-<B frame>_sbs.png` / `_diff.png`.
    Composites are 8-bit RGB (RGBA if either source has alpha); custom resolution applies to the whole composite, aspect ratio locked.
  - Runs in the background (UI never blocks); success shows a small notification with "Open folder"; errors are shown inline, never as a crash.
- No audio, no real-time playback. Frames are produced by the bundled ffmpeg in the background: the UI never blocks; rapid stepping cancels stale requests;
  recently shown frames are cached (and when stepping back, the frames before it are kept so the next steps back are quick). A "loading" state appears only when a frame takes longer than 150 ms.
- Design: frame index and navigation logic in Core (pure, tested); frame extraction behind an interface in Infrastructure (fakeable); window in App.

### MediaInfo
- MediaInfo, in this order (user 2026-11-07): the path set in Settings; the one installed, found through the App Paths key of Windows, then the common install folders; the bundled one (official portable package, pinned by SHA-256, unchanged, `mediainfo/` in the tools package, BSD license, noticed in About). So the icon works with nothing installed, with no download and no popups; it is grey only while the tools are prepared ("MediaInfo is still being prepared") or if the package failed ("MediaInfo is not available: see Diagnostics").
  Path can be set in Settings; a path that is set and not there says "MediaInfo not found: <path>". The file is the only argument.

### Launching
- Launch external processes with argument arrays (no shell string concatenation); handle spaces/accents in paths.
- ffmpeg reads an image whose path contains `%` as a numbered sequence, so `f%03d.png` next to `f001.png` silently reads the other file, also with the `file:` prefix. ffprobe gets `-pattern_type none` on the image types where this was measured (Core `FfmpegInput`). M5 must use it for ffmpeg too.
- A second click on an icon while its launch is still waiting does nothing. Opening many files can be stopped from the status bar; the windows already open stay. Explorer that does not answer in 2 minutes counts as failed.

## FFmpeg and mpv package (user 2026-11-07)
The stock FFmpeg decoder for NotchLC misreads alpha: it reads one 8-byte block per 16x16 and one index per 4x4, so edges come out in steps of 4 pixels; the file has 8 bytes per partial 4x4 with one 3-bit index per pixel. FFmpeg 9.0.2 with `scripts/patches/ffmpeg-notchlc-alpha.patch` and mpv 0.42.0 are therefore built from source (`scripts/build-tools.ps1`, MSYS2 in `C:\msys64`, a build tool only) sharing one set of FFmpeg DLLs. All of it goes as a flat folder in the embedded package with the patch, `THIRD-PARTY-LICENSES.txt` and `packages.txt` (MSYS2 versions used). Hardware encoders and decoders are built in (NVENC, QSV, AMF, Media Foundation, user 2026-11-07): they cost little, since they load the driver when it is there. Not in this build compared with a "full" one: rare codecs. If the file is ever distributed, the GPL asks to offer the sources and the build scripts too.
