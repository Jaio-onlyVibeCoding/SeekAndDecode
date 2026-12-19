# How to start (the only manual steps)

1. Create the project folder (e.g. `C:\Dev\SeekAndDecode`) and copy everything from this starter folder into it (including the hidden `.claude` folder).
2. Open a terminal in that folder and run `claude --permission-mode plan`.
3. Paste the prompt below. From then on Claude Code drives everything and asks you only for decisions and manual checks.

## First prompt (paste as is)
Read CLAUDE.md, docs/PROGRESS.md and docs/milestones.md (milestone M0 only), then the spec files M0 lists.
We work in plan mode first. Do not write code yet.
1. Check that .NET 10 SDK, git, PowerShell and ffmpeg are available on this machine and tell me what is missing and how to get it.
2. Ask me, in ONE batched question with your recommendation for each, the open decisions in docs/DECISIONS.md.
3. Then propose the detailed plan for M0, including how you will validate the `.claude/settings.json` permissions and the Stop hook against the current Claude Code documentation.
Keep it short; I will approve the plan before you change anything.

## Between milestones
After each milestone Claude Code gives you a short review and a checklist of what only you can check. Reply with the results, then run `/clear` and `/next`.
