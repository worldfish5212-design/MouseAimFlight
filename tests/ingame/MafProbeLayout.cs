// MafProbeLayout - the HUD layout editor of the F5 view (run-ingame.ps1 -Layout).
//
// The editor reads the mouse in one place, HudEditor.ReadPointer, and the probe answers there; the keys are the probe's
// anyway (TakeInput). Everything after that is the real thing: the editor's frames, the game's HUD objects, the config
// file.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using HarmonyLib;
using NuclearOption.Networking;
using NuclearOption.PhysicalHUD;
using NuclearOption.SavedMission;
using UnityEngine;
using UnityEngine.EventSystems;

namespace MafProbe
{
    public sealed partial class MafProbePlugin
    {
        // ------------------------------------------------------------------ simulated input

        private static bool simPointer, simLeft, simRight, simFire;
        private static float simX, simY, simWheel;
        private static float simPitch, simRoll, simYaw;     // added to the stick of keyboard and joystick (pitch: > 0 nose down)
        private static int shots;

        private static bool ReadPointerPrefix(ref float x, ref float y, ref bool left, ref bool right, ref float wheel)
        {
            if (!simPointer) return true;
            x = simX;
            y = simY;
            left = simLeft;
            right = simRight;
            wheel = simWheel;
            simWheel = 0f;
            return false;
        }

        private static void GetButtonPostfix(string actionName, ref bool __result)
        {
            if (simFire && actionName == "Fire") __result = true;
        }

        private static string simButton;        // a button of the game, or two of them ("a|b"), pressed in one frame
        private static int simButtonFrame;

        private static void GetButtonDownPostfix(string actionName, ref bool __result)
        {
            if (simButton != null && Time.frameCount == simButtonFrame && Array.IndexOf(simButton.Split('|'), actionName) >= 0) __result = true;
        }

        private static bool NightVisionOn
        {
            get { return ((Behaviour)AccessTools.Field(typeof(NightVision), "postProcessing").GetValue(AccessTools.Field(typeof(NightVision), "i").GetValue(null))).enabled; }
        }

        private static void GetAxisPostfix(string actionName, ref float __result)
        {
            if (actionName == "Pitch") __result += simPitch;
            else if (actionName == "Roll") __result += simRoll;
            else if (actionName == "Yaw") __result += simYaw;
        }

        private static bool FirePrefix()
        {
            shots++;
            return false;       // counted, not fired
        }

        [DllImport("user32.dll")] private static extern IntPtr GetActiveWindow();
        [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint process);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentProcessId();
        [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr h, ref WinPoint p);
        [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int dx, int dy, int data, UIntPtr extra);
        [StructLayout(LayoutKind.Sequential)] private struct WinPoint { public int X, Y; }

        // ------------------------------------------------------------------ into the editor

        private object Editor { get { return F("hudEditor"); } }
        private object Parts { get { return F("hudParts"); } }
        private static object Get(object o, string name)
        {
            const BindingFlags any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            FieldInfo f = o.GetType().GetField(name, any);
            return f != null ? f.GetValue(o) : o.GetType().GetProperty(name, any).GetValue(o, null);
        }

        private bool EditorOpen { get { return (bool)Get(Editor, "Open"); } }
        private string Text { get { return (string)Cfg("ThirdPersonHudArrangement").BoxedValue; } }
        private static string UnitKey(object u) { return (string)Get(u, "Key"); }
        private static Rect ScreenOf(object u) { return (Rect)Get(u, "Screen"); }

        private List<object> Units()
        {
            List<object> l = new List<object>();
            foreach (object u in (IEnumerable)Get(Editor, "units")) l.Add(u);
            return l;
        }

        private object Unit(string key)
        {
            foreach (object u in Units()) if (UnitKey(u) == key) return u;
            return null;
        }

        private List<object> AllUnits()
        {
            List<object> l = new List<object>();
            foreach (string field in new string[] { "data", "panels" })
                foreach (object u in (Array)Get(Parts, field)) l.Add(u);
            return l;
        }

        private static List<RectTransform> Pieces(object u)
        {
            List<RectTransform> l = new List<RectTransform>();
            foreach (object p in (IEnumerable)Get(u, "Pieces"))
            {
                RectTransform r = (RectTransform)Get(p, "Part");
                if (r != null) l.Add(r);
            }
            return l;
        }

        private object Place(string key)
        {
            object a = Get(Parts, "Arrangement");
            return a.GetType().GetProperty("Item").GetValue(a, new object[] { key });
        }

        private Vector2 MoveOf(string key) { return (Vector2)Get(Place(key), "Move"); }
        private float SizeOf(string key) { return (float)Get(Place(key), "Size"); }

        // ------------------------------------------------------------------ checks

        private sealed class Stand
        {
            public string Key;
            public RectTransform T;
            public Vector2 Pos;
            public Vector3 Scale;
            public Vector3 World;       // pixels
            public float Size;
        }

        private List<Stand> Note(List<object> units)
        {
            List<Stand> l = new List<Stand>();
            foreach (object u in units)
                foreach (RectTransform r in Pieces(u))
                    l.Add(new Stand { Key = UnitKey(u), T = r, Pos = r.anchoredPosition, Scale = r.localScale, World = r.position, Size = r.lossyScale.x });
            return l;
        }

        /// <summary>Is every part where (and as large as) it was when noted?</summary>
        private string SameAs(List<Stand> was)
        {
            string s = "";
            int n = 0;
            foreach (Stand w in was)
            {
                if (w.T == null) continue;
                n++;
                if ((w.T.anchoredPosition - w.Pos).magnitude > 0.05f || (w.T.localScale - w.Scale).magnitude > 0.001f)
                    s += " " + w.Key + "/" + w.T.name + " by " + (w.T.anchoredPosition - w.Pos).ToString("0.00") + " x" + (w.T.localScale.x / w.Scale.x).ToString("0.00");
            }
            return n == 0 ? "nothing noted" : s;
        }

        private void Check(bool ok, string what)
        {
            Msg((ok ? "PASS " : "FAIL ") + what);
        }

        private static string Num(float v) { return v.ToString("0.##", CultureInfo.InvariantCulture); }
        private static string Vec(Vector2 v) { return "(" + Num(v.x) + ", " + Num(v.y) + ")"; }

        private string UnitLine(object u)
        {
            Rect r = ScreenOf(u);
            float px = Screen.height / 1080f;
            return UnitKey(u).PadRight(9) + " seen=" + Get(u, "Seen") + " middle=" + Vec((Vector2)Get(u, "Middle")) + " move=" + Vec((Vector2)Get(u, "Move")) + " rest=" + Vec((Vector2)Get(u, "Rest")) +
                   " grown=" + Num((float)Get(u, "Grown")) + " frame from the centre, units: x " + Num((r.xMin - Screen.width * 0.5f) / px) + ".." + Num((r.xMax - Screen.width * 0.5f) / px) +
                   " y " + Num((Screen.height * 0.5f - r.yMax) / px) + ".." + Num((Screen.height * 0.5f - r.yMin) / px);
        }

        private bool OnScreen(object u)
        {
            Rect r = ScreenOf(u);
            return r.xMin > -1f && r.yMin > -1f && r.xMax < Screen.width + 1f && r.yMax < Screen.height + 1f;
        }

        /// <summary>A point where the editor takes this unit and no other; false when there is none.</summary>
        private bool PointOn(object u, out Vector2 at)
        {
            MethodInfo unitAt = AccessTools.Method(Editor.GetType(), "UnitAt");
            Rect window = (Rect)Get(Editor, "window"), r = ScreenOf(u);
            for (int i = 0; i < 400; i++)
            {
                // from the middle outwards
                float a = i * 2.4f, d = Mathf.Sqrt(i / 400f) * 0.7f;
                at = r.center + new Vector2(Mathf.Cos(a) * d * r.width, Mathf.Sin(a) * d * r.height);
                if (at.x < 1f || at.y < 1f || at.x > Screen.width - 1f || at.y > Screen.height - 1f || window.Contains(at)) continue;
                if (unitAt.Invoke(Editor, new object[] { at }) == u) return true;
            }
            at = r.center;
            return false;
        }

        /// <summary>Pixels from the top left corner.</summary>
        private static Rect OnScreen(RectTransform t)
        {
            Vector3[] c = new Vector3[4];
            t.GetWorldCorners(c);
            return Rect.MinMaxRect(Mathf.Min(c[0].x, c[2].x), Screen.height - Mathf.Max(c[0].y, c[2].y), Mathf.Max(c[0].x, c[2].x), Screen.height - Mathf.Min(c[0].y, c[2].y));
        }

        private static string Edges(Rect r) { return "x " + Num(r.xMin) + ".." + Num(r.xMax) + " y " + Num(r.yMin) + ".." + Num(r.yMax); }

        /// <summary>
        /// The damage figure of an undamaged aircraft and the missile list are not on the screen while the player arranges:
        /// their frames have to be those of what will be there.
        /// </summary>
        private IEnumerator HiddenPartsCheck()
        {
            StatusDisplay sd = SceneSingleton<FlightHud>.i.statusAnchor.GetComponentInChildren<StatusDisplay>(true);
            object damage = Unit("damage"), threats = Unit("threats");
            if (sd != null && damage != null)
            {
                Rect drawn = OnScreen((RectTransform)sd.transform), frame = ScreenOf(damage);
                Check((drawn.min - frame.min).magnitude < 1.5f && (drawn.max - frame.max).magnitude < 1.5f, "the frame of the damage figure: " + Edges(frame) + ", the figure " + Edges(drawn) + ", its scale " + Num(sd.transform.localScale.x));
            }
            else Check(false, "damage figure " + (sd != null) + ", its frame " + (damage != null));
            if (threats == null) { Check(false, "no frame for the missile list"); yield break; }
            RectTransform list = Pieces(threats)[0];
            GameObject prefab = (GameObject)AccessTools.Field(typeof(ThreatList), "threatItemPrefab").GetValue(list.GetComponent<ThreatList>());
            List<GameObject> rows = new List<GameObject>();
            foreach (string t in new string[] { "Missile [Optical] 12.3nm", "Missile [SARH] 9.9km", "Missile [IR] 850m" })
            {
                GameObject row = Instantiate(prefab, list, false);
                row.SetActive(true);
                ((UnityEngine.UI.Text)AccessTools.Field(typeof(ThreatItem), "text").GetValue(row.GetComponent<ThreatItem>())).text = t;
                rows.Add(row);
            }
            // The game writes the distance anew in every frame, and it takes a few of those until the rows, which size
            // themselves, stand one above the other.
            for (int i = 0; i < 8; i++)
            {
                foreach (GameObject row in rows)
                {
                    UnityEngine.UI.Text t = (UnityEngine.UI.Text)AccessTools.Field(typeof(ThreatItem), "text").GetValue(row.GetComponent<ThreatItem>());
                    t.text = i % 2 == 0 ? t.text + " " : t.text.TrimEnd();
                }
                yield return null;
            }
            yield return Frames(2);
            Rect listed = ScreenOf(threats);
            bool inside = true;
            string s = "";
            foreach (GameObject row in rows)
            {
                Rect r = OnScreen((RectTransform)row.transform);
                inside = inside && r.xMin > listed.xMin - 2f && r.xMax < listed.xMax + 2f && r.yMin > listed.yMin - 2f && r.yMax < listed.yMax + 2f;
                s += "; " + Edges(r);
            }
            Check(inside, "three rows in the missile list, frame " + Edges(listed) + s);
            yield return Shot("missile_rows");
            foreach (GameObject row in rows) Destroy(row);
            yield return Frames(2);
        }

        private bool IsSize(string key, float size) { return Mathf.Abs(SizeOf(key) - size) < 0.001f; }

        private static IEnumerator Frames(int n)
        {
            for (int i = 0; i < n; i++) yield return null;
        }

        private static void PointAt(Vector2 at) { simX = at.x; simY = at.y; }

        private IEnumerator DragMouse(Vector2 from, Vector2 by)
        {
            PointAt(new Vector2(5f, 5f));       // away from the part handled last, which would keep the mouse
            yield return null;
            PointAt(from);
            yield return null;
            yield return null;
            simLeft = true;
            yield return null;
            for (int i = 1; i <= 8; i++)
            {
                PointAt(from + by * (i / 8f));
                yield return null;
            }
            yield return null;
            simLeft = false;
            yield return null;
            yield return null;
        }

        private IEnumerator ClickAt(Vector2 at, bool right)
        {
            PointAt(new Vector2(5f, 5f));
            yield return null;
            PointAt(at);
            yield return null;
            yield return null;
            if (right) simRight = true; else simLeft = true;
            yield return null;
            yield return null;
            simLeft = simRight = false;
            yield return null;
            yield return null;
        }

        private IEnumerator ClickButton(int button)
        {
            Rect r = ((Rect[])Get(Editor, "buttons"))[button];
            return ClickAt(r.center, false);
        }

        private IEnumerator OpenEditor()
        {
            simKey = KeyCode.F11;
            yield return null;
            yield return null;
            yield return null;
        }

        private static bool OwnFlagSet { get { return ((int)CursorManager.GetFlags() & (1 << 20)) != 0; } }

        private string EditorState()
        {
            Rewired.Mouse m = Rewired.ReInput.controllers.Mouse;
            return "open=" + EditorOpen + " holdsMouse=" + Get(Editor, "HoldsMouse") + " cursor=" + Cursor.visible + "/" + Cursor.lockState + " flags=" + (int)CursorManager.GetFlags() +
                   " gameMouse=" + (m != null ? m.enabled.ToString() : "none") + " shield=" + (GameObject.Find("MouseAimFlight HUD editor") != null || (UnityEngine.Object)Get(Editor, "shield") != null) +
                   " saveOnSet=" + ((ConfigFile)AccessTools.Field(settingsType, "File").GetValue(null)).SaveOnConfigSet + (Application.isFocused ? "" : " (window behind another)");
        }

        /// <summary>After the editor has closed by any way: nothing of it is left.</summary>
        private void CheckClosed(string how, bool cursorMayShow)
        {
            Rewired.Mouse m = Rewired.ReInput.controllers.Mouse;
            // behind another window the game keeps its mouse off, and the editor gives it back when the window is in front again
            bool ok = !EditorOpen && (!Application.isFocused || !(bool)Get(Editor, "HoldsMouse") && (m == null || m.enabled)) && !OwnFlagSet && (UnityEngine.Object)Get(Editor, "shield") == null &&
                      ((ConfigFile)AccessTools.Field(settingsType, "File").GetValue(null)).SaveOnConfigSet && (cursorMayShow || !Cursor.visible);
            Check(ok, "closed by " + how + ": " + EditorState());
        }

        /// <summary>The line of the arrangement in the config file on the disk.</summary>
        private string TextOnDisk() { return OnDisk("ThirdPersonHudArrangement"); }

        private static string OnDisk(string setting)
        {
            foreach (string line in File.ReadAllLines(Path.Combine(BepInEx.Paths.ConfigPath, "mouseaim.flight.instructor.cfg")))
                if (line.StartsWith(setting + " =")) return line.Substring(line.IndexOf('=') + 1).Trim();
            return "(no such line)";
        }

        private void SetArrangement(string text) { Cfg("ThirdPersonHudArrangement").BoxedValue = text; }

        // ------------------------------------------------------------------ the scenario

        private FakeSettingsWindow settingsWindow;
        private static bool pointerTaken;

        /// <summary>The simulated mouse, gear up, straight ahead on the instructor. True for a rotorcraft.</summary>
        private bool LayoutStart()
        {
            Harmony h = new Harmony("mafprobe.layout");
            Type editor = AccessTools.TypeByName("MouseAimFlight.HudEditor");
            if (!pointerTaken)
            {
                h.Patch(AccessTools.Method(editor, "ReadPointer"), new HarmonyMethod(typeof(MafProbePlugin), "ReadPointerPrefix"));
                h.Patch(AccessTools.Method(typeof(Pilot), "Fire"), new HarmonyMethod(typeof(MafProbePlugin), "FirePrefix"));
            }
            pointerTaken = true;
            simPointer = true;
            simX = simY = 5f;
            bool rotorcraft = aircraft.GetControlsFilter() is HeloControlsFilter;
            try { if (!rotorcraft) aircraft.SetGear(false); } catch (Exception e) { Msg("SetGear failed: " + e.Message); }
            Vector3 ahead = Vector3.ProjectOnPlane(aircraft.cockpit.xform.forward, Vector3.up).normalized;
            SetF("AimDir", (ahead + Vector3.up * (rotorcraft ? -0.09f : 0.03f)).normalized);
            SetF("LookDir", ahead);
            SetF("InstructorOn", true);
            // the stand-in for ConfigurationManager, on an object of its own if the game has done away with BepInEx's
            PluginInfo info = Chainloader.PluginInfos[FakeSettingsWindow.Guid];
            settingsWindow = info.Instance as FakeSettingsWindow;
            if (settingsWindow == null)
            {
                GameObject go = new GameObject("MafProbeSettingsWindow");
                DontDestroyOnLoad(go);
                go.hideFlags = HideFlags.HideAndDontSave;
                settingsWindow = go.AddComponent<FakeSettingsWindow>();
                AccessTools.Property(typeof(PluginInfo), "Instance").SetValue(info, settingsWindow, null);
            }
            return rotorcraft;
        }

        /// <summary>Only how the aircraft flies on while the editor is open, with a flight record of each part.</summary>
        private IEnumerator HoldScenario(CameraStateManager cam)
        {
            bool rotorcraft = LayoutStart();
            yield return Wait(3f);
            Call("EnterWtView", cam, aircraft);
            yield return Wait(1.5f);
            IEnumerator turn = rotorcraft ? null : WideTurnCheck();
            while (turn != null && turn.MoveNext()) yield return turn.Current;
            IEnumerator hold = HoldChecks(cam, rotorcraft);
            while (hold.MoveNext()) yield return hold.Current;
            IEnumerator climb = rotorcraft ? null : ClimbCheck();
            while (climb != null && climb.MoveNext()) yield return climb.Current;
            Msg("end of the hold checks; mod errors: " + F("errorCount"));
        }

        // ------------------------------------------------------------------ the game left and started again

        private float Setting(string name) { return (float)Cfg(name).BoxedValue; }

        private string Arranged()
        {
            return "\"" + Text + "\", sizes " + Num(Setting("ThirdPersonHudScale")) + " and " + Num(Setting("ThirdPersonPanelScale")) + ", sensitivity " + Num(Setting("FreeLookSensitivity"));
        }

        private string ArrangedOnDisk()
        {
            return "\"" + TextOnDisk() + "\", sizes " + Num(float.Parse(OnDisk("ThirdPersonHudScale"), CultureInfo.InvariantCulture)) + " and " + Num(float.Parse(OnDisk("ThirdPersonPanelScale"), CultureInfo.InvariantCulture)) +
                   ", sensitivity " + Num(float.Parse(OnDisk("FreeLookSensitivity"), CultureInfo.InvariantCulture));
        }

        /// <summary>Where every part is on the screen, for a comparison with another start of the game.</summary>
        private void WritePlaces(string name)
        {
            List<string> lines = new List<string>();
            foreach (Stand s in Note(AllUnits()))
                lines.Add(s.Key + "/" + s.T.name.Replace(' ', '_') + " " + s.World.x.ToString("0.0", CultureInfo.InvariantCulture) + " " + s.World.y.ToString("0.0", CultureInfo.InvariantCulture) + " " + s.Size.ToString("0.0000", CultureInfo.InvariantCulture));
            File.WriteAllLines(Path.Combine(outDir, name + ".txt"), lines.ToArray());
        }

        private void Sizes(float data, float panels)
        {
            Cfg("ThirdPersonHudScale").BoxedValue = data;
            Cfg("ThirdPersonPanelScale").BoxedValue = panels;
        }

        private static IEnumerator ToTheMenu()
        {
            NuclearOption.Networking.NetworkManagerNuclearOption.i.Stop(true);      // what the pause menu's button does
            yield return new WaitForSecondsRealtime(2f);
            float t0 = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup < t0 + 60f && (!UnityEngine.SceneManagement.SceneManager.GetSceneByName("MainMenu").isLoaded || NuclearOption.Networking.NetworkManagerNuclearOption.IsLoadingScene)) yield return null;
            yield return new WaitForSecondsRealtime(3f);
        }

        private bool StartMission(string name)
        {
            NuclearOption.SavedMission.Mission mission;
            if (!NuclearOption.BuildScripts.CommandLineArgParser.TryLoadMission(name, out mission)) { Check(false, "no such mission"); return false; }
            MissionManager.SetMission(mission, false);
            NuclearOption.Networking.NetworkManagerNuclearOption.i.StartHost(new NuclearOption.Networking.HostOptions(NuclearOption.Networking.SocketType.Offline, GameState.SinglePlayer, mission.MapKey));
            return true;
        }

        /// <summary>
        /// This test goes straight into a mission, while the mod loader is still at work on the aircraft of the other mods. A
        /// player comes from the main menu, when they are all there, and that makes a difference: with every mission the game
        /// works out the lift of all the airfoils it knows by then, and an aircraft that comes later flies with the first of
        /// them. So: wait for the aircraft, back to the menu, and the same mission again.
        /// </summary>
        private IEnumerator FromTheMenu()
        {
            string name = MissionManager.CurrentMission.Name;
            float t0 = Time.realtimeSinceStartup;
            while (!Encyclopedia.i.aircraft.Exists(d => d != null && d.unitPrefab != null && d.unitPrefab.name.IndexOf(wantAircraft, StringComparison.OrdinalIgnoreCase) >= 0) && Time.realtimeSinceStartup < t0 + 300f)
                yield return new WaitForSecondsRealtime(1f);
            yield return new WaitForSecondsRealtime(5f);
            Msg("the aircraft is there after " + (Time.realtimeSinceStartup - t0).ToString("0") + " s, " + Encyclopedia.i.aircraft.Count + " aircraft in all; once more from the main menu: " + name);
            IEnumerator leave = ToTheMenu();
            while (leave.MoveNext()) yield return leave.Current;
            if (StartMission(name)) yield return new WaitForSecondsRealtime(3f);
        }

        /// <summary>
        /// The arrangement over the end of the game, in three starts that hand on the config file (run-ingame.ps1 -SeedConfig).
        /// "edit" arranges, closes the editor, opens it again for one more change and quits in the middle of it. "check", which
        /// may be on another map and in another aircraft, finds all of that without opening the editor, and then puts
        /// everything back with one click. "stock" finds the game's own HUD again.
        /// "menu" is the first two in one go: not the game ends but only the mission, and another one is started.
        /// </summary>
        private IEnumerator KeepScenario(CameraStateManager cam)
        {
            LayoutStart();
            yield return Wait(3f);
            Call("EnterWtView", cam, aircraft);
            yield return Wait(1.5f);
            float px = Screen.height / 1080f;
            Msg("started with " + Arranged() + "; in the file " + ArrangedOnDisk());
            WritePlaces("places_at_start");
            if (keep == "stock")
            {
                List<Stand> now = Note(AllUnits());
                bool plain = Text.Length == 0 && Setting("ThirdPersonHudScale") == 1f && Setting("ThirdPersonPanelScale") == 1f;
                Sizes(1f, 1f);
                SetArrangement("");
                yield return Frames(3);
                Check(plain && SameAs(now).Length == 0, "started again after Reset all: the game's own HUD, " + Arranged() + SameAs(now));
                yield return Shot("stock_again");
                yield break;
            }
            if (keep == "edit" || keep == "menu")
            {
                yield return OpenEditor();
                yield return Wait(0.5f);
                Array sliders = (Array)Get(Editor, "sliders");
                float[] to = { 0.1f, -0.1f, 0.15f };        // of the length of the slider: 110 %, 90 %, more sensitive
                IEnumerator d;
                for (int i = 0; i < 3; i++)
                {
                    Rect bar = (Rect)Get(sliders.GetValue(i), "Bar");
                    d = DragMouse(new Vector2(bar.x + bar.width * 0.5f, bar.center.y), new Vector2(bar.width * to[i], 0f));
                    while (d.MoveNext()) yield return d.Current;
                }
                string[] keys = { "fuel", "heading", "weapons", "speed" };
                Vector2[] by = { new Vector2(-120f, -80f), new Vector2(0f, 70f), new Vector2(-200f, 90f), new Vector2(-60f, 120f) };
                Vector2 at;
                for (int i = 0; i < keys.Length; i++)
                {
                    object u = Unit(keys[i]);
                    if (u == null || !PointOn(u, out at)) { Check(false, "no point on " + keys[i]); continue; }
                    d = DragMouse(at, by[i] * px);
                    while (d.MoveNext()) yield return d.Current;
                }
                foreach (string key in new string[] { "map", "altitude" })
                {
                    object u = Unit(key);
                    if (u == null || !PointOn(u, out at)) { Check(false, "no point on " + key); continue; }
                    PointAt(new Vector2(5f, 5f));
                    yield return null;
                    PointAt(at);
                    yield return Frames(2);
                    simWheel = key == "map" ? 2f : -3f;
                    yield return Frames(3);
                }
                yield return Wait(0.6f);
                Check(Arranged() == ArrangedOnDisk() && EditorOpen, "arranged, and in the file while the editor is still open: " + ArrangedOnDisk());
                d = ClickButton(3);
                while (d.MoveNext()) yield return d.Current;
                yield return Frames(3);
                CheckClosed("its button", false);
                yield return Shot("arranged");
                WritePlaces("places_arranged");
                yield return OpenEditor();
                yield return Wait(0.3f);
                if (PointOn(Unit("map"), out at))
                {
                    PointAt(at);
                    yield return Frames(2);
                    simWheel = 1f;
                    yield return Frames(2);
                }
                Msg("quitting with the editor open: " + EditorOpen + ", " + Arranged() + ", in the file so far " + ArrangedOnDisk());
                if (keep == "edit")
                {
                    Application.Quit();
                    yield break;
                }
                string left = Arranged().Replace("map 0 0 1.1;", "map 0 0 1.15;");      // the last notch is not in the file yet
                IEnumerator leave = ToTheMenu();
                while (leave.MoveNext()) yield return leave.Current;
                Rewired.Mouse mouse = Rewired.ReInput.controllers.Mouse;
                Check(!EditorOpen && (!Application.isFocused || !(bool)Get(Editor, "HoldsMouse") && (mouse == null || mouse.enabled)) && !OwnFlagSet && CursorManager.Visible && Arranged() == left && ArrangedOnDisk() == left,
                    "in the main menu (" + UnityEngine.SceneManagement.SceneManager.GetActiveScene().name + "): " + EditorState() + ", " + Arranged() + ", in the file " + ArrangedOnDisk());
                yield return Shot("main_menu");
                if (!StartMission("Free Flight - Heartland")) yield break;
                yield return new WaitForSecondsRealtime(3f);
                keep = "check";
                wantAircraft = "SmallFighter1";
                aircraft = null;
                IEnumerator again = Run();
                while (again.MoveNext()) yield return again.Current;
                yield break;
            }

            // ---- another start of the game: all there, without opening the editor; also with a config file that is write-protected
            ConfigFile file = (ConfigFile)AccessTools.Field(settingsType, "File").GetValue(null);
            bool locked = (File.GetAttributes(file.ConfigFilePath) & FileAttributes.ReadOnly) != 0;
            string onDisk = ArrangedOnDisk();
            file.SaveOnConfigSet = !locked;     // the changes that this test makes itself
            List<Stand> found = Note(AllUnits());
            string text = Text, all = Arranged();
            float data = Setting("ThirdPersonHudScale"), panels = Setting("ThirdPersonPanelScale");
            yield return Shot("found_again");
            Sizes(1f, 1f);
            yield return Frames(3);
            List<Stand> placed = Note(AllUnits());      // each part on its own, without the sizes for all
            SetArrangement("");
            yield return Frames(3);
            List<Stand> stock = Note(AllUnits());
            Sizes(data, panels);
            SetArrangement(text);
            yield return Frames(3);
            bool right = text.Length > 0 && !EditorOpen && SameAs(found).Length == 0;
            string s = "";
            foreach (string entry in text.Split(';'))
            {
                string[] w = entry.Trim().Split(' ');
                Vector2 move = new Vector2(float.Parse(w[1], CultureInfo.InvariantCulture), float.Parse(w[2], CultureInfo.InvariantCulture));
                float size = float.Parse(w[3], CultureInfo.InvariantCulture);
                Stand a = found.Find(x => x.Key == w[0]), b = placed.Find(x => x.Key == w[0]), c = stock.Find(x => x.Key == w[0]);
                if (a == null || b == null || c == null) { right = false; s += "; no " + w[0]; continue; }
                Vector2 shift = (Vector2)(b.World - c.World) / px;
                float grown = b.Size / c.Size, whole = a.Size / b.Size;
                bool panel = w[0] == "map" || w[0] == "weapons" || w[0] == "damage" || w[0] == "threats";
                bool ok = Mathf.Abs(grown - size) < 0.003f && Mathf.Abs(whole - (panel ? panels : data)) < 0.003f && (size != 1f || (shift - move).magnitude < 0.3f);
                right = right && ok;
                s += "; " + w[0] + (ok ? "" : " WRONG") + " by " + Vec(shift) + " x" + Num(grown) + ", with all of its kind x" + Num(whole);
            }
            Check(right, "started again in " + aircraft.definition.unitName + ", the editor not opened: " + all + s);

            // ---- and back with one click
            file.SaveOnConfigSet = true;
            yield return OpenEditor();
            yield return Wait(0.4f);
            IEnumerator r = ClickButton(2);
            while (r.MoveNext()) yield return r.Current;
            yield return Wait(0.6f);
            Check(EditorOpen && Text.Length == 0 && Setting("ThirdPersonHudScale") == 1f && Setting("ThirdPersonPanelScale") == 1f && SameAs(stock).Length == 0 && ArrangedOnDisk() == (locked ? onDisk : Arranged()) && EditorNote() != null == locked,
                "one click on Reset all: " + Arranged() + ", in the file " + (locked ? "(write-protected, note \"" + EditorNote() + "\") " : "") + ArrangedOnDisk() + SameAs(stock));
            if (locked) yield return Shot("write_protected");
            r = ClickButton(3);
            while (r.MoveNext()) yield return r.Current;
            yield return Frames(3);
            CheckClosed("its button", false);
            yield return Shot("all_reset");
            WritePlaces("places_reset");
            if (!locked) yield break;
            File.SetAttributes(file.ConfigFilePath, FileAttributes.Normal);
            yield return new WaitForSecondsRealtime(6f);
            Check(ArrangedOnDisk() == Arranged(), "the write protection taken off after the editor was closed: " + Arranged() + ", in the file " + ArrangedOnDisk());
        }

        private string EditorNote() { return (string)AccessTools.Method(Editor.GetType(), "Note").Invoke(Editor, null); }

        private IEnumerator LayoutScenario(CameraStateManager cam)
        {
            bool rotorcraft = LayoutStart();
            PlayerSettings.hudTime = 1;     // the game's two clocks on the HUD too (off by default); not written to its settings
            ApplyWeaponsSetting(PlayerSettings.hudWeapons);
            yield return Wait(3f);

            // ---- not in the cockpit
            yield return OpenEditor();
            Check(!EditorOpen, "F11 in the cockpit does not open the editor; " + EditorState());
            Call("EnterWtView", cam, aircraft);
            yield return Wait(1.5f);
            Call("ExitWtView", cam, F("returnState"));
            yield return Wait(1f);
            List<Stand> cockpit = Note(AllUnits());     // the game's own places
            Msg("noted " + cockpit.Count + " parts in the cockpit");
            Call("EnterWtView", cam, aircraft);
            yield return Wait(1.5f);
            List<Stand> stock = Note(AllUnits());
            if (realMouse)      // at the first opportunity: the game's window is in front since it has started
            {
                IEnumerator real = RealMouseCheck();
                while (real.MoveNext()) yield return real.Current;
            }

            // ---- opening
            simKey = KeyCode.F11;
            for (int i = 0; i < 5 && !EditorOpen; i++) yield return null;
            Rect firstAt = (Rect)Get(Editor, "window");       // where it is drawn in the frame in which it opens
            yield return Frames(3);
            Check(EditorOpen && firstAt.width > 100f && firstAt == (Rect)Get(Editor, "window"), "the window is in its place from the first frame on: " + firstAt);
            Rewired.Mouse mouse = Rewired.ReInput.controllers.Mouse;
            Check(EditorOpen && Cursor.visible && OwnFlagSet && (mouse == null || !mouse.enabled), "F11 in the F5 view opens the editor: " + EditorState());
            MethodInfo focus = AccessTools.Method(typeof(CursorManager), "Application_focusChanged");
            if (focus != null && mouse != null)
            {
                // to another window and back: the game (since 21 December 2026) switches its mouse off and on again by itself
                focus.Invoke(null, new object[] { false });
                yield return Frames(2);
                focus.Invoke(null, new object[] { true });
                bool on = mouse.enabled;
                yield return Frames(2);
                Check(EditorOpen && Cursor.visible && OwnFlagSet && !mouse.enabled, "to another window and back while it is open (the game's mouse: " + on + "): " + EditorState());
            }
            yield return Wait(0.6f);
            foreach (object u in Units()) Msg("  " + UnitLine(u));
            Check(SameAs(stock).Length == 0, "nothing has moved by opening it:" + SameAs(stock));
            yield return Shot("editor_open");
            IEnumerator hidden = HiddenPartsCheck();
            while (hidden.MoveNext()) yield return hidden.Current;
            object map = Unit("map");
            if (map != null && EventSystem.current != null)
            {
                Rect r = ScreenOf(map);
                PointerEventData ped = new PointerEventData(EventSystem.current);
                ped.position = new Vector2(r.center.x, Screen.height - r.center.y);
                List<RaycastResult> hits = new List<RaycastResult>();
                EventSystem.current.RaycastAll(ped, hits);
                Check(hits.Count > 0 && hits[0].gameObject.name == "sheet", "a click on the minimap ends at the editor's sheet: " + (hits.Count > 0 ? hits[0].gameObject.name : "nothing") + ", " + hits.Count + " objects there");
            }

            // ---- every unit: drag, wheel, right click
            float px = Screen.height / 1080f;
            foreach (object u in Units())
            {
                string key = UnitKey(u);
                Vector2 at;
                if (!PointOn(u, out at))
                {
                    Check(false, key + ": no point where the mouse takes it");
                    continue;
                }
                List<Stand> before = Note(new List<object> { u });
                Vector2 move0 = (Vector2)Get(u, "Move");
                // towards the middle of the screen, so that no edge is in the way
                Vector2 by = new Vector2(at.x > Screen.width * 0.5f ? -90f : 90f, at.y > Screen.height * 0.5f ? -60f : 60f) * px;
                IEnumerator d = DragMouse(at, by);
                while (d.MoveNext()) yield return d.Current;
                Vector2 want = move0 + new Vector2(by.x, -by.y) / px, got = MoveOf(key);
                Vector2 shifted = before.Count > 0 ? (Vector2)(before[0].T.position - before[0].World) / px : Vector2.zero;
                bool ok = (got - want).magnitude < 4f && (shifted - (got - move0)).magnitude < 0.2f && Text == TextOnDisk() && Text.Contains(key + " ");
                float size0 = (float)Get(u, "Size");
                simWheel = 3f;
                yield return Frames(3);
                bool grew = Mathf.Abs(SizeOf(key) - (size0 + 0.15f)) < 0.001f && before.Count > 0 && Mathf.Abs(before[0].T.lossyScale.x / before[0].Size - (size0 + 0.15f) / size0) < 0.002f;
                simWheel = -3f;
                yield return Frames(3);
                bool shrank = Mathf.Abs(SizeOf(key) - size0) < 0.001f;
                bool first = u == Units()[0];       // the wheel's own save, 0.4 s after the last step
                if (first) yield return Wait(0.5f);
                bool saved = !first || Text == TextOnDisk();
                PointOn(u, out at);
                IEnumerator c = ClickAt(at, true);
                while (c.MoveNext()) yield return c.Current;
                string left = SameAs(before);
                Check(ok && grew && shrank && saved && left.Length == 0 && Text.Length == 0,
                    key + ": dragged by " + Vec(got - move0) + " (asked for " + Vec(want - move0) + "), its parts by " + Vec(shifted) + ", three notches up and down " + grew + "/" + shrank +
                    ", saved " + saved + ", right click puts it back:" + (left.Length == 0 ? " yes" : left) + (Text.Length > 0 ? " text left: " + Text : ""));
            }

            // ---- let go while the mouse is still moving
            Vector2 thrown;
            if (PointOn(Unit("speed"), out thrown))
            {
                PointAt(new Vector2(5f, 5f));
                yield return null;
                PointAt(thrown);
                yield return Frames(2);
                simLeft = true;
                yield return null;
                PointAt(thrown + new Vector2(30f, -20f) * px);
                yield return null;
                PointAt(thrown + new Vector2(120f, -80f) * px);
                simLeft = false;
                yield return Frames(3);
                Check((MoveOf("speed") - new Vector2(120f, 80f)).magnitude < 4f && Text == TextOnDisk(), "let go in full movement 120 to the right and 80 up: " + Text);
                IEnumerator c = ClickAt(thrown + new Vector2(120f, -80f) * px, true);
                while (c.MoveNext()) yield return c.Current;
                Check(SameAs(stock).Length == 0, "and back:" + SameAs(stock));
            }
            else Check(false, "no point on the speed block for the quick drag");

            // ---- dropped on a smaller part, shrunk from under the pointer: still the one the mouse means
            object big = Unit("ladder"), small = Unit("speed");
            Vector2 taken;
            if (big != null && small != null && PointOn(big, out taken))
            {
                Vector2 on = ScreenOf(small).center;
                IEnumerator d = DragMouse(taken, on - taken);
                while (d.MoveNext()) yield return d.Current;
                simWheel = 2f;
                yield return Frames(3);
                bool stays = IsSize("ladder", 1.1f) && IsSize("speed", 1f);
                PointAt(on + new Vector2(3f, 2f) * px);
                yield return Frames(2);
                simWheel = 1f;
                yield return Frames(3);
                stays = stays && IsSize("ladder", 1.15f) && IsSize("speed", 1f);
                PointAt(on + new Vector2(15f, 2f) * px);
                yield return Frames(2);
                simWheel = 1f;
                yield return Frames(3);
                yield return Wait(0.5f);
                Check(stays && IsSize("ladder", 1.15f) && IsSize("speed", 1.05f), "the ladder let go on the speed block keeps the wheel until the mouse moves on: ladder " + Num(SizeOf("ladder")) + ", speed " + Num(SizeOf("speed")));
                SetArrangement("");
                yield return Frames(3);
                Rect f = ScreenOf(small);
                PointAt(new Vector2(5f, 5f));
                yield return Frames(2);
                PointAt(new Vector2(f.xMin + 3f, f.yMax - 3f));
                yield return Frames(2);
                for (int i = 0; i < 12; i++)
                {
                    simWheel = -1f;
                    yield return Frames(2);
                }
                yield return Wait(0.5f);        // the wheel's changes are saved 0.4 s after the last of them
                Check(Text == "speed 0 0 0.5", "a wheel turned down on the corner of the speed block, which shrinks from under it: " + Text);
                SetArrangement("");
                yield return Frames(3);
                Check(SameAs(stock).Length == 0, "and back:" + SameAs(stock));
            }
            else Check(false, "no ladder or no speed block to drop on one another");

            // the wheel turned on the way to the edge of the screen
            object tape = Unit("heading");
            Vector2 tapeAt;
            if (tape != null && PointOn(tape, out tapeAt))
            {
                PointAt(tapeAt);
                yield return Frames(2);
                simLeft = true;
                yield return null;
                for (int i = 1; i <= 8; i++)
                {
                    PointAt(new Vector2(Mathf.Lerp(tapeAt.x, Screen.width - 1f, i / 8f), tapeAt.y));
                    simWheel = i == 3 ? 1f : 0f;
                    yield return null;
                }
                simWheel = 0f;
                yield return Frames(2);
                simLeft = false;
                yield return Wait(0.6f);
                Check(ScreenOf(tape).xMax < Screen.width + 4f && ScreenOf(tape).xMax > Screen.width - 6f && Text == TextOnDisk() && SizeOf("heading") > 1.01f,
                    "the heading tape dragged to the right edge, the wheel turned on the way: " + Edges(ScreenOf(tape)) + ", \"" + Text + "\"");
                simRight = true;
                yield return Frames(2);
                simRight = false;
                yield return Wait(0.6f);
                Check(SameAs(stock).Length == 0, "and back:" + SameAs(stock));
            }
            else Check(false, "no point on the heading tape");

            // the text of the arrangement typed in a settings window, with pauses, and taken back in one step
            string half = "fuel -60 40 1.25; map 40 ", whole = "fuel -60 40 1.25; map 40 60 1";
            Cfg("ThirdPersonHudArrangement").BoxedValue = half;
            yield return Wait(0.7f);
            bool asTyped = Text == half && TextOnDisk() == half.Trim() && MoveOf("fuel") == new Vector2(-60f, 40f);
            string disk1 = TextOnDisk();
            Cfg("ThirdPersonHudArrangement").BoxedValue = whole;
            yield return Wait(0.7f);
            bool full = Text == whole && TextOnDisk() == whole && MoveOf("map") == new Vector2(40f, 60f);
            IEnumerator back1 = ClickButton(0);
            while (back1.MoveNext()) yield return back1.Current;
            yield return Wait(0.6f);
            Check(asTyped && full && Text.Length == 0 && SameAs(stock).Length == 0, "typed elsewhere meanwhile: left as typed " + asTyped + " (file \"" + disk1 + "\"), complete " + full + ", undone in one step: \"" + Text + "\"" + SameAs(stock));

            // ---- an arrangement of everything, saved, read again, kept out of the cockpit
            List<object> units = Units();
            for (int i = 0; i < units.Count; i++)
            {
                object u = units[i];
                Vector2 at;
                if (!PointOn(u, out at)) continue;
                Rect r = ScreenOf(u);
                IEnumerator d = DragMouse(at, new Vector2(r.center.x > Screen.width * 0.5f ? -40f - 4f * i : 40f + 4f * i, r.center.y > Screen.height * 0.5f ? -50f : 50f) * px);
                while (d.MoveNext()) yield return d.Current;
            }
            simWheel = 2f;
            yield return Frames(3);
            yield return Wait(0.6f);
            string text = Text;
            Msg("arrangement: " + text);
            Check(text == TextOnDisk(), "the config file has it");
            Msg("while open: " + EditorState());
            PointAt(new Vector2(5f, 5f));
            yield return Shot("all_moved");
            List<Stand> moved = Note(AllUnits());
            simKey = KeyCode.F11;
            yield return Frames(5);
            CheckClosed("F11", false);
            Check(SameAs(moved).Length == 0, "closing changes nothing:" + SameAs(moved));
            yield return Shot("all_moved_closed");
            Call("ExitWtView", cam, F("returnState"));
            yield return Wait(1f);
            Check(SameAs(cockpit).Length == 0, "the cockpit has the game's arrangement:" + SameAs(cockpit));
            Call("EnterWtView", cam, aircraft);
            yield return Wait(1f);
            Check(SameAs(moved).Length == 0, "F5 again: arranged as before:" + SameAs(moved));
            SetArrangement("");
            yield return Frames(3);
            Check(SameAs(stock).Length == 0, "config text emptied: the game's arrangement:" + SameAs(stock));
            SetArrangement(text);
            yield return Frames(3);
            Check(SameAs(moved).Length == 0, "config text put back: the same as before:" + SameAs(moved));

            // ---- undo, reset, sliders, window
            yield return OpenEditor();
            yield return Wait(0.3f);
            IEnumerator b = ClickButton(2);     // reset all
            while (b.MoveNext()) yield return b.Current;
            Check(Text.Length == 0 && SameAs(stock).Length == 0, "Reset all:" + SameAs(stock));
            b = ClickButton(0);                 // undo
            while (b.MoveNext()) yield return b.Current;
            Check(Text == text && SameAs(moved).Length == 0, "Undo brings the arrangement back:" + SameAs(moved));
            b = ClickButton(0);
            while (b.MoveNext()) yield return b.Current;
            Check(Text == text, "nothing left to undo");
            Array sliders = (Array)Get(Editor, "sliders");
            string[] entries = { "ThirdPersonHudScale", "ThirdPersonPanelScale", "FreeLookSensitivity" };
            for (int i = 0; i < 3; i++)
            {
                Rect bar = (Rect)Get(sliders.GetValue(i), "Bar");
                IEnumerator d = DragMouse(new Vector2(bar.x + bar.width * 0.5f, bar.center.y), new Vector2(bar.width * 0.3f, 0f));
                while (d.MoveNext()) yield return d.Current;
                float v = (float)Cfg(entries[i]).BoxedValue;
                float want = i < 2 ? 1.3f : 0.1f * Mathf.Pow(50f, 0.8f);
                Check(Mathf.Abs(v - want) < 0.051f, "slider " + entries[i] + " at 80 %: " + Num(v) + " (expected about " + Num(want) + ")");
            }
            yield return Shot("sliders");
            foreach (object u in Units()) if (!OnScreen(u)) Msg("  sticks out of the screen: " + UnitLine(u));
            Rect row = (Rect)Get(sliders.GetValue(1), "Row");
            PointAt(row.center);
            yield return Frames(2);
            simWheel = -6f;
            yield return Frames(3);
            Check(Mathf.Abs((float)Cfg(entries[1]).BoxedValue - 1f) < 0.001f, "six notches down on the panel slider: " + Num((float)Cfg(entries[1]).BoxedValue));
            Rect w0 = (Rect)Get(Editor, "window");
            IEnumerator dw = DragMouse(new Vector2(w0.x + 150f * px, w0.y + 12f * px), new Vector2(-300f, 60f) * px);
            while (dw.MoveNext()) yield return dw.Current;
            Rect w1 = (Rect)Get(Editor, "window");
            Check(((w1.position - w0.position) - new Vector2(-300f, 60f) * px).magnitude < 2f, "the window follows its title bar: " + Vec(w1.position - w0.position));
            b = ClickButton(2);
            while (b.MoveNext()) yield return b.Current;
            Check((float)Cfg(entries[0]).BoxedValue == 1f && (float)Cfg(entries[1]).BoxedValue == 1f && (float)Cfg(entries[2]).BoxedValue != 1f && SameAs(stock).Length == 0,
                "Reset all: both sizes at 1, the sensitivity kept:" + SameAs(stock));
            SetCfg("FreeLookSensitivity", "1");
            dw = DragMouse(new Vector2(w1.x + 150f * px, w1.y + 12f * px), new Vector2(300f, -60f) * px);
            while (dw.MoveNext()) yield return dw.Current;

            // a setting changed elsewhere meanwhile (ConfigurationManager) gets into the file as well
            bool status = (bool)Cfg("ShowStatus").BoxedValue;
            Cfg("ShowStatus").BoxedValue = !status;
            yield return Wait(0.6f);
            string disk = OnDisk("ShowStatus");
            Cfg("ShowStatus").BoxedValue = status;
            yield return Wait(0.6f);
            Check(EditorOpen && disk == (status ? "false" : "true") && OnDisk("ShowStatus") == (status ? "true" : "false"),
                "a setting changed elsewhere while the editor is open is saved: " + disk + ", then " + OnDisk("ShowStatus"));

            // ---- over the edges, and back near the old place
            object mapUnit = Unit("map");
            Vector2 grab;
            if (mapUnit != null && PointOn(mapUnit, out grab))
            {
                foreach (Vector2 far in new Vector2[] { new Vector2(3000f, -3000f), new Vector2(-3000f, 3000f), new Vector2(3000f, 3000f) })
                {
                    PointOn(mapUnit, out grab);
                    IEnumerator d = DragMouse(grab, far);
                    while (d.MoveNext()) yield return d.Current;
                    yield return Frames(3);
                    Vector2 stands = (Vector2)Get(mapUnit, "Move");
                    Check(OnScreen(mapUnit) && (stands - MoveOf("map")).magnitude < 5.1f, "map dragged far out by " + Vec(far) + ": still on the screen, noted " + Vec(MoveOf("map")) + ", stands " + Vec(stands));
                }
                yield return Shot("map_bottom_right");
                object threats = Unit("threats");
                if (threats != null) Check(OnScreen(threats), "the missile list stays on the screen: " + UnitLine(threats));
                PointOn(mapUnit, out grab);
                IEnumerator back = DragMouse(grab, -new Vector2(MoveOf("map").x, -MoveOf("map").y) * px + new Vector2(3f, -2f));
                while (back.MoveNext()) yield return back.Current;
                Check(Text.Length == 0 && SameAs(stock).Length == 0, "dropped next to its old place it snaps in: \"" + Text + "\"" + SameAs(stock));
            }

            // ---- with other sizes for all: what was moved stays, what was not goes along
            SetArrangement("speed -100 50 1.2; map 100 200 0.8; weapons -80 -60 1; heading 0 -30 1");
            yield return Frames(3);
            List<Stand> atOne = Note(AllUnits());
            SetSizes(1.3f, 0.7f);
            yield return Frames(3);
            string s = "";
            foreach (Stand a in atOne)
            {
                if (a.T == null) continue;
                bool chosen = a.Key == "speed" || a.Key == "map" || a.Key == "weapons" || a.Key == "heading" || a.Key == "threats";
                float k = a.Key == "map" || a.Key == "weapons" || a.Key == "damage" || a.Key == "threats" ? 0.7f : a.Key == "report" ? 1f : 1.3f;
                if (Mathf.Abs(a.T.lossyScale.x / a.Size - k) > 0.005f) s += " " + a.Key + "/" + a.T.name + " x" + Num(a.T.lossyScale.x / a.Size);
                if (chosen && a.Key != "speed" && a.Key != "threats" && a.Key != "heading" && (a.T.position - a.World).magnitude > 0.5f) s += " " + a.Key + " moved by " + (a.T.position - a.World);
            }
            Check(s.Length == 0, "sizes for all at 1.3 / 0.7 with an arrangement:" + s);
            yield return Shot("arranged_130_70");
            SetSizes(1f, 1f);
            SetArrangement("");
            yield return Frames(3);
            Check(SameAs(stock).Length == 0, "back to the game's arrangement:" + SameAs(stock));

            // ---- fire
            new Harmony("mafprobe.layout").Patch(AccessTools.Method(typeof(Rewired.Player), "GetButton", new Type[] { typeof(string) }), null, new HarmonyMethod(typeof(MafProbePlugin), "GetButtonPostfix"));
            bool safety = PlayerSettings.menuWeaponSafety;
            foreach (bool on in new bool[] { true, false })
            {
                PlayerSettings.menuWeaponSafety = on;
                if (!EditorOpen) yield return OpenEditor();
                shots = 0;
                simFire = true;
                yield return Wait(0.5f);
                int open = shots;
                simKey = KeyCode.F11;
                yield return Frames(4);
                shots = 0;
                yield return Wait(0.3f);
                int closed = shots;
                simFire = false;
                Check(open == 0 && closed > 0 && PlayerSettings.menuWeaponSafety == on, "Fire held down, the game's weapon safety " + on + ": " + open + " times while editing, " + closed + " after it");
            }
            PlayerSettings.menuWeaponSafety = safety;

            // ---- the game's night vision key, dead with any cursor flag of the game's, works on while editing, once a press
            new Harmony("mafprobe.layout").Patch(AccessTools.Method(typeof(Rewired.Player), "GetButtonDown", new Type[] { typeof(string) }), null, new HarmonyMethod(typeof(MafProbePlugin), "GetButtonDownPostfix"));
            yield return OpenEditor();
            string night = NightVisionOn + ", editing:";
            for (int i = 0; i < 4; i++)
            {
                if (i == 2)
                {
                    simKey = KeyCode.F11;
                    yield return Frames(4);
                    night += ", closed:";
                }
                simButton = "Night Vis";
                simButtonFrame = Time.frameCount + 1;
                yield return Frames(4);
                night += " " + NightVisionOn;
            }
            night += ", with F11:";
            for (int i = 0; i < 4; i++)         // in the frame in which the editor opens, closes, opens, closes
            {
                simButton = "Night Vis";
                simButtonFrame = Time.frameCount + 1;
                simKey = KeyCode.F11;
                yield return Frames(4);
                night += " " + NightVisionOn + (EditorOpen ? "/open" : "");
            }
            night += ", with Esc:";
            for (int i = 0; i < 2; i++)
            {
                yield return OpenEditor();
                night += EditorOpen ? "" : " not open";
                simButton = "Night Vis|Pause";
                simButtonFrame = Time.frameCount + 1;
                yield return Frames(4);
                night += " " + NightVisionOn + (EditorOpen ? "/open" : "") + (GameplayUI.GameIsPaused ? "/paused" : "");
            }
            simButton = null;
            Check(night == "False, editing: True False, closed: True False, with F11: True/open False True/open False, with Esc: True False" && !EditorOpen, "the night vision key: " + night);

            // ---- another program has the config file: the editing goes on, and what could not be saved is saved later
            yield return OpenEditor();
            Vector2 lockedAt;
            string noted = null, onDisk = TextOnDisk();
            if (PointOn(Unit("map"), out lockedAt))
            {
                using (new FileStream(Path.Combine(BepInEx.Paths.ConfigPath, "mouseaim.flight.instructor.cfg"), FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    IEnumerator d = DragMouse(lockedAt, new Vector2(100f, -100f) * px);
                    while (d.MoveNext()) yield return d.Current;
                    yield return Wait(0.5f);
                    noted = EditorNote();
                }
                bool stayed = EditorOpen && Text == "map 100 100 1" && TextOnDisk() == onDisk;
                if (EditorOpen) yield return Shot("config_locked");
                simKey = KeyCode.F11;
                yield return Frames(4);
                Check(stayed && !string.IsNullOrEmpty(noted) && !EditorOpen && TextOnDisk() == "map 100 100 1", "config file locked while a part is moved: open " + stayed + ", note \"" + noted + "\", saved when closed: " + TextOnDisk());
                SetArrangement("");
                yield return Frames(2);
            }
            else Check(false, "no point on the map for the locked file check");

            // ---- the settings window of another plugin over it has the mouse; closed after the editor, it leaves no cursor
            yield return OpenEditor();
            Vector2 spot;
            if (PointOn(Unit("speed"), out spot))
            {
                settingsWindow.DisplayingWindow = true;
                yield return Frames(3);
                IEnumerator under = DragMouse(spot, new Vector2(80f, 40f) * px);
                while (under.MoveNext()) yield return under.Current;
                simWheel = 3f;
                yield return Frames(3);
                PointAt(((Rect[])Get(Editor, "buttons"))[3].center);
                yield return Frames(2);
                simLeft = true;
                yield return Frames(2);
                simLeft = false;
                yield return Frames(3);
                Check(EditorOpen && Text.Length == 0 && SameAs(stock).Length == 0, "nothing in the editor takes the mouse under the settings window: open=" + EditorOpen + " \"" + Text + "\"" + SameAs(stock));
                settingsWindow.DisplayingWindow = false;
                yield return Frames(3);
                bool still = EditorOpen && Cursor.visible;
                settingsWindow.DisplayingWindow = true;
                yield return Frames(3);
                simKey = KeyCode.F11;
                yield return Frames(4);
                bool left = Cursor.visible;
                settingsWindow.DisplayingWindow = false;
                yield return Frames(4);
                Check(still && left && !EditorOpen && !Cursor.visible && (Cursor.lockState == CursorLockMode.Locked || !Application.isFocused),
                    "editor closed first, the settings window after it: cursor " + left + " while it is open, then visible=" + Cursor.visible + " " + Cursor.lockState);
                CheckClosed("the settings window over the editor", false);
            }
            else Check(false, "no point on the speed block for the settings window check");

            // ---- the ways out
            yield return OpenEditor();
            Rect done = ((Rect[])Get(Editor, "buttons"))[3];
            PointAt(done.center);
            yield return Frames(2);
            simLeft = true;
            yield return Frames(3);
            bool stillOpen = EditorOpen;
            simLeft = false;
            yield return Frames(1);
            simLeft = true;         // pressed again at once: must not reach the game as a shot
            yield return Frames(4);
            Check(stillOpen && !EditorOpen && (bool)Get(Editor, "HoldsMouse"), "Done acts when let go; the mouse stays held back while a button is down: " + EditorState());
            simLeft = false;
            yield return Frames(3);
            CheckClosed("Done", false);

            yield return OpenEditor();
            IntPtr window = GetActiveWindow();
            PostMessage(window, 0x0100, (IntPtr)0x1B, (IntPtr)0x00010001);
            yield return Frames(3);
            PostMessage(window, 0x0101, (IntPtr)0x1B, unchecked((IntPtr)(int)0xC0010001));
            yield return Frames(4);
            Msg("Escape as a window message (window " + window + "): open=" + EditorOpen + " paused=" + GameplayUI.GameIsPaused);
            if (!EditorOpen)
            {
                Check(!GameplayUI.GameIsPaused, "Escape closes the editor and not more");
                CheckClosed("Escape", false);
            }
            else
            {
                simKey = KeyCode.F11;
                yield return Frames(4);
            }

            yield return OpenEditor();
            Call("ExitWtView", cam, F("returnState"));
            yield return Frames(5);
            CheckClosed("leaving the F5 view", false);
            Call("EnterWtView", cam, aircraft);
            yield return Wait(0.5f);
            yield return OpenEditor();
            cam.currentState.ChangeState(cam);
            yield return Frames(5);
            CheckClosed("Switch View", false);
            Call("EnterWtView", cam, aircraft);
            yield return Wait(0.5f);

            yield return OpenEditor();
            DynamicMap dm = SceneSingleton<DynamicMap>.i;
            DynamicMap.AllowedToOpen = true;
            dm.Maximize();
            yield return Frames(5);
            CheckClosed("the big map", true);
            yield return OpenEditor();
            Check(!EditorOpen && Cursor.visible, "F11 does nothing over the big map; " + EditorState());
            dm.Minimize();
            yield return Wait(0.5f);
            Check(!Cursor.visible, "big map closed: no cursor left");

            yield return OpenEditor();
            GameplayUI ui = SceneSingleton<GameplayUI>.i;
            ui.PauseGame();
            for (int i = 0; i < 6; i++) yield return null;
            CheckClosed("the pause menu", true);
            ((NuclearOption.UI.LeaderboardMenu)AccessTools.Field(typeof(GameplayUI), "leaderboardMenu").GetValue(ui)).Close();     // as its Resume button does
            yield return new WaitForSecondsRealtime(1f);
            Msg("after the pause menu: " + EditorState() + " paused=" + GameplayUI.GameIsPaused);
            if (!(bool)F("WtView")) { Call("EnterWtView", cam, aircraft); yield return Wait(1f); }

            // ---- layouts that follow the nose; the game's HUD off
            foreach (string layout in new string[] { "Upright", "Stock" })
            {
                SetCfg("ThirdPersonHudLayout", layout);
                yield return OpenEditor();
                yield return Wait(0.3f);
                Transform centre = (Transform)AccessTools.Field(typeof(FlightHud), "HUDCenter").GetValue(SceneSingleton<FlightHud>.i);
                bool still = (centre.position - new Vector3(Screen.width * 0.5f, Screen.height * 0.5f, 0f)).magnitude < 0.5f && centre.eulerAngles.magnitude < 0.01f;
                Check(EditorOpen && still, "layout " + layout + ": the HUD stands in the middle while it is arranged");
                simKey = KeyCode.F11;
                yield return Frames(4);
            }
            SetCfg("ThirdPersonHudLayout", "Fixed");
            SetCfg("ThirdPersonGameHud", "false");
            yield return Wait(0.5f);
            yield return OpenEditor();
            yield return Wait(0.3f);
            string keys = "";
            foreach (object u in Units()) keys += " " + UnitKey(u);
            Check(EditorOpen && keys.Contains("map") && !keys.Contains("speed"), "game HUD off: only panels are offered:" + keys);
            yield return Shot("game_hud_off");
            // entered without it there is nothing at all
            simKey = KeyCode.F11;
            yield return Frames(4);
            Call("ExitWtView", cam, F("returnState"));
            yield return Wait(0.5f);
            Call("EnterWtView", cam, aircraft);
            yield return Wait(1f);
            yield return OpenEditor();
            yield return Wait(0.3f);
            string said = (string)AccessTools.Method(Editor.GetType(), "Note").Invoke(Editor, null);
            Check(EditorOpen && Units().Count == 0 && (bool)Get(Editor, "NothingThere") && !string.IsNullOrEmpty(said), "entered without the game's HUD: " + Units().Count + " parts, \"" + said + "\"");
            yield return Shot("nothing_there");
            simKey = KeyCode.F11;
            yield return Frames(4);
            SetCfg("ThirdPersonGameHud", "true");
            yield return Wait(1f);

            // ---- the cockpit HUD's missile list, which copies its place from the classic one
            Call("ExitWtView", cam, F("returnState"));
            yield return Wait(0.5f);
            Msg(MissileListCheck("cockpit"));
            SetArrangement("map 700 300 1.4; threats -200 100 1.5; weapons -900 -300 0.6; damage -500 100 1.3; report 0 -500 1");
            Call("EnterWtView", cam, aircraft);
            yield return Wait(0.5f);
            Msg(MissileListCheck("F5 with map and missile list elsewhere, the game's options applied"));

            // ---- other screens: nothing gets lost, whatever is in the text
            SetArrangement("map 4000 4000 2; threats 4000 -4000 1; weapons -4000 -4000 1.5; damage -4000 4000 1; report 4000 4000 1; heading -4000 -4000 1; fuel -4000 0 1; throttle 4000 0 1; speed 0 4000 1; altitude 900 0 1");
            int sw = Screen.width, sh = Screen.height;
            FullScreenMode mode = Screen.fullScreenMode;
            foreach (int[] r in new int[][] { new int[] { 1280, 720 }, new int[] { 1680, 720 }, new int[] { 960, 720 } })
            {
                Screen.SetResolution(r[0], r[1], FullScreenMode.Windowed);
                yield return Wait(1f);
                yield return OpenEditor();
                yield return Wait(0.6f);
                string lost = "";
                foreach (object u in Units())
                {
                    Rect f = ScreenOf(u);
                    bool panel = (bool)Get(u, "Panel");
                    bool inside = panel ? OnScreen(u) : f.xMax > 4f && f.yMax > 4f && f.xMin < Screen.width - 4f && f.yMin < Screen.height - 4f;
                    if (!inside) lost += "\n      " + UnitLine(u);
                }
                Check(EditorOpen && lost.Length == 0, "screen " + Screen.width + "x" + Screen.height + ", everything pushed off the edges is still on it" + lost);
                yield return Shot("edges_" + r[0] + "x" + r[1]);
                simKey = KeyCode.F11;
                yield return Frames(4);
            }
            Screen.SetResolution(sw, sh, mode);
            yield return Wait(1f);
            SetArrangement("");
            yield return Frames(3);
            Msg("mod errors so far: " + F("errorCount"));

            // ---- the aircraft flies on
            IEnumerator hold = HoldChecks(cam, rotorcraft);
            while (hold.MoveNext()) yield return hold.Current;

            // ---- the aircraft is lost with the editor open
            if (!(bool)F("WtView")) { Call("EnterWtView", cam, aircraft); yield return Wait(0.5f); }
            SetArrangement("map 200 200 1.2; speed -50 0 1.1");
            yield return OpenEditor();
            bool was = EditorOpen;
            aircraft.DisableUnit();
            for (int i = 0; i < 10; i++) yield return null;
            Check(was, "open before the aircraft is lost");
            CheckClosed("the loss of the aircraft", true);
            IEnumerator next = NextAircraft(cam, cockpit);
            while (next.MoveNext()) yield return next.Current;
            Msg("end of the layout checks; mod errors: " + F("errorCount"));
        }

        /// <summary>
        /// The player's next aircraft, of another type: the same arrangement counts for it, and the game's own places
        /// underneath are still right, those of the parts that stay (<paramref name="cockpit"/>) and those of the new ones.
        /// </summary>
        private IEnumerator NextAircraft(CameraStateManager cam, List<Stand> cockpit)
        {
            const string text = "altitude 100 60 1.2; clock -60 30 1.1; damage -40 30 1.2; fuel -90 40 1.3; gear 40 -50 1.2; heading 30 40 0.9; ladder -20 -20 1.1; map 80 60 0.8; report 40 30 1.1; " +
                                "speed 60 -80 1.5; threats 300 100 1.2; throttle 90 40 0.9; time 50 20 1.1; warnings 30 60 1.2; weapons -60 -50 0.9";
            string want = string.Equals(wantAircraft, "EW1", StringComparison.OrdinalIgnoreCase) ? "Multirole1" : "EW1";
            AircraftDefinition def = null;
            foreach (AircraftDefinition d in Resources.FindObjectsOfTypeAll<AircraftDefinition>()) if (d != null && d.unitPrefab != null && d.unitPrefab.name == want) def = d;
            Player player;
            if (def == null || !GameManager.GetLocalPlayer<Player>(out player)) { Check(false, "no " + want + " for a second aircraft"); yield break; }
            SetArrangement(text);
            Aircraft old = aircraft;
            GlobalPosition gp = GlobalPositionExtensions.ToGlobalPosition(old.transform.position);
            gp = new GlobalPosition(gp.x + 3000f, 2500f, gp.z);
            NetworkSceneSingleton<Spawner>.i.SpawnAircraft(player, def.unitPrefab, new Loadout(), 0.7f, default(LiveryKey), gp, Quaternion.identity, Vector3.forward * 250f, null, player.HQ, "MAFPROBE2", 1f, 1f);
            float t = Time.realtimeSinceStartup;
            Aircraft now = null;
            while (Time.realtimeSinceStartup - t < 20f && (!GameManager.GetLocalAircraft(out now) || now == null || now == old)) yield return null;
            if (now == null || now == old) { Check(false, "the player never got a second aircraft"); yield break; }
            aircraft = now;
            yield return Wait(1f);
            IEnumerator menus = CloseSpawnMenus();
            while (menus.MoveNext()) yield return menus.Current;
            SetF("InstructorOn", true);
            SetF("AimDir", (Vector3.forward + Vector3.up * 0.03f).normalized);
            try { aircraft.SetGear(false); } catch (Exception e) { Msg("SetGear failed: " + e.Message); }
            yield return Wait(2f);
            if ((bool)F("WtView")) { Call("ExitWtView", cam, F("returnState")); yield return Wait(0.5f); }
            Msg(State("the next aircraft, " + aircraft.definition.unitName));

            // its own blocks, as the game has just made them
            Transform blocks = SceneSingleton<HUDAppManager>.i.transform;
            List<Stand> made = new List<Stand>();
            foreach (RectTransform r in blocks.GetComponentsInChildren<RectTransform>(true))
                if (r != blocks) made.Add(new Stand { Key = "new", T = r, Pos = r.anchoredPosition, Scale = r.localScale });
            string diff = SameAs(cockpit);
            Check(diff == "", "next aircraft, cockpit: what stays has the game's place:" + diff);

            Call("EnterWtView", cam, aircraft);
            yield return Wait(1f);
            string bad = "";
            int parts = 0;
            float px = Screen.height / 1080f;
            foreach (object u in AllUnits())
            {
                string key = UnitKey(u);
                if (!text.Contains(key + " ") || Pieces(u).Count == 0) continue;
                parts++;
                Vector2 off = (Vector2)Get(u, "Move") - MoveOf(key);
                if (off.magnitude > 0.2f || Mathf.Abs((float)Get(u, "Grown") - SizeOf(key)) > 0.001f) bad += " " + UnitLine(u);
                if ((bool)Get(u, "Panel")) continue;
                // and where its parts really are
                Vector2 middle = (Vector2)Get(u, "Middle");
                foreach (object p in (IEnumerable)Get(u, "Pieces"))
                {
                    RectTransform r = (RectTransform)Get(p, "Part");
                    if (r == null) continue;
                    Vector2 at = ((Vector2)r.position - new Vector2(Screen.width, Screen.height) * 0.5f) / px;
                    Vector2 expect = middle + MoveOf(key) + ((Vector2)Get(p, "Home") - middle) * SizeOf(key);
                    if ((at - expect).magnitude > 0.5f) bad += " " + key + "/" + r.name + " at " + Vec(at) + " and not " + Vec(expect);
                }
            }
            Check(parts >= 11 && bad == "", "next aircraft, F5: the arrangement counts for it, " + parts + " parts:" + bad);
            yield return OpenEditor();
            Check(EditorOpen, "next aircraft: the editor opens; " + EditorState());
            foreach (object u in Units()) Msg("  " + UnitLine(u));
            yield return Shot("next_aircraft");
            simKey = KeyCode.F11;
            yield return Frames(4);
            Call("ExitWtView", cam, F("returnState"));
            yield return Wait(0.5f);
            diff = SameAs(cockpit) + SameAs(made);
            Check(diff == "", "next aircraft, cockpit again: everything back in the game's place (" + made.Count + " parts of its own):" + diff);
            SetArrangement("");
        }

        // ------------------------------------------------------------------ the computer's own mouse

        private IntPtr gameWindow;

        /// <summary>False (and nothing done) when another program's window is in front.</summary>
        private bool RealMouse(Vector2 at, uint button, int wheel)
        {
            if (gameWindow == IntPtr.Zero || GetForegroundWindow() != gameWindow) return false;
            WinPoint p = new WinPoint { X = Mathf.RoundToInt(at.x), Y = Mathf.RoundToInt(at.y) };
            ClientToScreen(gameWindow, ref p);
            SetCursorPos(p.X, p.Y);
            if (button != 0) mouse_event(button, 0, 0, wheel, UIntPtr.Zero);
            return true;
        }

        private string PointerNow()
        {
            object[] a = new object[5];
            AccessTools.Method(Editor.GetType(), "ReadPointer").Invoke(null, a);
            simX = (float)a[0];
            simY = (float)a[1];
            return Vec(new Vector2(simX, simY)) + " left " + a[2] + " right " + a[3];
        }

        /// <summary>
        /// Everything else in here answers for the mouse; this is the way from the real one to the editor: which way is up,
        /// which button is which, which way the wheel turns, and that the game's own bindings do not see it.
        /// </summary>
        private IEnumerator RealMouseCheck()
        {
            const uint LeftDown = 2, LeftUp = 4, RightDown = 8, RightUp = 16, WheelTurn = 0x800;
            float px = Screen.height / 1080f;
            simPointer = false;
            yield return OpenEditor();
            yield return Wait(0.3f);
            gameWindow = GetActiveWindow();
            object u = Unit("speed");
            Vector2 at = ScreenOf(u).center;
            bool ok = RealMouse(at, 0, 0);
            yield return Frames(4);
            string pointer = PointerNow();
            bool there = Mathf.Abs(simX - at.x) < 2f && Mathf.Abs(simY - at.y) < 2f, taken = Get(Editor, "hover") == u, fire = false;
            ok = ok && RealMouse(at, LeftDown, 0);
            yield return Frames(4);
            string pressed = PointerNow();
            for (int i = 1; i <= 8 && ok; i++)
            {
                ok = RealMouse(at + new Vector2(100f, -50f) * (px * i / 8f), 0, 0);
                yield return Frames(2);
                fire = fire || GameManager.playerInput.GetButton("Fire");
            }
            mouse_event(LeftUp, 0, 0, 0, UIntPtr.Zero);
            yield return Frames(4);
            Vector2 moved = MoveOf("speed");
            ok = ok && RealMouse(at + new Vector2(100f, -50f) * px, WheelTurn, 120);
            yield return Frames(4);
            float size = SizeOf("speed");
            string text = Text;
            ok = ok && RealMouse(at + new Vector2(100f, -50f) * px, RightDown, 0);
            yield return Frames(4);
            mouse_event(RightUp, 0, 0, 0, UIntPtr.Zero);
            yield return Frames(4);
            bool reset = Text.Length == 0;
            Rect done = ((Rect[])Get(Editor, "buttons"))[3];
            ok = ok && RealMouse(done.center, LeftDown, 0);
            yield return Frames(4);
            shots = 0;
            mouse_event(LeftUp, 0, 0, 0, UIntPtr.Zero);
            yield return Frames(6);
            bool closed = !EditorOpen;
            simPointer = true;
            simX = simY = 5f;
            if (!ok)
            {
                Msg("real mouse: not checked, another window was in front");
                if (EditorOpen) { simKey = KeyCode.F11; yield return Frames(4); }
                SetArrangement("");
                yield return Frames(2);
                yield break;
            }
            Check(there && taken && pressed.Contains("left True right False"), "the real mouse at " + Vec(at) + ": read as " + pointer + ", pressed " + pressed + ", takes the speed block " + taken);
            Check((moved - new Vector2(100f, 50f)).magnitude < 0.1f && size == 1.05f && reset && closed && !fire && shots == 0,
                "dragged by (100, -50) pixels: moved by " + Vec(moved) + ", one notch up: size " + Num(size) + " (" + text + "), right click resets " + reset + ", Done closes " + closed + ", the game saw a Fire button " + fire + ", shots " + shots);
            CheckClosed("the real mouse on Done", false);
        }

        // ------------------------------------------------------------------ on the ground, around the start-up sequence

        private IEnumerator GroundLayoutBefore()
        {
            Harmony h = new Harmony("mafprobe.layout");
            h.Patch(AccessTools.Method(AccessTools.TypeByName("MouseAimFlight.HudEditor"), "ReadPointer"), new HarmonyMethod(typeof(MafProbePlugin), "ReadPointerPrefix"));
            simPointer = true;
            simX = simY = 5f;
            yield return OpenEditor();
            yield return Wait(0.5f);
            string keys = "";
            foreach (object u in Units()) keys += " " + UnitKey(u);
            Check(EditorOpen && keys.Contains("map") && !keys.Contains("speed"), "ground, before the start-up: the editor opens, only panels are offered:" + keys);
            yield return Shot("ground_editor_before_start");
            object map = Unit("map");
            Vector2 at;
            if (map != null && PointOn(map, out at))
            {
                IEnumerator d = DragMouse(at, new Vector2(60f, -40f) * (Screen.height / 1080f));
                while (d.MoveNext()) yield return d.Current;
            }
            Check(Text == "map 60 40 1", "ground, the map dragged: " + Text);
        }

        private IEnumerator GroundLayoutAfter()
        {
            string keys = "";
            foreach (object u in Units()) keys += " " + UnitKey(u);
            Check(EditorOpen && keys.Contains("speed") && Text == "map 60 40 1", "ground, open all through the start-up, the flight data is offered now:" + keys);
            foreach (object u in Units()) Msg("  " + UnitLine(u));
            yield return Shot("ground_editor_after_start");
            simKey = KeyCode.F11;
            yield return Frames(4);
            CheckClosed("F11 on the ground", false);
            SetArrangement("");
            yield return Frames(2);
        }

        /// <summary>The aim goes 120 deg to the side and the editor opens three seconds later: out of the turn and straight on from there.</summary>
        private IEnumerator WideTurnCheck()
        {
            Rigidbody rb = aircraft.CockpitRB();
            Transform nose = aircraft.cockpit.xform;
            SetF("InstructorOn", true);
            holdThrottle = throttle >= 0f || keepSpeed;
            Vector3 ahead = Vector3.ProjectOnPlane(nose.forward, Vector3.up).normalized;
            SetF("AimDir", ahead);
            yield return Wait(8f);
            SetF("AimDir", Quaternion.AngleAxis(120f, Vector3.up) * ahead);
            yield return Wait(3f);
            float start = GlobalPositionExtensions.GlobalY(aircraft.transform.position), v0 = rb.linearVelocity.magnitude, low = start, high = start, bank = 0f, off = 180f, t0 = Time.time, next = 0f, done = 0f, vy = 99f;
            Vector3 to = Vector3.ProjectOnPlane(nose.forward, Vector3.up).normalized;
            yield return OpenEditor();
            bool opened = EditorOpen;
            string course = "";
            while (Time.time < t0 + 40f && EditorOpen && (done == 0f || Time.time < done + 8f))
            {
                float alt = GlobalPositionExtensions.GlobalY(aircraft.transform.position), now = Mathf.Abs(Vector3.SignedAngle(Vector3.up, Vector3.ProjectOnPlane(nose.up, nose.forward), nose.forward));
                off = Vector3.Angle(to, Vector3.ProjectOnPlane(rb.linearVelocity, Vector3.up));
                vy = rb.linearVelocity.y;
                low = Mathf.Min(low, alt);
                high = Mathf.Max(high, alt);
                bank = Mathf.Max(bank, now);
                if (done == 0f && off < 3f && now < 10f && Mathf.Abs(vy) < 5f) done = Time.time;
                if (Time.time - t0 >= next)
                {
                    course += " " + next.ToString("0") + "s:" + alt.ToString("0") + "m/" + vy.ToString("0", CultureInfo.InvariantCulture) + "/" + now.ToString("0") + "deg/" + off.ToString("0");
                    next += 3f;
                }
                yield return null;
            }
            Check(opened && EditorOpen && done > 0f && start - low < 60f && high - start < 300f && off < 4f && Mathf.Abs(vy) < 5f, "opened three seconds into a turn of 120 deg at " + v0.ToString("0") + " m/s: " +
                (start - low).ToString("0") + " m lost, " + (high - start).ToString("0") + " m gained, banked up to " + bank.ToString("0") + " deg, level and on the heading of the nose after " +
                (done > 0f ? (done - t0).ToString("0") + " s" : "(never)") + ", " + off.ToString("0.0") + " deg off it at the end, " + rb.linearVelocity.magnitude.ToString("0") + " m/s");
            Msg("  altitude, climb, bank and degrees off:" + course);
            simKey = KeyCode.F11;
            yield return Frames(4);
        }

        /// <summary>The player takes over while the editor is open: the aircraft keeps what it has been left with.</summary>
        private IEnumerator ByHandCheck(bool wings)
        {
            new Harmony("mafprobe.axes").Patch(AccessTools.Method(typeof(Rewired.Player), "GetAxis", new Type[] { typeof(string) }), null, new HarmonyMethod(typeof(MafProbePlugin), "GetAxisPostfix"));
            Rigidbody rb = aircraft.CockpitRB();
            Transform nose = aircraft.cockpit.xform;
            yield return OpenEditor();
            yield return Wait(wings ? 5f : 2f);
            Vector3 before = Vector3.ProjectOnPlane(wings ? rb.linearVelocity : nose.forward, Vector3.up);
            float a0 = GlobalPositionExtensions.GlobalY(aircraft.transform.position), t0 = Time.time;
            if (wings)
            {
                // up, and then a turn
                simPitch = -0.7f;
                while (Time.time < t0 + 4f && rb.linearVelocity.y < 0.17f * rb.linearVelocity.magnitude) yield return null;     // 10 deg
                simPitch = 0f;
                simRoll = 0.6f;
                t0 = Time.time;
                while (Time.time < t0 + 3f && Vector3.Angle(Vector3.up, Vector3.ProjectOnPlane(nose.up, nose.forward)) < 40f) yield return null;
                simRoll = 0f;
                simPitch = -0.6f;
                t0 = Time.time;
                // until it has turned 12 deg; the VL-49 rolls out by itself and goes up instead: no steeper than 25 deg
                while (Time.time < t0 + 6f && Vector3.Angle(before, Vector3.ProjectOnPlane(rb.linearVelocity, Vector3.up)) < 12f &&
                       rb.linearVelocity.y < 0.42f * rb.linearVelocity.magnitude) yield return null;
                simPitch = 0f;
            }
            else
            {
                simYaw = 0.8f;
                yield return Wait(2f);
                simYaw = 0f;
            }
            Vector3 left = Vector3.ProjectOnPlane(wings ? rb.linearVelocity : nose.forward, Vector3.up);
            float a1 = GlobalPositionExtensions.GlobalY(aircraft.transform.position), level = float.NaN, low = float.MaxValue, high = float.MinValue;
            t0 = Time.time;
            string course = "";
            float next = 0f;
            while (Time.time < t0 + 16f && EditorOpen)
            {
                Vector3 v = rb.linearVelocity;
                float alt = GlobalPositionExtensions.GlobalY(aircraft.transform.position);
                if (float.IsNaN(level) && Mathf.Abs(Mathf.Asin(v.y / Mathf.Max(1f, v.magnitude)) * Mathf.Rad2Deg) < 1.5f) level = alt;
                if (Time.time > t0 + 10f) { low = Mathf.Min(low, alt); high = Mathf.Max(high, alt); }
                if (Time.time - t0 >= next)
                {
                    course += " " + next.ToString("0") + "s:" + alt.ToString("0") + "m/" + v.y.ToString("0.0", CultureInfo.InvariantCulture);
                    next += 2f;
                }
                yield return null;
            }
            Vector3 end = Vector3.ProjectOnPlane(wings ? rb.linearVelocity : nose.forward, Vector3.up);
            float turned = Vector3.SignedAngle(before, left, Vector3.up), off = Vector3.Angle(left, end);
            Check(EditorOpen && Mathf.Abs(turned) > 5f && off < (wings ? 4f : 8f) && (!wings || level > a0 + 25f && low > level - 40f && high < level + 40f),
                "taken over by hand while editing: turned " + turned.ToString("0") + " deg and left there, " + off.ToString("0.0") + " deg off that after 16 s; altitude " + a0.ToString("0") + " -> " + a1.ToString("0") +
                " when let go, level at " + level.ToString("0") + ", then " + low.ToString("0") + " .. " + high.ToString("0"));
            Msg("  altitude and climb after letting go:" + course);
            Call("SaveRecording");
            yield return Wait(1.1f);
            simKey = KeyCode.F11;
            yield return Frames(4);
        }

        /// <summary>Opened in a steep climb: it comes over the top the right way up, and stays level then.</summary>
        private IEnumerator ClimbCheck()
        {
            Rigidbody rb = aircraft.CockpitRB();
            Transform nose = aircraft.cockpit.xform;
            Vector3 ahead = Vector3.ProjectOnPlane(rb.linearVelocity, Vector3.up).normalized;
            SetF("AimDir", (ahead + Vector3.up).normalized);
            float t0 = Time.time;
            while (Time.time < t0 + 12f && rb.linearVelocity.y < 0.6f * rb.linearVelocity.magnitude) yield return null;      // 37 deg
            float from = Mathf.Asin(rb.linearVelocity.normalized.y) * Mathf.Rad2Deg, speed = rb.linearVelocity.magnitude;
            float start = GlobalPositionExtensions.GlobalY(aircraft.transform.position), top = start;
            yield return OpenEditor();
            t0 = Time.time;
            float level = float.NaN, bank = 0f, low = float.MaxValue, high = float.MinValue, next = 0f, slowest = speed;
            string course = "";
            while (Time.time < t0 + 30f && EditorOpen)
            {
                Vector3 v = rb.linearVelocity;
                float alt = GlobalPositionExtensions.GlobalY(aircraft.transform.position), t = Time.time - t0;
                top = Mathf.Max(top, alt);
                slowest = Mathf.Min(slowest, v.magnitude);
                bank = Mathf.Max(bank, Vector3.Angle(Vector3.up, Vector3.ProjectOnPlane(nose.up, nose.forward)));
                if (float.IsNaN(level) && v.normalized.y < 0.026f) level = t;
                if (t > 22f) { low = Mathf.Min(low, alt); high = Mathf.Max(high, alt); }
                if (t >= next)
                {
                    course += " " + t.ToString("0") + "s:" + alt.ToString("0") + "m/" + v.y.ToString("0.0", CultureInfo.InvariantCulture);
                    next += 2f;
                }
                yield return null;
            }
            Check(EditorOpen && level < 20f && high - low < 40f && bank < 100f, "opened in a climb of " + from.ToString("0") + " deg at " + speed.ToString("0") + " m/s: level after " + level.ToString("0.0") + " s, " + (top - start).ToString("0") +
                " m higher at the top, bank at most " + bank.ToString("0") + " deg, slowest " + slowest.ToString("0") + " m/s; in the last 8 s " + low.ToString("0") + " .. " + high.ToString("0"));
            Msg("  altitude and climb:" + course);
            Call("SaveRecording");
            yield return Wait(1.1f);
            simKey = KeyCode.F11;
            yield return Frames(4);
        }

        // ------------------------------------------------------------------ ground ahead

        private readonly List<GameObject> slabs = new List<GameObject>();

        /// <summary>A block of ground whose upper side runs from one point to the other; it moves with the floating origin.</summary>
        private void Slab(Vector3 from, Vector3 to, float width, float thick)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Quaternion q = Quaternion.LookRotation(to - from, Vector3.up);
            go.layer = PhysicsLayers.Statics;
            go.transform.SetParent(Datum.origin, true);
            go.transform.rotation = q;
            go.transform.position = (from + to) * 0.5f - q * Vector3.up * (thick * 0.5f);
            go.transform.localScale = new Vector3(width, thick, (to - from).magnitude);
            slabs.Add(go);
        }

        private void NoSlabs()
        {
            foreach (GameObject go in slabs) UnityEngine.Object.DestroyImmediate(go);
            slabs.Clear();
        }

        /// <summary>
        /// What the mod's look at the ground sees of the real map: how far away it still finds land, and that straight below it
        /// agrees with the game's radar altitude.
        /// </summary>
        private void SampleGround()
        {
            MethodInfo look = AccessTools.Method(mcType, "GroundAt");
            int what = PhysicsLayers.AutopilotAvoid | PhysicsLayers.ShipsMask;     // as Trouble in the controller
            Vector3 at = aircraft.transform.position;
            float sea = Datum.LocalSeaY, below = at.y - (float)look.Invoke(null, new object[] { at, what }) - aircraft.definition.spawnOffset.y, far = 0f, top = 0f;
            int land = 0, n = 0;
            System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew();
            for (int a = 0; a < 360; a += 10)
                for (float d = 500f; d <= 40000f; d += 500f)
                {
                    float up = (float)look.Invoke(null, new object[] { at + Quaternion.Euler(0f, a, 0f) * Vector3.forward * d, what }) - sea;
                    n++;
                    if (up < 1f) continue;
                    land++;
                    far = Mathf.Max(far, d);
                    top = Mathf.Max(top, up);
                }
            Check(land > 100 && far > 15000f && Mathf.Abs(below - aircraft.radarAlt) < 15f, "the look at the ground: " + land + " of " + n + " places are land, the furthest " + (far / 1000f).ToString("0.0") + " km away, the highest " +
                top.ToString("0") + " m; below " + below.ToString("0") + " m, radar altitude " + aircraft.radarAlt.ToString("0") + " m; " + (w.Elapsed.TotalMilliseconds * 1000.0 / n).ToString("0.0", CultureInfo.InvariantCulture) + " us each");

            // strips: never lower than the highest of a close grid of places on it, and as a rule not higher either
            object wings = AccessTools.Field(mcType, "wingTips") != null ? F("wingTips") : null;     // up to 1.5.3 only a span
            float half = wings != null ? (float)AccessTools.Field(wings.GetType(), "HalfSpan").GetValue(wings) : (float)F("halfSpan"), under = 0f, above = 0f;
            int strips = 0, higher = 0, bad = 0;
            double us = 0.0;
            string worst = "";
            System.Random rnd = new System.Random(7);
            for (int i = 0; i < 6000 && strips < 400; i++)
            {
                Vector3 way = Quaternion.Euler(0f, (float)rnd.NextDouble() * 360f, 0f) * Vector3.forward, side = Vector3.Cross(Vector3.up, way);
                float from = 200f + (float)rnd.NextDouble() * 39000f, to = from + 20f + (float)rnd.NextDouble() * 330f, best = sea;
                if ((float)look.Invoke(null, new object[] { at + way * from, what }) < sea + 1f) continue;
                w.Reset();
                w.Start();
                Vector2 strip = (Vector2)Call("Highest", at, way, from, to, -1e6f, what);
                us += w.Elapsed.TotalMilliseconds * 1000.0;
                strips++;
                float wide = half + 5f + Mathf.Min(10f, to * 0.05f), here = (float)look.Invoke(null, new object[] { at + way * strip.x, what });
                for (float d = from; d <= to; d += 5f)
                    for (float s = -wide; s <= wide; s += 5f) best = Mathf.Max(best, (float)look.Invoke(null, new object[] { at + way * d + side * s, what }));
                float e = strip.y - best;
                if (e < -0.5f) bad++;
                if (e > 5f) higher++;
                if (e < under || e > above) worst += " " + e.ToString("0.0", CultureInfo.InvariantCulture) + "@" + from.ToString("0") + "+" + (to - from).ToString("0") + "/" + (here - sea).ToString("0");
                under = Mathf.Min(under, e);
                above = Mathf.Max(above, e);
            }
            Check(strips > 100 && bad == 0 && higher < strips / 10, "strips of ground: " + strips + ", against a grid of 5 m: " + bad + " lower than it, by up to " + (-under).ToString("0.0", CultureInfo.InvariantCulture) + " m, " + higher + " more than 5 m higher, by up to " +
                above.ToString("0.0", CultureInfo.InvariantCulture) + " m; " + (us / Mathf.Max(1, strips)).ToString("0.0", CultureInfo.InvariantCulture) + " us each;" + worst);
        }

        // how long the mod's look at what lies ahead takes, four times a second
        private static readonly System.Diagnostics.Stopwatch lookWatch = new System.Diagnostics.Stopwatch();
        private static readonly List<float> looks = new List<float>();

        private static void LookPrefix() { lookWatch.Reset(); lookWatch.Start(); }

        private static void LookPostfix()
        {
            float us = (float)(lookWatch.Elapsed.TotalMilliseconds * 1000.0);
            if (us > 3f) looks.Add(us);     // otherwise it was not time for one
        }

        /// <summary>
        /// The editor is open and there is ground ahead: an aeroplane 80 m above a plain climbs over a hill of 400 m and stays
        /// level up there. A wall that nothing gets over closes the editor in time to turn away, and in front of one it does
        /// not open. A helicopter gets the same warning of anything that stands as high as it flies.
        /// </summary>
        private IEnumerator HillScenario(CameraStateManager cam)
        {
            bool rotorcraft = LayoutStart();
            holdThrottle = throttle >= 0f;
            yield return Wait(3f);
            Call("EnterWtView", cam, aircraft);
            yield return Wait(4f);
            Rigidbody rb = aircraft.CockpitRB();
            Vector3 v = rb.linearVelocity, f = Vector3.ProjectOnPlane(v, Vector3.up).normalized, at = aircraft.transform.position, up = Vector3.up;
            float speed = v.magnitude;
            SampleGround();
            looks.Clear();
            new Harmony("mafprobe.look").Patch(AccessTools.Method(mcType, "Trouble"), new HarmonyMethod(typeof(MafProbePlugin), "LookPrefix"), new HarmonyMethod(typeof(MafProbePlugin), "LookPostfix"));
            if (!rotorcraft || speed > 115f)
            {
                float start = speed * 20f, rise = 400f, run = rise / Mathf.Tan(15f * Mathf.Deg2Rad), a0 = GlobalPositionExtensions.GlobalY(at);
                Vector3 plain = at - up * 80f;
                Slab(plain - f * 500f, plain + f * start, 4000f, 60f);
                Slab(plain + f * start, plain + f * (start + run) + up * rise, 4000f, 60f);
                Slab(plain + f * (start + run) + up * rise, plain + f * (start + run + 60f * speed) + up * rise, 4000f, 60f);
                yield return Wait(0.2f);
                yield return OpenEditor();
                float t0 = Time.time, lowest = float.MaxValue, next = 0f, slowest = speed, end = 20f + run / speed + 18f;
                string course = "";
                while (Time.time < t0 + end && EditorOpen)
                {
                    float t = Time.time - t0;
                    lowest = Mathf.Min(lowest, aircraft.radarAlt);
                    slowest = Mathf.Min(slowest, rb.linearVelocity.magnitude);
                    if (t >= next)
                    {
                        course += " " + t.ToString("0") + "s:" + (GlobalPositionExtensions.GlobalY(aircraft.transform.position) - a0 + 80f).ToString("0") + "(" + aircraft.radarAlt.ToString("0") + ")/" +
                                  rb.linearVelocity.y.ToString("0", CultureInfo.InvariantCulture);
                        next += 3f;
                    }
                    if (t > 20f && t < 20f + Time.deltaTime * 1.5f) yield return Shot("hill_ahead");
                    yield return null;
                }
                float vy = rb.linearVelocity.y, over = aircraft.radarAlt;
                Check(EditorOpen && lowest > 45f && over > 50f && over < 250f && Mathf.Abs(vy) < 5f, "80 m above a plain, a hill of 400 m and 15 deg " + (start / 1000f).ToString("0.0") + " km ahead, " + speed.ToString("0") +
                    " m/s: at least " + lowest.ToString("0") + " m clear, " + over.ToString("0") + " m above the top in the end, climb " + vy.ToString("0.0") + " m/s, slowest " + slowest.ToString("0") + " m/s");
                Msg("  metres above the plain (above the ground) and climb:" + course);
                yield return Shot("hill_top");
                Call("SaveRecording");
                yield return Wait(1.1f);
                if (EditorOpen)
                {
                    simKey = KeyCode.F11;
                    yield return Frames(4);
                }
                NoSlabs();
                yield return Wait(1f);

                // a tower as they stand in the cities of the game's maps: 40 m wide, passed in a fraction of a second
                v = rb.linearVelocity;
                f = Vector3.ProjectOnPlane(v, Vector3.up).normalized;
                at = aircraft.transform.position;
                speed = v.magnitude;
                plain = at - up * 80f;
                Vector3 roof = plain + f * speed * 20f + up * 300f;
                Slab(plain - f * 500f, plain + f * speed * 60f, 4000f, 60f);
                Slab(roof - f * 20f, roof + f * 20f, 40f, 300f);
                Transform tower = slabs[1].transform;
                yield return Wait(0.2f);
                yield return OpenEditor();
                t0 = Time.time;
                float clear = float.MaxValue, aside = float.MaxValue;
                while (Time.time < t0 + 26f && EditorOpen)
                {
                    Vector3 off = aircraft.transform.position - tower.position;
                    if (Mathf.Abs(Vector3.Dot(off, f)) < 20f + speed * 0.05f)
                    {
                        clear = Mathf.Min(clear, off.y - 150f);
                        aside = Mathf.Min(aside, Mathf.Abs(Vector3.Dot(off, Vector3.Cross(up, f))));
                    }
                    yield return null;
                }
                Check(EditorOpen && clear > 45f && clear < 250f && aside < 60f, "80 m above a plain, a tower of 300 m, 40 m wide, 20 s ahead at " + speed.ToString("0") + " m/s: passed " + clear.ToString("0") + " m above its roof, " +
                    aside.ToString("0") + " m to the side of its middle");
                if (EditorOpen)
                {
                    simKey = KeyCode.F11;
                    yield return Frames(4);
                }
                NoSlabs();
                yield return Wait(1f);
            }
            foreach (bool open in new bool[] { true, false })
            {
                v = rb.linearVelocity;
                f = Vector3.ProjectOnPlane(v, Vector3.up).normalized;
                at = aircraft.transform.position;
                speed = v.magnitude;
                Vector3 foot = at + f * speed * (open ? 9.5f : 5f);      // a KR-67 at 350 m/s gets over one 12 s ahead
                foot.y = Datum.LocalSeaY + 4900f;
                Slab(foot, foot + f * 300f, rotorcraft ? 40f : 6000f, 4900f);
                yield return Wait(0.2f);
                yield return OpenEditor();
                if (open)
                {
                    bool opened = EditorOpen;
                    float t0 = Time.time;
                    while (EditorOpen && Time.time < t0 + 6f) yield return null;
                    float left = Vector3.Dot(slabs[0].transform.position - f * 150f - aircraft.transform.position, f) / Mathf.Max(1f, Vector3.Dot(rb.linearVelocity, f));
                    bool closed = !EditorOpen;
                    NoSlabs();
                    Check(opened && closed && left > 6.5f && left < 9f, "a wall 9.5 s ahead at " + speed.ToString("0") + " m/s: opened " + opened + ", closed by itself " + closed + ", " + left.ToString("0.0") + " s before the wall");
                    yield return Shot("ground_ahead_report");
                    CheckClosed("the ground ahead", false);
                }
                else
                {
                    bool opened = EditorOpen;
                    NoSlabs();
                    // behind another window it still holds the mouse from the time before, see CheckClosed
                    Check(!opened && (!Application.isFocused || !(bool)Get(Editor, "HoldsMouse")) && !Cursor.visible, "a wall 5 s ahead: the editor does not open: " + EditorState());
                    yield return Wait(1f);
                    yield return OpenEditor();
                    yield return Wait(2f);
                    Check(EditorOpen, "without the wall it opens and stays open");
                    simKey = KeyCode.F11;
                    yield return Frames(4);
                }
                yield return Wait(1.5f);
            }
            if (!rotorcraft)
            {
                IEnumerator lazy = LazyPilotChecks();
                while (lazy.MoveNext()) yield return lazy.Current;
            }
            looks.Sort();
            if (looks.Count > 10) Check(looks[looks.Count / 2] < 1500f, "the look ahead: " + looks.Count + " times, half of them in less than " + looks[looks.Count / 2].ToString("0") + " us, nine out of ten in less than " +
                looks[looks.Count * 9 / 10].ToString("0") + " us, the longest " + looks[looks.Count - 1].ToString("0") + " us");
            Msg("end of the hill checks; health " + Health() + "; mod errors: " + F("errorCount"));
        }

        /// <summary>
        /// A joystick that does not come to rest in the middle does not take the aircraft off its altitude and heading. And
        /// with the throttle closed the editor gives the aircraft back while it still flies.
        /// </summary>
        private IEnumerator LazyPilotChecks()
        {
            new Harmony("mafprobe.axes").Patch(AccessTools.Method(typeof(Rewired.Player), "GetAxis", new Type[] { typeof(string) }), null, new HarmonyMethod(typeof(MafProbePlugin), "GetAxisPostfix"));
            Rigidbody rb = aircraft.CockpitRB();
            yield return OpenEditor();
            yield return Wait(6f);
            Vector3 way = Vector3.ProjectOnPlane(rb.linearVelocity, Vector3.up);
            float a0 = GlobalPositionExtensions.GlobalY(aircraft.transform.position), low = a0, high = a0, t0 = Time.time;
            simPitch = 0.25f;
            simRoll = 0.2f;
            while (Time.time < t0 + 15f && EditorOpen)
            {
                float a = GlobalPositionExtensions.GlobalY(aircraft.transform.position);
                low = Mathf.Min(low, a);
                high = Mathf.Max(high, a);
                yield return null;
            }
            simPitch = simRoll = 0f;
            float off = Vector3.Angle(way, Vector3.ProjectOnPlane(rb.linearVelocity, Vector3.up));
            Check(EditorOpen && low > a0 - 60f && high < a0 + 60f && off < 12f, "a joystick resting off centre (pitch 0.25, roll 0.2) for 15 s: altitude " + a0.ToString("0") + ", " + low.ToString("0") + " .. " + high.ToString("0") +
                ", heading " + off.ToString("0.0") + " deg off");
            // a gentle pull, too weak to count while it lasts
            yield return Wait(2f);
            a0 = GlobalPositionExtensions.GlobalY(aircraft.transform.position);
            t0 = Time.time;
            simPitch = -0.3f;
            while (Time.time < t0 + 10f && rb.linearVelocity.y < 0.17f * rb.linearVelocity.magnitude) yield return null;     // 10 deg
            simPitch = 0f;
            float a1 = GlobalPositionExtensions.GlobalY(aircraft.transform.position), pulled = Time.time - t0;
            low = float.MaxValue;
            high = float.MinValue;
            t0 = Time.time;
            while (Time.time < t0 + 16f && EditorOpen)
            {
                float a = GlobalPositionExtensions.GlobalY(aircraft.transform.position);
                if (Time.time > t0 + 12f) { low = Mathf.Min(low, a); high = Mathf.Max(high, a); }
                yield return null;
            }
            Check(EditorOpen && a1 > a0 + 15f && low > a1 - 10f && high < low + 40f, "pulled up gently (0.3) for " + pulled.ToString("0.0") + " s: altitude " + a0.ToString("0") + " -> " + a1.ToString("0") + " when let go, then " +
                low.ToString("0") + " .. " + high.ToString("0"));
            // the throttle closed
            closeThrottle = true;
            a0 = GlobalPositionExtensions.GlobalY(aircraft.transform.position);
            t0 = Time.time;
            float next = 0f, v0 = rb.linearVelocity.magnitude;
            string course = "";
            while (Time.time < t0 + 170f && EditorOpen)
            {
                if (Time.time - t0 >= next)
                {
                    course += " " + next.ToString("0") + "s:" + rb.linearVelocity.magnitude.ToString("0") + "m/s/" + (GlobalPositionExtensions.GlobalY(aircraft.transform.position) - a0).ToString("0") + "m";
                    next += 8f;
                }
                yield return null;
            }
            bool closed = !EditorOpen;
            Vector3 b = Quaternion.Inverse(rb.rotation) * rb.linearVelocity;
            float speed = rb.linearVelocity.magnitude, sink = rb.linearVelocity.y, lost = a0 - GlobalPositionExtensions.GlobalY(aircraft.transform.position), aoa = Mathf.Atan2(-b.y, b.z) * Mathf.Rad2Deg;
            yield return Shot("too_slow_report");
            yield return OpenEditor();
            bool refused = !EditorOpen;
            float lever = aircraft.GetInputs().throttle, was = throttle;
            bool held = holdThrottle;
            closeThrottle = false;
            holdThrottle = true;
            throttle = 1f;
            Check(closed && refused && lost < 60f && sink > -8f, "the throttle closed at " + v0.ToString("0") + " m/s: the editor closes by itself " + closed + " after " + (Time.time - t0).ToString("0") + " s at " + speed.ToString("0") +
                " m/s, " + aoa.ToString("0.0") + " deg angle of attack, climb " + sink.ToString("0.0") + " m/s, " + lost.ToString("0") + " m lower; opens again then: " + !refused +
                " (throttle " + lever.ToString("0.00") + ", landing speed " + aircraft.definition.aircraftParameters.landingSpeed.ToString("0") + ")");
            Msg("  speed and altitude:" + course);
            yield return Wait(6f);
            throttle = was;
            holdThrottle = held;
        }

        /// <summary>With mouse aim out of a dive, and with stock flight controls out of a bank: level, on the old heading.</summary>
        private IEnumerator HoldChecks(CameraStateManager cam, bool rotorcraft)
        {
            holdThrottle = throttle >= 0f || keepSpeed;
            foreach (bool aim in new bool[] { true, false })
            {
                SetF("InstructorOn", true);
                Vector3 ahead = Vector3.ProjectOnPlane(aircraft.cockpit.xform.forward, Vector3.up).normalized;
                Vector3 to = rotorcraft ? (ahead - Vector3.up * 0.09f).normalized
                                        : (Quaternion.AngleAxis(aim ? 40f : -40f, Vector3.up) * ahead * Mathf.Cos(20f * Mathf.Deg2Rad) - Vector3.up * Mathf.Sin(20f * Mathf.Deg2Rad)).normalized;
                SetF("AimDir", to);
                yield return Wait(rotorcraft ? 3f : 4f);
                if (!aim) SetF("InstructorOn", false);
                yield return null;
                Vector3 v0 = aircraft.CockpitRB().linearVelocity;
                Vector3 heading = Vector3.ProjectOnPlane(aircraft.cockpit.xform.forward, Vector3.up).normalized;
                Msg(State("before the editor opens, " + (aim ? "mouse aim" : "stock controls")));
                yield return OpenEditor();
                float lowest = float.MaxValue, a10 = 0f, a25 = 0f, t0 = Time.time;
                float start = GlobalPositionExtensions.GlobalY(aircraft.transform.position);
                bool wings = !rotorcraft || v0.magnitude > 115f;    // the VL-49 at speed: levels off like an aeroplane
                // how steady it is once it has settled: climb, load factor, bank and nose after ten seconds
                Vector2 climbs = new Vector2(float.MaxValue, float.MinValue), gs = climbs, banks = climbs, noses = climbs;
                string course = "";
                float next = 0f;
                while (Time.time - t0 < 18f && EditorOpen)
                {
                    float alt = GlobalPositionExtensions.GlobalY(aircraft.transform.position), t = Time.time - t0;
                    lowest = Mathf.Min(lowest, alt);
                    if (t < 10f) a10 = alt;
                    a25 = alt;
                    Vector3 fwd = aircraft.cockpit.xform.forward;
                    float bank = -Vector3.SignedAngle(Vector3.up, Vector3.ProjectOnPlane(aircraft.cockpit.xform.up, fwd), fwd), vy = aircraft.CockpitRB().linearVelocity.y;
                    if (t > 10f)
                    {
                        climbs = new Vector2(Mathf.Min(climbs.x, vy), Mathf.Max(climbs.y, vy));
                        gs = new Vector2(Mathf.Min(gs.x, aircraft.gForce), Mathf.Max(gs.y, aircraft.gForce));
                        banks = new Vector2(Mathf.Min(banks.x, bank), Mathf.Max(banks.y, bank));
                        float high = Mathf.Asin(fwd.y) * Mathf.Rad2Deg;
                        noses = new Vector2(Mathf.Min(noses.x, high), Mathf.Max(noses.y, high));
                    }
                    if (t >= next)
                    {
                        course += " " + t.ToString("0") + "s:" + alt.ToString("0") + "m/" + vy.ToString("0.0", CultureInfo.InvariantCulture);
                        next += 2f;
                    }
                    yield return null;
                }
                Vector3 v = aircraft.CockpitRB().linearVelocity;
                float off = Vector3.Angle(heading, Vector3.ProjectOnPlane(v, Vector3.up));
                bool ok = EditorOpen && (!wings || Mathf.Abs(a25 - a10) < 40f && off < 4f && noses.y - noses.x < 5f);
                Check(ok, (aim ? "mouse aim" : "stock controls") + ", 18 s of editing: altitude " + start.ToString("0") + " -> lowest " + lowest.ToString("0") + ", " + a10.ToString("0") + " after 10 s, " + a25.ToString("0") +
                    " at the end; heading " + off.ToString("0.0") + " deg off, speed " + v.magnitude.ToString("0"));
                Msg("  altitude and climb:" + course);
                Msg("  after ten seconds: climb " + Vec(climbs) + " m/s, load " + Vec(gs) + " g, bank " + Vec(banks) + " deg, nose " + Vec(noses) + " deg up");
                Msg(State("after 18 s"));
                yield return Shot(aim ? "hold_mouse_aim" : "hold_stock");
                Call("SaveRecording");
                yield return Wait(1.1f);        // the file's name has the second in it
                simKey = KeyCode.F11;
                yield return Frames(4);
                Check((bool)F("InstructorOn") == aim && (bool)AccessTools.Method(mcType, "InstructorWanted").Invoke(Mc, null) == aim, "closed: the flight controls are as before, instructor " + F("InstructorOn"));
            }
            SetF("InstructorOn", true);
            IEnumerator hand = ByHandCheck(!rotorcraft || aircraft.CockpitRB().linearVelocity.magnitude > 115f);
            while (hand.MoveNext()) yield return hand.Current;
            if (!rotorcraft) yield break;
            // a helicopter that dives at something when the editor opens: not all the way down
            Vector3 level = Vector3.ProjectOnPlane(aircraft.cockpit.xform.forward, Vector3.up).normalized;
            SetF("AimDir", (level * Mathf.Cos(25f * Mathf.Deg2Rad) - Vector3.up * Mathf.Sin(25f * Mathf.Deg2Rad)).normalized);
            yield return Wait(1f);
            float speedNow = aircraft.CockpitRB().linearVelocity.magnitude;
            yield return OpenEditor();
            yield return Wait(1f);
            float up = Mathf.Asin(((Vector3)F("AimDir")).y) * Mathf.Rad2Deg;
            Check(EditorOpen && up > -10.5f, "opened in a helicopter's dive (aim 25 deg down, " + speedNow.ToString("0") + " m/s): the aim is " + up.ToString("0.0") + " deg up after a second");
            simKey = KeyCode.F11;
            yield return Frames(4);
            // rotorcraft left to the stock controls by the setting: flown on all the same while the mouse is busy
            MethodInfo wanted = AccessTools.Method(mcType, "InstructorWanted");
            object setting = Cfg("RotorcraftMouseAim").BoxedValue;
            Cfg("RotorcraftMouseAim").BoxedValue = false;
            yield return Wait(0.5f);
            bool stockBefore = !(bool)wanted.Invoke(Mc, null);
            yield return OpenEditor();
            yield return Wait(8f);
            bool flown = (bool)wanted.Invoke(Mc, null);
            Vector3 f = aircraft.cockpit.xform.forward;
            float tilt = Vector3.SignedAngle(Vector3.up, Vector3.ProjectOnPlane(aircraft.cockpit.xform.up, f), f), pitch = Mathf.Asin(f.y) * Mathf.Rad2Deg;
            simKey = KeyCode.F11;
            yield return Frames(4);
            bool stockAfter = !(bool)wanted.Invoke(Mc, null);
            Cfg("RotorcraftMouseAim").BoxedValue = setting;
            Check(stockBefore && flown && stockAfter && Mathf.Abs(tilt) < 15f && Mathf.Abs(pitch) < 20f, "RotorcraftMouseAim off: stock before " + stockBefore + ", flown while editing " + flown +
                " (after 8 s bank " + tilt.ToString("0.0") + ", nose " + pitch.ToString("0.0") + " deg), stock again " + stockAfter);
        }
    }

    /// <summary>
    /// Stands in for BepInEx ConfigurationManager: its GUID and property, and what it does with the cursor (shown every
    /// frame while the window is open; put back afterwards only if it was hidden or locked before).
    /// </summary>
    [BepInPlugin(Guid, "MafProbe settings window", "18.4.1")]
    public sealed class FakeSettingsWindow : BaseUnityPlugin
    {
        public const string Guid = "com.bepis.bepinex.configurationmanager";
        private bool open, wasVisible;
        private CursorLockMode wasLocked;

        public bool DisplayingWindow
        {
            get { return open; }
            set
            {
                if (open == value) return;
                open = value;
                if (open)
                {
                    wasVisible = Cursor.visible;
                    wasLocked = Cursor.lockState;
                }
                else if (!wasVisible || wasLocked != CursorLockMode.None)
                {
                    Cursor.lockState = wasLocked;
                    Cursor.visible = wasVisible;
                }
            }
        }

        private void Update() { Show(); }
        private void LateUpdate() { Show(); }

        private void Show()
        {
            if (!open) return;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }
    }
}
