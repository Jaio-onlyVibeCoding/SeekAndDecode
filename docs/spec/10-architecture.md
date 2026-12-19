# 10 - Architecture, packaging, stack

## Tech stack (confirm in plan mode before coding)
- Proposed: C# / .NET 10 (LTS, supported until November 2028) + Avalonia UI (Fluent dark theme), Windows x64 self-contained single-file publish.
  Do NOT use .NET 8 or 9: both reach end of support on November 10, 2026.
- Alternative to evaluate: WPF (.NET 10). Justify the final choice.
- Media analysis: `ffprobe` JSON output. Conversion: `ffmpeg` as external process (never linked).
- Keep ffmpeg license notices accessible from Help > About / Licenses.

## Solution layout (testability is the main stability tool)
- `src/SeekAndDecode.Core`: pure logic, NO UI and NO I/O: ffprobe JSON parsing, media model, highlight-rule matching, naming/suffix/conflict logic,
  conversion function catalog and ffmpeg command builders, queue scheduler and reorder rules, settings model + migrations.
- `src/SeekAndDecode.Infrastructure`: everything that touches the outside world: process runner (ffmpeg/ffprobe), file system, settings storage,
  logging, shell launching (Explorer/MediaInfo/players), sound playback, ffmpeg extraction, power management.
- `src/SeekAndDecode.App`: Avalonia UI (MVVM). No business logic in views or code-behind.
- `tests/SeekAndDecode.Core.Tests`, `tests/SeekAndDecode.Integration.Tests` (real ffmpeg on generated assets), `tests/SeekAndDecode.UI.Tests` (Avalonia headless).
- Every outside-world dependency sits behind an interface (IProcessRunner, IFileSystem, IClock, ISoundPlayer, IShellLauncher, IPowerManager)
  so tests can use fakes. Use dependency injection (Microsoft.Extensions.DependencyInjection).
- Build rules: nullable enabled, warnings as errors, analyzers on, `.editorconfig` committed, SDK pinned in `global.json`.
- Prefer small files and small classes; one responsibility each.

## Single-file packaging
- Final deliverable: one `.exe` (self-contained, single-file, no .NET install needed).
- ffmpeg and ffprobe are embedded in the exe as resources and extracted on first run to a private cache folder
  (`%LOCALAPPDATA%\SeekAndDecode\bin\<version>-<build>-<hash>\`), re-extracted if missing or if the version differs.
  Implementation: the whole tool package (ffmpeg, ffprobe, DLLs, LICENSE, and mpv, the default player) is one zip in a separate assembly (SeekAndDecode.Payload),
  loaded only when an extraction is needed (the app is published ReadyToRun, user 2026-11-06: less to compile at start); a small manifest (version, size and SHA-256 per file) is embedded in the app assembly.
  Every start checks the marker file and the file sizes; the full SHA-256 check runs at extraction. Old package folders are removed
  only if they can be renamed (i.e. no running instance uses them).
- Settings are saved automatically by the app (never edited manually) in `%LOCALAPPDATA%\SeekAndDecode\settings.json`,
  with a `version` field and safe defaults if the file is missing or corrupted.
  Settings > "Reset to defaults" must exist.
- Transfer between PCs: menu File > "Export settings..." writes `SeekAndDecode-settings.json` into the SAME folder as the exe
  (the file dialog opens there by default); File > "Import settings..." loads such a file (dialog opens in the exe folder by default).
  This file is only for transfer: the user never edits it by hand.
  On import, validate machine-specific data (MediaInfo path, player paths): keep the values but flag missing executables
  and ask the user to fix them. Reject files with an unknown/newer `version` with a clear message.
  Details (decisions M6-1 .. M6-5; Core `Settings/Transfer`, Infrastructure `SettingsTransferFile`, `SettingsPathChecker`):
  - The file has the format of settings.json without the places and sizes of windows and panels (Render Queue panel height and open state,
    Log panel, collapsed Settings sections); network passwords are never in it (Credential Manager). Written as `name.part`, then renamed.
  - Import is selective: a dialog over the window lists groups (Appearance, Files list, Highlight rules, Filename alerts, Import network
    and watch folders, Players and MediaInfo, Render Queue, Versioning, Notifications, Storage, Pixelmap Builder, Slideshow Builder,
    Cutter, Timecoder). A group check box checks everything under it (half checked for some); its arrow shows the items (Expand all / Collapse all, as on the Settings page, opens or closes every group): one per setting,
    and one per list element (highlight rule, accepted group, rule of every group, saved filter, saved path, server, watched folder,
    player by extension, projector preset, slideshow preset). At opening everything is checked except "Allow overwriting files", which a
    group or Check all never checks. Items equal to this PC are grey with "same as now"; elements this PC lacks say "new".
  - A checked value replaces the current one; a checked element is added at the end, or replaces in place the element with the same
    name (rules: same column, comparison and values; watched folders: same path, keeping their WF number here). Unchecked settings stay.
  - Import asks Yes / No first. Then every page shows the new values at once (watched folders start or stop, the Render Queue panel
    reloads; a watched folder already here keeps its row and log and only changes its options), and a summary lists the imported programs, sound files and folders missing here ("program not found", "folder not found",
    or "not reachable now" when a path does not answer in 3 s; the root of each network share is asked once first, and when it does not answer every path under it is "not reachable now"); the values are kept. "Open Settings" goes there.
  - "Undo import" (summary, and File > Undo settings import until the app closes) puts back the settings of just before the import.
  - While the dialog is open the window shortcuts and the menu do nothing; Esc cancels or closes it. An unexpected failure ends in a message, never in a dialog that cannot close. A session with read-only settings refuses the import.
- No registry writes. No other files created next to the exe.
- External players are NOT embedded: their paths are set in Settings. MediaInfo is embedded with the tools and used when no other is set or installed (spec/50). The package may have subfolders; its manifest refuses any path that leaves them.
