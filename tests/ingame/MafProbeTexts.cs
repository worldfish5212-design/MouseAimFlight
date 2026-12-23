// The texts of the mod in one language (run-ingame.ps1 -Texts, with -Language English or Chinese; without it the language
// of the system): the descriptions of the settings, in the game and in the config file, and every text in the window of the
// HUD layout editor. Is it the right language, does it fit into the window, and do no two texts run into each other?
// At several sizes of the game's window, because font sizes are whole numbers.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace MafProbe
{
    public sealed partial class MafProbePlugin
    {
        [DllImport("kernel32.dll")] private static extern ushort GetUserDefaultUILanguage();

        private bool textCheck;
        private string language = "";

        private sealed class DrawnText { public Rect Room, At; public string T; }
        private static List<DrawnText> drawn;       // what HudEditor.Text draws, as long as somebody wants to know
        private static bool beforeStartUp;

        private static void TextPostfix(object __instance, Rect r, string t, TextAnchor anchor)
        {
            if (drawn == null) return;
            Vector2 size = ((GUIStyle)Get(__instance, "text")).CalcSize(new GUIContent(t));
            float x = anchor == TextAnchor.MiddleLeft ? r.x : anchor == TextAnchor.MiddleRight ? r.xMax - size.x : r.center.x - size.x * 0.5f;
            drawn.Add(new DrawnText { Room = r, At = new Rect(x, r.center.y - size.y * 0.5f, size.x, size.y), T = t });
        }

        private static void DataShownPostfix(ref bool __result) { if (beforeStartUp) __result = false; }

        private static bool HasChinese(string s)
        {
            foreach (char c in s) if (c >= 0x2E80 && c <= 0x9FFF || c >= 0xF900 && c <= 0xFAFF || c >= 0xFF00 && c <= 0xFFEF) return true;
            return false;
        }

        private static bool HasLetters(string s)
        {
            foreach (char c in s) if (c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z') return true;
            return false;
        }

        private static void Put(object o, string field, object value) { AccessTools.Field(o.GetType(), field).SetValue(o, value); }

        /// <summary>The descriptions of all settings, in the game (F1) and in the file.</summary>
        private void CheckDescriptions(bool english)
        {
            ConfigFile file = Cfg("Language").ConfigFile;
            string wrong = "";
            int n = 0, lines = 0;
            foreach (KeyValuePair<ConfigDefinition, ConfigEntryBase> e in file)
            {
                string d = e.Value.Description != null ? e.Value.Description.Description : "";
                n++;
                bool right = e.Key.Key == "Language" ? HasChinese(d) && HasLetters(d) : d.Length > 5 && HasChinese(d) != english;
                if (!right) wrong += " " + e.Key.Key;
            }
            Check(n > 90 && wrong.Length == 0, n + " settings, described in " + (english ? "English" : "Chinese") + (wrong.Length > 0 ? ", but not:" + wrong : ""));
            HashSet<string> known = new HashSet<string>();
            foreach (KeyValuePair<ConfigDefinition, ConfigEntryBase> e in file) known.Add(e.Key.Section + "/" + e.Key.Key);
            int old = 0;    // settings of older versions stay in the file, without a description
            wrong = "";
            string about = "", section = "";
            string[] text = File.ReadAllLines(file.ConfigFilePath);
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i].StartsWith("## ") && text[i].IndexOf(" was created by plugin ") < 0 && !text[i].StartsWith("## Plugin GUID:")) about += text[i].Substring(3);
                if (text[i].StartsWith("[")) section = text[i].Trim().Trim('[', ']');
                if (text[i].StartsWith("#") || text[i].IndexOf(" = ") < 0 && !text[i].EndsWith(" =")) continue;
                string name = text[i].Substring(0, text[i].IndexOf(" ="));
                if (!known.Contains(section + "/" + name) && about.Length == 0) { old++; continue; }
                lines++;
                if (name != "Language" && (about.Length < 5 || HasChinese(about) == english)) wrong += " " + name;
                about = "";
            }
            Check(lines == n && wrong.Length == 0, "the config file describes " + lines + " settings in the same language" + (old > 0 ? " (and keeps " + old + " of an older version)" : "") + (wrong.Length > 0 ? ", but not:" + wrong : ""));
        }

        private string fullest = "";
        private float fullestAt;

        /// <summary>The texts of the window in one frame, with a remark above the buttons or without. Adds what is wrong with them to the list.</summary>
        private IEnumerator ReadTexts(string what, bool english, List<string> wrong, bool frames, bool remark)
        {
            drawn = new List<DrawnText>();
            yield return new WaitForEndOfFrame();
            List<DrawnText> all = drawn;
            drawn = null;
            string note = (string)AccessTools.Method(Editor.GetType(), "Note").Invoke(Editor, null);
            if (remark != !string.IsNullOrEmpty(note)) wrong.Add(what + ": the remark is \"" + note + "\"");
            if (remark && !all.Exists(d => d.T == note)) wrong.Add(what + ": the remark \"" + note + "\" is not shown");
            Rect window = (Rect)Get(Editor, "window");
            float s = Mathf.Max(0.8f, Screen.height / 1080f);
            int first = all.FindIndex(d => d.T.StartsWith("HUD "));
            if (first < 0 || all.Count - first < 12)
            {
                wrong.Add(what + ": only " + (first < 0 ? 0 : all.Count - first) + " texts in the window");
                yield break;
            }
            for (int i = 0; i < all.Count; i++)
            {
                DrawnText d = all[i];
                if (HasChinese(d.T) ? english : !english && HasLetters(d.T)) wrong.Add(what + ": \"" + d.T + "\" is in the wrong language");
                if (i < first)
                {
                    if (frames && (d.At.xMin < d.Room.xMin - 1f || d.At.xMax > d.Room.xMax + 1f)) wrong.Add(what + ": \"" + d.T + "\" sticks out of its plate");
                    continue;
                }
                bool button = d.Room.width < window.width * 0.3f;
                Rect room = button ? new Rect(d.Room.x + 2f * s, d.Room.y, d.Room.width - 4f * s, d.Room.height) : new Rect(window.x + 8f * s, window.y, window.width - 16f * s, window.height);
                float part = button ? d.At.width / d.Room.width : (d.At.xMax - window.x) / window.width;
                if (!button && d.At.x < window.center.x && part > fullestAt)
                {
                    fullestAt = part;
                    fullest = "\"" + d.T + "\" ends at " + (part * 100f).ToString("0") + "% of the window at " + Screen.height;
                }
                if (d.At.xMin < room.xMin || d.At.xMax > room.xMax || d.At.yMin < room.yMin || d.At.yMax > room.yMax)
                    wrong.Add(what + ": \"" + d.T + "\" does not fit, " + d.At + " in " + room);
                for (int k = first; k < i; k++)
                {
                    Rect o = all[k].At;
                    if (d.At.xMin < o.xMax + 3f * s && o.xMin < d.At.xMax + 3f * s && d.At.yMin + 2f < o.yMax && o.yMin + 2f < d.At.yMax) wrong.Add(what + ": \"" + d.T + "\" runs into \"" + all[k].T + "\"");
                }
            }
        }

        private IEnumerator TextsScenario(CameraStateManager cam)
        {
            int shown = GetUserDefaultUILanguage();     // what Windows is shown in; Application.systemLanguage is only the regional format
            bool chineseSystem = (shown & 0x3ff) == 0x04;
            bool english = language == "English" || language != "Chinese" && !chineseSystem;
            Msg("Windows is shown in language 0x" + shown.ToString("x4") + ", its regional format is " + Application.systemLanguage + ", the setting is " + Cfg("Language").BoxedValue + ", asked for: " + (language.Length > 0 ? language : "nothing"));
            Check(Cfg("Language").BoxedValue.ToString() == (language.Length > 0 ? language : "Auto"), "the setting is what the test has put into the file");
            CheckDescriptions(english);
            LayoutStart();
            Harmony h = new Harmony("mafprobe.texts");
            h.Patch(AccessTools.Method(Editor.GetType(), "Text"), null, new HarmonyMethod(typeof(MafProbePlugin), "TextPostfix"));
            h.Patch(AccessTools.PropertyGetter(Parts.GetType(), "DataShown"), null, new HarmonyMethod(typeof(MafProbePlugin), "DataShownPostfix"));
            yield return Wait(3f);
            Call("EnterWtView", cam, aircraft);
            yield return Wait(1.5f);
            int before = Screen.height;
            List<int> heights = new List<int>(new int[] { before });
            foreach (int h1 in new int[] { 720, 800, 900, 1080 }) if (h1 != before) heights.Add(h1);
            foreach (int high in heights)
            {
                if (high != Screen.height)
                {
                    Screen.SetResolution(high * 16 / 9, high, FullScreenMode.Windowed);
                    yield return new WaitForSecondsRealtime(1.5f);
                }
                List<string> wrong = new List<string>();
                SetArrangement("");
                yield return OpenEditor();
                if (!EditorOpen)
                {
                    Check(false, "the editor opens at " + Screen.width + "x" + Screen.height);
                    break;
                }
                yield return ReadTexts("nothing chosen", english, wrong, true, false);
                foreach (object u in Units())
                {
                    Put(Editor, "selected", u);
                    yield return ReadTexts(UnitKey(u), english, wrong, true, false);
                }
                yield return Shot("texts_" + high);
                // the longest that can be said about a place: the parts are not really put there
                object arrangement = Get(Parts, "Arrangement");
                Type place = arrangement.GetType().Assembly.GetType("MouseAimFlight.HudPlace");
                PropertyInfo item = arrangement.GetType().GetProperty("Item");
                foreach (object u in Units())
                {
                    string key = UnitKey(u);
                    object was = item.GetValue(arrangement, new object[] { key });
                    Put(Editor, "selected", u);
                    item.SetValue(arrangement, Activator.CreateInstance(place, new Vector2(1888f, -1888f), 1.25f), new object[] { key });
                    yield return ReadTexts(key + " far away", english, wrong, false, false);
                    item.SetValue(arrangement, was, new object[] { key });
                }
                Put(Editor, "selected", null);
                PropertyInfo flown = Editor.GetType().GetProperty("Flown");
                flown.SetValue(Editor, false, null);
                yield return ReadTexts("not flown", english, wrong, false, false);
                flown.SetValue(Editor, true, null);
                object keyWas = Cfg("HudEditorKey").BoxedValue;
                Cfg("HudEditorKey").BoxedValue = new BepInEx.Configuration.KeyboardShortcut(KeyCode.KeypadMultiply);
                yield return ReadTexts("another key", english, wrong, false, false);
                Cfg("HudEditorKey").BoxedValue = keyWas;
                // the remarks above the buttons; the window is made higher for them in the next frame
                Put(Editor, "saveAgainAt", Time.unscaledTime + 1000f);
                Put(Editor, "unsaved", true);
                yield return Frames(2);
                yield return ReadTexts("file not written", english, wrong, false, true);
                if (high == before) yield return Shot("texts_not_saved");
                Put(Editor, "unsaved", false);
                beforeStartUp = true;
                yield return Frames(2);
                yield return ReadTexts("before the start-up", english, wrong, false, true);
                beforeStartUp = false;
                Cfg("ThirdPersonGameHud").BoxedValue = false;
                yield return Frames(3);
                yield return ReadTexts("game HUD off", english, wrong, false, true);
                simKey = KeyCode.F11;
                yield return Frames(4);
                Call("ExitWtView", cam, F("returnState"));
                yield return Wait(0.5f);
                Call("EnterWtView", cam, aircraft);
                yield return Wait(1f);
                yield return OpenEditor();
                Msg("  view entered without the game's HUD: " + Units().Count + " parts");
                yield return ReadTexts("no HUD at all", english, wrong, false, true);
                if (high == before) yield return Shot("texts_no_hud");
                simKey = KeyCode.F11;
                yield return Frames(4);
                Cfg("ThirdPersonGameHud").BoxedValue = true;
                Call("ExitWtView", cam, F("returnState"));
                yield return Wait(0.5f);
                Call("EnterWtView", cam, aircraft);
                yield return Wait(1f);
                Check(wrong.Count == 0, "at " + Screen.width + "x" + Screen.height + " every text is in " + (english ? "English" : "Chinese") + ", fits and stands clear of the others" +
                    (wrong.Count > 0 ? ", but " + wrong.Count + " times not:\n    " + string.Join("\n    ", wrong.GetRange(0, Mathf.Min(12, wrong.Count)).ToArray()) : ""));
            }
            Msg("the longest line: " + fullest);
            Screen.SetResolution(before * 16 / 9, before, FullScreenMode.Windowed);
            yield return new WaitForSecondsRealtime(1f);
            Msg("end of the text checks; mod errors: " + F("errorCount"));
        }
    }
}
