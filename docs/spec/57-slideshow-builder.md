# 57 - Slideshow Builder

Sidebar page "Slideshow Builder" (spec/20, user 2026-11-05): joins video, image and audio files one after the other into ONE output file, video or
audio. The source files are never changed. The export is a job in the SHARED queue of the Render Queue panel (spec/60), so progress, cancel,
conflicts, disk-space checks, parallel jobs and completion sounds behave exactly as for conversions. Implemented in M5e (decisions M5e-1 .. M5e-3).

## Sequence
- Add files: drag & drop on the page, "Add files...", or "Add to Slideshow" from the checked files of the Files page (all files keep the
  checked list order). The same file can appear several times. Decision M5e-6: files added on the page are also imported into the Files list
  (when not there yet) and use its analysis; "Add to Slideshow" is in the Files list's right-click menu and toolbar (checked files) and in the
  Actions column of each file row (that file).
- Own settings (decision M5e-6): one "Own settings" card under the table for the selected row; each field has an "Own" switch (off = the
  sequence value, shown greyed); rows with own settings show an icon.
- A table of items in play order: reorder by drag and by Alt+Up / Alt+Down (like the Rename preview), remove with "-".
- Each item shows name, type, its length, its start in the output and any problem (not analysed yet, unreadable, setting too long for it).
- Length: video and audio use their own duration; an image uses "Image duration" (default 5 s). Any item can override it.
- Total output duration is computed live (Core), with crossfades subtracted and black gaps added.
- An audio file in a VIDEO export is shown as the canvas background colour while it plays (it is an item in the row, like any other: user asked
  for "one after the other"). A separate music track running under the whole slideshow is NOT in this version (see "Later").

## Transitions
Defaults for the whole sequence, and any item can override them (its row has an "Own settings" expander). A join belongs to the item before it:
the crossfade, its shape and the gap of an item's "Own settings" are those of the join that FOLLOWS the item.
- Fade in / fade out per item: seconds (0 = off), from and to the background colour for video and images, and to silence for audio.
- Crossfade between items: seconds (0 = off). Video and audio together. The two items overlap, so the output gets shorter by that time.
  Shape (decision M5e-1, both offered): **Dissolve** (default; ffmpeg `xfade=fade`, the two pictures mix) or **Dip to background** (the first
  goes to the fade target while the second comes from it). Audio is always a plain crossfade (`acrossfade`).
- A crossfade replaces the fades at its join (decision M5e-1): the fade out of the item before and the fade in of the item after are not applied
  there, and their rows say so. Fades at the start and end of the sequence, and at gap joins and plain cuts, are applied.
- Black between items: seconds (0 = off). Background colour (default black) and silence. With a gap set, there is no crossfade at that join: the
  two exclude each other, the row says so.
- A fade, crossfade or override longer than the item is reported on the row and blocks "Add to queue" until corrected. No silent shortening.
- Fade target with a transparent background (decision M5e-3): "Fades to" = **Transparent** (default; the picture's alpha goes down, gaps are
  transparent) or **Black** (fades, dips and gaps are opaque black). Sequence default + item override like the other transitions. With an opaque
  background colour the option is disabled: fades, dips and gaps use that colour.

## How a picture fills the canvas
Per item, with a default for the sequence:
- **Pixel perfect**: no scaling, centred, 1:1 pixels; what is larger than the canvas is cut, what is smaller shows the background.
- **Stretch**: fills the canvas exactly, the aspect ratio may change.
- **Clip horizontal**: scaled to the canvas HEIGHT, keeps the aspect ratio; whatever passes the sides is cut (a wide picture loses its sides; a narrow one shows bars at the sides).
- **Clip vertical**: scaled to the canvas WIDTH, keeps the aspect ratio; whatever passes the top and bottom is cut.
- **Fit** (added, default): scaled to fit entirely inside, keeps the aspect ratio, bars in the background colour. Nothing is cut or distorted.
Displayed size is used (rotation metadata applied, spec/70). Transparency is flattened over the background colour, unless the background is
transparent and the codec keeps alpha (decision M5e-3): then it stays transparent.

## Output settings
Defaults (decision M5e-1): Video, 1920 x 1080, 25 fps, background black, HAP (.mov), fill Fit, images 5 s, fades / crossfade / gap 0,
crossfade shape Dissolve, Embed audio on, 48 kHz stereo; audio export WAV 48 kHz 16 bit.
- Kind: Video or Audio.
- Video: canvas resolution (presets + custom, "Use first item" button, even-size rules per codec), frame rate (presets + custom; sources are
  converted to it), background colour (the Windows colour dialog of the Display Builder with its 16 custom colours, decision M5e-8; plus
  **Transparent**, decision M5e-3), codec and container from the function
  catalog of spec/60: HAP, HAP Alpha, HAP Q, ProRes (all profiles), MP4 (H.264), MP4 (H.265) (decision M5e-2), with each codec's own option
  (HAP chunks, ProRes profile, MP4 quality).
- Transparent background with a codec that keeps alpha (HAP Alpha, ProRes 4444 / 4444 XQ): the canvas, bars and empty areas are transparent and
  transparent pictures stay transparent. With a codec without alpha the export runs anyway: the transparency becomes black and the job's note says so.
  An opaque background colour with an alpha codec gives a fully opaque alpha channel. Choosing an alpha codec (or a ProRes 4444 profile) on the page
  ticks Transparent (decision M5e-8; it can be unticked, and loading a preset keeps what it saved); an alpha codec on a colour shows an amber line:
  the transparent parts of the pictures are laid over the colour.
- Audio in a video export: "Embed audio" on/off (default on when any item has audio; codecs that cannot carry audio disable it with a tooltip). Items without
  audio (images, silent video) contribute silence, so the sound stays in sync. Sample rate 48 kHz by default, stereo (others are mixed to it).
  HAP and ProRes carry 16-bit PCM audio (decision M5e-5), MP4 AAC (as spec/60).
- Audio export: WAV (16 bit default, or 24 bit), MP3 (libmp3lame, 320 kbps default), AAC (256 kbps default, in .m4a), with sample rate
  (48 kHz default). Video files give their audio; images and silent video give silence of their length (option "Skip items without audio", default off).
- Output folder: one folder chosen with Browse (or typed), remembered, checked like the Timecoder's (spec/58); file name proposed "slideshow"
  plus the extension of the output, editable; conflicts as in spec/60 (decision M5e-5).
- Settings of the page (sequence defaults and output) are remembered. Named presets (decision M5e-5): a preset holds the Sequence and Output
  settings, not the items nor the folder; the page has a Preset menu (load one, "Save as preset..."); Settings > Slideshow lists them with
  Rename and Delete.

## Page layout (decision M5e-5)
Two columns: the item table on the left (it grows with the window), a fixed column on the right with the Sequence and Output cards and
Add to queue at the bottom; the shared Render Queue panel under the page, as on Files and Timecoder.

## Rules
- All logic in Core with no I/O: timeline math (start, overlap, total, validation) and the ffmpeg filter graph builder, argument array only, tested without running ffmpeg.
  Cutter (spec/59) uses the same segment and transition builder.
- Probing data comes from spec/40 (M3). Unanalysed items wait; broken ones block with a clear reason.
- Long lists (decision M5e-4, measured): every input of one filter graph keeps about ten decoded frames, so one graph grows by 140-300 MB per
  4K item (50 x 4K HAP: 8.2 GB). A list whose pictures need more than 40 million pixels (each item: its picture plus the canvas) or more than
  25 inputs is rendered in groups into lossless temporary files next to the output (FFV1 + float PCM in Matroska), which are joined with the
  same transitions (a dip is split between the two groups), in groups again when there are many. One job, one progress bar; each group file is
  deleted once it has been read, all of them on cancel or failure (spec/70); the free-space check counts them. Sound exports are always one graph.
- Variable frame rate, mixed frame rates, sample rates and channel layouts must all give an output in sync (checked with test assets).
  A video output is made of whole frames: lengths and gaps go to the nearest frame of the output rate, crossfades to the frame below (they
  never get longer than typed: 0.5 s at 25 fps is 12 frames); the row shows the times used (decision M5e-7: the tooltip always gives the
  crossfade or gap after the item, a grey note in the problem column only when it differs from the typed value). Times in the table and the
  summary are hh:mm:ss:ff at the output frame rate (M5e-7; non-drop numbering: 29.97 counts 30 frames a second). Every piece is cut by frame and sample counts
  and a stream shorter than it said is extended with its last frame or silence, so the sound never drifts.
- A long filter graph is passed to ffmpeg in a temporary file next to the output (a Windows command line holds 32767 characters). The inputs
  stay on the command line: an export whose command would still be too long (a sound export of hundreds of files with long paths) keeps Add
  to queue off with the reason and the advice to split the list (decision M5e-7); the job checks it again before it starts.
- The output can never be one of the slideshow's own files (the source of a running job, R2-1), also with Allow overwriting files on: Add to
  queue stays off with the reason, and the job refuses it before writing.
- The output is added to the list as a normal file (with no parent: it has many sources), not as a converted child of spec/30.
- Saving a sequence as a project file is not in this version (spec/00: the list is not persisted); keep the model serializable.

## Later (not in M5e)
Music track under the whole slideshow, Ken Burns (pan and zoom) on images, other transition shapes, project files.

## Acceptance
Core tests: timeline math, every validation, filter graph for each combination. Integration tests: real exports of mixed items verified with ffprobe (duration, size, frame rate, audio) and
a frame check of the first and last picture, fill modes compared at known pixels, transparency kept with an alpha codec, source hashes unchanged,
cancel leaves no partial file. Screenshots reviewed. Human checkpoint: real material on real tools.
