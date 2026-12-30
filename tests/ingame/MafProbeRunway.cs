// MafProbe - a landing and a take-off on a runway of the game (run-ingame.ps1 -Runway), flown by a player who moves the mouse too
// much: do the wing tips stay clear of the ground?
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using UnityEngine;

namespace MafProbe
{
    public sealed partial class MafProbePlugin
    {
        private const float Glide = 3f;             // deg down
        private const float FarOut = 45f;           // s of flight from the touchdown point: up to 1.5.3 the mod takes 20 s to settle on a span

        private bool runwayCheck;
        private Transform threshold, runwayEnd;     // move with the game's origin
        private string runwayName = "";

        private static Vector3 Flat(Vector3 v) { v.y = 0f; return v.normalized; }

        /// <summary>How high it is there (the ground, a building or the sea), or -1e9.</summary>
        private static float Surface(Vector3 at)
        {
            RaycastHit hit;
            at.y += 2000f;
            return Physics.Linecast(at, at + Vector3.down * 6000f, out hit, PhysicsLayers.StaticsMask | PhysicsLayers.ShipsMask | PhysicsLayers.WaterMask) ? hit.point.y : -1e9f;
        }

        /// <summary>The longest runway on land with nothing in the way of the approach, and the place and attitude to start from.</summary>
        private bool FinalApproach(ref GlobalPosition gp, ref Quaternion rot)
        {
            float best = 1000f, far = FarOut * speed;
            foreach (Airbase ab in UnityEngine.Object.FindObjectsByType<Airbase>(FindObjectsSortMode.None))
            {
                if (ab == null || ab.runways == null || ab.name.Contains("Carrier")) continue;
                foreach (Airbase.Runway r in ab.runways)
                {
                    if (r == null || r.Start == null || r.End == null || r.SkiJump || !r.IsLevel()) continue;
                    for (int i = 0; i < 2; i++)
                    {
                        Transform a = i == 0 ? r.Start : r.End, b = i == 0 ? r.End : r.Start;
                        float length = Vector3.Distance(a.position, b.position), room = float.MaxValue;
                        if (length < best + 1f) continue;
                        Vector3 way = Flat(b.position - a.position), aside = Vector3.Cross(Vector3.up, way);
                        for (float d = 300f; d < far; d += 60f)
                            for (int k = -1; k <= 1; k++)
                            {
                                Vector3 p = a.position - way * d + aside * (120f * k);
                                room = Mathf.Min(room, a.position.y + (d + 300f) * Mathf.Tan(Glide * Mathf.Deg2Rad) - Surface(p));
                            }
                        Msg("runway " + ab.name + (i == 0 ? "" : ", reversed") + ": " + length.ToString("0") + " m, " + room.ToString("0") + " m of room below the glide path");
                        if (room < 8f) continue;
                        best = length;
                        threshold = a;
                        runwayEnd = b;
                        runwayName = ab.name + (i == 0 ? "" : ", reversed") + ", " + length.ToString("0") + " m";
                    }
                }
            }
            if (threshold == null) return false;
            Vector3 dir = Flat(runwayEnd.position - threshold.position), start = threshold.position + dir * (300f - far);
            start.y = threshold.position.y + far * Mathf.Tan(Glide * Mathf.Deg2Rad) + 5f;
            gp = GlobalPositionExtensions.ToGlobalPosition(start);
            rot = Quaternion.LookRotation(dir);
            return true;
        }

        /// <summary>How far the ground and the buildings on that side reach above a climb of 4 deg from there.</summary>
        private static float InTheWay(Vector3 from, Vector3 dir, float side)
        {
            float most = float.MinValue;
            for (float d = 100f; d <= 2500f; d += 50f)
                for (float a = 5f; a <= 50f; a += 5f)
                    most = Mathf.Max(most, Surface(from + Quaternion.AngleAxis(a * side, Vector3.up) * dir * d) - from.y - 0.07f * d);
            return most;
        }

        /// <summary>What stands within so many metres of the aircraft.</summary>
        private string Around(float metres)
        {
            List<string> names = new List<string>();
            foreach (Collider c in Physics.OverlapSphere(aircraft.transform.position, metres, ~0, QueryTriggerInteraction.Ignore))
            {
                string name = c.transform.root.name + "/" + c.name;
                if (c.transform.root != aircraft.transform.root && !(c is TerrainCollider) && !names.Contains(name) && names.Count < 12) names.Add(name);
            }
            return names.Count == 0 ? "nothing" : string.Join(", ", names.ToArray());
        }

        private IEnumerator RunwayScenario(CameraStateManager cam)
        {
            LayoutStart();
            yield return Wait(0.5f);
            Call("EnterWtView", cam, aircraft);
            holdThrottle = keepSpeed = true;
            Transform axes = aircraft.cockpit.xform;
            float foot = aircraft.definition.spawnOffset.y, far, up, ahead;
            List<OutlinePoint> all, tips;
            Tips(aircraft, out all, out tips, out far, out up, out ahead);
            Msg("landing on " + runwayName + " at " + speed + " m/s; the tips are " + Inv(far) + " m to the side, " + Inv(up) + " m up; wheels " + Inv(foot) + " m below the origin");
            try { aircraft.SetGear(true); } catch (Exception e) { Msg("SetGear failed: " + e.Message); }
            float from = Time.time, aoa = 3f, ground = -1f, away = -1f, touched = 0f, course = 0f;
            string phase = "approach", told = "";
            string[] names = { "approach", "flare", "on the wheels", "take-off" };
            float[] low = { 999f, 999f, 999f, 999f }, most = new float[4], when = new float[4], tilt = new float[4];
            Time.timeScale = 2f;
            while (Time.time < from + 130f && aircraft != null && !aircraft.disabled)
            {
                float t = Time.time - from, wheels = aircraft.radarAlt, v = aircraft.CockpitRB().linearVelocity.magnitude;
                Vector3 dir = Flat(runwayEnd.position - threshold.position), at = aircraft.transform.position, body = axes.InverseTransformDirection(aircraft.CockpitRB().linearVelocity);
                float along = Vector3.Dot(at - threshold.position, dir), height = at.y - foot - threshold.position.y;
                float beside = Vector3.Dot(at - threshold.position, Vector3.Cross(Vector3.up, dir));
                if (v > 30f && ground < 0f) aoa = Mathf.Lerp(aoa, Mathf.Atan2(-body.y, body.z) * Mathf.Rad2Deg, Time.deltaTime);
                // always toward the centre line; the last kilometre as one does who wants to come down on the runway and not beside it
                bool final = phase != "approach" || along > -1000f;
                Vector3 line = threshold.position + dir * (along + (final ? 700f : 1500f));
                Vector3 flat = Flat(line - at);
                // (a large aircraft goes on in its old direction for seconds)
                if (final) flat = Quaternion.AngleAxis(Mathf.Clamp(0.8f * Vector3.SignedAngle(Flat(aircraft.CockpitRB().linearVelocity), flat, Vector3.up), -12f, 12f), Vector3.up) * flat;
                bool right = (int)(t / (phase == "approach" ? final ? 3f : 4f : 1.5f)) % 2 == 0;
                float climb, aside;
                if (phase == "approach")
                {
                    float path = Mathf.Max(0f, 300f - along) * Mathf.Tan(Glide * Mathf.Deg2Rad);
                    climb = Mathf.Clamp(-Glide + (path - height) * 0.08f, -7f, 2f);
                    aside = (right ? 1f : -1f) * (final ? 6f : 12f);
                    if (height < 0.17f * v) phase = "flare";
                }
                else if (phase == "flare")
                {
                    climb = -Mathf.Atan2(Mathf.Clamp(wheels / 3f, 0.7f, 6f), v) * Mathf.Rad2Deg;
                    aside = right ? 8f : -8f;
                    if (wheels < 0.3f) { phase = "on the wheels"; ground = Time.time; touched = along; }
                }
                else if (phase == "on the wheels")
                {
                    climb = -aoa;
                    aside = 0f;
                    if (Time.time > ground + 3f)
                    {
                        phase = "take-off";
                        away = Time.time;
                        course = InTheWay(at, dir, 1f) <= InTheWay(at, dir, -1f) ? 45f : -45f;
                        keepSpeed = false;
                        throttle = 1f;
                    }
                }
                else
                {
                    // up and round at once, long before there is room for it
                    climb = 9f - aoa;
                    aside = wheels > 0.5f || Time.time > away + 3f ? course : 0f;
                    if (height > 60f || Time.time > away + 40f) break;
                }
                SetF("AimDir", Toward(phase == "take-off" ? dir : flat, aoa + climb, aside));
                yield return null;
                if (aircraft == null) break;
                int n = Array.IndexOf(names, phase);
                float bank = BankNow(), tip = 999f;
                foreach (OutlinePoint p in tips)
                    if (p.On != null) tip = Mathf.Min(tip, p.On.TransformPoint(p.At).y - Surface(p.On.TransformPoint(p.At)));
                most[n] = Mathf.Max(most[n], Mathf.Abs(bank));
                if (tip < low[n]) { low[n] = tip; when[n] = Time.time; tilt[n] = bank; }
                if (told != phase)
                {
                    // (by now the mod has had 20 s and more to find the tips)
                    if (phase == "flare")
                    {
                        List<OutlinePoint> now, end;
                        float side, high, front;
                        Tips(aircraft, out now, out end, out side, out high, out front);
                        JudgeTips("before the touchdown", ModTip(), side, high, front);
                    }
                    told = phase;
                    Msg("  " + phase + " from t " + Time.time.ToString("0.0", CultureInfo.InvariantCulture) + ": " + along.ToString("0") + " m along the runway and " + beside.ToString("0") + " m beside its middle, wheels at " + wheels.ToString("0.0", CultureInfo.InvariantCulture) + " m, " +
                        aircraft.CockpitRB().linearVelocity.y.ToString("0.0", CultureInfo.InvariantCulture) + " m/s up, " + v.ToString("0") + " m/s, bank " + bank.ToString("0"));
                }
                if (Health().Contains("detached=0")) continue;
                Msg("  a part is lost at t " + Time.time.ToString("0.0", CultureInfo.InvariantCulture) + ", " + phase + ", bank " + bank.ToString("0") + ", tip " + tip.ToString("0.0", CultureInfo.InvariantCulture) + " m, wheels at " + wheels.ToString("0.0", CultureInfo.InvariantCulture) + " m, " +
                    along.ToString("0") + " m along the runway and " + beside.ToString("0") + " m beside its middle; around it: " + Around(60f));
                break;
            }
            Time.timeScale = 1f;
            Call("SaveRecording");
            bool whole = aircraft != null && !aircraft.disabled && Health().Contains("detached=0");
            for (int n = 0; n < 4; n++)
            {
                if (when[n] <= 0f) { Check(false, names[n] + ": did not come to that"); continue; }
                Check(low[n] > 0.3f, names[n] + ": a tip came down to " + low[n].ToString("0.0", CultureInfo.InvariantCulture) + " m (t " + when[n].ToString("0.0", CultureInfo.InvariantCulture) + ", bank " + tilt[n].ToString("0") + "), bank up to " + most[n].ToString("0") + " deg");
            }
            Check(whole, "landed " + touched.ToString("0") + " m along the runway and away again in one piece; " + (aircraft == null ? "the aircraft is gone" : aircraft.disabled ? "the aircraft is disabled; " + Health() : Health()));
            Msg("the mod at the end: " + ModTips());
            Msg("end of the landing; mod errors: " + F("errorCount"));
        }
    }
}
