// MafProbeSwing - does the nose go on swinging after a hard manoeuvre, or the tail flap? (run-ingame.ps1 -Swing)
//
// From a flight record of 2026-12-23 (FS-20, 620-750 km/h at 7000 m): the HUD editor was opened in a dive of 20 deg, and
// the pull-out of it did not end. For 18 seconds the nose swung up and down at 30 to 80 deg/s, at last with the aim standing still.
// So here: flicks of the aim, the editor opened in a dive, and a long turn, at three speeds around the one given.
// And -Scan: speed by speed, does the tail flutter with small movements that keep themselves going?
// And -Rolls: when the aim jumps back to the nose in a hard turn, does it roll to and fro?
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;

namespace MafProbe
{
    public sealed partial class MafProbePlugin
    {
        private bool swingCheck, rollCheck, roughCheck, heavy, light, fireGuns, assistOff;
        private bool extraMods;                // the aircraft may be another mod's
        private bool fromMenu;                 // ... and the mission has been started again, from the main menu
        private string replay = "";            // a flight record and two of its times: "file|from|to"
        private string scan = "";              // speeds in m/s: "from|to|step"
        private float oneSided;                // kg on the right wing only

        // of the seconds since StartWatch, every frame
        private float watchFrom, watchLast, watchDir, watchTurn, ratePeak, rateSum, elevatorTravel, aoaLow, aoaHigh, elevatorLast, stickTravel, stickLast;
        private int rateTurns, elevatorTurns, rollTurns, watched;
        private float elevatorDir, elevatorTurn, rollDir, rollTurn;
        private int rocks;                     // see Rock
        private float rockSide, rockLast, rockSince, rockLongest;

        private float PitchRateNow { get { return -aircraft.cockpit.xform.InverseTransformDirection(aircraft.CockpitRB().angularVelocity).x * Mathf.Rad2Deg; } }

        private float RollRateNow { get { return -aircraft.cockpit.xform.InverseTransformDirection(aircraft.CockpitRB().angularVelocity).z * Mathf.Rad2Deg; } }

        /// <summary>The mod's own pitch stick. In the aircraft's inputs the fly-by-wire has put the elevator in its place, which is too slow to show a jolt.</summary>
        private float StickNow { get { object o = F("lastOut"); return (float)AccessTools.Field(o.GetType(), "Pitch").GetValue(o); } }

        private void StartWatch()
        {
            watchFrom = Time.time;
            watchLast = PitchRateNow;
            elevatorLast = elevatorTurn = aircraft.GetInputs().pitch;
            stickLast = StickNow;
            watchTurn = watchLast;
            rollTurn = RollRateNow;
            rollDir = 0f;
            watchDir = elevatorDir = ratePeak = rateSum = elevatorTravel = stickTravel = 0f;
            aoaLow = 999f;
            aoaHigh = -999f;
            rateTurns = elevatorTurns = rollTurns = watched = 0;
        }

        private void Watch()
        {
            // a turn-round counts from 4 deg/s, in the roll from 20, and from a tenth of the elevator's way
            float q = PitchRateNow, e = aircraft.GetInputs().pitch, stick = StickNow;
            Vector3 b = aircraft.cockpit.xform.InverseTransformDirection(aircraft.CockpitRB().linearVelocity);
            float aoa = Mathf.Atan2(-b.y, b.z) * Mathf.Rad2Deg;
            aoaLow = Mathf.Min(aoaLow, aoa);
            aoaHigh = Mathf.Max(aoaHigh, aoa);
            ratePeak = Mathf.Max(ratePeak, Mathf.Abs(q));
            rateSum += q * q;
            watched++;
            Count(q, 4f, ref watchTurn, ref watchDir, ref rateTurns);
            Count(e, 0.1f, ref elevatorTurn, ref elevatorDir, ref elevatorTurns);
            Count(RollRateNow, 20f, ref rollTurn, ref rollDir, ref rollTurns);
            Rock();
            elevatorTravel += Mathf.Abs(e - elevatorLast);
            elevatorLast = e;
            stickTravel += Mathf.Abs(stick - stickLast);
            stickLast = stick;
        }

        /// <summary>
        /// Rolling to and fro, every frame: from more than 40 deg/s to the one side to as much to the other in less than 0.9 s,
        /// at least four times in a row. rockLongest: for how many seconds. As in tests/QuickRollTests.cs.
        /// </summary>
        private void Rock()
        {
            float p = RollRateNow;
            if (rockSide != 0f && Time.time - rockLast > 0.9f) rockSide = 0f;
            if (Mathf.Abs(p) < 40f || Mathf.Sign(p) == rockSide) return;
            if (rockSide == 0f)
            {
                rocks = 0;
                rockSince = Time.time;
            }
            else if (++rocks >= 4) rockLongest = Mathf.Max(rockLongest, Time.time - rockSince);
            rockSide = Mathf.Sign(p);
            rockLast = Time.time;
        }

        private static void Count(float now, float band, ref float extreme, ref float dir, ref int turns)
        {
            if (dir != 0f && (now - extreme) * dir > 0f) extreme = now;
            else if (Mathf.Abs(now - extreme) > band)
            {
                if (dir != 0f) turns++;
                dir = Mathf.Sign(now - extreme);
                extreme = now;
            }
        }

        private string Watched()
        {
            float s = Mathf.Max(0.1f, Time.time - watchFrom);
            return "pitch rate up to " + ratePeak.ToString("0") + " deg/s (rms " + Mathf.Sqrt(rateSum / Mathf.Max(1, watched)).ToString("0.0", CultureInfo.InvariantCulture) + ", " + rateTurns + " times back and forth in " + s.ToString("0") +
                   " s, roll rate " + rollTurns + " times), elevator " + (elevatorTravel / s).ToString("0.00", CultureInfo.InvariantCulture) + "/s, " + (elevatorTurns / s).ToString("0.0", CultureInfo.InvariantCulture) + " turn-rounds/s, stick " + (stickTravel / s).ToString("0.00", CultureInfo.InvariantCulture) + "/s, angle of attack " + aoaLow.ToString("0") + " .. " + aoaHigh.ToString("0");
        }

        private int GunRounds()
        {
            int n = 0;
            foreach (WeaponStation s in aircraft.weaponStations) if (s.WeaponInfo != null && s.WeaponInfo.gun && s.TurretCount() == 0) n += s.Ammo;
            return n;
        }

        private static Vector3 Toward(Vector3 flat, float up, float aside)
        {
            return Quaternion.AngleAxis(aside, Vector3.up) * (flat * Mathf.Cos(up * Mathf.Deg2Rad) + Vector3.up * Mathf.Sin(up * Mathf.Deg2Rad));
        }

        /// <summary>Straight on at the speed wanted, back to the altitude wanted, until nothing moves any more.</summary>
        private IEnumerator Settle(float seconds)
        {
            Rigidbody rb = aircraft.CockpitRB();
            Vector3 flat = Vector3.ProjectOnPlane(aircraft.cockpit.xform.forward, Vector3.up).normalized;
            float t0 = Time.time, still = 0f, extreme = PitchRateNow, dir = 0f;
            int turns = 0, most = 0;
            Queue<float> at = new Queue<float>();       // when the pitch rate went from side to side by more than 20 deg/s, the last 5 s
            rockLongest = 0f;
            AccessTools.Method(typeof(Aircraft), "SetFuelLevel").Invoke(aircraft, new object[] { null });     // as much as at the start again: with -Light it would run dry
            Time.timeScale = 3f;        // more physics steps a second, each as long as ever
            while (Time.time < t0 + seconds && still < 1.5f)
            {
                SetF("AimDir", Toward(flat, 2f + Mathf.Clamp((altitude - GlobalPositionExtensions.GlobalY(aircraft.transform.position)) * 0.015f, -8f, 8f), 0f));
                bool calm = Mathf.Abs(rb.linearVelocity.magnitude - speed) < 4f && Mathf.Abs(PitchRateNow) < 3f && Time.time > t0 + 3f;
                still = calm ? still + Time.deltaTime : 0f;
                int before = turns;
                Count(PitchRateNow, 20f, ref extreme, ref dir, ref turns);
                if (turns > before) at.Enqueue(Time.time);
                while (at.Count > 0 && at.Peek() < Time.time - 5f) at.Dequeue();
                most = Mathf.Max(most, at.Count);
                Rock();
                yield return null;
            }
            Time.timeScale = 1f;
            if (most >= 5) Check(false, "flying straight on from t " + t0.ToString("0.0", CultureInfo.InvariantCulture) + " the nose went up and down " + most + " times in 5 s");
            if (rockLongest > 0f) Check(false, "flying straight on from t " + t0.ToString("0.0", CultureInfo.InvariantCulture) + " it rolled to and fro for " + rockLongest.ToString("0.0", CultureInfo.InvariantCulture) + " s");
            if (still < 1.5f) Msg("  (not steady after " + seconds.ToString("0") + " s: " + rb.linearVelocity.magnitude.ToString("0") + " m/s, pitch rate " + PitchRateNow.ToString("0") + " deg/s)");
        }

        private IEnumerator Watching(float after, float seconds)
        {
            yield return Wait(after);
            StartWatch();
            while (Time.time < watchFrom + seconds)
            {
                yield return null;
                Watch();
            }
        }

        /// <summary>The heaviest thing on every hardpoint: it takes the elevator longest to turn the nose then.</summary>
        private Loadout HeavyLoadout(GameObject prefab)
        {
            Loadout loadout = new Loadout();
            foreach (HardpointSet set in prefab.GetComponent<Aircraft>().weaponManager.hardpointSets)
            {
                WeaponMount pick = null;
                foreach (WeaponMount m in set.weaponOptions) if (m != null && m.info != null && m.IsAllowed(false) && !m.Cargo && !m.Troops && (pick == null || m.mass > pick.mass)) pick = m;
                loadout.mounts.Add(new Loadout.Mount(pick));
                Msg("  hardpoint " + set.name + ": " + (pick != null ? pick.name + ", " + pick.mass.ToString("0") + " kg" : "empty"));
            }
            return loadout;
        }

        /// <summary>The aim of a flight record, flown again: does the nose swing as it did there?</summary>
        private IEnumerator Replay()
        {
            string[] x = replay.Split('|');
            float from = float.Parse(x[1], CultureInfo.InvariantCulture), to = float.Parse(x[2], CultureInfo.InvariantCulture);
            List<float[]> rows = new List<float[]>();
            string[] want = { "t", "aimAz", "aimEl", "speed", "heading", "radarAlt", "pitchRate" };
            int[] at = null;
            foreach (string line in File.ReadAllLines(x[0]))
            {
                if (line.StartsWith("#") || line.Length == 0) continue;
                string[] c = line.Split(',');
                if (at == null)
                {
                    at = new int[want.Length];
                    for (int i = 0; i < want.Length; i++) at[i] = Array.IndexOf(c, want[i]);
                    continue;
                }
                float[] r = new float[want.Length];
                for (int i = 0; i < want.Length; i++) float.TryParse(c[at[i]], NumberStyles.Float, CultureInfo.InvariantCulture, out r[i]);
                if (r[0] >= from && r[0] <= to) rows.Add(r);
            }
            speed = rows[0][3];
            altitude = rows[0][5];
            IEnumerator w = Settle(40f);
            while (w.MoveNext()) yield return w.Current;
            Vector3 nose = aircraft.cockpit.xform.forward;
            float turned = Mathf.Atan2(nose.x, nose.z) * Mathf.Rad2Deg - rows[0][4], t0 = Time.time, sum = 0f;
            foreach (float[] r in rows) sum += r[6] * r[6];
            Msg("flying the aim of " + Path.GetFileName(x[0]) + ", " + x[1] + " to " + x[2] + " s (pitch rate rms " + Mathf.Sqrt(sum / rows.Count).ToString("0.0", CultureInfo.InvariantCulture) + " deg/s there), from t " + t0.ToString("0.0", CultureInfo.InvariantCulture));
            StartWatch();
            for (int i = 0; i < rows.Count;)
            {
                float[] r = rows[i];
                SetF("AimDir", Quaternion.Euler(-r[2], r[1] + turned, 0f) * Vector3.forward);
                speed = r[3];
                yield return null;
                Watch();
                while (i < rows.Count && rows[i][0] - rows[0][0] < Time.time - t0) i++;
            }
            Check(rateTurns < 8 && Mathf.Sqrt(rateSum / Mathf.Max(1, watched)) < 15f, "the aim of the record: " + Watched());
            w = Watching(2f, 5f);
            while (w.MoveNext()) yield return w.Current;
            Check(ratePeak < 10f, "after it: " + Watched());
            Call("SaveRecording");
            yield return Wait(1.1f);
        }

        /// <summary>Level at an altitude, the nose above the flight path by the angle of attack; the aim moves slowly.</summary>
        private IEnumerator Level(float goal, float perMetre, float seconds, bool watch, Vector3 course = default(Vector3))
        {
            Vector3 flat = course != Vector3.zero ? course : Vector3.ProjectOnPlane(aircraft.cockpit.xform.forward, Vector3.up).normalized;
            float t0 = Time.time, aoa = float.NaN, low = float.MaxValue, high = float.MinValue;
            if (watch) StartWatch();
            else Time.timeScale = 3f;
            while (Time.time < t0 + seconds)
            {
                Vector3 b = aircraft.cockpit.xform.InverseTransformDirection(aircraft.CockpitRB().linearVelocity);
                float now = Mathf.Atan2(-b.y, b.z) * Mathf.Rad2Deg, y = GlobalPositionExtensions.GlobalY(aircraft.transform.position);
                aoa = float.IsNaN(aoa) ? now : Mathf.Lerp(aoa, now, Time.deltaTime);
                SetF("AimDir", Toward(flat, aoa + Mathf.Clamp((goal - y) * perMetre, -8f, 8f), 0f));
                yield return null;
                if (!watch) continue;
                Watch();
                low = Mathf.Min(low, y);
                high = Mathf.Max(high, y);
            }
            Time.timeScale = 1f;
            if (watch) Msg("  at " + low.ToString("0") + " to " + high.ToString("0") + " m, " + aircraft.CockpitRB().linearVelocity.magnitude.ToString("0") + " m/s");
        }

        /// <summary>
        /// Straight and level in calm air and in the roughest a mission can have, and low over the sea, where the game shakes
        /// the air by itself from 250 m/s up: the stick must not answer every gust. The records tell more.
        /// </summary>
        private IEnumerator RoughScenario(CameraStateManager cam)
        {
            LayoutStart();
            yield return Wait(1f);
            Call("EnterWtView", cam, aircraft);
            holdThrottle = keepSpeed = true;
            LevelInfo weather = NetworkSceneSingleton<LevelInfo>.i;
            IEnumerator w;
            foreach (float wind in new float[] { 0f, 10f, 20f })
            {
                weather.SetWindSpeed(wind, 0f);
                weather.SetWindTurbulence(wind > 0f ? 1f : 0f);
                w = Level(altitude, 0.02f, 15f, false);
                while (w.MoveNext()) yield return w.Current;
                w = Level(altitude, 0.02f, 8f, true);
                while (w.MoveNext()) yield return w.Current;
                Vector3 felt = weather.GetWind();
                Check(elevatorTurns < 16 && ratePeak < 15f && stickTravel < 4f, "wind " + felt.magnitude.ToString("0") + " m/s, turbulence " + weather.GetTurbulence().ToString("0.0", CultureInfo.InvariantCulture) + ", t " + watchFrom.ToString("0.0", CultureInfo.InvariantCulture) + ": " + Watched());
            }
            weather.SetWindSpeed(0f, 0f);
            weather.SetWindTurbulence(0f);
            Call("SaveRecording");
            yield return Wait(1.1f);
            speed = 330f;
            foreach (float goal in new float[] { 300f, 60f, 25f, 12f })
            {
                w = Level(goal, 0.08f, goal > 100f ? 45f : 10f, false);
                while (w.MoveNext()) yield return w.Current;
            }
            w = Level(12f, 0.08f, 8f, true);
            while (w.MoveNext()) yield return w.Current;
            Check(elevatorTurns < 16 && ratePeak < 15f && stickTravel < 4f, "low over the sea, t " + watchFrom.ToString("0.0", CultureInfo.InvariantCulture) + ": " + Watched());
            Call("SaveRecording");
            yield return Wait(1.1f);
            Msg("health at the end: " + Health());
            Msg("end of the rough-air checks; mod errors: " + F("errorCount"));
        }

        /// <summary>Nothing under the wings: the elevator turns the nose fastest then.</summary>
        private Loadout LightLoadout(GameObject prefab)
        {
            Loadout loadout = new Loadout();
            foreach (HardpointSet set in prefab.GetComponent<Aircraft>().weaponManager.hardpointSets) loadout.mounts.Add(new Loadout.Mount(null));
            return loadout;
        }

        private bool AssistIsOn { get { return (bool)AccessTools.Field(typeof(Aircraft), "flightAssist").GetValue(aircraft); } }

        private void SwitchAssist()
        {
            // the game would switch it on for an aircraft without a switch; those are delivered with it off
            if (assistOff && aircraft.GetControlsFilter().HasFlightAssist()) aircraft.SetFlightAssist(false);
            Msg("flight assist " + (AssistIsOn ? "on" : "off") + (aircraft.GetControlsFilter().HasFlightAssist() ? "" : " (this aircraft has no switch for it)"));
        }

        /// <summary>At every speed a pull-up and, twice, the aim thrown to and fro, the second time with the game's own controls after it.</summary>
        private IEnumerator ScanScenario(CameraStateManager cam)
        {
            string[] x = scan.Split('|');
            float from = float.Parse(x[0], CultureInfo.InvariantCulture), to = float.Parse(x[1], CultureInfo.InvariantCulture), step = float.Parse(x[2], CultureInfo.InvariantCulture);
            LayoutStart();
            yield return Wait(2f);
            Call("EnterWtView", cam, aircraft);
            yield return Wait(1f);
            SwitchAssist();
            holdThrottle = keepSpeed = true;
            for (speed = from; speed <= to + 0.1f; speed += step)
            {
                for (int what = 0; what < 3; what++)
                {
                    IEnumerator w = Settle(what == 0 ? 30f : 12f);
                    while (w.MoveNext()) yield return w.Current;
                    Vector3 flat = Vector3.ProjectOnPlane(aircraft.cockpit.xform.forward, Vector3.up).normalized;
                    if (what == 0)
                    {
                        SetF("AimDir", Toward(flat, -9f, 0f));
                        yield return Wait(2f);
                        SetF("AimDir", Toward(flat, 5f, 0f));
                    }
                    else
                        foreach (float up in new float[] { 18f, -10f, 14f, -6f, 3f })
                        {
                            SetF("AimDir", Toward(flat, up, 0f));
                            yield return Wait(0.4f);
                        }
                    if (what == 2)
                    {
                        yield return Wait(0.6f);
                        SetF("InstructorOn", false);
                    }
                    yield return Wait(what == 2 ? 2f : 3f);
                    StartWatch();
                    float low = aircraft.GetInputs().pitch, high = low, last = low, way = 0f;
                    int turns = 0;
                    while (Time.time < watchFrom + 3f)
                    {
                        yield return null;
                        Watch();
                        float e = aircraft.GetInputs().pitch;
                        low = Mathf.Min(low, e);
                        high = Mathf.Max(high, e);
                        Count(e, 0.02f, ref last, ref way, ref turns);
                    }
                    if (what == 2) SetF("InstructorOn", true);
                    string seen = string.Format(CultureInfo.InvariantCulture, "{0:0} m/s, {1:0} m, air density {2:0.000}, t {3:0.0}: the tail turned round {4} times in 3 s, between {5:0.000} and {6:0.000}; {7}",
                        aircraft.CockpitRB().linearVelocity.magnitude, GlobalPositionExtensions.GlobalY(aircraft.transform.position), aircraft.airDensity, watchFrom, turns, low, high, Watched());
                    if (what == 2) Msg((turns >= 6 ? "flutter" : "quiet") + " with the game's own controls, " + seen);
                    else Check(turns < 6 && rollTurns < 4, "no flutter after " + (what == 0 ? "a pull-up" : "flicks of the aim") + ", " + seen);
                }
                Call("SaveRecording");
                yield return Wait(1.1f);
            }
            Check(assistOff ? !AssistIsOn : AssistIsOn || !aircraft.GetControlsFilter().HasFlightAssist(), "the flight assist is still " + (assistOff ? "off" : "as it was"));
            Msg("health at the end: " + Health());
            Msg("end of the scan; mod errors: " + F("errorCount"));
        }

        /// <summary>The flight assist switched on again in a hard turn, against the same turn with it always on: the fly-by-wire takes seconds to change over.</summary>
        private IEnumerator AssistOnAgain()
        {
            float usual = 0f;
            foreach (bool all in new bool[] { true, false })
            {
                if (all) aircraft.SetFlightAssist(true);
                IEnumerator w = Settle(20f);
                while (w.MoveNext()) yield return w.Current;
                if (!all)
                {
                    aircraft.SetFlightAssist(false);
                    yield return Wait(6f);
                }
                SetF("AimDir", Toward(Vector3.ProjectOnPlane(aircraft.cockpit.xform.forward, Vector3.up).normalized, 5f, 120f));
                yield return Wait(0.8f);
                float v0 = aircraft.CockpitRB().linearVelocity.magnitude, from = (float)F("lastLimited");
                aircraft.SetFlightAssist(true);
                w = Watching(0f, 3f);
                while (w.MoveNext()) yield return w.Current;
                if (all)
                {
                    usual = aoaHigh;
                    continue;
                }
                // most aircraft pull little more if the mod does not see it, so ask the mod: it reckons with the change-over until the fly-by-wire is through (4.6 s)
                bool seen = (bool)F("unassisted");
                string pulled = Watched();
                yield return Wait(3f);
                bool through = !(bool)F("unassisted");
                if (from > 0.5f) Msg("too fast for the assist to change anything, " + v0.ToString("0") + " m/s");
                else Check(aoaHigh < usual + 3f && AssistIsOn && seen && through, "the flight assist switched on again in a turn, " + v0.ToString("0") + " m/s, t " + watchFrom.ToString("0.0", CultureInfo.InvariantCulture) + ": the mod reckoned with it 3 s later: " + seen + ", 6 s later no longer: " + through + "; angle of attack up to " + aoaHigh.ToString("0.0", CultureInfo.InvariantCulture) + " deg, " + usual.ToString("0.0", CultureInfo.InvariantCulture) + " with it always on; " + pulled);
            }
            Call("SaveRecording");
            yield return Wait(1.1f);
        }

        /// <summary>Has the mod found out how quickly the ailerons turn, and learned what they do? The roll law of 1.5.3 lives on that.</summary>
        private void AileronsKnown()
        {
            if (AccessTools.Field(mcType, "ailerons") == null) return;     // an older version
            float most = 1f, real = 0f;     // deg, 1/s; some aircraft roll without ailerons
            foreach (UnitPart part in aircraft.partLookup)
                if (part != null)
                    foreach (ControlSurface one in part.GetComponentsInChildren<ControlSurface>(true))
                    {
                        float range = Mathf.Abs((float)AccessTools.Field(typeof(ControlSurface), "rollRange").GetValue(one));
                        if (range <= most) continue;
                        most = range;
                        real = (float)AccessTools.Field(typeof(ControlSurface), "servoSpeed").GetValue(one) / range;
                    }
            object known = F("ailerons");
            float speed = (float)AccessTools.Field(known.GetType(), "Speed").GetValue(known), a = (float)AccessTools.Property(known.GetType(), "A").GetValue(known, null), b = (float)AccessTools.Property(known.GetType(), "B").GetValue(known, null);
            Check(Mathf.Abs(speed - real) < 0.01f && (real == 0f || a > 0f), string.Format(CultureInfo.InvariantCulture, "ailerons: {0:0.00} times from neutral to a stop in a second, the mod says {1:0.00}; learned roll power {2:0.0}, damping {3:0.0}", real, speed, a, b));
        }

        /// <summary>As if only one of a pair of missiles were left: the game itself adds and takes their mass like this (Hardpoint.ModifyMass).</summary>
        private void LoadOneSide()
        {
            UnitPart outer = null;
            float most = 0f;
            foreach (UnitPart part in aircraft.partLookup)
            {
                Rigidbody rb = part != null ? part.GetComponent<Rigidbody>() : null;
                float aside = rb != null ? aircraft.cockpit.xform.InverseTransformPoint(rb.worldCenterOfMass).x : 0f;
                if (aside <= most || rb == aircraft.CockpitRB()) continue;
                most = aside;
                outer = part;
            }
            if (outer != null) outer.ModifyMass(oneSided);
            Check(outer != null, "a load of " + oneSided.ToString("0") + " kg on the right wing only: " + (outer != null ? outer.name + ", " + most.ToString("0.0", CultureInfo.InvariantCulture) + " m from the middle" : "no part of the wing has a mass of its own"));
        }

        /// <summary>
        /// In a hard turn the aim jumps back to the nose, again and again: the aircraft has to roll at once, and must not go on to and
        /// fro. And before that, how long does it take to the bank of the turn?
        /// </summary>
        private IEnumerator RollScenario(CameraStateManager cam)
        {
            LayoutStart();
            yield return Wait(2f);
            Call("EnterWtView", cam, aircraft);
            yield return Wait(1f);
            SwitchAssist();
            holdThrottle = keepSpeed = true;
            float[] sides = { 60f, 120f, -90f }, times = { 2f, 1.2f, 3f }, around = { 45f, 180f, -45f, 90f };
            if (oneSided > 0f) LoadOneSide();
            int rolling = 0, flown = 0, never = 0, neverLong = 0;
            float sum = 0f, longest = 0f, highest = -90f;
            foreach (float off in new float[] { 10f, 15f })
                for (int i = 0; i < sides.Length * around.Length; i++)
                {
                    IEnumerator w = Settle(flown == 0 ? 40f : 20f);
                    while (w.MoveNext()) yield return w.Current;
                    float v0 = aircraft.CockpitRB().linearVelocity.magnitude, d = around[i % around.Length] * Mathf.Deg2Rad;
                    SetF("AimDir", Toward(Vector3.ProjectOnPlane(aircraft.cockpit.xform.forward, Vector3.up).normalized, 0f, sides[i % sides.Length]));
                    Transform x = aircraft.cockpit.xform;
                    float start = Time.time, banked = -1f;
                    while (Time.time - start < times[i % times.Length])
                    {
                        yield return null;
                        object o = F("lastOut");
                        // the mod's roll error is that of the attitude 0.25 s ahead (LeadTime); and a bank that is lost again does not count
                        if (Mathf.Abs((float)AccessTools.Field(o.GetType(), "RollError").GetValue(o) + 0.25f * RollRateNow) >= 15f) banked = -1f;
                        else if (banked < 0f && Time.time - start > 0.1f) banked = Time.time - start;
                        highest = Mathf.Max(highest, Mathf.Asin(Mathf.Clamp(x.forward.y, -1f, 1f)) * Mathf.Rad2Deg);
                    }
                    if (banked < 0f)
                    {
                        never++;
                        if (times[i % times.Length] > 2.5f) neverLong++;
                        banked = times[i % times.Length];
                    }
                    sum += banked;
                    longest = Mathf.Max(longest, banked);
                    SetF("AimDir", x.forward * Mathf.Cos(off * Mathf.Deg2Rad) + (x.up * Mathf.Cos(d) + x.right * Mathf.Sin(d)) * Mathf.Sin(off * Mathf.Deg2Rad));
                    float v1 = aircraft.CockpitRB().linearVelocity.magnitude;
                    rockLongest = 0f;
                    w = Watching(0f, 5f);
                    while (w.MoveNext()) yield return w.Current;
                    flown++;
                    if (rockLongest > 0f) rolling++;
                    float miss = Vector3.Angle(x.forward, (Vector3)F("AimDir")), bank = Mathf.Abs(Mathf.Atan2(x.right.y, x.up.y)) * Mathf.Rad2Deg;
                    Check(rockLongest == 0f && miss < 5f && bank < 50f, (rockLongest > 0f ? "it rolled to and fro for " + rockLongest.ToString("0.0", CultureInfo.InvariantCulture) + " s: " : "") + "in a turn to " + sides[i % sides.Length] + " deg the aim jumps to " + off + " deg from the nose, " + around[i % around.Length] + " deg from above it, " + v0.ToString("0") + "/" + v1.ToString("0") + " m/s, t " + watchFrom.ToString("0.0", CultureInfo.InvariantCulture) + ": 5 s later " + miss.ToString("0.0", CultureInfo.InvariantCulture) + " deg from the aim, bank " + bank.ToString("0") + " deg; " + Watched());
                    if (i % 4 != 3) continue;
                    Call("SaveRecording");
                    yield return Wait(1.1f);
                }
            AileronsKnown();
            Check(neverLong == 0, string.Format(CultureInfo.InvariantCulture, "into the turns: within 15 deg of the wanted bank after {0:0.00} s on average, {1:0.00} s at most; not there when the aim jumped {2} times, {3} of these after 3 s; nose up to {4:0} deg above the horizon", sum / Mathf.Max(1, flown), longest, never, neverLong, highest));
            Msg("it rolled to and fro after " + rolling + " of " + flown + " jumps of the aim (or later, flying straight on: see there)");
            Msg("health at the end: " + Health());
            Msg("end of the roll checks; mod errors: " + F("errorCount"));
        }

        private IEnumerator SwingScenario(CameraStateManager cam)
        {
            LayoutStart();
            yield return Wait(2f);
            Call("EnterWtView", cam, aircraft);
            yield return Wait(1f);
            SwitchAssist();
            holdThrottle = keepSpeed = true;
            float wanted = speed;
            IEnumerator w;
            if (replay.Length > 0)
            {
                float height = altitude;
                for (int again = 0; again < 2; again++)
                {
                    w = Replay();
                    while (w.MoveNext()) yield return w.Current;
                }
                altitude = height;
            }
            foreach (float more in new float[] { 1f, 1.1f, 1.2f })
            {
                speed = wanted * more;
                for (int what = 0; what < 5; what++)
                {
                    w = Settle(what == 0 ? 40f : 20f);
                    while (w.MoveNext()) yield return w.Current;
                    Vector3 flat = Vector3.ProjectOnPlane(aircraft.cockpit.xform.forward, Vector3.up).normalized;
                    float v0 = aircraft.CockpitRB().linearVelocity.magnitude, t0 = Time.time;
                    string name;
                    if (what == 0)
                    {
                        name = "a pull-up of 12 deg";
                        SetF("AimDir", Toward(flat, -8f, 0f));
                        yield return Wait(2.5f);
                        SetF("AimDir", Toward(flat, 4f, 0f));
                    }
                    else if (what == 1)
                    {
                        name = "a pull-up of 23 deg to the side";
                        SetF("AimDir", Toward(flat, -25f, 0f));
                        yield return Wait(3f);
                        SetF("AimDir", Toward(flat, -2f, 20f));
                    }
                    else if (what == 2)
                    {
                        name = "the aim thrown up and down";
                        foreach (float up in new float[] { 22f, -14f, 16f, -8f, 3f })
                        {
                            SetF("AimDir", Toward(flat, up, 0f));
                            yield return Wait(0.45f);
                        }
                    }
                    else if (what == 3)
                    {
                        name = "the HUD editor opened in a dive";
                        SetF("AimDir", Toward(flat, -35f, 45f));
                        yield return Wait(2.2f);
                        yield return OpenEditor();
                        if (!EditorOpen)
                        {
                            Check(false, "the editor did not open");
                            continue;
                        }
                    }
                    else
                    {
                        name = "a turn of 170 deg, after a second";
                        SetF("AimDir", Toward(flat, 2f, 170f));
                    }
                    float v1 = aircraft.CockpitRB().linearVelocity.magnitude;
                    w = what == 4 ? Watching(1f, 5f) : Watching(5f, 5f);
                    while (w.MoveNext()) yield return w.Current;
                    // in the turn the pitch rate is what turns the aircraft: only the elevator tells (0.3/s in a good one, from 1.2/s if the nose swings).
                    // Afterwards it travels up to 0.06/s in a good one, and from 0.26/s with the smallest flutter that was ever seen.
                    float s = Time.time - watchFrom;
                    bool calm = what == 4 ? rockLongest == 0f && elevatorTurns / s < 3f && elevatorTravel / s < 1.1f : rollTurns / s < 1f && (ratePeak < 10f || rateTurns < 3) && elevatorTurns / s < 2f && elevatorTravel / s < 0.2f;
                    Check(calm, name + " at " + v0.ToString("0") + "/" + v1.ToString("0") + " m/s, " + GlobalPositionExtensions.GlobalY(aircraft.transform.position).ToString("0") + " m, t " + t0.ToString("0.0", CultureInfo.InvariantCulture) + ": " + Watched());
                    if (what == 3)
                    {
                        simKey = KeyCode.F11;
                        yield return Frames(4);
                    }
                    if (what == 1 || what == 3 || what == 4)
                    {
                        Call("SaveRecording");
                        yield return Wait(1.1f);
                    }
                }
            }
            speed = wanted;
            // the recoil of a gun is no swinging: the stick must not answer every shot of it
            w = Settle(30f);
            while (w.MoveNext()) yield return w.Current;
            int rounds = GunRounds();
            fireGuns = rounds > 0;
            w = Watching(0f, 4f);
            while (w.MoveNext()) yield return w.Current;
            fireGuns = false;
            if (rounds == 0) Msg("no gun");
            else Check(GunRounds() < rounds && ratePeak < 10f && elevatorTurns < 6 && stickTravel < 2f, "the guns fired for 4 s, " + (rounds - GunRounds()) + " rounds, t " + watchFrom.ToString("0.0", CultureInfo.InvariantCulture) + ": " + Watched());
            Call("SaveRecording");
            yield return Wait(1.1f);
            if (assistOff)
            {
                Check(!AssistIsOn, "the flight assist is still off");
                if (aircraft.GetControlsFilter().HasFlightAssist())
                {
                    w = AssistOnAgain();
                    while (w.MoveNext()) yield return w.Current;
                }
            }
            AileronsKnown();
            Msg("health at the end: " + Health());
            Msg("end of the swing checks; mod errors: " + F("errorCount"));
        }
    }
}
