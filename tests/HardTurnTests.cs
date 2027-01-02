using System;
using System.Globalization;
using System.Threading.Tasks;
using MouseAimFlight;
using UnityEngine;

/// <summary>
/// A hard turn that goes on and on, with the aim kept beside the nose. Up to 1.5.4 a KR-67 went from 50 to 110 deg of bank and back
/// every 4 to 5 s in 12 of 15 such turns at 500 to 680 km/h, the nose up and down by 50 deg, for as long as they lasted (tests/ingame,
/// -Turns). At its 26 deg of angle of attack the wing has stalled: a quarter of the ailerons is left, and the mod knows them from level
/// flight; rolling makes sideslip, and sideslip rolls it back. With such a bank sideslip also takes the nose up or down, and the roll went after that.
/// </summary>
internal static class HardTurnTests
{
    private sealed class Craft
    {
        public string Name;
        public Action<AgileModel> Air;      // what the air does to it at a high angle of attack

        public AgileModel Make(float speed)
        {
            AgileModel m = PitchSwingTests.Make(Array.Find(PitchSwingTests.Aircraft, one => one.StartsWith(Name + " ")), speed, 1500f);
            m.LiftZero = 0f;
            m.LiftKnee = 11.5f;
            Air(m);
            return m;
        }
    }

    // Worked out from the parts of the aircraft in the game, each with its own place, size and lift curve (150 m/s, 20 to 24 deg of angle of attack).
    private static readonly Craft[] Crafts =
    {
        new Craft { Name = "KR-67", Air = m => { m.LiftSlope = 0.0325f; m.LiftKnee = 11f; m.RollA = 23f; m.RollB = 5.5f; m.RollLeft = 0.25f; m.AileronSpeed = 1.5f; m.AileronSteps = 0;
            m.SideSlope = 2.3f; m.Nb = 4.2f; m.Lb = -7.2f; m.Nr = 0.11f; m.Ndr = 0.7f; m.Lr = 1.8f; m.Np = -0.3f; m.Ldr = -2.6f; } },
        new Craft { Name = "FS-12", Air = m => { m.LiftSlope = 0.0265f; m.RollA = 12.4f; m.RollB = 2.5f; m.RollLeft = 0.3f; m.AileronSpeed = 2.33f; m.AileronSteps = 1;
            m.SideSlope = 2.3f; m.Nb = 4f; m.Lb = -7.4f; m.Nr = 0.18f; m.Ndr = 2.1f; m.Lr = 0.7f; m.Np = -0.15f; m.Ldr = -1f; } },
        new Craft { Name = "FS-20", Air = m => { m.LiftSlope = 0.0285f; m.RollA = 18.6f; m.RollB = 2.8f; m.RollLeft = 0.7f; m.AileronSpeed = 2.8f; m.AileronSteps = 1;
            m.SideSlope = 1.5f; m.Nb = 3.1f; m.Lb = -8.8f; m.Nr = 0.18f; m.Ndr = 1.4f; m.Lr = 0.6f; m.Np = -0.1f; m.Ldr = -2.2f; } }
    };

    private static readonly float[] Speeds = { 130f, 150f, 170f, 190f };

    // deg the aim is kept beside the nose, and deg/s of roll by which something throws the aircraft after 8 s
    private static readonly float[,] Rounds = { { 25f, 0f }, { 25f, 15f }, { -25f, -30f }, { 12f, 0f }, { 12f, 15f }, { -12f, -30f }, { 6f, 20f }, { 50f, 0f }, { 50f, 25f } };

    private sealed class Sum
    {
        public int Flown, Rocking;          // that go on by more than 15 deg of bank, 16 to 36 s after the throw
        public float Widest;                // deg
        public double Rate, Sinks, There;   // deg/s of the turn; m/s of height it costs; s until the nose stays within 10 deg of an aim that rests
    }

    private sealed class Pilot
    {
        public readonly AgileModel M;
        private readonly InstructorParams prm;
        private readonly Instructor ins = new Instructor();
        private readonly RollMemory memory;

        /// <param name="first">it has flown straight on until now: nothing is known of the ailerons</param>
        public Pilot(AgileModel m, InstructorParams basic, bool first = false)
        {
            M = m;
            prm = PitchSwingTests.Copy(basic, basic.PitchBrake, m.AlphaLimiter);
            memory = new RollMemory(m, prm);
            // the mod gets to know the ailerons
            for (float t = 0f; t < 12f; t += CalibratedModel.Dt)
                Step(Quaternion.Euler(-Mathf.Clamp((1500f - m.Alt) * 0.1f, -5f, 5f), t < 9f && !first ? ((int)(t / 1.25f) % 2 == 0 ? 12f : -12f) : 0f, 0f) * Vector3.forward);
        }

        public float Power { get { return memory.Power; } }
        public Vector3 Nose { get { return M.Q * Vector3.forward; } }
        public Vector3 Level { get { Vector3 v = Nose; v.y = 0f; return v.normalized; } }

        public float Bank
        {
            get
            {
                Vector3 up = M.Q * Vector3.up, right = Vector3.Cross(Vector3.up, Nose).normalized;
                return Mathf.Atan2(Vector3.Dot(up, right), Vector3.Dot(up, Vector3.up)) * Mathf.Rad2Deg;
            }
        }

        public void Step(Vector3 aim)
        {
            AircraftState s = LevelHoldTests.State(M, 3000f);
            memory.Into(ref s, M);
            InstructorOutput o = ins.Step(s, aim, prm, CalibratedModel.Dt);
            M.Step(o.Pitch, o.Roll, o.Yaw);
            memory.Add(M);
        }
    }

    private static Sum Round(Craft craft, InstructorParams basic, float left = 1f, float power = 1f, bool first = false)
    {
        Sum n = new Sum();
        int kinds = Rounds.GetLength(0);
        Parallel.For(0, Speeds.Length * kinds, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
        {
            AgileModel m = craft.Make(Speeds[i / kinds]);
            m.RollLeft *= left;
            m.RollA *= power;
            m.RollB *= power;
            Pilot pilot = new Pilot(m, basic, first);
            float side = Rounds[i % kinds, 0], shove = Rounds[i % kinds, 1], low = float.MaxValue, high = float.MinValue, turned = 0f, from = 0f;
            bool shoved = false;
            for (float t = 0f; t < 44f; t += CalibratedModel.Dt)
            {
                Vector3 before = pilot.Level;
                if (t >= 8f && !shoved) { m.P += shove * Mathf.Deg2Rad; shoved = true; }
                pilot.Step(Quaternion.AngleAxis(side, Vector3.up) * before);
                if (t < 24f)
                {
                    from = m.Alt;
                    continue;
                }
                float bank = pilot.Bank * Mathf.Sign(side);
                low = Mathf.Min(low, bank);
                high = Mathf.Max(high, bank);
                turned += Vector3.Angle(before, pilot.Level);
            }
            lock (n)
            {
                n.Flown++;
                n.Rate += turned / 20f;
                n.Sinks += (from - m.Alt) / 20f;
                n.Widest = Mathf.Max(n.Widest, high - low);
                if (high - low > 15f) n.Rocking++;
            }
        });
        n.Rate /= n.Flown;
        n.Sinks /= n.Flown;
        return n;
    }

    private static Sum Onto(Craft craft, InstructorParams basic)
    {
        Sum n = new Sum();
        float[] sides = { 30f, -60f, 90f, -120f };
        Parallel.For(0, Speeds.Length * sides.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
        {
            Pilot pilot = new Pilot(craft.Make(Speeds[i / sides.Length]), basic);
            Vector3 aim = Quaternion.AngleAxis(sides[i % sides.Length], Vector3.up) * pilot.Level;
            float there = 0f;
            for (float t = 0f; t < 15f; t += CalibratedModel.Dt)
            {
                pilot.Step(aim);
                if (Vector3.Angle(pilot.Nose, aim) > 10f) there = t;
            }
            lock (n)
            {
                n.Flown++;
                n.There += there;
            }
        });
        n.There /= n.Flown;
        return n;
    }

    /// <summary>Hard turns one after another: the least the mod takes the power of the ailerons for meanwhile, as a share of what it was before.</summary>
    private static float Known(Craft craft, InstructorParams basic, float speed)
    {
        Pilot pilot = new Pilot(craft.Make(speed), basic);
        float first = pilot.Power, least = first;
        foreach (float side in new[] { 25f, -25f, 12f, 50f, -6f })
            for (float t = 0f; t < 30f; t += CalibratedModel.Dt)
            {
                pilot.Step(Quaternion.AngleAxis(t < 20f ? side : 0f, Vector3.up) * pilot.Level);
                least = Mathf.Min(least, pilot.Power);
            }
        return first > 0f ? least / first : -1f;
    }

    public static void Run(InstructorParams prm, Action<bool, string> expect)
    {
        Console.WriteLine();
        Console.WriteLine("Hard turns that go on and on, 470 to 680 km/h:");
        InstructorParams old = InstructorSim.Clone(prm);
        old.Legacy154 = true;
        foreach (Craft craft in Crafts)
        {
            Sum was = Round(craft, old), now = Round(craft, prm), onto = Onto(craft, old), into = Onto(craft, prm);
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "  {0}: {1} of {2} rocked in 1.5.4, by up to {3:0} deg of bank, {4} now, up to {5:0.0} deg; {6:0.0} and {7:0.0} deg/s, sinking by {8:0.0} and {9:0.0} m/s; within 10 deg of an aim after {10:0.00} and {11:0.00} s",
                craft.Name, was.Rocking, was.Flown, was.Widest, now.Rocking, now.Widest, was.Rate, now.Rate, was.Sinks, now.Sinks, onto.There, into.There));
            if (craft.Name == "KR-67") expect(was.Rocking > was.Flown / 2, "the model shows the rocking of 1.5.4");
            expect(now.Rocking == 0, craft.Name + ": does not rock in a hard turn");
            expect(now.Rate > was.Rate - 0.3 && into.There < onto.There + 0.1, craft.Name + ": turns as tightly and as soon as in 1.5.4");
            expect(now.Sinks < was.Sinks + 2.0, craft.Name + ": a hard turn costs no more height than in 1.5.4");
        }

        // Stores, fuel, damage: more or less is left of the ailerons than that.
        foreach (float[] other in new[] { new[] { 0.6f, 1f }, new[] { 1.4f, 1f }, new[] { 1f, 0.6f }, new[] { 1f, 1.5f } })
        {
            Sum was = Round(Crafts[0], old, other[0], other[1]), now = Round(Crafts[0], prm, other[0], other[1]);
            expect(now.Rocking == 0, string.Format(CultureInfo.InvariantCulture, "KR-67 with ailerons {0:0.0} times as effective, {1:0.0} times as much of it left when the wing stalls: {2} of {3} rocked in 1.5.4, {4} now", other[1], other[0], was.Rocking, was.Flown, now.Rocking));
        }

        // The first of these turns, straight after the take-off.
        foreach (Craft craft in Crafts)
        {
            Sum was = Round(craft, old, 1f, 1f, true), now = Round(craft, prm, 1f, 1f, true);
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "  {0}, with nothing known of its ailerons before: {1} of {2} rocked in 1.5.4, by up to {3:0} deg of bank, {4} now, up to {5:0.0} deg; {6:0.0} and {7:0.0} deg/s, sinking by {8:0.0} and {9:0.0} m/s",
                craft.Name, was.Rocking, was.Flown, was.Widest, now.Rocking, now.Widest, was.Rate, now.Rate, was.Sinks, now.Sinks));
            expect(now.Rocking == 0 && now.Sinks < was.Sinks + 2.0, craft.Name + ": the first hard turn of a flight is as steady as the others");
        }

        // Rolling out of such a turn, or all through a slow one, there is little g and the wing is still stalled. What the ailerons
        // do then says nothing about the next roll.
        foreach (Craft craft in Crafts)
        {
            float was = Mathf.Min(Known(craft, old, 130f), Known(craft, old, 140f)), now = Mathf.Min(Known(craft, prm, 130f), Known(craft, prm, 140f));
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "  {0}: of the aileron power the mod knew, hard turns one after another left {1:0.00} in 1.5.4, {2:0.00} now", craft.Name, was, now));
            if (craft.Name == "FS-12") expect(was < 0.5f, "the model shows how 1.5.4 took the ailerons for too weak after hard turns at low speed");
            expect(now > 0.8f, craft.Name + ": hard turns do not spoil what the mod knows of the ailerons");
        }
    }
}
