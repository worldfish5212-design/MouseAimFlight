// Checks of plugin\src\HudArrangement.cs: the config text of the HUD layout (written by the editor, copied between
// players, edited by hand) and the small geometry the editor and the HUD share.
using System;
using System.Globalization;
using System.Threading;
using MouseAimFlight;
using UnityEngine;

internal static class HudArrangementTests
{
    public static void Run(Action<bool, string> expect)
    {
        Console.WriteLine();
        Console.WriteLine("HUD arrangement:");
        CultureInfo before = Thread.CurrentThread.CurrentCulture;
        try
        {
            // a decimal comma must neither get into the text nor be expected in it
            Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
            Text(expect);
        }
        finally { Thread.CurrentThread.CurrentCulture = before; }
        Geometry(expect);
    }

    private static void Text(Action<bool, string> expect)
    {
        HudArrangement a = new HudArrangement();
        a["map"] = new HudPlace(new Vector2(0f, 40f), 0.8f);
        a["fuel"] = new HudPlace(new Vector2(-120.5f, 0f), 1f);
        a["gear"] = new HudPlace(Vector2.zero, 1.25f);
        a["speed"] = HudPlace.Stock;
        string t = a.ToString();
        expect(t == "fuel -120.5 0 1; gear 0 0 1.25; map 0 40 0.8", "text of three parts, a stock one left out: \"" + t + "\"");
        HudArrangement b = HudArrangement.Parse(t);
        expect(b.Count == 3 && b.ToString() == t, "read back: the same");
        expect(b["map"].Moved && b["map"].Size == 0.8f && !b["gear"].Moved && !b["gear"].IsStock && b["speed"].IsStock, "moved, only resized, stock");
        b["map"] = HudPlace.Stock;
        expect(b.Count == 2 && b.ToString() == "fuel -120.5 0 1; gear 0 0 1.25", "a part put back leaves the text");

        expect(HudArrangement.Parse("ThirdPersonHudArrangement = " + t).ToString() == t, "the whole line of a config file");
        expect(HudArrangement.Parse("map 0 40 0.8\uFF1Bfuel -100 0 1").ToString() == "fuel -100 0 1; map 0 40 0.8", "a Chinese semicolon");
        expect(HudArrangement.Parse(null).Count == 0 && HudArrangement.Parse("").Count == 0 && HudArrangement.Parse("  ; ;;\r\n").Count == 0, "empty text");
        string[] wrong = { "fuel", "fuel 1", "fuel a b", "fuel 1 2 x", "fuel 1 2 3 4", "fuel NaN 0", "fuel 0 Infinity 1", "fu-el 1 2", "fuel 1,5 2", "aNameThatIsFarTooLongToBeOne 1 2" };
        foreach (string w in wrong)
            expect(HudArrangement.Parse(w).Count == 0 && HudArrangement.Parse(w + "; map 5 5").ToString() == "map 5 5 1", "\"" + w + "\" is left out, what follows counts");
        a = HudArrangement.Parse("Fuel  10\t20 ;map 1e9 -1e9 99\nlater_part 1 2 0.01; fuel 30 40 1.234");
        expect(a.ToString() == "fuel 30 40 1.23; later_part 1 2 0.5; map 4000 -4000 2", "case, blanks, lines, limits, unknown names, the last one counts: \"" + a + "\"");
        a["x"] = new HudPlace(new Vector2(float.NaN, float.PositiveInfinity), float.NaN);
        expect(a["x"].IsStock, "no number at all: stock");
        a["x"] = new HudPlace(new Vector2(0.1f, 0f), 1f);
        expect(a["x"].Moved && HudArrangement.Parse(a.ToString())["x"].Moved, "a hair beside the game's place still counts as moved");
        a["x"] = new HudPlace(new Vector2(0.04f, -0.04f), 1.004f);
        expect(a["x"].IsStock, "less than the text can say: stock");
    }

    private static void Geometry(Action<bool, string> expect)
    {
        expect(HudArrangement.Inside(10f, 50f, 0f, 100f, 0f, 0f) == 0f, "inside: stays");
        expect(HudArrangement.Inside(-30f, 10f, 0f, 100f, 0f, 0f) == 30f && HudArrangement.Inside(90f, 130f, 0f, 100f, 0f, 0f) == -30f, "over an edge: back by as much");
        expect(HudArrangement.Inside(-30f, 10f, 0f, 100f, 20f, 0f) == 10f && HudArrangement.Inside(-15f, 10f, 0f, 100f, 20f, 0f) == 0f, "allowed to stick out by 20");
        expect(HudArrangement.Inside(-50f, 90f, 0f, 100f, 0f, 0f) == 30f, "larger than the room: centred");
        expect(HudArrangement.Snap(12.4f) == 10f && HudArrangement.Snap(-12.6f) == -15f && HudArrangement.Snap(2f) == 0f, "grid of 5");
        float s = 1f;
        for (int i = 0; i < 7; i++) s = HudArrangement.StepSize(s, 1);
        expect(Mathf.Abs(s - 1.35f) < 1e-5f, "seven steps up: 1.35, got " + s.ToString(CultureInfo.InvariantCulture));
        for (int i = 0; i < 7; i++) s = HudArrangement.StepSize(s, -1);
        expect(s == 1f, "and down again: exactly 1");
        expect(HudArrangement.StepSize(1.95f, 3) == 2f && HudArrangement.StepSize(0.55f, -3) == 0.5f, "limits 0.5 and 2");
        expect(Mathf.Abs(HudArrangement.StepSize(1.23f, 1) - 1.3f) < 1e-5f, "a size typed in goes on to the marks");
    }
}
