using System.Collections.Generic;
using SFS.Parts;
using SFS.Parts.Modules;
using SFS.World;

namespace MalfunctionsMod.Malfunctions
{
    public class RocketState
    {
        public Rocket Rocket;
        public bool HasLaunched;

        public readonly HashSet<DetachModule> JammedDetachers = new HashSet<DetachModule>();
        public readonly HashSet<EngineModule> BrokenIgnitionEngines = new HashSet<EngineModule>();
        public readonly Dictionary<EngineModule, float> StuckGimbalAngles = new Dictionary<EngineModule, float>();

        // True when the player rotation input (Q/E → arrowkeys.turnAxis) should be
        // forced to 0, so reaction wheels and control surfaces stop responding.
        // Currently set by the gimbal-broken malfunction.
        public bool PlayerRotationBlocked;

        // Pending pressure-explosion target. PendingExplosionPart != null means a
        // 5-second countdown is running; PendingExplosionDueAt is the WorldTime at
        // which DestroyPart should fire. LastShownExplosionSecond throttles repeated
        // MsgDrawer.Log calls so we re-Log only when the integer countdown changes.
        public Part PendingExplosionPart;
        public double PendingExplosionDueAt;
        public int LastShownExplosionSecond = -1;

        // WorldTime at which the most recent random-rolled malfunction fired on
        // this rocket. Used to enforce a cooldown so malfunctions don't cascade.
        // double.NegativeInfinity means "no malfunction yet".
        public double LastMalfunctionAt = double.NegativeInfinity;

        public RocketState(Rocket rocket)
        {
            Rocket = rocket;
        }
    }
}
