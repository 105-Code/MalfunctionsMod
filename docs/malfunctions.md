# Malfunctions — patch targets and behavior

Per-malfunction reference: where to patch, what state to flip, what message to show. All paths are relative to `/home/daniel/hdd/Documents/sfs-multiplayer/GameSourceCode/`. Line numbers are accurate as of the version that source was decompiled from — re-verify after game updates.

## Launch detection

A malfunction may only fire on a `Rocket` that:

1. `rocket.isPlayer.Value == true` (`SFS/World/Rocket.cs` — inherited from `SFS/World/Player.cs:96`)
2. Has actually lifted off (not idling on the pad).

**Liftoff signal options** (pick one or combine):

- **Velocity threshold.** `rocket.location.Value.velocity.magnitude > ~2 m/s` (`SFS/World/Rocket.cs:511`, `WorldLocation`).
- **Altitude threshold.** `rocket.location.Value.Height` above some small offset.
- **First throttle event.** Subscribe to `rocket.throttle.throttleOn.OnChange` and latch a per-rocket `hasLaunched` flag.

**Hooks for sampling:**

- `TimeEvent.main.on_100Ms` (`SFS/TimeEvent.cs:94`) — 10 Hz, good for the velocity probe.
- `RocketManager.OnRocketsChange` / spawn event (`SFS/World/RocketManager.cs`) to attach state on rocket creation.
- `SceneHelper.OnWorldSceneLoaded` to bootstrap; `OnWorldSceneUnloaded` to tear down.

Once `hasLaunched` is latched, the malfunction-roll loop becomes eligible for that rocket.

---

## 1. Gimbal broken

**Goal:** lock gimbal at a fixed angle, or zero-out gimbal response, on a randomly chosen engine.

**Patch target:** `SFS/Parts/Modules/EngineModule.cs:281–287` — `RecalculateGimbal()`

**Relevant fields on `EngineModule`:**

| Field | Type | Note |
|---|---|---|
| `gimbal` | `MoveModule` | line 106 — animation driver |
| `gimbalOn` | `Bool_Reference` | line 104 — toggle gimbal active |
| `gimbal.targetTime` | `Float_Reference` (`MoveModule.cs:94`) | 0..1 animation parameter (0 = full one side, 1 = the other) |

**Patch strategy (Harmony postfix on `RecalculateGimbal`):**

- Read a "stuck" state stored externally (e.g. `MalfunctionRegistry`) keyed by `EngineModule` instance.
- If stuck → overwrite `__instance.gimbal.targetTime.Value` with the latched stuck angle (or `0.5f` for centered) regardless of input.
- Alternative simpler form: set `gimbalOn.Value = false` once at trigger time and let the game's own logic skip recompute.

**Notification:** `MsgDrawer.main.Log("Gimbal stuck!")` immediately at trigger time.

---

## 2. Engine ignition fail

**Goal:** when the player tries to ignite a flagged engine, nothing happens.

**Patch target:** `SFS/Parts/Modules/EngineModule.cs:326–336` — `EnableEngine(I_MsgLogger logger)`

**Relevant fields:**

| Field | Type | Note |
|---|---|---|
| `engineOn` | `Bool_Reference` | line 108 — actual on/off state |
| `throttle_Out` | `Float_Reference` | line 110 — only > 0 when `engineOn.Value` |

**Patch strategy (Harmony prefix on `EnableEngine`):**

- If `__instance` is registered as "ignition broken" → `MsgDrawer.main.Log("Engine ignition failed!")` and `return false` to skip the original method (engine stays off).
- The game's `ToggleEngine()` (lines 314–324) calls this; the prefix handles both UI clicks and staging-driven activations.

**Trigger timing:** roll the malfunction *before* the player tries to ignite. The flag sits dormant until `EnableEngine` is called.

**Notification:** show `MsgDrawer` only when the patch actually denies an ignition (so the player gets feedback at the moment of failure, not when the dice roll happened).

---

## 3. Pressure explosion

**Goal:** flag a random fuel tank, warn the player for 5 seconds, then destroy the part with an explosion.

**Patch target:** none. This is a procedure call, not a patch.

**Relevant API:**

- `Part.DestroyPart(bool createExplosion, bool updateJoints, DestructionReason reason)` (`SFS/Parts/Part.cs:440–454`).
- `DestructionReason` — pick the one closest to "internal failure" (likely `Other`, but verify the enum).
- `Rocket.partHolder` (or equivalent) → iterate `Part`s, filter to those carrying a `ResourceModule` (`SFS/Parts/Modules/ResourceModule.cs:88+`) with non-empty fuel.

**Sequence at trigger time:**

1. Pick a random tank `Part` with `resourcePercent.Value > 0` from the player rocket.
2. `MsgDrawer.main.Log("Tank pressure critical!", big: true)` — initial warning.
3. Schedule countdown ticks at 4, 3, 2, 1 seconds via `TimeEvent.main.on_1000Ms` (each tick re-Logs, since `MsgDrawer` auto-fades).
4. At T+5s call `tankPart.DestroyPart(createExplosion: true, updateJoints: true, reason: DestructionReason.Other)`.

**Edge cases:**

- Tank may be destroyed by other means in the 5-second window — guard with a null/`isAlive` check before the final `DestroyPart`.
- Player may abort with LES; still detonate the tank (the abandoned stage explodes).

---

## 4. Separation fail

**Goal:** when the player stages a decoupler, it refuses to separate.

**Patch target:** `SFS/Parts/Modules/DetachModule.cs:184–233` — `Detach(UsePartData data)`

**Notes:**

- The method already has early-return patterns at lines 186–189 and 196–199 — emulate that shape.
- Stage activation flows through `Rocket.UseParts` → `Part.onPartUsed` → `DetachModule.Detach` (`SFS/World/Rocket.cs:525–540`).

**Patch strategy (Harmony prefix on `Detach`):**

- If `__instance` is flagged "jammed" → `MsgDrawer.main.Log("Separation failed!")` and `return false`.

**Trigger timing:** like ignition fail, the dice are rolled in advance; the patch is what visibly denies the action when staging is attempted.

**Subtlety:** a rocket can have many decouplers. Decide whether to flag *one specific* `DetachModule` instance or *all* decouplers on a rocket. Flagging one is more "realistic" but less impactful; flagging all is a more dramatic failure mode.

**Safety constraint — never jam LES decouplers.** `DetachModule.activatedByLES` (line 121) marks decouplers that fire automatically when the player triggers the Launch Escape System. Jamming one would prevent escape from the *other* malfunctions, which defeats the entire point of this mod. Both the random-roll path (`TryRollSeparationFail`) and the debug "jam all" helper filter out `d.activatedByLES == true` candidates.

---

## On-screen messaging — `MsgDrawer`

**File:** `SFS/UI/MsgDrawer.cs:88–141`

```csharp
SFS.UI.MsgDrawer.main.Log("text");                  // small, ~3s fade
SFS.UI.MsgDrawer.main.Log("text", big: true);       // larger
```

`MsgDrawer.main` is a static singleton, scene-bound to the world scene — null outside it. Always null-check or ensure you only fire from world-scene-active code paths.

For the **5-second pre-explosion countdown**: `MsgDrawer` fades after ~3 s, so re-`Log` each second of the countdown rather than calling once and hoping the message stays visible.

---

## Summary — patch dispatch table

| Malfunction | File | Method | Line | Hook | Trigger UX |
|---|---|---|---|---|---|
| Gimbal broken | `EngineModule.cs` | `RecalculateGimbal` | 281 | Harmony postfix | `MsgDrawer.Log` at trigger |
| Engine ignition fail | `EngineModule.cs` | `EnableEngine` | 326 | Harmony prefix | `MsgDrawer.Log` when ignition is denied |
| Pressure explosion | `Part.cs` | `DestroyPart` | 440 | Direct call | Initial `Log(big: true)` + 1 Hz countdown, then explode at T+5s |
| Separation fail | `DetachModule.cs` | `Detach` | 184 | Harmony prefix | `MsgDrawer.Log` when separation is denied |
