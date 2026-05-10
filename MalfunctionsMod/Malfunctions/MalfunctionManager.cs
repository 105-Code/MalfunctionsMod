using System;
using System.Collections.Generic;
using SFS;
using SFS.Input;
using SFS.Parts;
using SFS.Parts.Modules;
using SFS.UI;
using SFS.World;
using UnityEngine;

namespace MalfunctionsMod.Malfunctions
{
    public class MalfunctionManager
    {
        public static MalfunctionManager Main { get; private set; }

        const float LiftoffVelocityThreshold = 2f;

        // Random-roll tuning lives in Settings (persisted to keybindings.txt).
        // Each launched player rocket rolls once per TimeEvent.on_10000Ms
        // (≈10 game seconds). The loop tries types in fixed order and stops at
        // the first hit; the rocket is then exempt from rolls for
        // Settings.MalfunctionCooldownSeconds.

        readonly Dictionary<Rocket, RocketState> states = new Dictionary<Rocket, RocketState>();

        // Runtime cheat toggle. Default true: malfunctions roll normally.
        // When flipped to false, OnRollTick short-circuits AND any in-flight
        // malfunctions are cleared so the player regains control. State is
        // session-only — resets to true on world reload.
        public bool MalfunctionsEnabled = true;

        Action<Player> onPlayerChanged;
        Action onTick;
        Action onRollTick;
        bool initialized;

        public static void Init()
        {
            if (Main == null)
                Main = new MalfunctionManager();
            Main.Hook();
        }

        public static void Teardown()
        {
            Main?.Unhook();
        }

        void Hook()
        {
            if (initialized) return;

            onPlayerChanged = OnPlayerChanged;
            onTick = OnTick;
            onRollTick = OnRollTick;

            if (PlayerController.main != null)
                PlayerController.main.player.OnChange += onPlayerChanged;

            if (TimeEvent.main != null)
            {
                TimeEvent.main.on_100Ms += onTick;
                TimeEvent.main.on_10000Ms += onRollTick;
            }

            // Keybinding subscriptions. KeysNode has no Remove API but it dies
            // with GameManager when the world scene unloads, so re-subscribing
            // on each OnWorldSceneLoaded is safe.
            if (GameManager.main != null && Settings.Main != null)
            {
                GameManager.AddOnKeyDown(Settings.Main.ToggleMalfunctions, ToggleMalfunctionsEnabled);

                GameManager.AddOnKeyDown(Settings.Main.JamDecouplers, DebugJamAllDetachersOnPlayerRocket);
                GameManager.AddOnKeyDown(Settings.Main.BreakIgnition, DebugBreakIgnitionOnPlayerRocketEngines);
                GameManager.AddOnKeyDown(Settings.Main.StuckGimbal, DebugStuckGimbalOnPlayerRocketEngines);
                GameManager.AddOnKeyDown(Settings.Main.TriggerExplosion, DebugScheduleExplosionOnPlayerRocket);
            }

            initialized = true;
            Debug.Log("[MalfunctionsMod] Manager initialized.");
        }

        void Unhook()
        {
            if (!initialized) return;

            if (PlayerController.main != null && onPlayerChanged != null)
                PlayerController.main.player.OnChange -= onPlayerChanged;

            if (TimeEvent.main != null)
            {
                if (onTick != null) TimeEvent.main.on_100Ms -= onTick;
                if (onRollTick != null) TimeEvent.main.on_10000Ms -= onRollTick;
            }

            states.Clear();
            initialized = false;
            Debug.Log("[MalfunctionsMod] Manager torn down.");
        }

        void OnPlayerChanged(Player player)
        {
            if (player is Rocket rocket)
                EnsureState(rocket);
        }

        RocketState EnsureState(Rocket rocket)
        {
            if (rocket == null) return null;
            if (!states.TryGetValue(rocket, out var state))
            {
                state = new RocketState(rocket);
                states[rocket] = state;
            }
            return state;
        }

        void OnTick()
        {
            // Drop entries for rockets that have been destroyed (Unity null check).
            List<Rocket> stale = null;
            foreach (var rocket in states.Keys)
            {
                if (rocket == null)
                {
                    if (stale == null) stale = new List<Rocket>();
                    stale.Add(rocket);
                }
            }
            if (stale != null)
                foreach (var r in stale) states.Remove(r);

            // Liftoff probe on the active player rocket.
            var player = PlayerController.main?.player.Value;
            if (player is Rocket playerRocket && playerRocket.isPlayer.Value)
            {
                var state = EnsureState(playerRocket);
                if (state != null && !state.HasLaunched)
                {
                    var v = playerRocket.location.velocity.Value.magnitude;
                    if (v > LiftoffVelocityThreshold)
                    {
                        state.HasLaunched = true;
                        Debug.Log($"[MalfunctionsMod] Liftoff detected: rocket='{playerRocket.rocketName}' v={v:F2} m/s.");
                    }
                }
            }

            // Pending pressure-explosion countdowns.
            if (WorldTime.main != null)
            {
                double now = WorldTime.main.worldTime;
                foreach (var s in states.Values)
                    TickPendingExplosion(s, now);
            }
        }

        void TickPendingExplosion(RocketState state, double now)
        {
            if (state.PendingExplosionPart == null) return; // Unity null check covers destroyed parts

            double remaining = state.PendingExplosionDueAt - now;
            if (remaining <= 0.0)
            {
                var part = state.PendingExplosionPart;
                state.PendingExplosionPart = null;
                state.LastShownExplosionSecond = -1;
                part.DestroyPart(createExplosion: true, updateJoints: true, reason: DestructionReason.Intentional);
                return;
            }

            int secondsLeft = (int)Math.Ceiling(remaining);
            if (secondsLeft != state.LastShownExplosionSecond)
            {
                state.LastShownExplosionSecond = secondsLeft;
                MsgDrawer.main?.Log($"Tank pressure critical — explosion in {secondsLeft}...", big: true);
            }
        }

        public RocketState GetState(Rocket rocket)
        {
            if (rocket == null) return null;
            states.TryGetValue(rocket, out var state);
            return state;
        }

        public bool IsDetacherJammed(DetachModule detacher)
        {
            if (detacher == null) return false;
            var rocket = detacher.GetComponentInParent<Rocket>();
            if (rocket == null) return false;
            var state = GetState(rocket);
            return state != null && state.JammedDetachers.Contains(detacher);
        }

        public bool IsIgnitionBroken(EngineModule engine)
        {
            if (engine == null) return false;
            var state = GetState(engine.Rocket);
            return state != null && state.BrokenIgnitionEngines.Contains(engine);
        }

        public bool TryGetStuckGimbalAngle(EngineModule engine, out float angle)
        {
            angle = 0f;
            if (engine == null) return false;
            var state = GetState(engine.Rocket);
            if (state == null) return false;
            return state.StuckGimbalAngles.TryGetValue(engine, out angle);
        }

        public bool IsPlayerRotationBlocked(Rocket rocket)
        {
            var state = GetState(rocket);
            return state != null && state.PlayerRotationBlocked;
        }

        public void ToggleMalfunctionsEnabled()
        {
            MalfunctionsEnabled = !MalfunctionsEnabled;

            if (!MalfunctionsEnabled)
            {
                // Cheat OFF: clear all in-flight malfunction state so the player
                // regains control mid-flight. Existing flagged engines stay off
                // (engineOn was already false) — player can re-ignite manually.
                foreach (var state in states.Values)
                {
                    state.JammedDetachers.Clear();
                    state.BrokenIgnitionEngines.Clear();
                    state.StuckGimbalAngles.Clear();
                    state.PlayerRotationBlocked = false;
                    state.PendingExplosionPart = null;
                    state.LastShownExplosionSecond = -1;
                }
            }

            MsgDrawer.main?.Log(MalfunctionsEnabled ? "Malfunctions: ON" : "Malfunctions: OFF (cheat)");
            Debug.Log($"[MalfunctionsMod] Malfunctions toggled to {MalfunctionsEnabled}.");
        }

        public void DebugJamAllDetachersOnPlayerRocket()
        {
            var player = PlayerController.main?.player.Value;
            if (!(player is Rocket rocket) || !rocket.isPlayer.Value)
            {
                MsgDrawer.main?.Log("[Malfunctions] No player rocket.");
                return;
            }

            var detachers = rocket.partHolder.GetModules<DetachModule>();
            if (detachers == null || detachers.Length == 0)
            {
                MsgDrawer.main?.Log("[Malfunctions] No decouplers on rocket.");
                return;
            }

            // Skip LES decouplers even in debug — keeps escape recovery available
            // when testing other malfunctions in combination.
            var state = EnsureState(rocket);
            int jammed = 0;
            foreach (var d in detachers)
            {
                if (d.activatedByLES) continue;
                if (state.JammedDetachers.Add(d)) jammed++;
            }

            if (jammed == 0)
            {
                MsgDrawer.main?.Log("[Malfunctions] No non-LES decouplers to jam.");
                return;
            }

            MsgDrawer.main?.Log($"[Malfunctions] Jammed {jammed} decoupler(s).");
            Debug.Log($"[MalfunctionsMod] Debug: jammed {jammed} decoupler(s) on '{rocket.rocketName}'.");
        }

        public void DebugBreakIgnitionOnPlayerRocketEngines()
        {
            var rocket = GetPlayerRocket();
            if (rocket == null)
            {
                MsgDrawer.main?.Log("[Malfunctions] No player rocket.");
                return;
            }

            var engines = rocket.partHolder.GetModules<EngineModule>();
            if (engines == null || engines.Length == 0)
            {
                MsgDrawer.main?.Log("[Malfunctions] No engines on rocket.");
                return;
            }

            var state = EnsureState(rocket);
            foreach (var e in engines)
            {
                state.BrokenIgnitionEngines.Add(e);
                // Engines often start with engineOn=true so pressing Space (toggle throttle)
                // ignites them without going through EnableEngine. Force-off here so the
                // EnableEngine prefix is what gates re-ignition.
                if (e.engineOn != null) e.engineOn.Value = false;
            }

            MsgDrawer.main?.Log($"[Malfunctions] Ignition broken on {engines.Length} engine(s).");
            Debug.Log($"[MalfunctionsMod] Debug: ignition broken on {engines.Length} engine(s) on '{rocket.rocketName}'.");
        }

        public void DebugStuckGimbalOnPlayerRocketEngines()
        {
            var rocket = GetPlayerRocket();
            if (rocket == null)
            {
                MsgDrawer.main?.Log("[Malfunctions] No player rocket.");
                return;
            }

            var engines = rocket.partHolder.GetModules<EngineModule>();
            if (engines == null || engines.Length == 0)
            {
                MsgDrawer.main?.Log("[Malfunctions] No engines on rocket.");
                return;
            }

            const float StuckAngle = 0.5f;
            var state = EnsureState(rocket);
            int affected = 0;
            foreach (var e in engines)
            {
                if (!e.hasGimbal) continue;
                state.StuckGimbalAngles[e] = StuckAngle;
                affected++;
            }

            if (affected == 0)
            {
                MsgDrawer.main?.Log("[Malfunctions] No gimballed engines.");
                return;
            }

            // Also block player rotation input — reaction wheels and control surfaces
            // will stop responding to Q/E. The off-center stuck gimbal still produces
            // uncontrolled torque while the engine fires; LES becomes the only recovery.
            state.PlayerRotationBlocked = true;

            MsgDrawer.main?.Log($"[Malfunctions] Gimbal stuck on {affected} engine(s).");
            Debug.Log($"[MalfunctionsMod] Debug: gimbal stuck @ {StuckAngle} on {affected} engine(s) on '{rocket.rocketName}'.");
        }

        Rocket GetPlayerRocket()
        {
            var player = PlayerController.main?.player.Value;
            if (player is Rocket rocket && rocket.isPlayer.Value)
                return rocket;
            return null;
        }

        // ---- Random-roll layer ----
        // Fired every ~10 game seconds. For each launched player rocket not in
        // cooldown, attempts each malfunction in a fixed order; the first hit
        // wins and starts a cooldown. Eligibility checks live in TryRoll* so a
        // roll that has nothing to target simply re-rolls next cycle.

        void OnRollTick()
        {
            if (!MalfunctionsEnabled) return;
            if (WorldTime.main == null) return;
            var s = Settings.Main;
            if (s == null) return;
            double now = WorldTime.main.worldTime;

            foreach (var state in states.Values)
            {
                var rocket = state.Rocket;
                if (rocket == null) continue;
                if (!state.HasLaunched) continue;
                if (!rocket.isPlayer.Value) continue;
                if (now - state.LastMalfunctionAt < s.MalfunctionCooldownSeconds) continue;

                // Planet restriction: only roll while inside the SOI of the configured
                // planet. Empty allowlist disables the gate. The rocket's location.planet
                // tracks SOI transitions automatically.
                if (!string.IsNullOrEmpty(s.AllowedPlanetCodeName))
                {
                    var planet = rocket.location?.planet?.Value;
                    if (planet == null || planet.codeName != s.AllowedPlanetCodeName) continue;
                }

                if      (s.EnableIgnitionFail      && Roll(s.ProbIgnitionFail)      && TryRollIgnitionFail(state))      state.LastMalfunctionAt = now;
                else if (s.EnableGimbalBroken      && Roll(s.ProbGimbalBroken)      && TryRollGimbalBroken(state))      state.LastMalfunctionAt = now;
                else if (s.EnableSeparationFail    && Roll(s.ProbSeparationFail)    && TryRollSeparationFail(state))    state.LastMalfunctionAt = now;
                else if (s.EnablePressureExplosion && Roll(s.ProbPressureExplosion) && TryRollPressureExplosion(state)) state.LastMalfunctionAt = now;
            }
        }

        static bool Roll(float probability) => UnityEngine.Random.value < probability;

        static T PickRandom<T>(List<T> list) => list[UnityEngine.Random.Range(0, list.Count)];

        bool TryRollIgnitionFail(RocketState state)
        {
            var engines = state.Rocket.partHolder.GetModules<EngineModule>();
            if (engines == null || engines.Length == 0) return false;

            // Prefer engines that are currently firing so the cut is immediately
            // visible. Fall back to off-engines (their next ignition attempt will
            // be denied by the EnableEngine prefix).
            var onEngines = new List<EngineModule>();
            var offEngines = new List<EngineModule>();
            foreach (var e in engines)
            {
                if (state.BrokenIgnitionEngines.Contains(e)) continue;
                if (e.engineOn != null && e.engineOn.Value) onEngines.Add(e);
                else offEngines.Add(e);
            }
            var pool = onEngines.Count > 0 ? onEngines : offEngines;
            if (pool.Count == 0) return false;

            var target = PickRandom(pool);
            state.BrokenIgnitionEngines.Add(target);
            // Cut thrust now if it was running. EnableEngine prefix prevents re-ignition.
            if (target.engineOn != null) target.engineOn.Value = false;

            MsgDrawer.main?.Log("Engine ignition failure!");
            Debug.Log($"[MalfunctionsMod] Roll: ignition broken on engine on '{state.Rocket.rocketName}' (was {(onEngines.Count > 0 ? "running" : "off")}).");
            return true;
        }

        bool TryRollGimbalBroken(RocketState state)
        {
            var engines = state.Rocket.partHolder.GetModules<EngineModule>();
            if (engines == null || engines.Length == 0) return false;

            var candidates = new List<EngineModule>();
            foreach (var e in engines)
                if (e.hasGimbal && !state.StuckGimbalAngles.ContainsKey(e)) candidates.Add(e);
            if (candidates.Count == 0) return false;

            var target = PickRandom(candidates);
            // Random angle in [-1, +1], excluding near-zero so the malfunction is felt.
            float angle = UnityEngine.Random.Range(0.4f, 1.0f) * (UnityEngine.Random.value < 0.5f ? -1f : 1f);
            state.StuckGimbalAngles[target] = angle;
            state.PlayerRotationBlocked = true;

            MsgDrawer.main?.Log("Gimbal control failure!");
            Debug.Log($"[MalfunctionsMod] Roll: gimbal stuck @ {angle:F2} on engine on '{state.Rocket.rocketName}'.");
            return true;
        }

        bool TryRollSeparationFail(RocketState state)
        {
            var detachers = state.Rocket.partHolder.GetModules<DetachModule>();
            if (detachers == null || detachers.Length == 0) return false;

            var candidates = new List<DetachModule>();
            foreach (var d in detachers)
            {
                if (state.JammedDetachers.Contains(d)) continue;
                // Skip LES decouplers — jamming one would break the player's only
                // recovery from the other malfunctions, defeating the whole point.
                if (d.activatedByLES) continue;
                candidates.Add(d);
            }
            if (candidates.Count == 0) return false;

            var target = PickRandom(candidates);
            state.JammedDetachers.Add(target);

            MsgDrawer.main?.Log("Decoupler malfunction!");
            Debug.Log($"[MalfunctionsMod] Roll: jammed 1 decoupler on '{state.Rocket.rocketName}'.");
            return true;
        }

        bool TryRollPressureExplosion(RocketState state)
        {
            if (state.PendingExplosionPart != null) return false;
            if (WorldTime.main == null) return false;

            var resources = state.Rocket.partHolder.GetModules<ResourceModule>();
            if (resources == null || resources.Length == 0) return false;

            var candidates = new List<Part>();
            foreach (var r in resources)
            {
                if (r.resourcePercent.Value <= 0.0) continue;
                var p = r.GetComponentInParent<Part>();
                if (p != null && !candidates.Contains(p)) candidates.Add(p);
            }
            if (candidates.Count == 0) return false;

            const double CountdownSeconds = 5.0;
            state.PendingExplosionPart = PickRandom(candidates);
            state.PendingExplosionDueAt = WorldTime.main.worldTime + CountdownSeconds;
            state.LastShownExplosionSecond = -1;

            // The countdown messages are emitted by TickPendingExplosion in OnTick.
            Debug.Log($"[MalfunctionsMod] Roll: scheduled explosion on '{state.PendingExplosionPart.name}' on '{state.Rocket.rocketName}'.");
            return true;
        }

        public void DebugScheduleExplosionOnPlayerRocket()
        {
            var rocket = GetPlayerRocket();
            if (rocket == null)
            {
                MsgDrawer.main?.Log("[Malfunctions] No player rocket.");
                return;
            }

            var state = EnsureState(rocket);
            if (state.PendingExplosionPart != null)
            {
                MsgDrawer.main?.Log("[Malfunctions] Explosion already pending.");
                return;
            }

            // Pick a random fuel-bearing part with non-empty resource.
            var resources = rocket.partHolder.GetModules<ResourceModule>();
            Part target = null;
            if (resources != null && resources.Length > 0)
            {
                var candidates = new List<Part>();
                foreach (var r in resources)
                {
                    if (r.resourcePercent.Value <= 0.0) continue;
                    var p = r.GetComponentInParent<Part>();
                    if (p != null && !candidates.Contains(p))
                        candidates.Add(p);
                }
                if (candidates.Count > 0)
                    target = candidates[UnityEngine.Random.Range(0, candidates.Count)];
            }

            if (target == null)
            {
                MsgDrawer.main?.Log("[Malfunctions] No fuel-bearing part to explode.");
                return;
            }

            const double CountdownSeconds = 5.0;
            state.PendingExplosionPart = target;
            state.PendingExplosionDueAt = WorldTime.main.worldTime + CountdownSeconds;
            state.LastShownExplosionSecond = -1;

            Debug.Log($"[MalfunctionsMod] Debug: scheduled explosion on '{target.name}' on rocket '{rocket.rocketName}' in {CountdownSeconds}s.");
        }
    }
}
