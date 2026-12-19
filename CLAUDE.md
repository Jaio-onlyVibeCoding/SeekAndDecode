# Seek and Decode

Portable single-file Windows 10/11 x64 desktop tool: import video/image/audio (files and folder trees), show technical info, highlight chosen values,
open files in external tools, convert with ffmpeg. C# / .NET 10 + Avalonia. UI language: English. Everything is driven through Claude Code: the user does not edit files by hand.

## How to work here
1. Start of every session: read `docs/PROGRESS.md`, then the current milestone in `docs/milestones.md`, then ONLY the `docs/spec/` files that milestone lists.
2. Plan mode first for each milestone. After the plan is approved, work task by task: implement, run `scripts/verify.ps1`, fix, commit.
3. Never say "done" without showing the command output (tests, build, published-exe smoke test) or a screenshot you have actually looked at.
4. Decisions: relevant open items in `docs/DECISIONS.md` -> ask the user ONE batched question with your recommendation, then record the answer.
   Small and reversible and unspecified -> pick the simplest option consistent with the spec, log it as "auto-decided" in DECISIONS.md, continue.
   Visible to the user, hard to undo, or touching the spec -> ask.
5. End of a milestone: full verification, update `docs/PROGRESS.md`, commit, then give the user a short review: what works, how to try it, what you could not verify,
   what you need from them (human checkpoint). Then tell them to `/clear` before the next milestone.
6. Keep context small: do not read the whole spec, do not paste large logs (summarise, keep the relevant lines), use the `reviewer` subagent for broad reviews.
7. If the spec and the code disagree, or the spec is unclear, stop and ask. Keep the spec up to date when behaviour changes.
8. Every end of a turn plays a sound on the user's PC, so end a turn only when the user has to do something. Never end a turn to give an update or to wait for a build, a test or a subagent: stay in the turn (long commands in the foreground, progress lines between tool calls) until the work is done.
9. If a permission is needed, ask for it during the work, at that moment, and go on after the answer: do not stop and report instead.

## Rules that always apply
- Never modify the content of, overwrite or delete the user's source media files, except: renaming and moving them only through the Rename and Move features
  (spec/35: preview, explicit confirmation, Rename in the same folder, undo), and replacing an existing file only when the user turned on the
  "Allow overwriting files" setting (decision R2-1; never the source of a running conversion). Never block the UI thread. Never let an exception escape to a crash.
- Anything that can take noticeable time shows an animated indicator and what is running, so the app never looks frozen (spec/20 "Busy feedback").
- Windows 10/11 x64 only. .NET 10 only (8 and 9 are out of support). No new dependency without explaining why.
- Core logic has no UI and no I/O (see docs/spec/10). Everything external goes behind an interface so tests can fake it.
- Tests are written with the code. Never delete or weaken a test to make it pass.
- Keep the in-app Guide (`GuideContent` in Core) up to date with every change the user can see (features, buttons, shortcuts, names).
  Normally in the same commit; when the feature is still changing, update it once at the end of that step, before the milestone review.
- Test the PUBLISHED single-file exe, not only debug builds.
- Do not implement the minigame or Shutter Encoder-like extras unless asked; keep the design ready for them (docs/spec/65 and 90).
- Code, comments, commit messages and docs in English. Commit after every working step.
- Talk to the user in Italian (chat replies, questions, reviews). Everything written to the repo stays in English.

## Commands
All scripts run on Windows PowerShell 5.1: `powershell -NoProfile -ExecutionPolicy Bypass -File <script>`. Exit code non-zero = failure.
- Verify (definition of done): `scripts/verify.ps1` = restore, build (warnings as errors), unit, integration, headless UI tests.
  `scripts/verify.ps1 -Quick` = restore, build, unit tests (also run automatically by the Stop hook when sources changed).
- Build exe: `scripts/build.ps1` -> `dist/SeekAndDecode.exe` (single file) + `--selftest` on the PUBLISHED exe + `dist/SHA256.txt`.
- Build FFmpeg + mpv from source and add the official MediaInfo: `scripts/build-tools.ps1` (MSYS2 in `C:\msys64`, FFmpeg with `scripts/patches/`) -> package in `tools/downloads/` and its SHA-256 in `scripts/ffmpeg.lock.json`.
- Install them: `scripts/fetch-ffmpeg.ps1` (SHA-256 checked, hap self-check) -> `tools/ffmpeg/` (git-ignored).
- Clean-machine test: `scripts/sandbox.ps1` -> Windows Sandbox with the published exe and test media in the writable `sandbox/shared` (git-ignored).
- Publish the source: `scripts/publish-source.ps1 -Message <text>` -> one commit with the files of HEAD on the local branch `public` (history stays private; stops on a word of the git-ignored `.private-words.txt`); `-Push -RemoteUrl https://github.com/Jaio-onlyVibeCoding/SeekAndDecode` sends it to `main`. Ask the user before every push (decision M6-13).
- Test assets: `tests/make-assets.ps1` -> `tests/assets/` (git-ignored, `-Force` to regenerate).
- Solution: `SeekAndDecode.slnx`. Packages are versioned centrally in `Directory.Packages.props`.
- Stop hook: `scripts/hooks/stop-verify.ps1` (configured in `.claude/settings.json`); blocks finishing with exit 2 if `verify.ps1 -Quick` fails.

## Map
`docs/milestones.md` plan and acceptance - `docs/spec/` specification split by topic - `docs/DECISIONS.md` decisions - `docs/PROGRESS.md` state (keep it short, move closed work to `docs/PROGRESS-archive.md`, which is read only when needed)
Slash commands: `/next`, `/verify`, `/handoff`, `/review`, `/bugs`.
Bug reports the user writes in the app (Bug Report page): `%LOCALAPPDATA%\SeekAndDecode\bug-reports\*.md`. When the user mentions a bug,
read the newest report there first (`/bugs`).
