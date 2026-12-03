# Knowledge requests

Only the Librarian edits `knowledge/`. To change it, add one file to `inbox/`:

`inbox/<YYYY-MM-DD>-<slug>.md`

```markdown
---
target: knowledge/games/hitman-woa.md   # file to change or create
kind: add | correct | remove
from: <skill or thread that found it>
evidence: <link, file path on Dylan's PC, command output, or test result>
---

What should change, in a few sentences. Quote the wrong line if correcting.
```

The Librarian merges, rejects or edits each request, then moves it to `done/` with a one-line outcome appended.
