// Patches.cs - Harmony hooks into the game.
//
// Written against game 0.35 (Unity 6); it does not load on older game versions.
//
//   PilotPlayerState.PlayerAxisControls  (FixedUpdate)  stock code reads keyboard/joystick into ControlInputs;
//       the postfix runs the instructor on top, before PilotPlayerState.FixedUpdateState calls
//       Aircraft.FilterInputs (fly-by-wire, auto trim all still apply to the result).
//   CameraChaseState.UpdateState          (LateUpdate)   replaced by the War Thunder style third-person camera,
//       only while that view is active; the game's own chase view is untouched otherwise.
//   CameraChaseState.ChangeState                          the game's Switch View key in the third-person view:
//       back to the cockpit (the camera manager reads the key and asks the current state for the next view).
//   CameraCockpitState.UpdateState        (LateUpdate)   stock head position, FOV and shake run; the postfix
//       turns the head along the aim.
//   CameraStateManager.SwitchState                        ends the third-person view when the game switches away,
//                                                         and gives the game its own HUD mode back first.
//   FlightHud.Update                                      keeps the HUD upright (and centred) in the third-person view,
//                                                         at the size set for it;
//                                                         the prefix places the third-person camera first.
//   PhysicalThreatDisplayOverlay.PlaceThreatList          the game's own panel sizes while the cockpit HUD copies the
//                                                         place of its missile list from them.
//   CombatHUD.LateUpdate                                  prefix: camera placed before the unit markers are drawn.
//   FuelGauge / ThrottleGauge                             readings kept upright with the upright HUD.
//   GLOC.SimulateGLOC                                     the cockpit's blackout effects in the third-person view.
//   GameplayUI.GameMessage, SoundManager.PlayInterfaceOneShot, HUDOptions.AutomaticToggle
//       muted only inside the mod's own HUD mode switch (MouseAimController.SetHudMode): no "HUD Mode" message,
//       no weapon-switch sound and no reset of the HUD options each time the third-person view is toggled.
//   PilotPlayerState.PlayerControls, GameplayUI.Update    while the HUD editor is open: no shot from any button, and Esc
//                                                         closes the editor instead of opening the pause menu.
//   NightVision.BlockToggle                               the night vision key works while the HUD editor is open.
//   CombatHUD.DisplayHit                                  transpiler: the classic HUD's gun hit marker and hit
//       sound, which the game gives in the cockpit view only, also in the mod's third-person view.
//   HUDMissileState.CalcWeaponRange                       prefix: the classic HUD's missile ranges for where the target is,
//                                                         its height above all, as on the cockpit HUD, and not for a target
//                                                         at sea level.
//   HUDLaserGuidedState.CalcWeaponRange,
//   PhysicalHUDLaserGuidedState.CalcWeaponRange           prefixes: the range of the laser-guided rockets is right from the
//                                                         moment the weapon or the view changes, on both HUDs.
//   CombatHUD.ShowWeaponStation                           transpiler: the gliding bombs get the missiles' display with the
//                                                         ranges on the classic HUD too, as on the cockpit HUD.
// The orbit camera (the game's Switch View, L) is not patched.
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace MouseAimFlight
{
    [HarmonyPatch(typeof(PilotPlayerState), "PlayerAxisControls")]
    internal static class PlayerAxisControlsPatch
    {
        private static bool joystickHeldOff;

        private static void Prefix(out bool __state, Pilot ___pilot)
        {
            __state = false;
            MouseAimController mc = MouseAimController.I;
            if (mc == null) return;
            try { mc.BeforeAxisControls(___pilot); }
            catch (Exception e) { mc.Fail("recorder", e); }
            if (mc.InstructorWanted() && PlayerSettings.virtualJoystickEnabled)
            {
                if (!joystickHeldOff)
                {
                    // First step of the override: fade the game's stick marker out (the cockpit HUD of game 0.35
                    // would otherwise keep it frozen at its last position).
                    joystickHeldOff = true;
                    try
                    {
                        FlightHud hud = SceneSingleton<FlightHud>.i;
                        if (hud != null) hud.SetVirtualJoystick(Vector3.zero);
                    }
                    catch (Exception) { }
                }
                // The game's virtual joystick would turn the mouse into stick input; keep it out for this call.
                PlayerSettings.virtualJoystickEnabled = false;
                __state = true;
            }
            else joystickHeldOff = false;
        }

        private static void Postfix(Pilot ___pilot, float ___pilotStrength)
        {
            MouseAimController mc = MouseAimController.I;
            if (mc == null) return;
            try { mc.FixedStep(___pilot, ___pilotStrength); }
            catch (Exception e) { mc.Fail("instructor", e); }
        }

        private static void Finalizer(bool __state)
        {
            if (__state) PlayerSettings.virtualJoystickEnabled = true;
        }
    }

    [HarmonyPatch(typeof(CameraChaseState), "UpdateState")]
    internal static class ChaseUpdatePatch
    {
        private static bool Prefix(CameraStateManager cam, int ___layerMask)
        {
            MouseAimController mc = MouseAimController.I;
            if (mc == null) return true;
            try { return !mc.DriveWtView(cam, ___layerMask); }
            catch (Exception e)
            {
                mc.Fail("third-person camera", e);
                return true;
            }
        }
    }

    // Game 0.35: CameraStateManager.LateUpdate reads the Switch View key (tap) and calls ChangeState on the current
    // camera state before that state's UpdateState. The stock chase state would go on to the fly-by camera.
    [HarmonyPatch(typeof(CameraChaseState), "ChangeState")]
    internal static class ChaseChangeStatePatch
    {
        private static bool Prefix(CameraStateManager cam)
        {
            MouseAimController mc = MouseAimController.I;
            if (mc == null) return true;
            try { return !mc.SwitchViewFromWtView(cam); }
            catch (Exception e)
            {
                mc.Fail("third-person view switch", e);
                return true;
            }
        }
    }

    [HarmonyPatch(typeof(CameraCockpitState), "UpdateState")]
    internal static class CockpitUpdatePatch
    {
        private static void Postfix(CameraStateManager cam, ref float ___panView, ref float ___tiltView)
        {
            MouseAimController mc = MouseAimController.I;
            if (mc == null) return;
            try
            {
                // Keep the stock head-look at rest so the view eases back to straight ahead when mouse aim stops.
                if (mc.DriveFirstPerson(cam))
                {
                    ___panView = 0f;
                    ___tiltView = 0f;
                }
            }
            catch (Exception e) { mc.Fail("first-person camera", e); }
        }
    }

    [HarmonyPatch(typeof(FlightHud), "Update")]
    internal static class FlightHudUpdatePatch
    {
        // The flight path marker and the nose position are worked out from the camera here: place it first.
        private static void Prefix()
        {
            MouseAimController mc = MouseAimController.I;
            if (mc == null) return;
            try { mc.EarlyCamera(); }
            catch (Exception e) { mc.Fail("third-person camera (early)", e); }
        }

        private static void Postfix(FlightHud __instance, Transform ___HUDCenter, UnityEngine.UI.RawImage ___compass, GameObject ___pitchCompassCenter)
        {
            MouseAimController mc = MouseAimController.I;
            if (mc == null) return;
            try { mc.AdjustHud(__instance, ___HUDCenter, ___compass, ___pitchCompassCenter); }
            catch (Exception e) { mc.Fail("HUD layout", e); }
        }
    }

    // The cockpit HUD lists incoming missiles where the classic HUD does: just above the minimap, in the minimap's panel.
    // It works that place out once at the start and each time options are applied (the settings menu does so whenever it
    // is closed), in every view. With the panel at the third-person view's size the list would sit too low or too high in
    // the cockpit from then on.
    [HarmonyPatch(typeof(NuclearOption.PhysicalHUD.PhysicalThreatDisplayOverlay), "PlaceThreatList")]
    internal static class ThreatListPlacePatch
    {
        private static void Prefix() { Panels(true); }

        private static void Finalizer() { Panels(false); }

        private static void Panels(bool gameSize)
        {
            MouseAimController mc = MouseAimController.I;
            if (mc == null) return;
            try { mc.PanelsForGame(gameSize); }
            catch (Exception e) { mc.Fail("HUD panel size", e); }
        }
    }

    // Unit markers, weapon symbols: placed from the camera in CombatHUD.LateUpdate, which may run before the camera
    // manager's LateUpdate moves the camera.
    [HarmonyPatch(typeof(CombatHUD), "LateUpdate")]
    internal static class CombatHudLateUpdatePatch
    {
        private static void Prefix()
        {
            MouseAimController mc = MouseAimController.I;
            if (mc == null) return;
            try { mc.EarlyCamera(); }
            catch (Exception e) { mc.Fail("third-person camera (early)", e); }
        }
    }

    [HarmonyPatch(typeof(FuelGauge), "UpdateFuelGauge")]
    internal static class FuelGaugePatch
    {
        private static void Postfix(FuelGauge __instance)
        {
            MouseAimController mc = MouseAimController.I;
            if (mc == null) return;
            try { mc.UprightGaugeText(__instance, true); }
            catch (Exception e) { mc.Fail("fuel gauge", e); }
        }
    }

    [HarmonyPatch(typeof(ThrottleGauge), "UpdateThrottleDisplay")]
    internal static class ThrottleGaugePatch
    {
        private static void Postfix(ThrottleGauge __instance)
        {
            MouseAimController mc = MouseAimController.I;
            if (mc == null) return;
            try { mc.UprightGaugeText(__instance, false); }
            catch (Exception e) { mc.Fail("throttle gauge", e); }
        }
    }

    // The game draws the blackout only in cockpit camera mode: let it believe so for this call in the F5 view.
    [HarmonyPatch(typeof(GLOC), "SimulateGLOC")]
    internal static class GlocPatch
    {
        private static void Prefix(out int __state)
        {
            __state = -1;
            MouseAimController mc = MouseAimController.I;
            if (mc == null || !mc.GEffectsInView()) return;
            __state = (int)CameraStateManager.cameraMode;
            CameraStateManager.cameraMode = CameraMode.cockpit;
        }

        private static void Finalizer(int __state)
        {
            if (__state >= 0) CameraStateManager.cameraMode = (CameraMode)__state;
        }
    }

    [HarmonyPatch(typeof(CameraStateManager), "SwitchState")]
    internal static class SwitchStatePatch
    {
        private static void Prefix(CameraStateManager __instance, CameraBaseState state)
        {
            MouseAimController mc = MouseAimController.I;
            if (mc == null) return;
            try { mc.BeforeCameraSwitch(__instance, state); }
            catch (Exception e) { mc.Fail("camera switch", e); }
        }

        private static void Postfix(CameraStateManager __instance)
        {
            MouseAimController mc = MouseAimController.I;
            if (mc != null) mc.OnCameraSwitched(__instance);
        }
    }

    // The three side effects of HUDModeManager.SetMode that are not wanted when the mod switches the HUD mode for
    // its third-person view. Each runs normally at every other time.
    [HarmonyPatch(typeof(GameplayUI), "GameMessage", new Type[] { typeof(string) })]
    internal static class HudModeMessagePatch
    {
        private static bool Prefix() { return !MouseAimController.SwitchingHudMode; }
    }

    [HarmonyPatch(typeof(SoundManager), "PlayInterfaceOneShot")]
    internal static class HudModeSoundPatch
    {
        private static bool Prefix() { return !MouseAimController.SwitchingHudMode; }
    }

    [HarmonyPatch(typeof(HUDOptions), "AutomaticToggle")]
    internal static class HudModeOptionsPatch
    {
        private static bool Prefix() { return !MouseAimController.SwitchingHudMode; }
    }

    // PilotPlayerState.PlayerControls fires on
    //     GetButton("Fire") && !(PlayerSettings.menuWeaponSafety && Cursor.visible)
    // The setting ("weapon safety in menus") is the player's; while the HUD is arranged it counts as on. Nothing else in
    // this method reads it, and nothing else in flight.
    [HarmonyPatch(typeof(PilotPlayerState), "PlayerControls")]
    internal static class WeaponSafetyPatch
    {
        private static void Prefix(out bool __state)
        {
            MouseAimController mc = MouseAimController.I;
            __state = mc != null && mc.EditorHoldsMouse && !PlayerSettings.menuWeaponSafety;
            if (__state) PlayerSettings.menuWeaponSafety = true;
        }

        private static void Finalizer(bool __state)
        {
            if (__state) PlayerSettings.menuWeaponSafety = false;
        }
    }

    // NightVision.Update switches on GetButtonDown("Night Vis") && !BlockToggle().
    [HarmonyPatch(typeof(NightVision), "BlockToggle")]
    internal static class NightVisionKeyPatch
    {
        private static void Postfix(ref bool __result)
        {
            MouseAimController mc = MouseAimController.I;
            if (!__result || mc == null) return;
            try { if (mc.NightVisionKeyWorks) __result = false; }
            catch (Exception e) { mc.Fail("HUD editor", e); }
        }
    }

    [HarmonyPatch(typeof(GameplayUI), "Update")]
    internal static class PauseKeyPatch
    {
        private static bool Prefix()
        {
            MouseAimController mc = MouseAimController.I;
            if (mc == null) return true;
            try { return !mc.PauseKeyClosesEditor(); }
            catch (Exception e)
            {
                mc.Fail("HUD editor", e);
                return true;
            }
        }
    }

    // CombatHUD.DisplayHit - a bullet of the player's aircraft hit a unit: the classic HUD shows a hit marker on
    // the spot and plays the hit sound. It starts with
    //     if (cameraManager.currentState != cameraManager.cockpitState) return;
    // so an outside view gets neither (the cockpit HUD's own DisplayHit has no such test, but the third-person view
    // runs on the classic HUD). The comparison is replaced by a call to InHitMarkerView, which is also true in the
    // mod's third-person view; everything after it - the unit filter, the marker, the sound, the game's "show hit
    // markers" setting before it - is the game's own code. Any other outside view stays as it is.
    [HarmonyPatch(typeof(CombatHUD), "DisplayHit")]
    internal static class HitMarkerPatch
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> code = new List<CodeInstruction>(instructions);
            FieldInfo cockpit = AccessTools.Field(typeof(CameraStateManager), "cockpitState");
            MethodInfo test = AccessTools.Method(typeof(HitMarkerPatch), "InHitMarkerView");
            int at = -1, found = 0;
            for (int i = 1; i < code.Count; i++)
            {
                if (code[i - 1].opcode != OpCodes.Ldfld || !Equals(code[i - 1].operand, cockpit)) continue;
                if (code[i].opcode != OpCodes.Bne_Un && code[i].opcode != OpCodes.Bne_Un_S) continue;
                at = i;
                found++;
            }
            if (cockpit == null || test == null || found != 1)
            {
                // a game version with another DisplayHit: left alone (no hit markers in the third-person view)
                if (MouseAimController.Log != null)
                    MouseAimController.Log.LogWarning("CombatHUD.DisplayHit has changed (camera test found " + found + " times): hit markers stay cockpit-only.");
                return code;
            }
            // "bne.un L" (leave when the two differ) becomes "call InHitMarkerView; brfalse L"
            object leave = code[at].operand;
            code[at].opcode = OpCodes.Call;
            code[at].operand = test;
            code.Insert(at + 1, new CodeInstruction(OpCodes.Brfalse, leave));
            return code;
        }

        /// <summary>The game's own test (cockpit view), or the mod's third-person view.</summary>
        public static bool InHitMarkerView(CameraBaseState current, CameraCockpitState cockpit)
        {
            if ((object)current == (object)cockpit) return true;
            MouseAimController mc = MouseAimController.I;
            try { return mc != null && mc.HitMarkersInView(); }
            catch (Exception) { return false; }
        }
    }

    // HUDMissileState.CalcWeaponRange - a missile's greatest range and no-escape range on the classic HUD, once a second, by
    //     Missile.CalcRange(own speed, own height, height of the target, its distance, its speed, out no-escape range)
    // The height of the target is that of the field knownPos, which nothing ever fills in on this HUD: every target counted as
    // being at sea level, and with one high up "MAX", "NEZ", "OUT OF RANGE" and "SHOOT" were not those of the cockpit. The
    // distance is filled in only later in the frame: after each change of weapon or view the first second was for a target
    // 0 m away. The cockpit HUD's PhysicalHUDMissileState notes where the farthest target is, and the distances, before it
    // works out the same formula. Here that is done for the classic HUD, and the rest is the game's own code. (The game itself
    // never shows the classic HUD in version 0.35; the mod's third-person view does.) The fields are the game's:
    // lastWeaponRangeCalc is the time of the last calculation, and the method is called in every frame.
    [HarmonyPatch(typeof(HUDMissileState), "CalcWeaponRange")]
    internal static class MissileRangePatch
    {
        private static void Prefix(List<Unit> ___targetList, Aircraft ___aircraft, float ___lastWeaponRangeCalc,
                                   ref GlobalPosition ___knownPos, ref float ___maxTargetDist, ref float ___minTargetDist)
        {
            if (Time.timeSinceLevelLoad - ___lastWeaponRangeCalc < 1f || ___targetList == null || ___aircraft == null) return;
            FactionHQ side = ___aircraft.NetworkHQ;
            if (side == null) return;
            GlobalPosition own = GlobalPositionExtensions.GlobalPosition(___aircraft);
            float farthest = 0f, nearest = float.MaxValue;
            foreach (Unit target in ___targetList)
            {
                GlobalPosition at;
                if (target == null || !side.TryGetKnownPosition(target, out at)) continue;
                float distance = FastMath.Distance(at, own);
                if (distance > farthest)
                {
                    farthest = distance;
                    ___knownPos = at;
                }
                nearest = Mathf.Min(nearest, distance);
            }
            if (farthest <= 0f) return;
            ___maxTargetDist = farthest;
            ___minTargetDist = nearest;
        }
    }

    // HUDLaserGuidedState.CalcWeaponRange - the same for the laser-guided rockets. This one knows where the target (the first
    // one) is, but not how far away, before the second calculation, and the number shown then follows by 1 km/s at most: after
    // each change of weapon or view it stood up to a third too high and took seconds to come down.
    // PhysicalHUDLaserGuidedState.CalcWeaponRange - the game's cockpit HUD does just the same. It is put right too, or the two
    // views would show different ranges in those seconds.
    [HarmonyPatch(typeof(HUDLaserGuidedState), "CalcWeaponRange")]
    internal static class LaserGuidedRangePatch
    {
        private static void Prefix(List<Unit> ___targetList, Aircraft ___aircraft, float ___lastWeaponRangeCalc, ref float ___targetDist)
        {
            NoteDistance(___targetList, ___aircraft, ___lastWeaponRangeCalc, ref ___targetDist);
        }

        internal static void NoteDistance(List<Unit> targets, Aircraft aircraft, float lastCalculation, ref float distance)
        {
            if (Time.timeSinceLevelLoad - lastCalculation < 1f || targets == null || targets.Count == 0 || targets[0] == null || aircraft == null) return;
            FactionHQ side = aircraft.NetworkHQ;
            GlobalPosition at;
            if (side != null && side.TryGetKnownPosition(targets[0], out at))
                distance = FastMath.Distance(at, GlobalPositionExtensions.GlobalPosition(aircraft));
        }
    }

    [HarmonyPatch(typeof(NuclearOption.PhysicalHUD.PhysicalHUDLaserGuidedState), "CalcWeaponRange")]
    internal static class CockpitLaserGuidedRangePatch
    {
        private static void Prefix(List<Unit> ___targetList, Aircraft __0, float ___lastWeaponRangeCalc, ref float ___targetDist)
        {
            LaserGuidedRangePatch.NoteDistance(___targetList, __0, ___lastWeaponRangeCalc, ref ___targetDist);
        }
    }

    // CombatHUD.ShowWeaponStation - the classic HUD chooses the display for a weapon by the marks of its WeaponInfo and does
    // not know one of them: glideBomb, the gliding bombs (PAB-80LR, PAB-250LR, GBM-500LR) have no other. They got no display at
    // all, no ranges and no "OUT OF RANGE". The cockpit HUD gives them that of the missiles (PhysicalHUDRoot.
    // GetReticlePrefabForStation: missile || glideBomb): so the classic HUD's own test, which reads WeaponInfo.missile once,
    // asks HasMissileDisplay instead.
    [HarmonyPatch(typeof(CombatHUD), "ShowWeaponStation")]
    internal static class GlideBombDisplayPatch
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> code = new List<CodeInstruction>(instructions);
            FieldInfo missile = AccessTools.Field(typeof(WeaponInfo), "missile");
            FieldInfo glideBomb = AccessTools.Field(typeof(WeaponInfo), "glideBomb");
            MethodInfo test = AccessTools.Method(typeof(GlideBombDisplayPatch), "HasMissileDisplay");
            int at = -1, found = 0;
            for (int i = 0; i < code.Count; i++)
            {
                if (code[i].opcode != OpCodes.Ldfld || !Equals(code[i].operand, missile)) continue;
                at = i;
                found++;
            }
            if (missile == null || glideBomb == null || test == null || found != 1)
            {
                // a game version with another ShowWeaponStation: left alone
                if (MouseAimController.Log != null)
                    MouseAimController.Log.LogWarning("CombatHUD.ShowWeaponStation has changed (missile test found " + found + " times): gliding bombs may have no ranges in the third-person view.");
                return code;
            }
            code[at].opcode = OpCodes.Call;
            code[at].operand = test;
            return code;
        }

        /// <summary>The cockpit HUD's own test for the display with the ranges.</summary>
        public static bool HasMissileDisplay(WeaponInfo weapon) { return weapon.missile || weapon.glideBomb; }
    }
}
