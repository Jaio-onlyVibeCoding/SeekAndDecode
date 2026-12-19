# 59 - Cutter

Sidebar page "Cutter" (spec/20, user 2026-11-05): trims one audio or video file and exports the result, cutting at the head, at the tail and also parts in
the middle. The source file is never changed. The export is a job in the SHARED queue of the Render Queue panel (spec/60). Implemented in M5f, after M4b
(frame access) and M5e (transitions).

## Working on a file
- Open a file: drag & drop on the page, "Open...", or "Send to Cutter" from a row of the Files page (its Actions column, scissors icon, and its right-click
  menu; disabled for images). Sending the file already open only shows the page: its parts stay. One file at a time; several exports of the same file can be queued.
- No in-app playback (spec/00 stays, except the held-arrow sound below). The timeline shows:
  - video: still frames from the Frame viewer engine of M4b, exact on release, with the frame number and timecode; first/previous/next/last frame keys;
    one large frame above a bar with the kept parts and the In/Out marks, no thumbnail strip (decision M5f-2);
  - audio: a waveform image made once by ffmpeg in the background, with an animated indicator (spec/20 "Busy feedback"); a video with sound
    shows it under the bar too when the "Waveform" check box is on (decision M5f-8);
  - keys: Left/Right one frame (audio: 10 ms), Shift+Left/Right one second, Home/End first and last.
  - zoom (decision M5f-10): the bar shows the whole file; - / + halve or double the seconds shown around the cursor (down to one second), Ctrl+wheel
    zooms around the pointer, Fit shows the whole file; zoomed in, a scroll bar moves the view and the view turns a page when the cursor leaves it.
    The waveform is read at 100 peaks a second (at most 1,000,000 peaks: a longer file gets fewer) so it stays sharp up close.
  - times (decision M5f-11): every time of the page (cursor, marks, table, Go to) is hh:mm:ss:ff, frames at the video's rate, hundredths of a
    second for sound. Typed: hh:mm:ss:ff with ":" (fewer fields count from the right), or digits alone filled from the right (500 = 00:00:05:00,
    40600 = 00:04:06:00); Go to also takes a video frame number after f (f250). The frames of a label are the rate rounded (30 at 29.97: non-drop-frame,
    0.1% slower than the clock); a rate far from a whole number (12.5 fps) drifts more, a known limit.
  - sound: holding Left/Right where there is a waveform plays the sound at normal speed in that direction (backwards reversed) and the cursor follows:
    the one in-app sound of the app, to find a cut by ear (decision M5f-9; ffmpeg decodes, Windows winmm plays);
  - "Preview in player" plays the current result of the selection in the player (spec/50): mpv plays the kept parts in order straight from the
    source through an EDL, nothing is rendered; crossfades and fades are not shown and the tooltip says so (decision M5f-3). Always the bundled mpv (only mpv
    reads an EDL), also when another player is set in Settings; the parts start at the file's own timestamps (what mpv's EDL reads).
- Mark In (I) and Mark Out (O) on the timeline, or type a time or a frame number. Each pair adds a KEEP part, in time order (after the last part that
  starts at or before it, also after a reorder). A part that overlaps another stays separate and its row warns in grey that the section is in the result
  twice (decision M5f-5). A "Remove this part" mode does the inverse: marking a middle section splits a part in two; with no part yet it removes from the whole file.
- A table of the parts kept: start, end, length, drag or arrows to reorder (default: source order), "-" to delete. Total output length computed live (Core).
  Start, End and Length are typed in (decision M5f-11): a first click selects the row, a second click on a time edits it; Enter or clicking
  elsewhere applies, Escape cancels; a new start keeps the end, a new end keeps the start, a new length keeps the start and moves the end; a
  time that does not fit turns the field red with the reason and changes nothing.

## Joins
- Fade in at the start of the result and fade out at its end: seconds (0 = off).
- Between parts, one choice for all joins, with an override per join: Cut (default), Crossfade (seconds), or Fade out + fade in (seconds each).
  Crossfade overlaps the parts and shortens the output by that time. Video and audio move together.
- A transition longer than its part is reported on the row and blocks "Add to queue".

## Export
- Result: one file with the parts joined (default), or "Each part as its own file" (`name_part01`...; joins do not apply, every file gets the fade in and
  fade out: decision M5f-5).
- Format: every part is decoded and encoded again, so cuts land exactly on the marks (a stream-copy "Fast" mode was built and removed at the
  M5f checkpoint, decision M5f-10). Codec and settings from the function catalog of spec/60, "Same as source" where the catalog can do it.
  The formats are those of the Slideshow Output card (spec/57: HAP / HAP Alpha / HAP Q / ProRes / MP4 H.264 / H.265; WAV / MP3 / AAC). "Same as
  source" (default) keeps the source's format when it is one of them, otherwise ProRes for video and WAV for audio (decision M5f-1).
- Video and audio file kinds both; a video can also be exported as audio only.
- Page layout (decision M5f-7): two columns as the Slideshow Builder: frame, keys, bar and parts table on the left; Joins and Export cards on the
  right; the shared Render Queue below. The join after a part is overridden in a "Join after" column of the table.
- Output as the Render Queue: "Source folder" (on by default) or a chosen folder, Suffix (default `_cut`); the full file name is proposed from the
  source name and the suffix and stays editable (decision M5f-7). Conflicts as spec/60. The result is a converted child row under its source (spec/30), tag "Cut".
  "Each part as its own file" queues one job per part.

## Rules
- Core with no I/O: parts math (merge, overlap, order, frames <-> time at the real frame timestamps of M4b), validation and the filter graph, using the same segment builder as Slideshow Builder (spec/57). Argument arrays only.
- Variable frame rate: marks are stored as timestamps, shown as frames. The cut writes a constant rate: the nominal rate of the file (the average
  would merge neighbouring frames), with a note. Audio stays in sync across joins.
- Each part is read from 1 s before its mark and trims that second in the filter graph: some containers (MPEG-TS with B-frames) seek by
  decoding time and would land on the keyframe after the mark.
- Multiple audio tracks: first track by default, all tracks as an option when the container can carry them.

## Acceptance
Core tests: parts math, validation, filter graph for each join. Integration tests: head, tail and middle cuts on H.264, HEVC, VFR, HAP, ProRes and WAV verified with ffprobe (duration) and by comparing first/last frames with frames
extracted independently; source hash unchanged; cancel leaves no partial file. Screenshots reviewed. Human checkpoint: real clips, cut points judged by you.
