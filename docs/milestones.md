# Milestones

Work one milestone per session. For each: plan mode first, then implement task by task. Read ONLY the spec files listed.
A milestone is finished only when every acceptance item is demonstrated with command output (or a screenshot you have looked at).

## M0 - Tooling and decisions
Read: spec/00, 10, 80, DECISIONS.md.
Tasks:
1. Interview the user about the open decisions in DECISIONS.md (one batched question, with your recommendation for each). Record answers.
2. `git init`, `.gitignore`, `.editorconfig`, `global.json` (.NET 10 SDK), `Directory.Build.props` (nullable, warnings as errors, analyzers), solution and projects per spec/10.
3. `scripts/verify.ps1`, `scripts/build.ps1`, `tests/make-assets.ps1`, `scripts/fetch-ffmpeg.ps1` (pinned version + SHA-256, binaries NOT committed to git).
4. Configure `.claude/settings.json`: review the starter permissions against the current Claude Code docs and fix the syntax if needed; add a Stop hook that runs
   `scripts/verify.ps1 -Quick` when source files changed (exit code 2 with a short message on failure; guard against infinite loops; do nothing if no solution exists yet).
   Confirm with the `/hooks` and `/permissions` views and prove the hook works by breaking and fixing the build once.
5. Fill the "Commands" section of CLAUDE.md with the real commands.
Acceptance: verify.ps1 passes on the empty skeleton; hook demonstrated; decisions recorded; first commit made.
Human checkpoint: answer the decision questions; confirm the ffmpeg download source.

## M1 - Application skeleton and packaging
Read: spec/00, 10, 20, 70, 80.
Tasks: Avalonia app with dark theme and left sidebar navigation, File/View/Help menus (empty actions ok), settings service (atomic writes, .bak, versioned, reset to defaults),
logging with rotation, global exception handling, ffmpeg/ffprobe embedded + atomic extraction + self-check + Help > Diagnostics, `--selftest` switch, single-file publish.
Sidebar pages Files, Pixelmap Builder (formerly Map Builder; sidebar sub-items Display Builder / Screen Builder, empty placeholders until M5b/M5c), Settings, Diagnostics; settings model has (empty) sections for builder presets and layouts.
Acceptance: `scripts/build.ps1` outputs ONE exe; the published exe runs on this machine and passes `--selftest`; headless screenshots at FHD@100%, FHD@150%, 4K@200% reviewed by you;
simulated corrupted settings file falls back correctly (test); a thrown test exception is logged and shown, app survives.
Human checkpoint: run the exe, check look and feel at the screen resolutions available, approve or request changes.

## M1b - Sidebar background theme
Read: spec/10, 20, 25, 70, 80.
Tasks: 1) prototype: render sample PNGs (several seeds, Windows accent + 2 custom colours, FHD@100% and 4K@200%) and get the user's approval of the look
before integrating; 2) Core composition generator, colour derivation, contrast maths; 3) Skia rasteriser on a background thread at device size;
4) sidebar integration with readability plates; 4b) collapsible sidebar (icon rail, button + View > Sidebar Ctrl+B, remembered; spec/20); 5) Settings > Appearance > Theme colour (Windows accent / 12-colour palette + hex), live update.
Acceptance: Core tests (determinism, bounds, colours, hex); contrast test for several seeds and colours passes (expanded and collapsed); render time at 4K@200% measured (< 300 ms); collapse/expand UI test (state remembered, no render triggered);
screenshots at the three sizes reviewed by you; published exe passes --selftest.
Human checkpoint: approve the prototype look, then check the sidebar in the published exe with your Windows accent and a custom colour,
and collapse/expand it.

## M2 - Import and list
Read: spec/00, 20, 30, 35, 45, 70, 80.
Tasks: drag & drop (files, folders, mixed), File > Import, recursive scan, hierarchy tree, duplicates, skipped-files summary, virtualised list, checkboxes, Select all, Clear,
filename checker in Core with the default criteria, warning icon + highlighted characters + tooltip, status-bar counter and "show only files with name alerts" toggle,
Size column + total size in the status bar, File > Import path..., network folders (UNC by name or IP, cancel, failures in the summary),
Windows credential prompt + Settings > Network shares (password only in Windows Credential Manager).
Extra acceptance: path parser tests; scan tests with a fake file system for slow/vanishing/denied network folders; IP UNC import tested on `\\127.0.0.1\C$` when available;
Credential Manager tests with a fictitious server that always clean up.
Acceptance: tests on generated trees (including accents, long paths, junction loop); filename checker tests from spec/45 pass; 5,000-file import keeps the UI responsive (measure and report);
screenshots show flagged rows with icon and colored characters (reviewed by you).
Human checkpoint: try drag & drop with real folders.

## M3 - Probing, columns, highlighting
Read: spec/00, 30, 40, 45, 70, 80.
Tasks: ffprobe runner with timeout and concurrency limit, parser with fixtures, all columns, column chooser (View > Columns), highlight rules with RGB picker, duration columns,
Settings > Filename alerts (all customisable criteria, allowed symbols, extra criteria, RGB alert color, "Test a name" box, reset) and the optional "Name alerts" column.
Media filter fields in the Files filter (spec/30, user 2026-11-03): video codec, alpha channel, audio (yes/no, channels, codec), resolution, frame rate, duration, bit depth, interlaced; "not analysed yet" handled explicitly.
Acceptance: parser tests for every asset (VFR, rotated, no audio, cover art, corrupt, zero byte); rules tested; filename alert settings persist, update rows live and survive export/import of settings (test);
UI screenshots show neutral vs highlighted colors with good contrast.
Human checkpoint: check values against MediaInfo on some real files; check that the filename alerts match what you consider problematic names.

## M3b - List and settings requests (user 2026-11-05, after the M3 review)
Read: spec/00, 30, 40, 45, 20, 80. In priority order (small and independent first, then the ones that need a decision or change the row model):
1. Copy in the right-click menu: values and texts in the list and in other fields can be copied.
2. Right click on the column titles opens the same list as View > Columns.
3. Settings: a vertical menu at the right to jump straight to a section.
4. Refresh and analyse again the selected files (values change when a file was replaced on disk; same busy feedback as the analysis). Must skip the saved analysis results (spec/40).
5. On/off switch to show or hide the files that were not analysed.
6. "File folders only" becomes a switch with 3 options: whole tree / only the folder of each file / files without any folder.
7. Filters: only the 3 original items are shown by default; every other field stays available and is turned on or off in Settings.
8. Sort the list by any column: ascending, descending, or by type.
9. Highlight rules split in two, each with a tooltip giving the reason for the colour:
   - "Accepted files" (above): the same rules, but they colour the background of the whole row: green when it matches, red when a rule does not match.
   - "Field rules": the rules as they are now (colour of the text of the field).
To clarify with the user before starting (one batched question): which are the 3 original filter items of point 7 (first 3 fields, or the 3 kinds of filter?); what "by type" means in point 8 (group by Type column, or by extension); how sorting works with the folder tree in point 8 (inside each folder, or flat); in point 9, whether all accepted-file rules must match for green and what colour a file not analysed yet has; in point 5, whether "not analysed" covers waiting files, unreadable files or both.

## M4 - Row actions and selection
Read: spec/00, 30, 50, 70, 80.
Tasks: pinned Actions column (Explorer, MediaInfo, Player, Convert), player = bundled mpv by default with optional external players in Settings (spec/50), MediaInfo detection, toolbar with the functions behind a "Toolbar" switch, acting on the checked files (convert, open with player when same player, remove), launching via argument arrays.
Acceptance: launcher tests with fakes; paths with spaces/accents/commas verified on this machine; disabled states have tooltips.
Human checkpoint: confirm MediaInfo and your players open correctly.

## M4b - Frame viewer
Read: spec/00, 50 (Frame viewer), 70, 80.
Tasks: frame index from real timestamps (Core), frame extractor via ffmpeg behind an interface (Infrastructure), viewer window with First/Previous/Next/Last,
frame number + timecode, go to frame/timecode, timeline scrubbing (fast preview while dragging, exact on release),
Normal / Alpha over checkerboard / Alpha mask, full screen, A/B compare (side by side default, difference mode, linked navigation with lock and frame offset),
PNG frame export (source folder default, source specs, locked-aspect custom resolution, A/B and composite exports), background decoding with cancellation and a small cache.
Add alpha test assets (video + PNG with alpha) to `tests/make-assets.ps1`.
Acceptance: integration tests prove frame accuracy (first, last, step back/forward on H.264, HEVC, VFR, intra codec) by comparing against frames extracted
independently with ffmpeg; go-to parsing tests (frame, timecode, invalid, out of range); compare tests (linked stepping with offset, end-of-file,
difference of a file with itself is all black); PNG export tests (size = displayed size incl. rotated asset, 16-bit for a 10-bit source,
alpha kept, aspect lock math, no overwrite on conflict, source file hash unchanged, composite sizes); alpha modes disabled without alpha; screenshots of the view modes and of A/B compare reviewed by you;
stepping and scrubbing stay responsive (measure and report).
Human checkpoint: inspect your own clips (with and without alpha) and judge speed and usability.

## M5 - Conversion
Read: spec/00, 60, 65, 70, 80, 30 (converted child rows).
Tasks: function catalog, command builders (HAP/HAP Alpha/HAP Q with chunks, ProRes profiles, MP4 Low/Standard, WAV, PNG, TIFF, image to video), naming/suffix/conflicts, job runner with progress/ETA, bottom panel, converted child rows,
queue reorder, parallel jobs (1-4), completion sound, disk-space and temp-file handling; queue built on a job-kind interface (spec/60 "Shared queue") (the panel is already called "Render Queue", spec/20).
Acceptance: integration test per target converts a real asset and verifies the result with ffprobe; cancel leaves no partial files; source files unchanged (hash check); conflict dialog logic tested.
Human checkpoint: convert real clips and judge the results (quality, HAP playback in your tools).

## M5b - Display Builder
Read: spec/00, 20, 55, 70, 80, 40 (resolution field only).
Tasks: shared pattern engine in Core (areas, shapes, images, glyph runs, band rendering, streaming PNG writer), LED display model (several displays, numbering styles,
logos, hidden side-by-side canvas), statistics, Display Builder (Pixelmap Builder page, controls as pixl Grid, decisions M5b-3/M5b-4) with live preview (zoom/pan),
PNG export (display, all displays, canvas), Windows colour dialog. The active resolution + "resolution differs" highlight in the file list is postponed (decision M5b-9, see M7).
Acceptance: pixel-exact unit tests (borders, numbering, logo placement and scale); a 16384 x 16384 export stays within a bounded memory budget (measure and report);
exported PNG verified with ffprobe (size, pixel format); screenshots of the page reviewed by you.
Human checkpoint: load the PNG on a real LED processor / media server and check the mapping.

## M5c - Screen Builder
Read: spec/00, 20, 55 (shared engine), 56, 70, 80.
Tasks: projector array model, overlap in px/%, "from projectors" and "fit to target" (best fit with residual), single/double/quad zones, per-projector patterns,
canvas PNG, per-projector crops, blend masks (linear / gamma), statistics, overlap warnings, full-screen output, named layouts.
Acceptance: unit tests for canvas/overlap math (incl. impossible fits and residuals), zone classification, crop rectangles, mask ramps (values at known pixels);
exports verified with ffprobe; screenshots reviewed by you.
Human checkpoint: project the patterns on a real multi-projector setup and judge alignment and blend masks.

## M5d - Timecoder
Read: spec/00, 20 (sidebar, queue panel), 58, 60 (shared queue, output rules), 70, 80.
Tasks: Core LTC encoder (frame -> 80 bits -> shaped biphase samples, DF counting, polarity bit, exact rational timing) + test decoder; timecode parsing/validation
and duration <-> end conversions; streaming WAV/RF64 writer with bext; Timecode job kind in the shared queue; Timecoder sidebar page (Ctrl+4) with Advanced expander,
output folder picker, proposed file name; queue panel shown on Files and Timecoder with shared show/hide and height; Timecoder settings section.
Acceptance: Core round-trip and DF/wrap/drift tests pass; integration files verified with ffprobe and decoded back; cancel leaves no partial file;
screenshots of the page at the three sizes reviewed by you; published exe passes --selftest (includes a short LTC generation).
Human checkpoint: load generated files in your DAW / editor / LTC reader and check rate, start position (bext) and lock.

## M5d2 - Timecode reader
Read: spec/00, 20 (sidebar), 40 (FfmpegInput, probing), 58 (Read tab), 70, 80.
Tasks: spec; Core streaming LTC decoder (forward and backward, rate from bit cells, drift), segments and the back count to sample 0;
ffmpeg audio extraction (stream, Left / Right / L+R mix) streamed in chunks with cancel, declared timecode from ffprobe; Generate / Read tabs
on the Timecoder page with the result, segments and Copy report; Guide; --selftest reads a generated file through ffmpeg.
Acceptance: Core tests on encoder signals (all rates, noise, levels, backward, jumps, gaps, start after silence); integration on a WAV and a
MOV with LTC; screenshots of the Read tab at the three sizes reviewed by you; published exe passes --selftest.
Human checkpoint: read your own recordings (camera or recorder audio with LTC) and compare with your LTC reader / DAW.

## M5e - Slideshow Builder
Read: spec/00, 20 (sidebar, queue panel), 57, 60 (shared queue, catalog, output rules), 70, 80, 40 (probing fields only).
Tasks: Core timeline math and shared segment/transition filter-graph builder (used again by the Cutter), Slideshow job kind in the shared queue, sidebar page (Ctrl+5, after Pixelmap Builder as in spec/20) with the item table,
per-item overrides and output settings (transparent background, alpha codecs, M5e-3), MP4 (H.265) in the catalog for Conversion and Slideshow (M5e-2), "Add to Slideshow" from the Files page, test assets with mixed sizes, rates and audio layouts, measurement of long lists (50 items; decide one graph or per-item render with numbers).
Acceptance: as in spec/57; published exe passes --selftest (includes a short slideshow export).
Human checkpoint: export real material and check it in your tools (fades, sync, canvas fill modes).

## M5f - Cutter
Read: spec/00, 20 (sidebar, queue panel), 59, 57 (shared builder), 50 (Frame viewer, mpv), 60 (shared queue, catalog, output rules), 70, 80.
Needs M4b (frame access) and M5e (shared builder).
Tasks: Core parts math and validation, timeline with frames (M4b engine) and audio waveform, marks In/Out, parts table, joins, Exact re-encoding (Fast stream copy built and removed at the checkpoint, M5f-10), Cut job kind in the shared queue, sidebar page (Ctrl+6) after Slideshow Builder,
"Send to Cutter" from the Files page, converted child rows tagged "Cut".
Acceptance: as in spec/59; published exe passes --selftest.
Human checkpoint: cut real clips and judge cut points, transitions and sync.

## M6 - Settings transfer, diagnostics, release
Read: spec/00, 10, 70, 80.
Tasks: File > Export/Import settings (exe folder), path validation on import, licenses/About, final stability pass with the `reviewer` subagent against spec/70, release build.
Steps (decisions M6-1 .. M6-4): 1 Core settings transfer (export content, import groups and elements, validation, missing paths); 2 Infrastructure
(exe folder, atomic write, read, apply with undo); 3 Export / selective Import dialogs, Guide, spec; 4 licenses + version 1.0.0; 5 remove the
"Not analysed" code; 6 reviewer stability pass against spec/70; 7 release build + spec/80 checklist; 8 review of the whole Guide and UI details
with the user; 9 minigame (spec/90; game removed and framework hidden, decision M6-12); 10 GitHub publishing (scripts/publish-source.ps1, source + Release v1.0.0, decision M6-13, confirmation before every push).
Acceptance: full verify.ps1 passes; published exe tested with the manual checklist in spec/80; hashes written to `dist/SHA256.txt`.
Human checkpoint: test on a clean Windows 10 and Windows 11 machine with Defender on.

The "Not analysed" switch left the UI on 2026-11-06 (user); its code was removed in M6 step 5 (decision M6-4).

## M7 - Later (only if asked)
Shutter Encoder-like extras (spec/65), Display Builder compatibility check in the file list (spec/55, postponed in M5b, decision M5b-9).
