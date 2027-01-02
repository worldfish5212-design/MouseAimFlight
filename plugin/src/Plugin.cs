// Mouse Aim Flight - War Thunder style mouse aim for Nuclear Option.
//
// You point the camera with the mouse; a "virtual instructor" flies the aircraft toward that direction, as in the
// Gaijin patents "System and method for simulated aircraft control through desired direction of flight"
// (US8770979B2, US9011152B2, US9858830B2, EP2642467A1). A War Thunder style third-person view that keeps the
// game's own flight HUD and minimap, mouse aim in the cockpit, free look (hold), view lock (toggle), a switch
// back to stock flight controls, and a flight recorder for tuning. The instructor only writes the pilot's stick
// inputs, so the game's own fly-by-wire, limits and networking stay untouched; it is client-side and works in
// multiplayer like any other input device.
//
// Written for the C# 5 compiler that ships with .NET Framework (csc.exe v4.0.30319), so no newer syntax.
using System;
using BepInEx;
using HarmonyLib;
using UnityEngine;

[assembly: System.Reflection.AssemblyTitle("Mouse Aim Flight")]
[assembly: System.Reflection.AssemblyDescription("War Thunder style mouse aim (virtual instructor) for Nuclear Option")]
[assembly: System.Reflection.AssemblyProduct("Mouse Aim Flight")]
[assembly: System.Reflection.AssemblyCopyright("Copyright (c) 2026 worldfish5212-design")]
[assembly: System.Reflection.AssemblyVersion(MouseAimFlight.MouseAimFlightPlugin.PluginVersion)]
[assembly: System.Reflection.AssemblyFileVersion(MouseAimFlight.MouseAimFlightPlugin.PluginVersion)]

namespace MouseAimFlight
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public sealed class MouseAimFlightPlugin : BaseUnityPlugin
    {
        public const string PluginGuid = "mouseaim.flight.instructor";
        public const string PluginName = "Mouse Aim Flight";
        public const string PluginVersion = "1.5.5";

        private void Awake()
        {
            MouseAimController.Log = Logger;
            // The file is written once, when everything is bound. One that cannot be written (write-protected, or in the hands of
            // another program) must not keep the mod from starting.
            bool savedOnSet = Config.SaveOnConfigSet;
            Config.SaveOnConfigSet = false;
            try { Settings.Bind(Config); }
            finally { Config.SaveOnConfigSet = savedOnSet; }
            try { Config.Save(); }
            catch (Exception e) { Logger.LogWarning("The config file could not be written: " + e.Message); }

            GameObject go = new GameObject("MouseAimFlight");
            DontDestroyOnLoad(go);
            go.hideFlags = HideFlags.HideAndDontSave;
            MouseAimController mc = go.AddComponent<MouseAimController>();
            mc.InstructorOn = Settings.EnabledOnStart.Value;
            MouseAimController.I = mc;

            Harmony harmony = new Harmony(PluginGuid);
            Type[] patches = { typeof(PlayerAxisControlsPatch), typeof(ChaseUpdatePatch), typeof(ChaseChangeStatePatch), typeof(CockpitUpdatePatch), typeof(SwitchStatePatch),
                               typeof(FlightHudUpdatePatch), typeof(CombatHudLateUpdatePatch), typeof(FuelGaugePatch), typeof(ThrottleGaugePatch), typeof(GlocPatch),
                               typeof(HudModeMessagePatch), typeof(HudModeSoundPatch), typeof(HudModeOptionsPatch), typeof(HitMarkerPatch), typeof(ThreatListPlacePatch),
                               typeof(WeaponSafetyPatch), typeof(NightVisionKeyPatch), typeof(PauseKeyPatch), typeof(MissileRangePatch),
                               typeof(LaserGuidedRangePatch), typeof(CockpitLaserGuidedRangePatch), typeof(GlideBombDisplayPatch) };
            int ok = 0;
            foreach (Type t in patches)
            {
                try
                {
                    harmony.CreateClassProcessor(t).Patch();
                    ok++;
                }
                catch (Exception e)
                {
                    Logger.LogError("Patch " + t.Name + " failed: " + e);
                }
            }
            Logger.LogInfo(PluginName + " " + PluginVersion + ": " + ok + "/" + patches.Length +
                           " patches applied. Flight control toggle: " + Settings.ToggleKey.Value + " (mouse aim on: " + mc.InstructorOn +
                           "), third-person view: " + Settings.ThirdPersonKey.Value + ", HUD layout: " + Settings.HudEditorKey.Value + ", flight record: " + Settings.RecorderKey.Value);
        }
    }
}
