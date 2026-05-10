# Mod architecture

How the mod is organized at runtime. As of v0.1.0 all four malfunctions and the random-roll layer are implemented.

## High-level shape

```
MyMod (Mod, singleton)
  ├─ Early_Load()  — harmony.PatchAll() + SceneHelper subscriptions
  └─ Load()        — Settings.Setup() (loads keybindings + tunables from JSON)

OnWorldSceneLoaded
  └─ MalfunctionManager.Init()
        ├─ PlayerController.main.player.OnChange  → ensure RocketState on player change
        ├─ TimeEvent.main.on_100Ms                → liftoff probe + explosion countdown
        ├─ TimeEvent.main.on_10000Ms              → random-roll dice (≈10 game-second cadence)
        └─ GameManager.AddOnKeyDown(...)          → debug keybindings (J / I / G / P)

Per rocket:
  RocketState
    ├─ HasLaunched: bool                          (latched true after velocity > 2 m/s)
    ├─ JammedDetachers: HashSet<DetachModule>
    ├─ BrokenIgnitionEngines: HashSet<EngineModule>
    ├─ StuckGimbalAngles: Dictionary<EngineModule, float>
    ├─ PlayerRotationBlocked: bool                (gimbal-broken side-effect)
    ├─ PendingExplosionPart / DueAt / LastShownSecond
    └─ LastMalfunctionAt: double                  (cooldown anchor on WorldTime.worldTime)

Harmony patches read state via MalfunctionManager helpers.
```

The manager is a plain C# singleton driven by `TimeEvent` callbacks — no `MonoBehaviour`, no scene-lifecycle complications.

## Components

### `MyMod` ([Main.cs](../MalfunctionsMod/Main.cs))
- `Early_Load()` runs `harmony.PatchAll()` before any scene is up.
- Wires `SceneHelper.OnWorldSceneLoaded` → `MalfunctionManager.Init`, `OnWorldSceneUnloaded` → `MalfunctionManager.Teardown`.
- `Load()` calls `Settings.Setup()` which loads the JSON config from `keybindings.txt`.

### `MalfunctionManager` ([Malfunctions/MalfunctionManager.cs](../MalfunctionsMod/Malfunctions/MalfunctionManager.cs))
- Plain C# singleton, no MonoBehaviour.
- Owns `Dictionary<Rocket, RocketState> states`.
- **Subscriptions** (registered in `Hook()`, mirrored in `Unhook()` except for the keybindings, whose `KeysNode` dies with `GameManager`):
  - `PlayerController.main.player.OnChange` — call `EnsureState` on the new active rocket.
  - `TimeEvent.main.on_100Ms` — `OnTick`: prune dead Rocket entries, latch `HasLaunched` from velocity, drive pending-explosion countdown.
  - `TimeEvent.main.on_10000Ms` — `OnRollTick`: dice for each malfunction type.
  - `GameManager.AddOnKeyDown(...)` — debug keybindings.
- **`OnRollTick`** iterates rockets eligible for a roll (`HasLaunched && isPlayer && now - LastMalfunctionAt >= cooldown`), tries each enabled type in fixed order, stops at the first hit, sets `LastMalfunctionAt = now`.
- **`TryRoll*`** methods (one per malfunction): eligibility check → pick a random target → mutate `RocketState` → `MsgDrawer.Log` trigger-time message.
- **Debug methods** (`Debug*`) flag every applicable part on the player rocket; they coexist with random rolls and ignore the cooldown.

### Harmony patches ([Patches/](../MalfunctionsMod/Patches/))
Auto-discovered by `harmony.PatchAll()`. Each patch is a tiny "read flag → deny" check.

| File | Target | Hook | Effect when flagged |
|---|---|---|---|
| `DetachModulePatch.cs` | `DetachModule.Detach` | Prefix | `return false` + `MsgDrawer.Log("Separation failed!")` |
| `EngineModulePatch.cs` | `EngineModule.EnableEngine` | Prefix | `return false` + `MsgDrawer.Log("Engine ignition failed!")` |
| `EngineModulePatch.cs` | `EngineModule.RecalculateGimbal` | Postfix | overwrite `gimbal.targetTime.Value` with stuck angle |
| `RocketPatch.cs` | `Rocket.FixedUpdate` | Prefix | zero `arrowkeys.turnAxis.Value` so reaction wheels & control surfaces stop responding |
| `SandboxSettingsPatch.cs` | `SandboxSettings.Start` | Postfix | clone `partClipping` row, strip its `TranslationSelector`s, set label to "Malfunctions", rebind `ToggleButton` to `MalfunctionsEnabled` |

`EngineModule.EnableEngine` and `RecalculateGimbal` are `private` — patched via the `[HarmonyPatch(typeof(...), "name")]` string-name overload. `Rocket.OnFixedUpdate` is an explicit interface implementation (`I_Physics.OnFixedUpdate`) and unpatchable by simple name; `Rocket.FixedUpdate` (Unity's per-tick callback) is the actual hook used — it's where `ApplyTorque` consumes `arrowkeys.turnAxis`.

### `Settings` ([Settings.cs](../MalfunctionsMod/Settings.cs))
Extends `ModLoader.ModKeybindings`, which auto-serializes every public field of the subclass to `<ModFolder>/keybindings.txt` as JSON.

- **Debug keybindings** — J / I / G / P, surfaced in the in-game keybinding UI.
- **Random-roll tunables** — `ProbIgnitionFail` / `ProbGimbalBroken` / `ProbSeparationFail` / `ProbPressureExplosion`, `MalfunctionCooldownSeconds`. Read each tick by `MalfunctionManager.OnRollTick`.
- **Per-type enables** — `EnableIgnitionFail` etc. Toggle a malfunction's random-roll path off without touching debug keys.

The keybinding UI can't host sliders; the file is the tuning interface. Edit `keybindings.txt`, restart the game.

## Lifecycle

```
Game starts
  → Loader.Initialize_EarlyLoad
      → MyMod.Early_Load   [register Harmony patches; SceneHelper subscriptions]
  → Loader.Initialize_Load
      → MyMod.Load         [Settings.Setup loads keybindings.txt]

Player enters World scene
  → SceneHelper.OnWorldSceneLoaded
      → MalfunctionManager.Init
          - subscribe PlayerController.main.player.OnChange
          - subscribe TimeEvent.on_100Ms (tick) and on_10000Ms (roll)
          - register debug keybindings via GameManager.AddOnKeyDown

Each on_100Ms tick (10 Hz)
  - prune destroyed rockets from states
  - latch HasLaunched on the active player rocket once velocity > threshold
  - for each state with PendingExplosionPart, re-Log countdown / DestroyPart at deadline

Each on_10000Ms tick (≈0.1 Hz, game-time)
  - for each launched player rocket past cooldown AND inside the allowed planet's SOI:
      try each enabled malfunction in order; first hit wins, LastMalfunctionAt = now

Player triggers something flagged (engine ignite, stage, …)
  → Harmony patch reads RocketState via MalfunctionManager helper
  → denies action + MsgDrawer.Log

Player exits World scene
  → SceneHelper.OnWorldSceneUnloaded
      → MalfunctionManager.Teardown   [unsubscribe TimeEvent + PlayerController; clear states]
```

## Key design choices

- **LES is sacred.** The whole mod exists to make the Launch Escape System worth using. Any malfunction that could disable the escape path itself defeats the purpose, so target-selection filters always exclude `DetachModule`s with `activatedByLES == true`. New malfunction types should follow the same rule when they touch LES-adjacent parts.
- **Flag-based, not behavior-rewriting.** Patches short-circuit on a flag rather than simulating physics or fuel logic themselves. Tiny patch surface; easy to remove if a game update breaks something.
- **Per-rocket state.** State is keyed by `Rocket` so it's cleaned up when the rocket is destroyed (Unity null check during `OnTick` prune). Per-engine / per-decoupler flags live inside the rocket entry.
- **Player-rocket gating.** Random rolls only fire on rockets with `isPlayer.Value == true`; the gimbal-stuck and ignition-fail effects don't leak to NPC vehicles even if state somehow persists across docking.
- **Planet SOI gating.** Random rolls also gate on `rocket.location.planet.Value.codeName` matching `Settings.AllowedPlanetCodeName` (default `"Earth"`). The malfunction theme is "things go wrong on ascent / early flight" — once the player escapes the home SOI, the dice stop. Already-triggered effects (e.g., a pending pressure-explosion countdown) still complete regardless of SOI transitions.
- **Game time, not real time.** Cooldown and explosion countdown use `WorldTime.main.worldTime`. Pause stops the countdown.
- **No persistence.** Malfunction state is not saved to `RocketSave`. World reload clears all flags; dice re-roll on the next launch.
- **Settings file is the tuning interface.** No custom UI window — values live in `keybindings.txt` next to the actual keybindings.

## Resolved questions (from Phase 0)

- *Stable `Part → Rocket` back-reference?* — Yes for `EngineModule.Rocket` (public). For `DetachModule.Rocket` (private get) and ResourceModule (private get) we walk via `GetComponentInParent<Rocket>()`.
- *`DestructionReason` for tank failure?* — Used `DestructionReason.Intentional`. The enum has only `{TerrainCollision, WaterCollision, RocketCollision, Overheat, Intentional}`.
- *Visually distinct countdown?* — Using `MsgDrawer.Log(..., big: true)`, throttled to one re-Log per integer second. No custom panel — works fine.

## Future work / known gaps

- **Per-rocket state survival across staging.** When a rocket separates, the new daughter rocket has no `RocketState`. Flags on the lost stage's parts are dropped. For the current set of malfunctions this is fine (no malfunction transfers state across separation), but if we add stage-spanning effects we'll need to re-attach state on `Rocket.SetJointGroup` / similar.
- **Ignition-fail visibility.** When the random roll fires while the engine is currently on, we force `engineOn = false` and the engine cuts. Trigger message ("Engine ignition failure!") is shown, but the cut itself can be subtle if the throttle is 0 — consider also showing the "Engine ignition failed!" text on the cut event.
- **Settings reload.** `Settings` is loaded once at `Mod.Load`. Editing `keybindings.txt` mid-session has no effect — restart required.
- **Localization.** All `MsgDrawer.Log` strings are English literals. SFS has `SFS.Translations.Loc` if we ever ship in multiple languages.
