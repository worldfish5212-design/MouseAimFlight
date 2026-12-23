// MafProbeSwing - does the nose go on swinging after a hard manoeuvre, or the tail flap? (run-ingame.ps1 -Swing)
//
// From a flight record of 2026-12-23 (FS-20, 620-750 km/h at 7000 m): the HUD editor was opened in a dive of 20 deg, and
// the pull-out of it did not end. For 18 seconds the nose swung up and down at 30 to 80 deg/s, at last with the aim standing still.
// So here: flicks of the aim, the editor opened in a dive, and a long turn, at three speeds around the one given.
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
        private bool swingCheck, roughCheck, heavy, fireGuns;
        private string replay = "";            // a flight record and two of its times: "file|from|to"

        // of the seconds since StartWatch, every frame
        private float watchFrom, watchLast, watchDir, watchTurn, ratePeak, rateSum, elevatorTravel, aoaLow, aoaHigh, elevatorLast, stickTravel, stickLast;
        private int rateTurns, elevatorTurns, watched;
        private float elevatorDir, elevatorTurn;

        private float PitchRateNow { get { return -aircraft.cockpit.xform.InverseTransformDirection(aircraft.CockpitRB().angularVelocity).x * Mathf.Rad2Deg; } }

        /// <summary>The mod's own pitch stick. In the aircraft's inputs the fly-by-wire has put the elevator in its place, which is too slow to show a jolt.</summary>
        private float StickNow { get { object o = F("lastOut"); return (float)AccessTools.Field(o.GetType(), "Pitch").GetValue(o); } }

        private void StartWatch()
        {
            watchFrom = Time.time;
            watchLast = PitchRateNow;
            elevatorLast = elevatorTurn = aircraft.GetInputs().pitch;
            stickLast = StickNow;
            watchTurn = watchLast;
            watchDir = elevatorDir = ratePeak = rateSum = elevatorTravel = stickTravel = 0f;
            aoaLow = 999f;
            aoaHigh = -999f;
            rateTurns = elevatorTurns = watched = 0;
        }

        private void Watch()
        {
            // a turn-round counts from 4 deg/s, and from a tenth of the elevator's way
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
            elevatorTravel += Mathf.Abs(e - elevatorLast);
            elevatorLast = e;
            stickTravel += Mathf.Abs(stick - stickLast);
            stickLast = stick;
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
                   " s), elevator " + (elevatorTravel / s).ToString("0.00", CultureInfo.InvariantCulture) + "/s, " + (elevatorTurns / s).ToString("0.0", CultureInfo.InvariantCulture) + " turn-rounds/s, stick " + (stickTravel / s).ToString("0.00", CultureInfo.InvariantCulture) + "/s, angle of attack " + aoaLow.ToString("0") + " .. " + aoaHigh.ToString("0");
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
                yield return null;
            }
            Time.timeScale = 1f;
            if (most >= 5) Check(false, "flying straight on from t " + t0.ToString("0.0", CultureInfo.InvariantCulture) + " the nose went up and down " + most + " times in 5 s");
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
        private IEnumerator Level(float goal, float perMetre, float seconds, bool watch)
        {
            Vector3 flat = Vector3.ProjectOnPlane(aircraft.cockpit.xform.forward, Vector3.up).normalized;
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

        private IEnumerator SwingScenario(CameraStateManager cam)
        {
            LayoutStart();
            yield return Wait(2f);
            Call("EnterWtView", cam, aircraft);
            yield return Wait(1f);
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
                        if (!EditorOpen) Check(false, "the editor did not open");
                    }
                    else
                    {
                        name = "a turn of 170 deg, after a second";
                        SetF("AimDir", Toward(flat, 2f, 170f));
                    }
                    float v1 = aircraft.CockpitRB().linearVelocity.magnitude;
                    w = what == 4 ? Watching(1f, 5f) : Watching(5f, 5f);
                    while (w.MoveNext()) yield return w.Current;
                    // in the turn the pitch rate is what turns the aircraft: only the elevator tells (0.3/s in a good one, from 1.2/s if the nose swings)
                    float s = Time.time - watchFrom;
                    bool calm = what == 4 ? elevatorTurns / s < 3f && elevatorTravel / s < 1.1f : ratePeak < 10f && elevatorTurns / s < 2f;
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
            Msg("health at the end: " + Health());
            Msg("end of the swing checks; mod errors: " + F("errorCount"));
        }
    }
}
