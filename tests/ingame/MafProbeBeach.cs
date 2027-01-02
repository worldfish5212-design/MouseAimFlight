// MafProbeBeach - from the sea onto land that comes up gently, 5 m above it and with the aim lying still on the horizon
// (run-ingame.ps1 -Skim '<v>/beach'): does the aircraft come up along with the ground?
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace MafProbe
{
    public sealed partial class MafProbePlugin
    {
        /// <summary>Where the land begins and the way inland, on the map, and the height of the ground every 5 m from 300 m before it on.</summary>
        private sealed class Beach
        {
            public Vector2 At, Way;
            public float[] Ground;
        }

        private const float GlideFrom = 15000f, GlideTo = 6000f;       // m before the land: here the aircraft leaves 1000 m, and there it is down

        /// <summary>m above the sea at which the aircraft comes in that far before the land.</summary>
        private static float BeachGlide(float before) { return Mathf.Lerp(9f, 1000f, (before - GlideTo) / (GlideFrom - GlideTo)); }

        private static float GroundAt(Vector2 map)
        {
            Vector3 p = Datum.origin.position + new Vector3(map.x, 0f, map.y);
            p.y = Datum.LocalSeaY;
            RaycastHit hit;
            return Physics.Linecast(p + Vector3.up * 5000f, p, out hit, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore) ? hit.point.y - p.y : 0f;
        }

        private Vector2 OnMap
        {
            get
            {
                Vector3 p = aircraft.transform.position - Datum.origin.position;
                return new Vector2(p.x, p.z);
            }
        }

        /// <summary>8 km of open sea, and then 1.5 km of land that never comes up by more than 1.6 deg over 50 m: some of those the map has.</summary>
        private IEnumerator FindBeaches(List<Beach> found)
        {
            System.Random random = new System.Random(7);
            float started = Time.realtimeSinceStartup;
            for (int tries = 0; tries < 12000000 && found.Count < 60 && Time.realtimeSinceStartup < started + 40f; tries++)
            {
                if (tries % 20000 == 0) yield return null;
                Vector2 from = new Vector2((float)random.NextDouble() - 0.5f, (float)random.NextDouble() - 0.5f) * 110000f;
                double angle = random.NextDouble() * 2.0 * Math.PI;
                Vector2 way = new Vector2((float)Math.Sin(angle), (float)Math.Cos(angle)), side = new Vector2(way.y, -way.x);
                float inland = GroundAt(from + way * 900f);
                if (inland < 4f || inland > 25f || GroundAt(from) > 0f) continue;
                bool good = true;
                for (float d = 300f; d < 8000f && good; d += 300f)
                    for (int s = -1; s <= 1 && good; s++) good = GroundAt(from - way * d + side * (200f * s)) <= 0f;
                for (float d = 8000f; d < GlideFrom + 2000f && good; d += 200f)
                    for (int s = -1; s <= 1 && good; s++) good = GroundAt(from - way * d + side * (300f * s)) < 0.6f * BeachGlide(d);
                if (!good) continue;
                float shore = 0f;
                while (shore < 900f && GroundAt(from + way * shore) < 0.2f) shore += 5f;
                Beach b = new Beach { At = from + way * shore, Way = way, Ground = new float[361] };
                for (int s = -1; s <= 1 && good; s++)
                {
                    float[] g = s == 0 ? b.Ground : new float[361];
                    for (int k = 0; k < g.Length && good; k++)
                    {
                        g[k] = GroundAt(b.At + way * (5f * k - 300f) + side * (30f * s));
                        good = k < 1 || g[k] - g[k - 1] < 0.6f && g[k] - g[Mathf.Max(0, k - 10)] < (s == 0 ? 1.4f : 2f);
                    }
                }
                if (good) found.Add(b);
            }
            StringBuilder text = new StringBuilder();
            foreach (Beach b in found)
            {
                text.Append(b.At.x.ToString("0") + ";" + b.At.y.ToString("0") + ";" + (Mathf.Atan2(b.Way.x, b.Way.y) * Mathf.Rad2Deg).ToString("0") + ";0;0;x");
                foreach (float h in b.Ground) text.Append(";" + h.ToString("0.00", CultureInfo.InvariantCulture));
                text.Append("\n");
            }
            File.WriteAllText(Path.Combine(outDir, "beaches.csv"), text.ToString());
            Msg(found.Count + " gentle beaches, found in " + (Time.realtimeSinceStartup - started).ToString("0.0", CultureInfo.InvariantCulture) + " s");
        }

        /// <summary>
        /// To three of the beaches, each from far enough out that the aircraft is down at its 5 m well before the land begins: from 1000 m
        /// down to 9 m by the aim, and from there on with the aim on the horizon.
        /// </summary>
        private IEnumerator BeachFlights()
        {
            if (beaches.Count == 0)
            {
                IEnumerator search = FindBeaches(beaches);
                while (search.MoveNext()) yield return search.Current;
            }
            float foot = aircraft.definition.spawnOffset.y, clear = (float)Cfg("GroundClearance").BoxedValue;
            List<Beach> flown = new List<Beach>();
            for (int n = 0; n < 3; n++)
            {
                if (aircraft == null || aircraft.disabled) yield break;
                // the nearest one that is not next to one of those before
                Beach b = null;
                float near = float.MaxValue;
                foreach (Beach other in beaches)
                {
                    float far = (other.At - other.Way * (GlideFrom + 1000f) - OnMap).magnitude;
                    bool again = false;
                    foreach (Beach f in flown) again |= (f.At - other.At).magnitude < 1500f;
                    if (again || far >= near) continue;
                    near = far;
                    b = other;
                }
                if (b == null) break;
                flown.Add(b);
                Refuel();
                Func<float> along = () => Vector2.Dot(OnMap - b.At, b.Way);
                Func<Vector2, Vector3> to = place =>
                {
                    Vector2 d = (place - OnMap).normalized;
                    return new Vector3(d.x, 0f, d.y);
                };
                // (round to it with the aim 15 deg to the side at most: for an aim behind it a fighter goes over the top, and comes out 1500 m higher)
                Func<Vector2, Vector3> round = place =>
                {
                    Vector3 ahead = Vector3.ProjectOnPlane(aircraft.cockpit.xform.forward, Vector3.up).normalized;
                    return Quaternion.AngleAxis(Mathf.Clamp(Vector3.SignedAngle(ahead, to(place), Vector3.up), -15f, 15f), Vector3.up) * ahead;
                };
                IEnumerator w;
                float until = Time.time + 500f;
                while (aircraft != null && !aircraft.disabled && Time.time < until && (b.At - b.Way * (GlideFrom + 1000f) - OnMap).magnitude > 1500f)
                {
                    w = Level(1000f, 0.02f, 1f, false, round(b.At - b.Way * (GlideFrom + 1000f)));
                    while (w.MoveNext()) yield return w.Current;
                }
                until = Time.time + 200f;
                while (aircraft != null && !aircraft.disabled && Time.time < until && along() < -4000f)
                {
                    w = Level(foot + BeachGlide(-along()), 0.15f, 0.5f, false, round(b.At + b.Way * (along() + 1500f)));
                    while (w.MoveNext()) yield return w.Current;
                }
                // down by itself to where the ground avoidance holds it, and on, all with the aim on the horizon
                bool there = false, saved = false;
                float low = float.MaxValue, high = float.MinValue, sea = 0f, most = 0f, least = 9f, sum = 0f, time = 0f, began = Time.time, lastClimb = aircraft.CockpitRB().linearVelocity.y, lastTime = Time.fixedTime, g = 1f, v0 = 0f, off = 0f;
                until = Time.time + 120f;
                while (aircraft != null && !aircraft.disabled && Time.time < until && along() < 1450f)
                {
                    float x = along(), h = SeaHeight - GroundAt(OnMap);
                    Vector3 v = aircraft.CockpitRB().linearVelocity;
                    Time.timeScale = x < -800f ? 3f : 1f;
                    if (x < -100f) there |= SeaHeight < clear + 1.5f;
                    if (x > -200f && Mathf.Min(h, SeaHeight + 0.5f * v.y - GroundAt(OnMap + new Vector2(v.x, v.z) * 0.5f)) < 0.3f) saved = true;
                    SetF("AimDir", Toward(to(b.At + b.Way * (x + 3000f)), saved ? 12f : 0f, 0f));
                    yield return null;
                    if (aircraft == null) break;
                    if (x < -100f)
                    {
                        sea = SeaHeight;
                        v0 = v.magnitude;
                        off = Mathf.Abs(Vector2.Dot(OnMap - b.At, new Vector2(b.Way.y, -b.Way.x)));
                        continue;
                    }
                    if (Time.fixedTime > lastTime + 0.05f)
                    {
                        g = Mathf.Lerp(g, 1f + (v.y - lastClimb) / (Time.fixedTime - lastTime) / 9.81f, 0.5f);
                        if (x > 0f) { most = Mathf.Max(most, g); least = Mathf.Min(least, g); }
                        lastClimb = v.y;
                        lastTime = Time.fixedTime;
                    }
                    if (saved) continue;
                    low = Mathf.Min(low, h);
                    high = Mathf.Max(high, h);
                    sum += h * Time.deltaTime;
                    time += Time.deltaTime;
                }
                Time.timeScale = 1f;
                Call("SaveRecording");
                bool whole = aircraft != null && !aircraft.disabled && Health().Contains("detached=0");
                float top = 0f, steep = 0f;
                for (int k = 60; k < 350; k++) { top = Mathf.Max(top, b.Ground[k]); steep = Mathf.Max(steep, Mathf.Atan((b.Ground[k] - b.Ground[k - 20]) / 100f) * Mathf.Rad2Deg); }
                Check(whole && there && !saved && low > 0.5f && high < 20f, "onto the beach at " + b.At.x.ToString("0") + ", " + b.At.y.ToString("0") + " (up to " + One(top) + " m high, by " + One(steep) + " deg at most), t " + One(began) + ", " + v0.ToString("0") + " m/s, " +
                    One(sea) + " m above the sea before it, " + off.ToString("0") + " m beside the line: " + (there ? "" : "NOT DOWN IN TIME, ") + (saved ? "ABOUT TO TOUCH THE GROUND at " + along().ToString("0") + " m, saved; " : "") + "between " + One(low) + " and " + One(high) + " m above the ground, " + One(sum / Mathf.Max(0.01f, time)) + " m on average, " + One(least) + " to " + One(most) + " g; " + Health());
                if (!whole) yield break;
                float up = Time.time + 6f;
                while (Time.time < up && aircraft != null)
                {
                    SetF("AimDir", Toward(Vector3.ProjectOnPlane(aircraft.cockpit.xform.forward, Vector3.up).normalized, 12f, 0f));
                    yield return null;
                }
            }
            Check(flown.Count > 0, flown.Count + " beaches flown");
        }

        private readonly List<Beach> beaches = new List<Beach>();
    }
}
