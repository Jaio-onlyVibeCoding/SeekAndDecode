# Seek and Decode

Portable single-file tool for Windows 10/11 x64: import video, image and audio files (also whole folder trees, also from network shares, also watched folders), see their technical values in a list, highlight the values you choose, rename, copy and move files safely, open them in a player or in MediaInfo, inspect and compare single frames, convert them (HAP, ProRes, MP4, WAV, PNG, TIFF), build LED display pixel maps and slideshows, cut and join parts of a file, and write or read LTC timecode audio.

## Try it
Download `SeekAndDecode.exe` from the [Releases](https://github.com/Jaio-onlyVibeCoding/SeekAndDecode/releases) page and start it. Nothing to install. The exe is not signed, so Windows may show "Windows protected your PC": check the file first with `certutil -hashfile SeekAndDecode.exe SHA256` against `SHA256.txt` of the release, then choose More info > Run anyway.

The app sends nothing over the internet. It never changes your media files: only Rename and Move rename or move them, after a preview and your confirmation, and both can be undone. It keeps its settings, logs and tools in `%LOCALAPPDATA%\SeekAndDecode`; to remove it, delete the exe and that folder. Press F1 in the app for the Guide.

## Version
SemVer. `1.0.0` is the first public release. The one source is `<Version>` in `src/SeekAndDecode.App/SeekAndDecode.App.csproj`; it is shown in Help > About and in the exe properties.

## Build from source
Windows, .NET 10 SDK, Windows PowerShell 5.1. Every script runs as `powershell -NoProfile -ExecutionPolicy Bypass -File <script>`. C# / .NET 10 + Avalonia.

1. `scripts/build-tools.ps1` builds FFmpeg and mpv from source and adds the official MediaInfo (needs MSYS2 in `C:\msys64`). The result is a package in `tools/downloads/` with its SHA-256 in `scripts/ffmpeg.lock.json`: a new build gives a new SHA-256, so the file must be updated.
2. `scripts/fetch-ffmpeg.ps1` installs the package in `tools/ffmpeg/`.
3. `tests/make-assets.ps1` generates the test media.
4. `scripts/verify.ps1` builds and runs every test.
5. `scripts/build.ps1` publishes `dist/SeekAndDecode.exe` and tests the published file.
6. `scripts/package.ps1` makes a zip for testers in `artifacts/package/`; `scripts/sandbox.ps1` opens Windows Sandbox with the published exe for a clean-machine test.

The app icon is drawn by `scripts/make-icon.ps1`; `scripts/make-third-party-notices.ps1` writes `THIRD-PARTY-NOTICES.txt` after a package change.
The specification is in `docs/spec/`, the plan in `docs/milestones.md`, the decisions in `docs/DECISIONS.md`.

## License
Copyright (C) 2026 Jacopo Tavianucci. GNU General Public License, version 3: see `LICENSE`. It comes with no warranty.

The exe includes FFmpeg and mpv (GPL, run as separate programs, FFmpeg with one change), MediaInfo (BSD) and the .NET libraries listed in `THIRD-PARTY-NOTICES.txt`. Exact versions and where to find their source: `docs/THIRD-PARTY-SOURCES.md`; the FFmpeg and mpv source archives used for a release are attached to that release.

The app was built with Claude Code, Anthropic's AI coding assistant, under the direction of the author.
