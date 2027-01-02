// MafProbeSkim - low over the sea with the aim lying still near the horizon (run-ingame.ps1 -Skim): does the aircraft stay at
// the height the ground avoidance keeps (5 m), or is it thrown up and come down again and again like a dolphin?
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace MafProbe
{
    public sealed partial class MafProbePlugin
    {
        private string skim = "";              // speeds in m/s: "150|200|260"
        private float skimThere = -1f;         // s into the flight at which the aircraft was down at the height it should keep

        /// <summary>Height of the wheels above the sea right now (the game measures its radar altitude ten times a second).</summary>
        private float SeaHeight { get { return aircraft.transform.position.y - aircraft.definition.spawnOffset.y - Datum.LocalSeaY; } }

        private sealed class SkimResult
        {
            public float Low = float.MaxValue, High = float.MinValue, LateLow = float.MaxValue, LateHigh = float.MinValue, Sum, Time, Rate, G, Guard, Alpha, From, Speed, Settled = -1f;
            public int Turns;
            public bool Saved;
        }

        /// <summary>
        /// Flies with the aim that is given for each moment and watches the height, until so many seconds after the aircraft has come down
        /// to where it should stay, but no longer than longest: of these the last ones (late) count as the end. Where it is about to touch
        /// the water the aim goes up, so that the next part has an aircraft to fly with: that counts as touched.
        /// </summary>
        private IEnumerator SkimFly(SkimResult r, Func<float, Vector3> aimAt, float after, float longest, float late, float perfect)
        {
            skimThere = -1f;
            float from = Time.time, turn = SeaHeight, way = 0f, lastClimb = aircraft.CockpitRB().linearVelocity.y, lastTime = Time.fixedTime, g = 0f, rescue = -1f;
            r.From = from;
            Time.timeScale = 3f;
            while (aircraft != null && !aircraft.disabled && Time.time < from + (skimThere < 0f ? longest : Mathf.Min(longest, skimThere + after)))
            {
                float t = Time.time - from, h = SeaHeight;
                if (skimThere < 0f && h < perfect + 1.5f)
                {
                    // (over a short stretch of sea the last seconds have begun already: what it did on its way down does not count)
                    skimThere = t;
                    r.LateLow = float.MaxValue;
                    r.LateHigh = float.MinValue;
                    r.Sum = r.Time = r.Rate = r.G = r.Guard = way = 0f;
                    r.Turns = 0;
                }
                Vector3 v = aircraft.CockpitRB().linearVelocity, flat = Vector3.ProjectOnPlane(aircraft.cockpit.xform.forward, Vector3.up).normalized;
                if (rescue < 0f && h < 1f + 0.35f * Mathf.Max(0f, -v.y) && v.y < -0.5f) { rescue = Time.time; r.Saved = true; }
                SetF("AimDir", rescue >= 0f ? Toward(flat, 15f, 0f) : aimAt(t));
                yield return null;
                if (aircraft == null) break;
                h = SeaHeight;
                v = aircraft.CockpitRB().linearVelocity;
                r.Low = Mathf.Min(r.Low, h);
                r.High = Mathf.Max(r.High, h);
                if (rescue >= 0f) { if (Time.time > rescue + 4f) break; continue; }
                if (Time.fixedTime > lastTime + 0.05f)
                {
                    g = Mathf.Lerp(g, (v.y - lastClimb) / (Time.fixedTime - lastTime) / 9.81f, 0.5f);
                    lastClimb = v.y;
                    lastTime = Time.fixedTime;
                }
                if (Mathf.Abs(h - perfect) > 1f) r.Settled = -1f;
                else if (r.Settled < 0f) r.Settled = t;
                object o = F("lastOut");
                // (coming down the last metre and a half takes it its time too, where there is no more sea for a longer flight)
                if (t < Mathf.Max((skimThere < 0f ? longest : Mathf.Min(longest, skimThere + after)) - late, skimThere + 8f)) { turn = h; continue; }
                r.LateLow = Mathf.Min(r.LateLow, h);
                r.LateHigh = Mathf.Max(r.LateHigh, h);
                r.Rate = Mathf.Max(r.Rate, Mathf.Abs(v.y));
                r.G = Mathf.Max(r.G, Mathf.Abs(g));
                r.Sum += h * Time.deltaTime;
                r.Time += Time.deltaTime;
                r.Speed = v.magnitude;
                Vector3 b = aircraft.cockpit.xform.InverseTransformDirection(v);
                r.Alpha = Mathf.Atan2(-b.y, b.z) * Mathf.Rad2Deg;
                if ((float)o.GetType().GetField("GroundUrgency").GetValue(o) > 0f) r.Guard += Time.deltaTime;
                // up and down by more than half a metre
                if (way == 0f) { if (Mathf.Abs(h - turn) > 0.5f) { way = Mathf.Sign(h - turn); turn = h; } }
                else if ((h - turn) * way > 0f) turn = h;
                else if (Mathf.Abs(h - turn) > 0.5f) { way = -way; turn = h; r.Turns++; }
            }
            Time.timeScale = 1f;
            Call("SaveRecording");
            yield return Wait(1.2f);        // the records are named by the second
        }

        private static string One(float v) { return v.ToString("0.0", CultureInfo.InvariantCulture); }

        private string SkimTold(SkimResult r)
        {
            return ", t " + One(r.From) + ", " + r.Speed.ToString("0") + " m/s, angle of attack " + One(r.Alpha) + ": " + (r.Saved ? "ABOUT TO TOUCH THE WATER, saved; " : "") + (r.Time <= 0f ? "in all between " + One(r.Low) + " and " + One(r.High) + " m; " + Health() : "at the end between " + One(r.LateLow) + " and " + One(r.LateHigh) + " m, on average " +
                   One(r.Sum / Mathf.Max(0.01f, r.Time)) + " m, " + r.Turns + " times up and down in " + r.Time.ToString("0") + " s, climbing or sinking at up to " + One(r.Rate) + " m/s with " + One(r.G) + " g; in all between " + One(r.Low) + " and " + One(r.High) +
                   " m; within 1 m of it " + (r.Settled < 0f ? "never for good" : "from " + One(r.Settled) + " s on") + "; the ground avoidance at work " + (100f * r.Guard / Mathf.Max(0.01f, r.Time)).ToString("0") + " % of the time; " + Health());
        }

        /// <summary>
        /// Down from 40 m with the aim on the horizon and left there: the aircraft sinks by its angle of attack, until the ground avoidance
        /// holds it. The same with the aim a hair lower, as a player's is who means the horizon, and with the aim left 3 deg down all the way;
        /// a dip of the aim and back; a dive of 20 deg with the aim back on the horizon in time; a turn with the aim to the side all the way;
        /// and level at 8 m by the player's own aim, where nothing has to be avoided.
        /// </summary>
        private IEnumerator SkimScenario(CameraStateManager cam)
        {
            LayoutStart();
            yield return Wait(0.5f);
            Call("EnterWtView", cam, aircraft);
            holdThrottle = keepSpeed = true;
            SwitchAssist();
            float foot = aircraft.definition.spawnOffset.y, clear = (float)Cfg("GroundClearance").BoxedValue;
            bool first = true;
            foreach (string at in skim.Split('|'))
            {
                speed = float.Parse(at.Split('/')[0], CultureInfo.InvariantCulture);
                string only = at.Contains("/") ? at.Split('/')[1] : "";
                if (only == "beach")
                {
                    IEnumerator onto = BeachFlights();
                    while (onto.MoveNext()) yield return onto.Current;
                    continue;
                }
                float slope = 10f / Mathf.Max(speed, 40f);
                // m: where a pilot breaks off a dive of 20 deg, with the g of a gentle pull and a second to react
                float back = speed * speed * 0.06f / (9.81f * (Mathf.Min(4.5f, 0.6f * aircraft.GetAircraftParameters().aircraftGLimit) - 1f)) + 0.34f * speed + 50f;
                foreach (string part in new string[] { "the aim on the horizon", "the aim 0.15 deg below the horizon", "the aim 0.5 deg below the horizon", "the aim 3 deg below the horizon all the way", "a dip of the aim, 3 deg down for a second", "out of a dive of 20 deg, the aim back on the horizon at " + back.ToString("0") + " m", "round and round, 25 deg to the side", "level at 8 m by the aim" })
                {
                    if (aircraft == null || aircraft.disabled) break;
                    if (!part.Contains(only)) continue;
                    bool dive = part.StartsWith("out of"), round = part.StartsWith("round"), own = part.StartsWith("level"), dip = part.StartsWith("a dip");
                    float below = part.Contains("0.15") ? -0.15f : part.Contains("0.5") ? -0.5f : part.Contains("3 deg below") ? -3f : 0f, open;
                    Refuel();
                    Vector3 course;
                    IEnumerator w;
                    int tries = 0;
                    do
                    {
                        course = SeaCourse(Vector3.ProjectOnPlane(aircraft.cockpit.xform.forward, Vector3.up).normalized, out open);
                        w = Level(foot + (dive ? back + 550f : own ? 9f : 40f), slope, first ? 40f : dive ? 30f : 16f, false, course);
                        while (w.MoveNext()) yield return w.Current;
                        first = false;
                        course = Vector3.ProjectOnPlane(aircraft.cockpit.xform.forward, Vector3.up).normalized;
                        open = OpenSea(course);
                    }
                    while (open < 9000f && ++tries < 3);
                    float longest = Mathf.Min(round ? 45f : own ? 60f : dive ? 120f : 90f, Mathf.Max(0.9f * open / speed, 25f)), lead = float.NaN, side = OpenSea(Quaternion.AngleAxis(120f, Vector3.up) * course) >= OpenSea(Quaternion.AngleAxis(-120f, Vector3.up) * course) ? 25f : -25f;
                    float over = -1f;
                    Func<float, Vector3> aim = t =>
                    {
                        Transform axes = aircraft.cockpit.xform;
                        if (dive)
                        {
                            if (over < 0f && SeaHeight < back) over = t;
                            return Toward(course, over < 0f ? -20f : t > over + 8f && skimThere < 0f && SeaHeight > clear + 5f ? (SeaHeight > 100f ? -4f : -1.5f) : 0f, 0f);
                        }
                        // (with its nose on the horizon a transport sinks by half a metre a second only: it is helped down)
                        if (!round && !own && t > 15f && skimThere < 0f && SeaHeight > clear + 5f) return Toward(course, Mathf.Min(below, -1.5f), 0f);
                        bool now = skimThere >= 0f && t > skimThere + 6f;
                        if (dip) return Toward(course, now && t < skimThere + 7f ? -3f : 0f, 0f);
                        if (round) return Toward(Vector3.ProjectOnPlane(axes.forward, Vector3.up).normalized, 0f, side);
                        if (own)
                        {
                            // as a player holds a height: the aim a little above the flight path, and now and then a little up or down
                            Vector3 v = aircraft.CockpitRB().linearVelocity;
                            float path = Mathf.Asin(Mathf.Clamp(v.y / Mathf.Max(v.magnitude, 1f), -1f, 1f)) * Mathf.Rad2Deg, above = Mathf.Asin(Mathf.Clamp(axes.forward.y, -1f, 1f)) * Mathf.Rad2Deg - path;
                            lead = float.IsNaN(lead) ? above : Mathf.Lerp(lead, above, Time.deltaTime);
                            return Toward(course, lead + Mathf.Clamp((8f - SeaHeight) * 0.15f * 200f / speed, -1f, 1f), 0f);
                        }
                        return Toward(course, below, 0f);
                    };
                    SkimResult r = new SkimResult();
                    w = SkimFly(r, aim, round ? longest : 25f, longest, 15f, own ? 8f : clear);
                    while (w.MoveNext()) yield return w.Current;
                    bool whole = aircraft != null && !aircraft.disabled && Health().Contains("detached=0");
                    float mean = r.Sum / Mathf.Max(0.01f, r.Time);
                    // (in a turn with the aim held to the side the nose goes up by itself and away from the sea: no more than that it does not come down)
                    // (level by the aim, the pilot's own corrections go up and down)
                    // (a C-75 at 125 m/s carries its weight with the nose on the horizon: held at 5 m it floats up to 7 m and comes down again in
                    // its own time, and nothing has to be avoided meanwhile)
                    bool floats = !round && !own && r.Guard < 0.5f * r.Time && r.Turns == 0;
                    bool calm = round || r.LateHigh - r.LateLow < (floats ? 2.5f : 1.5f) && (own || r.Turns <= 3), right = own ? Mathf.Abs(mean - 8f) < 1f : round ? r.LateLow > 2.5f : mean > clear - 1f && mean < clear + (floats ? 2.5f : 1f);
                    Check(whole && !r.Saved && calm && right && r.Low > 1.5f, part + SkimTold(r));
                    if (!whole)
                    {
                        Msg("the aircraft is lost: no more of it");
                        yield break;
                    }
                    SetF("AimDir", Toward(Vector3.ProjectOnPlane(aircraft.cockpit.xform.forward, Vector3.up).normalized, 8f, 0f));
                    yield return Wait(1f);
                }
            }
            Msg("health at the end: " + Health());
            Check(assistOff ? !AssistIsOn : AssistIsOn || !aircraft.GetControlsFilter().HasFlightAssist(), "the flight assist is still " + (assistOff ? "off" : "as it was"));
            Msg("end of the flights low over the sea; mod errors: " + F("errorCount"));
        }
    }
}
