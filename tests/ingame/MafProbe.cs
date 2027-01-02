// MafProbe - in-game smoke test for Mouse Aim Flight (run by run-ingame.ps1, never shipped).
//
// Inert unless a file RUN_TEST.flag sits next to the DLL (first line: output folder, further lines: key=value).
// Hosts nothing itself: the script starts the game straight into a mission; the probe then joins the first
// faction, spawns an aircraft in the air for the local player and walks through the mod's features, logging
// what the game and the mod report at each step and saving screenshots. It reaches the mod through reflection
// only, so it tests the shipped DLL as it is.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using NuclearOption.Networking;
using NuclearOption.PhysicalHUD;
using NuclearOption.SavedMission;
using UnityEngine;
using UnityEngine.EventSystems;

namespace MafProbe
{
    [BepInPlugin("mouseaim.flight.probe", "MAF Probe", "1.0.0")]
    [BepInDependency("mouseaim.flight.instructor")]
    public sealed partial class MafProbePlugin : BaseUnityPlugin
    {
        private string outDir;
        private string wantAircraft = "Multirole1";
        private float altitude = 2500f, speed = 220f, stockSeconds = 0f, throttle = -1f;
        private bool ground, hudCheck, sizeCheck, layoutCheck, holdCheck, hillCheck, realMouse, hitBurst;
        private int screenHeight;       // 0: as the player's settings have it
        private StreamWriter log;
        private int exceptions;
        private Type mcType, settingsType;
        private Aircraft aircraft;
        private bool holdThrottle, closeThrottle;
        private bool keepSpeed;         // the throttle keeps the speed given instead of its own value
        private float throttleTrim = 0.25f;
        private int shot;

        private void Awake()
        {
            string flag = Path.Combine(Path.GetDirectoryName(Info.Location), "RUN_TEST.flag");
            if (!File.Exists(flag))
            {
                Logger.LogInfo("MafProbe is inactive (no RUN_TEST.flag next to the DLL).");
                return;
            }
            string[] lines = File.ReadAllLines(flag);
            outDir = lines[0].Trim();
            for (int i = 1; i < lines.Length; i++)
            {
                string[] kv = lines[i].Split(new char[] { '=' }, 2);
                if (kv.Length != 2) continue;
                string k = kv[0].Trim(), v = kv[1].Trim();
                if (k == "aircraft") wantAircraft = v;
                else if (k == "altitude") altitude = float.Parse(v, CultureInfo.InvariantCulture);
                else if (k == "speed") speed = float.Parse(v, CultureInfo.InvariantCulture);
                else if (k == "stockSeconds") stockSeconds = float.Parse(v, CultureInfo.InvariantCulture);
                else if (k == "throttle") throttle = float.Parse(v, CultureInfo.InvariantCulture);
                else if (k == "keepSpeed") keepSpeed = v == "1";
                else if (k == "ground") ground = v == "1";
                else if (k == "hud") hudCheck = v == "1";
                else if (k == "size") sizeCheck = v == "1";
                else if (k == "vortex") vortexCheck = v == "1";
                else if (k == "outline") outlineCheck = v == "1";
                else if (k == "low") lowCheck = v == "1";
                else if (k == "ranges") rangeCheck = v == "1";
                else if (k == "skim") skim = v;
                else if (k == "turns") turns = v;
                else if (k == "guard") guardCheck = v == "1";
                else if (k == "runway") runwayCheck = v == "1";
                else if (k == "layout") layoutCheck = v == "1";
                else if (k == "hold") holdCheck = v == "1";
                else if (k == "hills") hillCheck = v == "1";
                else if (k == "swing") swingCheck = v == "1";
                else if (k == "rolls") rollCheck = v == "1";
                else if (k == "replay") replay = v;
                else if (k == "scan") scan = v;
                else if (k == "assistOff") assistOff = v == "1";
                else if (k == "heavy") heavy = v == "1";
                else if (k == "light") light = v == "1";
                else if (k == "oneSided") oneSided = float.Parse(v, CultureInfo.InvariantCulture);
                else if (k == "extra") extraMods = v == "1";
                else if (k == "rough") roughCheck = v == "1";
                else if (k == "keep") keep = v;
                else if (k == "texts") textCheck = v == "1";
                else if (k == "language") language = v;
                else if (k == "screen") int.TryParse(v, out screenHeight);
                else if (k == "realMouse") realMouse = v == "1";
                else if (k == "front") front = new IntPtr(long.Parse(v, CultureInfo.InvariantCulture));
            }
            Directory.CreateDirectory(outDir);
            log = new StreamWriter(Path.Combine(outDir, "probe.log"), false);
            log.AutoFlush = true;
            Application.logMessageReceived += OnUnityLog;
            GameObject go = new GameObject("MafProbeRunner");
            DontDestroyOnLoad(go);
            go.hideFlags = HideFlags.HideAndDontSave;
            go.AddComponent<Runner>().Owner = this;
            Msg("probe armed, Unity " + Application.unityVersion + ", game " + Application.version + ", aircraft=" + wantAircraft);
        }

        private sealed class Runner : MonoBehaviour
        {
            public MafProbePlugin Owner;
            private void Start() { StartCoroutine(Owner.Guarded()); }
            private void FixedUpdate() { Owner.Hold(); }
            private void Update() { Owner.StayBehind(); }
        }

        private string keep = "";
        private IntPtr front;           // the window somebody was working in when the test was started
        private int gaveWay;
        private bool inFront;

        /// <summary>
        /// Somebody may be working at the computer while a test runs: the window they were in comes back to the front as soon as
        /// the game has pushed itself there, and the game is silent. Without the focus Unity shows the cursor in the game's
        /// window whatever the game wants; here the game's word counts, as it does in front. And when somebody gets into the
        /// game's window by mistake, the space bar or Enter must not press its buttons (once they left the faction in mid-flight).
        /// </summary>
        private void StayBehind()
        {
            if (front == IntPtr.Zero) return;
            if (AudioListener.volume > 0f) AudioListener.volume = 0f;
            if (EventSystem.current != null) EventSystem.current.sendNavigationEvents = false;
            uint process;       // not Application.isFocused: that stays true when the game's window is behind from the start
            GetWindowThreadProcessId(GetForegroundWindow(), out process);
            if (inFront != (process == GetCurrentProcessId()))
            {
                inFront = !inFront;
                Msg("the game's window " + (inFront ? "has the focus: what is typed or clicked at the computer reaches the game" : "is behind"));
            }
            if (inFront)
            {
                if (gaveWay < 5 && Time.realtimeSinceStartup < 90f && GetForegroundWindow() != front && SetForegroundWindow(front)) gaveWay++;
            }
            else if (Cursor.visible && !CursorManager.Visible && !(settingsWindow != null && settingsWindow.DisplayingWindow)) Cursor.visible = false;
        }

        // The player's throttle is a value the game keeps in the pilot's player state (keys move it up and down).
        private void Hold()
        {
            if (hitBurst && aircraft != null && SceneSingleton<CombatHUD>.i != null)
            {
                // what a bullet hit reports on the classic HUD, here on a spot 300 m ahead of the own aircraft
                try { SceneSingleton<CombatHUD>.i.DisplayHit(aircraft.GlobalPosition() + aircraft.cockpit.xform.forward * 300f, aircraft); }
                catch (Exception e) { hitBurst = false; Msg("DisplayHit failed: " + e); }
            }
            if (fireGuns && aircraft != null) aircraft.weaponManager.FireGuns();
            HoldVortex();
            NoMissiles();
            HoldTargets();
            Tow();
            if (aircraft == null || !closeThrottle && (!holdThrottle || throttle < 0f && !keepSpeed)) return;
            float set = !closeThrottle ? throttle : PlayerSettings.throttleUseNegative ? -1f : 0f;
            if (keepSpeed && !closeThrottle && aircraft.CockpitRB() != null)
            {
                float missing = speed - aircraft.CockpitRB().linearVelocity.magnitude;
                throttleTrim = Mathf.Clamp01(throttleTrim + missing * 0.004f * Time.fixedDeltaTime);
                set = Mathf.Clamp01(throttleTrim + missing * 0.04f);
                if (PlayerSettings.throttleUseNegative) set = set * 2f - 1f;
            }
            try
            {
                Pilot p = aircraft.pilots != null && aircraft.pilots.Length > 0 ? aircraft.pilots[0] : null;
                if (p != null && p.playerState != null)
                    AccessTools.Field(typeof(PilotPlayerState), "simulatedThrottle").SetValue(p.playerState, set);
            }
            catch (Exception) { }
        }

        private void OnUnityLog(string condition, string stack, LogType type)
        {
            if (type != LogType.Exception && type != LogType.Error) return;
            exceptions++;
            if (exceptions <= 40 && log != null)
                log.WriteLine("UNITY " + type + ": " + condition + (type == LogType.Exception ? "\n    " + (stack ?? "").Replace("\n", "\n    ") : ""));
        }

        private void Msg(string s)
        {
            string line = Time.realtimeSinceStartup.ToString("0.0", CultureInfo.InvariantCulture) + "  " + s;
            if (log != null) log.WriteLine(line);
            Logger.LogInfo(s);
            try { File.WriteAllText(Path.Combine(outDir, "status.txt"), line); } catch (Exception) { }
        }

        private IEnumerator Guarded()
        {
            IEnumerator e = Run();
            while (true)
            {
                bool more;
                try { more = e.MoveNext(); }
                catch (Exception ex)
                {
                    Msg("PROBE FAILED: " + ex);
                    more = false;
                }
                if (!more) break;
                yield return e.Current;
            }
            Msg("exceptions/errors seen in the Unity log: " + exceptions);
            Msg("DONE");
            try { File.WriteAllText(Path.Combine(outDir, "DONE.txt"), "done"); } catch (Exception) { }
            yield return new WaitForSecondsRealtime(2f);
            Application.Quit();
        }

        // ---- reflection into the mod
        private object Mc { get { return mcType.GetField("I", BindingFlags.Public | BindingFlags.Static).GetValue(null); } }
        private object F(string name) { return AccessTools.Field(mcType, name).GetValue(Mc); }
        private void SetF(string name, object v) { AccessTools.Field(mcType, name).SetValue(Mc, v); }
        private object Call(string name, params object[] args) { return AccessTools.Method(mcType, name).Invoke(Mc, args); }
        private ConfigEntryBase Cfg(string name) { return (ConfigEntryBase)AccessTools.Field(settingsType, name).GetValue(null); }
        private void SetCfg(string name, string value)
        {
            ConfigEntryBase c = Cfg(name);
            c.BoxedValue = c.SettingType.IsEnum ? Enum.Parse(c.SettingType, value) : Convert.ChangeType(value, c.SettingType, CultureInfo.InvariantCulture);
        }

        private string State(string tag)
        {
            CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
            HUDModeManager hm = SceneSingleton<HUDModeManager>.i;
            FlightHud fh = SceneSingleton<FlightHud>.i;
            PhysicalHUDRoot root = SceneSingleton<PhysicalHUDRoot>.i;
            CombatHUD ch = SceneSingleton<CombatHUD>.i;
            string s = tag + ": camState=" + (cam != null && cam.currentState != null ? cam.currentState.GetType().Name : "null") +
                       " cameraMode=" + CameraStateManager.cameraMode +
                       " hudMode=" + (hm != null ? hm.CurrentMode.ToString() : "no manager") +
                       " legacyHud=" + (fh != null ? fh.LegacyHUDVisible.ToString() : "no FlightHud") +
                       " overlayCam=" + (root != null && root.HUDOverlayCamera != null ? root.HUDOverlayCamera.enabled.ToString() : "none") +
                       " unitMarkers=" + (ch != null ? ch.drawUnitMarkers.ToString() : "no CombatHUD") +
                       " booting=" + BootHandler.IsBooting +
                       " cursorVisible=" + Cursor.visible + " lock=" + Cursor.lockState;
            if (mcType != null && Mc != null)
                s += " | mod: WtView=" + F("WtView") + " InstructorOn=" + F("InstructorOn") + " view=" + F("view") + " forcedHud=" + ((UnityEngine.Object)F("forcedHudManager") != null) +
                     " errors=" + F("errorCount") + " unityMouseOk=" + F("unityMouseOk");
            if (aircraft != null)
            {
                Rigidbody rb = aircraft.CockpitRB();
                Vector3 aim = mcType != null && Mc != null ? (Vector3)F("AimDir") : Vector3.forward;
                Vector3 fwd = aircraft.cockpit.xform.forward;
                s += string.Format(CultureInfo.InvariantCulture, " | ac: speed={0:0} alt={1:0} radarAlt={2:0} g={3:0.0} noseToAim={4:0.0} deg pitch={5:0.0} bank={6:0.0} throttle={7:0.00}",
                    aircraft.speed, GlobalPositionExtensions.GlobalY(aircraft.transform.position), aircraft.radarAlt, aircraft.gForce,
                    Vector3.Angle(fwd, aim), Mathf.Asin(Mathf.Clamp(fwd.y, -1f, 1f)) * Mathf.Rad2Deg,
                    Vector3.SignedAngle(Vector3.up, Vector3.ProjectOnPlane(aircraft.cockpit.xform.up, fwd), fwd) * -1f,
                    aircraft.GetInputs().throttle);
                if (rb == null) s += " (no cockpit rigidbody)";
            }
            return s;
        }

        private static string PathOf(Transform t)
        {
            string s = "";
            for (int i = 0; t != null && i < 8; i++, t = t.parent) s = t.name + (s.Length > 0 ? "/" + s : "");
            return s;
        }

        private string MapState(string tag)
        {
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            if (map == null) return tag + ": no map";
            RectTransform rt = map.transform as RectTransform;
            Canvas cv = map.GetComponentInParent<Canvas>();
            Canvas max = (Canvas)AccessTools.Field(typeof(DynamicMap), "maximizedMapCanvas").GetValue(map);
            RectTransform mrt = (RectTransform)AccessTools.Field(typeof(DynamicMap), "mapRectTransform").GetValue(map);
            UnityEngine.UI.Image bg = (UnityEngine.UI.Image)AccessTools.Field(typeof(DynamicMap), "mapBackground").GetValue(map);
            return tag + ": maximized=" + DynamicMap.mapMaximized + " active=" + map.gameObject.activeInHierarchy + " path=" + PathOf(map.transform) +
                   " pos=" + map.transform.position + " scale=" + map.transform.lossyScale + " rect=" + (rt != null ? rt.rect.ToString() : "-") +
                   " canvas=" + (cv != null ? cv.name + "/" + cv.renderMode + "/enabled=" + cv.enabled : "none") +
                   " maxCanvasActive=" + (max != null && max.gameObject.activeSelf) + " mapRect=" + (mrt != null ? mrt.sizeDelta.ToString() : "-") +
                   " mapImagePath=" + (map.mapImage != null ? PathOf(map.mapImage.transform) : "-") + " bgEnabled=" + (bg != null && bg.enabled) +
                   " masks=" + map.GetComponentsInChildren<UnityEngine.UI.Mask>(true).Length + "/" + map.GetComponentsInChildren<UnityEngine.UI.RectMask2D>(true).Length +
                   " screen=" + Screen.width + "x" + Screen.height;
        }

        // damage and rotor state: tells a broken aircraft from a control problem
        private string Health()
        {
            if (aircraft == null) return "no aircraft";
            int detached = 0, hurt = 0;
            string names = "";
            foreach (UnitPart p in aircraft.partLookup)
            {
                if (p == null) continue;
                if (p.IsDetached()) { detached++; if (names.Length < 160) names += " " + p.name; }
                else if (p.hitPoints < 99f) hurt++;
            }
            string rotors = "";
            foreach (RotorShaft r in aircraft.GetComponentsInChildren<RotorShaft>())
                rotors += " " + r.name + "=" + Convert.ToSingle(AccessTools.Field(typeof(RotorShaft), "angularSpeedRatio").GetValue(r)).ToString("0.00", CultureInfo.InvariantCulture);
            return "parts=" + aircraft.partLookup.Count + " detached=" + detached + (detached > 0 ? " (" + names.Trim() + ")" : "") + " damaged=" + hurt + HitBy() +
                   (rotors.Length > 0 ? " rotorSpeedRatio:" + rotors : "");
        }

        /// <summary>Who has damaged the aircraft, as the game keeps it: the mission has enemies, and a flight that one of them ends says nothing about the mod.</summary>
        private string HitBy()
        {
            Dictionary<PersistentID, float> credit = AccessTools.Field(typeof(Unit), "damageCredit").GetValue(aircraft) as Dictionary<PersistentID, float>;
            if (credit == null) return "";
            string names = "";
            foreach (KeyValuePair<PersistentID, float> c in credit)
            {
                PersistentUnit by;
                names += (names.Length > 0 ? ", " : "") + (c.Key == aircraft.persistentID ? "itself" : UnitRegistry.TryGetPersistentUnit(c.Key, out by) && by != null && by.definition != null ? by.definition.name : "unit " + c.Key);
            }
            return names.Length > 0 ? " HIT BY " + names : "";
        }

        private IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            shot++;
            string path = Path.Combine(outDir, shot.ToString("00") + "_" + name + ".png");
            ScreenCapture.CaptureScreenshot(path);
            Msg("screenshot " + Path.GetFileName(path));
            yield return null;
            yield return null;
        }

        private static IEnumerator Wait(float s) { yield return new WaitForSeconds(s); }

        private static string HierarchyPath(Transform t)
        {
            string s = t.name;
            int n = 0;
            while (t.parent != null && n++ < 12) { t = t.parent; s = t.name + "/" + s; }
            return s;
        }

        /// <summary>Every HUD "app" of the game (speed, altitude, fuel, throttle ... blocks), classic and cockpit.</summary>
        private void DumpHudApps(string tag)
        {
            Msg("HUD apps, " + tag + ":");
            foreach (HUDApp a in Resources.FindObjectsOfTypeAll<HUDApp>())
            {
                if (a == null || a.gameObject.scene.name == null) continue;
                Vector3 p = a.transform.position;
                Msg("  classic " + a.GetType().Name + " type=" + AccessTools.Field(typeof(HUDApp), "type").GetValue(a) +
                    " self=" + a.gameObject.activeSelf + " shown=" + a.gameObject.activeInHierarchy + " enabled=" + a.enabled +
                    " pos=(" + p.x.ToString("0") + "," + p.y.ToString("0") + "," + p.z.ToString("0") + ") " + HierarchyPath(a.transform));
            }
            PhysicalHUDAppManager pm = SceneSingleton<PhysicalHUDAppManager>.i;
            foreach (PhysicalHUDApp a in Resources.FindObjectsOfTypeAll<PhysicalHUDApp>())
            {
                if (a == null || a.gameObject.scene.name == null) continue;
                string legacy = "?";
                try { legacy = a.LegacyAppType != null ? a.LegacyAppType.Name : "none"; } catch (Exception) { }
                Msg("  cockpit " + a.GetType().Name + " for=" + legacy + " self=" + a.gameObject.activeSelf + " shown=" + a.gameObject.activeInHierarchy +
                    " ready=" + a.IsReadyAndActive + " " + HierarchyPath(a.transform));
            }
            HUDAppManager hm0 = SceneSingleton<HUDAppManager>.i;
            if (hm0 != null)
            {
                Transform t = hm0.transform;
                for (int i = 0; i < 4 && t != null; i++, t = t.parent) Msg("  layout " + RectInfo(t));
                foreach (Transform ch in hm0.transform)
                    if (ch.name == "speedGauge" || ch.name == "Altitude" || ch.name == "fuelGauge" || ch.name == "WeaponIndicator") Msg("  layout " + RectInfo(ch));
            }
            HUDAppManager hm = SceneSingleton<HUDAppManager>.i;
            Msg("  managers: classic=" + (hm != null ? HierarchyPath(hm.transform) + " shown=" + hm.gameObject.activeInHierarchy : "none") +
                " cockpit=" + (pm != null ? HierarchyPath(pm.transform) + " shown=" + pm.gameObject.activeInHierarchy : "none"));
        }

        private static string RectInfo(Transform t)
        {
            RectTransform r = t as RectTransform;
            string s = t.name + " pos=" + t.position.ToString("0") + " local=" + t.localPosition.ToString("0") + " scale=" + t.lossyScale.ToString("0.00");
            if (r != null)
                s += " anchored=" + r.anchoredPosition.ToString("0") + " anchors=" + r.anchorMin.ToString("0.00") + ".." + r.anchorMax.ToString("0.00") +
                     " pivot=" + r.pivot.ToString("0.00") + " size=" + r.rect.size.ToString("0");
            Canvas c = t.GetComponent<Canvas>();
            if (c != null) s += " canvas=" + c.renderMode + " scaleFactor=" + c.scaleFactor.ToString("0.00") + " enabled=" + c.enabled;
            return s;
        }

        /// <summary>What shows the selected weapon, and which weapon symbol the game draws.</summary>
        private string WeaponHud(string tag)
        {
            CombatHUD ch = SceneSingleton<CombatHUD>.i;
            FlightHud fh = SceneSingleton<FlightHud>.i;
            string s = tag + ": hudWeapons=" + PlayerSettings.hudWeapons;
            if (ch == null) return s + " (no CombatHUD)";
            GameObject panel = AccessTools.Field(typeof(CombatHUD), "topRightPanel").GetValue(ch) as GameObject;
            s += " cornerPanel=" + (panel == null ? "null" : panel.activeSelf + "/" + panel.activeInHierarchy);
            HUDWeaponState ws = AccessTools.Field(typeof(CombatHUD), "weaponState").GetValue(ch) as HUDWeaponState;
            s += " weaponState=" + (ws == null ? "null" : ws.GetType().Name);
            if (ws != null)
            {
                BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                FieldInfo bf = ws.GetType().GetField("boresight", any) ?? ws.GetType().GetField("boresightCrosshair", any);
                object b = bf != null ? bf.GetValue(ws) : null;
                Behaviour bb = b as Behaviour; Renderer br = b as Renderer;
                if (bb != null) s += " gunReticle=" + bb.enabled + "/" + bb.isActiveAndEnabled + " at " + bb.transform.position.ToString("0");
                else if (br != null) s += " gunReticle(3D)=" + br.enabled + "/" + br.gameObject.activeInHierarchy;
            }
            if (fh != null && fh.waterline != null) s += " waterline=" + fh.waterline.enabled + " at " + fh.waterline.transform.position.ToString("0");
            WeaponStation st = aircraft != null && aircraft.weaponManager != null ? aircraft.weaponManager.currentWeaponStation : null;
            s += " station=" + (st == null || st.WeaponInfo == null ? "none" : st.WeaponInfo.shortName + " boresight=" + st.WeaponInfo.boresight + " turret=" + st.HasTurret());
            s += " gear=" + (aircraft != null && aircraft.gearDeployed);
            return s;
        }

        private static int ActiveHitMarkers()
        {
            CombatHUD ch = SceneSingleton<CombatHUD>.i;
            System.Collections.IList list = ch != null ? AccessTools.Field(typeof(CombatHUD), "hitMarkers").GetValue(ch) as System.Collections.IList : null;
            if (list == null) return -1;
            int n = 0;
            foreach (object m in list)
            {
                GameObject g = m != null ? AccessTools.Field(m.GetType(), "marker").GetValue(m) as GameObject : null;
                if (g != null && g.activeInHierarchy) n++;
            }
            return n;
        }

        /// <summary>Reports hits for a moment and says whether the classic HUD marked them and reached its sound call.</summary>
        private IEnumerator HitCheck(string tag, string shot)
        {
            CombatHUD ch = SceneSingleton<CombatHUD>.i;
            FieldInfo last = AccessTools.Field(typeof(CombatHUD), "lastHitMarker");
            float before = (float)last.GetValue(ch);
            hitBurst = true;
            yield return Wait(0.3f);
            int shown = ActiveHitMarkers();
            if (shot != null) yield return Shot(shot);
            hitBurst = false;
            float after = (float)last.GetValue(ch);
            Msg("hit markers, " + tag + ": shown=" + shown + " soundCallReached=" + (after > before) + " setting=" + PlayerSettings.showHitMarkers);
            yield return Wait(0.5f);
        }

        private void ApplyWeaponsSetting(int v)
        {
            PlayerSettings.hudWeapons = v;   // the static only: nothing is written to the saved settings
            object ev = AccessTools.Field(typeof(PlayerSettings), "OnApplyOptions").GetValue(null);
            AccessTools.Method(ev.GetType(), "Invoke").Invoke(ev, null);
        }

        /// <summary>
        /// HUD checks: where each aircraft's classic HUD blocks sit, the three "weapons display" settings in the
        /// cockpit and in the F5 view, and the gun reticle with the mod's nose cross in every HUD layout.
        /// </summary>
        private IEnumerator HudScenario(CameraStateManager cam)
        {
            foreach (AircraftDefinition d in Resources.FindObjectsOfTypeAll<AircraftDefinition>())
            {
                if (d == null || d.aircraftParameters == null) continue;
                GameObject p = d.aircraftParameters.HUDExtras;
                Msg("extras prefab of " + (d.unitPrefab != null ? d.unitPrefab.name : d.name) + ": " + (p == null ? "none" : RectInfo(p.transform)) +
                    " cockpitExtras=" + (d.aircraftParameters.physicalHUDExtras != null));
                if (p == null) continue;
                // the block list the game works from, and every block of the prefab: listed or not, on or off, where
                HUDAppManager pm = p.GetComponent<HUDAppManager>();
                HUDApp[] listed = pm != null ? AccessTools.Field(typeof(HUDAppManager), "apps").GetValue(pm) as HUDApp[] : null;
                string blocks = "  blocks (manager on root=" + (pm != null) + ", listed=" + (listed == null ? -1 : listed.Length) + "):";
                foreach (HUDApp a in p.GetComponentsInChildren<HUDApp>(true))
                {
                    RectTransform art = a.transform as RectTransform;
                    bool inList = listed != null && Array.IndexOf(listed, a) >= 0;
                    blocks += " " + a.GetType().Name + (inList ? "" : "[unlisted]") + (a.gameObject.activeSelf ? "" : "[off]") +
                              (art != null ? art.anchoredPosition.ToString("0") : "(no rect)");
                }
                Msg(blocks);
            }
            foreach (HUDSettings hs in Resources.FindObjectsOfTypeAll<HUDSettings>())
            {
                UnityEngine.UI.Slider sl = AccessTools.Field(typeof(HUDSettings), "HUDWeaponsSlider").GetValue(hs) as UnityEngine.UI.Slider;
                if (sl != null) Msg("weapons display slider: min=" + sl.minValue + " max=" + sl.maxValue + " value=" + sl.value + " whole=" + sl.wholeNumbers);
            }
            HUDAppManager hm = SceneSingleton<HUDAppManager>.i;
            if (hm != null)
            {
                HUDApp[] apps = AccessTools.Field(typeof(HUDAppManager), "apps").GetValue(hm) as HUDApp[];
                string names = "";
                if (apps != null) foreach (HUDApp a in apps) names += (a == null ? "null" : a.name) + " ";
                Msg("classic block list: " + names);
            }
            try { aircraft.SetGear(false); } catch (Exception e) { Msg("SetGear failed: " + e.Message); }
            Vector3 ahead = Vector3.ProjectOnPlane(aircraft.cockpit.xform.forward, Vector3.up).normalized;
            SetF("AimDir", ahead);
            SetF("LookDir", ahead);
            SetF("InstructorOn", true);
            yield return Wait(4f);
            int saved = PlayerSettings.hudWeapons;
            int[] values = new int[] { 1, 0, 2 };
            foreach (int w in values)
            {
                ApplyWeaponsSetting(w);
                yield return Wait(1f);
                Msg(WeaponHud("cockpit"));
                yield return Shot("cockpit_weapons" + w);
                Call("EnterWtView", cam, aircraft);
                yield return Wait(2f);
                Msg(State("F5, weapons display " + w));
                Msg(WeaponHud("F5"));
                if (w == 1) DumpHudApps("F5 view");
                yield return Shot("f5_weapons" + w);
                Call("ExitWtView", cam, F("returnState"));
                yield return Wait(1.5f);
                Msg(WeaponHud("cockpit again"));
            }
            ApplyWeaponsSetting(saved);
            yield return Wait(0.5f);

            // ---- the gun
            WeaponManager wm = aircraft.weaponManager;
            for (int i = 0; i < 16 && wm != null; i++)
            {
                WeaponStation st = wm.currentWeaponStation;
                if (st != null && st.WeaponInfo != null && st.WeaponInfo.boresight && !st.HasTurret()) break;
                wm.NextWeaponStation();
                yield return null;
            }
            yield return Wait(1f);
            Msg(WeaponHud("cockpit, gun"));
            yield return Shot("cockpit_gun");
            Call("EnterWtView", cam, aircraft);
            yield return Wait(2f);
            Msg(WeaponHud("F5 fixed, gun, level"));
            yield return Shot("f5_gun_fixed_level");
            SetF("AimDir", (Quaternion.AngleAxis(50f, Vector3.up) * ahead + Vector3.up * 0.1f).normalized);
            yield return Wait(2.5f);
            Msg(WeaponHud("F5 fixed, gun, turning"));
            yield return Shot("f5_gun_fixed_turning");
            SetCfg("ThirdPersonHudLayout", "Upright");
            yield return Wait(1f);
            yield return Shot("f5_gun_upright");
            SetCfg("ThirdPersonHudLayout", "Stock");
            yield return Wait(1f);
            yield return Shot("f5_gun_stock_layout");
            SetCfg("ThirdPersonHudLayout", "Fixed");
            try { aircraft.SetGear(true); } catch (Exception e) { Msg("SetGear failed: " + e.Message); }
            yield return Wait(3f);
            Msg(WeaponHud("F5 fixed, gun, gear down"));
            yield return Shot("f5_gun_gear_down");
            try { aircraft.SetGear(false); } catch (Exception e) { Msg("SetGear failed: " + e.Message); }
            // another weapon again: the nose cross must come back
            if (wm != null) wm.NextWeaponStation();
            yield return Wait(2.5f);
            Msg(WeaponHud("F5 fixed, next weapon"));
            yield return Shot("f5_next_weapon");
            // ---- gun hit markers and the hit sound: the mod's view, then what the game itself does elsewhere
            IEnumerator hits = HitCheck("F5 view (expect markers and sound)", "f5_hit_marker");
            while (hits.MoveNext()) yield return hits.Current;
            Call("ExitWtView", cam, F("returnState"));
            yield return Wait(1.5f);
            HUDModeManager modes = SceneSingleton<HUDModeManager>.i;
            if (modes != null)
            {
                modes.SetMode(HUDMode.LegacyCanvas);   // the classic HUD by the game's own call, the mod's view off
                yield return Wait(1f);
                hits = HitCheck("cockpit, classic HUD (stock: markers and sound)", "cockpit_classic_hit_marker");
                while (hits.MoveNext()) yield return hits.Current;
                cam.SwitchState(cam.chaseState);
                yield return Wait(1.5f);
                hits = HitCheck("stock chase view, classic HUD (stock: nothing)", null);
                while (hits.MoveNext()) yield return hits.Current;
                cam.SwitchState(cam.cockpitState);
                yield return Wait(1f);
                modes.SetMode(HUDMode.Physical3D);
                yield return Wait(1f);
            }
            Msg(State("end of the HUD checks"));
            SetF("InstructorOn", false);
        }

        private static string CockpitHudObjects()
        {
            PhysicalHMDCenter hmd = SceneSingleton<PhysicalHMDCenter>.i;
            PhysicalHUDCenter hc = SceneSingleton<PhysicalHUDCenter>.i;
            return "cockpit HUD objects: HMDCenter=" + (hmd != null ? hmd.gameObject.activeSelf.ToString() : "none") +
                   " HUDCenter=" + (hc != null ? hc.gameObject.activeSelf.ToString() : "none");
        }

        // ------------------------------------------------------------------ size settings and free-look sensitivity

        private sealed class HudPart
        {
            public string Name;
            public bool Panel;          // a corner panel (ThirdPersonPanelScale), else flight data (ThirdPersonHudScale)
            public RectTransform T;
            public Vector2 Pos;         // as the game has it, noted in the cockpit
            public Vector3 Scale;
        }

        private void AddPart(List<HudPart> parts, string name, bool panel, Transform t)
        {
            RectTransform r = t as RectTransform;
            if (r == null)
            {
                Msg("FAIL: HUD part " + name + " not found");
                return;
            }
            parts.Add(new HudPart { Name = name, Panel = panel, T = r, Pos = r.anchoredPosition, Scale = r.localScale });
        }

        private List<HudPart> HudParts()
        {
            FlightHud fh = SceneSingleton<FlightHud>.i;
            List<HudPart> parts = new List<HudPart>();
            AddPart(parts, "blocks", false, SceneSingleton<HUDAppManager>.i != null ? SceneSingleton<HUDAppManager>.i.transform : null);
            AddPart(parts, "compass", false, ((Component)AccessTools.Field(typeof(FlightHud), "compass").GetValue(fh)).transform);
            AddPart(parts, "ladder", false, ((GameObject)AccessTools.Field(typeof(FlightHud), "pitchCompassCenter").GetValue(fh)).transform);
            AddPart(parts, "report", false, SceneSingleton<AircraftActionsReport>.i != null ? SceneSingleton<AircraftActionsReport>.i.transform : null);
            AddPart(parts, "weaponPanel", true, ((GameObject)AccessTools.Field(typeof(CombatHUD), "topRightPanel").GetValue(SceneSingleton<CombatHUD>.i)).transform);
            AddPart(parts, "mapPanel", true, ((Transform)AccessTools.Field(typeof(DynamicMap), "hudMapAnchor").GetValue(SceneSingleton<DynamicMap>.i)).parent);
            AddPart(parts, "statusPanel", true, fh.statusAnchor);
            return parts;
        }

        /// <summary>The part of the screen the visible graphics below a transform cover, in pixels (y up).</summary>
        private static string DrawnRect(Transform t)
        {
            bool any = false;
            float x0 = 0f, x1 = 0f, y0 = 0f, y1 = 0f;
            foreach (UnityEngine.UI.Graphic g in t.GetComponentsInChildren<UnityEngine.UI.Graphic>(false))
            {
                // not the map picture (far larger than its frame) nor what is faded out
                if (!g.isActiveAndEnabled || g.color.a < 0.02f || g.GetComponentInParent<DynamicMap>() != null) continue;
                Vector3 a = g.rectTransform.TransformPoint(g.rectTransform.rect.min), b = g.rectTransform.TransformPoint(g.rectTransform.rect.max);
                float l = Mathf.Min(a.x, b.x), r = Mathf.Max(a.x, b.x), d = Mathf.Min(a.y, b.y), u = Mathf.Max(a.y, b.y);
                x0 = any ? Mathf.Min(x0, l) : l; x1 = any ? Mathf.Max(x1, r) : r;
                y0 = any ? Mathf.Min(y0, d) : d; y1 = any ? Mathf.Max(y1, u) : u;
                any = true;
            }
            return any ? "[" + x0.ToString("0") + ".." + x1.ToString("0") + " x " + y0.ToString("0") + ".." + y1.ToString("0") + "]" : "[-]";
        }

        private static bool CompassPart(HudPart p) { return p.Name == "compass"; }

        /// <summary>
        /// The report lines above the heading tape, or as high as the screen allows. With the HUD on the nose (layouts
        /// Upright and Stock) the tape goes where the nose goes, the lines do not follow.
        /// </summary>
        private static bool ReportClear(RectTransform report, RectTransform tape)
        {
            Vector3[] r = new Vector3[4], t = new Vector3[4];
            report.GetWorldCorners(r);
            tape.GetWorldCorners(t);
            if (r[1].y > Screen.height + 0.5f) return false;
            bool centred = Mathf.Abs(tape.parent.position.y - Screen.height * 0.5f) < 1f;
            return !centred || r[0].y >= t[1].y || r[1].y > Screen.height * 0.99f;
        }

        /// <summary>Every part at the size asked for (and, about its centre or corner, in the right place)?</summary>
        private string CheckSizes(string tag, List<HudPart> parts, float data, float panels, bool inView)
        {
            int wrong = 0;
            string s = "";
            foreach (HudPart p in parts)
            {
                if (p.T == null) { wrong++; s += " " + p.Name + "=GONE"; continue; }
                float k = p.Panel ? panels : data;
                // the EW-25's block set: half a screen off in the game, held on the HUD centre in the mod's view
                Vector2 home = inView && p.Name == "blocks" && p.Pos.magnitude > 200f ? Vector2.zero : p.Pos;
                Vector2 off = p.T.anchoredPosition - home * k;
                if (p.Name == "report")
                {
                    // the game's report lines keep their size and move up out of the way of a larger heading tape
                    k = 1f;
                    off = p.T.anchoredPosition - home;
                    if (inView && data > 1f && ReportClear(p.T, parts.Find(CompassPart).T)) off.y = 0f;
                }
                Vector3 offScale = p.T.localScale - p.Scale * k;
                bool ok = off.magnitude < 0.05f && offScale.magnitude < 0.001f;
                if (!ok) wrong++;
                s += " " + p.Name + (ok ? "=ok" : "=WRONG(off by " + off.ToString("0.0000") + ", scale by " + offScale.ToString("0.0000") + ")") + DrawnRect(p.T);
            }
            HUDWeaponState ws = AccessTools.Field(typeof(CombatHUD), "weaponState").GetValue(SceneSingleton<CombatHUD>.i) as HUDWeaponState;
            string kind = ws != null ? ws.GetType().Name : "none";
            s += " sight(" + kind + ")";
            // the cockpit HUD's own weapon symbols are none of the mod's business
            if (ws != null && !(ws is NuclearOption.PhysicalHUD.PhysicalHUDWeaponState))
            {
                // as the game makes it: HUDMissileState from the prefab MissileUI and so on
                Transform prefab = ((GameObject)AccessTools.Field(typeof(CombatHUD), kind.Substring(3).Replace("State", "UI")).GetValue(SceneSingleton<CombatHUD>.i)).transform;
                float size = ws.transform.lossyScale.x / SceneSingleton<FlightHud>.i.transform.lossyScale.x;     // with every parent's
                bool made = Mathf.Abs(size - prefab.localScale.x * (ws is HUDSlingState ? data : 1f)) < 0.001f;
                if (!made) wrong++;
                s += (made ? "=ok" : "=WRONG") + " x" + size.ToString("0.00");
                // the two weapon symbols with a fixed place among the flight data: they go with it
                foreach (string name in new string[] { "hint", "RangeLadder" })
                {
                    if (!(ws is HUDMissileState || ws is HUDBoresightState && name == "hint")) continue;
                    RectTransform now = ws.transform.Find(name) as RectTransform, was = prefab.Find(name) as RectTransform;
                    if (now == null || was == null)
                    {
                        wrong++;
                        s += " " + name + "=MISSING";
                        continue;
                    }
                    Vector2 want = name == "hint" ? was.anchoredPosition * data : new Vector2(was.anchoredPosition.x * data, was.anchoredPosition.y);
                    bool ok = (now.anchoredPosition - want).magnitude < 0.05f && (now.localScale - was.localScale * (name == "hint" ? data : 1f)).magnitude < 0.001f;
                    if (!ok) wrong++;
                    s += " " + name + (ok ? "=ok" : "=WRONG(" + now.anchoredPosition.ToString("0.0") + " x" + now.localScale.x.ToString("0.00") + ")");
                }
            }
            return (wrong == 0 ? "PASS " : "FAIL ") + tag + " data=" + data.ToString("0.00") + " panels=" + panels.ToString("0.00") + ":" + s;
        }

        /// <summary>
        /// The game's options applied (as when its settings are closed), and where the cockpit HUD then lists incoming
        /// missiles: it copies the place from the classic HUD's list in the minimap's panel. Compared with the place it
        /// had in the cockpit; the first call only notes that.
        /// </summary>
        private string MissileListCheck(string tag)
        {
            ApplyWeaponsSetting(PlayerSettings.hudWeapons);
            PhysicalThreatDisplayOverlay o = PhysicalThreatDisplayOverlay.Instance;
            Transform t = o != null ? AccessTools.Field(typeof(PhysicalThreatDisplayOverlay), "threatStackRoot").GetValue(o) as Transform : null;
            if (t == null) return "FAIL " + tag + ": the cockpit HUD has no missile list";
            Vector3 now = t.localPosition;
            if (missileList == Vector3.zero) missileList = now;
            float off = (now - missileList).magnitude / missileList.magnitude;
            return (off < 0.002f ? "PASS " : "FAIL ") + tag + ": the cockpit HUD's missile list at " + now.ToString("0.000") + ", in the cockpit " + missileList.ToString("0.000");
        }

        private Vector3 missileList;

        /// <summary>One weapon of every kind the game has symbols for, as far as the aircraft can carry them.</summary>
        private Loadout VariedLoadout(GameObject prefab)
        {
            List<string> have = new List<string>();
            Loadout loadout = new Loadout();
            foreach (HardpointSet set in prefab.GetComponent<Aircraft>().weaponManager.hardpointSets)
            {
                WeaponMount pick = null;
                string kind = "";
                foreach (WeaponMount m in set.weaponOptions)
                {
                    if (m == null || m.info == null) continue;
                    WeaponInfo w = m.info;
                    string k = m.turret ? "turret" : w.boresight ? "gun" : w.bomb ? "bomb" : w.cargo || w.troops ? "cargo" : w.sling ? "sling" :
                               w.laserGuided ? "laser-guided" : w.missile ? "missile" : "";
                    if (pick == null || (kind.Length == 0 || have.Contains(kind)) && k.Length > 0 && !have.Contains(k)) { pick = m; kind = k; }
                }
                have.Add(kind);
                loadout.mounts.Add(pick != null && pick.Cargo ? new Loadout.Mount(pick, new CargoLoad()) : new Loadout.Mount(pick));
                Msg("  hardpoint " + set.name + ": " + (pick != null ? pick.name + " (" + kind + ")" : "empty"));
            }
            return loadout;
        }

        private void SetSizes(float data, float panels)
        {
            SetCfg("ThirdPersonHudScale", data.ToString(CultureInfo.InvariantCulture));
            SetCfg("ThirdPersonPanelScale", panels.ToString(CultureInfo.InvariantCulture));
        }

        // The mouse and the keys of the mod and the game's keyboard are the probe's: the game's window comes to the front
        // when it starts, and whoever is typing in another one at that moment would open the chat box or turn the aim.
        private static bool simMouse, simFreeLook;      // so many degrees to the right in every frame; free-look key held down
        private static KeyCode simKey;                  // pressed once
        private static bool inputTaken;                 // a second mission in the same run: a key would be read twice, and the first one uses it up
        private void TakeInput()
        {
            if (inputTaken) return;
            inputTaken = true;
            Harmony h = new Harmony("mafprobe.input");
            foreach (string name in new string[] { "ReadMouse", "Held", "Pressed" })
                h.Patch(AccessTools.Method(mcType, name), null, new HarmonyMethod(typeof(MafProbePlugin), name + "Postfix"));
            Rewired.ReInput.controllers.Keyboard.enabled = false;
        }

        private static void ReadMousePostfix(ref bool __result, ref float dx, ref float dy)
        {
            dx = simMouse ? 2f : 0f;
            dy = 0f;
            if (simMouse) __result = true;
        }

        private static void HeldPostfix(ref bool __result) { __result = simFreeLook; }

        private static void PressedPostfix(KeyboardShortcut k, ref bool __result)
        {
            __result = simKey != KeyCode.None && k.MainKey == simKey;
            if (__result) simKey = KeyCode.None;
        }

        /// <summary>Ten frames of mouse (20 deg) with a free-look sensitivity: how far aim, look or look-around turn.</summary>
        private IEnumerator TurnCheck(string tag, string field, float sensitivity, float expect)
        {
            SetCfg("FreeLookSensitivity", sensitivity.ToString(CultureInfo.InvariantCulture));
            yield return null;
            yield return null;
            Vector3 dir = field == "lookYaw" ? Vector3.zero : (Vector3)F(field);
            Vector3 aim = (Vector3)F("AimDir");
            float yaw = (float)F("lookYaw");
            simMouse = true;
            for (int i = 0; i < 10; i++) yield return null;
            simMouse = false;
            float turned = field == "lookYaw" ? (float)F("lookYaw") - yaw : Vector3.Angle(dir, (Vector3)F(field));
            float aimMoved = Vector3.Angle(aim, (Vector3)F("AimDir"));
            bool ok = Mathf.Abs(turned - expect) < 0.05f * Mathf.Max(1f, expect) && (field == "AimDir" || aimMoved < 0.01f);
            Msg((ok ? "PASS " : "FAIL ") + tag + ": free-look sensitivity " + sensitivity + ", 20 deg of mouse turned " + field + " by " + turned.ToString("0.0") +
                " deg (expected " + expect.ToString("0.0") + "), the aim by " + aimMoved.ToString("0.0"));
        }

        private IEnumerator SizeScenario(CameraStateManager cam)
        {
            try { aircraft.SetGear(false); } catch (Exception e) { Msg("SetGear failed: " + e.Message); }
            Vector3 ahead = Vector3.ProjectOnPlane(aircraft.cockpit.xform.forward, Vector3.up).normalized;
            SetF("AimDir", ahead);
            SetF("LookDir", ahead);
            SetF("InstructorOn", true);
            yield return Wait(3f);
            List<HudPart> parts = HudParts();
            foreach (HudPart p in parts) Msg("  part " + p.Name + ": " + RectInfo(p.T));
            Msg(MissileListCheck("cockpit"));

            // ---- sizes
            Call("EnterWtView", cam, aircraft);
            yield return Wait(1.5f);
            Msg(CheckSizes("F5, defaults", parts, 1f, 1f, true));
            Msg(MissileListCheck("F5, defaults, the game's options applied"));
            yield return Shot("size_100");
            float[][] sizes = new float[][] { new float[] { 0.7f, 0.7f }, new float[] { 1.5f, 1.5f }, new float[] { 0.5f, 0.5f }, new float[] { 0.7f, 1f }, new float[] { 1f, 0.7f } };
            foreach (float[] z in sizes)
            {
                SetSizes(z[0], z[1]);
                SceneSingleton<AircraftActionsReport>.i.ReportText("First line of a report of the game", 0.8f);
                SceneSingleton<AircraftActionsReport>.i.ReportText("Second line", 0.8f);
                yield return Wait(0.5f);
                Msg(CheckSizes("F5", parts, z[0], z[1], true));
                yield return Shot("size_" + (z[0] * 100f).ToString("0") + "_" + (z[1] * 100f).ToString("0"));
            }
            // as many report lines as the game shows, over the largest heading tapes
            foreach (float z in new float[] { 1.25f, 1.4f, 1.5f })
            {
                SetSizes(z, 1f);
                for (int i = 1; i <= 5; i++) SceneSingleton<AircraftActionsReport>.i.ReportText("Line " + i + " of a report of the game", 0.8f);
                yield return Wait(0.5f);
                Msg(CheckSizes("F5, five report lines", parts, z, 1f, true));
                yield return Shot("report_5_lines_" + (z * 100f).ToString("0"));
                yield return Wait(0.4f);
            }
            SetSizes(0.7f, 0.7f);
            // a target near the nose, so that the weapon symbols have something to show; then every kind of sight
            Unit target = null;
            float best = 180f;
            System.Collections.IDictionary markers = AccessTools.Field(typeof(CombatHUD), "markerLookup").GetValue(SceneSingleton<CombatHUD>.i) as System.Collections.IDictionary;
            if (markers != null)
                foreach (object o in markers.Keys)
                {
                    Unit u = o as Unit;
                    if (u == null || u == aircraft) continue;
                    float a = Vector3.Angle(ahead, u.transform.position - aircraft.transform.position);
                    if (a < best) { best = a; target = u; }
                }
            if (target != null)
            {
                Msg("target " + target.name + " " + best.ToString("0") + " deg off, " + Vector3.Distance(target.transform.position, aircraft.transform.position).ToString("0") + " m");
                SceneSingleton<CombatHUD>.i.SelectUnit(target);
                SetF("AimDir", (target.transform.position - aircraft.transform.position).normalized);
                yield return Wait(7f);
            }
            WeaponManager wm = aircraft.weaponManager;
            List<string> seen = new List<string>();
            for (int i = 0; i < 12 && wm != null; i++)
            {
                HUDWeaponState ws = AccessTools.Field(typeof(CombatHUD), "weaponState").GetValue(SceneSingleton<CombatHUD>.i) as HUDWeaponState;
                string kind = ws != null ? ws.GetType().Name : "none";
                if (!seen.Contains(kind))
                {
                    seen.Add(kind);
                    foreach (float z in new float[] { 1f, 0.7f, 1.4f })
                    {
                        SetSizes(z, z);
                        yield return Wait(0.3f);
                        Msg(CheckSizes("F5, " + WeaponHud("sight"), parts, z, z, true));
                        yield return Shot("sight_" + kind + "_" + (z * 100f).ToString("0"));
                    }
                }
                wm.NextWeaponStation();
                yield return Wait(0.3f);
            }
            SetSizes(0.7f, 0.7f);
            yield return Wait(0.3f);
            // ---- what refreshes or rebuilds the HUD, then the other layouts in a turn
            Msg(MissileListCheck("F5 at 0.7, the game's options applied"));
            Msg(CheckSizes("F5, the game's options applied, same frame", parts, 0.7f, 0.7f, true));
            yield return Wait(0.3f);
            Msg(CheckSizes("F5, the game's options applied", parts, 0.7f, 0.7f, true));
            // the game's own HUD settings "Width" and "Height" move the corner panels in and out
            float width = PlayerSettings.hmdWidth, height = PlayerSettings.hmdHeight;
            PlayerSettings.hmdWidth = 1500f;
            PlayerSettings.hmdHeight = 950f;
            ApplyWeaponsSetting(PlayerSettings.hudWeapons);
            yield return Wait(0.3f);
            Msg(CheckSizes("F5, the game's HUD width and height at 1500 x 950", parts, 0.7f, 0.7f, true));
            yield return Shot("game_width_height");
            PlayerSettings.hmdWidth = width;
            PlayerSettings.hmdHeight = height;
            ApplyWeaponsSetting(PlayerSettings.hudWeapons);
            yield return Wait(0.3f);
            // other screen sizes and proportions (run-ingame.ps1 puts Unity's window settings back)
            int sw = Screen.width, sh = Screen.height;
            FullScreenMode mode = Screen.fullScreenMode;
            foreach (int[] r in new int[][] { new int[] { 1280, 720 }, new int[] { 1680, 720 } })
            {
                Screen.SetResolution(r[0], r[1], FullScreenMode.Windowed);
                yield return Wait(1f);
                Msg(CheckSizes("F5, screen " + Screen.width + "x" + Screen.height, parts, 0.7f, 0.7f, true));
                yield return Shot("screen_" + r[0] + "x" + r[1]);
            }
            Screen.SetResolution(sw, sh, mode);
            yield return Wait(1f);
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            DynamicMap.AllowedToOpen = true;
            map.Maximize();
            yield return Wait(1f);
            Msg(MapState("big map over the small HUD (expect scale 1)"));
            yield return Shot("big_map");
            map.Minimize();
            yield return Wait(0.5f);
            Msg(CheckSizes("F5, big map closed again", parts, 0.7f, 0.7f, true));
            SetF("AimDir", (Quaternion.AngleAxis(60f, Vector3.up) * ahead).normalized);
            foreach (string layout in new string[] { "Upright", "Stock", "Fixed" })
            {
                SetCfg("ThirdPersonHudLayout", layout);
                yield return Wait(1.2f);
                Msg(CheckSizes("F5, layout " + layout, parts, 0.7f, 0.7f, true));
                yield return Shot("layout_" + layout);
            }
            // ---- the cockpit keeps the game's sizes, by every way out of the view
            Call("ExitWtView", cam, F("returnState"));
            yield return Wait(1f);
            Msg(CheckSizes("cockpit after F5", parts, 1f, 1f, false));
            yield return Shot("cockpit");
            Call("EnterWtView", cam, aircraft);
            yield return Wait(1f);
            Msg(CheckSizes("F5 again", parts, 0.7f, 0.7f, true));
            cam.currentState.ChangeState(cam);      // the game's Switch View key
            yield return Wait(1f);
            Msg(CheckSizes("cockpit after Switch View", parts, 1f, 1f, false));
            Call("EnterWtView", cam, aircraft);
            yield return Wait(1f);
            cam.SwitchState(cam.orbitState);
            yield return Wait(1f);
            Msg(CheckSizes("the game's orbit view", parts, 1f, 1f, false));
            cam.SwitchState(cam.cockpitState);
            yield return Wait(1f);
            Call("EnterWtView", cam, aircraft);
            yield return Wait(1f);
            SetSizes(1f, 1f);
            yield return Wait(0.3f);
            Msg(CheckSizes("F5, set back to 1", parts, 1f, 1f, true));

            // ---- the mouse
            ahead = Vector3.ProjectOnPlane(aircraft.cockpit.xform.forward, Vector3.up).normalized;
            SetF("AimDir", ahead);
            yield return Wait(2f);
            IEnumerator turn = TurnCheck("F5, aiming", "AimDir", 0.5f, 20f);
            while (turn.MoveNext()) yield return turn.Current;
            simFreeLook = true;
            yield return Wait(0.5f);
            foreach (float k in new float[] { 1f, 0.5f, 2f })
            {
                turn = TurnCheck("F5, free look", "LookDir", k, 20f * k);
                while (turn.MoveNext()) yield return turn.Current;
            }
            Call("ExitWtView", cam, F("returnState"));
            yield return Wait(1f);
            turn = TurnCheck("cockpit, free look", "LookDir", 0.5f, 10f);
            while (turn.MoveNext()) yield return turn.Current;
            simFreeLook = false;
            yield return Wait(0.5f);
            turn = TurnCheck("cockpit, aiming", "AimDir", 0.5f, 20f);
            while (turn.MoveNext()) yield return turn.Current;
            SetF("InstructorOn", false);
            Call("EnterWtView", cam, aircraft);
            yield return Wait(1f);
            turn = TurnCheck("F5, stock controls, look-around", "lookYaw", 0.5f, 10f);
            while (turn.MoveNext()) yield return turn.Current;
            SetCfg("FreeLookSensitivity", "1");
            Msg(State("end of the size checks"));
        }

        /// <summary>
        /// Spawned in a hangar with the cockpit start-up sequence pending: the third-person view before, during and
        /// after the sequence, and what the cockpit HUD looks like afterwards. With -Size also the HUD sizes: the game
        /// shows its corner panels, but no flight data, until the sequence is over.
        /// </summary>
        private IEnumerator GroundScenario(CameraStateManager cam)
        {
            Msg(CockpitHudObjects());
            yield return Wait(2f);
            yield return Shot("ground_cockpit_before_start");
            List<HudPart> parts = sizeCheck ? HudParts() : null;
            if (sizeCheck)
            {
                Msg(MissileListCheck("ground, cockpit before the start-up"));
                SetSizes(0.7f, 1.4f);
            }
            Call("EnterWtView", cam, aircraft);
            yield return Wait(2f);
            Msg(State("ground, F5 before the start-up (expect booting, Physical3D kept)"));
            if (sizeCheck)
            {
                Msg(CheckSizes("ground, F5 before the start-up", parts, 1f, 1.4f, false));
                Msg(MissileListCheck("ground, F5 before the start-up at 1.4, the game's options applied"));
                yield return Shot("ground_f5_before_start_140");
                SetSizes(0.7f, 0.6f);
                yield return Wait(0.5f);
                Msg(CheckSizes("ground, F5 before the start-up, size changed", parts, 1f, 0.6f, false));
            }
            yield return Shot("ground_f5_before_start");
            if (layoutCheck)
            {
                IEnumerator l = GroundLayoutBefore();
                while (l.MoveNext()) yield return l.Current;
            }
            SetF("InstructorOn", true);
            yield return Wait(2f);
            Msg(State("ground, mouse aim on, engines off"));

            // the first throttle input starts the engines and the start-up sequence (PilotPlayerState does this
            // from the throttle axis)
            Pilot p = aircraft.pilots != null && aircraft.pilots.Length > 0 ? aircraft.pilots[0] : null;
            PilotPlayerState ps = p != null ? p.playerState : null;
            if (ps == null) { Msg("FAIL: no player state on the pilot"); yield break; }
            AccessTools.Field(typeof(PilotPlayerState), "hasUsedThrottle").SetValue(ps, true);
            Action<bool> first = AccessTools.Field(typeof(PilotPlayerState), "OnFirstThrottleUse").GetValue(ps) as Action<bool>;
            Msg("first throttle use: listeners=" + (first != null ? first.GetInvocationList().Length : 0));
            if (first != null) first(false);
            throttle = 0.15f;
            float t0 = Time.realtimeSinceStartup;
            bool shot = false;
            while (BootHandler.IsBooting && Time.realtimeSinceStartup - t0 < 90f)
            {
                if (!shot && Time.realtimeSinceStartup - t0 > 3f)
                {
                    shot = true;
                    Msg(State("ground, F5 during the start-up"));
                    if (sizeCheck) Msg(CheckSizes("ground, F5 during the start-up", parts, 1f, 0.6f, false));
                    yield return Shot("ground_f5_during_start");
                }
                yield return null;
            }
            Msg("start-up sequence over after " + (Time.realtimeSinceStartup - t0).ToString("0.0", CultureInfo.InvariantCulture) + " s, booting=" + BootHandler.IsBooting);
            yield return Wait(2f);
            Msg(State("ground, F5 after the start-up (expect LegacyCanvas, forcedHud)"));
            if (sizeCheck) Msg(CheckSizes("ground, F5 after the start-up", parts, 0.7f, 0.6f, true));
            if (layoutCheck)
            {
                IEnumerator l = GroundLayoutAfter();
                while (l.MoveNext()) yield return l.Current;
            }
            yield return Shot("ground_f5_after_start");
            Call("ExitWtView", cam, F("returnState"));
            yield return Wait(2f);
            Msg(State("ground, cockpit after the start-up (expect Physical3D, overlayCam on)"));
            if (sizeCheck) Msg(CheckSizes("ground, cockpit after the start-up", parts, 1f, 1f, false));
            Msg(CockpitHudObjects());
            yield return Shot("ground_cockpit_after_start");
            Call("EnterWtView", cam, aircraft);
            yield return Wait(2f);
            Msg(State("ground, F5 again"));
            if (sizeCheck) Msg(CheckSizes("ground, F5 again", parts, 0.7f, 0.6f, true));
            cam.currentState.ChangeState(cam);
            yield return Wait(2f);
            Msg(State("ground, after Switch View from F5 (expect cockpit, Physical3D)"));
            if (sizeCheck) Msg(CheckSizes("ground, after Switch View from F5", parts, 1f, 1f, false));
            Msg(CockpitHudObjects());
            SetF("InstructorOn", false);
            throttle = 0f;
            yield return Wait(1f);
            Msg("health at the end: " + Health());
        }

        /// <summary>
        /// The aircraft did not come from the game's own menus, so those are still open: closes them the way the game
        /// does after its own spawn.
        /// </summary>
        private IEnumerator CloseSpawnMenus()
        {
            GameplayUI ui = SceneSingleton<GameplayUI>.i;
            if (ui != null)
            {
                ui.CloseJoinMenu();
                ui.HideSelectAirbase();
            }
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            Msg(MapState("map before"));
            if (map != null)
            {
                // The map can be left laid out full screen with its "maximized" flag already cleared (the
                // game's own spawn menus were skipped); a full maximize / minimize cycle puts it right.
                DynamicMap.AllowedToOpen = true;   // the join menu, still open behind the scenes, holds this off
                if (!DynamicMap.mapMaximized) map.Maximize();
                yield return null;
                map.Minimize();
            }
            yield return null;
            Msg(MapState("map after Minimize"));
        }

        private IEnumerator Run()
        {
            mcType = AccessTools.TypeByName("MouseAimFlight.MouseAimController");
            settingsType = AccessTools.TypeByName("MouseAimFlight.Settings");
            Msg("mod types: controller=" + (mcType != null) + " settings=" + (settingsType != null));
            if (mcType == null || settingsType == null) yield break;

            // ---- mission
            Player player = null;
            float t = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - t < 420f)
            {
                if (MissionManager.CurrentMission != null && NetworkSceneSingleton<Spawner>.i != null && GameManager.GetLocalPlayer<Player>(out player) && player != null) break;
                yield return new WaitForSecondsRealtime(1f);
            }
            if (player == null) { Msg("FAIL: no local player / mission after 420 s"); yield break; }
            Msg("mission running, local player found; gameState=" + GameManager.gameState);
            if (extraMods && !fromMenu)
            {
                fromMenu = true;
                IEnumerator again = FromTheMenu();
                while (again.MoveNext()) yield return again.Current;
                again = Run();
                while (again.MoveNext()) yield return again.Current;
                yield break;
            }
            TakeInput();
            yield return new WaitForSecondsRealtime(6f);

            FactionHQ[] hqs = FactionRegistry.GetSortedHQs();
            Msg("factions: " + hqs.Length);
            if (hqs.Length == 0) { Msg("FAIL: no faction"); yield break; }
            FactionHQ hq = hqs[0];
            player.SetFaction(hq, true);
            yield return new WaitForSecondsRealtime(3f);
            Msg("player HQ set: " + (player.HQ != null ? player.HQ.name : "null"));
            if (screenHeight > 0)
            {
                // before there is an aircraft: some of its HUD keeps the size of the screen it was made on
                Screen.SetResolution(screenHeight * 16 / 9, screenHeight, FullScreenMode.Windowed);
                yield return new WaitForSecondsRealtime(1.5f);
            }
            Msg("screen " + Screen.width + "x" + Screen.height);

            // ---- aircraft
            AircraftDefinition def = null, partial = null;
            foreach (AircraftDefinition d in Resources.FindObjectsOfTypeAll<AircraftDefinition>())
            {
                if (d == null || d.unitPrefab == null) continue;
                AircraftParameters ap = d.aircraftParameters;
                Msg("aircraft definition: prefab=" + d.unitPrefab.name + " name=" + d.unitName + " code=" + d.code +
                    (ap == null ? "" : " takeoff=" + ap.takeoffSpeed + " landing=" + ap.landingSpeed + " corner=" + ap.cornerSpeed + " verticalLanding=" + ap.verticalLanding));
                if (string.Equals(d.unitPrefab.name, wantAircraft, StringComparison.OrdinalIgnoreCase)) def = d;
                else if (partial == null && d.unitPrefab.name.IndexOf(wantAircraft, StringComparison.OrdinalIgnoreCase) >= 0) partial = d;
            }
            if (def == null) def = partial;
            if (def == null) { Msg("FAIL: no aircraft definition matching " + wantAircraft); yield break; }
            CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
            Vector3 basePos = cam != null ? cam.transform.position : Vector3.zero;
            GlobalPosition gp = GlobalPositionExtensions.ToGlobalPosition(basePos);
            gp = new GlobalPosition(gp.x, altitude, gp.z);
            if (roughCheck || lowCheck || guardCheck) gp = new GlobalPosition(-16400f, altitude, -700f);     // Ignus Archipelago: 40 km of open sea to the north
            Quaternion rot = Quaternion.identity;
            if (runwayCheck && !FinalApproach(ref gp, ref rot)) { Msg("FAIL: no runway"); yield break; }
            Msg("spawning " + def.unitPrefab.name + " at " + gp + ", " + speed + " m/s");
            if (ground)
            {
                // the game's own route: out of a hangar of one of the faction's airbases, engines off, cockpit
                // start-up sequence waiting for the first throttle input
                bool allowed = false;
                foreach (Airbase ab in hq.GetAirbases())
                {
                    if (ab == null) continue;
                    Airbase.TrySpawnResult r = ab.TrySpawnAircraft(player, def, default(LiveryKey), new Loadout(), null, 0.7f);
                    Msg("airbase " + ab.name + ": allowed=" + r.Allowed + " delayed=" + r.DelayedSpawn);
                    if (r.Allowed) { allowed = true; break; }
                }
                if (!allowed) { Msg("FAIL: no airbase of the faction could spawn " + def.unitPrefab.name); yield break; }
            }
            else
            {
                Loadout loadout = sizeCheck ? VariedLoadout(def.unitPrefab) : heavy ? HeavyLoadout(def.unitPrefab) : light ? LightLoadout(def.unitPrefab) : new Loadout();     // empty = the aircraft's default one
                Aircraft spawned = NetworkSceneSingleton<Spawner>.i.SpawnAircraft(player, def.unitPrefab, loadout, heavy ? 1f : light ? 0.15f : 0.7f, default(LiveryKey), gp, rot, rot * Vector3.forward * speed, null, hq, "MAFPROBE", 1f, 1f);
                Msg("SpawnAircraft returned " + (spawned != null ? spawned.name : "null"));
            }
            t = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - t < (ground ? 90f : 30f))
            {
                if (GameManager.GetLocalAircraft(out aircraft) && aircraft != null) break;
                yield return null;
            }
            if (aircraft == null) { Msg("FAIL: the local player never got the aircraft"); yield break; }
            holdThrottle = true;
            cam = SceneSingleton<CameraStateManager>.i;
            SetF("InstructorOn", false);
            yield return Wait(1f);
            IEnumerator menus = CloseSpawnMenus();
            while (menus.MoveNext()) yield return menus.Current;
            foreach (MissionManagerDebugGui dbg in UnityEngine.Object.FindObjectsByType<MissionManagerDebugGui>(FindObjectsSortMode.None)) dbg.enabled = false;
            yield return Wait(1f);
            Msg(State("spawned, stock controls"));
            Msg("health after spawn: " + Health());
            if (hudCheck)
            {
                IEnumerator h = HudScenario(cam);
                while (h.MoveNext()) yield return h.Current;
                yield break;
            }
            if (outlineCheck)
            {
                IEnumerator o = OutlineScenario();
                while (o.MoveNext()) yield return o.Current;
                yield break;
            }
            if (rangeCheck)
            {
                IEnumerator r = RangeScenario(cam);
                while (r.MoveNext()) yield return r.Current;
                yield break;
            }
            if (guardCheck)
            {
                IEnumerator g = GuardScenario(cam);
                while (g.MoveNext()) yield return g.Current;
                yield break;
            }
            if (vortexCheck)
            {
                IEnumerator v = VortexScenario(cam);
                while (v.MoveNext()) yield return v.Current;
                yield break;
            }
            if (sizeCheck && !ground)
            {
                IEnumerator z = SizeScenario(cam);
                while (z.MoveNext()) yield return z.Current;
                yield break;
            }
            if ((layoutCheck || holdCheck || hillCheck || swingCheck || rollCheck || scan.Length > 0 || skim.Length > 0 || turns.Length > 0 || roughCheck || lowCheck || runwayCheck || textCheck || keep.Length > 0) && !ground)
            {
                IEnumerator l = layoutCheck ? LayoutScenario(cam) : holdCheck ? HoldScenario(cam) : hillCheck ? HillScenario(cam) : swingCheck ? SwingScenario(cam) : rollCheck ? RollScenario(cam) : scan.Length > 0 ? ScanScenario(cam) : skim.Length > 0 ? SkimScenario(cam) : turns.Length > 0 ? TurnScenario(cam) : roughCheck ? RoughScenario(cam) : lowCheck ? LowScenario(cam) : runwayCheck ? RunwayScenario(cam) : textCheck ? TextsScenario(cam) : KeepScenario(cam);
                while (l.MoveNext()) yield return l.Current;
                yield break;
            }
            if (ground)
            {
                IEnumerator g = GroundScenario(cam);
                while (g.MoveNext()) yield return g.Current;
                yield break;
            }
            // hands off for a while first: what the aircraft does on the game's own controls
            yield return Wait(stockSeconds);
            Msg(State("stock controls, hands off " + stockSeconds + " s"));
            Msg("health: " + Health());
            Msg("filter=" + (aircraft.GetControlsFilter() != null ? aircraft.GetControlsFilter().GetType().Name : "none") + " gear=" + aircraft.gearDeployed);
            try { aircraft.SetGear(false); } catch (Exception e) { Msg("SetGear failed: " + e.Message); }
            yield return Wait(2f);
            yield return Shot("cockpit_stock");

            // ---- mouse aim in the cockpit
            SetF("AimDir", Vector3.ProjectOnPlane(aircraft.cockpit.xform.forward, Vector3.up).normalized);
            SetF("LookDir", F("AimDir"));
            SetF("InstructorOn", true);
            yield return Wait(6f);
            Msg(State("cockpit, mouse aim 6 s, aim level ahead"));
            yield return Shot("cockpit_mouseaim");

            // ---- third-person view
            Call("EnterWtView", cam, aircraft);
            yield return Wait(2f);
            Msg(State("F5 view entered"));
            Msg(MapState("map in F5"));
            yield return Shot("f5_fixed_level");
            Vector3 ahead = Vector3.ProjectOnPlane(aircraft.cockpit.xform.forward, Vector3.up).normalized;
            // rotorcraft: the aim's elevation is the nose attitude asked for, and nose-up means slowing down and then
            // backing up - keep them slightly nose-down so that they stay in forward flight
            bool rotorcraft = aircraft.GetControlsFilter() is HeloControlsFilter;
            SetF("AimDir", (Quaternion.AngleAxis(70f, Vector3.up) * ahead + Vector3.up * (rotorcraft ? -0.09f : 0.15f)).normalized);
            yield return Wait(3f);
            Msg(State("F5, turning toward aim 70 right, 3 s"));
            yield return Shot("f5_fixed_turning");
            yield return Wait(7f);
            Msg(State("F5, 10 s after the aim moved"));
            SetCfg("ThirdPersonHudLayout", "Upright");
            SetF("AimDir", (Quaternion.AngleAxis(-60f, Vector3.up) * (Vector3)F("AimDir")).normalized);
            yield return Wait(3f);
            yield return Shot("f5_upright_turning");
            SetCfg("ThirdPersonHudLayout", "Stock");
            yield return Wait(1.5f);
            yield return Shot("f5_stock_layout");
            SetCfg("ThirdPersonHudLayout", "Fixed");
            yield return Wait(6f);
            Msg(State("F5, after the second turn"));

            // ---- the game's Switch View key (tap): the camera manager calls ChangeState on the current state
            cam.currentState.ChangeState(cam);
            yield return Wait(2f);
            Msg(State("after Switch View from F5 (expect cockpit, Physical3D)"));
            yield return Shot("cockpit_after_switch_view");

            // ---- F5 with the game HUD switched off in the mod's settings (shows what the game itself draws)
            Call("EnterWtView", cam, aircraft);
            yield return Wait(1f);
            SetCfg("ThirdPersonGameHud", "false");
            yield return Wait(2f);
            Msg(State("F5 with ThirdPersonGameHud off (expect Physical3D kept)"));
            yield return Shot("f5_gamehud_off");
            SetCfg("ThirdPersonGameHud", "true");
            yield return Wait(2f);
            Msg(State("F5 with ThirdPersonGameHud on again"));
            Call("ExitWtView", cam, F("returnState"));
            yield return Wait(2f);
            Msg(State("after leaving F5 with the F5 route (expect cockpit, Physical3D)"));

            // ---- stock chase view of the game, then back: the mod must stay out of it
            cam.SwitchState(cam.chaseState);
            yield return Wait(2f);
            Msg(State("stock chase view (mod view off)"));
            // a mod message where the game shows no report line: it must appear in the mod's own text
            AccessTools.Method(mcType, "Report").Invoke(null, new object[] { "Probe message <b>TEST</b>" });
            yield return Wait(0.5f);
            Msg("toast=" + F("toast") + " toastAlone=" + F("toastAlone"));
            yield return Shot("stock_chase_view");
            cam.currentState.ChangeState(cam);
            yield return Wait(1.5f);
            Msg(State("stock chase view + Switch View (expect CameraTVState)"));
            cam.SwitchState(cam.cockpitState);
            yield return Wait(1.5f);

            // ---- a dive and recovery on the instructor, then the flight record
            Vector3 lvl = Vector3.ProjectOnPlane(aircraft.cockpit.xform.forward, Vector3.up).normalized;
            SetF("AimDir", (lvl - Vector3.up * 0.7f).normalized);
            yield return Wait(6f);
            Msg(State("dive entry, aim 35 down, 6 s"));
            SetF("AimDir", lvl);
            yield return Wait(8f);
            Msg(State("recovery to level, 8 s"));
            Call("SaveRecording");
            yield return Wait(1f);
            SetF("InstructorOn", false);
            yield return Wait(1f);
            Msg(State("end, stock controls"));
            Msg("health at the end: " + Health());
            yield return Shot("cockpit_end");
        }
    }
}
