// MafProbe - the "VORTEX RING STATE" warning of the rotorcraft on the classic HUD (run-ingame.ps1 -Vortex).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using NuclearOption.PhysicalHUD;
using UnityEngine;

namespace MafProbe
{
    public sealed partial class MafProbePlugin
    {
        private bool vortexCheck;
        private float forceVortex = -1f;        // the vortex strength every rotor is held at, below 0: left alone
        private bool brakeAlong;                // the helicopter loses its speed along the ground, at 0.8 g (all at once kills the pilot, and the view changes)

        private static float Num(object o, string field) { return Convert.ToSingle(AccessTools.Field(o.GetType(), field).GetValue(o)); }

        private void HoldVortex()
        {
            if (brakeAlong && aircraft != null && aircraft.CockpitRB() != null)
            {
                Vector3 less = Vector3.ClampMagnitude(Vector3.ProjectOnPlane(aircraft.CockpitRB().linearVelocity, Vector3.up), 8f * Time.fixedDeltaTime);
                HashSet<Rigidbody> bodies = new HashSet<Rigidbody>();
                foreach (UnitPart p in aircraft.partLookup)
                    if (p != null && p.rb != null && bodies.Add(p.rb)) p.rb.linearVelocity -= less;
            }
            if (forceVortex < 0f || aircraft == null) return;
            foreach (UnitPart p in aircraft.partLookup)
            {
                RotorShaft r = p != null ? p.GetComponent<RotorShaft>() : null;
                if (r != null) AccessTools.Field(typeof(RotorShaft), "VRSSmoothed").SetValue(r, forceVortex);
            }
        }

        /// <summary>Is a text with this word drawn on the screen (its object active, its canvas on)?</summary>
        private static string Texts(string word)
        {
            string s = "";
            foreach (TMPro.TMP_Text t in Resources.FindObjectsOfTypeAll<TMPro.TMP_Text>())
            {
                if (t == null || t.gameObject.scene.name == null || t.text == null || t.text.IndexOf(word, StringComparison.OrdinalIgnoreCase) < 0) continue;
                Canvas c = t.canvas;
                bool drawn = t.isActiveAndEnabled && (c == null || c.enabled) && t.color.a > 0.01f && t.canvasRenderer != null && !t.canvasRenderer.cull && t.canvasRenderer.GetInheritedAlpha() > 0.01f;
                s += " [" + (drawn ? "ON  " : "off ") + HierarchyPath(t.transform) + "]";
            }
            return s.Length > 0 ? s : " none";
        }

        private void Vortex(string tag)
        {
            HUDAppManager m = SceneSingleton<HUDAppManager>.i;
            HUDModeManager hm = SceneSingleton<HUDModeManager>.i;
            HUDApp[] listed = m != null ? AccessTools.Field(typeof(HUDAppManager), "apps").GetValue(m) as HUDApp[] : null;
            string s = "vortex, " + tag + ": mode=" + (hm != null ? hm.CurrentMode.ToString() : "?");
            if (m != null)
                foreach (VRSWarning w in m.GetComponentsInChildren<VRSWarning>(true))
                {
                    GameObject o = AccessTools.Field(typeof(VRSWarning), "warningObject").GetValue(w) as GameObject;
                    AudioSource a = AccessTools.Field(typeof(VRSWarning), "warningSource").GetValue(w) as AudioSource;
                    IList rotors = AccessTools.Field(typeof(VRSWarning), "sources").GetValue(w) as IList;
                    s += " | " + HierarchyPath(w.transform) + " listed=" + (listed != null && Array.IndexOf(listed, w) >= 0) + " self=" + w.gameObject.activeSelf + " shown=" + w.gameObject.activeInHierarchy +
                         " warningObject=" + (o == null ? "null" : (o == w.gameObject ? "ITSELF" : HierarchyPath(o.transform)) + " self=" + o.activeSelf + " shown=" + o.activeInHierarchy) +
                         " inVRS=" + AccessTools.Field(typeof(VRSWarning), "inVRS").GetValue(w) +
                         " factor=" + Num(w, "VRSFactor").ToString("0.000", CultureInfo.InvariantCulture) + " threshold=" + Num(w, "warningThreshold").ToString("0.000", CultureInfo.InvariantCulture) +
                         " rotors=" + (rotors == null ? "null" : rotors.Count.ToString()) + " sound=" + (a == null ? "null" : a.isPlaying.ToString());
                }
            foreach (RotorShaft r in aircraft.GetComponentsInChildren<RotorShaft>(true)) s += " " + r.name + "=" + r.GetVRSFactor().ToString("0.000", CultureInfo.InvariantCulture);
            Vector3 v = aircraft.CockpitRB() != null ? aircraft.CockpitRB().linearVelocity : Vector3.zero;
            s += " climb=" + v.y.ToString("0.0", CultureInfo.InvariantCulture) + " along=" + new Vector2(v.x, v.z).magnitude.ToString("0.0", CultureInfo.InvariantCulture) + " height=" + aircraft.radarAlt.ToString("0", CultureInfo.InvariantCulture);
            Msg(s);
            Msg("   texts:" + Texts("vortex"));
        }

        /// <summary>Which aircraft have the warning, and is it an object of its own or the block itself?</summary>
        private void VortexPrefabs()
        {
            foreach (AircraftDefinition d in Resources.FindObjectsOfTypeAll<AircraftDefinition>())
            {
                GameObject p = d != null && d.aircraftParameters != null ? d.aircraftParameters.HUDExtras : null;
                if (p == null) continue;
                HUDAppManager pm = p.GetComponent<HUDAppManager>();
                HUDApp[] listed = pm != null ? AccessTools.Field(typeof(HUDAppManager), "apps").GetValue(pm) as HUDApp[] : null;
                foreach (HUDApp w in p.GetComponentsInChildren<HUDApp>(true))
                {
                    if (!(w is VRSWarning) && !(w is RPMGauge)) continue;
                    GameObject o = AccessTools.Field(w.GetType(), "warningObject").GetValue(w) as GameObject;
                    Msg("prefab " + (d.unitPrefab != null ? d.unitPrefab.name : d.name) + ": " + w.GetType().Name + " on " + HierarchyPath(w.transform) + " self=" + w.gameObject.activeSelf +
                        " listed=" + (listed == null ? "no list" : (Array.IndexOf(listed, w) >= 0).ToString()) +
                        " warningObject=" + (o == null ? "null" : (o == w.gameObject ? "ITSELF" : HierarchyPath(o.transform)) + " self=" + o.activeSelf) +
                        " threshold=" + Num(w, "warningThreshold").ToString("0.000", CultureInfo.InvariantCulture));
                }
            }
        }

        private VRSWarning ClassicWarning { get { HUDAppManager m = SceneSingleton<HUDAppManager>.i; return m != null ? m.GetComponentInChildren<VRSWarning>(true) : null; } }

        /// <summary>For a while, every frame: how long is the warning on, how long did its sound play, and are there moments of the wrong kind?</summary>
        private IEnumerator WarningIs(bool wanted, float settle, float seconds, string when)
        {
            VRSWarning w = ClassicWarning;
            AudioSource a = AccessTools.Field(typeof(VRSWarning), "warningSource").GetValue(w) as AudioSource;
            float from = Time.time;
            int frames = 0, on = 0, heard = 0;
            while (Time.time < from + settle + seconds)
            {
                yield return null;
                if (a != null && a.isPlaying) heard++;
                if (Time.time < from + settle) continue;
                frames++;
                if (w != null && w.gameObject.activeInHierarchy) on++;
            }
            // (the sound is a short one, when the warning comes on)
            Check(frames > 5 && on == (wanted ? frames : 0) && heard > 0 == wanted, when + ": the warning is on in " + on + " of " + frames + " frames (its sound was heard in " + heard + ")");
            Vortex(when);
        }

        private AudioSource CockpitRotorAlarm()
        {
            PhysicalHUDAppManager m = SceneSingleton<PhysicalHUDAppManager>.i;
            PhysicalRPMGauge g = m != null ? m.GetComponentInChildren<PhysicalRPMGauge>(true) : null;
            return g != null ? AccessTools.Field(typeof(PhysicalRPMGauge), "rpmWarningSource").GetValue(g) as AudioSource : null;
        }

        private IEnumerator VortexScenario(CameraStateManager cam)
        {
            VortexPrefabs();
            Vector3 ahead = Vector3.ProjectOnPlane(aircraft.cockpit.xform.forward, Vector3.up).normalized;
            SetF("AimDir", ahead);
            SetF("LookDir", ahead);
            SetF("InstructorOn", true);
            yield return Wait(3f);
            Vortex("cockpit");
            yield return Shot("cockpit");
            if (ClassicWarning == null) { Msg("this aircraft has no such warning"); yield break; }
            IEnumerator w;

            // the rotor speed alarm of the cockpit, sounding when the view changes
            PhysicalHUDAppManager pm = SceneSingleton<PhysicalHUDAppManager>.i;
            PhysicalRPMGauge gauge = pm != null ? pm.GetComponentInChildren<PhysicalRPMGauge>(true) : null;
            AudioSource alarm = CockpitRotorAlarm();
            if (gauge != null && alarm != null)
            {
                FieldInfo least = AccessTools.Field(typeof(PhysicalRPMGauge), "rpmWarningThreshold");
                float usual = (float)least.GetValue(gauge);
                least.SetValue(gauge, 1e5f);
                yield return Wait(0.5f);
                bool before = alarm.isPlaying;
                least.SetValue(gauge, usual);
                Call("EnterWtView", cam, aircraft);
                yield return Wait(1f);
                Check(before && !alarm.isPlaying, "the cockpit's rotor speed alarm: " + (before ? "on" : "off") + " before the change to F5, " + (alarm.isPlaying ? "still on" : "off") + " after it (threshold " + Num(gauge, "rpmWarningThreshold").ToString("0") + ")");
                // the game's settings are closed within the view: the cockpit's gauge is updated once
                least.SetValue(gauge, 1e5f);
                PlayerSettings.ApplyPrefs();
                bool again = alarm.isPlaying;
                least.SetValue(gauge, usual);
                yield return Wait(0.5f);
                Check(again && !alarm.isPlaying, "the game's settings closed in F5: the cockpit's alarm is " + (again ? "on" : "off") + " at once, " + (alarm.isPlaying ? "still on" : "off") + " half a second later");
                Call("ExitWtView", cam, F("returnState"));
                yield return Wait(1f);
                Check(!alarm.isPlaying, "and it is " + (alarm.isPlaying ? "on" : "off") + " back in the cockpit");
            }
            else Msg("no rotor speed gauge on the cockpit HUD");

            Call("EnterWtView", cam, aircraft);
            w = WarningIs(false, 0f, 3f, "F5, no vortex ring");
            while (w.MoveNext()) yield return w.Current;
            yield return Shot("f5");
            for (int i = 0; i < 2; i++)
            {
                forceVortex = 0.9f;
                w = WarningIs(true, 0.3f, 1.5f, "F5, rotors held in a vortex ring" + (i > 0 ? " again" : ""));
                while (w.MoveNext()) yield return w.Current;
                if (i == 0) yield return Shot("f5_vortex");
                forceVortex = 0f;
                w = WarningIs(false, 0.3f, 1f, "F5, vortex ring over" + (i > 0 ? " again" : ""));
                while (w.MoveNext()) yield return w.Current;
                if (i == 0) yield return Shot("f5_vortex_over");
            }
            // moved with the rotor speed in the editor
            RectTransform text = ClassicWarning.transform as RectTransform;
            {
                string usual = Convert.ToString(Cfg("ThirdPersonHudArrangement").BoxedValue, CultureInfo.InvariantCulture);
                Vector3 at = text.position;
                SetCfg("ThirdPersonHudArrangement", "rotor 100 -60");
                yield return Wait(0.5f);
                forceVortex = 0.9f;
                w = WarningIs(true, 0.3f, 0.5f, "F5, moved, in a vortex ring");
                while (w.MoveNext()) yield return w.Current;
                float unit = text.GetComponentInParent<Canvas>().rootCanvas.transform.lossyScale.x;
                Vector2 way = (text.position - at) / Mathf.Max(1e-3f, unit);
                Check((way - new Vector2(100f, -60f)).magnitude < 2f, "the warning moved with its frame: by " + Vec(way) + ", asked for (100, -60)");
                yield return Shot("f5_vortex_moved");
                forceVortex = 0f;
                SetCfg("ThirdPersonHudArrangement", usual);
                yield return Wait(0.5f);
            }
            forceVortex = 0.9f;
            yield return Wait(0.5f);
            Call("ExitWtView", cam, F("returnState"));
            yield return Wait(1.5f);
            Vortex("cockpit, still in it");
            Check(!ClassicWarning.gameObject.activeInHierarchy, "the classic warning is off in the cockpit");
            yield return Shot("cockpit_vortex");
            Call("EnterWtView", cam, aircraft);
            w = WarningIs(true, 0.1f, 1f, "F5 again, still in it");
            while (w.MoveNext()) yield return w.Current;
            forceVortex = 0f;
            w = WarningIs(false, 0.3f, 1f, "F5, over again");
            while (w.MoveNext()) yield return w.Current;
            Call("ExitWtView", cam, F("returnState"));
            yield return Wait(1f);
            Vortex("cockpit at the end");
            forceVortex = -1f;

            // a real one: hardly any speed along the ground, and down on little power
            Call("EnterWtView", cam, aircraft);
            brakeAlong = closeThrottle = true;
            bool ring = false, shown = false, viewed = true;
            float strongest = 0f;
            for (float from = Time.time; Time.time < from + 25f && aircraft != null && aircraft.radarAlt > 60f && !(shown && Time.time > from + 12f); )
            {
                yield return null;
                float factor = 0f;
                int n = 0;
                foreach (UnitPart p in aircraft.partLookup)
                {
                    RotorShaft r = p != null ? p.GetComponent<RotorShaft>() : null;
                    if (r == null) continue;
                    factor += r.GetVRSFactor();
                    n++;
                }
                strongest = Mathf.Max(strongest, n > 0 ? factor / n : 0f);
                viewed &= F("WtView") is bool && (bool)F("WtView");
                bool on = ClassicWarning != null && ClassicWarning.gameObject.activeInHierarchy;
                if (on && !shown) { shown = true; Vortex("F5, sinking"); yield return Shot("f5_sinking"); }
                ring |= n > 0 && factor / n > 0.1f;
            }
            brakeAlong = closeThrottle = false;
            Check(viewed, "the F5 view " + (viewed ? "stayed on" : "went off") + " while the helicopter was sinking");
            if (ring) Check(shown, "a real vortex ring (strength up to " + Num(strongest) + "): the warning " + (shown ? "came on" : "stayed off"));
            else Msg("no real vortex ring: strength only up to " + Num(strongest) + (shown ? ", and yet the warning came on" : ""));
            if (!ring && shown) Check(false, "the warning came on without a vortex ring");
            Msg(State("end of the vortex checks"));
            Msg("health at the end: " + Health());
            SetF("InstructorOn", false);
        }
    }
}
