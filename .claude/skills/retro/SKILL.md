---
name: retro
description: Run after every mount attempt in SboxMounts (success, partial, or failure) to record what happened and feed improvements into skills and knowledge.
---

# Retro

1. Create `retros/<YYYY-MM-DD>-<game>-<step>.md`:
   ```markdown
   # Retro: <game> — <step attempted>
   Date: / Model: / Outcome: success | partial | failed
   ## What we tried
   ## What worked
   ## What broke (with error text)
   ## Time sinks
   ## Facts learned (→ knowledge requests)
   ## Skill changes (→ which SKILL.md, what change)
   ## Next step
   ```
2. For each fact learned, write a request in `knowledge-requests/inbox/` (don't edit `knowledge/` yourself).
3. For each skill change, edit the SKILL.md directly in the same branch. Typical edits: add a missed pre-check, add a pitfall with its fix, tighten an exit check, update time estimates.
4. If a step failed twice for the same reason, add it to the relevant engine sub-skill's **Pitfalls** section.
5. Commit on a `retro/<game>-<date>` branch, PR, normal review. Then trigger the Librarian if the inbox isn't empty.
6. If anything needs Dylan (a taste call, a blocked step), add it to the project's status artifact page; don't message him about the PR.
