# 65 - Extensibility (design now, implement later)

### Extensibility: prepare for Shutter Encoder-like features (design now, DO NOT implement the extras yet)
Goal: the conversion tool must be able to grow towards the feature set of Shutter Encoder (ffmpeg-based, many functions, many options, presets)
without rewriting the core. Only the conversions listed above are implemented now. Architecture rules:
1. Data-driven catalog of "Functions" (one entry per target format/operation). Each entry declares: id, label, category
   (e.g. Without conversion / Audio / Image / Editing codecs / Output codecs / Broadcast codecs), accepted input types, output extension/container,
   the ffmpeg argument builder, and which option groups it supports. Adding a new format = adding one entry + tests, no UI rewrite.
2. Pluggable "option groups" (each contributes ffmpeg arguments and renders its own controls). The Render Queue panel builds its options UI
   dynamically from the selected function's supported groups. Implement now only: HAP options (chunks), MP4 quality, output/naming, parallel jobs.
   Reserved for later (do not build now): trim IN/OUT points, resolution/scale/crop/pad, frame-rate change, audio options
   (codec, sample rate, channels, normalization), image adjustments, rotation, deinterlace, LUT, watermark/overlay, timecode burn-in, subtitles,
   speed change, advanced "force" options (profile, preset, tune, quality, speed), 2-pass, fast start, hardware acceleration, metadata preservation.
3. A job is an immutable description: list of input files (1..N), function id, option values, output rules. Support N inputs -> 1 output from the start
   (needed later for merge/concat) even if only 1 input -> 1 output is used now.
4. The ffmpeg command line is built by a pure, side-effect-free function from the job description and covered by unit tests
   (compare against expected argument arrays). Provide an internal "preview command" capability (not necessarily exposed in the UI yet).
5. Presets: option values must be serializable (versioned) so named presets can be saved/loaded later and travel with the exported settings file.
6. Output naming goes through a small token-based template engine (now: `{name}` + optional suffix; later: prefix, incrementing index, replace text, timecode).
   Output rules model must also allow "preserve source folder hierarchy" later.
7. Hardware capability detection (NVENC / QSV / AMF) must be a replaceable component; for now it returns "none" and everything runs on CPU.
8. Progress parsing is generic (works with any ffmpeg command that uses `-progress`), job runner is independent of the function being run.
9. Settings schema is versioned with migration support, because new option groups and presets will add fields.
10. Plan-mode decision to take: which ffmpeg build to embed ("essentials" vs "full" GPL build with more encoders). Report the size and license
    implications (ffmpeg stays a separate process; ship license text and source/offer notice).
