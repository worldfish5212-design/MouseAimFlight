// How steeply an aircraft may bank near the ground (Instructor.BankLimit): the lower wing tip keeps WingtipClearance.
//
// Until 1.5.3 the mod measured only what is still a child of the aircraft's object in flight, which is little more than the
// fuselage: the span came out at 37 to 80 % of what it is, and it took the wings to be at the height of the wheels. For six of
// eleven aircraft (the VT-7 only just, and only with the missiles on its wing tips) the bank it allowed takes the tip to the
// ground; for the others the two mistakes cancelled out more or less.
// Besides, it went by the height of the moment, though the aircraft sinks on while its wings come level, and it let go
// altogether below the height at which an aircraft counts as being on the ground: with the aim to the side a C-75 on
// approach put a wing into the sea. Descents() flies that.
using System;
using System.Collections.Generic;
using System.Globalization;
using MouseAimFlight;
using UnityEngine;

internal static class BankLimitTests
{
    /// <summary>
    /// The wing tips as the game has them (0.35.4, tests/ingame, -Outline: 200 m/s, gear up, with the weapons an aircraft has by
    /// default; the tips of the FS-12 and the VT-7 are the missiles on their rails).
    /// </summary>
    internal sealed class Wing
    {
        public string Name;
        public float Side, Up, Ahead;   // m from the aircraft's origin: the farthest, the lowest and the rearmost of the tips
        public float Origin;            // m: the origin above the wheels
        public float Before;            // m: the half span that 1.5.3 had
    }

    internal static readonly Wing[] Wings =
    {
        new Wing { Name = "FS-20", Side = 4.65f, Up = -0.27f, Ahead = -4.08f, Origin = 2.3f, Before = 2.4f },
        new Wing { Name = "FS-12", Side = 5.83f, Up = -0.49f, Ahead = -1.54f, Origin = 2.55f, Before = 2.7f },
        new Wing { Name = "VT-7", Side = 5.25f, Up = 0.12f, Ahead = -2.89f, Origin = 1.7f, Before = 2.0f },
        new Wing { Name = "T/A-30", Side = 6.1f, Up = 0.38f, Ahead = -1.81f, Origin = 1.9f, Before = 2.3f },
        new Wing { Name = "EW-25", Side = 9.1f, Up = 0.07f, Ahead = -3.53f, Origin = 2.4f, Before = 3.4f },
        new Wing { Name = "KR-67", Side = 7.11f, Up = -0.03f, Ahead = -2.46f, Origin = 2.3f, Before = 5.7f },
        new Wing { Name = "A-19", Side = 9f, Up = -0.4f, Ahead = -1.23f, Origin = 2.5f, Before = 5.7f },
        new Wing { Name = "CI-22", Side = 5.82f, Up = -0.03f, Ahead = 0f, Origin = 2f, Before = 3.5f },
        new Wing { Name = "AB-4", Side = 14.67f, Up = -0.51f, Ahead = -5.17f, Origin = 2.8f, Before = 9.5f },
        new Wing { Name = "SFB-81", Side = 18.25f, Up = -0.52f, Ahead = -6.96f, Origin = 4.15f, Before = 11f },
        new Wing { Name = "C-75", Side = 37.49f, Up = 2.06f, Ahead = -18.47f, Origin = 4.62f, Before = 22.5f }
    };

    private static AircraftState At(Wing w, float wheels, float pitch, float heading, float bank)
    {
        AircraftState s = new AircraftState();
        s.Rotation = Quaternion.Euler(-pitch, heading, -bank);
        s.RadarAltitude = wheels;
        s.HalfSpan = w.Side;
        s.TipUp = w.Up;
        s.TipAhead = w.Ahead;
        s.OriginHeight = w.Origin;
        return s;
    }

    /// <summary>The lower of the two tips above the ground.</summary>
    private static float Tip(AircraftState s)
    {
        float low = float.MaxValue;
        for (int side = -1; side <= 1; side += 2)
            low = Mathf.Min(low, s.RadarAltitude + s.OriginHeight + (s.Rotation * new Vector3(side * s.HalfSpan, s.TipUp, s.TipAhead)).y);
        return low;
    }

    public static void Run(InstructorParams prm, Action<bool, string> expect)
    {
        CultureInfo ci = CultureInfo.InvariantCulture;
        float keep = prm.WingtipClearance, alpha = prm.AoALimit;
        List<string> touching = new List<string>();
        string worst = "", strict = "", free = "";
        float lowest = float.MaxValue, most = 0f;
        foreach (Wing w in Wings)
        {
            float before = float.MaxValue;
            // (1.5.3 had a limit only from a metre more than the origin's height on; it is worst where that limit ends)
            for (float at = w.Origin + 0.75f; at < w.Side + 10f; at += 0.25f)
            {
                float wheels = at < w.Origin + 1f ? Mathf.Max(w.Origin + 1f, keep + w.Before) : at;
                float old = wheels - keep >= w.Before ? 90f : Mathf.Asin((wheels - keep) / w.Before) * Mathf.Rad2Deg;
                before = Mathf.Min(before, Tip(At(w, wheels, 0f, 0f, old)));
            }
            for (float wheels = 0f; wheels < w.Side + 10f; wheels += 0.25f)
            {
                for (float pitch = -20f; pitch <= 40f; pitch += 5f)
                {
                    float limit = Instructor.BankLimit(At(w, wheels, pitch, 70f, 0f), keep) * Mathf.Rad2Deg;
                    string where = w.Name + ", wheels at " + wheels.ToString("0.0", ci) + " m, pitch " + pitch.ToString("0", ci);
                    if (limit > 179f)
                    {
                        for (float bank = 0f; bank <= 180f; bank += 2f)
                            if (Tip(At(w, wheels, pitch, 70f, bank)) < keep - 0.01f) { free = where + ", bank " + bank.ToString("0", ci); break; }
                        continue;
                    }
                    if (limit <= 2.001f) continue;                          // even level wings do not keep the clearance
                    float tip = Tip(At(w, wheels, pitch, 70f, -limit));     // to the left; the other side is the same
                    if (tip < lowest) { lowest = tip; worst = where + ", bank " + limit.ToString("0.0", ci); }
                    // with the nose down it does not count on the rear end of the tip being higher
                    float more = pitch >= 0f ? Tip(At(w, wheels, pitch, 70f, limit)) - keep : 0f;
                    if (more > most) { most = more; strict = where + ", bank " + limit.ToString("0.0", ci); }
                }
            }
            if (before < 0f) touching.Add(w.Name + " " + (-before).ToString("0.00", ci));
        }
        expect(lowest > keep - 0.01f, "bank limit: at the limit no wing tip comes below " + keep.ToString("0.0", ci) + " m, whatever the height and the pitch angle (lowest " + lowest.ToString("0.00", ci) + " m: " + worst + ")");
        expect(free.Length == 0, "bank limit: where there is none, no bank brings a tip lower either" + (free.Length > 0 ? " (but " + free + ")" : ""));
        expect(most < 0.01f, "bank limit: and it is never stricter than that takes (" + most.ToString("0.00", ci) + " m to spare at most" + (strict.Length > 0 ? ": " + strict : "") + ")");
        expect(touching.Count == 6, "bank limit: what 1.5.3 allowed takes " + touching.Count + " of " + Wings.Length + " aircraft with a tip into the ground (m deep: " + string.Join(", ", touching.ToArray()) + ")");

        // without the height of the wings, and with the nose level, it is the law of 1.5.3, with whatever span it is given
        AircraftState plain = new AircraftState();
        plain.Rotation = Quaternion.identity;
        plain.HalfSpan = 11f;
        float off = 0f;
        for (plain.RadarAltitude = 2f; plain.RadarAltitude < 12f; plain.RadarAltitude += 0.5f)
            off = Mathf.Max(off, Mathf.Abs(Instructor.BankLimit(plain, keep) - Mathf.Max(Mathf.Asin((plain.RadarAltitude - keep) / 11f), 2f * Mathf.Deg2Rad)));
        expect(off < 1e-4f, "bank limit: with only a span known and the nose level it is what it was before");

        Circles(prm, expect);
        Descents(prm, expect);
        Held(prm, false, expect);
        Held(prm, true, expect);
        HeldSlow(prm, expect);
        HeldQuick(prm, expect);
        HeldSluggish(prm, expect);
        KeptDown(prm, expect);
        Spirals(prm, expect);
        HeldHigher(prm, expect);
        HighEnough(prm, expect);
        LowTurns(prm, expect);
        OutOfDives(prm, expect);
        LatePullOuts(prm, expect);
        BrokenOff(prm, expect);
        PulledUnder(prm, expect);
        GunRuns(prm, expect);
        DiveRuns(prm, expect);
        Reversals(prm, expect);
        Approaches(prm, expect);
        Idle(prm, expect);
        Final(prm, expect);
        Downhill(prm, expect);
        Edge(prm, expect);
        Runway(prm, expect);
        Reckless(prm, expect);
        Skid(prm, expect);
        prm.AoALimit = alpha;
    }

    private sealed class Craft
    {
        public string Name;
        public Wing Wing;
        public float Speed;
        public Func<float, AgileModel> Make;
    }

    private static Craft With(string wing, float speed, string note, Func<float, AgileModel> make)
    {
        return new Craft { Name = wing + note + " at " + speed.ToString("0", CultureInfo.InvariantCulture) + " m/s", Wing = Array.Find(Wings, one => one.Name == wing), Speed = speed, Make = make };
    }

    private static AgileModel Line(string name, float power, float damping, float ailerons, int late, float speed)
    {
        AgileModel m = PitchSwingTests.Make(Array.Find(PitchSwingTests.Aircraft, one => one.StartsWith(name + " ")), speed, 0f);
        m.RollA = power;
        m.RollB = damping;
        m.AileronSpeed = ailerons;
        m.AileronSteps = late;
        return m;
    }

    private static List<Craft> Crafts()
    {
        // The C-75 as it rolled in tests/ingame, -Low, at 90 to 140 m/s (three seconds from the ailerons' commands alone: within 1.7 deg/s).
        Func<float, AgileModel> transport = v =>
        {
            AgileModel m = LevelHoldTests.Transport(v, 0f);
            m.RollA = 1.3f;
            m.RollB = 2.36f;
            m.AileronSpeed = 1.4f;
            m.AileronSteps = 4;
            m.Lb = -1.9f;
            return m;
        };
        Func<float, AgileModel> light = v => Line("CI-22", 7.3f, 3.3f, 3.5f, 1, v);
        return new List<Craft>
        {
            With("C-75", 95f, "", transport), With("C-75", 130f, "", transport), With("C-75", 180f, "", transport),
            With("SFB-81", 180f, "'s wings on a C-75", v => LevelHoldTests.Transport(v, 0f)), With("EW-25", 130f, "'s wings on a CI-22", light), With("CI-22", 100f, "", light),
            With("KR-67", 150f, "", v => Line("KR-67", 9f, 2f, 1.5f, 0, v)), With("FS-20", 150f, "", v => new AgileModel(v, false)), With("FS-20", 250f, "", v => new AgileModel(v, false))
        };
    }

    /// <summary>How much of the roll response the instructor knows: all of it, what it learns on the way, or nothing to the end.</summary>
    private enum Response { Known, Learned, Never }

    private sealed class Flight
    {
        public float Tip = float.MaxValue, Wheels = float.MaxValue, Bank, There = -1f, At;
        public float Beyond;            // deg: how far the bank was beyond the limit below 10 m, for half a second on end
        public float Sank;              // m/s, where the wing tip touched
        public float Stuck;             // s: the longest time with the aim and the bank it takes far away, neither rolling nor pulling
        public float Down = -1f;        // s: when the wheels touched
        public float Steepest, Flattest = float.MaxValue;   // deg: the bank in the last 20 s
        public float Dive;              // deg: the steepest descent
    }

    /// <summary>What the held turns of a check come to. One that ends on the ground says nothing about how steady it was: it is counted by itself.</summary>
    private sealed class Tally
    {
        public int Flights, Down;       // Down: how many end on the ground
        public float Most, Low = float.MaxValue;    // deg by which the bank changes in the last 20 s, m: the lowest wing tip
        public string At = "", LowAt = "", DownAt = "";

        public void Add(Flight f, string how)
        {
            Flights++;
            if (f.Down >= 0f)
            {
                Down++;
                if (DownAt.IndexOf(how, StringComparison.Ordinal) < 0) DownAt += (DownAt.Length > 0 ? "; " : "") + how;
                return;
            }
            if (f.Steepest - f.Flattest > Most) { Most = f.Steepest - f.Flattest; At = f.Flattest.ToString("0", CultureInfo.InvariantCulture) + " to " + f.Steepest.ToString("0", CultureInfo.InvariantCulture) + " deg: " + how; }
            if (f.Tip < Low) { Low = f.Tip; LowAt = how; }
        }
    }

    /// <summary>The aircraft at sea level. The instructor is told how far its fly-by-wire lets the angle of attack go, as in the game.</summary>
    private static AgileModel Make(Craft c, float speed, InstructorParams prm)
    {
        AgileModel m = c.Make(speed);
        m.SetTips(c.Wing.Side, c.Wing.Up, c.Wing.Ahead, c.Wing.Origin);
        m.Rho = AgileModel.Density(0f);
        prm.AoALimit = m.AlphaLimiter;
        return m;
    }

    /// <summary>Flies it until the wheels touch the ground, which falls away to the north by so many degrees.</summary>
    /// <param name="level">s of level flight high up before it begins, to have the nose where level flight needs it. If the roll response
    /// is learned, what goes beyond the last 6 s are two gentle turns: in the game no low turn is the first time an aircraft rolls.</param>
    /// <param name="arrive">only until the nose is on the aim</param>
    /// <param name="tires">with the blackout protection, which is on by default: in the game it lets the pull go back from 8.5 to 7 g within the
    /// first ten seconds of a hard turn</param>
    private static Flight Fly(Craft c, float height, float path, float duration, InstructorParams prm, Response known, Func<float, AgileModel, float, Vector3> aimAt, float slope = 0f, float level = 0f, bool arrive = false, bool tires = false)
    {
        Wing w = c.Wing;
        AgileModel m = Make(c, c.Speed, prm);
        m.Q = Quaternion.Euler(-path - 2f, 0f, 0f);
        m.V = Quaternion.Euler(-path, 0f, 0f) * Vector3.forward * m.Speed;
        m.Alt = height;
        Instructor ins = new Instructor();
        RollMemory memory = new RollMemory(m, prm);
        Flight f = new Flight();
        float north = 0f, above = height, radar = height;
        float[] excess = new float[30];
        float still = 0f, blood = 1f;
        int step = 0;
        if (level > 0f) m.Alt = above = radar = 3000f;
        for (float t = -level; t < duration && above >= 0f && !(arrive && f.There >= 0f); t += CalibratedModel.Dt)
        {
            float gently = known == Response.Learned && t < 0.5f * (-level - 6f) ? 10f : 0f;
            Vector3 aim = t < 0f ? F4ETests.Dir(gently, Mathf.Clamp(-m.V.y * 0.5f, -3f, 3f) + 0.5f) : aimAt(t, m, above);
            if (step++ % 6 == 0) radar = above;     // ten times a second, as in the game
            AircraftState s = LevelHoldTests.State(m, radar);
            // (the guard is off as with the gear down; with the gear up no flying aircraft is on the ground: MouseAimController.OnGround)
            s.OnGround = !prm.GroundAvoidance && radar < w.Origin + 1f;
            if (known == Response.Learned) memory.Into(ref s, m);
            else if (known == Response.Never) s.RollAuthority = s.RollDamping = s.RollRateEff = s.AileronPower = s.AileronDamping = s.AileronSpeed = 0f;
            if (prm.LateBankLimit) { s.HalfSpan = w.Before; s.TipUp = s.TipAhead = s.OriginHeight = 0f; }
            if (tires)
            {
                blood = Mathf.Clamp(blood + (0.28f - 0.04f * Mathf.Abs(m.G)) * CalibratedModel.Dt, 0f, 1f);
                s.GLimit = blood >= 0.9f ? 0f : Mathf.Lerp(5.5f, 8.5f, Mathf.InverseLerp(0.55f, 0.9f, blood));
            }
            InstructorOutput o = ins.Step(s, aim, prm, CalibratedModel.Dt);
            m.Step(o.Pitch, o.Roll, o.Yaw);
            memory.Add(m);
            north += m.V.z * CalibratedModel.Dt;
            above = m.Alt + north * Mathf.Tan(slope * Mathf.Deg2Rad);
            if (t < 0f)
            {
                if (t + CalibratedModel.Dt >= 0f) { m.Alt = above = radar = height; north = 0f; }
                continue;
            }
            if (m.TipHeight < f.Tip)
            {
                if (f.Tip >= 0f) f.Sank = -m.V.y;
                f.Tip = m.TipHeight;
                f.At = t;
            }
            f.Wheels = Mathf.Min(f.Wheels, above);
            if (above < 0f) f.Down = t;
            f.Bank = Mathf.Max(f.Bank, Vector3.Angle(m.Q * Vector3.up, Vector3.up));
            f.Dive = Mathf.Max(f.Dive, Mathf.Asin(Mathf.Clamp(-m.V.y / m.Speed, -1f, 1f)) * Mathf.Rad2Deg);
            if (t > duration - 20f)
            {
                f.Steepest = Mathf.Max(f.Steepest, Vector3.Angle(m.Q * Vector3.up, Vector3.up));
                f.Flattest = Mathf.Min(f.Flattest, Vector3.Angle(m.Q * Vector3.up, Vector3.up));
            }
            excess[step % 30] = o.BankLimit > 0f && above < 10f ? Vector3.Angle(m.Q * Vector3.up, Vector3.up) - o.BankLimit : 0f;
            float all = float.MaxValue;
            foreach (float one in excess) all = Mathf.Min(all, one);
            f.Beyond = Mathf.Max(f.Beyond, all);
            if (f.There < 0f && t > 0.6f && Vector3.Angle(m.Q * Vector3.forward, aim) < 5f) f.There = t;
            // (hardly rolling: at less than a seventh of what the instructor takes such a wing to be able to)
            bool idle = Mathf.Abs(m.P) < 0.0225f * m.Speed / w.Side && -o.Pitch < 0.15f;
            still = idle && t > 0.6f && Vector3.Angle(m.Q * Vector3.forward, aim) > 40f && Mathf.Abs(o.RollError) > 60f ? still + CalibratedModel.Dt : 0f;
            f.Stuck = Mathf.Max(f.Stuck, still);
        }
        return f;
    }

    /// <summary>The nose's heading (deg to the right), and an aim that lies that much to the side of it.</summary>
    private static Vector3 Aside(AgileModel m, float right, float up)
    {
        Vector3 nose = m.Q * Vector3.forward;
        return F4ETests.Dir(Mathf.Atan2(nose.x, nose.z) * Mathf.Rad2Deg + right, up);
    }

    /// <summary>
    /// Round and round low over the ground at one height, the aim 40 deg to the side: to the right, then over to the left. Without a
    /// limit a wing touches.
    /// </summary>
    private static void Circles(InstructorParams prm, Action<bool, string> expect)
    {
        CultureInfo ci = CultureInfo.InvariantCulture;
        float keep = prm.WingtipClearance;
        int crafts = 0, touching = 0;
        foreach (Craft craft in Crafts())
        {
            Craft c = craft;
            float free = Mathf.Sqrt(c.Wing.Side * c.Wing.Side + c.Wing.Up * c.Wing.Up) + keep - c.Wing.Origin, low = float.MaxValue, bank = 0f, without = float.MaxValue;
            string at = "";
            foreach (float part in new[] { 0.95f, 0.75f, 0.55f })
            {
                float height = part * free;
                Func<float, AgileModel, float, Vector3> aim = (t, m, h) =>
                {
                    float up = Mathf.Clamp((height - h) * 0.3f - m.V.y * 0.5f, -4f, 7f);
                    return t < 5f ? F4ETests.Dir(0f, up + m.Alpha) : Aside(m, t < 15f ? 40f : -40f, up);
                };
                for (int i = 0; i < 3; i++)
                {
                    Flight f = Fly(c, height, 0f, 25f, prm, (Response)i, aim);
                    bank = Mathf.Max(bank, f.Bank);
                    if (f.Tip < low) { low = f.Tip; at = "wheels at " + height.ToString("0.0", ci) + " m, " + f.At.ToString("0.0", ci) + " s"; }
                }
                prm.WingtipClearance = 0f;
                without = Mathf.Min(without, Fly(c, height, 0f, 25f, prm, Response.Known, aim).Tip);
                prm.WingtipClearance = keep;
            }
            crafts++;
            if (without < 0f) touching++;
            expect(low > 0.5f, c.Name + ", circling low over the ground: the wing tip stays " + low.ToString("0.0", ci) + " m above it (" + at + "; bank up to " + bank.ToString("0", ci) + " deg; without a limit " + without.ToString("0.0", ci) + " m)");
        }
        expect(touching > crafts / 2, "without a limit a wing touches the ground in the circles of " + touching + " of these " + crafts);
    }

    /// <summary>
    /// Down to the ground in a turn that never ends, the aim always a little to the side and lifted only when the ground is near, and an
    /// approach down to the runway, over to the right and to the left all the way. With the limit of 1.5.3 a wing is lost in most of them.
    /// </summary>
    private static void Descents(InstructorParams prm, Action<bool, string> expect)
    {
        CultureInfo ci = CultureInfo.InvariantCulture;
        List<string> lost = new List<string>();
        int flights = 0;
        bool guard = prm.GroundAvoidance;
        foreach (Craft craft in Crafts())
        {
            Craft c = craft;
            Wing w = c.Wing;
            float free = Mathf.Sqrt(w.Side * w.Side + w.Up * w.Up) + prm.WingtipClearance - w.Origin, low = float.MaxValue, before = float.MaxValue;
            string at = "";
            foreach (string way in new[] { "spiral, 10 deg to the side", "spiral, 25 deg to the side", "approach" })
            {
                bool approach = way == "approach";
                float side = way.Contains("25") ? 25f : 10f;
                for (int i = 0; i < 4; i++)
                {
                    bool down = false;
                    prm.LateBankLimit = i == 3;
                    prm.GroundAvoidance = guard && !approach;     // (as with the gear down)
                    Flight f = Fly(c, free + (approach ? 30f : 60f), approach ? -3f : 0f, approach ? 60f : 40f, prm, i == 3 ? Response.Known : (Response)i, (t, m, h) =>
                    {
                        if (approach) return h < 1f ? F4ETests.Dir(0f, 6f) : F4ETests.Dir((int)(t / 4f) % 2 == 0 ? 12f : -12f, h < 8f ? -1f : -3f);
                        if (h < 0.8f * free + 25f) down = true;
                        return Aside(m, side, down ? 3f : -4f);
                    });
                    if (i == 3)
                    {
                        flights++;
                        if (f.Tip < 0f) lost.Add(c.Name + ", " + way);
                        before = Mathf.Min(before, f.Tip);
                    }
                    else if (f.Tip < low) { low = f.Tip; at = way + ", roll response " + new[] { "known", "learned on the way", "never learned" }[i]; }
                }
            }
            prm.LateBankLimit = false;
            prm.GroundAvoidance = guard;
            expect(low > 0.3f, c.Name + ", down to the ground while turning: the wing tip stays " + low.ToString("0.0", ci) + " m above it (" + at + "; with the limit of 1.5.3 " + before.ToString("0.0", ci) + " m)");
        }
        expect(lost.Count > flights / 2, "bank limit: with the one of 1.5.3 a wing touches the ground in " + lost.Count + " of these " + flights + " flights");
    }

    /// <summary>
    /// A turn held low for 45 s, the aim on the horizon or a little above it and always as far to the side. Without the limit the aircraft
    /// goes down in it, most of them to the ground. The bank has to settle: with nothing but the last moment for levelling the wings a C-75
    /// went from 86 to 27 deg and back every 11 s, and 70 m down and up with it. And the same with the aim a little below the horizon,
    /// where it is the limit alone that ends the descent.
    /// </summary>
    private static void Held(InstructorParams prm, bool down, Action<bool, string> expect)
    {
        CultureInfo ci = CultureInfo.InvariantCulture;
        Tally all = new Tally();
        foreach (Craft c in Crafts())
        {
            float free = Mathf.Sqrt(c.Wing.Side * c.Wing.Side + c.Wing.Up * c.Wing.Up) + prm.WingtipClearance - c.Wing.Origin;
            foreach (float side in down ? new[] { 25f, 40f } : new[] { 10f, 25f, 40f })
                foreach (float up in down ? new[] { -2f, -4f } : new[] { 0f, 3f })
                    for (int i = 0; i < (down ? 2 : 3); i++)
                    {
                        Flight f = Fly(c, free + 10f, 0f, 45f, prm, (Response)i, (t, m, h) => Aside(m, side, up));
                        all.Add(f, c.Name + ", " + side.ToString("0", ci) + " deg to the side, " + up.ToString("0", ci) + " up, roll response " + new[] { "known", "learned on the way", "never learned" }[i]);
                    }
        }
        expect(all.Most < 15f && all.Low > 0.3f && all.Down == 0, "turns held low over the ground for 45 s" + (down ? ", the aim below the horizon" : "") + ": in the last 20 s the bank changes by " + all.Most.ToString("0", ci) + " deg at most (" + all.At + "), the lowest wing tip " + all.Low.ToString("0.0", ci) + " m above it (" + all.LowAt + "), " + all.Down + " of " + all.Flights + " end on it" + (all.Down > 0 ? " (" + all.DownAt + ")" : ""));
    }

    /// <summary>
    /// The same by aircraft too slow for 2 g, or with the aim so little to the side that they do not ask for them. With a limit that counted on
    /// 2 g all the same they sank in the turn, levelled their wings in a hurry, came up and banked again, every eight seconds.
    /// (What ends on the ground here does so with its wings level too: this slow, the nose points well above the path.)
    /// </summary>
    private static void HeldSlow(InstructorParams prm, Action<bool, string> expect)
    {
        CultureInfo ci = CultureInfo.InvariantCulture;
        Tally all = new Tally();
        Func<float, AgileModel> transport = Array.Find(Crafts().ToArray(), one => one.Name.StartsWith("C-75 ")).Make;
        foreach (Craft c in new[] { With("FS-20", 98f, "", v => new AgileModel(v, false)), With("KR-67", 98f, "", v => Line("KR-67", 9f, 2f, 1.5f, 0, v)), With("C-75", 81f, "", transport),
                                    With("VT-7", 90f, "", v => Line("VT-7", 34f, 5.8f, 2.33f, 2, v)), With("EW-25", 100f, "'s wings on a CI-22", v => Line("CI-22", 7.3f, 3.3f, 3.5f, 1, v)) })
        {
            float free = Mathf.Sqrt(c.Wing.Side * c.Wing.Side + c.Wing.Up * c.Wing.Up) + prm.WingtipClearance - c.Wing.Origin;
            foreach (float side in new[] { 5f, 8f, 25f, 40f, 70f })
                foreach (float up in side < 10f ? new[] { 4f, 6f } : new[] { -3f, 0f })
                    for (int i = 0; i < 3; i++)
                    {
                        Flight f = Fly(c, free + 40f, 0f, 45f, prm, (Response)i, (t, m, h) => Aside(m, side, up), 0f, 6f);
                        all.Add(f, c.Name + ", " + side.ToString("0", ci) + " deg to the side, " + up.ToString("0", ci) + " up, roll response " + new[] { "known", "learned on the way", "never learned" }[i]);
                    }
        }
        expect(all.Most < 20f && all.Low > 0.3f && all.Down <= 13, "slow turns held low, the wings carrying less than 2 g: in the last 20 s the bank changes by " + all.Most.ToString("0", ci) + " deg at most (" + all.At + "), the lowest wing tip " + all.Low.ToString("0.0", ci) + " m above the ground (" + all.LowAt + "), " + all.Down + " of " + all.Flights + " end on it" + (all.Down > 0 ? " (" + all.DownAt + ")" : ""));
    }

    /// <summary>
    /// The same by an AB-4, whose ailerons have an eighth of their power left at the angle of attack such a turn takes (from the records of
    /// tests/ingame, -Low: 562 deg/s^2 for all of it up to 8 deg, 57 at 14). It is rolled gently there and follows the limit late. With a
    /// limit that looked a second ahead for every aircraft it rocked by 10 to 35 deg every five seconds, without end, and at 100 m/s,
    /// where it is rolled more gently still, by 59.
    /// </summary>
    private static void HeldSluggish(InstructorParams prm, Action<bool, string> expect)
    {
        CultureInfo ci = CultureInfo.InvariantCulture;
        Tally all = new Tally(), slow = new Tally();
        foreach (float left in new[] { 1.54f, 1.2f })
            foreach (float speed in new[] { 100f, 130f, 145f })
            {
                Craft c = With("AB-4", speed, "", v => { AgileModel m = Line("PB-22", 9.8f, 4.4f, 2f, 1, v); m.Lb = -3.8f; m.LiftSlope = 0.0275f; return m; });
                foreach (float side in new[] { 40f, 120f })
                    foreach (float up in new[] { -12f, -9f, -5f })
                    {
                        Flight f = Fly(c, 300f, 0f, 70f, prm, Response.Learned, (t, m, h) =>
                        {
                            float gone = Mathf.InverseLerp(8f, 12.5f, m.Alpha);
                            m.RollA = Mathf.Lerp(9.8f, left, gone);
                            m.RollB = Mathf.Lerp(4.4f, 1.4f, gone);
                            return Aside(m, side, up);
                        }, 0f, 16f, false, true);
                        (speed < 120f ? slow : all).Add(f, c.Name + ", " + side.ToString("0", ci) + " deg to the side, " + up.ToString("0", ci) + " up, " + (left * 57.3f).ToString("0", ci) + " deg/s^2");
                    }
            }
        expect(all.Most < 5f && slow.Most < 12f && Mathf.Min(all.Low, slow.Low) > 0.3f && all.Down + slow.Down == 0, "turns held low by an aircraft that rolls sluggishly in them: in the last 20 s the bank changes by " + all.Most.ToString("0.0", ci) + " deg at most (" + all.At + "), at 100 m/s by " +
            slow.Most.ToString("0.0", ci) + " (" + slow.At + "), the lowest wing tip " + Mathf.Min(all.Low, slow.Low).ToString("0.0", ci) + " m above the ground, " + (all.Down + slow.Down) + " of " + (all.Flights + slow.Flights) + " end on it");
    }

    /// <summary>
    /// The same by aircraft that roll quickly, and by fast ones, whose wings carry many times their weight. How steadily they follow the limit
    /// depends on how firmly they are kept to the roll rate asked for (see GunRuns for the other side of it): let go too early they rock by 5
    /// to 11 deg. (Not the FS-12 in this model. In the game it did, from 73 to 84 deg at 130 m/s: there tests/ingame, -Low, is the check for it.)
    /// And on the bank being worked out for the lift there is: with 2 g put back into the law they rock by up to 45 deg.
    /// (What ends on the ground here is slow, with the aim below the horizon: it goes down with its wings level too.)
    /// </summary>
    private static void HeldQuick(InstructorParams prm, Action<bool, string> expect)
    {
        CultureInfo ci = CultureInfo.InvariantCulture;
        Tally all = new Tally();
        foreach (Craft c in new[] { With("FS-20", 115f, "", v => new AgileModel(v, false)), With("FS-20", 150f, "", v => new AgileModel(v, false)), With("FS-20", 200f, "", v => new AgileModel(v, false)),
                                    With("FS-20", 250f, "", v => new AgileModel(v, false)), With("FS-20", 330f, "", v => new AgileModel(v, false)), With("FS-12", 130f, "", v => Line("FS-12", 10.5f, 2.1f, 2.33f, 1, v)),
                                    With("A-19", 220f, "'s wings on a PB-22", v => Line("PB-22", 2f, 1.5f, 2f, 1, v)), With("AB-4", 250f, "'s wings on a PB-22", v => Line("PB-22", 2f, 1.5f, 2f, 1, v)) })
        {
            float free = Mathf.Sqrt(c.Wing.Side * c.Wing.Side + c.Wing.Up * c.Wing.Up) + prm.WingtipClearance - c.Wing.Origin;
            foreach (float side in new[] { 10f, 25f, 40f })
                foreach (float up in new[] { -8f, -4f, -2f, 0f })
                    for (int i = 0; i < 2; i++)
                    {
                        Flight f = Fly(c, free + 25f, 0f, 45f, prm, (Response)i, (t, m, h) => Aside(m, side, up), 0f, i == 0 ? 0f : 16f);
                        all.Add(f, c.Name + ", " + side.ToString("0", ci) + " deg to the side, " + up.ToString("0", ci) + " up, roll response " + (i == 0 ? "known" : "learned before"));
                    }
        }
        expect(all.Most < 3f && all.Low > 0.3f && all.Down <= 17, "turns held low by quick and by fast aircraft: in the last 20 s the bank changes by " + all.Most.ToString("0.0", ci) + " deg at most (" + all.At + "), the lowest wing tip " + all.Low.ToString("0.0", ci) + " m above the ground (" + all.LowAt + "), " + all.Down + " of " + all.Flights + " end on it" + (all.Down > 0 ? " (" + all.DownAt + ")" : ""));
    }

    /// <summary>
    /// Fast turns with the aim kept 9 to 12 deg below the horizon all the way. Down to it the aircraft goes at 40 to 70 m/s, and near the ground it is
    /// the bank limit alone that ends the descent: too late if it allows for more than the wings can take away in the height that is left (up to
    /// every third of them ended on the ground then). And with the aim far to the side the path gets steeper than the aim by itself: if the
    /// limit takes that for a dive and lets go, it goes on down to 45 deg.
    /// </summary>
    private static void KeptDown(InstructorParams prm, Action<bool, string> expect)
    {
        CultureInfo ci = CultureInfo.InvariantCulture;
        float keep = prm.WingtipClearance;
        Tally all = new Tally(), without = new Tally();
        float dive = 0f;
        string diveAt = "";
        foreach (Craft c in new[] { With("FS-20", 200f, "", v => new AgileModel(v, false)), With("FS-20", 250f, "", v => new AgileModel(v, false)), With("FS-20", 330f, "", v => new AgileModel(v, false)),
                                    With("FS-12", 250f, "", v => Line("FS-12", 10.5f, 2.1f, 2.33f, 1, v)), With("FS-12", 330f, "", v => Line("FS-12", 10.5f, 2.1f, 2.33f, 1, v)),
                                    With("KR-67", 250f, "", v => Line("KR-67", 9f, 2f, 1.5f, 0, v)), With("KR-67", 330f, "", v => Line("KR-67", 9f, 2f, 1.5f, 0, v)), With("VT-7", 220f, "", v => Line("VT-7", 34f, 5.8f, 2.33f, 2, v)),
                                    With("A-19", 220f, "'s wings on a PB-22", v => Line("PB-22", 2f, 1.5f, 2f, 1, v)), With("AB-4", 250f, "'s wings on a PB-22", v => Line("PB-22", 2f, 1.5f, 2f, 1, v)) })
            foreach (float height in new[] { 200f, 450f, 1000f })
                foreach (float side in new[] { 15f, 50f, 90f, 140f })
                    foreach (float up in new[] { -9f, -12f })
                        for (int i = 0; i < 3; i++)
                        {
                            string how = c.Name + ", from " + height.ToString("0", ci) + " m, " + side.ToString("0", ci) + " deg to the side, " + up.ToString("0", ci) + " up, roll response " + (i == 1 ? "learned before" : "known");
                            prm.WingtipClearance = i == 2 ? 0f : keep;
                            Flight f = Fly(c, height, 0f, 45f, prm, i == 1 ? Response.Learned : Response.Known, (t, m, h) => Aside(m, side, up), 0f, i == 1 ? 16f : 0f, false, true);
                            prm.WingtipClearance = keep;
                            (i == 2 ? without : all).Add(f, how);
                            if (i < 2 && f.Dive > dive) { dive = f.Dive; diveAt = how; }
                        }
        expect(all.Down == 0 && all.Low > 0.3f && dive < 30f && without.Down > without.Flights / 2, "fast turns with the aim kept 9 and 12 deg below the horizon for 45 s, at the 7 g of a tired pilot: " + all.Down + " of " + all.Flights + " end on the ground" + (all.Down > 0 ? " (" + all.DownAt + ")" : "") + ", without a bank limit " + without.Down + " of " + without.Flights +
            "; the lowest wing tip " + all.Low.ToString("0.0", ci) + " m above it (" + all.LowAt + "), the steepest descent " + dive.ToString("0", ci) + " deg (" + diveAt + ")");
    }

    /// <summary>
    /// The aim kept far to the side and a few degrees below the horizon for a minute, by aircraft that have lost their speed, from high up: such a
    /// turn can become a spiral dive by itself. In the game (tests/ingame, -Low) an FS-12 went from 2200 m into the sea like that, at 59 deg with
    /// the aim 9 deg down all the way. The limit had taken it for a dive that the player flies, and let go. (6000 m up the limit has no business there.)
    /// </summary>
    private static void Spirals(InstructorParams prm, Action<bool, string> expect)
    {
        CultureInfo ci = CultureInfo.InvariantCulture;
        float keep = prm.WingtipClearance;
        Tally all = new Tally(), without = new Tally();
        float moved = 0f;
        foreach (Craft c in new[] { With("FS-12", 130f, "", v => Line("FS-12", 10.5f, 2.1f, 2.33f, 1, v)), With("FS-12", 170f, "", v => Line("FS-12", 10.5f, 2.1f, 2.33f, 1, v)), With("FS-20", 150f, "", v => new AgileModel(v, false)),
                                    With("KR-67", 200f, "", v => Line("KR-67", 9f, 2f, 1.5f, 0, v)), With("AB-4", 130f, "'s wings on a PB-22", v => Line("PB-22", 2f, 1.5f, 2f, 1, v)) })
        {
            float[] ends = new float[2];
            for (int i = 0; i < 2; i++)
            {
                prm.WingtipClearance = i == 1 ? 0f : keep;
                ends[i] = Fly(c, 6000f, -15f, 20f, prm, Response.Known, (t, m, h) => Aside(m, 120f, -9f), 0f, 0f, false, true).Wheels;
                prm.WingtipClearance = keep;
            }
            moved = Mathf.Max(moved, Mathf.Abs(ends[0] - ends[1]));
            foreach (float height in new[] { 1000f, 2000f })
                foreach (float path in new[] { 0f, -15f })
                    foreach (float side in new[] { 60f, 90f, 120f, 150f })
                        foreach (float up in new[] { -3f, -9f, -13f })
                            for (int i = 0; i < 2; i++)
                            {
                                prm.WingtipClearance = i == 1 ? 0f : keep;
                                Flight f = Fly(c, height, path, 60f, prm, Response.Known, (t, m, h) => Aside(m, side, up), 0f, 0f, false, true);
                                prm.WingtipClearance = keep;
                                (i == 1 ? without : all).Add(f, c.Name + ", from " + height.ToString("0", ci) + " m, " + side.ToString("0", ci) + " deg to the side, " + up.ToString("0", ci) + " up");
                            }
        }
        expect(all.Down == 0 && all.Low > 0.3f && without.Down > without.Flights / 2 && moved < 1f, "turns with the aim kept 60 to 150 deg to the side and 3 to 13 deg below the horizon for a minute, slow and from high up: " + all.Down + " of " + all.Flights + " end on the ground" +
            (all.Down > 0 ? " (" + all.DownAt + ")" : "") + ", without a bank limit " + without.Down + " of " + without.Flights + "; the lowest wing tip " + all.Low.ToString("0.0", ci) + " m above it (" + all.LowAt + "); from 6000 m the limit changes the height after 20 s by " + moved.ToString("0.0", ci) + " m at most");
    }

    /// <summary>
    /// In level flight, 25 m above the height at which the wings have room, the limit must hardly be felt: a turn takes at most a tenth longer.
    /// (The worst takes 259 steps of the model against 236, just under 10 %; the 12 allowed leave it five steps.)
    /// </summary>
    private static void HighEnough(InstructorParams prm, Action<bool, string> expect)
    {
        CultureInfo ci = CultureInfo.InvariantCulture;
        float keep = prm.WingtipClearance, most = 0f;
        string at = "";
        foreach (Craft c in Crafts())
        {
            float free = Mathf.Sqrt(c.Wing.Side * c.Wing.Side + c.Wing.Up * c.Wing.Up) + keep - c.Wing.Origin;
            foreach (float turn in new[] { 40f, 120f })
                for (int i = 0; i < 2; i++)
                {
                    Func<float, AgileModel, float, Vector3> aim = (t, m, h) => F4ETests.Dir(t < 0.5f ? 0f : turn, 3f);
                    Flight with = Fly(c, free + 25f, 0f, 25f, prm, i == 0 ? Response.Known : Response.Learned, aim);
                    prm.WingtipClearance = 0f;
                    Flight without = Fly(c, free + 25f, 0f, 25f, prm, i == 0 ? Response.Known : Response.Learned, aim);
                    prm.WingtipClearance = keep;
                    float later = with.There < 0f ? 99f : with.There / without.There - 1f;
                    if (later > most || at.Length == 0) { most = Mathf.Max(most, later); at = c.Name + ", " + turn.ToString("0", ci) + " deg: " + with.There.ToString("0.00", ci) + " s against " + without.There.ToString("0.00", ci) + " s"; }
                }
        }
        expect(most < 0.12f, "bank limit: 25 m above the height at which the wings have room a turn takes at most " + (100f * most).ToString("0.0", ci) + " % longer because of it (" + at + ")");
    }

    /// <summary>
    /// A turn begun with some height to spare keeps it. A limit that counted on all the lift the wings carry at the moment (8 g in a fast
    /// fighter's turn) let the bank go so far that they sank to a metre or two above the ground, and were no quicker round for it.
    /// </summary>
    private static void HeldHigher(InstructorParams prm, Action<bool, string> expect)
    {
        CultureInfo ci = CultureInfo.InvariantCulture;
        float low = float.MaxValue;
        string at = "";
        foreach (Craft c in Crafts())
        {
            float free = Mathf.Sqrt(c.Wing.Side * c.Wing.Side + c.Wing.Up * c.Wing.Up) + prm.WingtipClearance - c.Wing.Origin;
            foreach (float side in new[] { 40f, 90f, 140f })
                for (int i = 0; i < 3; i++)
                {
                    Flight f = Fly(c, free + 30f, 0f, 35f, prm, (Response)i, (t, m, h) => Aside(m, side, 0f));
                    if (f.Tip < low) { low = f.Tip; at = c.Name + ", " + side.ToString("0", ci) + " deg to the side, roll response " + new[] { "known", "learned on the way", "never learned" }[i]; }
                }
        }
        expect(low > 8f, "turns held 30 m above the height at which the wings have room: no wing tip comes below " + low.ToString("0.0", ci) + " m (" + at + ")");
    }

    /// <summary>
    /// Out of a steep dive high up, onto an aim on the horizon to the side: hardly later than without a limit, and no lower. (One that held the
    /// wings nearly level for the sink rate alone kept the nose from the aim, 2500 m up, and some aircraft went on down to the ground.)
    /// And out of 25 deg onto an aim 10 deg below the horizon: only from 15 deg beyond the aim on does the limit take a descent for a dive.
    /// </summary>
    private static void OutOfDives(InstructorParams prm, Action<bool, string> expect)
    {
        CultureInfo ci = CultureInfo.InvariantCulture;
        float keep = prm.WingtipClearance, most = 0f, lower = 0f;
        int flights = 0, lost = 0, slower = 0;
        string at = "none";
        foreach (Craft c in Crafts())
            foreach (float dive in new[] { 25f, 40f, 60f })
                foreach (float side in new[] { 45f, 90f, 150f })
                    for (int i = 0; i < 3; i++)
                    {
                        Func<float, AgileModel, float, Vector3> aim = (t, m, h) => t < 0.5f ? F4ETests.Dir(0f, -dive) : F4ETests.Dir(side, dive < 30f ? -10f : 1f);
                        Flight with = Fly(c, 2500f, -dive, 40f, prm, (Response)i, aim);
                        prm.WingtipClearance = 0f;
                        Flight without = Fly(c, 2500f, -dive, 40f, prm, (Response)i, aim);
                        prm.WingtipClearance = keep;
                        flights++;
                        if (with.Wheels < 1f && without.Wheels > 1f) lost++;
                        if (without.There < 0f || without.Wheels < 1f) continue;
                        float later = with.There < 0f ? 99f : with.There - without.There;
                        if (later > 0.3f) slower++;
                        if (later > most) { most = later; at = c.Name + ", " + dive.ToString("0", ci) + " deg down, aim " + side.ToString("0", ci) + " deg to the side: " + with.There.ToString("0.0", ci) + " s against " + without.There.ToString("0.0", ci) + " s"; }
                        lower = Mathf.Max(lower, without.Wheels - with.Wheels);
                    }
        expect(most < 1.3f && slower <= flights / 20 && lower < 50f && lost == 0, "out of dives, 2500 m up, onto an aim to the side: in " + flights + " flights the bank limit makes " + slower + " slower by more than 0.3 s, none by more than " + most.ToString("0.0", ci) + " s (" + at + ") or more than " + lower.ToString("0", ci) + " m lower, " + lost + " end on the ground because of it");
    }

    /// <summary>
    /// Out of a dive onto an aim to the side, begun as late as a pull-out straight ahead can just be made. The aircraft banks to turn while
    /// it still sinks fast: are its wings level again in time? (In those that touch all the same, nearly all with the aim far to the side, it
    /// is the whole aircraft that comes down.)
    /// </summary>
    private static void LatePullOuts(InstructorParams prm, Action<bool, string> expect)
    {
        CultureInfo ci = CultureInfo.InvariantCulture;
        float keep = prm.WingtipClearance;
        int[] flights = new int[2], touched = new int[2];
        foreach (Craft craft in Crafts())
            foreach (float steep in new[] { 25f, 30f, 35f, 40f, 45f })
            {
                Craft c = craft;
                float dive = steep;
                prm.WingtipClearance = 0f;
                float takes = 3000f - Fly(c, 3000f, -dive, 20f, prm, Response.Known, (t, m, h) => F4ETests.Dir(0f, t < 0.5f ? -dive : 4f)).Wheels;
                prm.WingtipClearance = keep;
                foreach (float side in new[] { 20f, 60f, 120f })
                    for (int i = 0; i < 4; i++)
                    {
                        int law = i == 3 ? 1 : 0;
                        prm.LateBankLimit = prm.Legacy154 = law == 1;
                        Flight f = Fly(c, takes + 2f, -dive, 20f, prm, i == 3 ? Response.Known : (Response)i, (t, m, h) => t < 0.5f ? F4ETests.Dir(0f, -dive) : F4ETests.Dir(side, 4f));
                        prm.LateBankLimit = prm.Legacy154 = false;
                        flights[law]++;
                        if (f.Tip < 0f) touched[law]++;
                    }
            }
        expect(touched[0] <= flights[0] / 27 && touched[1] >= flights[1] / 2, "out of a dive as late as it can just be done, onto an aim to the side: a wing touches in " + touched[0] + " of " + flights[0] + " flights, with the limit of 1.5.3 in " + touched[1] + " of " + flights[1]);
    }

    /// <summary>
    /// A shallow descent (an attack run) that is broken off onto an aim far to the side or behind, about on the horizon. With the wings held
    /// flatter than such an aim needs, it lies beside or below the nose; the aircraft hardly pulled, and some flew on down into the ground
    /// that would have missed it without any limit.
    /// </summary>
    private static void BrokenOff(InstructorParams prm, Action<bool, string> expect)
    {
        CultureInfo ci = CultureInfo.InvariantCulture;
        float keep = prm.WingtipClearance;
        int flights = 0, with = 0, without = 0, only = 0;
        string at = "";
        foreach (Craft c in Crafts())
            foreach (float path in new[] { -6f, -12f, -18f })
                foreach (float seconds in new[] { 5f, 8f })
                    foreach (float side in new[] { 100f, 140f, 175f })
                        for (int i = 0; i < 3; i++)
                        {
                            // (so high that it would get to the ground in so many seconds)
                            float height = seconds * c.Speed * Mathf.Sin(-path * Mathf.Deg2Rad);
                            Func<float, AgileModel, float, Vector3> aim = (t, m, h) => t < 0.5f ? F4ETests.Dir(0f, path) : F4ETests.Dir(side, 2f);
                            bool down = Fly(c, height, path, 14f, prm, (Response)i, aim).Wheels < 0f;
                            prm.WingtipClearance = 0f;
                            bool before = Fly(c, height, path, 14f, prm, (Response)i, aim).Wheels < 0f;
                            prm.WingtipClearance = keep;
                            flights++;
                            if (down) with++;
                            if (before) without++;
                            if (!down || before) continue;
                            only++;
                            at += (only > 1 ? "; " : ": ") + c.Name + ", " + height.ToString("0", ci) + " m, " + (-path).ToString("0", ci) + " deg down, aim " + side.ToString("0", ci) + " deg to the side, roll response " + new[] { "known", "learned on the way", "never learned" }[i];
                        }
        expect(only <= flights / 100 && with < without, "shallow descents broken off onto an aim far to the side: " + with + " of " + flights + " end on the ground, without a bank limit " + without + "; only with it " + only + at);
    }

    /// <summary>
    /// A turn pulled down past 90 deg of bank onto an aim below the horizon to the side, broken off three seconds before the ground. As long
    /// as the canopy is below the horizon all the lift pulls down, and all of it has to count: the wings must be on their way up in time.
    /// </summary>
    private static void PulledUnder(InstructorParams prm, Action<bool, string> expect)
    {
        CultureInfo ci = CultureInfo.InvariantCulture;
        float keep = prm.WingtipClearance;
        int flights = 0, with = 0, without = 0;
        string at = "";
        foreach (Craft c in Crafts())
        {
            if (!c.Name.StartsWith("EW-25") && !c.Name.StartsWith("KR-67") && !c.Name.StartsWith("FS-20")) continue;
            foreach (float down in new[] { 10f, 20f, 30f })
                foreach (float side in new[] { 60f, 90f, 120f, 150f })
                    for (float height = 100f; height < 400f; height += 25f)
                    {
                        bool away = false;
                        Func<float, AgileModel, float, Vector3> aim = (t, m, h) =>
                        {
                            if (t < 0.5f) { away = false; return F4ETests.Dir(0f, 1f); }
                            if (t > 1f && h < -m.V.y * 3f) away = true;
                            return F4ETests.Dir(side, away ? 5f : -down);
                        };
                        flights++;
                        Flight f = Fly(c, height, 0f, 12f, prm, Response.Known, aim);
                        if (f.Tip < 0f || f.Wheels < 0f) { with++; at = " (the last: " + c.Name + ", " + height.ToString("0", ci) + " m, aim " + side.ToString("0", ci) + " deg to the side and " + down.ToString("0", ci) + " down)"; }
                        prm.WingtipClearance = 0f;
                        f = Fly(c, height, 0f, 12f, prm, Response.Known, aim);
                        prm.WingtipClearance = keep;
                        if (f.Tip < 0f || f.Wheels < 0f) without++;
                    }
        }
        expect(with <= flights / 100 && with < without, "turns pulled down past 90 deg of bank, broken off 3 s before the ground: " + with + " of " + flights + " end on it, without a bank limit " + without + at);
    }

    /// <summary>
    /// Gun runs of a fast agile aircraft: the aim stays on a point on the ground that lies to the side at first. Kept to the bank limit as
    /// hard as a C-75 has to be, an FS-20 was thrown back by 40 deg when it came to it, and its nose off the target.
    /// </summary>
    private static void GunRuns(InstructorParams prm, Action<bool, string> expect)
    {
        CultureInfo ci = CultureInfo.InvariantCulture;
        float keep = prm.WingtipClearance;
        int runs = 0, off = 0;
        float most = 0f;
        string at = "";
        bool guard = prm.GroundAvoidance;
        prm.GroundAvoidance = false;        // (as in DiveRuns)
        foreach (Craft craft in new[] { With("FS-20", 330f, "", v => new AgileModel(v, false)), With("FS-20", 330f, " with quicker ailerons", v => Line("FS-20", 14f, 2.1f, 2.8f, 1, v)) })
            foreach (float dive in new[] { 8f, 10f, 12f, 15f })
                foreach (float height in new[] { 150f, 175f, 200f, 225f, 250f, 300f })
                    foreach (float side in new[] { 8f, 12f, 16f, 20f, 25f })
                        for (int k = 0; k < 2; k++)
                        {
                            float[] error = new float[2];
                            for (int i = 0; i < 2; i++)     // without a limit, with it
                            {
                                Vector3 to = Quaternion.Euler(0f, side, 0f) * Vector3.forward * height / Mathf.Tan(dive * Mathf.Deg2Rad) - Vector3.up * height;
                                float nose = -1f;
                                prm.WingtipClearance = i == 0 ? 0f : keep;
                                Fly(craft, height, -dive, 6f, prm, k == 0 ? Response.Known : Response.Learned, (t, m, h) =>
                                {
                                    if (nose < 0f && to.magnitude < 500f) nose = Vector3.Angle(m.Q * Vector3.forward, to);
                                    Vector3 aim = nose < 0f ? to.normalized : F4ETests.Dir(0f, 10f);
                                    to -= m.V * CalibratedModel.Dt;
                                    return aim;
                                });
                                error[i] = nose;
                            }
                            prm.WingtipClearance = keep;
                            if (error[0] < 0f || error[0] > 4f) continue;
                            runs++;
                            float more = error[1] < 0f ? 99f : error[1] - error[0];
                            if (more > 2f) off++;
                            if (more <= most) continue;
                            most = more;
                            at = craft.Name + ", from " + height.ToString("0", ci) + " m, " + dive.ToString("0", ci) + " deg down, the target " + side.ToString("0", ci) + " deg to the side, roll response " + (k == 0 ? "known" : "learned on the way");
                        }
        prm.GroundAvoidance = guard;
        expect(runs > 150 && off == 0, "gun runs: of " + runs + " with the nose on the target 500 m before it without a bank limit, " + off + " have it more than 2 deg farther off with it, at most " + most.ToString("0.0", ci) + " deg (" + at + ")");
    }

    /// <summary>
    /// The same out of steeper dives, with the target far to the side: a hard turn all the way down to it, the aim far below the horizon. With the
    /// descent planned as in KeptDown for these as well, a target 45 deg to the side was never reached, the nose stayed 20 deg off it.
    /// </summary>
    private static void DiveRuns(InstructorParams prm, Action<bool, string> expect)
    {
        CultureInfo ci = CultureInfo.InvariantCulture;
        float keep = prm.WingtipClearance;
        int runs = 0, off = 0;
        float most = 0f;
        string at = "";
        bool guard = prm.GroundAvoidance;
        prm.GroundAvoidance = false;        // (it would pull out of the dive in good time; here it is the bank limit alone that is looked at)
        foreach (Craft craft in new[] { With("FS-20", 330f, "", v => new AgileModel(v, false)), With("FS-20", 200f, "", v => new AgileModel(v, false)), With("KR-67", 250f, "", v => Line("KR-67", 9f, 2f, 1.5f, 0, v)),
                                        With("A-19", 220f, "'s wings on a PB-22", v => Line("PB-22", 2f, 1.5f, 2f, 1, v)), With("AB-4", 250f, "'s wings on a PB-22", v => Line("PB-22", 2f, 1.5f, 2f, 1, v)) })
            foreach (float dive in new[] { 20f, 30f, 45f, 55f })
                foreach (float height in new[] { 900f, 1500f, 2500f })
                    foreach (float side in new[] { 10f, 25f, 45f, 90f })
                        for (int k = 0; k < 2; k++)
                        {
                            float[] error = new float[2];
                            for (int i = 0; i < 2; i++)     // without a limit, with it
                            {
                                Vector3 to = Quaternion.Euler(0f, side, 0f) * Vector3.forward * height / Mathf.Tan(dive * Mathf.Deg2Rad) - Vector3.up * height;
                                float nose = -1f;
                                prm.WingtipClearance = i == 0 ? 0f : keep;
                                Fly(craft, height, -dive, 20f, prm, k == 0 ? Response.Known : Response.Learned, (t, m, h) =>
                                {
                                    if (nose < 0f && to.magnitude < 700f) nose = Vector3.Angle(m.Q * Vector3.forward, to);
                                    Vector3 aim = nose < 0f ? to.normalized : F4ETests.Dir(0f, 10f);
                                    to -= m.V * CalibratedModel.Dt;
                                    return aim;
                                });
                                error[i] = nose;
                            }
                            prm.WingtipClearance = keep;
                            if (error[0] < 0f || error[0] > 4f) continue;
                            runs++;
                            float more = error[1] < 0f ? 99f : error[1] - error[0];
                            if (more > 1f) off++;
                            if (more <= most) continue;
                            most = more;
                            at = craft.Name + ", from " + height.ToString("0", ci) + " m, " + dive.ToString("0", ci) + " deg down, the target " + side.ToString("0", ci) + " deg to the side, roll response " + (k == 0 ? "known" : "learned on the way");
                        }
        prm.GroundAvoidance = guard;
        expect(runs > 300 && off == 0, "dives at a target to the side: of " + runs + " with the nose on it 700 m before it without a bank limit, " + off + " have it more than 1 deg farther off with it, at most " + most.ToString("0.0", ci) + " deg" + (at.Length > 0 ? " (" + at + ")" : ""));
    }

    /// <summary>
    /// The aim thrown over from one side to the other while the aircraft goes down in a turn. The short way round to the new bank can be the
    /// one through inverted, which the limit bars: the aircraft was sent to the limit on the side it was on already, and hung there for up
    /// to 4 s, neither rolling nor pulling.
    /// </summary>
    private static void Reversals(InstructorParams prm, Action<bool, string> expect)
    {
        CultureInfo ci = CultureInfo.InvariantCulture;
        float keep = prm.WingtipClearance, most = 0f;
        int flights = 0, stuck = 0, before = 0;
        string at = "none";
        foreach (Craft craft in Crafts())
        {
            Craft c = craft;
            for (int i = 0; i < 24; i++)
            {
                System.Random dice = new System.Random(1000 + i);
                Func<float, float, float> any = (from, to) => from + (to - from) * (float)dice.NextDouble();
                float side = any(20f, 90f), back = any(20f, 90f), every = any(3f, 8f), up = any(-8f, 2f), height = any(80f, 300f), turn = dice.NextDouble() < 0.5 ? -1f : 1f;
                for (int law = 0; law < 2; law++)
                {
                    float heading = 0f, next = 0.5f;
                    int n = 0;
                    prm.WingtipClearance = law == 0 ? keep : 0f;
                    Flight f = Fly(c, height, 0f, 20f, prm, Response.Known, (t, m, h) =>
                    {
                        if (t >= next)
                        {
                            Vector3 nose = m.Q * Vector3.forward;
                            heading = Mathf.Atan2(nose.x, nose.z) * Mathf.Rad2Deg + turn * (n++ % 2 == 0 ? side : -back);
                            next += every;
                        }
                        return F4ETests.Dir(heading, h < 30f ? 3f : up);
                    });
                    if (law == 1) { if (f.Stuck > 1f) before++; continue; }
                    flights++;
                    if (f.Stuck > 1f) stuck++;
                    if (f.Stuck > most) { most = f.Stuck; at = c.Name + ", flight " + i; }
                }
            }
        }
        prm.WingtipClearance = keep;
        expect(stuck <= before + 1, "the aim thrown from one side to the other on the way down: " + stuck + " of " + flights + " flights hang in the old turn for more than a second, neither rolling nor pulling (at most " + most.ToString("0.0", ci) + " s: " + at + "), without a bank limit " + before);
    }

    /// <summary>
    /// An approach at 3 deg with the gear down, corrected a few degrees to the side now and then, the nose held where that path needs it.
    /// The aim is well above the way down then, and a limit that brought the way up to it kept every tenth aircraft from landing at all.
    /// </summary>
    private static void Approaches(InstructorParams prm, Action<bool, string> expect)
    {
        CultureInfo ci = CultureInfo.InvariantCulture;
        float keep = prm.WingtipClearance, low = float.MaxValue, later = 0f;
        bool guard = prm.GroundAvoidance;
        int flights = 0, up = 0, upBefore = 0, wing = 0, both = 0, rare = 0;
        string at = "";
        prm.GroundAvoidance = false;        // (as with the gear down)
        foreach (Craft craft in Crafts())
        {
            Craft c = craft;
            for (int i = 0; i < 40; i++)
            {
                float[] down = new float[2];
                for (int law = 0; law < 2; law++)
                {
                    System.Random dice = new System.Random(1000 + i);
                    Func<float, float, float> any = (from, to) => from + (to - from) * (float)dice.NextDouble();
                    float side = any(2f, 12f), every = any(3f, 7f), height = any(40f, 90f), lead = float.NaN;
                    prm.WingtipClearance = law == 0 ? keep : 0f;
                    Flight f = Fly(c, height, -3f, 40f, prm, (Response)(i % 3), (t, m, h) =>
                    {
                        // how far the nose is above the way, on average, and the way wanted: back to the glide path
                        float path = Mathf.Asin(Mathf.Clamp(m.V.y / m.Speed, -1f, 1f)) * Mathf.Rad2Deg, above = Mathf.Asin(Mathf.Clamp((m.Q * Vector3.forward).y, -1f, 1f)) * Mathf.Rad2Deg - path;
                        lead = float.IsNaN(lead) ? above : Mathf.Lerp(lead, above, 0.5f * CalibratedModel.Dt);
                        float glide = Mathf.Max(0f, height - Mathf.Tan(3f * Mathf.Deg2Rad) * m.Speed * t);
                        return F4ETests.Dir(t < 0.5f ? 0f : (int)(t / every) % 2 == 0 ? side : -side, lead - 3f + Mathf.Clamp(0.15f * (glide - h), -3f, 2f));
                    });
                    down[law] = f.Down;
                    if (law == 1) { if (f.Tip < 0f) wing++; continue; }
                    flights++;
                    if (i % 3 == (int)Response.Never) { if (f.Tip < 0f) rare++; }
                    else if (f.Tip < low) { low = f.Tip; at = c.Name + ", approach " + i; }
                }
                if (down[0] < 0f) up++;
                if (down[1] < 0f) upBefore++;
                if (down[0] < 0f || down[1] < 0f) continue;
                both++;
                later += down[0] - down[1];
            }
        }
        prm.WingtipClearance = keep;
        prm.GroundAvoidance = guard;
        later /= Mathf.Max(1, both);
        expect(low > 0f && rare <= flights / 150 && up <= upBefore + flights / 50 && later < 1f, "approaches corrected to the side: of " + flights + " all but " + up + " come down within 40 s (without a bank limit all but " + upBefore + "), " + later.ToString("0.0", ci) + " s later on average, the wing tips " + low.ToString("0.0", ci) + " m above the runway or more (" + at + "), but in " + rare + " with a roll response that is never learned; without a limit a wing touches in " + wing);
    }

    /// <summary>What the limit costs a turn begun in level flight right above the ground.</summary>
    private static void LowTurns(InstructorParams prm, Action<bool, string> expect)
    {
        CultureInfo ci = CultureInfo.InvariantCulture;
        float keep = prm.WingtipClearance;
        foreach (float height in new[] { 10f, 25f })
        {
            float sum = 0f, most = 0f, low = float.MaxValue;
            int n = 0;
            string at = "none";
            foreach (Craft c in Crafts())
                foreach (float turn in new[] { 30f, 90f, 150f })
                    // (with the nose on the horizon a C-75 at 95 m/s sinks anyway)
                    foreach (float up in new[] { 2f, 4f })
                    {
                        Func<float, AgileModel, float, Vector3> aim = (t, m, h) => F4ETests.Dir(turn, up);
                        Flight with = Fly(c, height, 0f, 40f, prm, Response.Known, aim, 0f, 10f, true);
                        prm.WingtipClearance = 0f;
                        // (without it many would touch the ground: they are flown where there is none)
                        Flight without = Fly(c, height + 3000f, 0f, 40f, prm, Response.Known, aim, 0f, 10f, true);
                        prm.WingtipClearance = keep;
                        low = Mathf.Min(low, with.Tip);
                        float later = with.There < 0f ? 9f : with.There / without.There - 1f;
                        sum += later;
                        n++;
                        if (later > most) { most = later; at = c.Name + ", " + turn.ToString("0", ci) + " deg: " + with.There.ToString("0.0", ci) + " s against " + without.There.ToString("0.0", ci) + " s"; }
                    }
            expect(sum / n < (height < 15f ? 0.15f : 0.1f) && most < (height < 15f ? 0.6f : 0.4f) && low > 0.3f, "turns begun in level flight " + height.ToString("0", ci) + " m above the ground take " + (100f * sum / n).ToString("0", ci) + " % longer on average because of the bank limit, at most " + (100f * most).ToString("0", ci) + " % (" + at + "); the lowest wing tip " + low.ToString("0.0", ci) + " m above it");
        }
    }

    /// <summary>
    /// Down over an edge - a quay, a roof, a ship, a cliff - where the radar altitude jumps by 5 to 60 m, the 60 m in two steps: that is no ground that
    /// falls away along with the aircraft, and what counts goes on as it does over level ground at the same height.
    /// </summary>
    private static void Edge(InstructorParams prm, Action<bool, string> expect)
    {
        CultureInfo ci = CultureInfo.InvariantCulture;
        float most = 0f, limit = 0f;
        string at = "";
        foreach (Craft c in Crafts())
            foreach (float jump in new[] { 5f, -5f, 10f, -10f, 20f, -20f, 30f, -30f, 60f, -60f })
            {
                Instructor[] ins = { new Instructor(), new Instructor() };
                AgileModel m = Make(c, c.Speed, prm);
                m.Q = Quaternion.Euler(4f, 0f, -20f);
                m.V = Quaternion.Euler(6f, 0f, 0f) * Vector3.forward * c.Speed;
                float sink = -m.V.y, start = c.Wing.Side + 30f + 4f * sink;
                float[] was = new float[2], radar = new float[2];
                int step = 0;
                for (float t = 0f; t < 4f; t += CalibratedModel.Dt, step++)
                    for (int i = 0; i < 2; i++)
                    {
                        // the second one has the lower (or higher) ground under it all the way
                        if (step % 6 == 0) radar[i] = start - sink * t + (i == 1 || t > 2.05f ? jump : t > 1.95f && Mathf.Abs(jump) > 50f ? 0.5f * jump : 0f) - Mathf.Max(jump, 0f);
                        AircraftState s = LevelHoldTests.State(m, radar[i]);
                        s.OnGround = false;
                        was[i] = ins[i].Step(s, F4ETests.Dir(30f, 0f), prm, CalibratedModel.Dt).BankLimit;
                        if (i == 0 || t < 2.2f) continue;
                        float off = Mathf.Abs((was[0] > 0f ? was[0] : 180f) - (was[1] > 0f ? was[1] : 180f));
                        if (off > most) { most = off; at = c.Name + ", " + t.ToString("0.0", ci) + " s: " + was[0].ToString("0", ci) + " deg against " + was[1].ToString("0", ci) + ", " + jump.ToString("0", ci) + " m"; }
                        limit = Mathf.Max(limit, was[1]);
                    }
            }
        expect(most < 5f && limit > 0f, "down over an edge where the ground falls or rises by 5 to 60 m: the bank limit is within " + most.ToString("0.0", ci) + " deg of the one over level ground" + (at.Length > 0 ? " (" + at + ")" : ""));
    }

    /// <summary>
    /// As long as the turn needs less bank than the limit allows, the limit leaves the stick alone. (With an exact comparison of two numbers in
    /// it the stick of a C-75 jumped to and fro in the game, 0.6 from one step to the next. The game works out what lies in between with more
    /// digits than a float has, and so does this check with "run.ps1 -X86" only.)
    /// </summary>
    private static void Idle(InstructorParams prm, Action<bool, string> expect)
    {
        CultureInfo ci = CultureInfo.InvariantCulture;
        float most = 0f;
        int limited = 0, steps = 0;
        string at = "";
        InstructorParams none = new InstructorParams();
        none.WingtipClearance = 0f;
        foreach (Craft c in Crafts())
        {
            Instructor[] ins = { new Instructor(), new Instructor() };
            AgileModel m = Make(c, c.Speed, prm);
            none.AoALimit = prm.AoALimit;
            m.Q = Quaternion.Euler(-2f, 0f, 0f);
            m.V = Vector3.forward * c.Speed;
            m.Alt = c.Wing.Side + 20f;
            for (float t = 0f; t < 30f; t += CalibratedModel.Dt)
            {
                AircraftState s = LevelHoldTests.State(m, m.Alt);
                s.OnGround = false;
                Vector3 aim = Aside(m, 300f / c.Speed * Mathf.Sin(0.8f * t), Mathf.Clamp((c.Wing.Side + 20f - m.Alt) * 0.3f - m.V.y * 0.5f, -3f, 7f));
                InstructorOutput with = ins[0].Step(s, aim, prm, CalibratedModel.Dt), without = ins[1].Step(s, aim, none, CalibratedModel.Dt);
                m.Step(with.Pitch, with.Roll, with.Yaw);
                steps++;
                if (with.BankLimit <= 0f) continue;
                limited++;
                if (Mathf.Abs(with.Roll - without.Roll) <= most) continue;
                most = Mathf.Abs(with.Roll - without.Roll);
                at = " (" + c.Name + ", t " + t.ToString("0.0", ci) + ": the limit is at " + with.BankLimit.ToString("0", ci) + " deg)";
            }
        }
        expect(most < 1e-4f && limited > steps / 4, "gentle turns within the bank limit: the limit moves the stick by " + most.ToString("0.00", ci) + " at most" + at + "; there was one in " + (100 * limited / Math.Max(steps, 1)).ToString(ci) + " % of the time");
    }

    /// <summary>
    /// Straight down to the runway: right above it there has to be bank left to line up with, all but as much as with the wheels on it. And
    /// though the game measures the height ten times a second only, the limit must not come down in steps, or the stick would jerk.
    /// </summary>
    private static void Final(InstructorParams prm, Action<bool, string> expect)
    {
        CultureInfo ci = CultureInfo.InvariantCulture;
        float less = 0f, off = 0f;
        string lessAt = "none", offAt = "";
        foreach (Craft c in Crafts())
            foreach (float path in new[] { 3f, 10f })
            {
                // the second one is told the height all the time
                Instructor[] ins = { new Instructor(), new Instructor() };
                AgileModel m = Make(c, c.Speed, prm);
                m.Q = Quaternion.Euler(-3f, 0f, 0f);
                m.V = Quaternion.Euler(path, 0f, 0f) * Vector3.forward * c.Speed;
                float standing = Instructor.BankLimit(LevelHoldTests.State(m, 0f), prm.WingtipClearance + 1f) * Mathf.Rad2Deg;
                float height = c.Wing.Side + 5f + 3f * -m.V.y, radar = height;
                float[] limit = new float[2];
                for (int step = 0; height > 0f; height += m.V.y * CalibratedModel.Dt, step++)
                {
                    if (step % 6 == 0) radar = height;
                    for (int i = 0; i < 2; i++)
                    {
                        AircraftState s = LevelHoldTests.State(m, i == 0 ? radar : height);
                        s.OnGround = radar < c.Wing.Origin + 1f;
                        limit[i] = ins[i].Step(s, F4ETests.Dir(40f, 0f), prm, CalibratedModel.Dt).BankLimit;
                        if (limit[i] <= 0f) limit[i] = 180f;
                    }
                    string where = c.Name + ", " + path.ToString("0", ci) + " deg down, wheels at " + height.ToString("0.0", ci) + " m: ";
                    if (standing - limit[0] > less) { less = standing - limit[0]; lessAt = where + limit[0].ToString("0.0", ci) + " deg against " + standing.ToString("0.0", ci); }
                    // (the first readings tell nothing about the ground yet, and at 90 deg the limit ends)
                    if (step < 60 || limit[1] > 80f || Mathf.Abs(limit[0] - limit[1]) <= off) continue;
                    off = Mathf.Abs(limit[0] - limit[1]);
                    offAt = where + limit[0].ToString("0.0", ci) + " deg against " + limit[1].ToString("0.0", ci);
                }
            }
        expect(less < 0.1f, "straight down to the ground the bank limit is never lower than with the wheels on it and a metre less room (by " + less.ToString("0.0", ci) + " deg: " + lessAt + ")");
        expect(off < 3f, "and with a height that is told ten times a second it is within " + off.ToString("0.0", ci) + " deg of what it would be with one told all the time (" + offAt + ")");
    }

    /// <summary>
    /// Down a mountainside, along with it: the aircraft sinks at 25 to 65 m/s, but it does not come nearer to the ground, and turns as it
    /// would without a limit.
    /// </summary>
    private static void Downhill(InstructorParams prm, Action<bool, string> expect)
    {
        CultureInfo ci = CultureInfo.InvariantCulture;
        const float Slope = 15f;
        float keep = prm.WingtipClearance, most = float.MinValue;
        string at = "";
        foreach (Craft c in Crafts())
        {
            float free = Mathf.Sqrt(c.Wing.Side * c.Wing.Side + c.Wing.Up * c.Wing.Up) + keep - c.Wing.Origin;
            // to a course 35 deg to the side, and along the slope there too
            Func<float, AgileModel, float, Vector3> aim = (t, m, h) =>
            {
                float side = t < 5f ? 0f : 35f;
                return F4ETests.Dir(side, -Mathf.Atan(Mathf.Tan(Slope * Mathf.Deg2Rad) * Mathf.Cos(side * Mathf.Deg2Rad)) * Mathf.Rad2Deg + Mathf.Clamp((free + 20f - h) * 0.3f, -4f, 8f));
            };
            Flight with = Fly(c, free + 20f, -Slope, 20f, prm, Response.Known, aim, Slope);
            prm.WingtipClearance = 0f;
            Flight without = Fly(c, free + 20f, -Slope, 20f, prm, Response.Known, aim, Slope);
            prm.WingtipClearance = keep;
            float less = without.Bank - with.Bank;
            if (less > most) { most = less; at = c.Name + ": bank up to " + with.Bank.ToString("0", ci) + " deg against " + without.Bank.ToString("0", ci) + ", no lower than " + with.Wheels.ToString("0", ci) + " m above the slope"; }
        }
        expect(most < 5f, "down a slope of " + Slope.ToString("0", ci) + " deg, and along with it into a turn, the bank limit is not felt (" + at + ")");
    }

    /// <summary>On the wheels with the aim to the side: no more aileron than for a few degrees of bank. Until 1.5.3 there was no limit there.</summary>
    private static void Runway(InstructorParams prm, Action<bool, string> expect)
    {
        CultureInfo ci = CultureInfo.InvariantCulture;
        float most = 0f, before = 0f;
        string at = "";
        foreach (Craft c in Crafts())
            for (int i = 0; i < 2; i++)
            {
                AgileModel m = Make(c, 60f, prm);
                m.Q = Quaternion.identity;
                m.V = Vector3.forward * 60f;
                AircraftState s = LevelHoldTests.State(m, 0f);
                s.OnGround = true;
                prm.LateBankLimit = i == 1;
                Instructor ins = new Instructor();
                float stick = 0f;
                for (float t = 0f; t < 1f; t += CalibratedModel.Dt) stick = Mathf.Abs(ins.Step(s, F4ETests.Dir(40f, 3f), prm, CalibratedModel.Dt).Roll);
                prm.LateBankLimit = false;
                if (i == 1) before = Mathf.Max(before, stick);
                else if (stick > most) { most = stick; at = c.Name; }
            }
        expect(most < 0.25f, "on the runway with the aim 40 deg to the side: at most " + most.ToString("0.00", ci) + " of the roll stick (" + at + "; without a limit there, as in 1.5.3, up to " + before.ToString("0.00", ci) + ")");
    }

    /// <summary>
    /// A player who throws the aim about at random right above the ground, climbing and sinking, and looks up only when it is near. What
    /// counts is a wing that touches while the aircraft sinks slowly enough to have gone on flying; the others hit the ground anyway.
    /// </summary>
    private static void Reckless(InstructorParams prm, Action<bool, string> expect)
    {
        CultureInfo ci = CultureInfo.InvariantCulture;
        int flights = 0;
        int[] touched = new int[2], fast = new int[2];
        string at = "";
        foreach (Craft craft in Crafts())
        {
            Craft c = craft;
            float free = Mathf.Sqrt(c.Wing.Side * c.Wing.Side + c.Wing.Up * c.Wing.Up) + prm.WingtipClearance - c.Wing.Origin;
            for (int i = 0; i < 24; i++)
            {
                flights++;
                for (int law = 0; law < 2; law++)
                {
                    System.Random dice = new System.Random(1000 + i);
                    float height = Mathf.Max(c.Wing.Origin + 1.5f, free * (0.4f + 1.6f * (float)dice.NextDouble())) + 30f * (float)dice.NextDouble(), next = 0.5f, side = 0f, up = 1f;
                    prm.LateBankLimit = prm.Legacy154 = law == 1;
                    Flight f = Fly(c, height, 0f, 25f, prm, (Response)(i % 3), (t, m, h) =>
                    {
                        if (t >= next)
                        {
                            Vector3 nose = m.Q * Vector3.forward;
                            float wide = dice.NextDouble() < 0.5 ? 20f : 90f;
                            side = Mathf.Atan2(nose.x, nose.z) * Mathf.Rad2Deg + wide * (2f * (float)dice.NextDouble() - 1f);
                            up = -7f + 12f * (float)dice.NextDouble();
                            next = t + 0.8f + 3f * (float)dice.NextDouble();
                        }
                        return F4ETests.Dir(side, h < 6f ? Mathf.Max(up, 3f) : h < 15f ? Mathf.Max(up, 0f) : up);
                    });
                    if (f.Tip >= 0f) continue;
                    if (f.Sank > 10f) fast[law]++;
                    else touched[law]++;
                    if (law == 0) at += " (" + c.Name + ", flight " + i + ", " + f.At.ToString("0.0", ci) + " s, sinking at " + f.Sank.ToString("0", ci) + " m/s)";
                }
            }
        }
        prm.LateBankLimit = prm.Legacy154 = false;
        expect(touched[0] <= 1 && fast[0] <= 1 && touched[1] + fast[1] >= 10, "the aim thrown about at random low over the ground: a wing touches in " + touched[0] + " of " + flights + " flights, and in " + fast[0] + " more that sink faster than 10 m/s" + at + "; with the limit of 1.5.3 in " + touched[1] + " and " + fast[1]);
    }

    /// <summary>
    /// Flat turns right above the ground, where the sideslip rolls the aircraft on, and the same with a load on one side only: against a
    /// stick that is too small for it (Instructor.LimitHold).
    /// </summary>
    private static void Skid(InstructorParams prm, Action<bool, string> expect)
    {
        CultureInfo ci = CultureInfo.InvariantCulture;
        float most = 0f, low = float.MaxValue;
        string at = "";
        List<Craft> all = Crafts();
        foreach (Craft one in Crafts())
            foreach (float side in new[] { 1f, -1f })
            {
                Craft bare = one;
                float load = side * (one.Name.StartsWith("C-75") ? 0.1f : one.Name.StartsWith("CI-22") ? 0.2f : 0f);
                if (load == 0f) continue;
                all.Add(With(one.Name.Substring(0, 5).Trim(), one.Speed, " with a load on the " + (load > 0f ? "right" : "left"), v =>
                {
                    AgileModel m = bare.Make(v);
                    m.OneSided = load;
                    return m;
                }));
            }
        // (to one side only each: after ten seconds most of them have climbed away, and a turn to the other side would not be a low one)
        foreach (Craft c in all)
            foreach (float right in new[] { 60f, -60f })
                for (int i = 0; i < 3; i++)
                {
                    float side = right;
                    Flight f = Fly(c, 5f, 0f, 10f, prm, (Response)i, (t, m, h) => Aside(m, side, Mathf.Clamp((5f - h) * 0.8f - m.V.y * 0.8f, -4f, 7f)));
                    if (f.Beyond > most) { most = f.Beyond; at = c.Name + ", to the " + (side > 0f ? "right" : "left") + ", roll response " + new[] { "known", "learned on the way", "never learned" }[i]; }
                    low = Mathf.Min(low, f.Tip);
                }
        expect(most < 5f && low > 0f, "flat turns 5 m above the ground: the bank stays no more than " + most.ToString("0.0", ci) + " deg beyond the limit (" + at + "), the lowest wing tip " + low.ToString("0.0", ci) + " m above it");
    }
}
