using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using MouseAimFlight;
using UnityEngine;

/// <summary>
/// Ground avoidance low over the ground. Up to 1.5.4 it let the nose target run after the nose and asked for up to 8 deg of climb as
/// soon as the aircraft was below 5 m: with the aim left on the horizon a KR-67 at 170 m/s went up and down between 4 and 8 m every
/// five seconds (tests/ingame, -Skim), an FS-20 between 3 and 10 m until it touched the sea. And with the aim a hair below the
/// horizon, where it meets the ground within 3 km when one is as low as that, it did nothing at all: that was taken for an attack.
/// Now it always helps while it is on, and for an attack the player switches it off (GroundAvoidanceKey).
/// </summary>
internal static class GroundGuardTests
{
    private sealed class Craft
    {
        public string Name;
        public float Speed;
        public Func<AgileModel> Make;
    }

    private sealed class Case
    {
        public float From = 40f, Path, Seconds = 45f;
        public Func<float, float> Aim = t => 0f;            // deg above the horizon
        public Func<float, float> Turn;                     // deg to the side of the nose
        public Func<float, float> Ground = x => 0f;         // height of the ground along the way
        public Func<float, float> Push;                     // the player's own stick
        public float Target;                                // m ahead on the ground: the aim is kept on it...
        public bool Into;                                   // ... or as far above it as it takes to fly into it
        public float Keep = float.NaN;                      // m: the pilot keeps this height with the aim, above the sea...
        public bool Follow;                                 // ... or above the ground, along with its slope
    }

    private sealed class Flight
    {
        public string Who;
        public float Low = float.MaxValue, After, LateLow = float.MaxValue, LateHigh = float.MinValue, Urgency;
        public float Busy;                                  // share of the time the guard was at work
        public float First = -1f;                           // m above the ground where it set to work
        public float Missed;                                // m in front of the target the aircraft came down
        public bool Down;

        public float Range { get { return LateHigh - LateLow; } }
    }

    private static readonly string[] More =
    {
        "EW-25          ;120;130; 7;0.8 ;6  ; 3;100;0.25;10;0.05; 5.0; 0.5; 6.5;3.3 ;1.6;0.0400;0.03;0.10",
        "SFB-81         ;180;125;20;2.0 ;4  ; 3;300;0.25;10;0.05; 1.7; 0.3; 0.8;3.1 ;2.1;0.0300;0.03;0.10"
    };

    private static List<Craft> Crafts(params float[] speeds)
    {
        List<string> lines = new List<string>(PitchSwingTests.Aircraft);
        lines.AddRange(More);
        List<Craft> all = new List<Craft>();
        foreach (string line in lines)
        {
            string one = line, name = line.Split(';')[0].Trim();
            if (name.Contains(",")) continue;       // the same aircraft with another load
            foreach (float times in speeds)
            {
                float speed = times * float.Parse(line.Split(';')[2], CultureInfo.InvariantCulture);
                all.Add(new Craft { Name = name, Speed = speed, Make = () => PitchSwingTests.Make(one, speed, 20f) });
            }
        }
        foreach (float times in speeds)
        {
            float speed = times * 110f;
            all.Add(new Craft { Name = "C-75", Speed = speed, Make = () => LevelHoldTests.Transport(speed, 20f) });
        }
        return all;
    }

    private static Flight Fly(Craft craft, Case c, InstructorParams basic)
    {
        AgileModel m = craft.Make();
        m.Rho = 1.225f;
        m.Speed = craft.Speed;
        // low over the sea the wings of a KR-67 carry nothing at 0.2 deg, those of an FS-20 at -0.5 (records of tests/ingame)
        m.LiftKnee -= m.LiftZero;
        m.LiftTop -= m.LiftZero;
        m.LiftZero = 0f;
        InstructorParams prm = PitchSwingTests.Copy(basic, basic.PitchBrake, m.AlphaLimiter);
        prm.GroundAvoidance = basic.GroundAvoidance;
        float lead = Mathf.Clamp(1f / (m.LiftSlope * m.QBar), 0f, 14f), radar = c.From, x = 0f, lowest = float.MaxValue, above = lead, target = 0f;
        m.Alt = c.From + c.Ground(0f);
        m.Q = Quaternion.Euler(-c.Path - lead, 0f, 0f);
        m.V = Quaternion.Euler(-c.Path, 0f, 0f) * Vector3.forward * m.Speed;
        Instructor ins = new Instructor();
        Flight f = new Flight { Who = craft.Name + " at " + craft.Speed.ToString("0", CultureInfo.InvariantCulture) + " m/s" };
        int step = 0, busy = 0;
        for (float t = 0f; t < c.Seconds; t += CalibratedModel.Dt)
        {
            float height = m.Alt - c.Ground(x);
            if (step++ % 6 == 0) radar = Mathf.Max(0f, height);     // ten times a second, as in the game
            AircraftState s = LevelHoldTests.State(m, radar);
            Vector3 nose = m.Q * Vector3.forward, aim = F4ETests.Dir(c.Turn != null ? Mathf.Atan2(nose.x, nose.z) * Mathf.Rad2Deg + c.Turn(t) : 0f, c.Aim(t));
            float path = Mathf.Asin(Mathf.Clamp(m.V.y / m.V.magnitude, -1f, 1f)) * Mathf.Rad2Deg;
            above = Mathf.Lerp(above, Mathf.Asin(Mathf.Clamp(nose.y, -1f, 1f)) * Mathf.Rad2Deg - path, CalibratedModel.Dt);
            if (c.Target > 0f)
            {
                // (nobody moves the mouse any more in the last quarter of a second)
                if (c.Target - x > 0.25f * m.Speed) target = (c.Into ? above : 0f) - Mathf.Atan2(m.Alt, c.Target - x) * Mathf.Rad2Deg;
                aim = F4ETests.Dir(0f, target);
            }
            if (!float.IsNaN(c.Keep))
            {
                float slope = c.Follow ? Mathf.Atan((c.Ground(x + 20f) - c.Ground(x - 20f)) / 40f) * Mathf.Rad2Deg : 0f;
                aim = F4ETests.Dir(0f, above + slope + Mathf.Clamp((c.Keep - (c.Follow ? height : m.Alt)) * 30f / m.Speed, -1f, 1f));
            }
            float push = c.Push != null ? c.Push(t) : 0f;
            if (push != 0f)
            {
                s.ManualPitch = push;
                s.ManualPitchWeight = 1f;
            }
            InstructorOutput o = ins.Step(s, aim, prm, CalibratedModel.Dt);
            m.Step(push != 0f ? push : o.Pitch, o.Roll, o.Yaw);
            f.Urgency = Mathf.Max(f.Urgency, o.GroundUrgency);
            if (o.GroundUrgency > 0f && busy++ == 0) f.First = height;
            x += new Vector2(m.V.x, m.V.z).magnitude * CalibratedModel.Dt;
            height = m.Alt - c.Ground(x);
            f.Low = Mathf.Min(f.Low, height);
            if (height < lowest) f.After = lowest = height;
            else f.After = Mathf.Max(f.After, height);
            if (height < 0f)
            {
                f.Down = true;
                f.Missed = c.Target - x;
                break;
            }
            if (t < c.Seconds - 15f) continue;
            f.LateLow = Mathf.Min(f.LateLow, height);
            f.LateHigh = Mathf.Max(f.LateHigh, height);
        }
        f.Busy = busy / (float)Mathf.Max(1, step);
        return f;
    }

    private static Flight[] All(List<Craft> crafts, Func<Craft, Case> what, InstructorParams prm)
    {
        Flight[] flights = new Flight[crafts.Count];
        Parallel.For(0, crafts.Count, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i => flights[i] = Fly(crafts[i], what(crafts[i]), prm));
        return flights;
    }

    private static string T(float v) { return v.ToString("0.0", CultureInfo.InvariantCulture); }

    private static Flight Worst(Flight[] all, Func<Flight, float> what)
    {
        Flight worst = all[0];
        foreach (Flight f in all) if (what(f) > what(worst)) worst = f;
        return worst;
    }

    private static int Count(Flight[] all, Predicate<Flight> what) { return Array.FindAll(all, what).Length; }

    /// <summary>Every one of them ends up at that height and stays there, and none was much lower on the way.</summary>
    private static void Holds(Action<bool, string> expect, string what, Flight[] all, float height, float low)
    {
        Flight lowest = Worst(all, f => -f.Low), moved = Worst(all, f => f.Down ? 1000f : f.Range), off = Worst(all, f => f.Down ? 1000f : Mathf.Abs(0.5f * (f.LateLow + f.LateHigh) - height));
        expect(Count(all, f => f.Down) == 0 && lowest.Low > low && moved.Range < 1f && Mathf.Abs(off.LateLow - height) < 1f,
            what + ": all " + all.Length + " flights stay at " + height.ToString("0", CultureInfo.InvariantCulture) + " m (the lowest was at " + T(lowest.Low) + " m: " + lowest.Who + "; in the last 15 s the most restless one was between " + T(moved.LateLow) + " and " +
            T(moved.LateHigh) + " m: " + moved.Who + ")");
    }

    public static void Run(InstructorParams basic, Action<bool, string> expect)
    {
        InstructorParams prm = InstructorSim.Clone(basic), old = InstructorSim.Clone(basic);
        old.Legacy154 = true;
        List<Craft> crafts = Crafts(0.9f, 1.15f, 1.4f, 1.8f);

        Console.WriteLine();
        Console.WriteLine("Ground avoidance low over the ground (" + crafts.Count + " aircraft and speeds)");
        Flight[] all = All(crafts, c => new Case(), prm), before = All(crafts, c => new Case(), old);
        Holds(expect, "the aim left on the horizon", all, 5f, 4f);
        expect(Count(before, f => f.Down || f.Range > 1.5f) > crafts.Count / 4, "... where " + Count(before, f => !f.Down && f.Range > 1.5f) + " of " + crafts.Count + " went up and down by up to " + T(Worst(before, f => f.Down ? 0f : f.Range).Range) +
            " m with the rule of 1.5.4, and " + Count(before, f => f.Down) + " went into the ground");
        foreach (float below in new[] { 0.15f, 0.5f })
            Holds(expect, "the aim left " + below.ToString("0.0#", CultureInfo.InvariantCulture) + " deg below the horizon", All(crafts, c => new Case { Aim = t => -below }, prm), 5f, 2f);
        Holds(expect, "down there, the aim pressed 3 deg below the horizon for good", All(crafts, c => new Case { From = 6f, Aim = t => t > 10f ? -3f : 0f }, prm), 5f, 4f);
        Holds(expect, "down there, the aim thrown 6 deg down for half a second", All(crafts, c => new Case { From = 6f, Aim = t => t > 10f && t < 10.5f ? -6f : 0f }, prm), 5f, 1f);
        Holds(expect, "from 1.5 m, the aim on the horizon", All(crafts, c => new Case { From = 1.5f }, prm), 5f, 0.5f);

        // a mouse that never lies still: a new place every 0.4 s
        System.Random random = new System.Random(3);
        float[] places = new float[200];
        for (int i = 0; i < places.Length; i++) places[i] = (float)(random.NextDouble() * 4 - 2);
        all = All(crafts, c => new Case { From = 6f, Aim = t => Mathf.Lerp(places[(int)(t / 0.4f)], places[(int)(t / 0.4f) + 1], t / 0.4f - (int)(t / 0.4f)) }, prm);
        Flight one = Worst(all, f => -f.Low), high = Worst(all, f => f.After);
        expect(one.Low > 3.5f && high.After < 20f, "a mouse that wanders 2 deg up and down about the horizon: the lowest " + T(one.Low) + " m (" + one.Who + "), the highest " + T(high.After) + " m (" + high.Who + ")");

        // the player's own stick goes through it, and the way back is a calm one
        all = All(crafts, c => new Case { From = 6f, Push = t => t > 10f && t < 10.5f ? 0.15f : 0f }, prm);
        one = Worst(all, f => f.Down ? 1000f : f.After);
        expect(Count(all, f => f.Low < 4f) > crafts.Count / 2 && Count(all, f => f.Down) == 0 && one.After < 6.5f && Worst(all, f => f.Range).Range < 1f,
            "pushed down by hand: below 4 m in " + Count(all, f => f.Low < 4f) + " of " + crafts.Count + " flights, none thrown up higher than " + T(one.After) + " m afterwards (" + one.Who + ")");

        // the same at other heights to be kept
        foreach (float clearance in new[] { 30f, 100f })
        {
            InstructorParams other = InstructorSim.Clone(prm);
            other.GroundClearance = clearance;
            Holds(expect, "GroundClearance " + clearance.ToString("0", CultureInfo.InvariantCulture) + ", the aim on the horizon", All(crafts, c => new Case { From = clearance + 20f, Seconds = 60f }, other), clearance, clearance - 2f);
        }

        // out of a dive, the aim back on the horizon when the pull-out that is counted on just fits
        foreach (float dive in new[] { 10f, 20f })
        {
            Func<Craft, Case> what = c =>
            {
                float arc = c.Speed * c.Speed / (9.81f * (prm.GroundPullG - 1f));
                return new Case { Path = -dive, From = 5f + 1.5f * (arc * (1f - Mathf.Cos(dive * Mathf.Deg2Rad)) + c.Speed * Mathf.Sin(dive * Mathf.Deg2Rad)) };
            };
            List<Craft> quick = crafts.FindAll(c => c.Name != "C-75" && c.Name != "SFB-81" || c.Speed > 140f);
            all = All(quick, what, prm);
            one = Worst(all, f => -f.Low);
            high = Worst(all, f => f.After - f.Low);
            expect(one.Low > 2f && high.After - high.Low < 40f, "out of a dive of " + dive.ToString("0", CultureInfo.InvariantCulture) + " deg: the lowest " + T(one.Low) + " m (" + one.Who + "; 1.5.4: " + T(Worst(All(quick, what, old), f => -f.Low).Low) + " m)");
        }

        // turns low over the ground
        foreach (float aside in new[] { 25f, 60f })
        {
            Func<Craft, Case> what = c => new Case { From = 12f, Seconds = 30f, Turn = t => t < 4f ? aside : 0f };
            all = All(crafts, what, prm);
            one = Worst(all, f => -f.Low);
            expect(one.Low > 3.5f, "a turn with the aim " + aside.ToString("0", CultureInfo.InvariantCulture) + " deg to the side from 12 m: the lowest " + T(one.Low) + " m (" + one.Who + "; 1.5.4: " + T(Worst(All(crafts, what, old), f => -f.Low).Low) + " m)");
        }

        // The aim left on the ground, from higher up: the aircraft comes down to that height and flies on there.
        foreach (float[] run in new[] { new[] { 1.5f, 60f }, new[] { 4f, 100f }, new[] { 10f, 300f }, new[] { 25f, 1000f }, new[] { 50f, 2500f } })
            Holds(expect, "from " + run[1].ToString("0", CultureInfo.InvariantCulture) + " m, the aim left " + run[0].ToString("0.#", CultureInfo.InvariantCulture) + " deg below the horizon",
                All(crafts, c => new Case { From = run[1], Seconds = 40f + run[1] / (c.Speed * Mathf.Sin(run[0] * Mathf.Deg2Rad)), Aim = t => -run[0] }, prm), 5f, 3f);
        // ... with little lift to spare as well (a SFB-81 at 90 m/s has 1.7 g, and its nose is slow)
        List<Craft> slow = Crafts(0.72f).FindAll(c => c.Name == "SFB-81");
        foreach (float below in new[] { 0f, 2f })
            Holds(expect, "near the stall, the aim left " + below.ToString("0", CultureInfo.InvariantCulture) + " deg below the horizon", All(slow, c => new Case { Aim = t => -below, Seconds = 60f }, prm), 5f, 2f);

        // ... and far to the side as well, round and round: where the height gets short the aircraft comes up first and turns later
        foreach (float[] turn in new[] { new[] { 60f, 5f }, new[] { 90f, 15f }, new[] { 120f, 30f }, new[] { 150f, 30f } })
        {
            Func<Craft, Case> what = c => new Case { From = 100f + 1.5f * (c.Speed * c.Speed / (9.81f * (prm.GroundPullG - 1f)) * (1f - Mathf.Cos(turn[1] * Mathf.Deg2Rad)) + 2f * c.Speed * Mathf.Sin(turn[1] * Mathf.Deg2Rad)),
                Seconds = 40f, Turn = t => turn[0], Aim = t => -turn[1] };
            all = All(crafts, what, prm);
            expect(Count(all, f => f.Down) <= (turn[1] > 20f ? 2 : 0), "a turn that goes on and on, the aim " + turn[0].ToString("0", CultureInfo.InvariantCulture) + " deg to the side and " + turn[1].ToString("0", CultureInfo.InvariantCulture) + " deg below the horizon: " + Count(all, f => f.Down) + " of " + all.Length + " touch the ground (1.5.4: " +
                Count(All(crafts, what, old), f => f.Down) + ")");
        }

        // A dive at something on the ground. The guard does not ask what for: it pulls out. Switched off (GroundAvoidanceKey) it does nothing at all.
        InstructorParams off = InstructorSim.Clone(prm);
        off.GroundAvoidance = false;
        foreach (float[] run in new[] { new[] { 8f, 150f }, new[] { 15f, 300f }, new[] { 30f, 800f } })
        {
            string from = run[0].ToString("0", CultureInfo.InvariantCulture) + " deg below from " + run[1].ToString("0", CultureInfo.InvariantCulture) + " m";
            Func<Craft, Case> what = c => new Case { From = run[1], Path = -run[0], Seconds = 40f, Target = run[1] / Mathf.Tan(run[0] * Mathf.Deg2Rad), Into = true };
            all = All(crafts, what, prm);
            one = Worst(all, f => -f.Low);
            expect(one.Low > 2f, "the aim kept on a target " + from + ": pulled out, the lowest at " + T(one.Low) + " m (" + one.Who + ")");
            all = All(crafts, what, off);
            one = Worst(all, f => f.Down ? Mathf.Abs(f.Missed) : 1000f);
            expect(Count(all, f => f.Down) == all.Length && Worst(all, f => f.Urgency).Urgency == 0f && Mathf.Abs(one.Missed) < 40f, "... and with the guard switched off: all " + all.Length + " are flown into it, within " + T(Mathf.Abs(one.Missed)) + " m (" + one.Who + ")");
        }

        // A pilot who keeps the height with the aim, over things that stand out of the ground: nothing throws the aircraft up. (A guard that
        // took the side of a ship or a row of houses for a slope to be climbed did, by 20 to 80 m.)
        System.Random houses = new System.Random(7);
        float[] roofs = new float[400];
        for (int i = 0; i < roofs.Length; i++) roofs[i] = (float)houses.NextDouble();
        Over(expect, "a ship, 250 m long and 20 m high", 20f, crafts, x => x > 1500f && x < 1750f ? 20f : 0f, prm);
        Over(expect, "a cliff of 40 m", 40f, crafts, x => x > 1500f ? 40f : 0f, prm);
        Over(expect, "the roofs of a town, up to 15 m high, another one every 25 m", 15f, crafts, x => x > 1000f ? 15f * roofs[(int)(x / 25f) % roofs.Length] : 0f, prm);
        Over(expect, "woods and fields, up to 12 m high, another one every 150 m", 12f, crafts, x => x > 1000f ? 12f * roofs[(int)(x / 150f) % roofs.Length] : 0f, prm);

        // down a hillside, along with it
        Func<Craft, Case> along = c => new Case { From = 9f, Keep = 9f, Follow = true, Seconds = 30f, Ground = x => -Mathf.Tan(4f * Mathf.Deg2Rad) * Mathf.Max(0f, x - 1000f) };
        all = All(crafts, along, prm);
        before = All(crafts, along, old);
        one = Worst(all, f => f.Busy);
        high = Worst(all, f => f.Down ? 1000f : f.LateHigh);
        expect(one.Busy < 0.2f && high.LateHigh < 18f, "9 m above a hillside that falls away at 4 deg, along with it: the guard is at work for " + T(100f * one.Busy) + " % of the time at most (" + one.Who + "; 1.5.4: " +
            T(100f * Worst(before, f => f.Busy).Busy) + " %), nobody is lifted above " + T(high.LateHigh) + " m (1.5.4: " + T(Worst(before, f => f.Down ? 1000f : f.LateHigh).LateHigh) + " m)");

        // Up a gentle slope with the aim left on the horizon, from the sea onto a beach for example: the aircraft comes up along with it.
        foreach (float slope in new[] { 0.5f, 1f, 1.5f })
        {
            float rise = Mathf.Tan(slope * Mathf.Deg2Rad);
            Func<Craft, Case> beach = c => new Case { From = 6f, Seconds = 4000f / c.Speed, Ground = x => rise * Mathf.Max(0f, x - 1000f) };
            all = All(crafts, beach, prm);
            before = All(crafts, beach, old);
            one = Worst(all, f => f.Down ? 1000f : -f.Low);
            high = Worst(all, f => f.Down ? 0f : f.After);
            // (at 1.5 deg the ground comes up by 9 m/s under the fastest of them: nothing is left of the 5 m in half a second)
            expect((slope > 1f ? Count(all, f => f.Down) <= 2 : Count(all, f => f.Down) == 0 && one.Low > 1f) && high.After < 7f, "over ground that comes up at " + T(slope) + " deg, the aim left on the horizon: " + Count(all, f => f.Down) + " of " + all.Length + " fly into it, the lowest was " +
                T(one.Low) + " m above it (" + one.Who + "), the highest " + T(high.After) + " m afterwards (1.5.4: " + Count(before, f => f.Down) + " fly into it, and up to " + T(Worst(before, f => f.Down ? 0f : f.After).After) + " m)");
        }

        // Uneven ground with the aim left alone. Nothing looks ahead: a hill is the pilot's business.
        Uneven(expect, "waves of 1.5 m in the ground, 130 and 47 m long", crafts, x => Mathf.Sin(x / 20.7f) + 0.5f * Mathf.Sin(x / 7.5f), prm, old, 2);
        Uneven(expect, "a house of 3 m every 700 m", crafts, x => x > 1000f && x % 700f < 40f ? 3f : 0f, prm, old, 2);
        Uneven(expect, "ground that rolls by 4 m, 300 m long", crafts, x => x > 500f ? 2f * (1f - Mathf.Cos((x - 500f) / 47.7f)) : 0f, prm, old, 1);
        Uneven(expect, "ground that rolls by 10 m, 1000 m long", crafts, x => x > 500f ? 5f * (1f - Mathf.Cos((x - 500f) / 159f)) : 0f, prm, old, 6);
    }

    private static void Over(Action<bool, string> expect, string what, float top, List<Craft> crafts, Func<float, float> ground, InstructorParams prm)
    {
        float most = 0f, up = 0f;
        foreach (float height in new[] { 10f, 25f })
            foreach (Flight f in All(crafts, c => new Case { From = top + height, Keep = top + height, Seconds = 30f, Ground = ground }, prm))
            {
                most = Mathf.Max(most, f.Busy);
                up = Mathf.Max(up, f.Urgency);
            }
        expect(most == 0f, "level 10 and 25 m above " + what + ": the guard keeps quiet (at work for " + T(100f * most) + " % of the time, urgency " + up.ToString("0.00", CultureInfo.InvariantCulture) + ")");
    }

    private static void Uneven(Action<bool, string> expect, string what, List<Craft> crafts, Func<float, float> ground, InstructorParams prm, InstructorParams old, int most)
    {
        Flight[] all = All(crafts, c => new Case { From = 30f, Ground = ground }, prm), before = All(crafts, c => new Case { From = 30f, Ground = ground }, old);
        int down = Count(all, f => f.Down), was = Count(before, f => f.Down);
        expect(down <= most && down <= was, what + ", the aim left on the horizon: " + down + " of " + crafts.Count + " touch the ground (1.5.4: " + was + ")");
    }
}
