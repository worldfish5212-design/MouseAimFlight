// MafProbeGuard - the key that switches the ground avoidance off and on (run-ingame.ps1 -Guard): what it says, when it stays as it
// was, and what the aircraft does with the aim on the water: pulled out with it, flown into it without.
using System;
using System.Collections;
using System.Globalization;
using UnityEngine;

namespace MafProbe
{
    public sealed partial class MafProbePlugin
    {
        private bool guardCheck;

        private bool GuardOn { get { return (bool)F("guardOn"); } }
        private float Urgency { get { object o = F("lastOut"); return (float)o.GetType().GetField("GroundUrgency").GetValue(o); } }

        private float LimitedTo { get { object o = F("lastOut"); return (float)o.GetType().GetField("BankLimit").GetValue(o); } }

        /// <summary>A value of the instructor's settings as the last step of the flight had it.</summary>
        private object Flown(string name) { object p = F("prm"); return p.GetType().GetField(name).GetValue(p); }

        private string GuardTold { get { return "guard " + (GuardOn ? "on" : "off") + ", flown with GroundAvoidance " + Flown("GroundAvoidance") + " and WingtipClearance " + Flown("WingtipClearance") + ", \"" + SceneSingleton<AircraftActionsReport>.i.CurrentText.ToString().Replace("\n", " / ") + "\""; } }

        /// <summary>The key is pressed once: what is on afterwards, and what the game's message line says.</summary>
        private IEnumerator PressGuard(string when, bool on, string says)
        {
            simKey = KeyCode.P;
            yield return Wait(0.3f);
            string told = SceneSingleton<AircraftActionsReport>.i.CurrentText.ToString();
            Check(simKey == KeyCode.None && GuardOn == on && told.Contains(says), when + ": " + GuardTold);
            simKey = KeyCode.None;
        }

        /// <summary>The flight as it is flown now: with the guard or without, and how high the lower wing tip is kept.</summary>
        private void CheckFlown(string when, bool guard, bool tips)
        {
            float set = (float)Cfg("WingtipClearance").BoxedValue;
            Check((bool)Flown("GroundAvoidance") == guard && Mathf.Abs((float)Flown("WingtipClearance") - (tips ? set : 0f)) < 0.01f, when + ": " + GuardTold);
        }

        /// <summary>
        /// From that height down with the aim left so far below the horizon, until it has been down at its 5 m for 15 s. What counts: that the
        /// nose is taken off the water in time, and that it stays there.
        /// </summary>
        private IEnumerator GuardDive(float below, float from)
        {
            float foot = aircraft.definition.spawnOffset.y, open, clear = (float)Cfg("GroundClearance").BoxedValue;
            Refuel();
            Vector3 course = SeaCourse(Vector3.ProjectOnPlane(aircraft.cockpit.xform.forward, Vector3.up).normalized, out open);
            // (it goes up and down there at 8 deg)
            IEnumerator w = Level(foot + from, 10f / Mathf.Max(speed, 40f), Mathf.Min(150f, 15f + Mathf.Abs(SeaHeight - from) / (0.12f * Mathf.Max(speed, 40f))), false, course);
            while (w.MoveNext()) yield return w.Current;
            course = Vector3.ProjectOnPlane(aircraft.cockpit.xform.forward, Vector3.up).normalized;
            float began = Time.time, there = -1f, low = float.MaxValue, lateLow = float.MaxValue, lateHigh = float.MinValue, taken = -1f, path = 0f, most = 0f, started = SeaHeight, lastClimb = aircraft.CockpitRB().linearVelocity.y, lastTime = Time.fixedTime, g = 1f;
            while (aircraft != null && !aircraft.disabled && Time.time < began + 120f && (there < 0f || Time.time < there + 25f))
            {
                SetF("AimDir", Toward(course, -below, 0f));
                yield return null;
                if (aircraft == null || aircraft.disabled) break;
                float h = SeaHeight;
                Vector3 v = aircraft.CockpitRB().linearVelocity;
                if (Time.fixedTime > lastTime + 0.05f)
                {
                    g = Mathf.Lerp(g, 1f + (v.y - lastClimb) / (Time.fixedTime - lastTime) / 9.81f, 0.5f);
                    lastClimb = v.y;
                    lastTime = Time.fixedTime;
                }
                low = Mathf.Min(low, h);
                most = Mathf.Max(most, g);
                if (taken < 0f && Urgency > 0.15f) { taken = h; path = Mathf.Asin(v.normalized.y) * Mathf.Rad2Deg; }
                if (there < 0f && h < clear + 1.5f) there = Time.time;
                if (there < 0f || Time.time < there + 10f) continue;
                lateLow = Mathf.Min(lateLow, h);
                lateHigh = Mathf.Max(lateHigh, h);
            }
            Call("SaveRecording");
            yield return Wait(1.2f);
            bool whole = aircraft != null && !aircraft.disabled && Health().Contains("detached=0");
            Check(whole && there >= 0f && low > 2f && lateLow > clear - 1.5f && lateHigh < clear + 1.5f, "the aim left " + One(below) + " deg below the horizon from " + started.ToString("0") + " m, t " + One(began) + ", " + speed.ToString("0") + " m/s: the nose taken off it at " +
                taken.ToString("0") + " m, in a dive of " + One(-path) + " deg, with up to " + One(most) + " g; down " + (there < 0f ? "never" : "after " + One(there - began) + " s") + ", the lowest at " + One(low) + " m, in the last 15 s between " + One(lateLow) + " and " + One(lateHigh) + " m; " + Health());
            SetF("AimDir", Toward(Vector3.ProjectOnPlane(aircraft.cockpit.xform.forward, Vector3.up).normalized, 10f, 0f));
            yield return Wait(2f);
        }

        /// <summary>Is there nothing but water, or ground below that height, on the straight way there?</summary>
        private bool FreeWay(Vector3 to, float above)
        {
            Vector3 start = aircraft.transform.position, way = Vector3.ProjectOnPlane(to - start, Vector3.up);
            for (float d = 0f; d < way.magnitude; d += 150f)
            {
                Vector3 p = start + way.normalized * d;
                p.y = Datum.LocalSeaY + 4000f;
                if (Physics.Linecast(p, p + Vector3.down * (4000f - above), PhysicsLayers.StaticsMask)) return false;
            }
            return true;
        }

        /// <summary>
        /// Into a ship, or where there is none into a place on the water, with the guard switched off: nothing may take the nose off it. The
        /// pilot keeps the aim as far above the target as the nose stands above the flight path. This is the aircraft's last flight.
        /// </summary>
        private IEnumerator GuardRam(float from, float slope)
        {
            Ship ship = null;
            float near = 60000f, foot = aircraft.definition.spawnOffset.y, open;
            foreach (Ship s in UnityEngine.Object.FindObjectsByType<Ship>(FindObjectsSortMode.None))
            {
                if (s == null || s.disabled) continue;
                float d = Vector3.Distance(s.transform.position, aircraft.transform.position);
                if (d < near && FreeWay(s.transform.position, from - 100f)) { near = d; ship = s; }
            }
            Msg("the target: " + (ship != null ? ship.name + ", " + (near / 1000f).ToString("0.0", CultureInfo.InvariantCulture) + " km off" : "a place on the water"));
            Vector3 course = SeaCourse(Vector3.ProjectOnPlane(aircraft.cockpit.xform.forward, Vector3.up).normalized, out open), spot = aircraft.transform.position - Datum.origin.position + course * 8000f;
            spot.y = Datum.LocalSeaY - Datum.origin.position.y;
            Func<Vector3> target = () => ship != null ? ship.transform.position + Vector3.up * 6f : Datum.origin.position + spot;
            // (a drone does not reach every speed asked for)
            float run = from / Mathf.Tan(slope * Mathf.Deg2Rad) + 3f * speed, until = Time.time + 150f + near / (0.8f * Mathf.Min(speed, aircraft.CockpitRB().linearVelocity.magnitude));
            Refuel();
            Time.timeScale = 3f;
            // there at that height, the aim 15 deg to the side at most
            while (aircraft != null && !aircraft.disabled && Time.time < until)
            {
                Vector3 to = Vector3.ProjectOnPlane(target() - aircraft.transform.position, Vector3.up), ahead = Vector3.ProjectOnPlane(aircraft.cockpit.xform.forward, Vector3.up).normalized;
                float aside = Vector3.SignedAngle(ahead, to, Vector3.up);
                if (to.magnitude < run && Mathf.Abs(aside) < 5f) break;
                // too near to turn to it: away from it first
                if (to.magnitude < run + 1500f && Mathf.Abs(aside) > 20f) aside = -Mathf.Sign(aside) * 0.01f;
                IEnumerator w = Level(foot + from, 0.05f, 0.5f, false, Quaternion.AngleAxis(Mathf.Clamp(aside, -15f, 15f), Vector3.up) * ahead);
                while (w.MoveNext()) yield return w.Current;
            }
            Time.timeScale = 1f;
            if (aircraft == null || aircraft.disabled) { Check(false, "lost on the way to the target"); yield break; }
            IEnumerator calm = Level(foot + from, 0.05f, 2f, false, Vector3.ProjectOnPlane(target() - aircraft.transform.position, Vector3.up).normalized);
            while (calm.MoveNext()) yield return calm.Current;
            IEnumerator k = PressGuard("the key before the run", false, "<b>Off</b>");
            while (k.MoveNext()) yield return k.Current;
            float began = Time.time, high = SeaHeight, most = 0f, lead = float.NaN, last = float.MaxValue, lastHeight = 0f, fast = 0f, tips = 0f, aim = 0f;
            bool saved = false;
            Vector3 flat = course;
            while (aircraft != null && !aircraft.disabled && Time.time < began + 90f)
            {
                Vector3 to = target() - aircraft.transform.position, v = aircraft.CockpitRB().linearVelocity;
                float climb = Mathf.Asin(Mathf.Clamp(v.normalized.y, -1f, 1f)) * Mathf.Rad2Deg, above = Mathf.Asin(Mathf.Clamp(aircraft.cockpit.xform.forward.y, -1f, 1f)) * Mathf.Rad2Deg - climb;
                lead = float.IsNaN(lead) ? above : Mathf.Lerp(lead, above, Time.deltaTime);
                last = Mathf.Min(last, to.magnitude);
                lastHeight = SeaHeight;
                fast = v.magnitude;
                // (nobody moves the mouse any more in the last quarter of a second)
                if (to.magnitude > 0.25f * fast) { flat = Vector3.ProjectOnPlane(to, Vector3.up).normalized; aim = Mathf.Asin(to.normalized.y) * Mathf.Rad2Deg + lead; }
                else if (!saved) { Call("SaveRecording"); saved = true; }
                SetF("AimDir", Toward(flat, aim, 0f));
                most = Mathf.Max(most, Urgency);
                // (saving the record writes the settings over the values of the last step)
                if (!saved) tips = Mathf.Max(tips, (float)Flown("WingtipClearance"));
                tips = Mathf.Max(tips, LimitedTo);
                if (Vector3.Dot(to, v) < 0f && to.magnitude > 300f) break;      // past it
                yield return null;
            }
            bool lost = aircraft == null || aircraft.disabled;
            if (!saved && !lost) Call("SaveRecording");
            Check(lost && most == 0f && tips == 0f && last < (ship != null ? 150f : 40f), "into " + (ship != null ? ship.name : "the water") + " from " + high.ToString("0") + " m with the guard switched off, t " + One(began) + ", " + fast.ToString("0") + " m/s: " +
                (lost ? "it is down " + One(Time.time - began) + " s later, " : "STILL FLYING, ") + One(last) + " m from the middle of the target, last seen " + One(lastHeight) + " m above the sea; the guard at work " + most.ToString("0.00", CultureInfo.InvariantCulture) + ", bank limit " + (tips > 0f ? "ON" : "off"));
            yield return Wait(1f);
        }

        private IEnumerator GuardScenario(CameraStateManager cam)
        {
            bool rotorcraft = LayoutStart();
            yield return Wait(2f);
            IEnumerator k;
            Check(GuardOn, "with a new aircraft: " + GuardTold);
            if (rotorcraft)
            {
                k = PressGuard("a helicopter", true, "not for helicopters");
                while (k.MoveNext()) yield return k.Current;
                Msg("end of the guard's checks; mod errors: " + F("errorCount"));
                yield break;
            }
            keepSpeed = true;
            CheckFlown("on", true, true);
            k = PressGuard("the key, in the cockpit", false, "<b>Off</b>");
            while (k.MoveNext()) yield return k.Current;
            CheckFlown("off, gear up", false, false);
            k = PressGuard("and again", true, "<b>On</b>");
            while (k.MoveNext()) yield return k.Current;
            CheckFlown("on again", true, true);
            SetF("InstructorOn", false);
            yield return Wait(0.3f);
            k = PressGuard("with the game's own controls", true, "with mouse aim only");
            while (k.MoveNext()) yield return k.Current;
            SetF("AimDir", Vector3.ProjectOnPlane(aircraft.cockpit.xform.forward, Vector3.up).normalized);
            SetF("InstructorOn", true);
            Call("EnterWtView", cam, aircraft);
            yield return Wait(1f);
            k = PressGuard("in the F5 view", false, "<b>Off</b>");
            while (k.MoveNext()) yield return k.Current;
            SetCfg("ShowStatus", "true");
            yield return Wait(0.5f);
            yield return Shot("guard_off");
            aircraft.SetGear(true);
            yield return Wait(1f);
            CheckFlown("off, gear down", false, true);
            aircraft.SetGear(false);
            yield return Wait(1f);
            CheckFlown("off, gear up again", false, false);
            simKey = KeyCode.F11;
            yield return Wait(1f);
            CheckFlown("off, and the HUD layout editor open", true, true);
            simKey = KeyCode.F11;
            yield return Wait(1f);
            CheckFlown("... and closed", false, false);
            SetCfg("ShowStatus", "false");
            SetCfg("GroundAvoidance", "false");
            yield return Wait(0.3f);
            CheckFlown("the setting switched off in flight", false, false);
            k = PressGuard("the key with the setting off", true, "<b>On</b>");
            while (k.MoveNext()) yield return k.Current;
            SetF("Current", null);
            yield return Wait(0.3f);
            CheckFlown("a new aircraft with the setting off", false, false);
            SetCfg("GroundAvoidance", "true");
            yield return Wait(0.3f);
            CheckFlown("the setting switched on in flight", true, true);
            k = PressGuard("the key once more", false, "<b>Off</b>");
            while (k.MoveNext()) yield return k.Current;
            SetF("Current", null);
            yield return Wait(0.3f);
            CheckFlown("a new aircraft", true, true);

            SetF("InstructorOn", true);
            foreach (float[] dive in new float[][] { new float[] { 30f, 1500f }, new float[] { 10f, 400f }, new float[] { 3f, 100f } })
            {
                if (aircraft == null || aircraft.disabled) yield break;
                k = GuardDive(dive[0], dive[1]);
                while (k.MoveNext()) yield return k.Current;
            }
            k = GuardRam(300f, 10f);
            while (k.MoveNext()) yield return k.Current;
            Msg("end of the guard's checks; mod errors: " + F("errorCount"));
        }
    }
}
