# MalfunctionsMod

A **Spaceflight Simulator (SFS)** mod that injects rare random malfunctions into the player's launched rockets. The point is to give the **Launch Escape System (LES)** a reason to exist — most of the time the rocket flies fine; occasionally something breaks and the player has to abort.

**Status: v0.1.0** — all four malfunctions, the random-roll layer, and JSON-persisted tunables are implemented.

## What it does

Four malfunctions, each with a low probability roll (default ~5% per ~10 game seconds, per type) while the player rocket is in flight:

| Malfunction | Effect | Notification |
|---|---|---|
| **Gimbal broken** | One engine's gimbal locks at a random off-center angle; rocket rotation input (Q/E) is also blocked, so reaction wheels and control surfaces stop responding. Off-center thrust causes uncontrolled spin while throttling. | `MsgDrawer` "Gimbal control failure!" at trigger time |
| **Engine ignition fail** | A random engine is forced off and refuses to ignite again. | `MsgDrawer` "Engine ignition failure!" at trigger; `"Engine ignition failed!"` when re-ignition is attempted |
| **Separation fail** | A random decoupler refuses to separate when staged. | `MsgDrawer` "Decoupler malfunction!" at trigger; `"Separation failed!"` when staging is attempted |
| **Pressure explosion** | A random fuel tank is destroyed via `Part.DestroyPart(createExplosion: true, …, DestructionReason.Intentional)` after a 5-second countdown. | `MsgDrawer.Log(..., big: true)` countdown ticks every second |

Triggers only fire on a `Rocket` whose `isPlayer.Value == true`, which has actually lifted off (velocity > 2 m/s), and which is currently inside the configured planet's SOI (default `"Earth"`, settable in `keybindings.txt` via `AllowedPlanetCodeName` — empty string disables the gate). After any random hit the rocket enters a 20-second cooldown so malfunctions don't cascade. Debug keybindings (J / I / G / P) force a malfunction on the player rocket and bypass both the cooldown and the planet gate — useful for demos and regression tests.

A **"Malfunctions" toggle** is added to the in-game Cheats menu (alongside Infinite Fuel, No Gravity, etc.) by cloning the partClipping row at runtime — see [Patches/SandboxSettingsPatch.cs](MalfunctionsMod/Patches/SandboxSettingsPatch.cs). Toggling it off mid-flight clears any active malfunction state so the rocket recovers immediately. The same toggle is also bound to a configurable keybinding (default `K`).

## Tech stack

- **C# / .NET Framework 4.8**, AnyCPU class library
- **Harmony** (`0Harmony.dll`) — runtime patching of `Assembly-CSharp.dll`
- **UnityEngine** — `MonoBehaviour`, `Rigidbody2D`, `Vector2`, `Time`
- **ModLoader** — game-provided mod discovery layer (`ModLoader.Mod` base class, `SceneHelper` events)

The mod compiles to `MalfunctionsMod.dll` and is dropped into SFS's `Mods/` folder. On Release build, the `.csproj` `AfterBuild` target copies the DLL and runs `steam://rungameid/1718870` to start the game.

## Project structure

```
MalfunctionsMod/
├── MalfunctionsMod.sln
├── README.md                  # original SFS-mod-template instructions
├── Dependencies/              # game DLLs (gitignored, populated locally)
│   ├── 0Harmony.dll
│   ├── Assembly-CSharp.dll
│   ├── Newtonsoft.Json.dll
│   ├── UniTask.dll
│   └── UnityEngine.*.dll
├── MalfunctionsMod/           # the C# project (folder name matches AssemblyName)
│   ├── MalfunctionsMod.csproj # references Dependencies/ + env.props
│   ├── env.props.example      # ModsFolder path template (copy to env.props locally)
│   ├── Main.cs                # MyMod : Mod — entry point, scene hooks
│   ├── Settings.cs            # ModKeybindings — debug keybinds + tunables (auto-JSON to keybindings.txt)
│   ├── Malfunctions/
│   │   ├── RocketState.cs        # per-rocket flag container (jams, ignition, gimbal, pending explosion, cooldown)
│   │   └── MalfunctionManager.cs # singleton: PlayerController + TimeEvent (100Ms tick + 10000Ms rolls) + debug keys
│   ├── Patches/
│   │   ├── DetachModulePatch.cs  # Harmony prefix on DetachModule.Detach (separation fail)
│   │   ├── EngineModulePatch.cs  # prefix EnableEngine (ignition fail) + postfix RecalculateGimbal (stuck gimbal)
│   │   └── RocketPatch.cs        # prefix Rocket.FixedUpdate — zero arrowkeys.turnAxis when rotation is blocked
│   └── Properties/AssemblyInfo.cs
└── docs/                      # mod-specific docs (architecture, per-feature notes)
```

`env.props` and `Dependencies/` are local-only — see [README.md](README.md) for setup.

## Reference: SFS game source

The decompiled game source lives at **`/home/daniel/hdd/Documents/sfs-multiplayer/GameSourceCode/`** and already has a comprehensive `CLAUDE.md` plus per-namespace docs under `docs/`. Use it as a read-only reference for finding patch targets — never edit it.

Key entry points for this mod (see [docs/malfunctions.md](docs/malfunctions.md) for the full mapping):

| Subsystem | File | Why we care |
|---|---|---|
| `SFS.Parts.Modules.EngineModule` | `EngineModule.cs` | Engine on/off (`EnableEngine`), gimbal (`RecalculateGimbal`) |
| `SFS.Parts.Modules.DetachModule` | `DetachModule.cs` | Stage decoupler (`Detach`) |
| `SFS.Parts.Modules.ResourceModule` | `ResourceModule.cs` | Fuel tank state (target for pressure explosion) |
| `SFS.Parts.Part` | `Part.cs` | `DestroyPart(createExplosion, updateJoints, reason)` |
| `SFS.World.Rocket` | `Rocket.cs` | `isPlayer`, `location.velocity` — flight detection |
| `SFS.World.RocketManager` | `RocketManager.cs` | Spawn / despawn events |
| `SFS.UI.MsgDrawer` | `MsgDrawer.cs` | `MsgDrawer.main.Log(string, big)` — the on-screen message banner |
| `SFS.TimeEvent` | `TimeEvent.cs` | `on_100Ms`, `on_10000Ms` — periodic clocks |
| `ModLoader.Helpers.SceneHelper` | (ModLoader) | `OnWorldSceneLoaded` — wire up on world scene |

For the broader picture (dual-mode physics, `Obs<T>` reactive variables, module DI), read [GameSourceCode/CLAUDE.md](../../sfs-multiplayer/GameSourceCode/CLAUDE.md) first.

## Conventions & gotchas (mod-specific)

- **Game version pin.** `MyMod.MinimumGameVersionNecessary` is the contract. Decompiled symbol names (`EnableEngine`, `RecalculateGimbal`, etc.) can rename across game updates — bump and re-test on each release.
- **Player rocket only.** All patches must early-out unless `__instance` traces back to a `Rocket` with `isPlayer.Value == true`. Patches that affect every rocket break NPC vehicles (debris, abandoned stages).
- **Don't trigger pre-launch.** "Launched" means the rocket has nonzero throttle history *and* meaningful velocity / altitude — pad idling doesn't count. See [docs/malfunctions.md](docs/malfunctions.md#launch-detection).
- **Harmony cache.** `harmony.PatchAll()` runs in `Early_Load()`. Adding patches at runtime later requires a separate `Harmony` instance — keep all `[HarmonyPatch]` classes auto-discoverable in the mod assembly.
- **`MsgDrawer.Log` is fire-and-forget.** It auto-fades after ~3 s. For the 5-second pre-explosion warning, schedule a coroutine or use `TimeEvent.on_1000Ms` to re-Log each second of the countdown.
- **`Beebyte` obfuscation in source.** Some symbol names in `GameSourceCode/` are post-obfuscation. Prefer stable public names; if a private member is needed, reflect by name and wrap behind a defensive helper.
- **Static singletons are scene-bound.** `RocketManager.main`, `MsgDrawer.main`, etc. are `null` outside the world scene. Wire subscriptions through `SceneHelper.OnWorldSceneLoaded` / `OnWorldSceneUnloaded`.

## Building & running

Prereqs: Visual Studio with .NET Framework 4.8 SDK, SFS installed via Steam.

1. Copy SFS DLLs into `Dependencies/` (see [README.md](README.md)).
2. `cp SFSMod/env.props.example SFSMod/env.props` and edit `ModsFolder` to your local SFS Mods directory.
3. Open `MalfunctionsMod.sln` and build **Release**. The `AfterBuild` target copies the DLL and launches SFS via Steam.

Debug builds don't auto-deploy — build Release to test in-game.

## Documentation index

- [docs/architecture.md](docs/architecture.md) — mod runtime: managers, malfunction lifecycle, patch dispatch
- [docs/malfunctions.md](docs/malfunctions.md) — per-malfunction patch targets, line numbers, and triggering rules
