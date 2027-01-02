// MafProbeTurn - round and round in a hard turn at one speed (run-ingame.ps1 -Turns): does the aircraft lie still in it, or does it
// sway from side to side for as long as it lasts?
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace MafProbe
{
    public sealed partial class MafProbePlugin
    {
        private string turns = "";             // speeds in m/s: "130|150|180"; "150/25": only with the aim that far to the side
        private bool towed;                    // the speed stays what it is whatever the engines can give

        private HashSet<Rigidbody> Bodies()
        {
            HashSet<Rigidbody> bodies = new HashSet<Rigidbody>();
            foreach (UnitPart p in aircraft.partLookup) if (p != null && p.rb != null && !p.IsDetached()) bodies.Add(p.rb);
            return bodies;
        }

        /// <summary>
        /// Every physics step. A hard turn costs more speed than most engines make up for, and a swaying that takes its time would
        /// be over before it can be seen. So all parts are sped up alike, as if the aircraft was towed along its flight path.
        /// </summary>
        private void Tow()
        {
            if (!towed || aircraft == null || aircraft.disabled) return;
            Vector3 v = aircraft.CockpitRB().linearVelocity, more = v.normalized * Mathf.Clamp(2f * (speed - v.magnitude), -40f, 40f) * Time.fixedDeltaTime;
            foreach (Rigidbody rb in Bodies()) rb.linearVelocity += more;
        }

        /// <summary>
        /// Back up to the height of the test, all parts alike: a turn as hard as it goes at little speed costs 30 m/s of height, and an
        /// FS-20 met the ground in the sixth one.
        /// </summary>
        private void Lift()
        {
            Vector3 up = Vector3.up * (altitude - GlobalPositionExtensions.GlobalY(aircraft.transform.position));
            if (up.y < 100f) return;
            foreach (Rigidbody rb in Bodies())
            {
                rb.position += up;
                rb.transform.position = rb.position;
            }
            Physics.SyncTransforms();
        }

        /// <summary>As if a gust had caught the tail: the whole aircraft turns its nose to the right by so many deg/s more than before.</summary>
        private void Shove(float degrees)
        {
            HashSet<Rigidbody> bodies = Bodies();
            Vector3 centre = Vector3.zero, w = aircraft.cockpit.xform.up * degrees * Mathf.Deg2Rad;
            float mass = 0f;
            foreach (Rigidbody rb in bodies)
            {
                centre += rb.worldCenterOfMass * rb.mass;
                mass += rb.mass;
            }
            centre /= Mathf.Max(mass, 1f);
            foreach (Rigidbody rb in bodies)
            {
                rb.linearVelocity += Vector3.Cross(w, rb.worldCenterOfMass - centre);
                rb.angularVelocity += w;
            }
        }

        /// <summary>
        /// The aim a little to one side and to the other, so that the mod gets to know the ailerons as well as in an ordinary flight.
        /// </summary>
        private IEnumerator Acquaint()
        {
            Vector3 ahead = Vector3.ProjectOnPlane(aircraft.cockpit.xform.forward, Vector3.up).normalized;
            towed = true;
            Time.timeScale = 2f;
            for (int i = 0; i < 10 && aircraft != null && !aircraft.disabled; i++)
            {
                SetF("AimDir", Toward(ahead, 2f, i % 2 == 0 ? 12f : -12f));
                float from = Time.time;
                while (Time.time < from + 1.25f) yield return null;
            }
            Time.timeScale = 1f;
            towed = false;
        }

        /// <summary>
        /// The aim on the horizon and always as far beside the nose, as a player who turns with all he has: for 35 s at each speed, with a
        /// shove after 8 s. The last 10 s count. A KR-67 went from 50 to 108 deg of bank and back every 5 s like that, its nose up and
        /// down by 50 deg, for as long as the turn lasted. One turn more comes first, with nothing known of the ailerons.
        /// </summary>
        private IEnumerator TurnScenario(CameraStateManager cam)
        {
            LayoutStart();
            yield return Wait(0.5f);
            Call("EnterWtView", cam, aircraft);
            holdThrottle = keepSpeed = true;
            SwitchAssist();
            int flown = 0;
            object ailerons = F("ailerons");
            foreach (string at in turns.Split('|'))
            {
                speed = float.Parse(at.Split('/')[0], CultureInfo.InvariantCulture);
                string only = at.Contains("/") ? at.Split('/')[1] : "";
                List<float[]> kinds = new List<float[]> { new float[] { 25f, 0f }, new float[] { -25f, -30f }, new float[] { 12f, 15f }, new float[] { -6f, 20f }, new float[] { 50f, 25f } };
                if (flown == 0) kinds.Insert(0, new float[] { 25f, 0f });
                foreach (float[] c in kinds)
                {
                    if (aircraft == null || aircraft.disabled) break;
                    if (only.Length > 0 && only != Mathf.Abs(c[0]).ToString("0")) continue;
                    Refuel();
                    Lift();
                    IEnumerator w = Settle(flown == 0 ? 30f : 15f);
                    while (w.MoveNext()) yield return w.Current;
                    if (flown++ == 1)
                    {
                        w = Acquaint();
                        while (w.MoveNext()) yield return w.Current;
                        w = Settle(15f);
                        while (w.MoveNext()) yield return w.Current;
                    }
                    float from = Time.time, bankLow = 999f, bankHigh = -999f, slipLow = 999f, slipHigh = -999f, noseLow = 999f, noseHigh = -999f, round = 0f, seconds = 0f, load = 0f, alpha = 0f, height = 0f, fast = 0f, most = 0f, off = 0f;
                    Vector3 last = Vector3.zero;
                    bool shoved = false;
                    towed = true;
                    Time.timeScale = 3f;
                    while (aircraft != null && !aircraft.disabled && Time.time < from + 35f)
                    {
                        Transform axes = aircraft.cockpit.xform;
                        float t = Time.time - from;
                        if (t > 8f && !shoved)
                        {
                            shoved = true;
                            if (c[1] != 0f) Shove(c[1]);
                        }
                        // The slowest turns go down at 60 m/s, and 1000 m above the ground the ground guard takes the bank off: that is
                        // not what the last 10 s are to show.
                        if (t < 23f && aircraft.radarAlt < altitude - 500f) Lift();
                        SetF("AimDir", Toward(Vector3.ProjectOnPlane(axes.forward, Vector3.up).normalized, 0f, c[0]));
                        yield return null;
                        if (aircraft == null) break;
                        Vector3 v = aircraft.CockpitRB().linearVelocity, b = axes.InverseTransformDirection(v), flat = Vector3.ProjectOnPlane(v, Vector3.up).normalized;
                        float slip = Mathf.Atan2(b.x, b.z) * Mathf.Rad2Deg;
                        most = Mathf.Max(most, Mathf.Abs(slip));
                        if (t < 25f) { last = flat; height = GlobalPositionExtensions.GlobalY(aircraft.transform.position); continue; }
                        float bank = Mathf.Atan2(-axes.right.y, axes.up.y) * Mathf.Rad2Deg * Mathf.Sign(c[0]), nose = Mathf.Asin(Mathf.Clamp(axes.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
                        if (bank < -90f) bank += 360f;
                        bankLow = Mathf.Min(bankLow, bank);
                        bankHigh = Mathf.Max(bankHigh, bank);
                        slipLow = Mathf.Min(slipLow, slip);
                        slipHigh = Mathf.Max(slipHigh, slip);
                        noseLow = Mathf.Min(noseLow, nose);
                        noseHigh = Mathf.Max(noseHigh, nose);
                        round += Vector3.Angle(last, flat);
                        last = flat;
                        seconds += Time.deltaTime;
                        object o = F("lastOut");
                        off += (float)o.GetType().GetField("OffAngle").GetValue(o) * Time.deltaTime;
                        load += aircraft.gForce * Time.deltaTime;
                        alpha += Mathf.Atan2(-b.y, b.z) * Mathf.Rad2Deg * Time.deltaTime;
                        fast += v.magnitude * Time.deltaTime;
                    }
                    Time.timeScale = 1f;
                    towed = false;
                    if (aircraft == null || seconds <= 0f) break;
                    bool known = (bool)ailerons.GetType().GetProperty("Valid").GetValue(ailerons, null);
                    Check(bankHigh - bankLow < 15f && Health().Contains("detached=0"), (flown == 1 ? "the first turn of the flight: " : "") + "the aim " + c[0].ToString("0") + " deg to the side" + (c[1] != 0f ? ", shoved by " + c[1].ToString("0") + " deg/s" : "") + ", t " + One(from) + ", " + (fast / seconds).ToString("0") + " m/s: in the last 10 s the bank between " +
                        One(bankLow) + " and " + One(bankHigh) + " deg (" + One(bankHigh - bankLow) + "), the sideslip between " + One(slipLow) + " and " + One(slipHigh) + ", the nose between " + One(noseLow) + " and " + One(noseHigh) + "; turning at " + One(round / seconds) +
                        " deg/s with " + One(load / seconds) + " g, angle of attack " + One(alpha / seconds) + ", " + One(off / seconds) + " deg off the aim, sinking by " + One((height - GlobalPositionExtensions.GlobalY(aircraft.transform.position)) / seconds) + " m/s; most sideslip in all " + One(most) + ", ailerons " + (known ? "known: " + One((float)ailerons.GetType().GetProperty("A").GetValue(ailerons, null)) : "not known yet") + "; " + Health());
                    Call("SaveRecording");
                    SetF("AimDir", Toward(Vector3.ProjectOnPlane(aircraft.cockpit.xform.forward, Vector3.up).normalized, 5f, 0f));
                    yield return Wait(1.2f);        // the records are named by the second
                }
            }
            towed = false;
            Msg("health at the end: " + Health());
            Check(assistOff ? !AssistIsOn : AssistIsOn || !aircraft.GetControlsFilter().HasFlightAssist(), "the flight assist is still " + (assistOff ? "off" : "as it was"));
            Msg("end of the turns; mod errors: " + F("errorCount"));
        }
    }
}
