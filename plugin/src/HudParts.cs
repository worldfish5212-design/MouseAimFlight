// HudParts.cs - the parts of the game's HUD in the third-person view: how large they are and where they stand.
//
// Two layers on top of the game's own layout:
//   sizes for all   ThirdPersonHudScale (flight data in the middle) and ThirdPersonPanelScale (corner panels)
//   arrangement     what the player moved or resized one by one in the HUD editor (HudArrangement.cs, HudEditor.cs)
// The game places these parts once, when it makes them, and leaves them alone afterwards. So each part the mod touches is
// noted as the game had it, held at its new place and size every frame while the view shows it, and put back when the
// view ends: the cockpit views keep the game's layout.
//
// Not in here: whatever marks a place in the world (gun reticle, bomb sight, target boxes, flight path marker, the hover
// line on the nose). Those stay where the game draws them.
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace MouseAimFlight
{
    /// <summary>A transform of the game's HUD that belongs to a unit.</summary>
    internal sealed class HudPiece
    {
        public RectTransform Part;
        public Vector2 Home;            // where the game has it, from the HUD centre
        public float ParentScale = 1f;  // of what it hangs in, inside the HUD centre or the aircraft's blocks
        public bool InBlocks;           // hangs in the aircraft's blocks, which are scaled as a whole
        public Graphic[] Graphics;      // looked up by the editor
    }

    /// <summary>One thing the player can move and resize: a gauge, a column of numbers, a corner panel.</summary>
    internal sealed class HudUnit
    {
        public readonly string Key;
        public readonly string Name;
        public readonly bool Panel;     // stands in a corner of the screen, its place counts from there
        /// <summary>What the unit grows about: from the HUD centre or, for a panel, from the panel's own corner.</summary>
        public Vector2 Middle;
        public readonly bool OwnMiddle; // the middle is wherever the aircraft has the block
        /// <summary>What it covers where its graphics do not tell: from the middle, or from the panel's own corner.</summary>
        public Rect Covers;
        public readonly List<HudPiece> Pieces = new List<HudPiece>();

        // as it stands now, whatever the reason
        public Vector2 Move;            // from the game's place
        public Vector2 Rest;            // the same where the mod puts it by itself, as long as the player has not moved it
        public float Size = 1f;         // its own, on top of the size for all
        public float RestSize = 1f;     // the same as long as the player has not touched it (the missile list has the map's)
        public float Grown = 1f;        // both together
        public Rect Screen;             // pixels from the top left corner (HudParts.Measure)
        public bool Seen;               // something of it is drawn at the moment

        public HudUnit(string key, string chinese, string english, bool panel, float x, float y, bool ownMiddle)
        {
            Key = key;
            Name = Lang.T(chinese, english);
            Panel = panel;
            Middle = new Vector2(x, y);
            OwnMiddle = ownMiddle;
        }

        public bool Exists
        {
            get
            {
                foreach (HudPiece p in Pieces) if (p.Part != null) return true;
                return false;
            }
        }
    }

    internal sealed class HudParts
    {
        // Flight data. The middles are measured on the blocks of the game's 16 aircraft, which share one layout.
        private readonly HudUnit speed = Data("speed", "速度 / 迎角 / 过载", "Speed, AoA, G", -240f, -20f);
        private readonly HudUnit altitude = Data("altitude", "高度 / 爬升率", "Altitude, climb rate", 240f, 0f);
        private readonly HudUnit fuel = Data("fuel", "油量", "Fuel", -330f, -5f);
        private readonly HudUnit throttle = Data("throttle", "油门", "Throttle", 330f, -5f);
        private readonly HudUnit heading = Data("heading", "航向带", "Heading", 0f, 275f);
        private readonly HudUnit ladder = Data("ladder", "俯仰梯", "Pitch ladder", 0f, 0f);
        private readonly HudUnit warnings = Data("warnings", "失速 / 超速 / 起落架警告", "Stall, overspeed, gear warnings", 0f, 90f);
        private readonly HudUnit gear = Data("gear", "起落架 / 刹车图标", "Gear, brake icons", 245f, -62f);
        private readonly HudUnit rotor = Data("rotor", "旋翼转速", "Rotor RPM", 240f, 80f);
        private readonly HudUnit icons = Data("icons", "自动悬停 / 炮塔图标", "Auto-hover, turret icons", 273f, 130f);
        private readonly HudUnit nozzle = Block("nozzle", "喷口角度", "Nozzle angle");
        private readonly HudUnit wing = Block("wing", "机翼角度", "Wing angle");
        private readonly HudUnit reverse = Block("reverse", "反推", "Reverse thrust");
        private readonly HudUnit time = Block("time", "游戏内时间", "Time of day");
        private readonly HudUnit clock = Block("clock", "任务 / 本地时间", "Mission / local time");
        private readonly HudUnit report = Block("report", "消息栏", "Messages");
        // Corner panels. What they cover is measured from the corner of the panel the game anchors them by; the
        // transparent rim that sticks out of the screen does not count.
        private readonly HudUnit weapons = Corner("weapons", "武器 / 对抗措施", "Weapons, countermeasures", Rect.MinMaxRect(-445f, -205f, -5f, -59f));
        private readonly HudUnit map = Corner("map", "小地图", "Minimap", Rect.MinMaxRect(8f, 38f, 350f, 360f));
        private readonly HudUnit damage = Corner("damage", "机体损伤图", "Damage figure", Rect.MinMaxRect(-270f, 14f, 0f, 284f));       // see MeasureFigure
        // the list itself is 50 wide, but its rows ("Missile [Optical] 12.3nm") are as wide as their text
        private readonly HudUnit threats = Corner("threats", "来袭导弹列表", "Incoming missiles", Rect.MinMaxRect(-25f, 0f, 245f, 75f));

        private readonly HudUnit[] data, panels;

        /// <summary>A part as the game had it.</summary>
        private struct HeldPart
        {
            public RectTransform Part;
            public Vector2 Position;    // from its anchor, canvas units
            public Vector3 Scale;
        }

        private readonly List<HeldPart> heldData = new List<HeldPart>();
        private readonly List<HeldPart> heldPanels = new List<HeldPart>();

        private HudArrangement arrangement = new HudArrangement();
        private string arrangementText = "";

        private Transform centre, collectedCompass, collectedLadder;
        private RectTransform collectedBlocks, collectedLines, threatPanel, figure;
        private bool collected, dataShown;
        private static FieldInfo weaponStateField, weaponPanelField, mapAnchorField;
        private static bool fieldsLooked;

        public HudParts()
        {
            data = new HudUnit[] { speed, altitude, fuel, throttle, heading, ladder, warnings, gear, rotor, icons, nozzle, wing, reverse, time, clock, report };
            panels = new HudUnit[] { weapons, map, damage, threats };
            report.Covers = Rect.MinMaxRect(-165f, -14f, 165f, 14f);
            rotor.Covers = Rect.MinMaxRect(-40f, -20f, 40f, 24f);       // the texts have no size before they are first shown
            warnings.Covers = Rect.MinMaxRect(-45f, -17f, 45f, 17f);
        }

        private static HudUnit Data(string key, string chinese, string english, float x, float y)
        {
            return new HudUnit(key, chinese, english, false, x, y, false);
        }

        private static HudUnit Block(string key, string chinese, string english)
        {
            return new HudUnit(key, chinese, english, false, 0f, 0f, true);
        }

        private static HudUnit Corner(string key, string chinese, string english, Rect covers)
        {
            HudUnit u = new HudUnit(key, chinese, english, true, covers.center.x, covers.center.y, false);
            u.Covers = covers;
            return u;
        }

        // ------------------------------------------------------------------ the arrangement

        /// <summary>The player's arrangement: the config text, or what the editor is making of it.</summary>
        public HudArrangement Arrangement
        {
            get
            {
                string text = Settings.ThirdPersonHudArrangement.Value;
                if (text != arrangementText)
                {
                    arrangementText = text;
                    arrangement = HudArrangement.Parse(text);
                }
                return arrangement;
            }
        }

        /// <summary>The editor has put this text in the config: it is what the arrangement already says.</summary>
        public void ArrangementSaved(string text) { arrangementText = text; }

        public void SetArrangement(string text) { arrangement = HudArrangement.Parse(text); }

        // ------------------------------------------------------------------ holding parts

        private static int Find(List<HeldPart> held, RectTransform part)
        {
            for (int i = 0; i < held.Count; i++) if (held[i].Part == part) return i;
            return -1;
        }

        /// <summary>The part as the game has it, whether the mod holds it elsewhere or not.</summary>
        private static HeldPart Home(List<HeldPart> held, RectTransform part)
        {
            int i = Find(held, part);
            return i >= 0 ? held[i] : new HeldPart { Part = part, Position = part.anchoredPosition, Scale = part.localScale };
        }

        private static void Hold(List<HeldPart> held, RectTransform part, Vector2 position, Vector3 scale)
        {
            bool move = part.anchoredPosition != position, resize = part.localScale != scale;
            if (!move && !resize) return;
            if (Find(held, part) < 0)
            {
                held.RemoveAll(PartGone);       // the game makes new weapon symbols with every weapon change
                held.Add(new HeldPart { Part = part, Position = part.anchoredPosition, Scale = part.localScale });
            }
            if (move) part.anchoredPosition = position;
            if (resize) part.localScale = scale;
        }

        private static bool PartGone(HeldPart p) { return p.Part == null; }

        /// <summary>Holds a part at a multiple of its size and of its distance from its anchor.</summary>
        private static void Resize(List<HeldPart> held, Transform part, float size, Vector2 distance)
        {
            RectTransform rt = part as RectTransform;
            if (rt == null) return;
            HeldPart home = Home(held, rt);
            Hold(held, rt, Vector2.Scale(home.Position, distance), home.Scale * size);
        }

        private static void Restore(List<HeldPart> held)
        {
            if (held.Count == 0) return;
            foreach (HeldPart home in held)
            {
                if (home.Part == null) continue;
                home.Part.anchoredPosition = home.Position;
                home.Part.localScale = home.Scale;
            }
            held.Clear();
        }

        public void RestoreFlightData()
        {
            dataShown = false;
            Restore(heldData);
        }

        public void RestorePanels() { Restore(heldPanels); }

        /// <summary>Half the width of the HUD canvas; its height is 1080 units on every screen.</summary>
        private static float HalfWidth { get { return 540f * Screen.width / Mathf.Max(1, Screen.height); } }

        /// <summary>
        /// A place from the screen centre, on the screen: an arrangement made on a wider one (or typed in) must not take
        /// a part out of sight.
        /// </summary>
        private static Vector2 OnScreen(Vector2 v)
        {
            float x = Mathf.Max(0f, HalfWidth - 10f);
            return new Vector2(Mathf.Clamp(v.x, -x, x), Mathf.Clamp(v.y, -530f, 530f));
        }

        // ------------------------------------------------------------------ flight data

        /// <summary>
        /// The flight data in the middle of the third-person view, every frame it is shown. ThirdPersonHudScale grows and
        /// shrinks the aircraft's blocks, the heading tape and the pitch ladder about the HUD centre. Part by part and not
        /// the HUD centre as a whole: the weapon symbols hang under the centre too. They mark places in the world, and the
        /// game measures the length of their lines and the size of their circles on the screen, which a scaled parent
        /// would falsify.
        /// </summary>
        public void FlightData(Transform center, Component compass, Transform pitchLadder)
        {
            float size = Settings.ThirdPersonHudScale.Value;
            Vector2 both = new Vector2(size, size);
            HUDAppManager apps = SceneSingleton<HUDAppManager>.i;
            RectTransform blocks = apps != null && apps.transform.parent == center ? apps.transform as RectTransform : null;
            AircraftActionsReport ar = SceneSingleton<AircraftActionsReport>.i;
            RectTransform lines = ar != null ? ar.transform as RectTransform : null;
            Collect(center, blocks, compass != null ? compass.transform : null, pitchLadder, lines);
            dataShown = true;
            if (blocks != null) Resize(heldData, blocks, size, both);
            foreach (HudUnit u in data) if (u != report) Place(u, size);
            PlaceReport(lines, size);

            HUDWeaponState ws = WeaponSymbols(SceneSingleton<CombatHUD>.i);
            if (ws == null || ws.transform.parent != center) return;
            // Two of the weapon symbols do have a fixed place among the flight data and would end up on top of it: the
            // line of text under the heading ("OUT OF RANGE"), and the missile range scale between the pitch ladder and
            // the altitude. The scale only moves sideways; the game measures on the screen here as well.
            if (ws is HUDMissileState || ws is HUDBoresightState)
            {
                Resize(heldData, ws.transform.Find("hint"), size, both);
                Resize(heldData, ws.transform.Find("RangeLadder"), 1f, new Vector2(size, 1f));
            }
            // the sling load is a plan view of its own around the centre, no symbol of a place on the screen
            else if (ws is HUDSlingState) Resize(heldData, ws.transform, size, both);
        }

        /// <summary>
        /// A unit of the flight data at the place and size the player gave it. One that was not moved keeps its share of
        /// the distance from the centre when the size for all changes; one that was moved stays where it was put.
        /// </summary>
        private void Place(HudUnit u, float size)
        {
            HudPlace p = Arrangement[u.Key];
            float grown = size * p.Size;
            Vector2 at = p.Moved ? OnScreen(u.Middle + p.Move) : u.Middle * size;
            Note(u, at - u.Middle, u.Middle * (size - 1f), p.Size, grown);
            foreach (HudPiece piece in u.Pieces)
            {
                if (piece.Part == null) continue;
                HeldPart home = Home(heldData, piece.Part);
                // In the aircraft's blocks, which are scaled as a whole: only what is different from the rest.
                float whole = piece.InBlocks ? size : 1f;
                if (p.IsStock && (piece.InBlocks || size == 1f)) Hold(heldData, piece.Part, home.Position, home.Scale);
                else
                {
                    Vector2 to = (at + (piece.Home - u.Middle) * grown) / whole;
                    Hold(heldData, piece.Part, home.Position + (to - piece.Home) / piece.ParentScale, home.Scale * (grown / whole));
                }
            }
        }

        private static void Note(HudUnit u, Vector2 move, Vector2 rest, float size, float grown)
        {
            u.Move = move;
            u.Rest = rest;
            u.Size = size;
            u.Grown = grown;
        }

        /// <summary>
        /// The game's report lines ("... turret under pilot control", engine failures; five at most) stand above the
        /// heading tape, with room for a tape of the game's size. They make way for a larger one, unless the player
        /// has put them or the tape somewhere else.
        /// </summary>
        private void PlaceReport(RectTransform lines, float size)
        {
            if (lines == null) return;
            HudPlace p = Arrangement[report.Key], tape = Arrangement[heading.Key];
            Vector2 rest = new Vector2(0f, tape.Moved ? 0f : ReportLift(lines, (275f + 35f * tape.Size) * size));
            Note(report, p.Moved ? OnScreen(report.Middle + p.Move) - report.Middle : rest, rest, p.Size, p.Size);
            HeldPart home = Home(heldData, lines);
            Hold(heldData, lines, home.Position + report.Move, home.Scale * p.Size);
        }

        /// <summary>
        /// How far the game's report lines move up to stay clear of a heading tape that reaches this high, without
        /// leaving the screen. In units of the 1080 high HUD canvas above its centre: the game's tape reaches up to 310,
        /// the middle of the lines is at 390, the screen ends at 540.
        /// </summary>
        private static float ReportLift(RectTransform lines, float tapeTop)
        {
            float half = Mathf.Max(11f, lines.rect.height * lines.localScale.y * 0.5f);     // one line at least
            return Mathf.Clamp(tapeTop + 6f - (390f - half), 0f, Mathf.Max(0f, 536f - 390f - half));
        }

        /// <summary>
        /// Sorts the parts of the aircraft's blocks into the units, once for every set of blocks the game makes. By type
        /// and by the fields that hold the texts, not by the names of the objects: those differ between aircraft.
        /// </summary>
        private void Collect(Transform center, RectTransform blocks, Transform compass, Transform pitchLadder, RectTransform lines)
        {
            if (collected && centre == center && collectedBlocks == blocks && collectedCompass == compass && collectedLadder == pitchLadder && collectedLines == lines) return;
            Restore(heldData);      // what is measured below is where the game has it
            collected = true;
            centre = center;
            collectedBlocks = blocks;
            collectedCompass = compass;
            collectedLadder = pitchLadder;
            collectedLines = lines;
            foreach (HudUnit u in data) u.Pieces.Clear();
            Add(heading, compass, center, false);
            Add(ladder, pitchLadder, center, false);
            if (lines != null)
            {
                float unit = Mathf.Max(1e-3f, center.lossyScale.x);
                report.Middle = Tidy(new Vector2((lines.position.x - Screen.width * 0.5f) / unit, (lines.position.y - Screen.height * 0.5f) / unit));
                report.Pieces.Add(new HudPiece { Part = lines, Home = report.Middle });
            }
            if (blocks == null) return;
            foreach (HUDApp app in blocks.GetComponentsInChildren<HUDApp>(true))
            {
                Transform t = app.transform;
                if (app is SpeedGauge)
                {
                    Add(speed, Field(app, "airspeedDisplay"), blocks, true);
                    Add(warnings, Field(app, "overspeedDisplay"), blocks, true);
                }
                else if (app is AoADisplay)
                {
                    Add(speed, Field(app, "AoAText"), blocks, true);
                    Add(warnings, Field(app, "stallText"), blocks, true);
                }
                else if (app is MachIndicator || app is GIndicators) Add(speed, t, blocks, true);
                else if (app is Altitude || app is Climbrate) Add(altitude, t, blocks, true);
                // on approach the angle-of-attack lights take the place of the fuel gauge
                else if (app is FuelGauge || app is AoAIndexer) Add(fuel, t, blocks, true);
                // the second lever of the UH-90 and the UFO is drawn inside the throttle's arc
                else if (app is ThrottleGauge || app is CustomAxis1Gauge) Add(throttle, t, blocks, true);
                else if (app is Bearing) Add(heading, t, blocks, true);
                else if (app is GearIndicator)
                {
                    Add(gear, Field(app, "gearIcon"), blocks, true);
                    Add(warnings, Field(app, "lowerGearText"), blocks, true);
                }
                else if (app is RPMGauge)
                {
                    Add(rotor, t, blocks, true);
                    Transform warning = Field(app, "warningObject");
                    if (warning != null && !warning.IsChildOf(t)) Add(warnings, warning, blocks, true);
                }
                else if (app is VRSWarning) Add(rotor, t, blocks, true);
                else if (app is AutopilotIndicator || app is TurretAutoIndicator) Add(icons, t, blocks, true);
                else if (app is NozzleGauge) Add(nozzle, t, blocks, true);
                else if (app is WingAngleGauge) Add(wing, t, blocks, true);
                else if (app is ReverseThrustGauge) Add(reverse, t, blocks, true);
                else if (app is GameTime) Add(time, t, blocks, true);
                else if (app is otherTime) Add(clock, t, blocks, true);
            }
        }

        private static void Add(HudUnit u, Transform part, Transform inside, bool inBlocks)
        {
            RectTransform rt = part as RectTransform;
            if (rt == null || rt == inside || !rt.IsChildOf(inside) || rt.parent == null) return;
            HudPiece p = new HudPiece { Part = rt, InBlocks = inBlocks };
            p.Home = Tidy(inside.InverseTransformPoint(rt.position));
            float parent = rt.parent.lossyScale.x, whole = inside.lossyScale.x;
            if (rt.parent != inside && Mathf.Abs(parent) > 1e-5f && Mathf.Abs(whole) > 1e-5f) p.ParentScale = parent / whole;
            if (u.OwnMiddle && u.Pieces.Count == 0) u.Middle = p.Home;
            u.Pieces.Add(p);
        }

        /// <summary>Without the noise of the way through world space (the game's values are whole or half units).</summary>
        private static Vector2 Tidy(Vector2 v)
        {
            return new Vector2((float)Math.Round(v.x, 2), (float)Math.Round(v.y, 2));
        }

        private static Transform Field(object app, string name)
        {
            FieldInfo f = AccessTools.Field(app.GetType(), name);
            object v = f != null ? f.GetValue(app) : null;
            Component c = v as Component;
            if (c != null) return c.transform;
            GameObject g = v as GameObject;
            return g != null ? g.transform : null;
        }

        // ------------------------------------------------------------------ corner panels

        /// <summary>
        /// The game's corner panels in the third-person view, every frame it is shown: ThirdPersonPanelScale, each about
        /// its own corner of the screen, and the player's arrangement.
        /// </summary>
        public void Panels(FlightHud hud)
        {
            float size = Settings.ThirdPersonPanelScale.Value;
            GameObject wp = WeaponPanel(SceneSingleton<CombatHUD>.i);
            PlacePanel(weapons, wp != null ? wp.transform : null, size);
            // The minimap's panel, with its background and the list of incoming missiles; the big map is not in it.
            DynamicMap dm = SceneSingleton<DynamicMap>.i;
            Transform anchor = dm != null && mapAnchorField != null ? mapAnchorField.GetValue(dm) as Transform : null;
            Transform mp = anchor != null && anchor.parent != null && anchor.parent.parent == hud.HMDCenter ? anchor.parent : null;
            PlacePanel(map, mp, size);
            MeasureFigure(hud.statusAnchor);
            PlacePanel(damage, hud.statusAnchor, size);
            PlaceThreats(mp as RectTransform, size);
        }

        /// <summary>
        /// What the panel of the damage figure covers: the figure in it. Every aircraft brings its own, twice as high as wide
        /// for the helicopters, and the game gives it the same size in pixels on every screen.
        /// </summary>
        private void MeasureFigure(Transform anchor)
        {
            if (anchor == null || figure != null && figure.parent == anchor && figure.GetSiblingIndex() == anchor.childCount - 1) return;
            figure = null;
            for (int i = anchor.childCount - 1; i >= 0 && figure == null; i--)
                if (anchor.GetChild(i).GetComponent<StatusDisplay>() != null) figure = anchor.GetChild(i) as RectTransform;
            if (figure == null) return;
            Rect r = figure.rect;
            Vector2 at = figure.localPosition, scale = figure.localScale;
            damage.Covers = Rect.MinMaxRect(at.x + r.xMin * scale.x, at.y + r.yMin * scale.y, at.x + r.xMax * scale.x, at.y + r.yMax * scale.y);
            damage.Middle = damage.Covers.center;
        }

        private void PlacePanel(HudUnit u, Transform panel, float size)
        {
            RectTransform rt = panel as RectTransform;
            SetPanel(u, rt);
            if (rt == null) return;
            HudPlace p = Arrangement[u.Key];
            float grown = size * p.Size;
            HeldPart home = Home(heldPanels, rt);
            Vector2 rest = home.Position * grown, at = p.Moved ? WholeOnScreen(home.Position + p.Move, Corner(rt), u.Covers, grown) : rest;
            Note(u, at - home.Position, rest - home.Position, p.Size, grown);
            Hold(heldPanels, rt, at, home.Scale * grown);
        }

        private static void SetPanel(HudUnit u, RectTransform rt)
        {
            if (u.Pieces.Count == 1 && u.Pieces[0].Part == rt && rt != null) return;
            u.Pieces.Clear();
            if (rt != null) u.Pieces.Add(new HudPiece { Part = rt });
        }

        /// <summary>The same for a panel, all of it: a place from its corner of the screen, for something that covers this much.</summary>
        private static Vector2 WholeOnScreen(Vector2 at, Vector2 corner, Rect covers, float grown)
        {
            Vector2 v = corner + at;
            float x = HalfWidth;
            return at + new Vector2(HudArrangement.Inside(v.x + covers.xMin * grown, v.x + covers.xMax * grown, -x, x, 0f, 0f),
                                    HudArrangement.Inside(v.y + covers.yMin * grown, v.y + covers.yMax * grown, -540f, 540f, 0f, 0f));
        }

        /// <summary>
        /// The corner a panel is anchored to, from the screen centre. Not always one of the screen: the game's settings
        /// give the width and height of the frame these panels hang in (1920 x 1080 units, also on a wider screen).
        /// </summary>
        private static Vector2 Corner(RectTransform rt)
        {
            RectTransform frame = rt.parent as RectTransform;
            Rect r = frame != null ? frame.rect : new Rect(-HalfWidth, -540f, 2f * HalfWidth, 1080f);
            Vector3 corner = new Vector3(Mathf.Lerp(r.xMin, r.xMax, rt.anchorMin.x), Mathf.Lerp(r.yMin, r.yMax, rt.anchorMin.y));
            if (frame == null) return corner;
            return ((Vector2)frame.TransformPoint(corner) - new Vector2(Screen.width * 0.5f, Screen.height * 0.5f)) / PixelsPerUnit;
        }

        /// <summary>
        /// The list of incoming missiles hangs in the minimap's panel and grows upwards from its top edge. It goes with
        /// the map until the player gives it a place of its own, and it stays on the screen when the map is moved to the
        /// top: nobody should miss a missile because of where the map is.
        /// </summary>
        private void PlaceThreats(RectTransform panel, float size)
        {
            RectTransform list = threats.Pieces.Count > 0 ? threats.Pieces[0].Part : null;
            if (panel == null || threatPanel != panel || list == null)
            {
                ThreatList tl = panel != null ? panel.GetComponentInChildren<ThreatList>(true) : null;
                threatPanel = panel;
                list = tl != null ? tl.transform as RectTransform : null;
                if (list != null && list.parent != panel) list = null;
                SetPanel(threats, list);
            }
            if (list == null) return;
            HudPlace p = Arrangement[threats.Key], m = Arrangement[map.Key];
            HeldPart home = Home(heldPanels, list), panelHome = Home(heldPanels, panel);
            float withMap = size * m.Size, grown = p.IsStock ? withMap : size * p.Size;
            Vector2 foot = (Vector2)list.localPosition - list.anchoredPosition + home.Position;    // in the panel, as the game has it
            Vector2 panelAt = panel.anchoredPosition, corner = Corner(panel);
            Vector2 rest = panelAt + foot * withMap;
            if (m.Moved) rest = WholeOnScreen(rest, corner, threats.Covers, grown);
            Vector2 at = p.Moved ? WholeOnScreen(panelHome.Position + foot + p.Move, corner, threats.Covers, grown) : rest;
            Vector2 stock = panelHome.Position + foot;
            threats.RestSize = m.Size;
            Note(threats, at - stock, rest - stock, p.IsStock ? m.Size : p.Size, grown);
            if (p.IsStock && !m.Moved) Hold(heldPanels, list, home.Position, home.Scale);
            else Hold(heldPanels, list, home.Position + (at - panelAt) / withMap - foot, home.Scale * (grown / withMap));
        }

        /// <summary>The game's private HUD fields read here and by the controller; looked up once (a miss is logged by Harmony).</summary>
        private static void LookUpFields()
        {
            if (fieldsLooked) return;
            fieldsLooked = true;
            weaponStateField = AccessTools.Field(typeof(CombatHUD), "weaponState");
            weaponPanelField = AccessTools.Field(typeof(CombatHUD), "topRightPanel");
            mapAnchorField = AccessTools.Field(typeof(DynamicMap), "hudMapAnchor");
        }

        public static GameObject WeaponPanel(CombatHUD ch)
        {
            LookUpFields();
            return ch != null && weaponPanelField != null ? weaponPanelField.GetValue(ch) as GameObject : null;
        }

        public static HUDWeaponState WeaponSymbols(CombatHUD ch)
        {
            LookUpFields();
            return ch != null && weaponStateField != null ? weaponStateField.GetValue(ch) as HUDWeaponState : null;
        }

        // ------------------------------------------------------------------ for the editor

        /// <summary>The flight data is on the screen (not before the cockpit start-up sequence, nor without a game HUD).</summary>
        public bool DataShown { get { return dataShown; } }

        /// <summary>The units there are at the moment, with the part of the screen each one covers.</summary>
        public void Measure(List<HudUnit> units, bool lookAgain)
        {
            units.Clear();
            if (dataShown)
                foreach (HudUnit u in data)
                    if (u.Exists && ((u != time && u != clock) || PlayerSettings.hudTime > 0)) Measure(units, u, lookAgain);
            foreach (HudUnit u in panels)
                if (u.Exists && u.Pieces[0].Part.gameObject.activeInHierarchy) Measure(units, u, lookAgain);
        }

        private void Measure(List<HudUnit> units, HudUnit u, bool lookAgain)
        {
            bool any = false;
            Vector2 min = Vector2.zero, max = Vector2.zero;
            u.Seen = false;
            foreach (HudPiece piece in u.Pieces)
            {
                if (piece.Part == null) continue;
                if (piece.Graphics == null || lookAgain) piece.Graphics = piece.Part.GetComponentsInChildren<Graphic>(true);
                foreach (Graphic g in piece.Graphics) if (Drawn(g)) u.Seen = true;
            }
            if (u == report)
            {
                // an empty line of text counts as drawn
                AircraftActionsReport ar = SceneSingleton<AircraftActionsReport>.i;
                u.Seen = ar != null && ar.CurrentText != null && ar.CurrentText.Length > 0;
            }
            // what is drawn of it, or all of it while nothing is
            if (!u.Panel && u != report)
                foreach (HudPiece piece in u.Pieces)
                    if (piece.Part != null)
                        foreach (Graphic g in piece.Graphics)
                            if (g != null && (!u.Seen || Drawn(g))) Cover(g.rectTransform, g.rectTransform.rect, ref any, ref min, ref max);
            if (u.Covers.width > 0f)
            {
                // a panel (and the lines of text in it) by its own corner, flight data by its middle
                RectTransform rt = null;
                foreach (HudPiece piece in u.Pieces) if (piece.Part != null) rt = piece.Part;
                if (u.Panel || u == report) CoverFrom(rt.position, Unit(u, rt), u.Covers, ref any, ref min, ref max);
                else if (centre != null)
                {
                    float unit = centre.lossyScale.x;
                    CoverFrom(centre.position + (Vector3)((u.Middle + u.Move) * unit), unit * u.Grown, u.Covers, ref any, ref min, ref max);
                }
            }
            if (!any) return;
            u.Screen = Rect.MinMaxRect(min.x, UnityEngine.Screen.height - max.y, max.x, UnityEngine.Screen.height - min.y);
            units.Add(u);
        }

        /// <summary>Some gauges fade away with a CanvasGroup when they are not needed; their graphics stay enabled.</summary>
        private static bool Drawn(Graphic g)
        {
            return g != null && g.isActiveAndEnabled && g.color.a * g.canvasRenderer.GetInheritedAlpha() > 0.02f;
        }

        /// <summary>Pixels per unit of what a unit covers: its own scale without the one the game gave it.</summary>
        private float Unit(HudUnit u, RectTransform rt)
        {
            float own = Home(u.Panel ? heldPanels : heldData, rt).Scale.x;
            return Mathf.Abs(own) > 1e-5f ? Mathf.Abs(rt.lossyScale.x / own) : Mathf.Abs(rt.lossyScale.x);
        }

        private static void CoverFrom(Vector3 from, float unit, Rect r, ref bool any, ref Vector2 min, ref Vector2 max)
        {
            Cover((Vector2)from + r.min * unit, ref any, ref min, ref max);
            Cover((Vector2)from + r.max * unit, ref any, ref min, ref max);
        }

        private static void Cover(RectTransform t, Rect r, ref bool any, ref Vector2 min, ref Vector2 max)
        {
            Cover(t.TransformPoint(new Vector3(r.xMin, r.yMin)), ref any, ref min, ref max);
            Cover(t.TransformPoint(new Vector3(r.xMin, r.yMax)), ref any, ref min, ref max);
            Cover(t.TransformPoint(new Vector3(r.xMax, r.yMin)), ref any, ref min, ref max);
            Cover(t.TransformPoint(new Vector3(r.xMax, r.yMax)), ref any, ref min, ref max);
        }

        private static void Cover(Vector2 p, ref bool any, ref Vector2 min, ref Vector2 max)
        {
            min = any ? Vector2.Min(min, p) : p;
            max = any ? Vector2.Max(max, p) : p;
            any = true;
        }

        /// <summary>Pixels per unit of the HUD canvas.</summary>
        public static float PixelsPerUnit { get { return UnityEngine.Screen.height / 1080f; } }
    }
}
