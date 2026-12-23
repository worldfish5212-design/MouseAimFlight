// HudEditor.cs - arranging the game's HUD by hand, in flight (third-person view, HudEditorKey = F11).
//
// Every part that can be moved gets a frame: drag it to move it, turn the wheel over it to resize it, right click it to
// put it back. A small window has the sizes for all of them, the free-look sensitivity, undo and "reset all". A change
// is on the screen at once and in the config file as soon as the mouse button is let go.
//
// While the editor is open the mouse belongs to it: the game's mouse bindings are off (fire, brake, weapon keys on mouse
// buttons), no click reaches the game's own menus and map icons, and Fire on a key or a joystick is held back
// (WeaponSafetyPatch). The aircraft is flown on by the instructor (MouseAimController.HoldFlight). ConfigurationManager's
// window (F1) may be opened over it and has the mouse for that time (SettingsWindow).
//
// Drawn and operated from one reading of the pointer per frame (ReadPointer), not through Unity's GUI events.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.UI;

namespace MouseAimFlight
{
    internal sealed class HudEditor
    {
        /// <summary>
        /// The game shows the cursor while any of its cursor flags is set (menu, map, chat ...). This one is the mod's own:
        /// sharing one with a menu of the game would take the cursor away from that menu.
        /// </summary>
        private const CursorFlags OwnCursorFlag = (CursorFlags)(1 << 20);

        private const float WindowWidth = 372f, Pad = 14f, DragThreshold = 4f, Magnet = 8f;
        private const int UndoSteps = 100;

        private struct Pointer
        {
            public Vector2 At;          // pixels from the top left corner of the screen
            public bool Left, Right;    // held
            public float Wheel;         // notches up since the last frame
        }

        private enum Grip { None, Part, Slider, Button, Window }

        private sealed class Slider
        {
            public string Label;
            public ConfigEntry<float> Entry;
            public float Min, Max;
            public bool Log;            // equal steps multiply
            public Rect Row, Bar, Hit;  // pixels
        }

        private struct State
        {
            public string Arrangement;
            public float Data, Panels, Look;
        }

        private readonly HudParts parts;
        private readonly List<HudUnit> units = new List<HudUnit>();
        private readonly List<State> undo = new List<State>();
        private readonly Slider[] sliders;
        private readonly string[] buttonText;
        private readonly Rect[] buttons = new Rect[4];
        private const int ButtonUndo = 0, ButtonResetPart = 1, ButtonResetAll = 2, ButtonDone = 3;

        private Pointer was;
        private Grip grip;
        private int gripIndex;                  // of the slider or button held
        private HudUnit gripUnit, hover, selected;
        private HudUnit last;                   // the part handled last, and where the pointer was then: see Under
        private Vector2 lastAt;
        private bool moving;                    // the held part has left its place
        private HudUnit dropped;                // let go in the last frame: see Settle
        private HudPlace gripPlace;             // the part's place and size when it was taken
        private float gripSize;
        private Vector2 gripAt, gripMove;       // where the pointer and the part (or the window) stood
        private Rect gripRect;
        private float wheelRest;                // part of a notch (touch pads)
        private bool changed;                   // something is to be written to the config file
        private bool arranged;                  // the arrangement too: its text may just be typed in the settings window
        private bool unsaved;                   // the config file could not be written ...
        private float saveAgainAt;              // ... and is tried again at this time
        private float changedAt, lookAgainAt;
        private string rememberedFor;
        private float rememberedAt;
        private State seen;                     // how things stood at the end of the last frame
        private Rect window;
        private Vector2 windowAt, windowScreen;     // window units from the top left corner; the screen it was put on

        private bool savedOnSet;
        private GameObject shield;
        private Rewired.Mouse gameMouse;
        private bool gameMouseWasOn;
        private int closedFrame;
        private bool cursorLeft;                // closed under ConfigurationManager's window: see ReturnMouse

        private Texture2D white;
        private GUIStyle text;

        public bool Open { get; private set; }

        /// <summary>The mod flies the aircraft on meanwhile. Not when the editor was opened on the ground.</summary>
        public bool Flown { get; set; }

        /// <summary>
        /// The mouse does nothing else in the game: while the editor is open, and until the button that closed it is let go
        /// (it may well be the trigger).
        /// </summary>
        public bool HoldsMouse { get; private set; }

        public HudEditor(HudParts parts)
        {
            this.parts = parts;
            sliders = new Slider[]
            {
                new Slider { Label = Lang.T("中间飞行数据的大小", "Size of the flight data"), Entry = Settings.ThirdPersonHudScale, Min = 0.5f, Max = 1.5f },
                new Slider { Label = Lang.T("角落面板的大小", "Size of the corner panels"), Entry = Settings.ThirdPersonPanelScale, Min = 0.5f, Max = 1.5f },
                new Slider { Label = Lang.T("自由视角灵敏度", "Free-look sensitivity"), Entry = Settings.FreeLookSensitivity, Min = 0.1f, Max = 5f, Log = true },
            };
            buttonText = new string[] { Lang.T("撤销", "Undo"), Lang.T("还原此项", "Reset part"), Lang.T("全部还原", "Reset all"), Lang.T("完成", "Done") };
        }

        // ------------------------------------------------------------------ opening and closing

        public void Start()
        {
            if (Open) return;
            Open = true;
            grip = Grip.None;
            hover = selected = gripUnit = last = dropped = null;
            changed = arranged = false;         // and unsaved as it was
            undo.Clear();
            rememberedFor = null;
            wheelRest = 0f;
            lookAgainAt = 0f;
            was = Now();
            was.Left = was.Right = true;        // a button that is down already does not count as pressed
            savedOnSet = Settings.File.SaveOnConfigSet;
            Settings.File.SaveOnConfigSet = false;      // not for every step of a slider: see Commit
            Settings.File.SettingChanged += SettingChanged;
            CursorManager.SetFlag(OwnCursorFlag, true);
            TakeMouse();
            RaiseShield();
            Arrange();          // it is drawn in this frame already
            seen = Current();
        }

        /// <summary>Ends the editing; what has been changed is kept.</summary>
        public void Close()
        {
            if (!Open) return;
            Open = false;
            closedFrame = Time.frameCount;
            if (dropped != null) Settle(dropped);
            if (grip == Grip.Part && moving) Settle(gripUnit);
            grip = Grip.None;
            moving = false;
            hover = selected = gripUnit = last = dropped = null;
            units.Clear();
            changed = changed || unsaved;
            try { Commit(); }
            finally
            {
                Settings.File.SettingChanged -= SettingChanged;
                Settings.File.SaveOnConfigSet = savedOnSet;
                if (shield != null) UnityEngine.Object.Destroy(shield);
                shield = null;
                CursorManager.SetFlag(OwnCursorFlag, false);
                cursorLeft = SettingsWindow.Open;
            }
        }

        /// <summary>Every frame, also after the editor was closed: gives the game its mouse back when all buttons are up.</summary>
        public void ReturnMouse(bool now)
        {
            if (cursorLeft && !Open && !SettingsWindow.Open)
            {
                // That window shows the cursor as long as it is open and leaves it the way it was before: here the way it was
                // in the editor, which has been closed since. The game does not look again by itself, and as long as there is
                // a cursor on the screen the mouse does not steer.
                cursorLeft = false;
                CursorManager.Refresh();
            }
            if (!HoldsMouse) return;
            bool keep = Open;
            if (!keep && !now)
            {
                Pointer p = Now();
                keep = p.Left || p.Right || Time.frameCount <= closedFrame + 1 || !Application.isFocused;
            }
            // the game switches its mouse off behind another window, and on again when it comes back to the front
            bool on = gameMouse != null && gameMouse.enabled;
            if (on) gameMouseWasOn = true;
            if (keep)
            {
                if (on) gameMouse.enabled = false;
                return;
            }
            HoldsMouse = false;
            if (gameMouse != null) gameMouse.enabled = gameMouseWasOn;
            gameMouse = null;
        }

        private void TakeMouse()
        {
            if (HoldsMouse) return;
            HoldsMouse = true;
            gameMouse = Rewired.ReInput.isReady ? Rewired.ReInput.controllers.Mouse : null;
            if (gameMouse == null) return;
            gameMouseWasOn = gameMouse.enabled;
            gameMouse.enabled = false;
        }

        /// <summary>
        /// An invisible sheet in front of all of the game's canvases, so that dragging the minimap about does not select the
        /// units on it.
        /// </summary>
        private void RaiseShield()
        {
            shield = new GameObject("MouseAimFlight HUD editor");
            shield.hideFlags = HideFlags.HideAndDontSave;
            UnityEngine.Object.DontDestroyOnLoad(shield);
            Canvas canvas = shield.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 32000;
            shield.AddComponent<GraphicRaycaster>();
            GameObject sheet = new GameObject("sheet");
            sheet.transform.SetParent(shield.transform, false);
            Image image = sheet.AddComponent<Image>();
            image.color = Color.clear;
            image.raycastTarget = true;
            RectTransform rt = image.rectTransform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
        }

        /// <summary>The cursor is on the screen for the editor and for nothing of the game's.</summary>
        public static bool CursorIsOurs { get { return (CursorManager.GetFlags() & ~OwnCursorFlag) == 0; } }

        // ------------------------------------------------------------------ input

        /// <summary>The only place where the editor reads the mouse.</summary>
        private static void ReadPointer(out float x, out float y, out bool left, out bool right, out float wheel)
        {
            Vector3 at = Input.mousePosition;
            x = at.x;
            y = Screen.height - at.y;
            left = Input.GetMouseButton(0);
            right = Input.GetMouseButton(1);
            wheel = Input.mouseScrollDelta.y;
        }

        private static Pointer Now()
        {
            Pointer p = new Pointer();
            ReadPointer(out p.At.x, out p.At.y, out p.Left, out p.Right, out p.Wheel);
            return p;
        }

        /// <summary>One frame of editing. False when the player is done.</summary>
        public bool Tick()
        {
            // hidden: the settings window, opened in the same frame, has put the cursor back the way it was before both
            if (!CursorManager.GetFlag(OwnCursorFlag) || !Cursor.visible) CursorManager.SetFlag(OwnCursorFlag, true);
            Pointer p = Now();
            Arrange();
            if (!Current().Equals(seen)) Remember("elsewhere", seen);       // changed in the settings window
            bool lookAgain = Time.unscaledTime >= lookAgainAt;
            if (lookAgain) lookAgainAt = Time.unscaledTime + 0.5f;
            parts.Measure(units, lookAgain);
            if (selected != null && !units.Contains(selected)) selected = null;
            if (dropped != null)
            {
                Settle(dropped);
                dropped = null;
                if (changed) Commit();
            }
            bool done = false;
            bool press = p.Left && !was.Left, release = !p.Left && was.Left, rightPress = p.Right && !was.Right;
            was = p;
            bool elsewhere = SettingsWindow.Open;
            if (elsewhere)
            {
                // the mouse is for the window over this one, and what is changed during a visit to it is one step for undo
                if (Time.unscaledTime < rememberedAt + 1.5f) rememberedAt = Time.unscaledTime;
                if (grip == Grip.Part && moving) Settle(gripUnit);
                grip = Grip.None;
                moving = false;
                last = null;
                press = release = rightPress = false;
                p.Wheel = wheelRest = 0f;
            }

            bool onWindow = window.Contains(p.At);
            if (grip == Grip.None) hover = onWindow || elsewhere ? null : Under(p.At);
            if (press && grip == Grip.None) Take(p.At, onWindow);
            if (grip == Grip.Part && !units.Contains(gripUnit)) grip = Grip.None;
            switch (grip)
            {
                case Grip.Part: Drag(p.At); break;
                case Grip.Slider: Slide(sliders[gripIndex], p.At.x); break;
                case Grip.Window: windowAt = gripMove + (p.At - gripAt) / Scale; break;
            }
            if (release)
            {
                if (grip == Grip.Button && buttons[gripIndex].Contains(p.At)) done = Click(gripIndex);
                if (grip == Grip.Part && moving)
                {
                    dropped = gripUnit;
                    Keep(gripUnit, p.At);
                }
                else if (changed) Commit();
                grip = Grip.None;
                moving = false;
            }
            if (rightPress && grip == Grip.None && hover != null)
            {
                selected = hover;
                Reset(hover);
                last = null;        // it has gone back to its place
            }
            Wheel(p, onWindow);
            if (changed && grip == Grip.None && dropped == null && Time.unscaledTime > changedAt + 0.4f) Commit();
            seen = Current();
            return !done;
        }

        /// <summary>
        /// The part the mouse means. The one handled last keeps the mouse until the pointer moves on: let go on top of a
        /// smaller one, or shrunk from under the pointer, it is still the one to be resized or put back.
        /// </summary>
        private HudUnit Under(Vector2 at)
        {
            if (last != null && units.Contains(last) && (at - lastAt).magnitude < 2f * DragThreshold * Scale) return last;
            last = null;
            return UnitAt(at);
        }

        private void Keep(HudUnit u, Vector2 at)
        {
            last = u;
            lastAt = at;
        }

        /// <summary>The frame under the pointer; of several the smallest, so that none is out of reach behind a larger one.</summary>
        private HudUnit UnitAt(Vector2 at)
        {
            HudUnit best = null;
            float area = float.MaxValue;
            foreach (HudUnit u in units)
            {
                Rect r = Frame(u);
                if (!r.Contains(at) || r.width * r.height >= area) continue;
                best = u;
                area = r.width * r.height;
            }
            return best;
        }

        private void Take(Vector2 at, bool onWindow)
        {
            gripAt = at;
            moving = false;
            if (!onWindow)
            {
                selected = hover;
                if (hover == null) return;
                grip = Grip.Part;
                gripUnit = hover;
                gripMove = hover.Move;
                gripRect = hover.Screen;
                gripPlace = parts.Arrangement[hover.Key];
                gripSize = hover.Size;
                return;
            }
            for (int i = 0; i < buttons.Length; i++)
            {
                if (!buttons[i].Contains(at)) continue;
                grip = Grip.Button;
                gripIndex = i;
                return;
            }
            for (int i = 0; i < sliders.Length; i++)
            {
                if (!sliders[i].Hit.Contains(at)) continue;
                grip = Grip.Slider;
                gripIndex = i;
                Remember("slider " + i);
                return;
            }
            grip = Grip.Window;
            gripMove = windowAt;
        }

        // ------------------------------------------------------------------ parts

        private void Drag(Vector2 at)
        {
            Vector2 d = at - gripAt;
            if (!moving)
            {
                if (d.magnitude < DragThreshold * Scale) return;
                moving = true;
                Remember(null);
            }
            Vector2 move = gripMove + new Vector2(d.x, -d.y) / HudParts.PixelsPerUnit;
            // as large as it is now (the wheel may have been turned on the way), where it is going to stand
            Rect r = gripUnit.Screen;
            r.position += new Vector2(move.x - gripUnit.Move.x, gripUnit.Move.y - move.y) * HudParts.PixelsPerUnit;
            Vector2 back = OnScreen(r, gripRect);
            move += new Vector2(back.x, -back.y) / HudParts.PixelsPerUnit;
            if ((move - gripUnit.Rest).magnitude < Magnet)
            {
                // back where it belongs: not moved at all
                Put(gripUnit, new HudPlace(Vector2.zero, gripPlace.Size));
                return;
            }
            // gripSize and not gripPlace.Size: the missile list has the size of the minimap as long as it goes with it, and
            // keeps it when it gets a place of its own
            Put(gripUnit, new HudPlace(Elsewhere(new Vector2(HudArrangement.Snap(move.x), HudArrangement.Snap(move.y))), gripSize));
        }

        /// <summary>
        /// (0, 0) stands for "not moved". The game's own place is a hair beside it when the part would not be there by itself.
        /// </summary>
        private static Vector2 Elsewhere(Vector2 move) { return move == Vector2.zero ? new Vector2(0.1f, 0f) : move; }

        /// <summary>What it takes to bring a frame back onto the screen; it may stick out as far as it did before.</summary>
        private static Vector2 OnScreen(Rect r, Rect before)
        {
            return new Vector2(HudArrangement.Inside(r.xMin, r.xMax, 0f, Screen.width, Mathf.Max(0f, -before.xMin), Mathf.Max(0f, before.xMax - Screen.width)),
                               HudArrangement.Inside(r.yMin, r.yMax, 0f, Screen.height, Mathf.Max(0f, -before.yMin), Mathf.Max(0f, before.yMax - Screen.height)));
        }

        /// <summary>
        /// The part was let go: noted where it really stands, if the edge of the screen has held it back. Not in the frame in
        /// which it has just been dragged on: it still stands where it was before that.
        /// </summary>
        private void Settle(HudUnit u)
        {
            HudPlace p = parts.Arrangement[u.Key];
            if (p.Moved && (u.Move - p.Move).magnitude > HudArrangement.Grid) Put(u, new HudPlace(u.Move, p.Size));
        }

        private void Wheel(Pointer p, bool onWindow)
        {
            wheelRest += p.Wheel;
            int steps = (int)wheelRest;
            wheelRest -= steps;
            if (steps == 0) return;
            if (onWindow)
            {
                if (grip != Grip.None) return;
                foreach (Slider s in sliders)
                {
                    if (!s.Row.Contains(p.At)) continue;
                    Remember("wheel " + s.Label);
                    Set(s, Step(s, steps));
                }
                return;
            }
            HudUnit u = grip == Grip.Part ? gripUnit : hover;
            if (u == null || grip != Grip.None && grip != Grip.Part) return;
            selected = u;
            Keep(u, p.At);
            HudPlace place = parts.Arrangement[u.Key];
            float size = HudArrangement.StepSize(u.Size, steps);
            if (size == u.Size) return;
            if (!moving) Remember("size " + u.Key);
            Vector2 move = place.Move;
            if (place.Moved)
            {
                // about its middle, and back onto the screen
                float k = size / u.Size;
                move = u.Move;
                Rect now = u.Screen;
                if (moving || u == dropped)
                {
                    // dragged on in this very frame, and not drawn there yet
                    move = place.Move;
                    now.position += new Vector2(move.x - u.Move.x, u.Move.y - move.y) * HudParts.PixelsPerUnit;
                }
                if (u.Panel) move += u.Middle * (u.Grown * (1f - k));
                Rect r = new Rect(now.center - now.size * (0.5f * k), now.size * k);
                Vector2 back = OnScreen(r, now);
                move = Elsewhere(move + new Vector2(back.x, -back.y) / HudParts.PixelsPerUnit);
            }
            // the missile list beside a resized minimap: its size is 1 now because the player said so
            else if (size == 1f && u.RestSize != 1f) move = Elsewhere(u.Rest);
            Put(u, new HudPlace(move, size));
            if (grip == Grip.Part)
            {
                // the drag goes on from here
                gripAt = p.At;
                gripMove = place.Moved ? move : u.Rest;
                gripPlace = new HudPlace(move, size);
                gripSize = size;
            }
        }

        private void Reset(HudUnit u)
        {
            if (parts.Arrangement[u.Key].IsStock) return;
            Remember(null);
            Put(u, HudPlace.Stock);
            Commit();
        }

        private void Put(HudUnit u, HudPlace p)
        {
            parts.Arrangement[u.Key] = p;
            arranged = true;
            Changed();
        }

        /// <summary>Any setting of the mod, also one that is changed elsewhere meanwhile (ConfigurationManager).</summary>
        private void SettingChanged(object sender, SettingChangedEventArgs e) { Changed(); }

        private void Changed()
        {
            changed = true;
            changedAt = Time.unscaledTime;
        }

        // ------------------------------------------------------------------ sliders and buttons

        private void Slide(Slider s, float x)
        {
            float t = Mathf.Clamp01((x - s.Bar.x) / Mathf.Max(1f, s.Bar.width));
            Set(s, Round(s, s.Log ? s.Min * Mathf.Pow(s.Max / s.Min, t) : Mathf.Lerp(s.Min, s.Max, t)));
        }

        private static float Position(Slider s)
        {
            float v = Mathf.Clamp(s.Entry.Value, s.Min, s.Max);
            return s.Log ? Mathf.Log(v / s.Min) / Mathf.Log(s.Max / s.Min) : Mathf.InverseLerp(s.Min, s.Max, v);
        }

        private static float Marks(Slider s, float v) { return s.Log && v > 1.001f ? 0.1f : 0.05f; }

        private static float Round(Slider s, float v)
        {
            float mark = Marks(s, v);
            return Mathf.Clamp((float)Math.Round(Math.Round(v / mark) * mark, 2), s.Min, s.Max);
        }

        private static float Step(Slider s, int steps)
        {
            float v = s.Entry.Value;
            for (int i = 0; i < Mathf.Abs(steps); i++) v = Round(s, v + (steps > 0 ? Marks(s, v + 0.01f) : -Marks(s, v)));
            return v;
        }

        private void Set(Slider s, float v)
        {
            if (Mathf.Abs(s.Entry.Value - v) < 1e-4f) return;
            s.Entry.Value = v;
            Changed();
        }

        /// <summary>True for the button that ends the editing.</summary>
        private bool Click(int button)
        {
            switch (button)
            {
                case ButtonUndo:
                    if (!Enabled(ButtonUndo)) break;
                    State now = Current(), s;
                    do
                    {
                        s = undo[undo.Count - 1];
                        undo.RemoveAt(undo.Count - 1);
                    } while (s.Equals(now));
                    rememberedFor = null;
                    parts.SetArrangement(s.Arrangement);
                    arranged = true;
                    Settings.ThirdPersonHudScale.Value = s.Data;
                    Settings.ThirdPersonPanelScale.Value = s.Panels;
                    Settings.FreeLookSensitivity.Value = s.Look;
                    Changed();
                    break;
                case ButtonResetPart:
                    if (selected != null) Reset(selected);
                    break;
                case ButtonResetAll:
                    Remember(null);
                    parts.SetArrangement("");
                    arranged = true;
                    Settings.ThirdPersonHudScale.Value = 1f;
                    Settings.ThirdPersonPanelScale.Value = 1f;
                    Changed();
                    break;
                case ButtonDone:
                    return true;
            }
            return false;
        }

        private bool Enabled(int button)
        {
            if (button == ButtonUndo)
            {
                State now = Current();
                foreach (State s in undo) if (!s.Equals(now)) return true;
                return false;
            }
            if (button == ButtonResetPart) return selected != null && !parts.Arrangement[selected.Key].IsStock;
            if (button == ButtonResetAll) return parts.Arrangement.Count > 0 || Settings.ThirdPersonHudScale.Value != 1f || Settings.ThirdPersonPanelScale.Value != 1f;
            return true;
        }

        private void Remember(string what) { Remember(what, Current()); }

        /// <summary>
        /// Notes how things stood before a change, for undo. Several steps of the wheel on one thing in a row count as one, and
        /// so does what is typed in the settings window.
        /// </summary>
        private void Remember(string what, State s)
        {
            bool same = what != null && what == rememberedFor && Time.unscaledTime < rememberedAt + 1.5f;
            rememberedFor = what;
            rememberedAt = Time.unscaledTime;
            if (same) return;
            if (undo.Count > 0 && undo[undo.Count - 1].Equals(s)) return;
            if (undo.Count >= UndoSteps) undo.RemoveAt(0);
            undo.Add(s);
        }

        private State Current()
        {
            return new State
            {
                Arrangement = parts.Arrangement.ToString(),
                Data = Settings.ThirdPersonHudScale.Value,
                Panels = Settings.ThirdPersonPanelScale.Value,
                Look = Settings.FreeLookSensitivity.Value
            };
        }

        /// <summary>Puts the changes into the config file.</summary>
        private void Commit()
        {
            if (!changed) return;
            if (arranged)
            {
                string t = parts.Arrangement.ToString();
                parts.ArrangementSaved(t);
                Settings.ThirdPersonHudArrangement.Value = t;
            }
            changed = arranged = false;     // not before the line above, which counts as a change itself
            try
            {
                Settings.File.Save();
                unsaved = false;
            }
            catch (IOException e) { NotSaved(e); }
            catch (UnauthorizedAccessException e) { NotSaved(e); }
        }

        /// <summary>Another program has the file, or it is write-protected: no reason to stop, see SaveAgain.</summary>
        private void NotSaved(Exception e)
        {
            if (!unsaved) MouseAimController.Log.LogWarning("HUD layout: the config file could not be written: " + e.Message);
            unsaved = true;
            saveAgainAt = Time.unscaledTime + 5f;
        }

        /// <summary>
        /// Every frame, whether the editor is open or has been closed since: what could not be written is tried again every
        /// few seconds, and once more at the end.
        /// </summary>
        public void SaveAgain(bool now)
        {
            if (!unsaved || !now && (grip != Grip.None || Time.unscaledTime < saveAgainAt)) return;
            changed = true;
            Commit();
        }

        // ------------------------------------------------------------------ drawing

        /// <summary>Pixels per unit of the window (made for a 1080 high screen; readable on a small one).</summary>
        private static float Scale { get { return Mathf.Max(0.8f, Screen.height / 1080f); } }

        /// <summary>The view was entered without the game's HUD: not even the corner panels are there.</summary>
        private bool NothingThere { get { return units.Count == 0 && !Settings.ThirdPersonGameHud.Value; } }

        private string Note()
        {
            if (unsaved) return Lang.T("还没保存：配置文件写不进去，会自动再试。", "Not saved yet: config file not writable. Retrying.");
            if (!Settings.ThirdPersonGameHud.Value)
                return NothingThere ? Lang.T("游戏 HUD 在本视角里是关闭的，没有可以排布的部件。", "The game HUD is off in this view: nothing to arrange.")
                                    : Lang.T("游戏 HUD 在本视角里是关闭的，只能排布角落面板。", "The game HUD is off in this view: corner panels only.");
            if (!parts.DataShown) return Lang.T("飞行数据要等座舱开机后才显示，现在只能排布角落面板。", "Before the cockpit start-up: corner panels only.");
            return null;
        }

        /// <summary>Where everything in the window is, in pixels.</summary>
        private void Arrange()
        {
            float s = Scale, w = WindowWidth, h = 370f + (Note() != null ? 24f : 0f);
            float across = Screen.width / s, down = Screen.height / s;
            Vector2 screen = new Vector2(Screen.width, Screen.height);
            if (windowScreen != screen) windowAt = new Vector2(across - w - 28f, down * 0.215f);     // under the weapon panel
            windowScreen = screen;
            windowAt.x = Mathf.Clamp(windowAt.x, 0f, Mathf.Max(0f, across - w));
            windowAt.y = Mathf.Clamp(windowAt.y, 0f, Mathf.Max(0f, down - h));
            window = Pixels(0f, 0f, w, h);
            for (int i = 0; i < sliders.Length; i++)
            {
                float y = 166f + i * 46f;
                sliders[i].Row = Pixels(Pad, y, w - 2f * Pad, 42f);
                sliders[i].Bar = Pixels(Pad + 6f, y + 27f, w - 2f * Pad - 12f, 6f);
                sliders[i].Hit = Pixels(Pad - 4f, y + 18f, w - 2f * Pad + 8f, 24f);
            }
            float bw = (w - 2f * Pad - 3f * 8f) / 4f;
            for (int i = 0; i < buttons.Length; i++) buttons[i] = Pixels(Pad + i * (bw + 8f), h - 46f, bw, 32f);
        }

        private Rect Pixels(float x, float y, float w, float h)
        {
            float s = Scale;
            return new Rect((windowAt.x + x) * s, (windowAt.y + y) * s, w * s, h * s);
        }

        /// <summary>The frame around a unit: a little air, and never too small to be hit.</summary>
        private static Rect Frame(HudUnit u)
        {
            Rect r = u.Screen;
            float air = 3f * Scale, x = Mathf.Max(air, 11f * Scale - r.width * 0.5f), y = Mathf.Max(air, 9f * Scale - r.height * 0.5f);
            return Rect.MinMaxRect(r.xMin - x, r.yMin - y, r.xMax + x, r.yMax + y);
        }

        /// <summary>From OnGUI, for the repaint event only.</summary>
        public void Draw()
        {
            if (!Open) return;
            if (white == null)
            {
                white = new Texture2D(1, 1, TextureFormat.ARGB32, false);
                white.hideFlags = HideFlags.HideAndDontSave;
                white.SetPixel(0, 0, Color.white);
                white.Apply();
            }
            if (text == null)
            {
                text = new GUIStyle(GUI.skin.label);
                text.wordWrap = false;
                text.padding = new RectOffset(0, 0, 0, 0);
                text.clipping = TextClipping.Overflow;
            }
            parts.Measure(units, false);        // where the parts are drawn in this very frame
            foreach (HudUnit u in units) if (u != Held && u != hover) DrawFrame(u);
            HudUnit front = Held ?? hover;
            if (front != null && units.Contains(front)) DrawFrame(front);
            DrawWindow();
        }

        private HudUnit Held { get { return grip == Grip.Part ? gripUnit : null; } }

        private void DrawFrame(HudUnit u)
        {
            float s = Scale;
            Rect r = Frame(u);
            HudPlace p = parts.Arrangement[u.Key];
            bool front = u == Held || Held == null && u == hover;
            Color c = u == Held ? Color.white : p.IsStock ? new Color(0.5f, 0.85f, 1f, 0.75f) : new Color(1f, 0.8f, 0.3f, 0.85f);
            if (!u.Seen) c.a *= 0.6f;
            if (front) c.a = 1f;
            if (front) Fill(r, new Color(c.r, c.g, c.b, 0.12f));
            float line = Mathf.Max(1f, Mathf.Round((front ? 2f : 1f) * s));
            Box(new Rect(r.x - line, r.y - line, r.width + 2f * line, r.height + 2f * line), line, new Color(0f, 0f, 0f, 0.45f * c.a));
            Box(r, line, c);
            if (front)
            {
                string name = u.Name + (p.IsStock ? "" : "   " + Where(u, p));
                float h = 20f * s, y = r.y - h - line * 2f;
                if (y < 0f) y = r.yMax + line * 2f;
                Vector2 size = Measure(name, 14f, true);
                float x = Mathf.Clamp(r.x, 0f, Mathf.Max(0f, Screen.width - size.x - 12f * s));
                Fill(new Rect(x, y, size.x + 12f * s, h), new Color(0.04f, 0.06f, 0.08f, 0.8f));
                Text(new Rect(x + 6f * s, y, size.x + 2f, h), name, 14f, true, TextAnchor.MiddleLeft, Color.white);
            }
            else if (!u.Seen)
            {
                Vector2 size = Measure(u.Name, 12f, false);
                Rect plate = new Rect(r.center.x - size.x * 0.5f - 4f * s, r.center.y - 9f * s, size.x + 8f * s, 18f * s);
                plate.x = Mathf.Clamp(plate.x, 0f, Mathf.Max(0f, Screen.width - plate.width));
                plate.y = Mathf.Clamp(plate.y, 0f, Mathf.Max(0f, Screen.height - plate.height));
                Fill(plate, new Color(0.04f, 0.06f, 0.08f, 0.4f));
                Text(plate, u.Name, 12f, false, TextAnchor.MiddleCenter, new Color(1f, 1f, 1f, 0.75f));
            }
        }

        /// <summary>"right 120, up 40, 125%"</summary>
        private static string Where(HudUnit u, HudPlace p)
        {
            string t = "";
            if (p.Moved)
            {
                float x = Mathf.Round(p.Move.x), y = Mathf.Round(p.Move.y);
                if (x != 0f) t = (x > 0f ? Lang.T("右 ", "right ") : Lang.T("左 ", "left ")) + Mathf.Abs(x).ToString("0", CultureInfo.InvariantCulture);
                if (y != 0f) t += (t.Length > 0 ? Lang.T("，", ", ") : "") + (y > 0f ? Lang.T("上 ", "up ") : Lang.T("下 ", "down ")) + Mathf.Abs(y).ToString("0", CultureInfo.InvariantCulture);
            }
            if (p.Size != 1f || t.Length == 0) t += (t.Length > 0 ? Lang.T("，", ", ") : "") + Percent(p.Size);
            return t;
        }

        private static string Percent(float v) { return Mathf.RoundToInt(v * 100f).ToString(CultureInfo.InvariantCulture) + "%"; }

        private void DrawWindow()
        {
            Color faint = new Color(0.72f, 0.78f, 0.82f, 1f);
            Fill(window, new Color(0.05f, 0.07f, 0.09f, 0.9f));
            Fill(Pixels(0f, 0f, WindowWidth, 36f), new Color(0.13f, 0.18f, 0.22f, 0.95f));
            Box(window, Mathf.Max(1f, Mathf.Round(Scale)), new Color(0.5f, 0.85f, 1f, 0.45f));
            Text(Pixels(Pad, 0f, 200f, 36f), Lang.T("HUD 排布", "HUD layout"), 17f, true, TextAnchor.MiddleLeft, Color.white);
            Text(Pixels(WindowWidth - Pad - 160f, 0f, 160f, 36f), Settings.HudEditorKey.Value + Lang.T(" 或 Esc 退出", " or Esc to close"), 13f, false, TextAnchor.MiddleRight, faint);
            Text(Pixels(Pad, 44f, WindowWidth, 20f), Lang.T("拖动方框 = 移动　　滚轮 = 大小　　右键 = 还原", "drag = move     wheel = size     right click = reset"), 13f, false, TextAnchor.MiddleLeft, faint);
            Text(Pixels(Pad, 64f, WindowWidth, 20f), (Flown ? Lang.T("飞机保持航向飞行，", "Heading held, ") : Lang.T("飞机由你控制，", "You fly, ")) +
                 Lang.T("开火键不起作用。改动自动保存。", "trigger locked. Changes are saved."), 13f, false, TextAnchor.MiddleLeft, faint);
            Fill(Pixels(Pad, 92f, WindowWidth - 2f * Pad, 1f), new Color(1f, 1f, 1f, 0.15f));

            HudUnit u = selected ?? hover;
            if (u != null)
            {
                HudPlace p = parts.Arrangement[u.Key];
                Text(Pixels(Pad, 98f, WindowWidth, 24f), u.Name, 15f, true, TextAnchor.MiddleLeft, Color.white);
                Text(Pixels(Pad, 122f, WindowWidth, 22f), p.IsStock ? Lang.T("没有改动", "not changed") : Where(u, p), 14f, false, TextAnchor.MiddleLeft, faint);
            }
            else Text(Pixels(Pad, 98f, WindowWidth, 46f), NothingThere ? Lang.T("先打开设置 ThirdPersonGameHud", "Switch on the setting ThirdPersonGameHud first") : Lang.T("把鼠标移到一个方框上", "Point at one of the frames"), 14f, false, TextAnchor.MiddleLeft, faint);
            Fill(Pixels(Pad, 154f, WindowWidth - 2f * Pad, 1f), new Color(1f, 1f, 1f, 0.15f));

            for (int i = 0; i < sliders.Length; i++) DrawSlider(sliders[i], grip == Grip.Slider && gripIndex == i);
            string note = Note();
            if (note != null) Text(Pixels(Pad, 306f, WindowWidth, 22f), note, 12.5f, false, TextAnchor.MiddleLeft, new Color(1f, 0.8f, 0.3f, 1f));
            for (int i = 0; i < buttons.Length; i++)
            {
                bool on = Enabled(i), over = on && buttons[i].Contains(was.At) && (grip == Grip.None || grip == Grip.Button && gripIndex == i);
                Color back = i == ButtonDone ? new Color(0.16f, 0.45f, 0.6f, 1f) : new Color(0.2f, 0.26f, 0.31f, 1f);
                if (over) back = Color.Lerp(back, Color.white, grip == Grip.Button ? 0.05f : 0.18f);
                if (!on) back.a = 0.4f;
                Fill(buttons[i], back);
                Text(buttons[i], buttonText[i], 14f, false, TextAnchor.MiddleCenter, on ? Color.white : new Color(1f, 1f, 1f, 0.35f));
            }
        }

        private void DrawSlider(Slider s, bool held)
        {
            float k = Scale, at = s.Bar.x + s.Bar.width * Position(s);
            bool over = held || grip == Grip.None && s.Row.Contains(was.At);
            Rect line = new Rect(s.Row.x, s.Row.y, s.Row.width, 22f * k);
            Text(line, s.Label, 14f, false, TextAnchor.MiddleLeft, Color.white);
            Text(line, Percent(s.Entry.Value), 14f, true, TextAnchor.MiddleRight, Color.white);
            Fill(s.Bar, new Color(1f, 1f, 1f, 0.18f));
            Fill(new Rect(s.Bar.x, s.Bar.y, at - s.Bar.x, s.Bar.height), new Color(0.35f, 0.7f, 0.9f, 1f));
            float one = s.Log ? Mathf.Log(1f / s.Min) / Mathf.Log(s.Max / s.Min) : Mathf.InverseLerp(s.Min, s.Max, 1f);
            Fill(new Rect(s.Bar.x + s.Bar.width * one - k, s.Bar.y - 3f * k, 2f * k, s.Bar.height + 6f * k), new Color(1f, 1f, 1f, 0.35f));
            Fill(new Rect(at - 5f * k, s.Bar.y - 6f * k, 10f * k, s.Bar.height + 12f * k), over ? Color.white : new Color(0.8f, 0.88f, 0.93f, 1f));
        }

        private void Fill(Rect r, Color c)
        {
            GUI.color = c;
            GUI.DrawTexture(r, white);
            GUI.color = Color.white;
        }

        /// <summary>The four edges of a rectangle, inside it.</summary>
        private void Box(Rect r, float line, Color c)
        {
            GUI.color = c;
            GUI.DrawTexture(new Rect(r.x, r.y, r.width, line), white);
            GUI.DrawTexture(new Rect(r.x, r.yMax - line, r.width, line), white);
            GUI.DrawTexture(new Rect(r.x, r.y + line, line, r.height - 2f * line), white);
            GUI.DrawTexture(new Rect(r.xMax - line, r.y + line, line, r.height - 2f * line), white);
            GUI.color = Color.white;
        }

        private Vector2 Measure(string t, float size, bool bold)
        {
            text.fontSize = Mathf.RoundToInt(size * Scale);
            text.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            return text.CalcSize(new GUIContent(t));
        }

        private void Text(Rect r, string t, float size, bool bold, TextAnchor anchor, Color c)
        {
            text.fontSize = Mathf.RoundToInt(size * Scale);
            text.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            text.alignment = anchor;
            // Unity takes the colour of GUI text (not of GUI textures) as a linear one in a project with linear colours
            float a = c.a;
            if (QualitySettings.activeColorSpace == ColorSpace.Linear) c = c.gamma;
            c.a = a;
            text.normal.textColor = c;
            GUI.Label(r, t, text);
        }
    }

    /// <summary>The window of BepInEx ConfigurationManager, if that plugin is there.</summary>
    internal static class SettingsWindow
    {
        private static bool looked;
        private static BaseUnityPlugin plugin;
        private static PropertyInfo shown;

        public static bool Open
        {
            get
            {
                if (!looked)
                {
                    looked = true;
                    PluginInfo info;
                    if (Chainloader.PluginInfos.TryGetValue("com.bepis.bepinex.configurationmanager", out info) && info.Instance != null)
                    {
                        plugin = info.Instance;
                        shown = plugin.GetType().GetProperty("DisplayingWindow", typeof(bool));
                    }
                }
                return shown != null && plugin != null && (bool)shown.GetValue(plugin, null);
            }
        }
    }
}
