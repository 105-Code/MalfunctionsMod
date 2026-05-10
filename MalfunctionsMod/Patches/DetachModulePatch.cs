using HarmonyLib;
using MalfunctionsMod.Malfunctions;
using SFS.Parts.Modules;
using SFS.UI;

namespace MalfunctionsMod.Patches
{
    [HarmonyPatch(typeof(DetachModule), "Detach")]
    public static class DetachModule_Detach_Patch
    {
        [HarmonyPrefix]
        static bool Prefix(DetachModule __instance)
        {
            var manager = MalfunctionManager.Main;
            if (manager == null) return true;
            if (!manager.IsDetacherJammed(__instance)) return true;

            MsgDrawer.main?.Log("Separation failed!");
            return false; // skip original method — decoupler stays attached
        }
    }
}
