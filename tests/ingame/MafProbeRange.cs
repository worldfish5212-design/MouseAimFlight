// MafProbe - the weapon ranges on the classic HUD of the F5 view against those on the cockpit's HUD (run-ingame.ps1 -Ranges).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using NuclearOption.Networking;
using NuclearOption.PhysicalHUD;
using NuclearOption.SavedMission;
using UnityEngine;

namespace MafProbe
{
    public sealed partial class MafProbePlugin
    {
        private bool rangeCheck;
        private readonly List<Aircraft> heldTargets = new List<Aircraft>();     // targets that fly straight on beside the player, always as far away
        private Vector3 heldWay;
        private WeaponStation rangeStation;                                     // one of the aircraft's own, with each weapon of the game in turn
        private float trackedAt;

        private void HoldTargets()
        {
            if (heldTargets.Count == 0 || aircraft == null) return;
            foreach (Aircraft a in heldTargets)
            {
                if (a == null || a.disabled) continue;
                HashSet<Rigidbody> bodies = new HashSet<Rigidbody>();
                foreach (UnitPart p in a.partLookup)
                    if (p != null && p.rb != null && bodies.Add(p.rb))
                    {
                        p.rb.linearVelocity = heldWay;
                        p.rb.angularVelocity = Vector3.zero;
                    }
            }
            // and the player's side keeps them in sight
            if (Time.time < trackedAt + 1f) return;
            trackedAt = Time.time;
            foreach (Aircraft a in heldTargets) Track(a);
            foreach (Unit u in aircraft.weaponManager.GetTargetList()) Track(u);
        }

        private void Track(Unit u)
        {
            if (u != null && !u.disabled && u.NetworkHQ != aircraft.NetworkHQ) aircraft.NetworkHQ.CmdUpdateTrackingInfo(u.persistentID);
        }

        /// <summary>What a weapon display of the game says about the range.</summary>
        private sealed class Ranges
        {
            public string Kind = "none";        // Missile, LaserGuided, Bombing ... (the same names on both HUDs)
            public bool Classic, Shown;         // (Shown: with targets and ammunition)
            public float Max = float.NaN, Nez = float.NaN, Min = float.NaN, Far = float.NaN, Near = float.NaN;
            public string Text = "";
        }

        private static float Value(object of, string field)
        {
            FieldInfo f = AccessTools.Field(of.GetType(), field);
            return f != null ? Convert.ToSingle(f.GetValue(of)) : float.NaN;
        }

        private static string TextOf(object of, string field)
        {
            FieldInfo f = AccessTools.Field(of.GetType(), field);
            TMPro.TMP_Text t = f != null ? f.GetValue(of) as TMPro.TMP_Text : null;
            return t != null && t.isActiveAndEnabled && !string.IsNullOrEmpty(t.text) ? " [" + t.text.Replace("\n", "").Trim() + "]" : "";
        }

        private static Ranges ReadRanges()
        {
            Ranges r = new Ranges();
            HUDWeaponState ws = AccessTools.Field(typeof(CombatHUD), "weaponState").GetValue(SceneSingleton<CombatHUD>.i) as HUDWeaponState;
            if (ws == null) return r;
            r.Classic = !(ws is PhysicalHUDWeaponState);
            r.Kind = ws.GetType().Name.Replace("PhysicalHUD", "").Replace("HUD", "").Replace("State", "");
            r.Shown = AccessTools.Field(ws.GetType(), "hidden") == null || Value(ws, "hidden") == 0f;
            // (for the laser-guided ones the number on show: it follows the range by 1 km/s at most)
            r.Max = Value(ws, r.Kind == "LaserGuided" ? "maxRangeSmoothed" : "maxRange");
            r.Nez = Value(ws, "noEscapeRange");
            r.Min = Value(ws, "minRange");
            r.Far = r.Kind == "LaserGuided" ? Value(ws, "targetDist") : Value(ws, "maxTargetDist");
            r.Near = Value(ws, "minTargetDist");
            foreach (string t in new string[] { "maxRangeText", "noEscapeRangeText", "minRangeText", "hint" }) r.Text += TextOf(ws, t);
            return r;
        }

        /// <summary>The game's own formula for this weapon, for the farthest of the targets where it really is - or taken to be at sea level.</summary>
        private bool RangeNow(WeaponInfo info, string kind, bool seaLevel, out float max, out float nez, out float dist)
        {
            max = nez = dist = 0f;
            Missile m = info.weaponPrefab != null ? info.weaponPrefab.GetComponent<Missile>() : null;
            List<Unit> targets = aircraft.weaponManager.GetTargetList();
            if (m == null || targets.Count == 0) return false;
            GlobalPosition own = GlobalPositionExtensions.GlobalPosition(aircraft), far = own;
            float fastest = 0f;
            foreach (Unit u in targets)
            {
                GlobalPosition at;
                if (u == null || !aircraft.NetworkHQ.TryGetKnownPosition(u, out at)) continue;
                float d = FastMath.Distance(at, own);
                if (d > dist) { dist = d; far = at; }
                fastest = Mathf.Max(fastest, u.speed);
                if (kind == "LaserGuided") { fastest = 0f; break; }        // (that one looks at the first target only, and not at its speed)
            }
            if (dist <= 0f) return false;
            max = m.CalcRange(aircraft.speed, own.y, seaLevel ? 0f : far.y, dist, fastest, out nez);
            return true;
        }

        private void ShowWeapon(WeaponInfo info)
        {
            rangeStation.WeaponInfo = info;
            SceneSingleton<CombatHUD>.i.ShowWeaponStation(rangeStation);
        }

        /// <summary>Least and most of what was right since a weapon is on show: the game works the ranges out once a second, and its formula goes in steps.</summary>
        private sealed class Span
        {
            public float Least = float.MaxValue, Most = float.MinValue;
            public void Add(float v) { Least = Mathf.Min(Least, v); Most = Mathf.Max(Most, v); }
            public bool Has(float v) { return v >= Least - 1f - 0.004f * Mathf.Abs(Least) && v <= Most + 1f + 0.004f * Mathf.Abs(Most); }
            public float Off(float v) { return Has(v) ? 0f : v / Mathf.Max(1f, 0.5f * (Least + Most)) - 1f; }
        }

        private sealed class Measured
        {
            public Ranges R;
            public Span Max = new Span(), Nez = new Span();
            public float SeaMax, SeaNez, Dist;      // with the target at sea level, for comparison
            public int Frames, WrongAtOnce, WrongLater;     // in the first second, and after it
            public float WorstAtOnce;
            /// <summary>In every frame, from the first one after the change on.</summary>
            public bool Right { get { return Frames > 0 && WrongAtOnce == 0 && WrongLater == 0; } }
        }

        /// <summary>Looks at the ranges in every frame for that long, from this frame on.</summary>
        private IEnumerator Watch(WeaponInfo info, float seconds, Measured m)
        {
            float from = Time.time;
            while (true)
            {
                m.R = ReadRanges();
                float max, nez;
                if (float.IsNaN(m.R.Max) || !RangeNow(info, m.R.Kind, false, out max, out nez, out m.Dist)) yield break;
                if (!m.R.Shown)
                {
                    if (Time.time >= from + seconds) break;
                    yield return null;
                    continue;
                }
                m.Max.Add(max);
                m.Nez.Add(nez);
                bool ok = m.Max.Has(m.R.Max) && (float.IsNaN(m.R.Nez) || m.Nez.Has(m.R.Nez));
                m.Frames++;
                if (!ok && Time.time < from + 1.1f)
                {
                    m.WrongAtOnce++;
                    if (Mathf.Abs(m.Max.Off(m.R.Max)) > Mathf.Abs(m.WorstAtOnce)) m.WorstAtOnce = m.Max.Off(m.R.Max);
                }
                else if (!ok) m.WrongLater++;
                if (Time.time >= from + seconds) break;
                yield return null;
            }
            float d;
            RangeNow(info, m.R.Kind, true, out m.SeaMax, out m.SeaNez, out d);
        }

        private static string Km(float m) { return float.IsNaN(m) ? "-" : (m * 0.001f).ToString("0.00", CultureInfo.InvariantCulture); }
        private static string Percent(float v) { return (v * 100f).ToString("+0;-0;0", CultureInfo.InvariantCulture) + "%"; }

        private string Report(Measured m)
        {
            return m.R.Kind + (m.R.Classic ? " (classic)" : " (cockpit)") + " max=" + Km(m.R.Max) + " nez=" + Km(m.R.Nez) + " km, right is max=" + Km(0.5f * (m.Max.Least + m.Max.Most)) + " nez=" + Km(0.5f * (m.Nez.Least + m.Nez.Most)) +
                   " km (target at sea level: " + Km(m.SeaMax) + " / " + Km(m.SeaNez) + "), target " + Km(m.Dist) + " km off, HUD has " + Km(m.R.Far) +
                   "; wrong in " + m.WrongAtOnce + " of the first frames" + (m.WrongAtOnce > 0 ? " (by " + Percent(m.WorstAtOnce) + ")" : "") + " and " + m.WrongLater + " later ones of " + m.Frames + ";" + m.R.Text;
        }

        private void Select(params Unit[] units)
        {
            CombatHUD ch = SceneSingleton<CombatHUD>.i;
            ch.DeselectAll(false);
            foreach (Unit u in units)
            {
                if (u.NetworkHQ != aircraft.NetworkHQ) aircraft.NetworkHQ.CmdUpdateTrackingInfo(u.persistentID);
                ch.SelectUnit(u);
            }
        }

        private Aircraft SpawnTarget(string prefab, float north, float east, float height, FactionHQ side, string name)
        {
            AircraftDefinition def = null;
            foreach (AircraftDefinition d in Resources.FindObjectsOfTypeAll<AircraftDefinition>()) if (d != null && d.unitPrefab != null && d.unitPrefab.name == prefab) def = d;
            if (def == null) { Msg("FAIL: no aircraft " + prefab + " for a target"); return null; }
            Vector3 ahead = Vector3.ProjectOnPlane(aircraft.cockpit.xform.forward, Vector3.up).normalized, right = Vector3.Cross(Vector3.up, ahead);
            GlobalPosition at = GlobalPositionExtensions.ToGlobalPosition(aircraft.transform.position + ahead * north + right * east);
            at = new GlobalPosition(at.x, height, at.z);
            return NetworkSceneSingleton<Spawner>.i.SpawnAircraft(null, def.unitPrefab, new Loadout(), 0.6f, default(LiveryKey), at, Quaternion.LookRotation(ahead), heldWay, null, side, name, 1f, 1f);
        }

        /// <summary>Which aircraft can carry each weapon, by their codes.</summary>
        private static Dictionary<WeaponInfo, string> Carriers()
        {
            Dictionary<WeaponInfo, string> by = new Dictionary<WeaponInfo, string>();
            foreach (AircraftDefinition d in Resources.FindObjectsOfTypeAll<AircraftDefinition>())
            {
                Aircraft a = d != null && d.unitPrefab != null ? d.unitPrefab.GetComponent<Aircraft>() : null;
                if (a == null || a.weaponManager == null || a.weaponManager.hardpointSets == null) continue;
                HashSet<WeaponInfo> seen = new HashSet<WeaponInfo>();
                foreach (HardpointSet set in a.weaponManager.hardpointSets)
                    foreach (WeaponMount m in set.weaponOptions)
                        if (m != null && m.info != null && seen.Add(m.info)) by[m.info] = (by.ContainsKey(m.info) ? by[m.info] + " " : "") + d.code;
            }
            return by;
        }

        private static string Marks(WeaponInfo w)
        {
            string s = "";
            foreach (string f in new string[] { "missile", "glideBomb", "laserGuided", "bomb", "boresight", "gun", "cargo", "troops", "sling", "nuclear", "overHorizon", "jammer", "energy" })
                if ((bool)AccessTools.Field(typeof(WeaponInfo), f).GetValue(w)) s += (s.Length > 0 ? "+" : "") + f;
            return s.Length > 0 ? s : "-";
        }

        private IEnumerator RangeScenario(CameraStateManager cam)
        {
            Vector3 ahead = Vector3.ProjectOnPlane(aircraft.cockpit.xform.forward, Vector3.up).normalized;
            try { aircraft.SetGear(false); } catch (Exception x) { Msg("SetGear failed: " + x.Message); }
            SetF("AimDir", ahead);
            SetF("LookDir", ahead);
            SetF("InstructorOn", true);
            keepSpeed = true;
            yield return Wait(6f);
            heldWay = Vector3.ProjectOnPlane(aircraft.CockpitRB().linearVelocity, Vector3.up);
            FactionHQ enemy = null;
            foreach (FactionHQ h in FactionRegistry.GetSortedHQs()) if (h != aircraft.NetworkHQ) enemy = h;
            Aircraft high = SpawnTarget("CargoJet1", 25000f, 3000f, 10000f, enemy, "MAFHIGH"), low = SpawnTarget("CargoJet1", 14000f, -2500f, 900f, enemy, "MAFLOW");
            if (high == null || low == null) yield break;
            heldTargets.Add(high);
            heldTargets.Add(low);
            yield return Wait(2f);
            foreach (WeaponStation s in aircraft.weaponStations) if (rangeStation == null && s != null && s.WeaponInfo != null && s.Ammo > 0 && !s.HasTurret()) rangeStation = s;
            if (rangeStation == null) { Msg("FAIL: the aircraft has no weapon station to use"); yield break; }
            WeaponInfo own = rangeStation.WeaponInfo;

            // ---- every weapon of the game
            Dictionary<WeaponInfo, string> carriers = Carriers();
            List<WeaponInfo> all = new List<WeaponInfo>();
            foreach (WeaponInfo w in Resources.FindObjectsOfTypeAll<WeaponInfo>()) if (w != null && w.weaponPrefab != null) all.Add(w);
            all.Sort((a, b) => string.CompareOrdinal(a.weaponName + a.name, b.weaponName + b.name));
            Msg("weapons: " + all.Count + "; targets: " + Km(FastMath.Distance(high.transform.position, aircraft.transform.position)) + " km off at 10 km, " +
                Km(FastMath.Distance(low.transform.position, aircraft.transform.position)) + " km off at 900 m; the aircraft at " + GlobalPositionExtensions.GlobalY(aircraft.transform.position).ToString("0") + " m, " + aircraft.speed.ToString("0") + " m/s");
            Select(high);
            yield return Wait(0.5f);
            Msg("target list: " + aircraft.weaponManager.GetTargetList().Count + ", " + State("cockpit"));
            Dictionary<WeaponInfo, Measured> inCockpit = new Dictionary<WeaponInfo, Measured>(), inF5 = new Dictionary<WeaponInfo, Measured>();
            IEnumerator e;
            foreach (bool f5 in new bool[] { false, true })
            {
                if (f5)
                {
                    Call("EnterWtView", cam, aircraft);
                    yield return Wait(1f);
                    Msg(State("F5"));
                }
                foreach (WeaponInfo w in all)
                {
                    Measured m = new Measured();
                    ShowWeapon(w);
                    e = Watch(w, 0.25f, m);
                    while (e.MoveNext()) yield return e.Current;
                    (f5 ? inF5 : inCockpit)[w] = m;
                }
            }
            int differ = 0, other = 0, compared = 0;
            string rest = "";
            foreach (WeaponInfo w in all)
            {
                Measured c = inCockpit[w], f = inF5[w];
                string name = w.weaponName + " (" + w.name + "; " + Marks(w) + "; " + (carriers.ContainsKey(w) ? carriers[w] : "no aircraft carries it") + ")";
                if (c.R.Kind != f.R.Kind)
                {
                    other++;
                    Check(false, "another display for " + name + ": cockpit " + c.R.Kind + c.R.Text + ", F5 " + f.R.Kind + f.R.Text);
                }
                if (float.IsNaN(c.R.Max) && float.IsNaN(f.R.Max)) { rest += " " + w.weaponName + "=" + c.R.Kind + (c.R.Kind == f.R.Kind ? "" : "/" + f.R.Kind) + ","; continue; }
                compared++;
                if (!float.IsNaN(c.R.Max)) Check(c.Right, "cockpit, " + name + ": " + Report(c));
                if (!float.IsNaN(f.R.Max)) Check(f.Right, "F5, " + name + ": " + Report(f));
                if (float.IsNaN(c.R.Max) || float.IsNaN(f.R.Max)) { differ++; continue; }
                float off = f.R.Max / c.R.Max - 1f, offNez = float.IsNaN(c.R.Nez) || float.IsNaN(f.R.Nez) ? 0f : f.R.Nez / Mathf.Max(1f, c.R.Nez) - 1f;
                // (the cockpit was looked at half a minute earlier, and the right range has changed since then: the aircraft flies on)
                float moved = (f.Max.Least + f.Max.Most) / Mathf.Max(1f, c.Max.Least + c.Max.Most) - 1f, movedNez = float.IsNaN(c.R.Nez) || float.IsNaN(f.R.Nez) ? 0f : (f.Nez.Least + f.Nez.Most) / Mathf.Max(1f, c.Nez.Least + c.Nez.Most) - 1f;
                bool same = Mathf.Abs(off - moved) < 0.03f && Mathf.Abs(offNez - movedNez) < 0.05f;
                if (!same) differ++;
                Check(same, "both views, " + name + ": max " + Km(c.R.Max) + " km in the cockpit, " + Km(f.R.Max) + " km in F5 (" + Percent(off) + "), nez " + Km(c.R.Nez) + " and " + Km(f.R.Nez) + " km (" + Percent(offNez) + "); the right ones have changed by " + Percent(moved) + " and " + Percent(movedNez) + " in between");
            }
            Msg("the same display without a range in both views:" + rest);
            Check(compared > 20 && differ == 0 && other == 0, "of " + compared + " weapons with a range " + differ + " have another one in F5; " + other + " of all " + all.Count + " weapons get another display there");

            // ---- more targets, and the moment of a change, with a few weapons
            Unit ship = null;
            float near = float.MaxValue;
            foreach (Ship s in UnityEngine.Object.FindObjectsByType<Ship>(FindObjectsSortMode.None))
            {
                float d = s != null && !s.disabled && s.NetworkHQ != aircraft.NetworkHQ ? Vector3.Distance(s.transform.position, aircraft.transform.position) : float.MaxValue;
                if (d < near) { near = d; ship = s; }
            }
            if (ship != null) Track(ship);
            Msg("ship: " + (ship != null ? ship.name + ", " + Km(near) + " km off" : "none"));
            WeaponInfo air = null, rocket = null, glide = null;
            foreach (WeaponInfo w in all)
            {
                if (!carriers.ContainsKey(w)) continue;
                if (w.missile && (air == null || w.weaponName.StartsWith("AAM-29"))) air = w;
                if (w.laserGuided) rocket = w;
                if (w.glideBomb) glide = w;
            }
            foreach (WeaponInfo w in new WeaponInfo[] { air, rocket, glide })
            {
                if (w == null) { Msg("FAIL: a kind of weapon is missing"); continue; }
                foreach (int set in w == air ? new int[] { 0, 1, 2, 3 } : w == rocket ? new int[] { 0, 2, 3 } : new int[] { 0 })
                {
                    if (set == 1 && ship == null) continue;
                    string with = set == 0 ? "the high one" : set == 1 ? "the ship" : set == 2 ? "the high one, then the low one" : "the low one, then the high one";
                    if (set == 0) Select(high);
                    else if (set == 1) Select(ship);
                    else if (set == 2) Select(high, low);
                    else Select(low, high);
                    foreach (bool f5 in new bool[] { true, false })
                    {
                        // from the other view into this one
                        if (f5) { Call("ExitWtView", cam, F("returnState")); yield return Wait(0.2f); ShowWeapon(w); yield return Wait(0.3f); Call("EnterWtView", cam, aircraft); }
                        else Call("ExitWtView", cam, F("returnState"));
                        // the view changes in the next LateUpdate; the HUD with it
                        float until = Time.time + 1f;
                        while (ReadRanges().Classic != f5 && Time.time < until) yield return null;
                        Measured m = new Measured();
                        e = Watch(w, 1.5f, m);
                        while (e.MoveNext()) yield return e.Current;
                        if (float.IsNaN(m.R.Max)) { Check(false, "no range for " + w.weaponName + " in " + (f5 ? "F5" : "the cockpit") + ": " + m.R.Kind); continue; }
                        Check(m.Right, "into " + (f5 ? "F5" : "the cockpit") + " with " + w.weaponName + " and " + with + ": " + Report(m));
                    }
                }
                // in F5 nothing is selected, then the high one
                Call("EnterWtView", cam, aircraft);
                SceneSingleton<CombatHUD>.i.DeselectAll(false);
                yield return Wait(1.3f);
                Ranges none = ReadRanges();
                Select(high);
                Measured first = new Measured();
                e = Watch(w, 0.6f, first);
                while (e.MoveNext()) yield return e.Current;
                Check(!none.Shown && none.Text.Length == 0 && first.Right, "F5, " + w.weaponName + " with nothing selected:" + (none.Text.Length == 0 ? " no range shown" : none.Text) + "; then the high one: " + Report(first));
                yield return Shot("f5_" + w.shortName);
                Call("ExitWtView", cam, F("returnState"));
                yield return Wait(0.8f);
                yield return Shot("cockpit_" + w.shortName);
            }
            ShowWeapon(own);

            // ---- the aircraft's own weapons by the game's own key
            WeaponManager wm = aircraft.weaponManager;
            Call("EnterWtView", cam, aircraft);
            yield return Wait(0.5f);
            string stations = "";
            bool right = true;
            for (int i = 0; i < aircraft.weaponStations.Count; i++)
            {
                wm.NextWeaponStation();
                Measured m = new Measured();
                e = Watch(wm.currentWeaponStation.WeaponInfo, 0.2f, m);
                while (e.MoveNext()) yield return e.Current;
                stations += " | " + wm.currentWeaponStation.WeaponInfo.shortName + " " + m.R.Kind + m.R.Text;
                if (float.IsNaN(m.R.Max) || m.Frames == 0) continue;
                if (!m.Right) { right = false; Msg("   " + Report(m)); }
            }
            Check(right, "F5, the aircraft's own weapons one after the other:" + stations);
            Call("ExitWtView", cam, F("returnState"));
            yield return Wait(0.5f);
            Msg(State("end of the range checks"));
            Msg("health at the end: " + Health() + "; targets " + (high == null || high.disabled ? "high one GONE" : "high one at " + GlobalPositionExtensions.GlobalY(high.transform.position).ToString("0") + " m") +
                (low == null || low.disabled ? ", low one GONE" : ", low one at " + GlobalPositionExtensions.GlobalY(low.transform.position).ToString("0") + " m"));
            heldTargets.Clear();
            SetF("InstructorOn", false);
        }
    }
}
