// MafProbe - the outline of the aircraft and turns low over the sea (run-ingame.ps1 -Outline and -Low): does the lower wing
// tip keep its distance from the surface?
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using HarmonyLib;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;

namespace MafProbe
{
    public sealed partial class MafProbePlugin
    {
        private bool outlineCheck, lowCheck;

        private sealed class OutlinePoint
        {
            public Transform On;
            public Vector3 At;          // in that transform
            public string Part, Source;
        }

        private static string Inv(float v) { return v.ToString("0.000", CultureInfo.InvariantCulture); }

        private static void AddBox(List<OutlinePoint> to, Transform on, Bounds b, string part, string source)
        {
            for (int i = 0; i < 8; i++)
                to.Add(new OutlinePoint { On = on, Part = part, Source = source, At = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f)) });
        }

        private static void AddMesh(List<OutlinePoint> to, Transform on, Mesh mesh, string part, string source)
        {
            if (mesh == null) return;
            if (!mesh.isReadable) { AddBox(to, on, mesh.bounds, part, source + "-box"); return; }
            foreach (Vector3 v in mesh.vertices) to.Add(new OutlinePoint { On = on, Part = part, Source = source, At = v });
        }

        /// <summary>
        /// The points of an aircraft's colliders (what hits the ground) or of its meshes: the vertices where the game lets them be
        /// read, otherwise the corners of the box around them. By the list of parts: in flight the wings are no longer
        /// children of the aircraft.
        /// </summary>
        private static List<OutlinePoint> Outline(Aircraft ac, bool meshes)
        {
            List<OutlinePoint> to = new List<OutlinePoint>();
            HashSet<Component> seen = new HashSet<Component>();
            foreach (UnitPart p in ac.partLookup)
            {
                if (p == null || p.IsDetached()) continue;
                if (meshes)
                {
                    foreach (MeshFilter f in p.GetComponentsInChildren<MeshFilter>(false))
                        if (seen.Add(f)) AddMesh(to, f.transform, f.sharedMesh, p.name + "/" + f.name, "mesh");
                    foreach (SkinnedMeshRenderer f in p.GetComponentsInChildren<SkinnedMeshRenderer>(false))
                        if (seen.Add(f)) AddMesh(to, f.transform, f.sharedMesh, p.name + "/" + f.name, "skin");
                    continue;
                }
                foreach (Collider c in p.GetComponentsInChildren<Collider>(false))
                {
                    if (c.isTrigger || !c.enabled || !seen.Add(c)) continue;
                    BoxCollider bc = c as BoxCollider;
                    MeshCollider mc = c as MeshCollider;
                    SphereCollider sc = c as SphereCollider;
                    CapsuleCollider cc = c as CapsuleCollider;
                    WheelCollider wc = c as WheelCollider;
                    string part = p.name + "/" + c.name;
                    if (bc != null) AddBox(to, c.transform, new Bounds(bc.center, bc.size), part, "box");
                    else if (mc != null) AddMesh(to, c.transform, mc.sharedMesh, part, "hull");
                    else if (sc != null) AddBox(to, c.transform, new Bounds(sc.center, Vector3.one * (2f * sc.radius)), part, "ball");
                    else if (cc != null) AddBox(to, c.transform, new Bounds(cc.center, new Vector3(cc.direction == 0 ? cc.height : 2f * cc.radius, cc.direction == 1 ? cc.height : 2f * cc.radius, cc.direction == 2 ? cc.height : 2f * cc.radius)), part, "capsule");
                    else if (wc != null) AddBox(to, c.transform, new Bounds(wc.center, Vector3.one * (2f * wc.radius)), part, "wheel");
                }
            }
            return to;
        }

        /// <summary>Every aircraft of the game (and of the mods loaded) in the air: its sizes in the game's catalogue and its real outline, to a file.</summary>
        private IEnumerator OutlineScenario()
        {
            List<AircraftDefinition> all = new List<AircraftDefinition>();
            foreach (AircraftDefinition d in Resources.FindObjectsOfTypeAll<AircraftDefinition>()) if (d != null && d.unitPrefab != null && d.aircraftParameters != null) all.Add(d);
            all.Sort((a, b) => string.CompareOrdinal(a.unitPrefab.name, b.unitPrefab.name));
            Vector3 here = aircraft.transform.position;
            using (StreamWriter csv = new StreamWriter(Path.Combine(outDir, "outline.csv"), false))
            {
                csv.WriteLine("aircraft,part,source,x,y,z");
                int n = 0;
                foreach (AircraftDefinition d in all)
                {
                    n++;
                    Aircraft one = null;
                    GlobalPosition at = GlobalPositionExtensions.ToGlobalPosition(new Vector3(here.x + 600f * n, here.y, here.z - 3000f));
                    at = new GlobalPosition(at.x, 2000f + 150f * n, at.z);
                    bool helo = d.unitPrefab.GetComponent<Aircraft>().GetControlsFilter() is HeloControlsFilter;
                    try { one = NetworkSceneSingleton<Spawner>.i.SpawnAircraft(null, d.unitPrefab, new Loadout(), 0.6f, default(LiveryKey), at, Quaternion.identity, Vector3.forward * (helo ? 20f : 200f), null, aircraft.NetworkHQ, "MAFOUTLINE" + n, 1f, 1f); }
                    catch (Exception e) { Msg("could not spawn " + d.unitPrefab.name + ": " + e.Message); }
                    if (one == null) continue;
                    yield return Wait(2.5f);
                    if (one == null) { Msg(d.unitPrefab.name + " is gone"); continue; }
                    Transform t = one.cockpit != null ? one.cockpit.xform : one.transform;
                    Quaternion back = Quaternion.Inverse(t.rotation);
                    int unread = 0;
                    float side = 0f, sideMesh = 0f;
                    foreach (bool meshes in new bool[] { false, true })
                        foreach (OutlinePoint p in Outline(one, meshes))
                        {
                            Vector3 v = back * (p.On.TransformPoint(p.At) - one.transform.position);
                            if (p.Source.EndsWith("-box")) unread++;
                            if (meshes) sideMesh = Mathf.Max(sideMesh, Mathf.Abs(v.x));
                            else side = Mathf.Max(side, Mathf.Abs(v.x));
                            csv.WriteLine(d.unitPrefab.name + "," + p.Part.Replace(',', ' ') + "," + p.Source + "," + Inv(v.x) + "," + Inv(v.y) + "," + Inv(v.z));
                        }
                    Vector3 cockpit = back * (t.position - one.transform.position);
                    Msg("outline " + d.unitPrefab.name + " (" + d.code + "): catalogue length=" + Inv(d.length) + " width=" + Inv(d.width) + " height=" + Inv(d.height) + " spawnOffset.y=" + Inv(d.spawnOffset.y) +
                        " maxRadius=" + Inv(one.maxRadius) + " | farthest to the side: colliders " + Inv(side) + ", meshes " + Inv(sideMesh) + " | parts=" + one.partLookup.Count + " unreadable points=" + unread +
                        " cockpit at " + cockpit.ToString("0.00") + " helicopter=" + helo + " gear=" + one.gearDeployed + " bank=" + Vector3.SignedAngle(Vector3.up, Vector3.ProjectOnPlane(t.up, t.forward), t.forward).ToString("0"));
                    string moving = "";
                    foreach (Component c in one.GetComponentsInChildren<Component>(true)) if (c is SwingWingController || c is FoldingWing || c is TiltWingController) moving += " " + c.GetType().Name + " on " + c.name;
                    foreach (UnitPart p in one.partLookup)
                        if (p != null) foreach (FoldingWing c in p.GetComponentsInChildren<FoldingWing>(true)) moving += " FoldingWing on " + p.name;
                    if (moving.Length > 0) Msg("   moving wings:" + moving);
                    if (!helo && ModWingTips != null)
                    {
                        // a new one of the mod's, to measure this aircraft with
                        object w = Activator.CreateInstance(ModWingTips.GetType(), true);
                        object[] look = { one, one.transform.position, back }, measure = { one, one.transform.position, back, Vector3.zero };
                        AccessTools.Method(w.GetType(), "Look").Invoke(w, look);
                        bool seen = (bool)AccessTools.Method(w.GetType(), "Measure").Invoke(w, measure);
                        List<OutlinePoint> points, ends;
                        float far, up, ahead;
                        Tips(one, out points, out ends, out far, out up, out ahead);
                        JudgeTips(d.code + (seen ? "" : ", NOT MEASURED"), (Vector3)measure[3], far, up, ahead);
                    }
                    try { one.gameObject.SetActive(false); } catch (Exception) { }
                }
            }
            Msg("outlines written");
        }

        /// <summary>What the mod uses to find the wing tips, null in the releases up to 1.5.3, which know only a span.</summary>
        private object ModWingTips { get { return mcType.GetField("wingTips", BindingFlags.Instance | BindingFlags.NonPublic) != null ? F("wingTips") : null; } }

        /// <summary>The mod's own idea of the wing tips: to the side, up and ahead.</summary>
        private string ModTips()
        {
            object w = ModWingTips;
            if (w == null) return "half span " + ((float)F("halfSpan")).ToString("0.0", CultureInfo.InvariantCulture) + " m";
            Vector3 at = ModTip();
            return "half span " + at.x.ToString("0.0", CultureInfo.InvariantCulture) + " m, up " + at.y.ToString("0.0", CultureInfo.InvariantCulture) + " m, ahead " + at.z.ToString("0.0", CultureInfo.InvariantCulture) + " m";
        }

        private Vector3 ModTip()
        {
            object w = ModWingTips;
            if (w == null) return new Vector3((float)F("halfSpan"), 0f, 0f);
            Func<string, float> get = f => (float)AccessTools.Field(w.GetType(), f).GetValue(w);
            return new Vector3(get("HalfSpan"), get("Up"), get("Ahead"));
        }

        /// <summary>Does the mod have the wing tips where they are?</summary>
        private void JudgeTips(string whose, Vector3 mod, float far, float up, float ahead)
        {
            Vector3 real = new Vector3(far, up, ahead), off = mod - real;
            Check(Mathf.Abs(off.x) < 0.5f && Mathf.Abs(off.y) < 0.5f && Mathf.Abs(off.z) < 0.5f, whose + ": the mod has the wing tips at " + mod.ToString("0.00") + ", they are at " + real.ToString("0.00") + " (m to the side, up and ahead)");
        }

        /// <summary>The bank relative to the horizon, + = right wing down.</summary>
        private float BankNow()
        {
            Transform t = aircraft.cockpit.xform;
            Vector3 right = Vector3.Cross(Vector3.up, t.forward);
            return right.sqrMagnitude < 1e-6f ? 0f : Mathf.Atan2(Vector3.Dot(t.up, right.normalized), Vector3.Dot(t.up, Vector3.up)) * Mathf.Rad2Deg;
        }

        /// <summary>The points of the colliders, those at the wing tips among them, and where the tips are (m to the side, up and ahead).</summary>
        private static void Tips(Aircraft of, out List<OutlinePoint> all, out List<OutlinePoint> tips, out float far, out float up, out float ahead)
        {
            all = Outline(of, false);
            tips = new List<OutlinePoint>();
            far = 0f;
            up = ahead = float.MaxValue;
            Quaternion back = Quaternion.Inverse(of.cockpit.xform.rotation);
            Vector3 origin = of.transform.position;
            foreach (OutlinePoint p in all) far = Mathf.Max(far, Mathf.Abs((back * (p.On.TransformPoint(p.At) - origin)).x));
            foreach (OutlinePoint p in all)
            {
                Vector3 at = back * (p.On.TransformPoint(p.At) - origin);
                if (Mathf.Abs(at.x) <= 0.97f * far - 0.05f) continue;
                tips.Add(p);
                up = Mathf.Min(up, at.y);
                ahead = Mathf.Min(ahead, at.z);
            }
        }

        /// <summary>How far it is open sea that way, up to 12 km, with neither land nor a ship within 300 m on either side.</summary>
        private float OpenSea(Vector3 way)
        {
            Vector3 from = aircraft.transform.position, aside = Vector3.Cross(Vector3.up, way);
            float sea = Datum.LocalSeaY;
            for (float d = 0f; d < 12000f; d += 150f)
                for (int i = -1; i <= 1; i++)
                {
                    Vector3 p = from + way * d + aside * (300f * i);
                    p.y = sea + 3000f;
                    RaycastHit hit;
                    if (Physics.Linecast(p, p + Vector3.down * 2999f, out hit, PhysicsLayers.StaticsMask | PhysicsLayers.ShipsMask)) return d;
                }
            return 12000f;
        }

        /// <summary>A course with 12 km of open sea, as near to this one as there is.</summary>
        private Vector3 SeaCourse(Vector3 now, out float free)
        {
            Vector3 best = now;
            free = -1f;
            for (int i = 0; i < 24 && free < 12000f; i++)
            {
                Vector3 way = Quaternion.AngleAxis(15f * ((i + 1) / 2) * (i % 2 == 0 ? 1f : -1f), Vector3.up) * now;
                float d = OpenSea(way);
                if (d <= free) continue;
                free = d;
                best = way;
            }
            return best;
        }

        /// <summary>What it costs the mod to look for the wing tips (every 5 s) and to follow them (every frame).</summary>
        private string TipsCost()
        {
            object w = ModWingTips;
            if (w == null) return "";
            Quaternion back = Quaternion.Inverse(aircraft.cockpit.xform.rotation);
            MethodInfo look = AccessTools.Method(w.GetType(), "Look"), measure = AccessTools.Method(w.GetType(), "Measure");
            object[] one = { aircraft, aircraft.transform.position, back }, two = { aircraft, aircraft.transform.position, back, Vector3.zero };
            System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 50; i++) look.Invoke(w, one);
            double looking = clock.Elapsed.TotalMilliseconds / 50.0;
            clock.Reset();
            clock.Start();
            for (int i = 0; i < 1000; i++) measure.Invoke(w, two);
            return "; looking for them takes " + looking.ToString("0.00", CultureInfo.InvariantCulture) + " ms, measuring " + (clock.Elapsed.TotalMilliseconds / 1000.0).ToString("0.000", CultureInfo.InvariantCulture) + " ms";
        }

        private float missileLook;
        private string hitBefore = "";
        private readonly HashSet<string> silenced = new HashSet<string>();

        /// <summary>
        /// The mission's enemy ships shoot at the test aircraft, even below 100 m. In the low turns a missile on its way to it goes off
        /// where it is: four aircraft lost their wings that way, and it looked as if they had touched the water. And a turret that has
        /// it for a target is switched off: an FS-12 came within a few kilometres of a ship and was shot to pieces in a calm climb, twice.
        /// </summary>
        private void NoMissiles()
        {
            if (!lowCheck && !rangeCheck && !guardCheck && skim.Length == 0 || aircraft == null || Time.time < missileLook) return;
            missileLook = Time.time + 0.2f;
            foreach (Missile m in UnityEngine.Object.FindObjectsByType<Missile>(FindObjectsSortMode.None))
            {
                if (m == null || m.disabled || !m.targetID.Equals(aircraft.persistentID)) continue;
                Msg("  a missile on its way to the aircraft goes off " + Vector3.Distance(m.transform.position, aircraft.transform.position).ToString("0") + " m from it (t " + Time.time.ToString("0.0", CultureInfo.InvariantCulture) + ", " + aircraft.radarAlt.ToString("0") + " m up)");
                try { m.Detonate(Vector3.up, false, false); }
                catch (Exception e) { Msg("Detonate failed: " + e.Message); }
            }
            foreach (Turret gun in UnityEngine.Object.FindObjectsByType<Turret>(FindObjectsSortMode.None))
            {
                if (gun == null || !gun.enabled || gun.GetTarget() != aircraft) continue;
                Unit by = gun.GetAttachedUnit();
                AccessTools.Field(typeof(Turret), "disabled").SetValue(gun, true);
                string name = by != null && by.definition != null ? by.definition.name : gun.name;
                if (silenced.Add(name)) Msg("  a turret of " + name + " has the aircraft for a target from " + Vector3.Distance(gun.transform.position, aircraft.transform.position).ToString("0") + " m and is switched off, as all of its others will be (t " + Time.time.ToString("0.0", CultureInfo.InvariantCulture) + ")");
            }
            string hit = HitBy();
            if (hit == hitBefore) return;
            hitBefore = hit;
            Msg("  the aircraft is" + hit + " (t " + Time.time.ToString("0.0", CultureInfo.InvariantCulture) + ", " + aircraft.radarAlt.ToString("0") + " m up)");
        }

        private FieldInfo limitField, errorField, holdField;
        private bool limitLooked;

        /// <summary>Is the bank limit at work just now: does it take bank away, or is the aircraft as steep as it lets it be? (Up to 1.5.3 the mod does not say.)</summary>
        private bool BankLimited()
        {
            object o = F("lastOut");
            if (!limitLooked && o != null)
            {
                limitLooked = true;
                limitField = o.GetType().GetField("BankLimit");
                errorField = o.GetType().GetField("RollError");
                holdField = o.GetType().GetField("RollHold");
            }
            if (limitField == null || errorField == null || holdField == null) return false;
            float limit = (float)limitField.GetValue(o), bank = BankNow();
            return limit > 0f && (Mathf.Abs(bank + (float)errorField.GetValue(o) * (float)holdField.GetValue(o)) > limit + 0.5f || Mathf.Abs(bank) > limit - 3f);
        }

        /// <summary>
        /// What a player does low over the ground, over the sea: a turn from level flight, a turn that goes on and on with the aim on the
        /// horizon, an approach with the aim over to the right and to the left all the way down, and turns down to the water with the aim
        /// always a little to the side, lifted only when the water is near. How near do the wing tips come to it, and does the bank
        /// settle where the turn goes on? A flight says nothing if there was room for any bank and the mod never had to limit it: it is
        /// flown again, lower, or with the aim lower.
        /// </summary>
        private IEnumerator LowScenario(CameraStateManager cam)
        {
            LayoutStart();
            yield return Wait(0.5f);
            Call("EnterWtView", cam, aircraft);
            holdThrottle = keepSpeed = true;
            Transform axes = aircraft.cockpit.xform;
            float foot = aircraft.definition.spawnOffset.y, slope = 10f / Mathf.Max(speed, 40f);
            IEnumerator w = Level(altitude, slope, 21f, false);      // up to 1.5.3 the mod takes 20 s to settle on a span
            while (w.MoveNext()) yield return w.Current;
            List<OutlinePoint> all, tips;
            float far, up, ahead;
            Tips(aircraft, out all, out tips, out far, out up, out ahead);
            JudgeTips("in level flight", ModTip(), far, up, ahead);
            float free = Mathf.Sqrt(far * far + up * up) + 1.5f - foot;     // from this height on any bank would do
            float goal = Mathf.Max(0.5f * free, 3f);
            AircraftParameters ap = aircraft.GetAircraftParameters();
            Msg("low turns: the tips are " + Inv(far) + " m to the side, " + Inv(up) + " m up; wheels " + Inv(foot) + " m below the origin; the mod has " + ModTips() + "; any bank from " + free.ToString("0.0", CultureInfo.InvariantCulture) +
                " m; take-off speed " + (ap != null ? ap.takeoffSpeed.ToString("0") : "?") + " m/s");
            List<string> parts = new List<string> { "turn", "round and round, 25 deg to the side", "approach", "down, 10 deg to the side", "down, 25 deg to the side" };
            // With the aim kept below the horizon to the end the ground avoidance and the limit end the descent and hold the turn. The faster it is, the
            // more g the wings carry, the more each degree of bank does, and the sooner it has to begin (see HeldQuick and KeptDown in
            // BankLimitTests: with an earlier limit the models rocked at 8 deg down, and flew into the ground from higher up at 9 and 12).
            // At 8 deg down an FS-20 was as steady in the game with that one: those two keep watch, no more. A heavy aircraft (AB-4) loses a third of its speed.
            if (speed > 230f) parts.AddRange(new string[] { "kept 8 deg down, 10 deg to the side", "kept 8 deg down, 25 deg to the side", "kept 12 deg down, 25 deg to the side", "kept 9 deg down, 120 deg to the side", "kept 9 deg down, 120 deg to the side, slow" });
            // (slow, from high up: held like that an FS-12 that had lost its speed went into a spiral dive by itself, from 2200 m into the sea)
            float fast = speed;
            foreach (string part in parts)
            {
                bool turning = part == "turn", round25 = part.StartsWith("round"), approach = part == "approach", kept = part.StartsWith("kept"), slow = part.EndsWith("slow"), whole = true;
                float lower = part.Contains(" 12 deg down") ? 12f : part.Contains(" 9 deg down") ? 9f : 8f;
                float height = turning ? Mathf.Max(0.8f * free, 3f) : round25 ? free + 10f : approach ? free + 40f : lower == 12f ? free + 200f : slow ? 2200f : lower == 9f ? 900f : free + 60f, side = part.Contains("120") ? 120f : part.Contains("25") ? 25f : 10f, open;
                float early = approach ? 1.5f : 3f;             // s before the wheels would come to the height wanted the aim is lifted
                for (int attempt = 1, attempts = approach ? 6 : slow ? 3 : 4; attempt <= attempts; attempt++)
                {
                    bool low = false;
                    Refuel();
                    Vector3 course = SeaCourse(Vector3.ProjectOnPlane(axes.forward, Vector3.up).normalized, out open);
                    if (slow)
                    {
                        // up there first, then slower
                        w = Level(foot + height, slope, 62f, false, course);
                        while (w.MoveNext()) yield return w.Current;
                        course = SeaCourse(Vector3.ProjectOnPlane(axes.forward, Vector3.up).normalized, out open);
                        speed = 160f;
                    }
                    w = Level(foot + height, slope, slow ? 35f : height > 500f ? 48f : turning || lower > 8f ? 26f : 18f, false, course);
                    while (w.MoveNext()) yield return w.Current;
                    speed = fast;
                    if (approach) try { aircraft.SetGear(true); } catch (Exception e) { Msg("SetGear failed: " + e.Message); }
                    course = Vector3.ProjectOnPlane(axes.forward, Vector3.up).normalized;
                    float round = OpenSea(Quaternion.AngleAxis(120f, Vector3.up) * course) >= OpenSea(Quaternion.AngleAxis(-120f, Vector3.up) * course) ? 120f : -120f;
                    float from = Time.time, start = aircraft.radarAlt, bankMost = 0f, tipLow = float.MaxValue, lowest = float.MaxValue, wheelsLow = float.MaxValue, tipAt = 0f, tipBank = 0f, tipWheels = 0f, slowest = float.MaxValue, there = -1f, end = turning ? 25f : approach || height > 500f || slow ? 60f : 45f;
                    float aoa = 0f, sank = 1f, lead = float.NaN, steepest = 0f, flattest = 180f, highest = 0f, limited = 0f, below = 0f, turned = float.NaN, late = 0f, limitedLate = 0f, guardLate = 0f, flown = 0f, dive = 0f;
                    int swings = 0;         // how often the bank goes back by 5 deg or more, in the last 20 s
                    bool steeper = true;
                    if (round < 0f && !turning) side = -side;
                    string lowPart = "", land = "";
                    Time.timeScale = 3f;
                    while (Time.time < from + end && aircraft != null && !aircraft.disabled)
                    {
                        float t = Time.time - from, wheels = aircraft.radarAlt, sinking = -aircraft.CockpitRB().linearVelocity.y;
                        Vector3 flat = Vector3.ProjectOnPlane(axes.forward, Vector3.up).normalized, aim, body = axes.InverseTransformDirection(aircraft.CockpitRB().linearVelocity);
                        aoa = Mathf.Lerp(aoa, Mathf.Atan2(-body.y, body.z) * Mathf.Rad2Deg, 2f * Time.deltaTime);
                        // how far the nose is above the flight path, whatever the bank
                        float path = -Mathf.Asin(Mathf.Clamp(sinking / Mathf.Max(body.magnitude, 1f), -1f, 1f)) * Mathf.Rad2Deg, above = Mathf.Asin(Mathf.Clamp(axes.forward.y, -1f, 1f)) * Mathf.Rad2Deg - path;
                        lead = float.IsNaN(lead) ? above : Mathf.Lerp(lead, above, 2f * Time.deltaTime);
                        if (!turning && !round25 && !kept && !low && wheels < goal + early * Mathf.Max(sinking, 0f))
                        {
                            low = true;
                            sank = Mathf.Max(sinking, 1f);
                            end = Mathf.Min(end, t + 12f);
                        }
                        if (turning) aim = Toward(course, 3f, round);
                        else if (round25) aim = Toward(flat, -1.5f * (attempt - 1), side);      // (an agile aircraft climbs in it, and needs no limit)
                        // down to the flare on a straight path, then away again, and still over to the one side and to the other
                        else if (approach)
                        {
                            // (a large aircraft is not over on the other side within four seconds, and goes on level meanwhile; a small one that
                            // has to go as far to the side is up on its wing all the time, and never comes down)
                            bool large = far > 12f;
                            float glide = Mathf.Max(goal, start - 0.05f * speed * t), wanted = low ? 3f : -3f + Mathf.Clamp(0.3f * (glide - wheels), -4f, 3f);
                            aim = Toward(course, lead + wanted + Mathf.Clamp(wanted - path, -5f, 3f), ((int)(t / (large ? 8f : 4f)) % 2 == 0 ? 1f : -1f) * (large ? 12f : 6f));
                        }
                        else aim = Toward(flat, low ? aoa + 2f : kept ? -lower : -4f, side);
                        SetF("AimDir", aim);
                        yield return null;
                        float sea = Datum.LocalSeaY, bank = BankNow();
                        if (land.Length == 0 && aircraft != null && Mathf.Abs(aircraft.transform.position.y - foot - sea - aircraft.radarAlt) > 20f)
                            land = "; NOT over open water at t " + Time.time.ToString("0.0", CultureInfo.InvariantCulture);
                        if (turning && there < 0f && Vector3.Angle(axes.forward, aim) < 5f) { there = Time.time - from; end = Mathf.Min(end, there + 2f); }
                        bankMost = Mathf.Max(bankMost, Mathf.Abs(bank));
                        bool limiting = BankLimited();
                        dive = Mathf.Max(dive, -path);
                        if (t > end - 20f)
                        {
                            late += Time.deltaTime;
                            flown += aircraft.CockpitRB().linearVelocity.magnitude * Time.deltaTime;
                            if (limiting) limitedLate += Time.deltaTime;
                            if (Urgency > 0.01f) guardLate += Time.deltaTime;
                            float b = Mathf.Abs(bank);
                            steepest = Mathf.Max(steepest, b);
                            flattest = Mathf.Min(flattest, b);
                            if (float.IsNaN(turned) || (steeper ? b > turned : b < turned)) turned = b;
                            else if (Mathf.Abs(b - turned) > 5f) { swings++; steeper = !steeper; turned = b; }
                        }
                        if (limiting) limited += Time.deltaTime;
                        if (aircraft.radarAlt < free) below += Time.deltaTime;
                        highest = Mathf.Max(highest, aircraft.radarAlt);
                        wheelsLow = Mathf.Min(wheelsLow, aircraft.radarAlt);
                        slowest = Mathf.Min(slowest, aircraft.CockpitRB().linearVelocity.magnitude);
                        foreach (OutlinePoint p in tips)
                        {
                            float at = p.On != null ? p.On.TransformPoint(p.At).y - sea : float.MaxValue;
                            if (at >= tipLow) continue;
                            tipLow = at;
                            tipAt = Time.time;
                            tipBank = bank;
                            tipWheels = aircraft.radarAlt;
                        }
                        foreach (OutlinePoint p in all)
                        {
                            float at = p.On != null ? p.On.TransformPoint(p.At).y - sea : float.MaxValue;
                            if (at >= lowest) continue;
                            lowest = at;
                            lowPart = p.Part;
                        }
                    }
                    Time.timeScale = 1f;
                    Call("SaveRecording");
                    whole = aircraft != null && !aircraft.disabled && Health().Contains("detached=0");
                    bool held = !turning && !approach && !low;      // the same turn to the end
                    string told = part + ", t " + from.ToString("0.0", CultureInfo.InvariantCulture) + ", from " + start.ToString("0.0", CultureInfo.InvariantCulture) + " m: a tip came down to " + tipLow.ToString("0.0", CultureInfo.InvariantCulture) + " m (t " +
                        tipAt.ToString("0.0", CultureInfo.InvariantCulture) + ", bank " + tipBank.ToString("0") + ", wheels at " + tipWheels.ToString("0.0", CultureInfo.InvariantCulture) + " m); bank up to " + bankMost.ToString("0") + " deg, wheels down to " +
                        wheelsLow.ToString("0.0", CultureInfo.InvariantCulture) + " m and up to " + highest.ToString("0") + " m, the lowest of all " + lowest.ToString("0.0", CultureInfo.InvariantCulture) + " m (" + lowPart + ")" + (turning ? ", on the aim after " + there.ToString("0.0", CultureInfo.InvariantCulture) + " s" : "") +
                        (held ? "; in the last 20 s the bank is " + flattest.ToString("0") + " to " + steepest.ToString("0") + " deg and swings back " + swings + " times, at " + (flown / Mathf.Max(late, 0.1f)).ToString("0") + " m/s; down at " + dive.ToString("0") + " deg at most" : "") + "; the limit at work for " + limited.ToString("0.0", CultureInfo.InvariantCulture) + " s" + (held ? ", " + limitedLate.ToString("0.0", CultureInfo.InvariantCulture) + " of them in the last 20, the ground avoidance for " + guardLate.ToString("0.0", CultureInfo.InvariantCulture) + " of these" : "") + ", no room for any bank for " + below.ToString("0.0", CultureInfo.InvariantCulture) + " s" +
                        "; at least " + slowest.ToString("0") + " m/s; open sea " + open.ToString("0") + " m" + land + (aircraft == null ? "; the aircraft is gone" : aircraft.disabled ? "; the aircraft is disabled" : "") + "; " + Health();
                    // (the mod's ground avoidance keeps 5 m, and from there an FS-20 has room for nearly any bank. In a turn that goes on to the end only the
                    // 20 s that are judged count: some aircraft touch the limit on their way into it and climb away. With the aim kept below the horizon
                    // either of the two may hold them.)
                    bool tells = approach ? below >= 0.5f || limited >= 0.5f && wheelsLow < free + 2f : turning ? limited + below >= (far > 12f ? 1f : free > 5f ? 0.5f : 0.1f) : held && !slow ? limitedLate >= 1f || kept && guardLate >= 5f : limited >= 1f || below >= 1f, touched = tipLow <= 0.3f;
                    if (tells || touched || !whole) Check(whole && !touched && !(held && !slow && (steepest - flattest > 35f || swings > 6)), told);
                    else if (attempt < attempts) Msg("not low enough to tell, once more: " + told);
                    else Check(false, "NOT LOW ENOUGH TO TELL: " + told);
                    if (!whole) break;
                    if (approach) try { aircraft.SetGear(false); } catch (Exception e) { Msg("SetGear failed: " + e.Message); }
                    SetF("AimDir", Toward(Vector3.ProjectOnPlane(axes.forward, Vector3.up).normalized, 8f, 0f));
                    yield return Wait(1.2f);        // the records are named by the second
                    if (tells) break;
                    if (turning || round25) height = Mathf.Max(0.8f * height, 2.5f);
                    else if (slow) height *= 0.55f;
                    else early = Mathf.Max(early - 0.8f * (wheelsLow - goal) / sank, 0.2f);
                }
                if (!whole) break;
            }
            Msg("the mod at the end: " + ModTips() + TipsCost());
            Msg("health at the end: " + Health());
            w = BrokenOff(foot, slope);
            while (w.MoveNext()) yield return w.Current;
            if (speed > 230f)
            {
                w = DiveAt(foot, slope);
                while (w.MoveNext()) yield return w.Current;
            }
            w = TipLost();
            while (w.MoveNext()) yield return w.Current;
            Msg("end of the low turns; mod errors: " + F("errorCount"));
        }

        /// <summary>As much fuel as at the start again: an FS-20 flew its tanks dry in these turns.</summary>
        private void Refuel()
        {
            try { AccessTools.Method(typeof(Aircraft), "SetFuelLevel").Invoke(aircraft, new object[] { null }); }
            catch (Exception e) { Msg("SetFuelLevel failed: " + e.Message); }
        }

        /// <summary>
        /// Down at 40 deg, and then at a point on the water 45 deg to the side of that, with the ground avoidance and with it switched off (P). With it
        /// the aircraft has to pull out by itself, without it the nose has to come onto the target, and nothing may hold the aircraft back. (An AB-4
        /// is 10 to 13 deg off it 850 m before it, whatever the mod does.)
        /// </summary>
        private IEnumerator DiveAt(float foot, float slope)
        {
            float[] far = { -1f, -1f }, near = { -1f, -1f }, lowest = { float.MaxValue, float.MaxValue }, fast = new float[2], since = new float[2], bankMost = new float[2], limited = new float[2], guarded = new float[2];
            for (int i = 0; i < 2 && aircraft != null && !aircraft.disabled; i++)
            {
                Transform axes = aircraft.cockpit.xform;
                float open;
                Refuel();
                Vector3 course = SeaCourse(Vector3.ProjectOnPlane(axes.forward, Vector3.up).normalized, out open);
                IEnumerator w = Level(foot + 1500f, slope, 60f, false, course);
                while (w.MoveNext()) yield return w.Current;
                course = Vector3.ProjectOnPlane(axes.forward, Vector3.up).normalized;
                SetF("guardOn", i == 0);
                float began = -1f, from = Time.time;
                bool up = false;
                GlobalPosition target = default(GlobalPosition);
                since[i] = from;
                Time.timeScale = 3f;
                while (aircraft != null && !aircraft.disabled && Time.time < from + 60f)
                {
                    Vector3 v = aircraft.CockpitRB().linearVelocity, here = aircraft.transform.position, aim = Toward(course, -45f, 0f);
                    if (began < 0f && v.y < -0.62f * v.magnitude)
                    {
                        began = Time.time;
                        fast[i] = v.magnitude;
                        Vector3 way = Toward(course, -45f, 45f);
                        target = GlobalPositionExtensions.ToGlobalPosition(here + way * ((Datum.LocalSeaY - here.y) / way.y));
                    }
                    if (began >= 0f && !up)
                    {
                        Vector3 to = GlobalPositionExtensions.ToLocalPosition(target) - here;
                        float off = Vector3.Angle(axes.forward, to);
                        if (far[i] < 0f && to.magnitude < 1100f) far[i] = off;
                        if (to.magnitude < 850f) { near[i] = off; up = true; SetF("guardOn", true); course = Vector3.ProjectOnPlane(axes.forward, Vector3.up).normalized; }
                        aim = to.normalized;
                        bankMost[i] = Mathf.Max(bankMost[i], Mathf.Abs(BankNow()));
                        if (BankLimited()) limited[i] += Time.deltaTime;
                        if (Urgency > 0.01f) guarded[i] += Time.deltaTime;
                    }
                    if (up) aim = Toward(course, 12f, 0f);
                    SetF("AimDir", aim);
                    yield return null;
                    if (aircraft == null) break;
                    lowest[i] = Mathf.Min(lowest[i], aircraft.radarAlt);
                    if (up && aircraft.CockpitRB().linearVelocity.y > 5f) break;
                }
                Time.timeScale = 1f;
                SetF("guardOn", true);
                Call("SaveRecording");
                yield return Wait(1.2f);        // the records are named by the second
            }
            bool whole = aircraft != null && !aircraft.disabled && Health().Contains("detached=0");
            string told = "";
            for (int i = 0; i < 2; i++)
                told += (i == 0 ? "with the ground avoidance" : "; without it") + " (t " + since[i].ToString("0.0", CultureInfo.InvariantCulture) + ") at " + fast[i].ToString("0") + " m/s the nose is " + far[i].ToString("0.0", CultureInfo.InvariantCulture) + " deg off it 1100 m before it and " + near[i].ToString("0.0", CultureInfo.InvariantCulture) +
                        " at 850 m, bank up to " + bankMost[i].ToString("0") + " deg, the ground avoidance at work for " + guarded[i].ToString("0.0", CultureInfo.InvariantCulture) + " s, the bank limit for " + limited[i].ToString("0.0", CultureInfo.InvariantCulture) + " s, the lowest at " + lowest[i].ToString("0") + " m";
            Check(whole && lowest[0] > 3f && guarded[0] > 0f && near[1] >= 0f && near[1] < 15f && guarded[1] + limited[1] == 0f, "a dive at a point on the water 45 deg to the side: " + told + (aircraft == null ? "; the aircraft is gone" : aircraft.disabled ? "; the aircraft is disabled" : "") + "; " + Health());
        }

        /// <summary>
        /// A dive that is broken off: down at 15 deg, and 6 s before the water the aim goes far to the side, nearly behind, and a little above
        /// the horizon. Near the ground the bank is held back, and such an aim lies beside or below the nose then: does the aircraft
        /// pull out all the same?
        /// </summary>
        private IEnumerator BrokenOff(float foot, float slope)
        {
            foreach (float side in new float[] { 140f, -170f })
            {
                if (aircraft == null || aircraft.disabled) yield break;
                Transform axes = aircraft.cockpit.xform;
                float open;
                Refuel();
                Vector3 course = SeaCourse(Vector3.ProjectOnPlane(axes.forward, Vector3.up).normalized, out open);
                IEnumerator w = Level(foot + 3f * speed, slope, 24f, false, course);
                while (w.MoveNext()) yield return w.Current;
                course = Vector3.ProjectOnPlane(axes.forward, Vector3.up).normalized;
                List<OutlinePoint> all, tips;
                float far, up, ahead, from = Time.time, away = -1f, height = 0f, sank = 0f, there = -1f, wheelsLow = float.MaxValue, lowest = float.MaxValue, bankMost = 0f, lead = 3f;
                Tips(aircraft, out all, out tips, out far, out up, out ahead);
                Time.timeScale = 3f;
                while (aircraft != null && !aircraft.disabled && there < 0f && Time.time < (away < 0f ? from + 40f : away + 30f))
                {
                    Vector3 v = aircraft.CockpitRB().linearVelocity;
                    float path = Mathf.Asin(Mathf.Clamp(v.y / Mathf.Max(v.magnitude, 1f), -1f, 1f)) * Mathf.Rad2Deg;
                    lead = Mathf.Lerp(lead, Mathf.Asin(Mathf.Clamp(axes.forward.y, -1f, 1f)) * Mathf.Rad2Deg - path, 2f * Time.deltaTime);
                    if (away < 0f && path < -11f && aircraft.radarAlt < -6f * v.y) { away = Time.time; height = aircraft.radarAlt; sank = -v.y; }
                    SetF("AimDir", away < 0f ? Toward(course, lead - 15f, 0f) : Toward(course, 2f, side));
                    yield return null;
                    if (away < 0f || aircraft == null) continue;
                    if (Vector3.Angle(axes.forward, Toward(course, 2f, side)) < 8f) there = Time.time - away;
                    bankMost = Mathf.Max(bankMost, Mathf.Abs(BankNow()));
                    wheelsLow = Mathf.Min(wheelsLow, aircraft.radarAlt);
                    foreach (OutlinePoint p in all) if (p.On != null) lowest = Mathf.Min(lowest, p.On.TransformPoint(p.At).y - Datum.LocalSeaY);
                }
                Time.timeScale = 1f;
                Call("SaveRecording");
                bool whole = aircraft != null && !aircraft.disabled && Health().Contains("detached=0");
                Check(whole && away > 0f && lowest > 0.3f, "a dive broken off, the aim " + side.ToString("0") + " deg to the side, t " + away.ToString("0.0", CultureInfo.InvariantCulture) + ", from " + height.ToString("0") + " m, sinking at " + sank.ToString("0") + " m/s: the wheels come down to " +
                      wheelsLow.ToString("0") + " m, the lowest of all to " + lowest.ToString("0") + " m; bank up to " + bankMost.ToString("0") + " deg, on the aim after " + there.ToString("0.0", CultureInfo.InvariantCulture) + " s; open sea " + open.ToString("0") + " m" +
                      (aircraft == null ? "; the aircraft is gone" : aircraft.disabled ? "; the aircraft is disabled" : "") + "; " + Health());
                if (!whole) yield break;
                yield return Wait(1.2f);        // the records are named by the second
            }
        }

        /// <summary>A wing tip is torn off in flight, by the game's own means, and the aircraft flies on: where does the mod take the tips to be then?</summary>
        private IEnumerator TipLost()
        {
            object w = ModWingTips;
            if (w == null || aircraft == null || aircraft.disabled) yield break;
            Func<string, float> get = f => (float)AccessTools.Field(w.GetType(), f).GetValue(w);
            IEnumerator l = Level(300f, 0.1f, 15f, false);
            while (l.MoveNext()) yield return l.Current;
            Transform axes = aircraft.cockpit.xform;
            AeroPart tip = null;
            float far = 0f;
            foreach (UnitPart p in aircraft.partLookup)
            {
                AeroPart a = p as AeroPart;
                if (a == null || a.IsDetached()) continue;
                float x = (Quaternion.Inverse(axes.rotation) * (a.transform.position - aircraft.transform.position)).x;
                if (x <= far) continue;
                far = x;
                tip = a;
            }
            if (tip == null) { Msg("no wing to take a tip from"); yield break; }
            Vector3 before = new Vector3(get("HalfSpan"), get("Up"), get("Ahead")), most = Vector3.zero, flat = Vector3.ProjectOnPlane(axes.forward, Vector3.up).normalized;
            string part = tip.name;
            float from = Time.time, noticed = -1f;
            tip.BreakAllJoints();
            // (that is only the joints of its own, others may hold on to it)
            foreach (UnitPart p in aircraft.partLookup)
                if (p is AeroPart && p != tip) ((AeroPart)p).BreakJointsToPart(tip);
            while (Time.time < from + (noticed < 0f ? 20f : Mathf.Max(8f, noticed + 5f)) && aircraft != null && !aircraft.disabled)
            {
                // (as long as little pulls at it, a tip that has come off can stay where it is, and the game does not notice)
                SetF("AimDir", noticed < 0f && Time.time > from + 5f ? Toward(flat, 15f, 60f) : Toward(flat, 6f, 10f));
                yield return null;
                Vector3 off = new Vector3(get("HalfSpan"), get("Up"), get("Ahead")) - before;
                most = Vector3.Max(most, new Vector3(Mathf.Abs(off.x), Mathf.Abs(off.y), Mathf.Abs(off.z)));
                if (noticed < 0f && (tip == null || tip.IsDetached())) noticed = Time.time - from;
            }
            // (on an FS-20 it often holds on all the same: then nothing may change either)
            Check(aircraft != null && !aircraft.disabled && most.x < 2f + 0.15f * before.x && most.y < 3f && most.z < 3f + 0.1f * before.x, "a wing tip comes off (" + part + ", t " + from.ToString("0.0", CultureInfo.InvariantCulture) +
                  (noticed < 0f ? "; the game does not notice, it holds on" : "; the game notices after " + noticed.ToString("0.0", CultureInfo.InvariantCulture) + " s") + "): the mod had the tips at " + before.ToString("0.0") + " and goes no farther from that than " + most.ToString("0.0") + " m in the next " + (Time.time - from).ToString("0") + " s; " + (aircraft == null ? "the aircraft is gone" : (aircraft.disabled ? "the aircraft is disabled; " : "") + ModTips() + "; " + Health()));
        }
    }
}
