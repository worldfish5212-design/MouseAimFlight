// HudArrangement.cs - where the player wants the parts of the game's HUD in the third-person view.
//
// The data only: HudEditor.cs changes it, HudParts.cs puts it on the screen, and the config file keeps it as one line
// of text (Settings.ThirdPersonHudArrangement) that can be copied from one player to another:
//
//     fuel -120 40 1.25; map 0 0 0.8
//
// name, units to the right, units up (of the game's HUD canvas, which is 1080 units high on every screen; both from
// where the game has the part) and size. A part that is not named is where and how the game has it.
// Nothing of the game or of Unity's objects in here: the offline tests cover it (tests\HudArrangementTests.cs).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace MouseAimFlight
{
    /// <summary>How one part of the HUD differs from the game's own layout.</summary>
    internal struct HudPlace
    {
        public Vector2 Move;    // right and up from the game's place, canvas units
        public float Size;      // times the size it has otherwise

        public HudPlace(Vector2 move, float size)
        {
            Move = move;
            Size = size;
        }

        public static HudPlace Stock { get { return new HudPlace(Vector2.zero, 1f); } }

        public bool Moved { get { return Move.x != 0f || Move.y != 0f; } }
        public bool IsStock { get { return !Moved && Size == 1f; } }
    }

    internal sealed class HudArrangement
    {
        public const float MinSize = 0.5f, MaxSize = 2f, SizeStep = 0.05f;
        /// <summary>Parts are dropped on a grid this wide (canvas units), so that they can be lined up by hand.</summary>
        public const float Grid = 5f;
        private const float MaxMove = 4000f;    // wider than any screen

        private readonly SortedDictionary<string, HudPlace> places = new SortedDictionary<string, HudPlace>(StringComparer.Ordinal);

        public int Count { get { return places.Count; } }

        public HudPlace this[string part]
        {
            get
            {
                HudPlace p;
                return places.TryGetValue(part, out p) ? p : HudPlace.Stock;
            }
            set
            {
                HudPlace p = Tidy(value);
                if (p.IsStock) places.Remove(part);
                else places[part] = p;
            }
        }

        /// <summary>To the precision the text has, and within limits.</summary>
        private static HudPlace Tidy(HudPlace p)
        {
            return new HudPlace(new Vector2(Coordinate(p.Move.x), Coordinate(p.Move.y)), Number(p.Size) ? Mathf.Clamp(Round(p.Size, 100f), MinSize, MaxSize) : 1f);
        }

        private static float Coordinate(float v)
        {
            return Number(v) ? Mathf.Clamp(Round(v, 10f), -MaxMove, MaxMove) : 0f;
        }

        private static bool Number(float v) { return !float.IsNaN(v) && !float.IsInfinity(v); }

        private static float Round(float v, float parts) { return (float)(Math.Round((double)v * parts) / parts); }

        /// <summary>
        /// Reads the config text. What makes no sense in it is left out, the rest counts. It may be the whole line of a config
        /// file ("ThirdPersonHudArrangement = map 0 40 0.8"), and typed with a Chinese keyboard.
        /// </summary>
        public static HudArrangement Parse(string text)
        {
            HudArrangement a = new HudArrangement();
            if (string.IsNullOrEmpty(text)) return a;
            text = text.Substring(text.IndexOf('=') + 1);
            foreach (string entry in text.Split(';', '\uFF1B', '\n', '\r'))
            {
                string[] w = entry.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                float x, y, size = 1f;
                if (w.Length < 3 || w.Length > 4 || !Name(w[0]) || !Read(w[1], out x) || !Read(w[2], out y)) continue;
                if (w.Length == 4 && !Read(w[3], out size)) continue;
                a[w[0].ToLowerInvariant()] = new HudPlace(new Vector2(x, y), size);
            }
            return a;
        }

        private static bool Read(string s, out float v)
        {
            return float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && Number(v);
        }

        /// <summary>A name this version does not know is kept too: the text may come from a later one.</summary>
        private static bool Name(string s)
        {
            if (s.Length > 24) return false;
            foreach (char c in s)
                if (!(c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '_')) return false;
            return true;
        }

        public override string ToString()
        {
            CultureInfo ci = CultureInfo.InvariantCulture;
            StringBuilder t = new StringBuilder();
            foreach (KeyValuePair<string, HudPlace> e in places)
            {
                if (t.Length > 0) t.Append("; ");
                t.Append(e.Key).Append(' ').Append(e.Value.Move.x.ToString("0.#", ci)).Append(' ').Append(e.Value.Move.y.ToString("0.#", ci))
                 .Append(' ').Append(e.Value.Size.ToString("0.##", ci));
            }
            return t.ToString();
        }

        // ------------------------------------------------------------------ geometry shared by the editor and the HUD

        /// <summary>
        /// How far something that covers from..to (one axis) has to go at least to be inside min..max, where it may
        /// stick out by <paramref name="before"/> and <paramref name="after"/>. What is too big is centred.
        /// </summary>
        public static float Inside(float from, float to, float min, float max, float before, float after)
        {
            float low = min - before - from, high = max + after - to;       // the shifts that are allowed: low..high
            if (low > high) return (low + high) * 0.5f;
            return low > 0f ? low : high < 0f ? high : 0f;
        }

        /// <summary>The nearest place on the grid.</summary>
        public static float Snap(float v)
        {
            return (float)Math.Round(v / Grid) * Grid;
        }

        /// <summary>One wheel step up or down from a size, on the 0.05 marks.</summary>
        public static float StepSize(float size, int steps)
        {
            return Mathf.Clamp((float)(Math.Round(size / SizeStep) + steps) * SizeStep, MinSize, MaxSize);
        }
    }
}
