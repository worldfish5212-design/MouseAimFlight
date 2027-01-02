// An aircraft must not roll to and fro when it comes out of a hard turn or the aim jumps: Instructor.LateAilerons on aircraft
// whose ailerons take time to turn, as in the game (ControlSurfaceJob_Math: a fixed speed, 0.6 to 1.3 s from stop to stop).
//
// In the game (2026-12-24, no weapons, little fuel, 270 to 330 m/s) 1.5.2 did so for up to 7.5 s after many of 24 such jumps of
// the aim, before the next turn: F-16M King Viper after 16, FS-12 9, FS-20 6, KR-67 3.
//
// And it must still reach the bank a turn needs, with the roll trim that the fly-by-wire has built up on the straight and keeps in
// the turn, and with a load on one side only: a first version of the law left an F-16M 30 deg short of it, and the nose climbed.
using System;
using System.Globalization;
using System.Threading.Tasks;
using MouseAimFlight;
using UnityEngine;

internal static class QuickRollTests
{
    /// <summary>An aircraft with the roll response that was measured in the game: power and damping as RollLearner has them, against where the ailerons are.</summary>
    internal sealed class Plane
    {
        public string Name;
        public string Line;                         // of PitchSwingTests.Aircraft; none = the F-16M, put together from its parts
        public int Load;                            // of the F-16M
        public float Power, Damping, Ailerons;      // rad/s^2, 1/s, travel from neutral to a stop per second
        public int Late = 1;                        // steps from the ailerons to the acceleration
        public float Speed, Altitude = 1500f;
        public bool Stalls;                         // the ailerons, at half of their travel: power and damping are those of the first half
        public float Corner, Tightness;             // of the fly-by-wire, where they are not those of Line

        public AgileModel Make(float speed) { return Make(speed, Altitude); }

        public AgileModel Make(float speed, float altitude)
        {
            if (Line == null) return PitchSwingTests.Viper(Load, speed, altitude);
            AgileModel m = PitchSwingTests.Make(Array.Find(PitchSwingTests.Aircraft, one => one.StartsWith(Line + " ")), speed, altitude);
            m.RollA = Power;
            m.RollB = Damping;
            m.AileronSpeed = Ailerons;
            m.AileronSteps = Late;
            m.AileronsStall = Stalls;
            if (Corner > 0f) m.FbwCorner = Corner;
            if (Tightness > 0f) m.RollTightness = Tightness;
            return m;
        }
    }

    internal static readonly Plane[] Planes =
    {
        new Plane { Name = "F-16M, light", Load = 1, Speed = 270f, Altitude = 3500f },
        new Plane { Name = "F-16M, light, faster", Load = 1, Speed = 300f, Altitude = 3500f },
        new Plane { Name = "F-16M, own loadout", Load = 0, Speed = 285f, Altitude = 3500f },
        new Plane { Name = "F-16M, heavy", Load = 2, Speed = 270f, Altitude = 3500f },
        new Plane { Name = "FS-20, light", Line = "FS-20, light", Power = 25.7f, Damping = 3.7f, Ailerons = 2.8f, Speed = 345f },
        new Plane { Name = "FS-20", Line = "FS-20", Power = 14f, Damping = 2.1f, Ailerons = 2.8f, Speed = 290f },
        new Plane { Name = "FS-20, loaded", Line = "FS-20, loaded", Power = 6.7f, Damping = 0.9f, Ailerons = 2.8f, Speed = 345f },
        new Plane { Name = "FS-12, light", Line = "FS-12", Power = 18f, Damping = 3.2f, Ailerons = 2.33f, Speed = 330f },
        new Plane { Name = "FS-12", Line = "FS-12", Power = 10.5f, Damping = 2.1f, Ailerons = 2.33f, Speed = 290f },
        new Plane { Name = "KR-67, light", Line = "KR-67", Power = 20f, Damping = 5f, Ailerons = 1.5f, Late = 0, Speed = 330f },
        new Plane { Name = "KR-67, loaded", Line = "KR-67", Power = 9f, Damping = 2f, Ailerons = 1.5f, Late = 0, Speed = 250f },
        new Plane { Name = "VT-7, light", Line = "VT-7", Power = 34f, Damping = 5.8f, Ailerons = 2.33f, Late = 2, Speed = 280f },
        new Plane { Name = "T/A-30, light", Line = "VT-7", Corner = 130f, Tightness = 0.15f, Power = 66f, Damping = 13f, Ailerons = 2.33f, Speed = 280f, Stalls = true },
        new Plane { Name = "CI-22", Line = "CI-22", Power = 7.3f, Damping = 3.3f, Ailerons = 3.5f, Speed = 130f }
    };

    private sealed class Count
    {
        public int Flown, Rolling, RollingFirst, Astray;
        public float Longest;           // s of rolling to and fro
        public double There, Upright;   // s until the nose stays within 3 deg of the aim, until the wings stay within 20 deg of level
    }

    /// <summary>
    /// Straight ahead, a hard turn, and before it is over the aim is somewhere near the nose; again and again, and all the while the
    /// mod learns how the aircraft rolls, from nothing, as in the game. Rolling to and fro: at least four times in a row from more
    /// than 40 deg/s to one side to as much to the other, each in less than 0.9 s. Astray: more than 0.8 s against the rate asked for.
    /// The turns and the places the aim jumps to are random, a third of the flights each with a load on the left, on the right, or
    /// none; or they are those of the check in the game (tests/ingame, -Rolls).
    /// </summary>
    /// <param name="power">the learned roll power is wrong by this factor, and damping the learned damping</param>
    private static Count Fly(Plane plane, InstructorParams basic, bool before, int flights, int manoeuvres, float power, float damping, bool asInGame = false)
    {
        Count n = new Count();
        object gate = new object();
        Parallel.For(0, flights, new ParallelOptions { MaxDegreeOfParallelism = 4 }, z =>
        {
            System.Random random = new System.Random(1000 + z);
            Func<float, float, float> any = (from, to) => from + (to - from) * (float)random.NextDouble();
            AgileModel m = plane.Make(plane.Speed * (asInGame ? 0.91f + 0.03f * z : any(0.96f, 1.04f)));
            InstructorParams prm = PitchSwingTests.Copy(basic, basic.PitchBrake, m.AlphaLimiter);
            prm.Legacy152 = before;
            Instructor ins = new Instructor();
            RollMemory memory = new RollMemory(m, prm, power, damping);
            m.OneSided = asInGame ? 0f : 0.3f * (z % 3 - 1);
            for (int i = 0; i < manoeuvres; i++)
            {
                float turn = any(30f, 150f) * (random.Next(2) == 0 ? 1f : -1f), until = any(0.8f, 3f), off = any(5f, 25f), around = any(0f, 360f), glide = random.Next(2) == 0 ? 0.3f : 0f;
                if (asInGame)
                {
                    turn = new[] { 60f, 120f, -90f }[i % 3];
                    until = new[] { 2f, 1.2f, 3f }[i % 3];
                    off = i % 24 < 12 ? 10f : 15f;
                    around = new[] { 45f, 180f, -45f, 90f }[i % 4];
                    glide = 0f;
                }
                Vector3 ahead = Level(m.Q * Vector3.forward), from = ahead, to = ahead;
                bool turning = false, jumped = false;
                float dir = 0f, since = 0f, last = -9f, longest = 0f, away = 0f, banked = 0f, against = 0f, worst = 0f;
                int sides = 0;
                for (float t = -5f; t < until + 5f; t += CalibratedModel.Dt)
                {
                    Vector3 aim = Quaternion.AngleAxis(-Mathf.Clamp((plane.Altitude - m.Alt) * 0.02f, -8f, 8f), Vector3.Cross(Vector3.up, ahead)) * ahead;
                    if (t >= 0f && !turning)
                    {
                        from = Quaternion.AngleAxis(turn, Vector3.up) * Level(m.Q * Vector3.forward);
                        turning = true;
                    }
                    if (t >= until && !jumped)
                    {
                        to = m.Q * (Quaternion.AngleAxis(-around, Vector3.forward) * (Quaternion.Euler(-off, 0f, 0f) * Vector3.forward));
                        jumped = true;
                    }
                    if (turning) aim = jumped ? (glide > 0f && t - until < glide ? (from + (to - from) * ((t - until) / glide)).normalized : to) : from;
                    AircraftState s = LevelHoldTests.State(m, 3000f);
                    memory.Into(ref s, m);
                    InstructorOutput o = ins.Step(s, aim, prm, CalibratedModel.Dt);
                    m.Step(o.Pitch, o.Roll, o.Yaw);
                    memory.Add(m);

                    float rate = m.P * Mathf.Rad2Deg;
                    against = Mathf.Abs(rate) > 30f && Mathf.Abs(o.RollRateCmd) > 20f && Mathf.Sign(rate) != Mathf.Sign(o.RollRateCmd) ? against + CalibratedModel.Dt : 0f;
                    worst = Mathf.Max(worst, against);
                    if (jumped && Vector3.Angle(m.Q * Vector3.forward, aim) > 3f) away = t - until;
                    if (jumped && Vector3.Angle(m.Q * Vector3.up, Vector3.up) > 20f) banked = t - until;
                    if (dir != 0f && t - last > 0.9f) dir = 0f;
                    if (Mathf.Abs(rate) < 40f || Mathf.Sign(rate) == dir) continue;
                    if (dir == 0f) { sides = 0; since = t; }
                    else if (++sides >= 4) longest = Mathf.Max(longest, t - since);
                    dir = Mathf.Sign(rate);
                    last = t;
                }
                lock (gate)
                {
                    n.Flown++;
                    n.There += away;
                    n.Upright += banked;
                    n.Longest = Mathf.Max(n.Longest, longest);
                    if (longest > 0f) n.Rolling++;
                    if (longest > 0f && i == 0) n.RollingFirst++;
                    if (worst > 0.8f) n.Astray++;
                }
            }
        });
        n.There /= n.Flown;
        n.Upright /= n.Flown;
        return n;
    }

    private sealed class Turns
    {
        public int Flown, Never;        // never within 15 deg of the wanted bank
        public double Banked, Climb;    // s until it is; deg, the highest nose of each turn
    }

    /// <summary>
    /// Into a turn: 5 s straight ahead, where the trim of the fly-by-wire runs up against whatever rolls the aircraft, then the aim is
    /// 50 to 150 deg to one side on the horizon for 4 s; again and again.
    /// </summary>
    /// <param name="oneSided">rad/s^2 per g, see AgileModel; half of the flights with it on the left, half on the right</param>
    private static Turns TurnIn(Plane plane, InstructorParams basic, bool before, float oneSided)
    {
        Turns n = new Turns();
        object gate = new object();
        Parallel.For(0, 4, new ParallelOptions { MaxDegreeOfParallelism = 4 }, z =>
        {
            System.Random random = new System.Random(500 + z);
            AgileModel m = plane.Make(plane.Speed * (0.96f + 0.08f * (float)random.NextDouble()));
            m.OneSided = z % 2 == 0 ? oneSided : -oneSided;
            InstructorParams prm = PitchSwingTests.Copy(basic, basic.PitchBrake, m.AlphaLimiter);
            prm.Legacy152 = before;
            Instructor ins = new Instructor();
            RollMemory memory = new RollMemory(m, prm);
            for (int i = 0; i < 12; i++)
            {
                float turn = (50f + 100f * (float)random.NextDouble()) * (random.Next(2) == 0 ? 1f : -1f), banked = 4f, climb = 0f;
                Vector3 ahead = Level(m.Q * Vector3.forward), aside = ahead;
                bool turning = false;
                for (float t = -5f; t < 4f; t += CalibratedModel.Dt)
                {
                    if (t >= 0f && !turning)
                    {
                        aside = Quaternion.AngleAxis(turn, Vector3.up) * Level(m.Q * Vector3.forward);
                        turning = true;
                    }
                    Vector3 aim = turning ? aside : Quaternion.AngleAxis(-Mathf.Clamp((plane.Altitude - m.Alt) * 0.02f, -8f, 8f), Vector3.Cross(Vector3.up, ahead)) * ahead;
                    AircraftState s = LevelHoldTests.State(m, 3000f);
                    memory.Into(ref s, m);
                    InstructorOutput o = ins.Step(s, aim, prm, CalibratedModel.Dt);
                    float missing = o.RollError + m.P * prm.LeadTime * Mathf.Rad2Deg;       // RollError is that of the attitude LeadTime ahead
                    m.Step(o.Pitch, o.Roll, o.Yaw);
                    memory.Add(m);
                    if (!turning) continue;
                    if (t > 0.05f && Mathf.Abs(missing) < 15f) banked = Mathf.Min(banked, t);
                    climb = Mathf.Max(climb, Mathf.Asin(Mathf.Clamp((m.Q * Vector3.forward).y, -1f, 1f)) * Mathf.Rad2Deg);
                }
                lock (gate)
                {
                    n.Flown++;
                    n.Banked += banked;
                    n.Climb += climb;
                    if (banked >= 4f) n.Never++;
                }
            }
        });
        n.Banked /= n.Flown;
        n.Climb /= n.Flown;
        return n;
    }

    private static Vector3 Level(Vector3 v)
    {
        v.y = 0f;
        return v.normalized;
    }

    public static void Run(InstructorParams prm, Action<bool, string> expect)
    {
        Console.WriteLine();
        Console.WriteLine("Does it roll to and fro after a hard turn, with ailerons that take time to turn (as measured in the game)?");
        int rolled = 0, rolling = 0, first = 0, firstNow = 0, flown = 0;
        foreach (Plane plane in Planes)
        {
            Count[] was = new Count[2], now = new Count[2];
            for (int k = 0; k < 2; k++)     // the first manoeuvre of 24 flights, and 24 manoeuvres each of 3 flights
            {
                was[k] = Fly(plane, prm, true, k == 0 ? 24 : 3, k == 0 ? 1 : 24, 1f, 1f);
                now[k] = Fly(plane, prm, false, k == 0 ? 24 : 3, k == 0 ? 1 : 24, 1f, 1f);
            }
            first += was[0].Rolling;
            firstNow += now[0].Rolling;
            rolled += was[1].Rolling;
            rolling += now[1].Rolling;
            flown += was[1].Flown;
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "  {0,-22} {1:0} m/s: {2} of {3} in 1.5.2, up to {4:0.0} s, {5} now ({6} and {7} of {8} in the first manoeuvre); at the aim after {9:0.00} s and {10:0.00} s, wings level after {11:0.00} s and {12:0.00} s",
                plane.Name, plane.Speed, was[1].Rolling, was[1].Flown, Mathf.Max(was[0].Longest, was[1].Longest), now[1].Rolling, was[0].Rolling, now[0].Rolling, was[0].Flown, was[1].There, now[1].There, was[1].Upright, now[1].Upright));
            expect(now[0].Rolling + now[1].Rolling == 0, plane.Name + ": does not roll to and fro");
            expect(now[1].There < was[1].There + 0.25 && now[1].Upright < was[1].Upright + 0.35, plane.Name + ": gets to the aim, and the wings level, about as quickly as in 1.5.2");
            expect(now[0].Astray + now[1].Astray == 0, plane.Name + ": never rolls on against the rate asked for");
        }
        Console.WriteLine("  altogether " + rolled + " of " + flown + " in 1.5.2, " + rolling + " now; in the first manoeuvre " + first + " and " + firstNow + " of " + 24 * Planes.Length);
        expect(rolled > 20 && first > 10, "the models show the rolling to and fro of 1.5.2");

        // The same 24 manoeuvres as in the game. With the aim back 45 deg to the inside of the turn and below the nose (the 13th and
        // the 17th) the FS-12 and the FS-20 still rolled over and back with the ailerons under control: the roll wanted changed sides.
        int then = 0, still24 = 0, flown24 = 0;
        float longest24 = 0f;
        foreach (Plane plane in Planes)
        {
            Count was = Fly(plane, prm, true, 7, 24, 1f, 1f, true), now = Fly(plane, prm, false, 7, 24, 1f, 1f, true);
            then += was.Rolling;
            still24 += now.Rolling;
            flown24 += now.Flown;
            longest24 = Mathf.Max(longest24, was.Longest);
            expect(now.Rolling == 0 && now.Astray == 0, string.Format(CultureInfo.InvariantCulture, "{0}: does not roll to and fro in the manoeuvres of the check in the game, {1:0} to {2:0} m/s ({3} of {4} in 1.5.2, {5} now)", plane.Name, plane.Speed * 0.91f, plane.Speed * 1.09f, was.Rolling, was.Flown, now.Rolling));
        }
        expect(then > 100, "the models show it in these manoeuvres too: " + then + " of " + flown24 + " in 1.5.2, up to " + longest24.ToString("0.0", CultureInfo.InvariantCulture) + " s; " + still24 + " now");

        // Into turns, without and with a missile gone from one side.
        foreach (float oneSided in new[] { 0f, 0.3f })
        {
            int never = 0, neverNow = 0;
            double banked = 0, bankedNow = 0;
            foreach (Plane plane in Planes)
            {
                Turns was = TurnIn(plane, prm, true, oneSided), now = TurnIn(plane, prm, false, oneSided);
                never += was.Never;
                neverNow += now.Never;
                banked += was.Banked / Planes.Length;
                bankedNow += now.Banked / Planes.Length;
                Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "  {0,-22}{1}: at the bank after {2:0.00} s and {3:0.00} s, never {4} and {5} times of {6}, nose up to {7:0.0} and {8:0.0} deg above the horizon", plane.Name, oneSided > 0f ? ", load on one side" : "", was.Banked, now.Banked, was.Never, now.Never, now.Flown, was.Climb, now.Climb));
                expect(now.Never <= was.Never && now.Banked < was.Banked + 0.5 && now.Climb < was.Climb + 4.0, plane.Name + (oneSided > 0f ? ", load on one side" : "") + ": gets to the bank a turn needs");
            }
            expect(bankedNow < banked + 0.2, string.Format(CultureInfo.InvariantCulture, "into turns{0}: at the bank after {1:0.00} s on average in 1.5.2, {2:0.00} s now; never {3} and {4} times", oneSided > 0f ? " with a load on one side" : "", banked, bankedNow, never, neverNow));
        }

        // The setting RollRateTau: smaller = quicker, larger = softer, and the rolling does not come back (of the 1344 turns further
        // up, one to three still do at 0.05 to 0.33, all with the F-16M; none from 0.5 on).
        float[] choices = { 0.05f, 0.5f, 1.5f };
        double[] into = new double[choices.Length];
        int again = 0;
        for (int i = 0; i < choices.Length; i++)
        {
            InstructorParams own = InstructorSim.Clone(prm);
            own.RollRateTau = choices[i];
            foreach (Plane plane in Planes)
            {
                into[i] += TurnIn(plane, own, false, 0f).Banked / Planes.Length;
                again += Fly(plane, own, false, 3, 6, 1f, 1f).Rolling;
            }
        }
        expect(into[0] < into[1] - 0.02 && into[1] < into[2] - 0.1 && again == 0, string.Format(CultureInfo.InvariantCulture, "RollRateTau 0.05, 0.5 and 1.5: at the bank of a turn after {0:0.00}, {1:0.00} and {2:0.00} s; {3} roll to and fro", into[0], into[1], into[2], again));

        // An aircraft slower than its ailerons is flown as before.
        Plane slow = new Plane { Name = "PB-22, slow", Line = "PB-22", Power = 1.1f, Damping = 2.2f, Ailerons = 2f, Speed = 130f };
        InstructorParams roll = InstructorSim.Clone(prm);
        roll.Legacy154 = true;              // without what 1.5.5 does in hard turns
        Count then130 = Fly(slow, roll, true, 3, 24, 1f, 1f), now130 = Fly(slow, roll, false, 3, 24, 1f, 1f);
        expect(Math.Abs(then130.There - now130.There) < 0.01 && Math.Abs(then130.Upright - now130.Upright) < 0.01, string.Format(CultureInfo.InvariantCulture, "PB-22 at 130 m/s, rolls more slowly than its ailerons turn: as in 1.5.2 (at the aim after {0:0.00} and {1:0.00} s, wings level after {2:0.00} and {3:0.00} s)", then130.There, now130.There, then130.Upright, now130.Upright));

        // What it learns can be wrong for a while: other air, stores dropped, damage. In the game (23 flights, 11 aircraft) the power
        // stayed within 0.7 to 1.6 times the median of the flight, the damping below 2.1 times. Without its stores an F-16M has 2.8
        // times of both.
        int all = flown;
        foreach (float[] wrong in new[] { new[] { 0.5f, 1f }, new[] { 2f, 1f }, new[] { 1f, 0f }, new[] { 1f, 2f }, new[] { 2.8f, 2.8f }, new[] { 0.36f, 0.36f } })
        {
            int still = 0, astray = 0;
            flown = 0;
            foreach (Plane plane in Planes)
            {
                Count n = Fly(plane, prm, false, 3, 6, wrong[0], wrong[1]);
                still += n.Rolling;
                astray += n.Astray;
                flown += n.Flown;
            }
            expect(astray == 0 && still * all < rolled * flown, string.Format(CultureInfo.InvariantCulture, "learned roll power {0:0.0} times, damping {1:0.0} times what it is: {2} of {3} roll to and fro, still fewer than in 1.5.2, and {4} roll on against the rate asked for", wrong[0], wrong[1], still, flown, astray));
        }
    }
}
