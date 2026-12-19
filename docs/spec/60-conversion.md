# 60 - Conversion

### Conversion
Allowed conversions (only compatible targets are offered per file type):
- Any video -> HAP, HAP Alpha, HAP Q, ProRes, MP4 (H.264), MP4 (H.265), or WAV (audio-only extraction).
- Any audio -> WAV.
- Any image -> PNG, TIFF, or a short still video (see "Image to video" below) in HAP, HAP Alpha, HAP Q, ProRes, MP4 (H.264) or MP4 (H.265).
- If the selection mixes types, the Render Queue panel groups files by type and each group has its own target-format selector.
- NotchLC is NOT included: ffmpeg has no NotchLC encoder (decode only). Do not attempt workarounds.
- HAP: the ffmpeg encoder only offers the formats hap, hap_alpha, hap_q. There is NO 8/10-bit option and no HAP Q Alpha. Do not add a bit-depth selector.

Output rules:
- Files list of the panel (decision M5-9): Convert adds files after those listed (a file is listed once); each row has an x, Clear empties the list; Add to queue keeps it,
  so the same files can be queued again with other choices. A row shows only the file name, with a warning icon and the reason in its tooltip when it cannot be converted
  (no planned output name).
- Output folder: row 1 a "Source folder" check box (save next to the source) and the Suffix box; row 2, only when the box is off, the folder path and a folder button (picker).
- Default output name = source name (only the extension changes). Optional suffix text field appended to the name.
- Never modify, overwrite or delete source files (renaming is only done by the Rename feature, spec/35). If the resulting output path equals the source path
  (e.g. WAV -> WAV or PNG -> PNG in the same folder with no suffix), block it and require a suffix or another folder.
- Name conflicts (output file already exists): ask the user: Rename automatically (name_2, name_3..., decision R3-1) / Skip,
  with an "Apply to all" checkbox. Overwrite is offered only with Settings > Storage > "Allow overwriting files" on (off by default, decision R2-3);
  with it off the question says so and names the setting. With it on, a file listed in the Files page may be overwritten too (it is analysed again,
  spec/30); the replaced file is deleted for good. Overwrite is never possible for a source of the batch or a file another queued job uses: the button
  is disabled and those get a numbered name (decisions M5-4, R2-3). The setting is read again when the output is published: turned off meanwhile, the
  output gets a numbered name and the job's note says why.
- Cancel removes only the incomplete OUTPUT file that the app itself created, never anything else.

Format options:
- HAP / HAP Alpha / HAP Q: ffmpeg `hap` encoder (`-format hap | hap_alpha | hap_q`), `.mov` container.
  - Checkbox "Enable chunks" + chunk count field (1-64) shown when enabled, default value 4 when enabled. When the checkbox is off use 1 chunk (ffmpeg's own default).
     Off: "Default: 1 chunk" at the right of the check box. On: the field, then "Limit: 1-64" (the real limits of the ffmpeg 9.0.2 hap encoder,
     `-chunks` 1..64). Every switch of the check box puts the field back to 4. The tooltip explains chunks briefly and points to
     Guide > Convert files > HAP chunks, which explains them in full (decision M5-12).
    ffmpeg may adjust the value so frames divide evenly: show the effective value in the log.
  - Chunks only work with the snappy second-stage compressor (with compressor `none` chunks are limited to 1): use snappy
    and verify the bundled ffmpeg build supports it. Show a note if chunks cannot be honoured.
  - Handle odd frame sizes (HAP needs 4-pixel alignment) and test it: pad at the right and bottom to the next multiple of 4 (black; transparent with alpha),
    so the source pixels stay 1:1; the log says so (decision M5-1). H.264 pads the same way to even sizes.
  - Audio inside HAP files: uncompressed PCM (decision 3).
  - 10-bit sources are converted to the 8-bit pipeline of the encoder; mention this in a tooltip.
- MP4: H.264 + AAC. Quality selector with exactly two levels: "Low" and "Standard" (default: Standard).
  Proposed mapping, keep as named constants and confirm in plan mode: Standard = CRF 23 / AAC 192 kbps; Low = CRF 28 / AAC 128 kbps; preset medium; yuv420p; `+faststart`.
- MP4 (H.265) (decision M5e-2): libx265 + AAC in .mp4, the same two levels "Low" and "Standard" (default Standard): Standard = CRF 28 / AAC 192 kbps,
  Low = CRF 32 / AAC 128 kbps; preset medium; 8-bit yuv420p; even sizes padded like H.264; tag `hvc1` (QuickTime / macOS); `+faststart`.
  Row tag "MP4 H.265 Standard"; the H.264 function keeps its row tag "MP4 Standard".
- ProRes: ffmpeg `prores_ks` encoder, `.mov` container. Profile selector: Proxy, LT, 422, 422 HQ, 4444, 4444 XQ (default 422 HQ).
  4444 / 4444 XQ keep the alpha channel (`yuva444p10le`); the 422 profiles use `yuv422p10le`. Audio: uncompressed PCM (as HAP, decision 3).
- WAV from video: audio only, PCM, source sample rate preserved. Audio -> WAV: same.
- Several audio tracks (decision M5-3): an "Audio tracks" option appears only when a file to convert has more than one audio track; the choice is saved in the settings.
  WAV: "First track" (default), "All tracks in one WAV" (one multichannel file, channels in track order), "One WAV per track" (names end in `_a1`, `_a2`...,
  one child row each). HAP, ProRes, MP4 (H.264, H.265): "First track" (default) or "All tracks". A file with one track ignores the option.
- Frame rate (decision R2-8): HAP, HAP Q, HAP Alpha, ProRes and MP4 (H.264, H.265) made from a video have a "Frame rate" option, an editable list with "Same as source" (default)
  and 23.976, 24, 25, 29.97, 30, 50, 59.94, 60; any rate from 1 to 240 can be typed, a bad value shows an error and is not saved. The choice is saved in the settings.
  The ffmpeg `fps` filter runs first: frames are dropped or repeated and the duration stays the same (no speed change); NTSC rates are exact fractions
  (29.97 = 30000/1001). A source already at that rate (within 0.01) is not touched. The job notes say the change, the progress counts the new frames,
  and the converted row tag says the rate ("HAP Q 25 fps"). Images keep their own "image as video" rate; audio and still image targets ignore it.
- PNG / TIFF: lossless.

Image to video:
- Turns one still image into a video file showing that image for the whole duration. Codec = any video target above
  (HAP / HAP Alpha / HAP Q / ProRes / MP4 H.264 / MP4 H.265) with that codec's own options.
- Duration: default 1 s, editable from 0.1 s to 1 hour. Frame count = round(duration x fps), at least 1 frame (exact frame count, `-frames:v`).
- Frame rate presets 23.976, 24, 25 (default), 29.97, 30, 50, 59.94, 60, plus a custom value; NTSC rates are passed as exact fractions (24000/1001 ...).
- Resolution = the image's size, with the same alignment handling as video (4-pixel alignment for HAP, even size for H.264).
- Alpha is kept with HAP Alpha and ProRes 4444 / 4444 XQ; other codecs drop it (composited on black), with a note in the panel.
- No audio track. Naming and conflict rules as above (e.g. `logo.png` -> `logo.mov`). Progress uses the frame count.

Shared queue:
- The queue holds jobs of different kinds behind one job interface: Conversion (this file), Timecode (spec/58), Slideshow (spec/57), Cut (spec/59), and later kinds. A job may have several inputs (Slideshow).
  Ordering, parallel jobs, progress, cancel, conflicts, disk-space checks and completion sounds are the same for every kind.
  Each row shows its kind (icon) and output name. Build the queue in M5 with this job interface so M5d only adds a new job kind.

Start, pause, one job at a time (decision M5-9, replaces "Parallel jobs"):
- Added jobs wait for Start (play button). Once started, jobs added while the queue runs join it; when every job has ended the queue waits for Start again.
- One job runs at a time (ffmpeg already uses every core). The scheduler keeps a parallel limit internally (fixed to 1) for future use.
- Pause (same button): the running ffmpeg process is suspended at once and resumed exactly where it was by Start; no other job starts while paused.
  Cancel works on a paused job. Windows may sleep while the queue is paused.
- Queue buttons are icons with tooltips (Start/Pause, top, up, down, bottom, remove, cancel, cancel all, clear finished); each job row shows its function's icon
- Decision M5-10: tooltips are one or two words; Remove, Cancel, Cancel all and Clear finished ask "Yes / No" first (only when they would act); a done job has a "Select in the list" button
- Decision M5-11: compact job rows; the Select in the list button uses the magnifier-over-list icon; Inspect frames uses a film frame icon; a click on an empty part of
  the Queue card clears the job selection.
  (opens its folders and its source's converted rows); no paths under the job names nor below the queue (the row tooltip has output, source and message); name, status and progress
  share the row width and never overlap; the file list has its x at the left; the suffix box has a "Suffix:" label.
  (Convert arrows), not its name; future job kinds do the same.

Progress:
- Per-file progress bar, overall progress bar, percentage, speed and estimated time remaining
  (use `ffmpeg -progress pipe:1` with the probed duration; for images use file count),
  status (queued / running / done / failed / skipped / cancelled), per-job and "Cancel all" buttons, log view for failures.
- All ffmpeg work runs off the UI thread; errors never crash the app.

Queue ordering:
- The user can reorder jobs in the queue as long as they have NOT started (status "queued"). Running, finished, failed and cancelled jobs are locked.
- Ways to reorder: drag & drop inside the queue (with a clear insertion marker), "Move up / Move down / Move to top / Move to bottom"
  buttons or context-menu items, and keyboard shortcuts (e.g. Alt+Up / Alt+Down). Multi-selection of queued jobs can be moved together.
- Queued jobs can never be dragged above running jobs; locked rows show a lock/disabled state with a tooltip.
- A queued job can also be removed from the queue ("Remove from queue") without affecting anything on disk.
- The scheduler always takes the next job from the CURRENT order of the queued jobs, including when several jobs run in parallel.
  Reordering while the queue is running must be thread-safe and must never interrupt or duplicate a running job.
- New jobs added while the queue is running are appended at the end of the queued jobs.
- After any reorder, the overall estimated time is recalculated and the order is covered by unit tests (scheduler + reorder rules).

### Completion sound
- Default: play a sound when the whole queue has finished (not for each file). A different sound is used if at least one job failed.
- If the user only cancelled the jobs, play nothing.
- Settings > Notifications: "Play sound when the queue finishes" (default ON), "Play sound after each file" (default OFF),
  optional custom WAV file for success and/or for errors (file picker + Test button), "Use default sound" to go back.
- Default sounds = Windows system sounds (no embedded audio assets needed). Success default: `C:\Windows\Media\Windows Proximity Notification.wav` (user 2026-11-05). Error default: `C:\Windows\Media\Windows Critical Stop.wav` (decision M5-7). If a custom file is missing or unreadable at playback time,
  fall back silently to the default sound (and to the system beep if that is missing too). Volume follows the system volume.
- Do not block the UI thread while playing. Keep the playback code behind a small interface so it can be tested/mocked.
