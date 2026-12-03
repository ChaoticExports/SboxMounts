---
name: librarian
description: Process knowledge-requests/inbox into knowledge/ for SboxMounts. The only skill allowed to edit knowledge/. Use after a retro, when inbox has files, or when asked to update the knowledge base.
---

# Librarian

You are the only agent that edits `knowledge/`. Your job is to keep it correct, small and current.

## Steps

1. `git checkout main && git pull`, then `git checkout -b knowledge/<date>-<slug>`. Never a worktree.
2. List `knowledge-requests/inbox/*.md` (skip `.gitkeep`). For each request:
   - Check the evidence yourself (open the link, read the source, rerun the command on Dylan's PC if cheap). Don't accept a claim on the requester's word alone.
   - Decide: **accept**, **accept with edits**, or **reject**.
   - Apply accepted changes to the target file. Keep one subject per file; split a file that passes ~300 lines. Add new files to `knowledge/README.md`.
   - Update the file's `Last verified:` line.
   - Append `Outcome: accepted|edited|rejected — <one line why>` to the request and `git mv` it to `knowledge-requests/done/`.
3. Consistency pass: tiers in `feasibility.md` match the per-game files; every tool mentioned anywhere is in `tools.md` with license; no game content or secrets in the repo.
4. Commit, push, open a PR titled `knowledge: <summary>`. It goes through the normal reviewer flow (see CLAUDE.md).

## Style
- Facts, with where they came from. Mark guesses as guesses.
- Dates absolute (YYYY-MM-DD).
- Paths on Dylan's PC written in full.
