// Closed loop of plugin\src\LevelHold.cs with the instructor on the aircraft models: what flies the aircraft while the
// HUD is arranged has to level off from any attitude and then stay at its altitude, also with a slow transport.
using System;
using System.Globalization;
using MouseAimFlight;
using UnityEngine;

internal static class LevelHoldTests
{
    /// <summary>
    /// The C-75 as recorded in the game (0.35, 2500 m, 160-210 m/s): lift 1 g per degree at 200 m/s, 7 deg/s of pitch rate
    /// at full stick, and that a second late; its ailerons take 2.5 s from stop to stop.
    /// </summary>
    public static AgileModel Transport(float speed, float alt)
    {
        AgileModel m = new AgileModel(speed, false);
        m.FbwCorner = 100f; m.GLimit = 2.5f; m.PFactor = 10f; m.DFactor = 4f; m.IFactor = 0.001f; m.MaxRollAngVel = 10f; m.RollTightness = 0.4f;
        m.AlphaLimiter = 10f; m.AlphaStrength = 0.05f; m.YawTightness = 3f; m.SetTips(37.49f, 2.69f, -18.47f, 4.62f);
        m.RollA = 2.4f; m.RollB = 3.1f; m.AileronSpeed = 0.8f; m.AileronSteps = 0; m.TrimRate = 0.03f; m.TrimLimit = 0.1f;
        m.LiftSlope = 0.041f; m.LiftZero = -0.25f; m.PitchPower = 2f; m.PitchDamp = 1.6f; m.PitchStiffness = 2.9f;
        m.Rho = AgileModel.Density(alt);
        return m;
    }

    public sealed class Flight
    {
        public float Opened, Lowest = float.MaxValue, Highest = float.MinValue, Late, LateMin = float.MaxValue, LateMax = float.MinValue, Climb, Heading, End, LastClimb, Clear = float.MaxValue;
        public float LateRate;                          // deg/s: pitch rate from 6 s on
        public bool Blocked;                            // see GroundAhead
        public string Course = "";
    }

    private static float Up(Vector3 v) { return Mathf.Asin(Mathf.Clamp(v.normalized.y, -1f, 1f)) * Mathf.Rad2Deg; }

    /// <summary>What the instructor gets to know of the aircraft.</summary>
    public static AircraftState State(CalibratedModel m, float height)
    {
        AircraftState s = new AircraftState();
        s.Rotation = m.Q;
        s.AngularVelocity = m.AngularVelocityWorld;
        s.Velocity = m.V;
        s.RadarAltitude = height;
        s.CornerSpeed = m.ApCornerSpeed;
        s.QRatio = m.QRatio;
        s.FlyByWire = s.FbwActive = true;
        s.RollRatePerStick = m.RollRatePerStick;
        s.PitchRatePerStick = m.PitchRatePerStick;
        s.PitchRateAssist = m.PitchRateAssist;
        s.FbwQ = m.FbwQ;
        s.FbwRemap = m.FbwRemap;
        s.FbwRollTightness = m.RollTightnessValue;
        m.TipsInto(ref s);
        s.GForce = m.G;
        AgileModel agile = m as AgileModel;
        if (agile != null)
        {
            s.RollAuthority = agile.RollA;
            s.RollDamping = agile.RollB * Mathf.Sqrt(m.QRatio);
            s.RollRateEff = RollLearner.SteadyRatePerStick(agile.RollA, agile.RollB, m.QRatio, true, m.FbwRemap, m.RollTightnessValue, m.RollRatePerStick);
            if (agile.AileronSpeed > 0f)    // without ailerons that take time to turn the aircraft rolls by the law of 1.5.2
            {
                s.AileronPower = agile.RollA;
                s.AileronDamping = s.RollDamping;
                s.AileronSpeed = agile.AileronSpeed;
                s.RollTrim = agile.RollTrim * m.FbwRemap;
            }
        }
        return s;
    }

    /// <summary>
    /// The first seconds on an aim (azimuth, elevation), then the hold on the heading the nose has got to by then (see
    /// MouseAimController.StartHold). The player may pull the stick for a while, counted from the start of the hold (see
    /// HoldFlight there). The ground is far below, or as high as given for the distance flown.
    /// </summary>
    public static Flight Fly(CalibratedModel m, float bank, float azimuth, float elevation, float first, float seconds, InstructorParams prm, float pullFrom, float pullFor, Func<float, float> ground = null)
    {
        const float dt = CalibratedModel.Dt;
        Instructor ins = new Instructor();
        LevelHold hold = new LevelHold();
        m.Q = Quaternion.Euler(-Mathf.Max(elevation, -30f) * (first > 0f ? 0f : 1f), 0f, -bank);
        m.V = m.Q * Vector3.forward * m.Speed;
        m.Alt = 2500f;
        Vector3 aim = Quaternion.Euler(-elevation, azimuth, 0f) * Vector3.forward;
        Vector3 flat = new Vector3(aim.x, 0f, aim.z).normalized;
        Flight f = new Flight();
        bool on = false;
        float next = 0f, flown = 0f, urgency = 0f, look = 0f, over = -90f;
        for (float t = -first; t < seconds; t += dt)
        {
            if (t >= 0f)
            {
                float nose = Up(m.Q * Vector3.forward), path = Up(m.V);
                if (!on)
                {
                    Vector3 n = m.Q * Vector3.forward;
                    flat = new Vector3(n.x, 0f, n.z).normalized;
                    hold.Start(nose, path, nose);
                    f.Opened = m.Alt;
                }
                else if (t >= pullFrom && t < pullFrom + pullFor) hold.Start(nose, path, nose);
                else if (urgency > 0f) hold.Forget();
                on = true;
                if (ground != null && t >= look)
                {
                    float here = flown;
                    bool blocked;
                    over = GroundAhead.Climb(Strip(d => ground(here + d)), m.Alt, m.Alt - ground(here), m.Speed, m.Speed - 60f, path, out blocked);
                    f.Blocked |= blocked;
                    look += 0.25f;
                }
                hold.Step(m.Alt, m.Speed, path, nose, over, dt);
                float e = hold.Elevation * Mathf.Deg2Rad;
                aim = (flat * Mathf.Cos(e) + Vector3.up * Mathf.Sin(e)).normalized;
            }
            AircraftState s = State(m, ground != null ? m.Alt - ground(flown) : m.Alt);
            flown += new Vector3(m.V.x, 0f, m.V.z).magnitude * dt;
            f.Clear = Mathf.Min(f.Clear, s.RadarAltitude);
            bool pulled = t >= pullFrom && t < pullFrom + pullFor;
            if (pulled)
            {
                s.ManualPitch = -0.7f;
                s.ManualPitchWeight = 1f;
            }
            InstructorOutput o = ins.Step(s, aim, prm, dt);
            urgency = o.GroundUrgency;
            m.Step(pulled ? -0.7f : o.Pitch, o.Roll, o.Yaw);
            if (t < 0f) continue;
            if (t > 6f) f.LateRate = Mathf.Max(f.LateRate, Mathf.Abs(m.Qr) * Mathf.Rad2Deg);
            float climb = m.V.y;
            f.Lowest = Mathf.Min(f.Lowest, m.Alt);
            f.Highest = Mathf.Max(f.Highest, m.Alt);
            if (t > seconds * 0.6f)
            {
                f.LateMin = Mathf.Min(f.LateMin, m.Alt);
                f.LateMax = Mathf.Max(f.LateMax, m.Alt);
                f.Climb = Mathf.Max(f.Climb, Mathf.Abs(climb));
            }
            if (t >= next)
            {
                f.Course += string.Format(CultureInfo.InvariantCulture, " {0:0}s:{1:0}/{2:0.0}", t, m.Alt, climb);
                next += seconds / 12f;
            }
        }
        f.Late = f.LateMax - f.LateMin;
        f.End = m.Alt;
        f.LastClimb = Mathf.Abs(m.V.y);
        f.Heading = Vector3.Angle(flat, new Vector3(m.V.x, 0f, m.V.z));
        return f;
    }

    public static void Run(InstructorParams prm, Action<bool, string> expect)
    {
        Console.WriteLine();
        Console.WriteLine("Level flight while the HUD is arranged:");
        Case(expect, "transport, out of a 20 deg dive and a turn", Transport(190f, 2500f), 0f, 40f, -20f, 4f, 36f, prm, 150f);
        Case(expect, "transport, opened on its side", Transport(190f, 2500f), 88f, 0f, 1f, 0f, 36f, prm, 120f);
        Case(expect, "transport, slow, out of a climb", Transport(120f, 2500f), 0f, 0f, 15f, 4f, 36f, prm, 60f);
        Case(expect, "transport, opened in a 45 deg climb", Transport(190f, 2500f), 0f, 0f, 45f, 0f, 75f, prm, 20f);
        Case(expect, "FS-20, out of a 60 deg dive", Fs20(250f), 0f, -40f, -60f, 4f, 24f, prm, 1100f);
        Case(expect, "FS-20, slow, nose high", Fs20(110f), 0f, 20f, 5f, 3f, 24f, prm, 60f);
        Case(expect, "F-4E, 20 deg dive", new F4EModel(220f, false), 0f, 40f, -20f, 4f, 24f, prm, 450f);
        Case(expect, "PB-22, 20 deg dive", new PB22Model(220f, false), 0f, 40f, -20f, 4f, 24f, prm, 450f);
        Case(expect, "PB-22, opened on its side in a 45 deg climb", new PB22Model(200f, false), 60f, 0f, 45f, 0f, 26f, prm, 20f);
        Pull(expect, "transport", Transport(190f, 2500f), 3f, 50f, prm);     // as long to settle as in the cases above
        Pull(expect, "FS-20", Fs20(200f), 1.5f, 30f, prm);
        Ground(expect, "FS-20, 40 m above flat ground", Fs20(200f), 40f, 60f, x => 0f, prm, 30f, 95f, 110f);
        Ground(expect, "FS-20, 80 m above ground that rises to 90 m at 1 deg", Fs20(200f), 80f, 60f, x => Mathf.Min(90f, x * 0.0175f), prm, 60f, 180f, 200f);
        Ground(expect, "FS-20, 80 m above the plain, a 700 m mountain of 30 deg ahead", Fs20(250f), 80f, 50f, x => Hill(x, 4000f, 700f, 30f), prm, 55f, 750f, 850f);
        Ground(expect, "transport, 150 m above the plain, a 400 m hill of 15 deg ahead", Transport(180f, 2500f), 150f, 60f, x => Hill(x, 3000f, 400f, 15f), prm, 60f, 450f, 550f);
        Ground(expect, "FS-20, 200 m above a city, a tower of 450 m, 40 m wide", Fs20(260f, 9300f), 200f, 40f, x => x > 6010f && x < 6050f ? 450f : x > 3000f ? 40f : 0f, prm, 60f, 500f, 580f);
        Ground(expect, "PB-22, 60 m above the plain, a cliff of 300 m ahead", new PB22Model(220f, false), 60f, 40f, x => x > 3000f ? 300f : 0f, prm, 50f, 370f, 450f);
        Turn(expect, "transport", Transport(220f, 2500f), 3f, 200f, prm);
        Turn(expect, "transport", Transport(220f, 2500f), 5f, 200f, prm);
        Turn(expect, "FS-20", Fs20(240f), 3f, 300f, prm);
        HandOver(expect);
        Slow(expect, "FS-20", Fs20(180f, 1500f), 25f, 0.005f, 0.52f, 0f, true, prm);
        Slow(expect, "FS-20", Fs20(110f, 1500f), 25f, 0.005f, 0.52f, 0.12f, false, prm);
        Slow(expect, "transport", Transport(180f, 1500f), 10f, 0.008f, 0.12f, 0f, true, prm);
        Slow(expect, "transport", Transport(120f, 1500f), 10f, 0.008f, 0.12f, 0.12f, false, prm);
        // held to less than the fly-by-wire allows (AoAProtection = On)
        float limit = prm.AoALimit;
        foreach (float own in new float[] { 8f, 5f })
        {
            prm.AoALimit = own;
            Slow(expect, "FS-20, AoALimit " + own.ToString("0", CultureInfo.InvariantCulture), Fs20(300f, 1500f), own, 0.005f, 0.52f, 0f, true, prm);
            Slow(expect, "transport, AoALimit " + own.ToString("0", CultureInfo.InvariantCulture), Transport(200f, 1500f), own, 0.008f, 0.12f, 0f, true, prm);
        }
        prm.AoALimit = limit;
    }

    /// <summary>
    /// Opened some seconds after the aim went 150 deg to the side: straight on from there. Flown to its end, such a turn cost a
    /// transport 2000 m.
    /// </summary>
    private static void Turn(Action<bool, string> expect, string name, CalibratedModel m, float first, float gain, InstructorParams prm)
    {
        Flight f = Fly(m, 0f, 150f, 0f, first, 40f, prm, 40f, 0f);
        expect(f.Opened - f.Lowest < 40f && f.Highest - f.Opened < gain && f.Heading < 2f && f.Climb < 3f, string.Format(CultureInfo.InvariantCulture,
            "{0}, opened {1:0} s into a hard turn: {2:0} m lost, {3:0} m gained, heading {4:0.0} deg off, climb below {5:0.0} m/s at the end",
            name, first, f.Opened - f.Lowest, f.Highest - f.Opened, f.Heading, f.Climb));
        if (Environment.GetEnvironmentVariable("MAF_COURSE") == "1") Console.WriteLine("      " + f.Course);
    }

    private static AgileModel Fs20(float speed, float alt = 2500f)
    {
        AgileModel m = new AgileModel(speed, false);
        m.RollA = 14f; m.RollB = 2.1f; m.AileronSpeed = 2.8f; m.AileronSteps = 1;
        m.Rho = AgileModel.Density(alt);
        return m;
    }

    /// <summary>
    /// The only flight here that loses speed: with the throttle closed the pilot gets the aircraft back while it still flies
    /// level, and with enough of it not at all. Drag is an assumption (zero lift, and the square of the lift).
    /// </summary>
    private static void Slow(Action<bool, string> expect, string name, AgileModel m, float limiter, float zero, float induced, float thrust, bool handed, InstructorParams prm)
    {
        Instructor ins = new Instructor();
        LevelHold hold = new LevelHold();
        float from = m.Speed, elevation = 2f, look = 0f, t = 0f, climb = 0f;
        bool slow = false;
        m.Q = Quaternion.LookRotation(Vector3.forward, Vector3.up);
        m.V = Vector3.forward * m.Speed;
        m.Alt = 1500f;
        for (; t < 150f && !slow; t += CalibratedModel.Dt)
        {
            float nose = Up(m.Q * Vector3.forward), path = Up(m.V), g = Mathf.Abs(m.V.y - climb) / CalibratedModel.Dt / 9.81f;
            climb = m.V.y;
            if (t >= look)
            {
                slow = hold.Slowest(m.Speed, m.Alpha, g, limiter, t == 0f) >= m.Speed;
                look += 0.25f;
            }
            if (t == 0f) hold.Start(elevation, path, nose);
            hold.Step(m.Alt, m.Speed, path, nose, -90f, CalibratedModel.Dt);
            elevation = hold.Elevation;
            InstructorOutput o = ins.Step(State(m, m.Alt), Vector3.forward * Mathf.Cos(elevation * Mathf.Deg2Rad) + Vector3.up * Mathf.Sin(elevation * Mathf.Deg2Rad), prm, CalibratedModel.Dt);
            m.Step(o.Pitch, o.Roll, o.Yaw);
            float lift = m.LiftPerKPa(m.Alpha);
            Vector3 way = m.V.normalized;
            m.Speed += 9.81f * (thrust * Vector3.Dot(m.Q * Vector3.forward, way) - m.QBar * (zero + induced * lift * lift) - way.y) * CalibratedModel.Dt;
            m.V = way * m.Speed;
        }
        expect(slow == handed && Mathf.Abs(m.Alt - 1500f) < 15f && Mathf.Abs(Up(m.V)) < 1f && m.Alpha < limiter * 0.7f, string.Format(CultureInfo.InvariantCulture,
            "{0} at {1:0} m/s, thrust {2:0.00} of its weight: {3} {4:0} s, {5:0} m/s, {6:0.0} deg angle of attack, {7:0} m from its altitude", name, from, thrust,
            slow ? "given back as too slow after" : "flown on for", t, m.Speed, m.Alpha, m.Alt - 1500f));
    }

    /// <summary>A look at the ground that misses nothing 10 m wide or more.</summary>
    private static GroundAhead.Strip Strip(Func<float, float> ground)
    {
        return (from, to, floor) =>
        {
            Vector2 top = new Vector2(to, Mathf.Max(floor, ground(to)));
            for (float d = from; d < to; d += 10f) if (ground(d) > top.y) top = new Vector2(d, ground(d));
            return top;
        };
    }

    /// <summary>When the pilot has to have the aircraft back, and when not.</summary>
    private static void HandOver(Action<bool, string> expect)
    {
        // a wall of 2000 m, first out of sight of the last seconds, then not; and a wall that the climb is about to pass
        bool far, near, passed, flat, dive, slow, room;
        GroundAhead.Climb(Strip(d => d > 2000f ? 2000f : 0f), 500f, 500f, 200f, 140f, 0f, out far);
        GroundAhead.Climb(Strip(d => d > 1500f ? 2000f : 0f), 500f, 500f, 200f, 140f, 0f, out near);
        GroundAhead.Climb(Strip(d => d > 1500f ? 700f : 0f), 500f, 500f, 200f, 140f, 10f, out passed);
        float low = GroundAhead.Climb(Strip(d => 0f), 20f, 20f, 65f, 5f, 0f, out flat);
        GroundAhead.Climb(Strip(d => 0f), 400f, 400f, 250f, 190f, -40f, out dive);
        GroundAhead.Climb(Strip(d => d > 3000f ? 700f : 0f), 200f, 200f, 70f, 10f, 5f, out slow);
        GroundAhead.Climb(Strip(d => d > 3000f ? 300f : 0f), 200f, 200f, 70f, 10f, 5f, out room);
        expect(!far && near && !passed, "a wall is the pilot's business 8 s before it, not one that the climb gets over (" + far + ", " + near + ", " + passed + ")");
        expect(!flat && low > 0f && low < 6f && !dive, "slow and low over flat ground: up at " + low.ToString("0.0", CultureInfo.InvariantCulture) + " deg, no hand-over; nor in a dive, which is pulled out of");
        expect(slow && !room, "out of speed in front of a mountain: handed over long before it, but not for a hill it still gets over");
        bool hill = GroundAhead.Hit(Strip(d => d > 400f ? 80f : 0f), 60f, 60f, 60f, 0f), over = GroundAhead.Hit(Strip(d => d > 400f ? 40f : 0f), 60f, 60f, 60f, 0f), later = GroundAhead.Hit(Strip(d => d > 520f ? 80f : 0f), 60f, 60f, 60f, 0f);
        bool sinks = GroundAhead.Hit(Strip(d => 0f), 40f, 40f, 30f, -6f), lands = GroundAhead.Hit(Strip(d => 0f), 6f, 6f, 2f, -1.5f), hovers = GroundAhead.Hit(Strip(d => 0f), 4f, 4f, 10f, 0f);
        expect(hill && !over && !later && sinks && !lands && !hovers, "helicopter: warned of a hill as high as it flies and of sinking into the ground, not of a lower one, of touching down or of flying low (" +
            hill + ", " + over + ", " + later + ", " + sinks + ", " + lands + ", " + hovers + ")");
    }

    /// <summary>A hill this high that begins at start, with slopes this steep half way up.</summary>
    private static float Hill(float x, float start, float height, float slope)
    {
        float length = height * Mathf.PI / Mathf.Tan(slope * Mathf.Deg2Rad);
        return x < start || x > start + length ? 0f : height * 0.5f * (1f - Mathf.Cos(2f * Mathf.PI * (x - start) / length));
    }

    /// <summary>
    /// Opened low: over what is in the way and level up there, with the mod's ground guard working as it does in the game while
    /// the editor is open (see MouseAimController.FixedStep). It would not do alone: it knows flat ground only.
    /// </summary>
    private static void Ground(Action<bool, string> expect, string name, CalibratedModel m, float height, float seconds, Func<float, float> ground, InstructorParams prm, float clear, float lowest, float highest)
    {
        float yield = prm.GroundAimYieldDistance;
        prm.GroundAimYieldDistance = 0f;
        Flight f = Fly(m, 0f, 0f, 1f, 0f, seconds, prm, seconds, 0f, x => 2500f - height + ground(x));
        prm.GroundAimYieldDistance = yield;
        float end = f.End - 2500f + height;
        expect(f.Clear > clear && end > lowest && end < highest && f.LastClimb < 3f && !f.Blocked, string.Format(CultureInfo.InvariantCulture,
            "{0}: at least {1:0} m clear, {2:0} m above the plain at the end, climb {3:0.0} m/s by then{4}", name, f.Clear, end, f.LastClimb, f.Blocked ? "; it gave up" : ""));
        if (Environment.GetEnvironmentVariable("MAF_COURSE") == "1") Console.WriteLine("      " + f.Course);
    }

    /// <summary>Pulled up by hand, over a hill perhaps: it stays up there and does not go back down to the old altitude.</summary>
    private static void Pull(Action<bool, string> expect, string name, CalibratedModel m, float pull, float seconds, InstructorParams prm)
    {
        Flight f = Fly(m, 0f, 0f, 1f, 0f, seconds, prm, 5f, pull);
        expect(f.End > 2550f && f.Late < 12f && f.Climb < 3f && f.Heading < 2f, string.Format(CultureInfo.InvariantCulture,
            "{0}, pulled up by hand for {1:0.0} s: {2:0} m higher at the end, in the last {3:0} s the altitude stays within {4:0.0} m, climb below {5:0.0} m/s", name, pull, f.End - 2500f, seconds * 0.4f, f.Late, f.Climb));
        if (Environment.GetEnvironmentVariable("MAF_COURSE") == "1") Console.WriteLine("      " + f.Course);
    }

    private static void Case(Action<bool, string> expect, string name, CalibratedModel m, float bank, float azimuth, float elevation, float first, float seconds, InstructorParams prm, float loss)
    {
        Flight f = Fly(m, bank, azimuth, elevation, first, seconds, prm, seconds, 0f);
        expect(f.Late < 12f && f.Climb < 3f && f.Heading < 2f && 2500f - f.Lowest < loss, string.Format(CultureInfo.InvariantCulture,
            "{0}: in the last {1:0} s the altitude stays within {2:0.0} m, climb below {3:0.0} m/s, heading {4:0.0} deg off, {5:0} m lost to get there", name, seconds * 0.4f, f.Late, f.Climb, f.Heading, 2500f - f.Lowest));
        if (Environment.GetEnvironmentVariable("MAF_COURSE") == "1") Console.WriteLine("      " + f.Course);
    }
}
