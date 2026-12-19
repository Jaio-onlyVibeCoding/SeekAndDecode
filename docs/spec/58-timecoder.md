# 58 - Timecoder (LTC timecode generator and reader)

Sidebar page "Timecoder" (spec/20): generates SMPTE linear timecode (LTC, SMPTE ST 12-1) as a WAV file. Jobs run in the SHARED queue of the
Render Queue panel (spec/60), so the queue, its progress, cancel, conflicts, parallel jobs and completion sound behave exactly as for conversions.
Manual only: there is no "LTC from selected files" action (DECISIONS 2026-11-03).

## Page layout
- Main fields (always visible; each remembers its last value in settings):
  - Frame rate: 23.976 (counts 24) / 24 / 25 / 29.97 NDF / 29.97 DF / 30. Default 25.
  - Start timecode `hh:mm:ss:ff` (`;` before the frames for drop-frame is accepted and displayed). Default 00:00:00:00.
    Every timecode field also takes digits only, filled from the right as in editors: `1000000` = 01:00:00:00, `500` = 00:00:05:00
    (up to 8 digits; decision M5d-3). The field then shows the full form.
  - Length given as EITHER a duration `hh:mm:ss:ff` OR an end timecode (a two-way switch; the other value is shown read-only, computed).
    The end timecode is the LAST frame included. Minimum 1 frame, maximum 24 hours. Default duration 00:10:00:00.
    At 29.97 DF the duration is counted like a DF timecode (decision M5d-3): 00:10:00;00 = 17982 frames, so start 01:00:00;00 ends at
    01:09:59;29; a duration with a frame number DF skips is invalid.
  - Output folder: text field + "Browse..." folder picker (custom path, remembered). No default folder: until one is chosen,
    "Add to queue" is disabled with the hint "Choose an output folder".
    A folder that is not there shows "Folder not found" (checked off the UI thread, decision M5d-6); it is asked again when the page is shown,
    when the field is left and when Browse... picks a folder, so a share that comes back or a folder created meanwhile clears it.
  - File name: proposed automatically from the values, e.g. `LTC_25fps_00-00-00-00_10m00s.wav`, and kept in sync
    (decision M5d-3: rates `23976fps`, `24fps`, `25fps`, `2997fps`, `2997DF`, `30fps`; duration with hours only above 0, minutes and seconds
    always, frames only above 0: `1h00m00s`, `00m05s12f`)
    while the user has not edited it; once edited by hand it is no longer overwritten (a small "Reset name" button restores the proposal).
    `.wav` is always the extension; characters invalid in Windows file names are flagged, never silently replaced.
- "Batch" expander (collapsed at start, above Advanced; user 2026-12-08, decision M5d-7): several files in one go, e.g. 10 files of
  10 minutes every hour from 01:00:00:00 (01:00, 02:00 ... 10:00:00:00).
  - Files: 1 to 100 (default 1). Offset `hh:mm:ss:ff`, from the start of one file to the start of the next (default 01:00:00:00,
    minimum 1 frame, counted like the duration at DF). An offset shorter than the length is allowed with a warning (the files overlap);
    the starts may pass midnight (they wrap).
  - The batch counts ONLY while the expander is open: closed, the page makes one file (the values stay for the next time).
    The open state, Files and Offset are remembered in settings.
  - Each file has its own proposed name from its own start; a name edited by hand gets `_01`, `_02` ... (`_001` from 100 files)
    before `.wav`. The name field shows the first file's name and "and 9 more" under it (a name edited by hand stays as typed in the field,
    without `_01`: decision M5d2-3).
  - One job per file in the queue; the name-taken question offers "Apply to all" again when several files are added.
  - The summary adds the number of files, the start of the last one and the total size; the button says "Add 10 to queue".
- "Advanced" expander (collapsed by default), standard broadcast values pre-set:
  - Sample rate 44.1 / 48 (default) / 96 kHz; bit depth 16 / 24 (default) bit PCM; channels mono (default) / stereo (same signal on both).
  - Level: peak level in dBFS, -24 to -6 in whole dB (decision M5d-3), default -6 dBFS (decision M5d-8).
  - User bits: 8 hex digits, default `00000000`. They read like the timecode (decision M5d-4): the last digit is binary group 1
    (bits 4-7), the first is group 8 (bits 60-63).
- Summary line: computed duration, end timecode, number of frames, estimated file size.
- "Add to queue" button: adds one Timecode job to the shared queue (and shows the queue panel). Invalid input disables the button and every
  invalid field is marked with a reason (tooltip + text), never applied.

## Automatic behaviour (not settings)
- Drop-frame flag (bit 10) set from the frame rate; colour-frame flag 0; binary-group flags 0; polarity-correction bit computed per frame
  so every frame has an even number of zeros (bit position depends on the rate as in ST 12-1).
- Drop-frame counting: frame numbers 00 and 01 are skipped at the start of every minute except minutes 00, 10, 20, 30, 40, 50.
  A drop-frame start or end timecode that does not exist is flagged as invalid.
- Timing is exact over long durations: every edge is placed at its exact time `n * den / num` seconds (sub-sample, the shaped edge allows it;
  decision M5d-5) using the exact rational rate (24000/1001, 30000/1001), so there is no drift after hours. The file holds
  `round(frames * sampleRate * den / num)` samples; the first edge is at sample 0, rising from low.
- Biphase-mark signal with shaped edges (rise/fall time 25 us, 10-90 %, the ST 12-1 value 25 +- 5 us; decision M5d-1;
  not a hard square wave) so the file plays cleanly in DAWs and hardware readers.
- Timecode wraps from 23:59:59:ff to 00:00:00:00 inside one file when start + duration passes midnight.
- Broadcast WAV: a `bext` chunk with TimeReference = start timecode as samples since midnight (real time, so 29.97/23.976 use the 1001 rate),
  so DAWs and editors place the file at its timecode automatically. Description field: "LTC <rate> <start>".
- Files that would exceed 4 GB are written as RF64 automatically (about 8 hours at 48 kHz / 24 bit / mono).
- Name conflicts, cancel and disk-space rules are the conversion ones (spec/60): ask Overwrite / Rename / Skip; cancel deletes only the
  incomplete output the app created; never touches any other file.

## Engine
- The LTC encoder is pure Core code (no I/O): frame value -> 80 bits -> samples, written into caller-provided buffers. Unit-tested.
- ffmpeg is not used (it cannot generate LTC). No new dependency.
- The WAV/RF64 writer streams to disk in chunks behind the file-system interface: memory stays bounded for any length.
- Progress = samples written / total samples. Runs off the UI thread, honours cancellation between chunks.

## Read (timecode reader; user 2026-12-08, decisions M5d2-1, M5d2-2)
The page has two tools, "Generate" (everything above) and "Read", chosen with the sidebar sub-items under Timecoder like Display and Screen
(decision M5d2-4; no tab strip, the page opens on the tool used last). Read tells which LTC a video or audio file carries and the
exact timecode at the very start of the file. It never changes the file and never adds anything to the Files list or the queue.
- Input: one file at a time (M5d2-2), dragged onto the page or chosen with "Browse..." (Windows open dialog, every file type; the last
  folder is remembered). Any file ffprobe/ffmpeg can read with at least one audio stream; a file without audio says "No audio in this file".
  The file is probed off the UI thread: name, container, duration, audio streams (codec, sample rate, channels) and the timecode the file
  declares, if any (bext TimeReference of a WAV converted with the real rate; the `timecode` tag of the format or of a stream, e.g. the
  tmcd track of a MOV or MXF).
- Audio stream: a drop-down when the file has more than one, the first by default ("#1  PCM 48 kHz stereo").
- Channel (stereo or more): Left / Right / L+R mix (M5d2-1); a mono stream shows "Mono" and no choice. Left = channel 1, Right = channel 2.
  The choice is remembered.
- "Read" reads the WHOLE file (M5d2-2) with an animated bar, the share read and Cancel; the page stays usable. Choosing another file,
  stream or channel clears the result (it is never mixed with an old one). Reading again is allowed.
- Result:
  - Start of the file: the timecode at sample 0, counted back from the first frame read, as `01:00:00:00 +12.4 ms (595 samples at 48 kHz)`
    (M5d2-1): the timecode of the frame running at sample 0 plus how far into that frame sample 0 lies (0 to one frame). When the LTC starts
    after some silence, the count still goes back to sample 0 with the rate read. Shown only when a forward segment was found.
  - First and last timecode read, frame rate (23.976 / 24 / 25 / 29.97 NDF / 29.97 DF / 30), DF flag, user bits (8 hex digits,
    as in Generate), level (peak dBFS of the LTC).
  - Declared timecode (metadata) and the difference with the start of the file in frames (+ ms), or "None in the file".
  - Segments: a list, in file order, of continuous parts with their position in the file (`mm:ss.mmm`), first and last timecode, direction
    (Forward / Backward) and what ends them: "Jump" (the next frame is not the one expected), "No signal" (a gap), "Direction change",
    "End of file". One segment for a clean file. At most 1000 rows; the rest is counted.
  - "Copy report" (M5d2-2) copies the whole result as plain text (English, one value per line) to the clipboard.
  - Nothing found: "No LTC found on <channel>" and, for a stereo stream, the suggestion to try the other channel.
- Rate detection: from the measured length of the frames (bit cells), not only from the frame numbers, so 23.976 is told from 24 and
  29.97 from 30; 29.97 DF from the DF flag. A file whose frames change rate is reported per segment.
- Backward LTC (tape or audio running backwards) is recognised from the reversed sync word and its timecodes are read normally;
  such segments are listed as Backward and never used for the start of the file.

### Engine (Read)
- Core (no I/O): a streaming decoder fed with float samples in chunks of any size: zero crossings with sub-sample interpolation,
  bit-cell clock that follows speed drift (0.8x to 1.2x), forward and backward sync words, frame value, user bits, flags, polarity check (an odd frame is
  rejected once the source has shown that it sets the polarity bit: some old devices never do);
  segment builder (jumps, gaps over 2 frames without a valid frame, direction changes; a single frame that does not follow is dropped when
  the next one carries on the segment, so one damaged frame does not split it) and the back count to sample 0 with the exact rational
  rate (the measured frame length only when the LTC runs more than 0.5 % off speed). Unit-tested on signals made by the M5d encoder
  (all rates, levels -40 to -6 dBFS, added noise, a click, reversed audio, jumps, gaps, start after silence, 24 h wrap).
- Infrastructure: ffmpeg decodes the chosen stream to 32-bit float mono at its own sample rate (`-map 0:a:N`, `pan` for Left / Right /
  L+R mix), streamed through a pipe in chunks: memory stays bounded for any length. Cancel kills ffmpeg. ffprobe gives the declared
  timecode. Every ffmpeg input goes through `FfmpegInput` (spec/40).
- Settings (`Timecoder` section, additive): last Read folder and channel.
## Settings (`Timecoder` section, additive, settings version unchanged)
Frame rate, start timecode, length mode + duration/end, output folder, batch (open state, files, offset), advanced values. The file name is not stored (always re-proposed).
Reset to defaults restores the defaults above (output folder becomes empty again).

## Not in scope
Timecode burn-in on video, MIDI timecode, LTC columns in the Files list, reading several files at once.

## Tests (spec/80)
- Core: encode -> decode round trip for every frame rate (values, user bits, flags, polarity bit); drop-frame sequences
  (00:00:59;29 -> 00:01:00;02, 00:09:59;29 -> 00:10:00;00); invalid DF timecodes; 24 h wrap; sample positions after 10 hours at 29.97/23.976 (no drift);
  end timecode <-> duration conversions; proposed file names; bext TimeReference values; size estimate vs real size.
- Integration: generate short files at each rate/format, verify with ffprobe (sample rate, bit depth, channels, exact sample count) and decode them
  back with the test decoder; RF64 switch tested with a size threshold injected for the test; cancel leaves no partial file.
- UI: page screenshots (FHD 100/150, 4K 200); validation messages; "Add to queue" adds a job visible in the queue panel on both pages;
  the panel show/hide state and height are shared between Files and Timecoder.
- Read (M5d2): Core decoder on encoder signals as listed above (start-of-file count exact to the sample, rate told apart, backward segments);
  integration: ffmpeg decoding of a WAV and of a MOV with LTC on its second channel, Left/Right/mix, cancel; UI: the Generate and Read sub-items, a read with fakes,
  result and segments, Copy report, screenshots of Read (FHD 100/150, 4K 200).
