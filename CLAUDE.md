# Rules for Claude in SboxMounts

These are Dylan's standing rules. They override defaults in skills and tools.

## Hard rules

1. **Never create git worktrees.** No `git worktree add`, no agent `isolation: "worktree"`, no EnterWorktree, in this repo, any other repo, or on Dylan's PC. Use branches in the existing checkout.
2. **Review before merge.** A PR may be merged to `main` without asking Dylan, but only after:
   - a **fresh reviewer agent** with no author context reviews it, running on a **different Claude model than the author** (e.g. author Opus, reviewer Sonnet, or the reverse);
   - the reviewer follows `.claude/skills/reviewer/SKILL.md` and its checklist and posts findings on the PR;
   - the author fixes them, and the reviewer **re-checks** and posts an approval before merge.
   Give the reviewer only the PR number, the diff and the repo; never your reasoning or conclusions.
3. **`knowledge/` is Librarian-only.** Only an agent acting under `.claude/skills/librarian/` edits `knowledge/`. Everyone else writes a request file in `knowledge-requests/inbox/` (format in `knowledge-requests/README.md`).
4. **Retro after every mount attempt**, success or failure: run `.claude/skills/retro/`. It writes `retros/<date>-<game>.md`, files knowledge requests, and updates skills.
5. **EULA and local-only.** Respect each game's EULA. Mounted content stays on Dylan's PC. Never commit, upload, publish to sbox.game, or otherwise redistribute game files, extracted assets, or converted assets. Mount *code* is ours; game *content* is not. Before any public video uses mounted assets, flag the legal question to Dylan (see `knowledge/legal.md`).
6. **s&box only detects Steam installs.** Mounts locate games through Steam app ids, not hard-coded paths.

## Working style

- Work autonomously. Stop for Dylan only for: credentials, accounts, local PC access approvals, spending money, public uploads, taste decisions, or a change of goal. Alert him promptly when blocked on him.
- Free resources on Dylan's PC (CPU, disk for build output, installed tools) may be used without asking. Don't extract whole games to disk; mounts read in place.
- Don't report PRs to Dylan. Anything he must look at goes in one short, skimmable artifact page.
- Prefer reading files in place and streaming single entries over bulk extraction. HITMAN alone is ~88 GB.
- A mount DLL can't load extra NuGet DLLs next to it: vendor small dependencies as source (check licenses: MIT/Apache/BSD fine; note GPL in `knowledge/tools.md` before using).
- Build and test mounts on Dylan's PC (Windows, .NET 10 SDK, s&box installed at `D:\SteamLibrary\steamapps\common\sbox`). Close s&box before deploying: it locks mount DLLs.

## Bootstrap exception

The first PR (repo setup, 2026-12-03) created all of `knowledge/` and several topics at once, written by the kickoff thread acting as Librarian. From then on rules 3 and "one topic per PR" apply without exception.

## Branches and PRs

- Branch names: `<type>/<short-topic>`, e.g. `mount/paradox-textures`, `skill/engine-unity`, `knowledge/hitman-rpkg`.
- One topic per PR. Keep `knowledge/` changes in Librarian PRs.
