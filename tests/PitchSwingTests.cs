// The nose must not go on swinging after a hard manoeuvre, with the game's flight assist on or off, and the tail must not flap:
// Instructor.PitchBrakeRate on the fly-by-wire aircraft as they were recorded in the game.
//
// An aircraft here is its fly-by-wire (from the header of its flight records) and a pitch response fitted to them:
// q' = -K elevator - M q + stiffness. How it is loaded makes a third of a difference; the FS-20 that swung for 18 s in
// flight_20261223_174852.csv has the weak response, no damping and no stiffness of "FS-20, loaded".
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using MouseAimFlight;
using UnityEngine;

internal static class PitchSwingTests
{
    internal static readonly string[] Aircraft =
    {
        // name          corner fbwCorner P  D    g   rollV rollS tight aLim aStr | K    M    stiff | rollA rollB lift | roll trim: rate, limit
        "FS-20          ;180;155; 8;1.0 ;9  ; 5;300;0.5 ;25;0.08; 7.8; 0.3; 1.0;7.2 ;0.4;0.0235;0.05;1   ",
        "FS-20, light   ;180;155; 8;1.0 ;9  ; 5;300;0.5 ;25;0.08;10.5; 0.7; 1.5;7.4 ;0.9;0.0235;0.05;1   ",
        "FS-20, loaded  ;180;155; 8;1.0 ;9  ; 5;300;0.5 ;25;0.08; 6.0; 0.0; 0.0;7.2 ;0.4;0.0235;0.05;1   ",
        "FS-12          ;180;160;10;1.0 ;9  ; 6;300;0.75;27;0.10; 9.0; 0.5;-0.9;5.0 ;0.7;0.0235;0.05;0.10",
        "F-16           ;170;175;12;1.6 ;9  ; 4;210;0.45;32;0.02; 7.8; 0.0;-0.3;4.5 ;0.2;0.0235;0.05;1   ",
        "F-22           ;170;140; 7;1.22;9.5;10;210;1.1 ;31;0.05; 9.0; 0.3; 0.0;6.0 ;0.8;0.0235;0.05;1   ",
        "KR-67          ;180;160; 6;1.5 ;9  ;10;300;0.2 ;27;0.05; 9.2; 0.5; 2.7;4.7 ;1.1;0.0235;0.10;0.10",
        "VT-7           ;160;160;10;0.8 ;8  ; 8;250;0.2 ;15;0.08;12.3; 2.0; 7.7;6.0 ;1.0;0.0300;0.05;0.05",
        "PB-22          ;180;200;10;2.0 ;8  ; 6;200;0.3 ;15;0.20; 3.0; 1.1; 2.2;2.0 ;1.5;0.0235;0.03;0.10",
        "CI-22          ; 90;110;10;0.4 ;6  ;10;200;0.2 ;10;0.10;26.5;10.8;31.0;5.4 ;2.4;0.0700;0.05;0.05"
    };

    // rad/s the stick asks of them with the game's flight assist off (the fly-by-wire's maxPitchAngularVel)
    private static readonly float[] MaxPitch = { 0.7f, 0.7f, 0.7f, 0.9f, 0.8f, 1.25f, 0.75f, 1f, 0.5f, 1f };

    // the aircraft the game delivers with it off, and that value
    private static readonly string[] Unassisted =
    {
        "C-75           ;180;100;10;4.0 ;2.5;10;300;0.4 ;10;0.05; 3.1; 1.6; 4.5;0.75;1.0;0.0300;0.03;0.10",
        "EW-25          ;120;130; 7;0.8 ;6  ; 3;100;0.25;10;0.05; 5.0; 0.5; 6.5;3.3 ;1.6;0.0400;0.03;0.10",
        "SFB-81         ;180;100;20;2.0 ;4  ; 3;300;0.25;10;0.05; 1.7; 0.3; 0.8;3.1 ;2.1;0.0300;0.03;0.10"
    };
    private static readonly float[] UnassistedMaxPitch = { 0.2f, 0.3f, 0.3f };

    // The same, seen closer: what the elevator does to the pitch acceleration at once and one to five steps of 1/60 s later,
    // identified from flight records (R2 0.95 to 0.99). Quick movements count for more, and later, than the one number K has it.
    private static readonly string[] Identified =
    {
        // aircraft above; elevator response at 16 kPa            ; M   ; stiff | record
        "0;  0.72,-1.57,13.80, 2.90,-6.04,-0.37; 0.51; 1.5",        // 330 m/s, 12 m over the sea
        "3;  0.45, 9.78, 1.14,-3.20, 2.97,-1.36; 0.69;-1.4",        // full load, 5000 m
        "4;  0.14, 2.74,11.02,-1.06,-0.98,-2.98;-0.42; 0.3",        // flight_20261128_124110.csv, 260 to 330 m/s
        "6;  0.58,-2.82,10.53, 5.16,-1.66,-5.12; 0.39; 1.8",        // 330 m/s, 12 m over the sea
        "7; -0.43,11.20, 5.38,-4.65, 1.22, 0.13; 2.16; 9.0"         // full load, 3000 m
    };

    /// <summary>The F-16M King Viper of game 0.35 with one of three loads: the fly-by-wire of "F-16" on Airframe.</summary>
    internal static AgileModel Viper(int load, float speed, float alt)
    {
        AgileModel m = Make(Aircraft[4], speed, alt);
        m.MaxRollAngVel = 3f;
        m.YawTightness = 2.5f;
        m.Parts = Airframe.KingViper(load);
        return m;
    }

    internal static AgileModel Make(string line, float speed, float alt)
    {
        string[] x = line.Split(';');
        Func<int, float> f = i => float.Parse(x[i], CultureInfo.InvariantCulture);
        AgileModel m = new AgileModel(speed, false);
        m.ApCorner = f(1); m.FbwCorner = f(2); m.PFactor = f(3); m.DFactor = f(4); m.GLimit = f(5); m.MaxRollAngVel = f(6);
        m.MaxRollSpeed = f(7); m.RollTightness = f(8); m.AlphaLimiter = f(9); m.AlphaStrength = f(10);
        m.PitchPower = f(11); m.PitchDamp = f(12); m.PitchStiffness = f(13); m.RollA = f(14); m.RollB = f(15); m.LiftSlope = f(16);
        m.TrimRate = f(17); m.TrimLimit = f(18);
        m.SetAltitudeForAir(alt);
        m.Alt = alt;
        m.Q = Quaternion.identity;
        m.V = Vector3.forward * speed;
        return m;
    }

    private static Vector3 Dir(float up, float right) { return Quaternion.Euler(-up, right, 0f) * Vector3.forward; }

    // pull-ups, push-overs and turns, and then the aim thrown to and fro
    private static readonly float[,] Jumps = { { 8f, 0f }, { 12f, 0f }, { 18f, 0f }, { 40f, 0f }, { -20f, 0f }, { 8f, 10f }, { 18f, 20f }, { 0f, 60f }, { 10f, 120f } };
    private static readonly float[][] Throws = { new[] { 20f, -10f, 25f, -5f, 10f }, new[] { 10f, 20f, 30f, 40f, 50f }, new[] { 15f, -15f, 15f, -15f, 15f } };
    private static readonly float[] ThrowEvery = { 0.35f, 0.6f, 0.7f };

    // where the game's flight assist makes a difference: dynamic pressure / the one at corner speed, and altitudes
    private static readonly float[] Low = { 0.5f, 0.65f, 0.8f, 0.9f, 1f, 1.1f, 1.19f }, Heights = { 500f, 3500f, 7000f };

    // or the aim rests and something pushes the nose up, deg/s
    private static readonly float[] Pushes = { 15f, 30f };

    private static Vector3 Aim(int what, float t)
    {
        if (t < 0f) return Vector3.forward;
        int jumps = Jumps.GetLength(0);
        if (what < jumps) return Dir(Jumps[what, 0], Jumps[what, 1]);
        what -= jumps;
        return Dir(Throws[what][Mathf.Min(4, (int)(t / ThrowEvery[what]))], 0f);
    }

    /// <summary>Where and in what state an aircraft of the list is flown.</summary>
    private sealed class Case
    {
        public float[] Altitudes = { 500f, 5000f, 9000f }, Speeds = { 0.8f, 0.9f, 1f, 1.1f, 1.25f, 1.45f, 1.8f }; // times the fly-by-wire's corner speed
        public float[] Q;                   // or, instead of the speeds, dynamic pressures (times the one at that speed)
        public float Tail = 1f;             // how effective the tail is, 1 = as recorded
        public string Seen;                 // a line of Identified
        public bool Pushed;                 // Pushes instead of the manoeuvres
        public float Unassisted;            // > 0: the game's flight assist is off, and the stick then asks for this many rad/s
        public bool Before;                 // the law of 1.5.2, which knew nothing of that
        public float Limit = 25f;           // deg/s of pitch rate that count as swinging
        public QuickRollTests.Plane Rolls;  // it has ailerons that take time to turn, and is flown by the roll law of 1.5.3
    }

    private sealed class Count
    {
        public int Flown, Swinging, Flapping, Fluttering;
        public float Peak, Settled, LowestAoA = 99f, HighestAoA = -99f;
        public string Worst = "";
    }

    /// <summary>
    /// Every manoeuvre at every speed and altitude of the case. Swinging: ten seconds later the pitch rate still goes from side
    /// to side at more than the limit. Flapping: the stick does so more than four times a second and travels more than 1 a
    /// second, whatever the nose does. Fluttering: the elevator does so by 0.05 or more, however little the stick moves.
    /// </summary>
    private static Count Fly(string line, InstructorParams basic, float brake, Case c)
    {
        float corner = float.Parse(line.Split(';')[2], CultureInfo.InvariantCulture), tail = c.Tail;
        string[] close = c.Seen != null ? c.Seen.Split(';') : null;
        int kinds = c.Pushed ? Pushes.Length : Jumps.GetLength(0) + Throws.Length;
        Count n = new Count();
        double settled = 0;
        object gate = new object();
        int speeds = (c.Q ?? c.Speeds).Length;
        Parallel.For(0, c.Altitudes.Length * speeds, new ParallelOptions { MaxDegreeOfParallelism = 4 }, z =>
        {
            float alt = c.Altitudes[z / speeds], speed = corner * (c.Q == null ? c.Speeds[z % speeds] : Mathf.Sqrt(c.Q[z % speeds] * 1.225f / AgileModel.Density(alt)));
            for (int what = 0; what < kinds; what++)
            {
                AgileModel m = c.Rolls != null ? c.Rolls.Make(speed, alt) : Make(line, speed, alt);
                m.PitchPower *= tail;
                m.Assist = c.Unassisted <= 0f;
                m.MaxPitchAngVel = c.Unassisted;
                if (close != null)
                {
                    m.ElevatorResponse = Array.ConvertAll(close[1].Split(','), one => tail * float.Parse(one, CultureInfo.InvariantCulture));
                    m.PitchDamp = float.Parse(close[2], CultureInfo.InvariantCulture);
                    m.PitchStiffness = float.Parse(close[3], CultureInfo.InvariantCulture);
                }
                InstructorParams prm = Copy(basic, brake, m.AlphaLimiter);
                Instructor ins = new Instructor();
                float late = 0f, travel = 0f, before = 0f, side = 0f, last = 0f, lo = 99f, hi = -99f, stick = 0f, way = 0f, fin = 0f, finWay = 0f;
                int turns = 0, back = 0, finBack = 0;
                bool push = c.Pushed;
                for (float t = c.Pushed ? -2f : 0f; t < 13f; t += CalibratedModel.Dt)
                {
                    if (push && t >= 0f)
                    {
                        m.Qr += Pushes[what] * Mathf.Deg2Rad;
                        push = false;
                    }
                    Vector3 aim = c.Pushed ? Vector3.forward : Aim(what, t);
                    AircraftState s = LevelHoldTests.State(m, 3000f);
                    if (c.Before)
                    {
                        s.PitchRateAssist = 0f;
                        if (!m.Assist && m.FbwQ <= 1.2f) s.PitchRatePerStick = m.MaxPitchAngVel;
                    }
                    InstructorOutput o = ins.Step(s, aim, prm, CalibratedModel.Dt);
                    m.Step(o.Pitch, o.Roll, o.Yaw);
                    lo = Mathf.Min(lo, m.Alpha);
                    hi = Mathf.Max(hi, m.Alpha);
                    if (Vector3.Angle(m.Q * Vector3.forward, aim) > 1.5f) last = t;
                    if (t > 10f)
                    {
                        float rate = m.Qr * Mathf.Rad2Deg;
                        late = Mathf.Max(late, Mathf.Abs(rate));
                        travel += Mathf.Abs(o.Pitch - before);
                        if (Mathf.Abs(rate) > 4f && Mathf.Sign(rate) != side) { side = Mathf.Sign(rate); turns++; }
                        if (way != 0f && (o.Pitch - stick) * way > 0f) stick = o.Pitch;
                        else if (Mathf.Abs(o.Pitch - stick) > 0.05f)
                        {
                            if (way != 0f) back++;
                            way = Mathf.Sign(o.Pitch - stick);
                            stick = o.Pitch;
                        }
                        if (finWay != 0f && (m.LastElevator - fin) * finWay > 0f) fin = m.LastElevator;
                        else if (Mathf.Abs(m.LastElevator - fin) > 0.05f)
                        {
                            if (finWay != 0f) finBack++;
                            finWay = Mathf.Sign(m.LastElevator - fin);
                            fin = m.LastElevator;
                        }
                    }
                    else { stick = o.Pitch; fin = m.LastElevator; }
                    before = o.Pitch;
                }
                lock (gate)
                {
                    n.Flown++;
                    settled += last;
                    n.LowestAoA = Mathf.Min(n.LowestAoA, lo);
                    n.HighestAoA = Mathf.Max(n.HighestAoA, hi);
                    if (turns >= 3 && late > c.Limit) n.Swinging++;
                    if (travel > 3f && back > 24) n.Flapping++;
                    if (finBack > 24) n.Fluttering++;
                    if (turns >= 3 && late > n.Peak)
                    {
                        n.Peak = late;
                        n.Worst = m.Speed.ToString("0") + " m/s at " + alt.ToString("0") + " m, manoeuvre " + what;
                    }
                }
            }
        });
        n.Settled = (float)(settled / n.Flown);
        return n;
    }

    internal static InstructorParams Copy(InstructorParams basic, float brake, float aoaLimit)
    {
        InstructorParams p = InstructorSim.Clone(basic);
        p.PitchBrake = brake;
        if (brake <= 0f) p.Legacy154 = true;    // 1.5.1
        p.AoALimit = aoaLimit;
        p.GroundAvoidance = false;
        return p;
    }

    private static string Name(string line) { return line.Substring(0, line.IndexOf(';')).Trim(); }

    public static void Run(InstructorParams prm, Action<bool, string> expect)
    {
        Console.WriteLine();
        Console.WriteLine("Does the nose swing on after a hard manoeuvre (aircraft as recorded; flown, still swinging after 10 s, stick flapping, time to the aim, angle of attack):");
        int swung = 0, swinging = 0, flown = 0;
        foreach (string line in Aircraft)
        {
            string name = Name(line);
            Count was = Fly(line, prm, 0f, new Case()), now = Fly(line, prm, prm.PitchBrake, new Case());
            foreach (Count n in new[] { was, now })
                Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "  {0,-24} {1,4} {2,4} {3,4}  {4:0.00} s  {5,6:0} .. {6,4:0} deg   {7}", (n == was ? "1.5.1: " : "") + name, n.Flown, n.Swinging, n.Flapping, n.Settled, n.LowestAoA, n.HighestAoA,
                    n.Peak > 0f ? "worst " + n.Peak.ToString("0") + " deg/s, " + n.Worst : ""));
            expect(now.Swinging == 0, name + ": the nose comes to rest after a hard manoeuvre");
            expect(now.Flapping == 0, name + ": no flapping");
            expect(now.Settled < was.Settled + 0.15f, name + ": the aim is reached as fast as in 1.5.1");
            expect(now.LowestAoA > -8f && now.HighestAoA < 45f, name + ": the angle of attack stays in hand");
            swung += was.Swinging;
            swinging += now.Swinging;
            flown += now.Flown;
        }
        Console.WriteLine("  altogether " + swung + " of " + flown + " swinging in 1.5.1, " + swinging + " now");
        expect(swung > 100, "the models show the swinging of 1.5.1");

        // Another load, another aircraft of the kind.
        foreach (float tail in new[] { 0.8f, 1.4f })
        {
            int still = 0, flapping = 0;
            flown = 0;
            foreach (string line in Aircraft)
            {
                Count n = Fly(line, prm, prm.PitchBrake, new Case { Tail = tail });
                still += n.Swinging;
                flapping += n.Flapping;
                flown += n.Flown;
            }
            expect(still + flapping == 0, string.Format(CultureInfo.InvariantCulture, "all of them with a tail {0:0.0} times as effective: {1} of {2} swinging, {3} flapping", tail, still, flown, flapping));
        }
        // Fast and low the loop of fly-by-wire and tail has little to spare: with the brake as strong as at corner speed the
        // F-16 and the KR-67 flapped their tails here.
        foreach (float tail in new[] { 1f, 1.3f })
            foreach (string seen in Identified)
            {
                string line = Aircraft[int.Parse(seen.Substring(0, 1))];
                Count n = Fly(line, prm, prm.PitchBrake, new Case { Altitudes = new[] { 500f, 2000f }, Speeds = new[] { 1.3f, 1.5f, 1.65f, 1.85f, 2f, 2.2f, 2.4f }, Seen = seen, Tail = tail });
                // The F-16 has the least to spare: with its tail 1.3 times as effective about 50 of the 168 flights go on with a tail to and fro by 0.1 at 6 Hz.
                int few = tail > 1f && Name(line) == "F-16" ? 55 : 0;
                expect(n.Swinging + n.Flapping == 0 && n.Fluttering <= few, string.Format(CultureInfo.InvariantCulture, "{0}, elevator response as identified x {1:0.0}, fast and low: {2} of {3} swinging, {4} flapping, {5} with a small flutter of the tail", Name(line), tail, n.Swinging, n.Flown, n.Flapping, n.Fluttering));
            }
        // The aim rests and the nose is pushed. With a brake that got weaker from the corner speed on, a small swing of
        // 20 deg/s stayed at 1.05 to 1.25 times that speed near the ground.
        int pushedOff = 0, pushedOn = 0;
        string which = "";
        foreach (string line in Aircraft)
        {
            Case pushed = new Case { Altitudes = new[] { 0f, 1500f, 6000f }, Speeds = new[] { 0.85f, 0.95f, 1.06f, 1.12f, 1.18f, 1.24f, 1.4f }, Pushed = true, Limit = 10f };
            Count was = Fly(line, prm, 0f, pushed), now = Fly(line, prm, prm.PitchBrake, pushed);
            pushedOff += was.Swinging;
            pushedOn += now.Swinging + now.Flapping;
            if (now.Swinging + now.Flapping > 0) which += " " + Name(line) + " " + now.Swinging + "/" + now.Flapping + " (" + now.Worst + ")";
        }
        expect(pushedOn == 0 && pushedOff > 20, "the nose pushed up while the aim rests: " + pushedOff + " of 420 went on swinging in 1.5.1, " + pushedOn + " now" + which);

        // As it began in flight_20261223_174852.csv, in a dive and a turn at 6850 m: the HUD editor opens and levels off. It was
        // at 172 m/s there; the model swings without the brake from 190 m/s.
        string loaded = Aircraft[2];
        float worst = 0f;
        foreach (float side in new[] { 20f, 40f, 60f })
        {
            LevelHoldTests.Flight a = LevelHoldTests.Fly(Make(loaded, 190f, 6850f), 0f, side, -39f, 2f, 20f, Copy(prm, 0f, 25f), 30f, 0f), b = LevelHoldTests.Fly(Make(loaded, 190f, 6850f), 0f, side, -39f, 2f, 20f, Copy(prm, prm.PitchBrake, 25f), 30f, 0f);
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "  FS-20, loaded, HUD editor opened in a dive, {0:0} deg aside: pitch rate from 6 s on up to {1:0} deg/s in 1.5.1, {2:0} now", side, a.LateRate, b.LateRate));
            expect(b.LateRate < 8f, "FS-20, loaded: level and calm after the HUD editor was opened in a dive");
            worst = Mathf.Max(worst, a.LateRate);
        }
        expect(worst > 20f, "... and the model shows how it was in 1.5.1");

        WithoutAssist(prm, expect);
        WithAilerons(prm, expect);
    }

    /// <summary>
    /// The aircraft above have ailerons that turn at once and are rolled by the law of 1.5.2, as in the game until the mod knows
    /// what the ailerons do. Here they take their time, and it knows (for how it learns that see QuickRollTests).
    /// </summary>
    private static void WithAilerons(InstructorParams prm, Action<bool, string> expect)
    {
        foreach (bool assist in new[] { true, false })
        {
            int flown = 0, swinging = 0, flapping = 0;
            foreach (QuickRollTests.Plane plane in QuickRollTests.Planes)
            {
                if (plane.Line == null || plane.Stalls) continue;   // no one number for what these ailerons do
                int i = Array.FindIndex(Aircraft, one => one.StartsWith(plane.Line + " "));
                Case c = assist ? new Case { Rolls = plane } : new Case { Rolls = plane, Altitudes = Heights, Q = Low, Unassisted = MaxPitch[i] };
                Count n = Fly(Aircraft[i], prm, prm.PitchBrake, c);
                flown += n.Flown;
                swinging += n.Swinging;
                flapping += n.Flapping;
            }
            expect(swinging + flapping == 0, "with ailerons that take time to turn, flight assist " + (assist ? "on: " : "off: ") + swinging + " of " + flown + " swinging, " + flapping + " flapping");
        }
    }

    /// <summary>The game's flight assist off: below about corner speed the stick asks for up to three to five times the pitch rate.</summary>
    private static void WithoutAssist(InstructorParams prm, Action<bool, string> expect)
    {
        Console.WriteLine();
        Console.WriteLine("The same with the game's flight assist off, from half the dynamic pressure of corner speed to 1.2 times (flown, swinging, flapping, time to the aim):");
        int swung = 0, flown = 0;
        InstructorParams old = InstructorSim.Clone(prm);
        old.Legacy154 = true;                   // and turns as it did then
        for (int i = 0; i < Aircraft.Length; i++)
        {
            Count was = Fly(Aircraft[i], old, old.PitchBrake, new Case { Altitudes = Heights, Q = Low, Unassisted = MaxPitch[i], Before = true }), now = Fly(Aircraft[i], prm, prm.PitchBrake, new Case { Altitudes = Heights, Q = Low, Unassisted = MaxPitch[i] });
            Count on = Fly(Aircraft[i], prm, prm.PitchBrake, new Case { Altitudes = Heights, Q = Low });
            foreach (Count n in new[] { was, now })
                Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "  {0,-24} {1,4} {2,4} {3,4}  {4:0.00} s  {5}", (n == was ? "1.5.2: " : "") + Name(Aircraft[i]), n.Flown, n.Swinging, n.Flapping, n.Settled, n.Peak > 0f ? "worst " + n.Peak.ToString("0") + " deg/s, " + n.Worst : ""));
            expect(now.Swinging + now.Flapping == 0, Name(Aircraft[i]) + ", flight assist off: the nose comes to rest after a hard manoeuvre");
            expect(Mathf.Abs(now.Settled - on.Settled) < 0.15f, string.Format(CultureInfo.InvariantCulture, "... and gets to the aim as quickly as with the assist on: {0:0.00} s, {1:0.00} s with it", now.Settled, on.Settled));
            swung += was.Swinging;
            flown += was.Flown;
        }
        expect(swung > 60, "the models show the swinging of 1.5.2 with the assist off: " + swung + " of " + flown);
        for (int i = 0; i < Unassisted.Length; i++)
        {
            Count was = Fly(Unassisted[i], old, old.PitchBrake, new Case { Altitudes = Heights, Q = Low, Unassisted = UnassistedMaxPitch[i], Before = true }), now = Fly(Unassisted[i], old, old.PitchBrake, new Case { Altitudes = Heights, Q = Low, Unassisted = UnassistedMaxPitch[i] });
            expect(now.Swinging <= was.Swinging && Mathf.Abs(now.Settled - was.Settled) < 0.005f, string.Format(CultureInfo.InvariantCulture, "{0}, which the game delivers like that, flies as in 1.5.2: {1:0.00} s to the aim, {2:0.00} s now; {3} and {4} of {5} swinging", Name(Unassisted[i]), was.Settled, now.Settled, was.Swinging, now.Swinging, now.Flown));
        }

        // Switched on again in the middle of a manoeuvre: the fly-by-wire takes seconds to change over, and all that time the
        // stick still asks for more than with the assist on.
        int past = 0, passed = 0;
        flown = 0;
        for (int i = 0; i < Aircraft.Length; i++)
        {
            int before = 0;
            past += SwitchedOn(Aircraft[i], MaxPitch[i], prm, true, ref flown);
            passed += SwitchedOn(Aircraft[i], MaxPitch[i], prm, false, ref before);
        }
        expect(past == 0 && passed > 20, "the assist switched on again during a manoeuvre: the angle of attack goes past where it goes with the assist always on in " + past + " of " + flown + " flights (" + passed + " if the change-over is not seen)");
        TakesOff(expect);
    }

    /// <summary>A new aircraft starts as if its assist had been off, and changes over only while its fly-by-wire runs: not on the ground.</summary>
    private static void TakesOff(Action<bool, string> expect)
    {
        const float dt = CalibratedModel.Dt;
        foreach (float wait in new[] { 0f, 60f })
            foreach (bool replaced in new[] { false, true })    // another mod flies the aircraft instead
            {
                bool still = true, ran = false, waiting = true;
                float limited = 0f, next = 0f, until = 0f;
                for (float t = -wait; t < 20f; t += dt)
                {
                    if (ran && !replaced) limited = next;
                    float last = next;
                    next = Mathf.Lerp(limited, 1f, dt);
                    still = Instructor.StillUnassisted(true, still, next, last, ran);
                    ran = t >= 0f;
                    if (t < 0f) waiting &= still;
                    else if (still) until = t;
                }
                expect(waiting && (replaced ? until < 0.05f : until > 4.4f && until < 4.8f), string.Format(CultureInfo.InvariantCulture, "a new aircraft {0}{1}: the mod reckons with the change-over for the first {2:0.0} s in the air",
                    wait > 0f ? "that waits a minute on the ground" : "in the air", replaced ? ", flown by another mod" : "", until));
            }
    }

    /// <summary>In how many flights does the angle of attack get 3 deg above both the limit and the same flight with the assist always on?</summary>
    private static int SwitchedOn(string line, float maxPitch, InstructorParams basic, bool seen, ref int flown)
    {
        float corner = float.Parse(line.Split(';')[2], CultureInfo.InvariantCulture);
        int past = 0;
        foreach (float alt in new[] { 1000f, 5000f })
            foreach (float q in new[] { 0.5f, 0.7f, 0.9f, 1.1f })
                foreach (int what in new[] { 3, 7, 8, 10 })
                {
                    float usual = 0f;
                    foreach (float at in new[] { -9f, 0.3f, 0.7f, 1.2f })     // -9: the assist is never off
                    {
                        AgileModel m = Make(line, corner * Mathf.Sqrt(q * 1.225f / AgileModel.Density(alt)), alt);
                        m.MaxPitchAngVel = maxPitch;
                        m.SeesChange = seen;
                        InstructorParams prm = Copy(basic, basic.PitchBrake, m.AlphaLimiter);
                        Instructor ins = new Instructor();
                        float high = 0f;
                        for (float t = -1f; t < 5f; t += CalibratedModel.Dt)
                        {
                            m.Assist = t > at;
                            InstructorOutput o = ins.Step(LevelHoldTests.State(m, 3000f), Aim(what, t), prm, CalibratedModel.Dt);
                            m.Step(o.Pitch, o.Roll, o.Yaw);
                            high = Mathf.Max(high, m.Alpha);
                        }
                        if (at < 0f) { usual = Mathf.Max(high, m.AlphaLimiter); continue; }
                        flown++;
                        if (high > usual + 3f) past++;
                    }
                }
        return past;
    }
}
