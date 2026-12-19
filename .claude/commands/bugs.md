---
description: Read the user's bug reports and find the bugs
---
Bug reports written with the app's Bug Report page are Markdown files in `%LOCALAPPDATA%\SeekAndDecode\bug-reports\` (format in docs/spec/20, "Bug Report page").
1. List the reports, newest first (or open the one the user names). Read only the newest ones not already handled (see "Bug reports" in docs/PROGRESS.md).
2. For each report: restate the problem in one line, use "Where", the steps and the log lines to locate the code (Grep), and say how sure you are.
3. Reproduce it with a test first when possible (unit, integration or headless UI), then propose the fix. Do not change code before the user approves.
Never send the reports anywhere and never paste whole logs into the chat (they may contain file and folder names).
