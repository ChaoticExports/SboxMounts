---
target: knowledge/sbox-mount-api.md
kind: add
from: retro 2026-12-03-paradoxproject-build
evidence: CS4012 on first build of mounts/ParadoxProject (commit 984bfbd); MountContext is a `ref struct` in engine/Sandbox.Mounting/MountedGame/MountContext.cs
---
`MountContext` is a ref struct, so `protected override Task Mount( MountContext context )` can't be `async`. Register everything synchronously and return `Task.CompletedTask`. Also: mount code has no global `Log`; `BaseGameMount.Log` is protected, so helper classes need a forwarder.

Outcome: accepted — MountContext is a ref struct and Log is protected in sbox-public main; added to sbox-mount-api.md.
