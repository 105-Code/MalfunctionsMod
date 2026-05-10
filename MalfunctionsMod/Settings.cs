using ModLoader;
using SFS.Input;
using SFS.IO;
using SFS.Parsers.Json;
using UnityEngine;

namespace MalfunctionsMod
{
	public class Settings : ModKeybindings
	{


		public static Settings Main;

		public static void Setup()
		{
			// Again for the singleton pattern. To use keybindings values anywhere in your mod.
			Main = SetupKeybindings<Settings>(MyMod.Main);

			// ModKeybindings only writes keybindings.txt when the user changes a key
			// in-game. We rewrite it unconditionally after Load so:
			//   1) The file appears on first launch (otherwise users have to rebind a
			//      key just to see it).
			//   2) Any newly added fields in this Settings class show up next launch
			//      after a mod update — values previously saved are preserved by Load,
			//      then re-serialized with the full current schema.
			// Cost is one tiny JSON write per world session; user edits are not lost
			// because they were already loaded into Main before this rewrite.
			FilePath path = new FolderPath(MyMod.Main.ModFolder).ExtendToFile("keybindings.txt");
			path.WriteText(JsonWrapper.ToJson(Main, pretty: true));
			Debug.Log($"[MalfunctionsMod] Settings synced to {path}");
		}

		public override void CreateUI()
		{
			// this sections load default keybindings
			Settings keySettings = new Settings();

			// this creates UI elements in the Settings menu
			base.CreateUI_Text("Malfunctions Mod");
			base.CreateUI_Text("Probabilities and toggles in keybindings.txt");
			base.CreateUI_Space();
			base.CreateUI_Keybinding(ToggleMalfunctions, keySettings.ToggleMalfunctions, "Cheat: toggle malfunctions on/off");
			base.CreateUI_Space();
			base.CreateUI_Text("Debug keybindings");
			//base.CreateUI_Keybinding(JamDecouplers,    keySettings.JamDecouplers,    "Force: jam decouplers");
			base.CreateUI_Keybinding(BreakIgnition,    keySettings.BreakIgnition,    "Force: break engine ignition");
			base.CreateUI_Keybinding(StuckGimbal,      keySettings.StuckGimbal,      "Force: stick engine gimbal");
			base.CreateUI_Keybinding(TriggerExplosion, keySettings.TriggerExplosion, "Force: trigger pressure explosion");

		}

		// Cheat: pressing this key flips the master enable. Disabling also clears
		// any active malfunction state so the player regains control mid-flight.
		// Session-only — resets to enabled on world reload.
		public KeybindingsPC.Key ToggleMalfunctions = KeyCode.F3;

		// Debug bindings. Pressing one forces the corresponding malfunction on the
		// player rocket. Useful for demos / regression checks. Random rolls run
		// independently — debug keys do not consume the cooldown.
		public KeybindingsPC.Key JamDecouplers    = KeyCode.C;
		public KeybindingsPC.Key BreakIgnition    = KeyCode.V;
		public KeybindingsPC.Key StuckGimbal      = KeyCode.B;
		public KeybindingsPC.Key TriggerExplosion = KeyCode.N;

		// ---- Random-roll tuning (persisted to keybindings.txt) ----
		// Per-roll probability per malfunction type. Roll cadence is one cycle
		// per ~10 game seconds (TimeEvent.on_10000Ms). Values are 0..1 floats.
		public float ProbIgnitionFail      = 0.03f;
		public float ProbGimbalBroken      = 0.03f;
		public float ProbSeparationFail    = 0.03f;
		public float ProbPressureExplosion = 0.025f;

		// After any random-rolled malfunction fires, the rocket is exempt from
		// further rolls for this many game seconds. Prevents cascades.
		public float MalfunctionCooldownSeconds = 30f;

		// Master enable flags per malfunction type. Setting to false disables
		// the random roll for that type only (debug keys still fire it).
		public bool EnableIgnitionFail      = true;
		public bool EnableGimbalBroken      = true;
		public bool EnableSeparationFail    = false; // disabled by default — see docs/malfunctions.md "Safety constraint" + LES interplay
		public bool EnablePressureExplosion = true;

		// Restrict random rolls to a single planet's SOI, by Planet.codeName
		// (e.g. "Earth", "Moon", "Mars"). Empty string = no restriction (rolls
		// fire anywhere). Debug keybindings ignore this — they always work.
		// In-flight pressure-explosion countdowns continue regardless of where
		// the rocket goes after the trigger.
		public string AllowedPlanetCodeName = "Earth";
	}
}
