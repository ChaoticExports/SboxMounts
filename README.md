# SboxMounts

Private tooling for mounting Steam games that Dylan owns into **s&box** (mostly the Sandbox gamemode), so their maps, models, materials, sounds and (where possible) NPCs and animations can be spawned and mixed together for play and, later, recorded crossover videos.

Everything here is **local only**. A mount reads the game's own Steam install in place at runtime and converts assets in memory. No game files are copied into this repo, extracted to disk, or redistributed.

## How a mount works (one paragraph)

s&box loads mount DLLs from `<sbox>\mounts\<Name>\` (each must carry an `Ident` assembly metadata attribute). Each one subclasses `Sandbox.Mounting.BaseGameMount`: `Initialize` asks Steam whether the app is installed, `Mount` gets a **read-only view of the install folder** and registers resource paths (`mount://<ident>/...`), and a `ResourceLoader` per asset decodes the original file into a `Model`, `Texture`, `SoundEvent`, `Scene`, etc. only when something asks for it. Details: [knowledge/sbox-mount-api.md](knowledge/sbox-mount-api.md).

## Layout

| Path | What | Who edits |
|---|---|---|
| `knowledge/` | Single source of truth: mount API, per-game format notes, tools, legal notes, feasibility tiers | **Librarian only** |
| `knowledge-requests/inbox/` | Change requests for `knowledge/` from any agent | Anyone (one file per request) |
| `.claude/skills/` | Claude skills: `mount-new-game`, per-engine sub-skills, `librarian`, `reviewer`, `retro` | Any agent, via reviewed PR |
| `mounts/<Game>/` | One C# mount project per game or engine family | Mount authors |
| `templates/mount-template/` | Starting point for a new mount project | Any agent |
| `retros/` | One retro per mount attempt; feeds skill and knowledge updates | Retro step |

## Start here

- New game: run the `mount-new-game` skill.
- Current plan and feasibility tiers: [knowledge/feasibility.md](knowledge/feasibility.md).
- Working rules for Claude: [CLAUDE.md](CLAUDE.md).
