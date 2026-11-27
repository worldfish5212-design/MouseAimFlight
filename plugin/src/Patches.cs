// Patches.cs - Harmony hooks into the game.
//
//   PilotPlayerState.PlayerAxisControls  (FixedUpdate)  stock code reads keyboard/joystick into ControlInputs;
//       the postfix runs the instructor on top, before PilotPlayerState.FixedUpdateState calls
//       Aircraft.FilterInputs (relaxed stability, fly-by-wire, auto trim all still apply to the result).
//   CameraChaseState.UpdateState          (LateUpdate)   replaced by the War Thunder style third-person camera,
//       only while that view is active; the game's own chase view is untouched otherwise.
//   CameraCockpitState.UpdateState        (LateUpdate)   stock head position, FOV and shake run; the postfix
//       turns the head along the aim.
//   CameraStateManager.SwitchState                        ends the third-person view when the game switches away.
//   FlightHud.Update                                      keeps the HUD upright (and centred) in the third-person view;
//                                                         the prefix places the third-person camera first.
//   CombatHUD.LateUpdate                                  prefix: camera placed before the unit markers are drawn.
//   FuelGauge / ThrottleGauge                             readings kept upright with the upright HUD.
//   GLOC.SimulateGLOC                                     the cockpit's blackout effects in the third-person view.
// The orbit camera (the game's Switch View, L) is not patched.
using System;
using HarmonyLib;
using UnityEngine;

namespace MouseAimFlight
{
    [HarmonyPatch(typeof(PilotPlayerState), "PlayerAxisControls")]
    internal static class PlayerAxisControlsPatch
    {
        private static void Prefix(out bool __state, Pilot ___pilot)
        {
            __state = false;
            MouseAimController mc = MouseAimController.I;
            if (mc == null) return;
            try { mc.BeforeAxisControls(___pilot); }
            catch (Exception e) { mc.Fail("recorder", e); }
            if (mc.InstructorWanted() && PlayerSettings.virtualJoystickEnabled)
            {
                // The game's virtual joystick would turn the mouse into stick input; keep it out for this call.
                PlayerSettings.virtualJoystickEnabled = false;
                __state = true;
            }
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

        private static void Postfix(FlightHud __instance, Transform ___HUDCenter, GameObject ___pitchCompassCenter)
        {
            MouseAimController mc = MouseAimController.I;
            if (mc == null) return;
            try { mc.AdjustHud(__instance, ___HUDCenter, ___pitchCompassCenter); }
            catch (Exception e) { mc.Fail("HUD layout", e); }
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
        private static void Postfix(CameraStateManager __instance, CameraBaseState state)
        {
            MouseAimController mc = MouseAimController.I;
            if (mc != null) mc.OnCameraSwitched(__instance, state);
        }
    }
}
