using HarmonyLib;
using MalfunctionsMod.Malfunctions;
using SFS.Parts.Modules;
using SFS.UI;

namespace MalfunctionsMod.Patches
{
    [HarmonyPatch(typeof(EngineModule), "EnableEngine")]
    public static class EngineModule_EnableEngine_Patch
    {
        [HarmonyPrefix]
        static bool Prefix(EngineModule __instance)
        {
            var manager = MalfunctionManager.Main;
            if (manager == null) return true;
            if (!manager.IsIgnitionBroken(__instance)) return true;

            MsgDrawer.main?.Log("Engine ignition failed!");
            return false; // skip original — engineOn stays false
        }
    }

    [HarmonyPatch(typeof(EngineModule), "RecalculateGimbal")]
    public static class EngineModule_RecalculateGimbal_Patch
    {
        [HarmonyPostfix]
        static void Postfix(EngineModule __instance)
        {
            var manager = MalfunctionManager.Main;
            if (manager == null) return;
            if (!manager.TryGetStuckGimbalAngle(__instance, out float angle)) return;
            if (__instance.gimbal == null) return;

            __instance.gimbal.targetTime.Value = angle;
        }
    }
}
