# 00 - Overview and hard requirements

Seek and Decode: portable single-file Windows 10/11 (x64) tool to import video, image and audio files (files and folder trees),
show technical info, highlight chosen values, open files in external tools and convert them with ffmpeg.
The Pixelmap Builder page builds test patterns / pixel maps with two tools (sidebar sub-items): Display Builder for LED walls (spec/55) and Screen Builder for multi-projector
setups with edge-blend overlaps (spec/56).

## Hard requirements
- Platform: Windows 10/11 x64 ONLY. No macOS/Linux code or abstractions needed.
- Portable: no installer. The user manages ONE file only: the executable.
- UI language: English only. Code, comments, commit messages and docs in English.
- ALL configuration is done from the in-app Settings UI. The user never edits a config file by hand.
- Must stay responsive with thousands of files: scan/probe in background, never block the UI thread.
- The file list is NOT persisted between sessions (may be added in the future: keep the data model serializable).

## Who does what
- The user does NOT edit files or run commands by hand: everything goes through Claude Code. Ask the user only for decisions,
  real sample files, and manual checks that you cannot do yourself (see "Human checkpoints" in docs/milestones.md).
- Claude Code writes, builds, tests, commits and reports. The user approves plans and milestone results.

## Glossary
- Row: one file in the list. Child row: a converted file shown under its source. Folder node: a subfolder in the hierarchy.
- Job: one conversion description (inputs + function + options + output rules). Queue: ordered jobs.
- Function: a conversion target in the catalog (e.g. "HAP Q", "MP4", "WAV").

## Out of scope for now
- macOS/Linux, NotchLC conversion, list persistence, metadata editing, in-app playback, auto-update.
  (Playback happens in a separate player window: bundled mpv by default, or an external player; see spec/50.
  The in-app Frame viewer is a still-frame inspector, not playback. One exception: the Cutter plays the sound while an arrow key
  is held, to find a cut point by ear; decision M5f-9, spec/59.)
