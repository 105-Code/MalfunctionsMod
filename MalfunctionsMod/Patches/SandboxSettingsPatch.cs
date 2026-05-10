using HarmonyLib;
using MalfunctionsMod.Malfunctions;
using SFS.Translations;
using SFS.UI;
using SFS.World;
using UnityEngine;

namespace MalfunctionsMod.Patches
{
    // Inserts a "Malfunctions" toggle into the in-game Cheats menu, alongside
    // Infinite Fuel / No Gravity / etc. Strategy: clone the existing partClipping
    // toggle row at runtime, strip its TranslationSelector (so our label text isn't
    // re-translated on language change), and rebind the cloned ToggleButton to
    // MalfunctionManager.MalfunctionsEnabled.
    [HarmonyPatch(typeof(SandboxSettings), "Start")]
    public static class SandboxSettings_Start_Patch
    {
        const string CloneName = "MalfunctionsMod_Toggle";

        [HarmonyPostfix]
        static void Postfix(SandboxSettings __instance)
        {
            try { AddMalfunctionsRow(__instance); }
            catch (System.Exception ex)
            {
                Debug.LogError($"[MalfunctionsMod] Failed to add cheats-menu toggle: {ex}");
            }
        }

        static void AddMalfunctionsRow(SandboxSettings instance)
        {
            var anchor = instance.partClipping;
            if (anchor == null) return;

            // The row is the toggle's parent; rows live as siblings under a layout group.
            var row = anchor.transform.parent;
            if (row == null || row.parent == null) return;

            // Idempotency: SandboxSettings.Start can run multiple times (e.g. menu
            // reopened across scenes). Skip if our clone is already in the list.
            if (row.parent.Find(CloneName) != null) return;

            var clone = UnityEngine.Object.Instantiate(row.gameObject, row.parent);
            clone.name = CloneName;

            // Strip TranslationSelector(s) on the clone — they would otherwise
            // overwrite our label text with "Part Clipping" on the next language change.
            foreach (var ts in clone.GetComponentsInChildren<TranslationSelector>(includeInactive: true))
                UnityEngine.Object.Destroy(ts);

            // Set our label. Naming follows the existing "No X" cheat convention
            // ("No Gravity", "No Heat Damage", …) — toggle ON = cheat active = no
            // malfunctions; toggle OFF = default state = malfunctions can happen.
            var label = clone.GetComponentInChildren<TextAdapter>(includeInactive: true);
            if (label != null) label.Text = "No Malfunctions";

            // Replace the cloned ToggleButton's bindings (originally pointing at
            // SandboxSettings.partClipping) with our state. Note the inverted
            // getValue: the toggle reads "on" (checked) when malfunctions are off.
            var toggle = clone.GetComponentInChildren<ToggleButton>(includeInactive: true);
            if (toggle != null)
            {
                toggle.Bind(
                    () => MalfunctionManager.Main?.ToggleMalfunctionsEnabled(),
                    () => MalfunctionManager.Main != null && !MalfunctionManager.Main.MalfunctionsEnabled);
            }

            Debug.Log("[MalfunctionsMod] Added Malfunctions toggle to Cheats menu.");
        }
    }
}
