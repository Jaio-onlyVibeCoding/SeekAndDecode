# 70 - Stability and robustness

## Stability and robustness requirements
Processes (ffmpeg / ffprobe)
- Always read stdout AND stderr continuously (avoid pipe-buffer deadlocks). Use a timeout for ffprobe (30 s, user 2026-11-06) so a broken file or slow network path never hangs the app. A killed process can stay alive while a read from a slow share ends: wait for it, at most 3 minutes, before freeing its slot.
- On cancel or app exit kill the whole process tree: no orphan ffmpeg processes. On startup clean leftovers from a previous crash.
- Check the exit code, then verify the output: it exists, is not empty and can be probed. Only then add it to the list as a converted child.
- Write output to a temporary name (e.g. `name.ext.part`) in the destination folder and rename on success; delete the partial file on failure or cancel.
- Before starting a job check free disk space and write permission on the destination; fail that job with a clear message, never crash.
- While jobs are running keep Windows awake (SetThreadExecutionState) and release it when the queue ends.
- Extract embedded ffmpeg/ffprobe atomically (extract to a temp name, then rename), verify version/hash, and handle two app instances starting at the same time
  (named mutex or safe extraction). If antivirus blocks the extraction show a clear message with the folder path.
- At startup run a quick self-check: ffmpeg/ffprobe run and report a version; the `hap` encoder (and snappy) is available. Show results in Help > Diagnostics.

Paths and files
- Accents, spaces, non-Latin characters, very long paths (> 260 characters: enable long-path support in the app manifest), UNC/network paths, removable drives that disappear mid-job.
- Normalise paths for duplicate detection (Windows paths are case-insensitive). Avoid infinite recursion on junctions/symlinks when scanning folders.
- Locked, read-only, access-denied or vanished files become an error state on the row; never an exception that escapes.
- Never read the whole file into memory; handle multi-GB files.
- Windows Security "Controlled folder access" blocks writes of apps it does not trust into Documents, Pictures, Videos, Music, Desktop and Favorites
  (seen on the test PC, decision R1-7): a write refused under one of these folders (Display Builder PNG, frame export, conversion output, rejected list)
  says "Windows Security may be blocking Seek and Decode (Controlled folder access): allow it in Windows Security > Virus & threat protection >
  Ransomware protection > Allow an app through Controlled folder access, or save in another folder." Elsewhere the message stays "Access denied.".

Probing correctness (ffprobe)
- Pick the first real video stream (ignore embedded cover art / attached pictures). Audio files with cover art must still be classified as audio.
- Frame rate: handle fractions (30000/1001 -> 29.97) and variable frame rate (compare avg_frame_rate and r_frame_rate; show the average and flag VFR in a tooltip).
- Rotation metadata (e.g. 90 degrees): decide and document whether Resolution shows coded or displayed size (propose: displayed size, tooltip shows coded size).
- Missing fields (bitrate, duration, frames, sample rate) show empty, never 0 or an exception. If the container has no bitrate, derive it from size/duration and mark it estimated.
- Multiple audio tracks: show the first one, tooltip lists the others.

UI and performance
- Virtualised list (thousands of rows). Probing with limited concurrency (about half the CPU cores), cancellable when rows are removed.
- Throttle UI updates from progress events (max ~10 per second). Cap log buffers.
- Never touch UI objects from background threads. All long work uses cancellation tokens.
- Importing very large selections must stay responsive (batch the UI updates).
- Handle DPI/monitor changes while running.

Resilience
- Global unhandled-exception handlers (UI thread, tasks, AppDomain). Log to `%LOCALAPPDATA%\SeekAndDecode\logs` with rotation; Help > Open logs folder.
- Log: app version, ffmpeg version, the exact command line of every job, exit code and the last stderr lines of failed jobs.
- Settings: atomic writes (write temp + replace), keep a `.bak` of the last good version, fall back to it (then to defaults) if the main file is corrupted.
- Partial outputs and temp files are always cleaned up.

Distribution
- An unsigned, self-extracting exe that launches other executables can trigger SmartScreen/antivirus warnings. Plan for: publishing SHA-256 hashes, an optional code-signing certificate
  if shared widely, and testing the final exe on a clean Windows 10 and Windows 11 machine with Defender on.
- Do not enable trimming/AOT options that break reflection-based libraries without testing the published exe (test the PUBLISHED build, not only the debug build).

## Log panel (user 2026-11-04)
- A "Log" toggle button at the far right of the menu bar (File, Edit, View, Help) opens and closes the app log inside the app (no
  external editor); in the theme colour while open. Read-only: scroll, level selector, search. No other functions.
- Docked: above the current page, a quarter of the main area by default; a splitter under it changes the share (10-90 %, remembered).
  While a dialog of the page is open (Rename, Import path, Remove, Clear, Skipped) the dialog takes the whole main area and the log
  is hidden; it comes back, still following, when the dialog closes.
- Detach / Attach button in the panel header: detached, the panel is its own window "Seek and Decode - Log" (not owned by the main
  window, so it can stay on another screen; size and place remembered; a place on a screen that is gone is not used). Closed by the
  window X or by the Log button; the detached choice is remembered for the next opening. The app closes it when it ends.
- Level selector: All / Warnings and errors / Errors only. Search the log: entries that contain every word (message, level, time;
  case-insensitive). The header says "N entries" or "N of M entries"; an empty result says so.
- Live: when it opens the panel reads the last 1 MB of the current log file, then receives every new entry the app writes (ILogFeed:
  FileAppLog passes the text of each entry to followers under its lock, so nothing is lost or repeated; the file is never watched).
  New entries are added every 250 ms on the UI thread; at most 5000 entries in memory (the oldest go; the file is not touched). Only
  this app's entries are live (another running instance writes to the same file but is not followed). While closed nothing is
  followed or kept.
- Follows the bottom while the list is scrolled to the bottom; once the user scrolls up it stays there until scrolled back down.
- Time, level (WARN yellow, ERROR red) and message in a monospaced font; an exception's lines belong to its entry.
