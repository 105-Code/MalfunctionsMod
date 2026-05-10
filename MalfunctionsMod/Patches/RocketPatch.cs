using HarmonyLib;
using MalfunctionsMod.Malfunctions;
using SFS.World;
using UnityEngine;

namespace MalfunctionsMod.Patches
{
    // Zeros the player's rotation input axis (arrowkeys.turnAxis) every physics
    // tick when the rocket has a rotation-blocking malfunction. Runs as a prefix
    // to Rocket.FixedUpdate so ApplyTorque (called inside it) reads 0 input.
    // Note: I_Physics.OnFixedUpdate is an explicit interface implementation and
    // Harmony can't resolve it by simple name — Rocket.FixedUpdate is the right
    // hook anyway since that's where ApplyTorque consumes arrowkeys.turnAxis.
    [HarmonyPatch(typeof(Rocket), "FixedUpdate")]
    public static class Rocket_FixedUpdate_Patch
    {
        [HarmonyPrefix]
        static void Prefix(Rocket __instance)
        {
            var manager = MalfunctionManager.Main;
            if (manager == null) return;
            if (!manager.IsPlayerRotationBlocked(__instance)) return;

            var arrowkeys = __instance.arrowkeys;
            if (arrowkeys == null) return;

            // Float_Local extends Obs<float>; its == / != operators are obsolete
            // (they'd throw "Use Value instead"). The field is initialized with the
            // Arrowkeys MonoBehaviour, so we can rely on it being non-null here.
            if (arrowkeys.turnAxis.Value != 0f)
                arrowkeys.turnAxis.Value = 0f;
        }
    }
}
