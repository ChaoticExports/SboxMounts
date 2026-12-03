# Reviewer checklist

## Rules (blockers)
- [ ] No game content: no extracted textures/models/audio, no game binaries, no large dumps. `.gitignore` respected.
- [ ] No git worktree use anywhere (scripts, skills, docs, agent configs with `isolation: worktree`).
- [ ] `knowledge/` changed only in a Librarian PR. Other PRs put requests in `knowledge-requests/inbox/`.
- [ ] Nothing uploads, publishes, or redistributes mounted content (no sbox.game publish steps for mounts with game data).
- [ ] No secrets, tokens, or personal paths beyond Dylan's known Steam/s&box paths.

## Mount code
- [ ] csproj carries `<AssemblyMetadata Include="Ident" ...>` and a unique `MountFolderName` (no leftover `Template` names).
- [ ] Game located via Steam app id (`IsAppInstalled`/`GetFileSystem`), not hard-coded paths.
- [ ] Reads in place: no bulk extraction to disk; archives read with `OpenRead` + seek, never `ReadAllBytes`; file handles closed in `Shutdown`.
- [ ] Mount DLL has no runtime NuGet dependencies; vendored source has a compatible license recorded in `knowledge/tools.md` (via request).
- [ ] Bounds checks on every offset/size read from game files; corrupt data logs and skips instead of crashing s&box.
- [ ] Coordinate system and units converted (Z-up, inches).
- [ ] Heavy work in `LoadAsync`, not in `Mount` (startup stays fast).
- [ ] Builds against the installed s&box DLLs.

## Skills and docs
- [ ] Skill frontmatter has `name` and a one-sentence `description` that says when to use it.
- [ ] Steps are concrete and testable; each has an exit check.
- [ ] Facts that belong in `knowledge/` aren't duplicated in skills (link instead).

## General
- [ ] PR does one thing; title and description match the diff.
- [ ] Retro filed if this PR ends a mount attempt.
