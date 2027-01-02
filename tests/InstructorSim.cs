// Closed-loop check of plugin\src\Instructor.cs against a simple model of Nuclear Option's fly-by-wire.
//
// The model copies what ControlsFilter.FlyByWire does with the stick: pitch commands a pitch rate of
// pitch * gLimit * 9.81 / max(speed, 0.75 * cornerSpeed) about local +x (nose down), yaw commands a yaw rate,
// roll commands a roll rate below corner speed and blends toward direct aileron above it (stronger, slower,
// less damped - FlyByWire lerps the raw roll input in by its remap factor). Each axis follows with a lag; the
// flight path turns toward the nose and gravity bends it down; speed is held constant. Optional sensor noise
// and gun-recoil kicks. This is not the game's aerodynamics: it checks signs, convergence, overshoot,
// tracking lag, noise sensitivity, push-vs-roll decisions and the ground guard.
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using MouseAimFlight;

internal static class InstructorSim
{
    private sealed class Model
    {
        public float Speed = 200f;
        public float Corner = 150f;
        public float GLimit = 7f, MaxRoll = 3f, MaxYaw = 0.3f;
        public float TauP = 0.15f, TauY = 0.3f;
        public float RateNoise;      // rad/s, standard deviation of the measured angular velocity
        public bool Recoil;          // periodic pitch/yaw kicks like a firing gun
    }

    private sealed class Plane
    {
        public Quaternion Q = Quaternion.identity;
        public Vector3 RateB;        // x nose-down, y nose-right, z roll-left (rad/s)
        public Vector3 V;
        public float Alt = 3000f;
        public float G = 1f;         // load factor of the last step
    }

    private sealed class Result
    {
        public string Name;
        public float T3 = -1f, Overshoot, FinalOff, FinalBank, MaxBank, MinAlt = float.MaxValue, MaxUrgency;
        public float LateOffMean;    // mean off-angle over the last third of the run
        public float Jitter;         // mean |change| of the stick per step, summed over the three axes
        public int RollReversals;
        public bool UsedPush;
    }

    private static Random rng = new Random(1234);

    private static float Gauss()
    {
        double u1 = 1.0 - rng.NextDouble(), u2 = rng.NextDouble();
        return (float)(Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2));
    }

    private static void StepPlane(Plane p, Model m, float pitch, float roll, float yaw, float dt, float t)
    {
        float pmax = m.GLimit * 9.81f / Mathf.Max(m.Speed, m.Corner * 0.75f);
        float qr = (m.Speed / m.Corner) * (m.Speed / m.Corner);
        float remap = 1f / Mathf.Max(qr, 1f);
        // roll: rate loop at/below corner speed, toward direct aileron above it
        float rollGain = m.MaxRoll * Mathf.Lerp(Mathf.Sqrt(Mathf.Max(qr, 1f)), 1f, remap);
        float tauR = Mathf.Lerp(0.3f, 0.1f, remap);
        Vector3 cmd = new Vector3(pitch * pmax, yaw * m.MaxYaw, -roll * rollGain);
        p.RateB.x += (cmd.x - p.RateB.x) * Mathf.Min(1f, dt / m.TauP);
        p.RateB.y += (cmd.y - p.RateB.y) * Mathf.Min(1f, dt / m.TauY);
        p.RateB.z += (cmd.z - p.RateB.z) * Mathf.Min(1f, dt / tauR);
        if (m.Recoil && ((int)(t / dt)) % 5 == 0)
        {
            p.RateB.x += 0.04f;   // nose kicked up/down by recoil
            p.RateB.y += 0.02f * Gauss();
        }
        Vector3 w = p.Q * p.RateB;
        float mag = w.magnitude;
        if (mag > 1e-7f) p.Q = Quaternion.Normalize(Quaternion.AngleAxis(mag * dt * Mathf.Rad2Deg, w / mag) * p.Q);
        Vector3 nose = p.Q * Vector3.forward;
        Vector3 vdir = p.V.normalized;
        Vector3 perp = nose - vdir * Vector3.Dot(nose, vdir);
        Vector3 accel = perp * (m.Speed / 0.4f) + new Vector3(0f, -9.81f, 0f);
        p.G = perp.magnitude * (m.Speed / 0.4f) / 9.81f;
        Vector3 aPerp = accel - vdir * Vector3.Dot(accel, vdir);
        p.V = (p.V + aPerp * dt).normalized * m.Speed;
        p.Alt += p.V.y * dt;
    }

    private static Vector3 Dir(float azimuthDeg, float elevationDeg)
    {
        return Quaternion.Euler(-elevationDeg, azimuthDeg, 0f) * Vector3.forward;
    }

    private static float Bank(Quaternion q)
    {
        Vector3 f = q * Vector3.forward, u = q * Vector3.up;
        Vector3 rh = Vector3.Cross(Vector3.up, f);
        if (rh.sqrMagnitude < 1e-6f) return 0f;
        rh = rh.normalized;
        return Mathf.Atan2(Vector3.Dot(u, rh), Vector3.Dot(u, Vector3.up)) * Mathf.Rad2Deg;
    }

    private static Result Run(string name, Model m, Quaternion q0, Func<float, Vector3> aimAt, float duration, InstructorParams prm, float alt0)
    {
        rng = new Random(1234);
        Plane p = new Plane();
        p.Q = q0;
        p.V = (q0 * Vector3.forward) * m.Speed;
        p.Alt = alt0;
        Instructor ins = new Instructor();
        Result r = new Result();
        r.Name = name;
        const float dt = 0.02f;
        bool reached = false;
        float prevSign = 0f;
        float lastP = 0f, lastR = 0f, lastY = 0f, jitterSum = 0f, lateSum = 0f;
        int steps = 0, lateN = 0;
        for (float t = 0f; t < duration; t += dt)
        {
            Vector3 aim = aimAt(t);
            AircraftState s = new AircraftState();
            s.Rotation = p.Q;
            Vector3 noise = m.RateNoise > 0f ? new Vector3(Gauss(), Gauss(), Gauss()) * m.RateNoise : Vector3.zero;
            s.AngularVelocity = p.Q * (p.RateB + noise);
            s.Velocity = p.V;
            s.RadarAltitude = p.Alt;
            s.CornerSpeed = m.Corner;
            s.QRatio = (m.Speed / m.Corner) * (m.Speed / m.Corner);
            s.FlyByWire = true;
            s.FbwActive = true;
            s.RollRatePerStick = m.MaxRoll;
            s.GForce = p.G;
            s.PitchRatePerStick = m.GLimit * 9.81f / Mathf.Max(m.Speed, m.Corner * 0.75f);
            s.FbwQ = s.QRatio;
            InstructorOutput o = ins.Step(s, aim, prm, dt);
            if (o.PushMode) r.UsedPush = true;
            r.MaxUrgency = Mathf.Max(r.MaxUrgency, o.GroundUrgency);
            if (steps > 0) jitterSum += Mathf.Abs(o.Pitch - lastP) + Mathf.Abs(o.Roll - lastR) + Mathf.Abs(o.Yaw - lastY);
            lastP = o.Pitch; lastR = o.Roll; lastY = o.Yaw;
            steps++;
            if (name == traceName && steps % 5 == 1)
                Console.WriteLine(string.Format("  t {0,5:0.00}  off {1,6:0.0}  rollErr {2,7:0.0}  bank {3,7:0.0}  bankW {4:0.00}  push {5}  P {6,5:0.00} R {7,5:0.00} Y {8,5:0.00}",
                    t, o.OffAngle, o.RollError, Bank(p.Q), o.BankWeight, o.PushMode ? "Y" : "N", o.Pitch, o.Roll, o.Yaw));
            StepPlane(p, m, o.Pitch, o.Roll, o.Yaw, dt, t);
            float off = Vector3.Angle(p.Q * Vector3.forward, aim);
            if (!reached && off < 3f) { reached = true; r.T3 = t; }
            if (reached) r.Overshoot = Mathf.Max(r.Overshoot, off);
            if (t > duration * 2f / 3f) { lateSum += off; lateN++; }
            float sgn = Mathf.Abs(o.Roll) > 0.3f ? Mathf.Sign(o.Roll) : 0f;
            if (sgn != 0f && prevSign != 0f && sgn != prevSign) r.RollReversals++;
            if (sgn != 0f) prevSign = sgn;
            r.MaxBank = Mathf.Max(r.MaxBank, Mathf.Abs(Bank(p.Q)));
            r.MinAlt = Mathf.Min(r.MinAlt, p.Alt);
        }
        r.FinalOff = Vector3.Angle(p.Q * Vector3.forward, aimAt(duration));
        r.FinalBank = Bank(p.Q);
        r.Jitter = steps > 1 ? jitterSum / (steps - 1) : 0f;
        r.LateOffMean = lateN > 0 ? lateSum / lateN : 0f;
        return r;
    }

    private static int failures;
    private static string traceName; // InstructorSim.exe trace "<case name>" prints that case step by step

    private static void Expect(bool ok, string what)
    {
        Console.WriteLine((ok ? "  ok    " : "  FAIL  ") + what);
        if (!ok) failures++;
    }

    private static InstructorOutput FirstStep(Quaternion q0, Vector3 aim, InstructorParams prm)
    {
        AircraftState s = new AircraftState();
        s.Rotation = q0;
        s.Velocity = (q0 * Vector3.forward) * 200f;
        s.RadarAltitude = 3000f;
        s.CornerSpeed = 150f;
        s.QRatio = 1.78f;
        s.FlyByWire = true;
        s.FbwActive = true;
        s.RollRatePerStick = 3f;
        return new Instructor().Step(s, aim, prm, 0.02f);
    }

    private static void Table(List<Result> res)
    {
        Console.WriteLine(string.Format("{0,-30} {1,6} {2,6} {3,7} {4,7} {5,7} {6,8} {7,4} {8,4} {9,7} {10,6} {11,6}",
            "case", "t<3deg", "oversh", "finalOf", "lateOff", "finBank", "maxBank", "rev", "push", "minAlt", "ground", "jitter"));
        foreach (Result r in res)
        {
            Console.WriteLine(string.Format("{0,-30} {1,6} {2,6:0.0} {3,7:0.0} {4,7:0.0} {5,7:0.0} {6,8:0.0} {7,4} {8,4} {9,7:0} {10,6:0.00} {11,6:0.000}",
                r.Name, r.T3 < 0f ? "never" : r.T3.ToString("0.0"), r.Overshoot, r.FinalOff, r.LateOffMean, r.FinalBank, r.MaxBank,
                r.RollReversals, r.UsedPush ? "yes" : "no", r.MinAlt, r.MaxUrgency, r.Jitter));
        }
    }

    private static int Main(string[] args)
    {
        if (args.Length >= 2 && args[0] == "replay")
        {
            string report;
            bool ok = F4ETests.Replay(args[1], args.Length > 2 ? float.Parse(args[2]) : 30f, args.Length > 3 ? float.Parse(args[3]) : 46f, out report);
            Console.WriteLine(report);
            return ok ? 0 : 1;
        }
        if (args.Length >= 2 && args[0] == "trace") traceName = F4ETests.TraceName = args[1];
        if (args.Length >= 1 && args[0] == "f16exp")
        {
            F16Experiments();
            return 0;
        }
        if (args.Length >= 1 && args[0] == "f16hs")
        {
            F16HighSpeedExperiments();
            return 0;
        }
        InstructorParams prm = new InstructorParams();
        if (args.Contains("legacy134")) prm.Legacy134 = true;   // the whole suite on the 1.3.4 law, for comparison

        Console.WriteLine("Sign checks (first step, level flight heading +z):");
        InstructorOutput a = FirstStep(Quaternion.identity, Dir(90f, 0f), prm);
        Expect(a.Roll > 0.5f, "aim 90 deg right -> roll right (roll > 0), got " + a.Roll.ToString("0.00"));
        Expect(a.Yaw > 0f, "aim 90 deg right -> rudder right (yaw > 0), got " + a.Yaw.ToString("0.00"));
        a = FirstStep(Quaternion.identity, Dir(0f, 20f), prm);
        Expect(a.Pitch < -0.5f, "aim 20 deg up -> nose up (pitch < 0), got " + a.Pitch.ToString("0.00"));
        Expect(Mathf.Abs(a.Roll) < 0.05f, "aim 20 deg up -> no roll, got " + a.Roll.ToString("0.00"));
        a = FirstStep(Quaternion.identity, Dir(0f, -5f), prm);
        Expect(a.Pitch > 0.1f && a.PushMode, "aim 5 deg down -> push (pitch > 0, push mode), got " + a.Pitch.ToString("0.00"));
        a = FirstStep(Quaternion.identity, Dir(-3f, 0f), prm);
        Expect(a.Yaw < 0f, "aim 3 deg left -> rudder left (yaw < 0), got " + a.Yaw.ToString("0.00"));
        a = FirstStep(Quaternion.Euler(0f, 0f, 40f), Dir(0f, 0f), prm);
        Expect(a.Roll > 0.3f, "banked 40 deg left, aim ahead -> roll right to level, got " + a.Roll.ToString("0.00"));

        Model fbw = new Model();
        Quaternion level = Quaternion.identity;
        List<Result> res = new List<Result>();
        res.Add(Run("right 90", fbw, level, t => Dir(90f, 0f), 20f, prm, 3000f));
        res.Add(Run("left 135, 10 down", fbw, level, t => Dir(-135f, -10f), 25f, prm, 3000f));
        res.Add(Run("up 30", fbw, level, t => Dir(0f, 30f), 15f, prm, 3000f));
        res.Add(Run("down 10", fbw, level, t => Dir(0f, -10f), 15f, prm, 3000f));
        res.Add(Run("down 60", fbw, level, t => Dir(0f, -60f), 10f, prm, 8000f));
        res.Add(Run("straight behind", fbw, level, t => Dir(180f, 0f), 30f, prm, 3000f));
        res.Add(Run("fine 2 right 1 up", fbw, level, t => Dir(2f, 1f), 10f, prm, 3000f));
        res.Add(Run("inverted, aim ahead", fbw, Quaternion.Euler(0f, 0f, 180f), t => Dir(0f, 0f), 10f, prm, 3000f));
        res.Add(Run("track 15 deg/s right", fbw, level, t => Dir(15f * t, 0f), 20f, prm, 3000f));
        // Ground guard. It keeps the aircraft above GroundClearance (5 m), wherever the aim is. To attack in a dive or to fly a
        // drone into its target the player switches it off (GroundAvoidanceKey).
        InstructorParams guardOff = Clone(prm);
        guardOff.GroundAvoidance = false;
        res.Add(Run("dive at the ground from 900 m, guard off", fbw, Quaternion.Euler(30f, 0f, 0f), t => Dir(0f, -45f), 20f, guardOff, 900f));
        res.Add(Run("dive at the ground from 900 m", fbw, Quaternion.Euler(30f, 0f, 0f), t => Dir(0f, -45f), 20f, prm, 900f));
        res.Add(Run("level, aim 20 down at 250 m", fbw, level, t => Dir(0f, -20f), 20f, prm, 250f));
        res.Add(Run("level at 60 m, aim level", fbw, level, t => Dir(0f, 0f), 30f, prm, 60f));
        res.Add(Run("level at 8 m, aim level", fbw, level, t => Dir(0f, 0f), 30f, prm, 8f));
        res.Add(Run("at 40 m, 1 deg down, level at 4 s", fbw, level, t => Dir(0f, t < 4f ? -1f : 0f), 30f, prm, 40f));
        res.Add(Run("10 m, turn right 90 on the horizon", fbw, level, t => Dir(90f, 0f), 20f, prm, 10f));
        res.Add(Run("down 60 at 4000 m", fbw, level, t => Dir(0f, -60f), 6f, prm, 4000f));
        Console.WriteLine();
        Console.WriteLine("Closed loop, 200 m/s, 7 g fly-by-wire model:");
        Table(res);

        // Lateral tracking: aim drifting sideways on the horizon, as when following a crossing target.
        InstructorParams noLead = Clone(prm);
        noLead.AimLeadTime = 0f;
        InstructorParams v1 = V1Defaults();
        List<Result> track = new List<Result>();
        track.Add(Run("track 3 deg/s, v1 defaults", fbw, level, t => Dir(3f * t, 0f), 15f, v1, 3000f));
        track.Add(Run("track 3 deg/s, no aim lead", fbw, level, t => Dir(3f * t, 0f), 15f, noLead, 3000f));
        track.Add(Run("track 3 deg/s", fbw, level, t => Dir(3f * t, 0f), 15f, prm, 3000f));
        track.Add(Run("track 8 deg/s, v1 defaults", fbw, level, t => Dir(8f * t, 0f), 15f, v1, 3000f));
        track.Add(Run("track 8 deg/s, no aim lead", fbw, level, t => Dir(8f * t, 0f), 15f, noLead, 3000f));
        track.Add(Run("track 8 deg/s", fbw, level, t => Dir(8f * t, 0f), 15f, prm, 3000f));
        Console.WriteLine();
        Console.WriteLine("Lateral tracking (lateOff = mean lag over the last 5 s):");
        Table(track);

        // Noise / recoil: straight flight, aim ahead. Jitter = mean stick change per physics step.
        Model noisy = new Model();
        noisy.RateNoise = 0.03f;
        noisy.Recoil = true;
        List<Result> shake = new List<Result>();
        shake.Add(Run("noise+recoil, v1 defaults", noisy, level, t => Dir(0f, 2f), 10f, v1, 3000f));
        shake.Add(Run("noise+recoil", noisy, level, t => Dir(0f, 2f), 10f, prm, 3000f));
        Model fast = new Model();
        fast.Speed = 320f;
        shake.Add(Run("320 m/s right 90, v1 defaults", fast, level, t => Dir(90f, 0f), 15f, v1, 3000f));
        shake.Add(Run("320 m/s right 90", fast, level, t => Dir(90f, 0f), 15f, prm, 3000f));
        shake.Add(Run("320 m/s fine 3 right", fast, level, t => Dir(3f, 0f), 8f, prm, 3000f));
        Console.WriteLine();
        Console.WriteLine("Noise, recoil and high speed (direct-aileron roll):");
        Table(shake);

        Console.WriteLine();
        Console.WriteLine("Expectations:");
        Dictionary<string, Result> by = new Dictionary<string, Result>();
        foreach (Result r in res) by[r.Name] = r;
        foreach (Result r in track) by[r.Name] = r;
        foreach (Result r in shake) by[r.Name] = r;
        Expect(by["right 90"].T3 > 0f && by["right 90"].FinalOff < 2f, "90 deg turn converges");
        Expect(by["right 90"].MaxBank > 45f, "90 deg turn is flown banked (bank-to-turn), max bank " + by["right 90"].MaxBank.ToString("0"));
        Expect(Mathf.Abs(by["right 90"].FinalBank) < 10f, "wings level again after the turn, bank " + by["right 90"].FinalBank.ToString("0.0"));
        Expect(by["right 90"].Overshoot < 6f, "no large overshoot after the 90 deg turn");
        Expect(by["left 135, 10 down"].FinalOff < 2f, "135 deg descending turn converges");
        Expect(by["up 30"].FinalOff < 2f && by["up 30"].MaxBank < 10f, "30 deg climb converges without rolling");
        Expect(by["down 10"].UsedPush && by["down 10"].MaxBank < 15f, "10 deg down is reached by pushing, not rolling inverted");
        Expect(by["down 60"].FinalOff < 3f, "60 deg dive converges");
        Expect(by["straight behind"].FinalOff < 3f, "target straight behind is reached");
        Expect(by["fine 2 right 1 up"].T3 >= 0f && by["fine 2 right 1 up"].MaxBank < 20f, "fine aim without a big bank");
        Expect(Mathf.Abs(by["inverted, aim ahead"].FinalBank) < 10f, "inverted start rolls upright");
        Expect(by["track 15 deg/s right"].LateOffMean < 12f, "tracks a 15 deg/s aim (lag " + by["track 15 deg/s right"].LateOffMean.ToString("0.0") + " deg)");
        Expect(by["dive at the ground from 900 m, guard off"].MinAlt < 2f && by["dive at the ground from 900 m, guard off"].MaxUrgency < 0.01f,
            "with the guard off an aim on the ground is flown into, no pull-up (drone / attack; min alt " + by["dive at the ground from 900 m, guard off"].MinAlt.ToString("0") + " m)");
        Expect(by["dive at the ground from 900 m"].MinAlt > 3f, "with the guard on the aircraft is pulled out of the same dive (min alt " + by["dive at the ground from 900 m"].MinAlt.ToString("0") + " m)");
        Expect(by["level, aim 20 down at 250 m"].MinAlt > 3f, "... and a low-level dive is stopped (min alt " + by["level, aim 20 down at 250 m"].MinAlt.ToString("0") + " m)");
        Expect(by["level at 60 m, aim level"].MinAlt > 3f, "level flight at 60 m does not sink into the ground (min alt " + by["level at 60 m, aim level"].MinAlt.ToString("0") + " m)");
        Expect(by["level at 8 m, aim level"].MinAlt > 3f, "level flight at 8 m holds (min alt " + by["level at 8 m, aim level"].MinAlt.ToString("0.0") + " m)");
        Expect(by["at 40 m, 1 deg down, level at 4 s"].MinAlt > 3f && by["at 40 m, 1 deg down, level at 4 s"].MinAlt < 15f,
            "descends below the old 20-30 m floor and levels off above 3 m (min alt " + by["at 40 m, 1 deg down, level at 4 s"].MinAlt.ToString("0.0") + " m)");
        Expect(by["10 m, turn right 90 on the horizon"].MinAlt > 3f && by["10 m, turn right 90 on the horizon"].FinalOff < 3f,
            "a 90 deg turn at 10 m does not sink into the ground (min alt " + by["10 m, turn right 90 on the horizon"].MinAlt.ToString("0.0") + " m)");
        Expect(by["down 60 at 4000 m"].T3 > 0f, "a steep dive well above the ground is not blocked");
        Expect(by["track 3 deg/s"].LateOffMean < 0.6f * by["track 3 deg/s, v1 defaults"].LateOffMean,
            "slow lateral tracking lag cut vs v1 (" + by["track 3 deg/s, v1 defaults"].LateOffMean.ToString("0.00") + " -> " + by["track 3 deg/s"].LateOffMean.ToString("0.00") + " deg)");
        Expect(by["track 8 deg/s"].LateOffMean < 0.6f * by["track 8 deg/s, v1 defaults"].LateOffMean,
            "fast lateral tracking lag cut vs v1 (" + by["track 8 deg/s, v1 defaults"].LateOffMean.ToString("0.00") + " -> " + by["track 8 deg/s"].LateOffMean.ToString("0.00") + " deg)");
        Expect(by["noise+recoil"].Jitter < 0.5f * by["noise+recoil, v1 defaults"].Jitter,
            "stick jitter from noise/recoil at most half of v1 (" + by["noise+recoil, v1 defaults"].Jitter.ToString("0.000") + " -> " + by["noise+recoil"].Jitter.ToString("0.000") + ")");
        Expect(by["320 m/s right 90"].RollReversals <= 2 && by["320 m/s right 90"].FinalOff < 3f, "high speed 90 deg turn without roll oscillation");
        Expect(by["320 m/s fine 3 right"].RollReversals <= 2 && by["320 m/s fine 3 right"].LateOffMean < 1f, "high speed fine aim settles");
        foreach (Result r in res) Expect(r.RollReversals <= 3, r.Name + ": no roll oscillation (" + r.RollReversals + " reversals)");

        F4ESection(prm);
        PB22Section(prm);
        F16Section(prm);
        AgileSection(prm);
        HeloSection();
        HudArrangementTests.Run(Expect);
        LevelHoldTests.Run(prm, Expect);
        PitchSwingTests.Run(prm, Expect);
        QuickRollTests.Run(prm, Expect);
        HardTurnTests.Run(prm, Expect);
        BankLimitTests.Run(prm, Expect);
        GroundGuardTests.Run(prm, Expect);
        LangTests.Run(Expect);

        Console.WriteLine();
        Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED");
        return failures == 0 ? 0 : 1;
    }

    /// <summary>PB-22 model: validation against its flight record, then the left turn that lost 500 m in the game.</summary>
    private static void PB22Section(InstructorParams prm)
    {
        Console.WriteLine();
        Console.WriteLine("PB-22 model calibrated from tests\\data\\flight_20261128_081712.csv:");
        string csv = System.IO.Path.GetFullPath(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(typeof(InstructorSim).Assembly.Location), "..", "data", "flight_20261128_081712.csv"));
        if (!System.IO.File.Exists(csv))
        {
            Console.WriteLine("  (flight record not found, PB-22 checks skipped)");
            return;
        }
        string report;
        bool ok = F4ETests.Replay(csv, 0f, 50f, v => new PB22Model(v, false), 0.8f, 3f, out report);
        Expect(ok, "model reproduces the recorded roll rate from the recorded stick below 3 g: " + report);

        Func<float, bool, CalibratedModel> make = (v, g) => new PB22Model(v, g);
        InstructorParams old = Clone(prm);   // 1.2.0: no slow-roll bank limit, rudder not capped
        old.Legacy152 = true;
        old.SlowRollBankLimit = false;
        old.RudderMaxError = 0f;
        const float W0 = 36.5f, W1 = 50f; // the left turn toward the enemy (game time 593-606 s)
        F4ETests.FlyOptions o120 = new F4ETests.FlyOptions();
        o120.Old120 = true; o120.WindowFrom = W0; o120.WindowTo = W1;
        F4ETests.FlyOptions oLearned = new F4ETests.FlyOptions();
        oLearned.Preset = true; oLearned.PresetA = PB22Model.LearnedA; oLearned.PresetB = PB22Model.LearnedB; oLearned.WindowFrom = W0; oLearned.WindowTo = W1;
        F4ETests.FlyOptions oLearn = new F4ETests.FlyOptions();
        oLearn.Learn = true; oLearn.WindowFrom = W0; oLearn.WindowTo = W1;
        List<F4ETests.Result> pr = new List<F4ETests.Result>();
        pr.Add(F4ETests.FlyRecorded("1.2.0: left turn 36-50 s", csv, 36f, W1, old, false, make, o120));
        pr.Add(F4ETests.FlyRecorded("roll fix only: left turn", csv, 36f, W1, old, false, make, oLearned));
        pr.Add(F4ETests.FlyRecorded("left turn 36-50 s", csv, 36f, W1, prm, false, make, oLearned));
        pr.Add(F4ETests.FlyRecorded("1.2.0: whole record", csv, 0f, W1, old, false, make, o120));
        pr.Add(F4ETests.FlyRecorded("whole record, learning in flight", csv, 0f, W1, prm, false, make, oLearn));
        Console.WriteLine(string.Format("{0,-34} {1,8} {2,8} {3,8} {4,7} {5,6} {6,10} {7,8}", "case", "altLoss", "bankWin", "maxBank", "minAlt", "rRev", "learn A/B", "rateEff"));
        foreach (F4ETests.Result r in pr)
            Console.WriteLine(string.Format("{0,-34} {1,8:0} {2,8:0} {3,8:0} {4,7:0} {5,6} {6,10} {7,8:0.00}",
                r.Name, r.AltLoss, r.MaxBankWin, r.MaxBank, r.MinAlt, r.RollReversals,
                r.LearnedA > 0f ? r.LearnedA.ToString("0.00") + "/" + r.LearnedB.ToString("0.00") : "-", r.RollEff));
        Dictionary<string, F4ETests.Result> by = new Dictionary<string, F4ETests.Result>();
        foreach (F4ETests.Result r in pr) by[r.Name] = r;
        F4ETests.Result a = by["1.2.0: left turn 36-50 s"], b = by["left turn 36-50 s"], w0 = by["1.2.0: whole record"], w1 = by["whole record, learning in flight"];
        // The model has no high-AoA roll-off, so it cannot show the overbank itself; closed loop it checks that the
        // new law flies the recorded aim no worse, and that the learner finds the aircraft.
        Expect(b.AltLoss <= a.AltLoss + 20f && b.MaxBankWin <= 95f && w1.AltLoss <= w0.AltLoss + 20f,
            "closed loop on the model, recorded aim: no extra sink, bank within 95 deg (" + a.AltLoss.ToString("0") + " -> " + b.AltLoss.ToString("0") + " m, " + b.MaxBankWin.ToString("0") + " deg)");
        Expect(w1.LearnedA > 0.6f * PB22Model.LearnedA && w1.LearnedA < 1.6f * PB22Model.LearnedA && w1.LearnedB > 0.5f * PB22Model.LearnedB && w1.LearnedB < 1.6f * PB22Model.LearnedB,
            "the roll learner finds the PB-22's slow, damped roll in flight (A " + w1.LearnedA.ToString("0.00") + " vs " + PB22Model.LearnedA.ToString("0.00") +
            ", B " + w1.LearnedB.ToString("0.00") + " vs " + PB22Model.LearnedB.ToString("0.00") + ", steady roll rate per stick " + w1.RollEff.ToString("0.00") + " rad/s, the fly-by-wire's nominal 3)");

        // What each law commands in the very states of the record (open loop): 1.2.0 as it was, 1.3.0 with the
        // learned roll response, the aircraft's own 15 deg alpha limit and the wing span.
        List<F4ETests.Decisions> dec = new List<F4ETests.Decisions>();
        foreach (float[] win in new[] { new[] { 20f, 30f }, new[] { 36f, 50f } })
        {
            string w = win[0].ToString("0") + "-" + win[1].ToString("0") + " s";
            dec.Add(F4ETests.Decide("1.2.0, " + w, csv, win[0], win[1], old, false, 0f, 15f, 0f, 0f, 0f, 0f, PB22Model.ApCorner));
            dec.Add(F4ETests.Decide("1.3.0, " + w, csv, win[0], win[1], prm, true, 15f, 15f, PB22Model.LearnedA, PB22Model.LearnedB, PB22Model.RollTightness, 11f, PB22Model.ApCorner));
        }
        Console.WriteLine(string.Format("{0,-20} {1,12} {2,12} {3,16} {4,10}", "decisions", "pull@AoA>15", "maxBankGoal", "rollBack@|bank|>100", "maxRudder"));
        foreach (F4ETests.Decisions d in dec)
            Console.WriteLine(string.Format("{0,-20} {1,12:0.00} {2,12:0} {3,16:0.00} {4,10:0.00}", d.Name, d.PullHighAoA, d.MaxBankGoal, d.RollBackOverbanked, d.MaxRudder));
        F4ETests.Decisions oR = dec[0], nR = dec[1], oL = dec[2], nL = dec[3];
        Expect(oL.PullHighAoA > 0.5f && nL.PullHighAoA < 0.1f && oR.PullHighAoA > 0.5f && nR.PullHighAoA < 0.1f,
            "above the PB-22's 15 deg alpha limit 1.3.0 unloads where 1.2.0 kept pulling (left turn " + oL.PullHighAoA.ToString("0.00") + " -> " + nL.PullHighAoA.ToString("0.00") +
            ", right turn " + oR.PullHighAoA.ToString("0.00") + " -> " + nR.PullHighAoA.ToString("0.00") + ")");
        Expect(oL.MaxBankGoal > 110f && nL.MaxBankGoal < 100f,
            "left turn toward an aim on the horizon: 1.2.0 aimed for " + oL.MaxBankGoal.ToString("0") + " deg of bank, 1.3.0 stays at " + nL.MaxBankGoal.ToString("0"));
        Expect(nL.RollBackOverbanked > 0.8f && nL.RollBackOverbanked > oL.RollBackOverbanked + 0.2f,
            "once overbanked past 100 deg 1.3.0 rolls back with full stick (" + oL.RollBackOverbanked.ToString("0.00") + " -> " + nL.RollBackOverbanked.ToString("0.00") + ")");
        Expect(oR.MaxRudder > 0.8f && nR.MaxRudder < 0.4f && nL.MaxRudder < 0.4f,
            "no more full rudder (a 1 rad/s yaw-rate demand) in the big turns (" + oR.MaxRudder.ToString("0.00") + " -> " + nR.MaxRudder.ToString("0.00") + ")");
    }

    /// <summary>F-16 dive attack (flight_20261128_120046.csv): the roll goal flipping while diving at an aim just below the nose.</summary>
    private static void F16Section(InstructorParams prm)
    {
        Console.WriteLine();
        Console.WriteLine("F-16 dive attack, tests\\data\\flight_20261128_120046.csv (decision replay of the recorded states):");
        string csv = System.IO.Path.GetFullPath(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(typeof(InstructorSim).Assembly.Location), "..", "data", "flight_20261128_120046.csv"));
        if (!System.IO.File.Exists(csv))
        {
            Console.WriteLine("  (flight record not found, F-16 checks skipped)");
            return;
        }
        InstructorParams old = Clone(prm);
        old.Legacy131 = true;
        List<F4ETests.Decisions> dec = new List<F4ETests.Decisions>();
        foreach (float[] win in new[] { new[] { 40f, 49f }, new[] { 0f, 40f } })
        {
            string w = win[0].ToString("0") + "-" + win[1].ToString("0") + " s";
            dec.Add(F4ETests.Decide("1.3.1, " + w, csv, win[0], win[1], old, true, 32f, 32f, 4.52f, 0f, 0.45f, 4.9f, 170f));
            dec.Add(F4ETests.Decide("1.3.2, " + w, csv, win[0], win[1], prm, true, 32f, 32f, 4.52f, 0f, 0.45f, 4.9f, 170f));
        }
        Console.WriteLine(string.Format("{0,-20} {1,8} {2,10} {3,12} {4,10}", "decisions", "steps", "goalFlips", "stickRevs", "maxBankGoal"));
        foreach (F4ETests.Decisions d in dec)
            Console.WriteLine(string.Format("{0,-20} {1,8} {2,10} {3,12} {4,10:0}", d.Name, d.Steps, d.GoalFlips, d.StickReversals, d.MaxBankGoal));
        // (Open loop over states that were themselves rocking says little about the new law; shown for reference.)

        // Closed loop on the F-16 model: the pilot's recorded aim through the roll-in, the dive and the pull-out.
        Func<float, bool, CalibratedModel> make = (v, g) => new F16Model(v, g);
        F4ETests.FlyOptions learned = new F4ETests.FlyOptions();
        learned.Preset = true; learned.PresetA = F16Model.RollA; learned.PresetB = 0f;
        learned.WindowFrom = 41.5f; learned.WindowTo = 45.5f; // the steady part of the dive (game time 544.8-548.8 s)
        List<F4ETests.Result> fr = new List<F4ETests.Result>();
        fr.Add(F4ETests.FlyRecorded("1.3.1: recorded roll-in and dive", csv, 36f, 49f, old, false, make, learned));
        fr.Add(F4ETests.FlyRecorded("recorded roll-in and dive", csv, 36f, 49f, prm, false, make, learned));
        // scripted: rolled in at 107 deg, 280 m/s, aim 16 deg below the horizon; small corrections of the aim
        // every 1.5-2 s as when putting the pipper on a ground target
        Func<float, Vector3> diveAim = t => F4ETests.Dir(t < 2f ? 0f : (t < 4f ? 0.6f : (t < 6f ? -0.3f : 0.2f)), t < 4f ? -16f : -15.5f);
        F16Model m1 = new F16Model(280f, false); m1.Q = Quaternion.Euler(13f, 0f, -107f);
        F16Model m2 = new F16Model(280f, false); m2.Q = Quaternion.Euler(13f, 0f, -107f);
        fr.Add(FlyFrom("1.3.1: dive 280 m/s from 107 deg bank", m1, 2500f, diveAim, 8f, old, learned));
        fr.Add(FlyFrom("dive 280 m/s from 107 deg bank", m2, 2500f, diveAim, 8f, prm, learned));
        Console.WriteLine(string.Format("{0,-40} {1,6} {2,8} {3,10} {4,8} {5,8}", "case", "rRev", "maxBank", "bankSteady", "lateOff", "rollRms"));
        foreach (F4ETests.Result r in fr)
            Console.WriteLine(string.Format("{0,-40} {1,6} {2,8:0} {3,10:0} {4,8:0.0} {5,8:0}", r.Name, r.RollReversals, r.MaxBank, r.MaxBankWin, r.LateOff, r.RollRateRms));
        F16HighSpeedSection(prm);
        F16AttackRunSection(prm);
        F4ETests.Decisions oD = dec[0], nD = dec[1];
        Expect(oD.GoalFlips >= 3 && nD.GoalFlips <= 1,
            "fed the recorded dive, the roll goal no longer jumps between wings level and inverted (" + oD.GoalFlips + " -> " + nD.GoalFlips + " jumps over 90 deg in one step)");
        Expect(fr[1].RollRateRms < 0.75f * fr[0].RollRateRms && fr[1].MaxBankWin < 0.5f * fr[0].MaxBankWin && fr[1].RollReversals < fr[0].RollReversals,
            "closed loop with the recorded aim: the dive no longer rocks (bank in the steady part within " + fr[1].MaxBankWin.ToString("0") + " deg, was " + fr[0].MaxBankWin.ToString("0") +
            "; roll rate rms " + fr[0].RollRateRms.ToString("0") + " -> " + fr[1].RollRateRms.ToString("0") + " deg/s, reversals " + fr[0].RollReversals + " -> " + fr[1].RollReversals + ")");
        Expect(fr[3].RollReversals <= 3 && fr[3].LateOff < 1.5f && fr[3].RollRateRms <= fr[2].RollRateRms,
            "scripted dive from a 107 deg roll-in with small aim corrections: rolls upright and holds the aim (" + fr[2].RollReversals + " -> " + fr[3].RollReversals +
            " reversals, roll rate rms " + fr[2].RollRateRms.ToString("0") + " -> " + fr[3].RollRateRms.ToString("0") + ", late off " + fr[3].LateOff.ToString("0.0") + " deg)");
    }

    /// <summary>Parameter experiments on the recorded F-16 dive (InstructorSim.exe f16exp).</summary>
    private static void F16Experiments()
    {
        string csv = System.IO.Path.GetFullPath(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(typeof(InstructorSim).Assembly.Location), "..", "data", "flight_20261128_120046.csv"));
        Func<float, bool, CalibratedModel> make = (v, g) => new F16Model(v, g);
        F4ETests.FlyOptions learned = new F4ETests.FlyOptions();
        learned.Preset = true; learned.PresetA = F16Model.RollA; learned.PresetB = 0f; learned.WindowFrom = 40.5f; learned.WindowTo = 49f;
        var variants = new List<KeyValuePair<string, InstructorParams>>();
        InstructorParams b = new InstructorParams();
        variants.Add(new KeyValuePair<string, InstructorParams>("current", b));
        InstructorParams l131 = Clone(b); l131.Legacy131 = true; variants.Add(new KeyValuePair<string, InstructorParams>("legacy131", l131));
        InstructorParams noFF = Clone(b); noFF.AimRateFeedForward = 0f; variants.Add(new KeyValuePair<string, InstructorParams>("no aim FF", noFF));
        InstructorParams tg3 = Clone(b); tg3.TurnGain = 0.3f; variants.Add(new KeyValuePair<string, InstructorParams>("TurnGain 0.3", tg3));
        InstructorParams both = Clone(b); both.TurnGain = 0.3f; both.AimRateFeedForward = 0f; variants.Add(new KeyValuePair<string, InstructorParams>("TurnGain 0.3, no FF", both));
        InstructorParams lead = Clone(b); lead.AimLeadTime = 0f; variants.Add(new KeyValuePair<string, InstructorParams>("no aim lead", lead));
        InstructorParams noFine = Clone(b); noFine.FineAimAngle = 0f; variants.Add(new KeyValuePair<string, InstructorParams>("no fine-aim zone", noFine));
        InstructorParams noCap = Clone(b); noCap.TurnSpeedCap = 0f; variants.Add(new KeyValuePair<string, InstructorParams>("no speed cap", noCap));
        InstructorParams cap1 = Clone(b); cap1.TurnSpeedCap = 1f; variants.Add(new KeyValuePair<string, InstructorParams>("speed cap 1.0", cap1));
        InstructorParams fine6 = Clone(b); fine6.FineAimAngle = 6f; variants.Add(new KeyValuePair<string, InstructorParams>("fine-aim 6 deg", fine6));
        InstructorParams ff5 = Clone(b); ff5.AimRateFeedForward = 0.5f; variants.Add(new KeyValuePair<string, InstructorParams>("aim FF 0.5", ff5));
        InstructorParams noFineFF = Clone(b); noFineFF.FineAimFeedForward = false; variants.Add(new KeyValuePair<string, InstructorParams>("FF not faded by error", noFineFF));
        InstructorParams ffg07 = Clone(b); ffg07.AimFeedForwardMaxG = 0.7f; variants.Add(new KeyValuePair<string, InstructorParams>("FF max 0.7 g", ffg07));
        InstructorParams ffg07n = Clone(b); ffg07n.AimFeedForwardMaxG = 0.7f; ffg07n.FineAimFeedForward = false; variants.Add(new KeyValuePair<string, InstructorParams>("FF max 0.7 g, not faded", ffg07n));
        for (int k = 0; k < 6; k++)
        {
            InstructorParams fz = Clone(b);
            fz.FineAimAngle = new[] { 0f, 1.5f, 2f, 2.5f, 3f, 4f }[k];
            variants.Add(new KeyValuePair<string, InstructorParams>("fine-aim " + fz.FineAimAngle.ToString("0.0") + " deg", fz));
        }
        foreach (float ff in new[] { 0.75f, 0.6f })
            foreach (float fa in new[] { 3f, 3.5f })
            {
                InstructorParams c = Clone(b);
                c.FineAimAngle = fa; c.AimRateFeedForward = ff;
                variants.Add(new KeyValuePair<string, InstructorParams>("fine " + fa.ToString("0.0") + ", FF " + ff.ToString("0.00"), c));
            }
        foreach (var kv in variants)
        {
            F4ETests.Result r = F4ETests.FlyRecorded(kv.Key, csv, 40.5f, 49f, kv.Value, false, make, learned);
            F4ETests.FlyOptions steady = new F4ETests.FlyOptions();
            steady.Preset = true; steady.PresetA = F16Model.RollA; steady.WindowFrom = 41.5f; steady.WindowTo = 45.5f;
            F4ETests.Result r2 = F4ETests.FlyRecorded(kv.Key, csv, 36f, 49f, kv.Value, false, make, steady);
            Result tr3 = Run("t3", new Model(), Quaternion.identity, t => Dir(3f * t, 0f), 15f, kv.Value, 3000f);
            Result tr8 = Run("t8", new Model(), Quaternion.identity, t => Dir(8f * t, 0f), 15f, kv.Value, 3000f);
            F4ETests.Result f5 = F4ETests.Fly("f5", 160f, 2000f, 0f, t => F4ETests.Dir(5f * t, 0f), 15f, kv.Value, false);
            Console.WriteLine(string.Format("{0,-24} dive: rollRev {1,3} rollRms {2,4:0} steadyBank {3,4:0} | track 3/s lag {4,4:0.00}  8/s {5,4:0.00}  F-4E 5/s {6,4:0.00}",
                kv.Key, r.RollReversals, r.RollRateRms, r2.MaxBankWin, tr3.LateOffMean, tr8.LateOffMean, f5.LateOff));
        }
    }

    /// <summary>Flies a model from the attitude it was given (the Fly helper starts wings level).</summary>
    private static F4ETests.Result FlyFrom(string name, CalibratedModel m, float alt0, Func<float, Vector3> aimAt, float duration, InstructorParams prm, F4ETests.FlyOptions opt)
    {
        Quaternion q0 = m.Q;
        m.V = (q0 * Vector3.forward) * m.Speed;
        m.Alt = alt0;
        Instructor ins = new Instructor();
        RollLearner l = new RollLearner();
        l.A = opt.PresetA; l.B = opt.PresetB; l.Valid = opt.Preset;
        F4ETests.Result r = new F4ETests.Result();
        r.Name = name;
        float prev = 0f, sumP2 = 0f, lastPitch = 0f; int n = 0;
        List<float> qs = new List<float>(), gs = new List<float>(), stabs = new List<float>(), jit = new List<float>(), rs = new List<float>();
        for (float t = 0f; t < duration; t += CalibratedModel.Dt)
        {
            Vector3 aim = aimAt(t);
            AircraftState s = new AircraftState();
            s.Rotation = m.Q;
            s.AngularVelocity = m.AngularVelocityWorld;
            s.Velocity = m.V;
            s.RadarAltitude = m.Alt;
            s.CornerSpeed = m.ApCornerSpeed;
            s.QRatio = m.QRatio;
            s.FlyByWire = true;
            s.FbwActive = true;
            s.RollRatePerStick = m.RollRatePerStick;
            m.TipsInto(ref s);
            s.GForce = m.G;
            if (l.Valid)
            {
                s.RollAuthority = l.A;
                s.RollDamping = l.B * Mathf.Sqrt(m.QRatio);
                s.RollRateEff = RollLearner.SteadyRatePerStick(l.A, l.B, m.QRatio, true, m.FbwRemap, m.RollTightnessValue, m.RollRatePerStick);
                s.FbwRemap = m.FbwRemap;
                s.FbwRollTightness = m.RollTightnessValue;
            }
            InstructorOutput o = ins.Step(s, aim, prm, CalibratedModel.Dt);
            if (name == traceName && ((int)(t * 60f)) % 4 == 0)
                Console.WriteLine(string.Format("  t {0,5:0.00} bank {1,7:0.0} off {2,5:0.0} rollErr {3,7:0.0} stick {4,5:0.00} pull {5,5:0.00} push {6}",
                    t, Bank(m.Q), o.OffAngle, o.RollError, o.Roll, -o.Pitch, o.PushMode ? "Y" : "N"));
            m.Step(o.Pitch, o.Roll, o.Yaw);
            if (Mathf.Abs(o.Roll) > 0.3f && prev != 0f && Mathf.Sign(o.Roll) != prev) r.RollReversals++;
            if (Mathf.Abs(o.Roll) > 0.3f) prev = Mathf.Sign(o.Roll);
            r.MaxBank = Mathf.Max(r.MaxBank, Mathf.Abs(Bank(m.Q)));
            if (t > duration * 2f / 3f) r.LateOff = Mathf.Max(r.LateOff, Vector3.Angle(m.Q * Vector3.forward, aim));
            sumP2 += m.P * m.P * Mathf.Rad2Deg * Mathf.Rad2Deg; n++;
            if (t > duration / 2f)
            {
                qs.Add(m.Qr * Mathf.Rad2Deg); gs.Add(m.G); rs.Add(m.R * Mathf.Rad2Deg); jit.Add(Mathf.Abs(o.Pitch - lastPitch));
                F16Model f16 = m as F16Model;
                if (f16 != null) stabs.Add(f16.LastStab);
            }
            lastPitch = o.Pitch;
        }
        r.RollRateRms = Mathf.Sqrt(sumP2 / Mathf.Max(1, n));
        r.PitchRateSd = Sd(qs); r.GSd = Sd(gs); r.StabSd = Sd(stabs);
        r.PitchJitter = jit.Count > 0 ? jit.Average() : 0f;
        r.YawRateRms = rs.Count > 0 ? Mathf.Sqrt(rs.Select(x => x * x).Average()) : 0f;
        return r;
    }

    private static float Sd(List<float> v)
    {
        if (v.Count < 2) return 0f;
        float m = v.Average();
        return Mathf.Sqrt(v.Select(x => (x - m) * (x - m)).Average());
    }

    /// <summary>
    /// F-16 at high speed (flight_20261128_124110.csv, 1.3.2): the 6 Hz pitch limit cycle in cruise above ~285 m/s
    /// and the roll/yaw rocking in the pull-up at 384 m/s.
    /// </summary>
    private static void F16HighSpeedSection(InstructorParams prm)
    {
        Console.WriteLine();
        Console.WriteLine("F-16 at high speed, tests\\data\\flight_20261128_124110.csv:");
        string csv = System.IO.Path.GetFullPath(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(typeof(InstructorSim).Assembly.Location), "..", "data", "flight_20261128_124110.csv"));
        if (!System.IO.File.Exists(csv))
        {
            Console.WriteLine("  (flight record not found, skipped)");
            return;
        }
        InstructorParams old = Clone(prm);
        old.Legacy132 = true;
        // The model has no such limit cycle (the game's fly-by-wire pitch loop is in it, the airframe detail
        // behind the cycle is not), so: how hard does each law's pitch stick follow the recorded 6 Hz wobble?
        F4ETests.Decisions po = F4ETests.Decide("1.3.2, cruise 11-13 s", csv, 11.1f, 13.1f, old, true, 32f, 32f, 4.41f, 0f, 0.45f, 4.9f, 170f);
        F4ETests.Decisions pn = F4ETests.Decide("1.3.3, cruise 11-13 s", csv, 11.1f, 13.1f, prm, true, 32f, 32f, 4.41f, 0f, 0.45f, 4.9f, 170f);
        Expect(pn.PitchJitter < 0.3f * po.PitchJitter,
            "fed the recorded 6 Hz pitch wobble at 290 m/s, the pitch stick moves far less (" + po.PitchJitter.ToString("0.0000") + " -> " + pn.PitchJitter.ToString("0.0000") + " per step): the mod no longer drives the tail at that frequency");
        // The records show the wobble from ~230 m/s (1.3 x corner speed) up, also while manoeuvring.
        string dive = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(csv), "flight_20261128_120046.csv");
        F4ETests.Decisions lo = F4ETests.Decide("1.3.2, 250-275 m/s", csv, 7.8f, 10.6f, old, true, 32f, 32f, 4.41f, 0f, 0.45f, 4.9f, 175f);
        F4ETests.Decisions ln = F4ETests.Decide("1.3.3, 250-275 m/s", csv, 7.8f, 10.6f, prm, true, 32f, 32f, 4.41f, 0f, 0.45f, 4.9f, 175f);
        if (System.IO.File.Exists(dive))
        {
            F4ETests.Decisions mo = F4ETests.Decide("1.3.2, 233-250 m/s", dive, 2f, 8.5f, old, true, 32f, 32f, 4.41f, 0f, 0.45f, 4.9f, 175f);
            F4ETests.Decisions mn = F4ETests.Decide("1.3.3, 233-250 m/s", dive, 2f, 8.5f, prm, true, 32f, 32f, 4.41f, 0f, 0.45f, 4.9f, 175f);
            Expect(ln.PitchJitter < 0.7f * lo.PitchJitter && mn.PitchJitter < 0.7f * mo.PitchJitter,
                "the same from 230 m/s up: 250-275 m/s " + lo.PitchJitter.ToString("0.0000") + " -> " + ln.PitchJitter.ToString("0.0000") +
                ", manoeuvring at 233-250 m/s " + mo.PitchJitter.ToString("0.0000") + " -> " + mn.PitchJitter.ToString("0.0000") + " per step");
        }
        F4ETests.FlyOptions learned = new F4ETests.FlyOptions();
        learned.Preset = true; learned.PresetA = F16Model.RollA; learned.PresetB = 0f;
        F16Model f1 = new F16Model(384f, false); f1.Q = Quaternion.Euler(-6f, 0f, -20f);
        F16Model f2 = new F16Model(384f, false); f2.Q = Quaternion.Euler(-6f, 0f, -20f);
        Func<float, Vector3> step5 = t => F4ETests.Dir(t < 1f ? 0f : 5f, t < 1f ? 6f : 10f);
        F4ETests.Result a = FlyFrom("1.3.2: 384 m/s, aim moved 5 deg", f1, 600f, step5, 6f, old, learned);
        F4ETests.Result b = FlyFrom("384 m/s, aim moved 5 deg", f2, 600f, step5, 6f, prm, learned);
        Console.WriteLine(string.Format("  {0,-34} roll reversals {1,2}  roll rate rms {2,4:0} deg/s  late off {3:0.0}", a.Name, a.RollReversals, a.RollRateRms, a.LateOff));
        Console.WriteLine(string.Format("  {0,-34} roll reversals {1,2}  roll rate rms {2,4:0} deg/s  late off {3:0.0}", b.Name, b.RollReversals, b.RollRateRms, b.LateOff));
        Expect(a.RollReversals >= 4 && b.RollReversals <= 2 && b.LateOff < 1f,
            "at 384 m/s (5 x corner dynamic pressure) the roll settles instead of rocking (" + a.RollReversals + " -> " + b.RollReversals + " reversals, roll rate rms " + a.RollRateRms.ToString("0") + " -> " + b.RollRateRms.ToString("0") + " deg/s)");
        // With the yaw coupling fitted from the same record (at 380 m/s the rudder and the roll surfaces yaw the
        // aircraft hard, sideslip rolls it): the recorded pull-up and dive, closed loop with the recorded aim.
        Func<float, bool, CalibratedModel> lat = (v, g) => { F16Model m = new F16Model(v, g); m.Lateral = true; return m; };
        foreach (float[] win in new[] { new[] { 43.5f, 49.1f }, new[] { 26.5f, 33f } })
        {
            F4ETests.Result ro = F4ETests.FlyRecorded("1.3.2, lateral model", csv, win[0], win[1], old, false, lat, learned);
            F4ETests.Result rn = F4ETests.FlyRecorded("lateral model", csv, win[0], win[1], prm, false, lat, learned);
            Expect(ro.RollReversals >= 10 && rn.RollReversals <= 2 && rn.RollRateRms < 0.6f * ro.RollRateRms,
                (win[0] > 40f ? "the recorded pull-up at 372-385 m/s" : "the recorded dive at 345-366 m/s") + " with the fitted yaw coupling: the nose no longer swings (" +
                ro.RollReversals + " -> " + rn.RollReversals + " roll reversals, roll rate rms " + ro.RollRateRms.ToString("0") + " -> " + rn.RollRateRms.ToString("0") +
                " deg/s, yaw rate rms " + ro.YawRateRms.ToString("0") + " -> " + rn.YawRateRms.ToString("0") + " deg/s)");
        }
    }

    /// <summary>
    /// F-16 attack run (flight_20261128_150542.csv, 1.3.3): the tail flapping while rolling and the nose bobbing twice
    /// after the aim was raised in two quick mouse flicks at 232 m/s. The model's pitch is the fit of that bob (the
    /// cruise fit is too well damped to show it); closed loop with the pilot's recorded aim.
    /// </summary>
    private static void F16AttackRunSection(InstructorParams prm)
    {
        Console.WriteLine();
        Console.WriteLine("F-16 attack run, tests\\data\\flight_20261128_150542.csv (1.3.3), pitch fitted to the bob at 232 m/s:");
        string csv = System.IO.Path.GetFullPath(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(typeof(InstructorSim).Assembly.Location), "..", "data", "flight_20261128_150542.csv"));
        if (!System.IO.File.Exists(csv))
        {
            Console.WriteLine("  (flight record not found, skipped)");
            return;
        }
        InstructorParams v133 = Clone(prm);
        v133.Legacy133 = true;
        F4ETests.FlyOptions learned = new F4ETests.FlyOptions();
        learned.Preset = true; learned.PresetA = 4.17f; learned.PresetB = 0.21f;   // what the mod had learned in that flight
        Func<float, bool, CalibratedModel> make = (v, g) => { F16Model m = new F16Model(v, g); m.Lateral = true; m.UseBobFit(); return m; };
        F4ETests.Result bo = F4ETests.FlyRecorded("1.3.3: aim raised in two flicks", csv, 45.4f, 49.7f, v133, false, make, learned);
        F4ETests.Result bn = F4ETests.FlyRecorded("aim raised in two flicks", csv, 45.4f, 49.7f, prm, false, make, learned);
        F4ETests.Result ro = F4ETests.FlyRecorded("1.3.3: rolling in the video", csv, 35.9f, 43.4f, v133, false, make, learned);
        F4ETests.Result rn = F4ETests.FlyRecorded("rolling in the video", csv, 35.9f, 43.4f, prm, false, make, learned);
        foreach (F4ETests.Result r in new[] { bo, bn, ro, rn })
            Console.WriteLine(string.Format(System.Globalization.CultureInfo.InvariantCulture, "  {0,-34} pitch rate max {1,5:0} deg/s, {2,2} reversals | stabilator {3:0.0000} roll stick {4:0.000} per step | roll reversals {5,2}",
                r.Name, r.MaxPitchRate, r.PitchReversals, r.StabJitter, r.RollStickJitter, r.RollReversals));
        Expect(bo.MaxPitchRate > 35f && bn.MaxPitchRate < 0.5f * bo.MaxPitchRate && bn.PitchReversals <= 2 && bn.StabJitter < 0.5f * bo.StabJitter,
            "aim raised in two quick flicks at 232 m/s: the nose no longer bobs (pitch rate max " + bo.MaxPitchRate.ToString("0") + " -> " + bn.MaxPitchRate.ToString("0") +
            " deg/s, " + bo.PitchReversals + " -> " + bn.PitchReversals + " reversals, stabilator motion " + bo.StabJitter.ToString("0.0000") + " -> " + bn.StabJitter.ToString("0.0000") + " per step)");
        Expect(rn.StabJitter < 0.6f * ro.StabJitter && rn.RollStickJitter < 0.7f * ro.RollStickJitter,
            "rolling in the video: the tail moves far less (stabilator " + ro.StabJitter.ToString("0.0000") + " -> " + rn.StabJitter.ToString("0.0000") +
            ", roll stick " + ro.RollStickJitter.ToString("0.000") + " -> " + rn.RollStickJitter.ToString("0.000") + " per step, pitch rate max " +
            ro.MaxPitchRate.ToString("0") + " -> " + rn.MaxPitchRate.ToString("0") + " deg/s)");
    }

    /// <summary>F-16 at high speed (flight_20261128_124110.csv, 1.3.2): cruise pitch limit cycle and the pull-up rocking.</summary>
    private static void F16HighSpeedExperiments()
    {
        string csv = System.IO.Path.GetFullPath(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(typeof(InstructorSim).Assembly.Location), "..", "data", "flight_20261128_124110.csv"));
        F4ETests.FlyOptions learned = new F4ETests.FlyOptions();
        learned.Preset = true; learned.PresetA = F16Model.RollA; learned.PresetB = 0f;
        InstructorParams now = new InstructorParams();
        InstructorParams old = Clone(now); old.Legacy132 = true;
        var vs = new List<KeyValuePair<string, InstructorParams>>();
        vs.Add(new KeyValuePair<string, InstructorParams>("1.3.2", old));
        vs.Add(new KeyValuePair<string, InstructorParams>("now", now));
        InstructorParams noSm = Clone(now); noSm.PitchSmoothing = 0f; vs.Add(new KeyValuePair<string, InstructorParams>("now, no pitch smoothing", noSm));
        InstructorParams noLead = Clone(now); noLead.PitchLeadFbw = 0f; vs.Add(new KeyValuePair<string, InstructorParams>("now, full pitch lead", noLead));
        InstructorParams tau3 = Clone(now); tau3.RollRateTau = 0.3f; vs.Add(new KeyValuePair<string, InstructorParams>("now, roll tau 0.3", tau3));
        foreach (float ma in new[] { 0f, 4f, 8f })
            foreach (var kv in vs)
            {
                F16Model m = new F16Model(290f, false); m.Ma = ma; m.Q = Quaternion.Euler(-18f, 0f, 0f);
                F4ETests.Result c = FlyFrom("cruise", m, 2500f, t => F4ETests.Dir(2f, 17.4f), 8f, kv.Value, learned);
                Console.WriteLine(string.Format("Ma {0,2:0} {1,-26} cruise 290 m/s: pitch-rate sd {2,5:0.00} deg/s  g sd {3,5:0.00}  stick jitter {4,6:0.0000}  tail sd {5,6:0.0000}",
                    ma, kv.Key, c.PitchRateSd, c.GSd, c.PitchJitter, c.StabSd));
            }
        Func<float, bool, CalibratedModel> make = (v, g) => new F16Model(v, g);
        foreach (var kv in vs)
        {
            F4ETests.Result r = F4ETests.FlyRecorded(kv.Key, csv, 43.5f, 49.1f, kv.Value, false, make, learned);
            F16Model fast = new F16Model(384f, false); fast.Q = Quaternion.Euler(-6f, 0f, -20f);
            F4ETests.Result s = FlyFrom("fast", fast, 600f, t => F4ETests.Dir(t < 1f ? 0f : 5f, t < 1f ? 6f : 10f), 6f, kv.Value, learned);
            Console.WriteLine(string.Format("{0,-26} recorded pull-up 384 m/s: roll rev {1,3} roll rms {2,5:0} | scripted 384 m/s 5 deg step: roll rev {3,3} roll rms {4,5:0} late off {5,5:0.0} yaw rms {6,5:0.0}",
                kv.Key, r.RollReversals, r.RollRateRms, s.RollReversals, s.RollRateRms, s.LateOff, s.YawRateRms));
        }
    }

    /// <summary>Helicopter instructor on a rate-command fly-by-wire model like the game's.</summary>
    private static void HeloSection()
    {
        Console.WriteLine();
        Console.WriteLine("Helicopter instructor (HeloFlyByWire-like rate-command model, collective holding altitude):");
        HeloParams hp = new HeloParams();
        InstructorOutput a = HeloTests.FirstStep(Quaternion.identity, Vector3.zero, Dir(90f, 0f), hp, false);
        Expect(a.Yaw > 0.3f && Mathf.Abs(a.Roll) < 0.1f, "hover, aim 90 right -> pedal right, no bank (yaw " + a.Yaw.ToString("0.00") + ", roll " + a.Roll.ToString("0.00") + ")");
        a = HeloTests.FirstStep(Quaternion.identity, Vector3.zero, Dir(0f, -20f), hp, false);
        Expect(a.Pitch > 0.2f, "aim 20 down -> nose down (pitch > 0), got " + a.Pitch.ToString("0.00"));
        a = HeloTests.FirstStep(Quaternion.identity, Vector3.zero, Dir(0f, 10f), hp, false);
        Expect(a.Pitch < -0.1f, "aim 10 up -> nose up (pitch < 0), got " + a.Pitch.ToString("0.00"));
        a = HeloTests.FirstStep(Quaternion.identity, new Vector3(0f, 0f, 50f), Dir(60f, 0f), hp, false);
        Expect(a.Roll > 0.2f && a.Yaw > 0f, "50 m/s, aim 60 right -> banks right into the turn (roll " + a.Roll.ToString("0.00") + ")");
        a = HeloTests.FirstStep(Quaternion.identity, Vector3.zero, Dir(90f, -20f), hp, true);
        Expect(a.Pitch == 0f && a.Roll == 0f && a.Yaw == 0f, "on the ground: cyclic and pedals left centred");

        string trace = traceName;
        List<HeloTests.Result> hr = new List<HeloTests.Result>();
        hr.Add(HeloTests.Fly("helo hover, turn 90 right", 0f, 0f, Dir(90f, 0f), 10f, hp, trace));
        hr.Add(HeloTests.Fly("helo hover, turn 180", 0f, 0f, Dir(179f, 0f), 12f, hp, trace));
        hr.Add(HeloTests.Fly("helo hover, aim 15 down", 0f, 0f, Dir(0f, -15f), 12f, hp, trace));
        hr.Add(HeloTests.Fly("helo hover, aim 60 down", 0f, 0f, Dir(0f, -60f), 8f, hp, trace));
        hr.Add(HeloTests.Fly("helo 50 m/s, turn 120 left", 50f, -8f, Dir(-120f, -8f), 25f, hp, trace));
        hr.Add(HeloTests.Fly("helo 50 m/s, aim 10 up (slow down)", 50f, -8f, Dir(0f, 10f), 10f, hp, trace));
        // Forward flight with the aim straight ahead, as in flight_20261128_100803.csv (the SAH-46 swayed +-38 deg
        // at 50-77 m/s): the 1.3.0 law banked on the nose heading error; now the bank steers the flight path.
        HeloParams hp130 = new HeloParams();
        hp130.Legacy130 = true;
        hp130.AttitudeLead = 0f;
        hr.Add(HeloTests.Fly("1.3.0: helo 60 m/s, aim 3 right", 60f, -18f, Dir(3f, -18f), 30f, hp130, trace));
        hr.Add(HeloTests.Fly("helo 60 m/s, aim 3 right", 60f, -18f, Dir(3f, -18f), 30f, hp, trace));
        hr.Add(HeloTests.Fly("1.3.0: helo 70 m/s, aim ahead 20 down", 70f, -20f, Dir(1f, -20f), 30f, hp130, trace));
        hr.Add(HeloTests.Fly("helo 70 m/s, aim ahead 20 down", 70f, -20f, Dir(1f, -20f), 30f, hp, trace));
        hr.Add(HeloTests.Fly("helo 70 m/s, turn 60 right", 70f, -20f, Dir(60f, -20f), 30f, hp, trace));
        Console.WriteLine(string.Format("{0,-38} {1,6} {2,8} {3,8} {4,8} {5,8} {6,8} {7,8} {8,8} {9,5} {10,5}", "case", "t<3deg", "hdgErr", "oversh", "maxBank", "bankLate", "minPitch", "finPitch", "speed", "bRev", "yRev"));
        foreach (HeloTests.Result r in hr)
            Console.WriteLine(string.Format("{0,-38} {1,6} {2,8:0.0} {3,8:0.0} {4,8:0.0} {5,8:0.0} {6,8:0.0} {7,8:0.0} {8,8:0.0} {9,5} {10,5}",
                r.Name, r.T3 < 0f ? "never" : r.T3.ToString("0.0"), r.FinalHeadingErr, r.Overshoot, r.MaxBank, r.MaxBankLate, r.MinPitch, r.FinalPitch, r.FinalSpeed, r.BankReversals, r.YawReversals));
        Dictionary<string, HeloTests.Result> by = new Dictionary<string, HeloTests.Result>();
        foreach (HeloTests.Result r in hr) by[r.Name] = r;
        HeloTests.Result t90 = by["helo hover, turn 90 right"];
        Expect(t90.FinalHeadingErr < 2f && t90.Overshoot < 8f && t90.MaxBank < 10f && t90.YawReversals <= 2,
            "hover: turns 90 deg on the pedals, no overshoot or wobble (" + t90.FinalHeadingErr.ToString("0.0") + " deg left, overshoot " + t90.Overshoot.ToString("0.0") + ", bank " + t90.MaxBank.ToString("0") + ")");
        Expect(by["helo hover, turn 180"].FinalHeadingErr < 3f, "hover: turns round to an aim behind");
        HeloTests.Result d15 = by["helo hover, aim 15 down"];
        Expect(Mathf.Abs(d15.FinalPitch + 15f) < 3f && d15.FinalSpeed > 15f, "aim 15 down: nose down 15 deg and the helicopter flies forward (pitch " + d15.FinalPitch.ToString("0.0") + ", " + d15.FinalSpeed.ToString("0") + " m/s)");
        HeloTests.Result d60 = by["helo hover, aim 60 down"];
        Expect(d60.MinPitch > -33f && d60.MinPitch < -27f, "aim 60 down: the nose stops at the 30 deg limit (" + d60.MinPitch.ToString("0.0") + " deg)");
        HeloTests.Result c120 = by["helo 50 m/s, turn 120 left"];
        Expect(c120.FinalHeadingErr < 3f && c120.MaxBank > 15f && c120.MaxBank < 40f && c120.BankReversals <= 2,
            "at 50 m/s: a banked turn, bank within the limit, settles (" + c120.FinalHeadingErr.ToString("0.0") + " deg left, max bank " + c120.MaxBank.ToString("0") + ", " + c120.BankReversals + " reversals)");
        HeloTests.Result up = by["helo 50 m/s, aim 10 up (slow down)"];
        Expect(Mathf.Abs(up.FinalPitch - 10f) < 3f && up.FinalSpeed < 40f, "aim 10 up at 50 m/s: nose up 10 deg, slowing down (" + up.FinalPitch.ToString("0.0") + " deg, " + up.FinalSpeed.ToString("0") + " m/s)");
        foreach (string speed in new[] { "60 m/s, aim 3 right", "70 m/s, aim ahead 20 down" })
        {
            HeloTests.Result o130 = by["1.3.0: helo " + speed], n130 = by["helo " + speed];
            Expect(o130.MaxBankLate > 10f, "model check: with the 1.3.0 law the helicopter sways at " + speed + " as the SAH-46 did (bank still +-" + o130.MaxBankLate.ToString("0") + " deg after 15 s, " + o130.BankReversals + " reversals)");
            Expect(n130.MaxBankLate < 3f && n130.FinalHeadingErr < 2f && n130.BankReversals <= 3,
                "forward flight " + speed + ": no sway, nose on the aim (bank +-" + n130.MaxBankLate.ToString("0.0") + " deg after 15 s, heading error " + n130.FinalHeadingErr.ToString("0.0") + ", " + n130.BankReversals + " reversals)");
        }
        HeloTests.Result t60 = by["helo 70 m/s, turn 60 right"];
        Expect(t60.FinalHeadingErr < 3f && t60.MaxBankLate < 5f && t60.MaxBank > 15f, "a 60 deg turn at 70 m/s is banked and settles (max bank " + t60.MaxBank.ToString("0") + ", " + t60.FinalHeadingErr.ToString("0.0") + " deg left)");
    }

    /// <summary>Calibrated F-4E model: validation against the flight record, then the current instructor.</summary>
    private static void F4ESection(InstructorParams prm)
    {
        Console.WriteLine();
        Console.WriteLine("F-4E model calibrated from tests\\data\\flight_20261127_175829.csv:");
        string csv = System.IO.Path.GetFullPath(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(typeof(InstructorSim).Assembly.Location), "..", "data", "flight_20261127_175829.csv"));
        if (System.IO.File.Exists(csv))
        {
            string report;
            bool ok = F4ETests.Replay(csv, 30f, 46f, out report);
            Expect(ok, "model reproduces the recorded wing rock from the recorded stick: " + report);
        }
        else Console.WriteLine("  (flight record not found, replay skipped)");

        InstructorParams old = F4ETests.Legacy110();
        List<F4ETests.Result> fl = new List<F4ETests.Result>();
        bool haveCsv = System.IO.File.Exists(csv);
        if (haveCsv)
        {
            // the pilot's recorded aim, old and new instructor, closed loop on the model
            fl.Add(F4ETests.FlyRecorded("1.1.0: recorded climb-out 30-46 s", csv, 30.6f, 46f, old, false));
            fl.Add(F4ETests.FlyRecorded("recorded climb-out 30-46 s", csv, 30.6f, 46f, prm, false));
            fl.Add(F4ETests.FlyRecorded("1.1.0: recorded taxi 2-12 s", csv, 2f, 12f, old, true));
            fl.Add(F4ETests.FlyRecorded("recorded taxi 2-12 s", csv, 2f, 12f, prm, true));
        }
        fl.Add(F4ETests.Fly("lift-off, aim 5 right 8 up", 115f, 3f, 8f, t => F4ETests.Dir(5f, 12f), 12f, prm, false));
        fl.Add(F4ETests.Fly("taxi, aim dragged 8 deg/s", 10f, 0f, 0f, F4ETests.DraggedAim(8f, 3f, 0f), 8f, prm, true));
        fl.Add(F4ETests.Fly("115 m/s right 90", 115f, 2000f, 0f, t => F4ETests.Dir(90f, 0f), 20f, prm, false));
        fl.Add(F4ETests.Fly("115 m/s left 135", 115f, 2000f, 0f, t => F4ETests.Dir(-135f, 0f), 25f, prm, false));
        fl.Add(F4ETests.Fly("115 m/s fine 3 right", 115f, 2000f, 0f, t => F4ETests.Dir(3f, 0f), 10f, prm, false));
        fl.Add(F4ETests.Fly("160 m/s track 5 deg/s", 160f, 2000f, 0f, t => F4ETests.Dir(5f * t, 0f), 15f, prm, false));
        fl.Add(F4ETests.Fly("250 m/s right 90", 250f, 2000f, 0f, t => F4ETests.Dir(90f, 0f), 15f, prm, false));
        fl.Add(F4ETests.Fly("250 m/s fine 3 right", 250f, 2000f, 0f, t => F4ETests.Dir(3f, 0f), 8f, prm, false));
        fl.Add(F4ETests.Fly("taxi 10 m/s, aim 8 right", 10f, 0f, 0f, t => F4ETests.Dir(8f, 0f), 10f, prm, true));
        fl.Add(F4ETests.Fly("take-off roll 60 m/s, aim 2 left", 60f, 0f, 0f, t => F4ETests.Dir(-2f, 0f), 6f, prm, true));
        // the roll learner running in flight, as in the game: the F-4E must fly as before
        F4ETests.FlyOptions learn = new F4ETests.FlyOptions();
        learn.Learn = true;
        fl.Add(F4ETests.Fly("learning: 115 m/s L135 R90 L45", new F4EModel(115f, false), 2000f, 0f,
            t => F4ETests.Dir(t < 10f ? -135f : (t < 20f ? -45f : -90f), 0f), 30f, prm, false, learn));
        fl.Add(F4ETests.Fly("learning: 250 m/s R90 L90 R30", new F4EModel(250f, false), 2000f, 0f,
            t => F4ETests.Dir(t < 8f ? 90f : (t < 16f ? 0f : 30f), 0f), 24f, prm, false, learn));
        // blackout protection: a g limit handed in (as from the game's blood pressure model)
        F4ETests.FlyOptions glim = new F4ETests.FlyOptions();
        glim.GLimit = 5.5f;
        fl.Add(F4ETests.Fly("250 m/s right 135, no g limit", new F4EModel(250f, false), 3000f, 0f, t => F4ETests.Dir(135f, 0f), 15f, prm, false, F4ETests.Default));
        fl.Add(F4ETests.Fly("250 m/s right 135, g limit 5.5", new F4EModel(250f, false), 3000f, 0f, t => F4ETests.Dir(135f, 0f), 15f, prm, false, glim));
        Console.WriteLine(string.Format("{0,-34} {1,6} {2,8} {3,8} {4,8} {5,8} {6,5} {7,5} {8,8} {9,6} {10,6} {11,9}",
            "case", "t<3deg", "finalOff", "lateOff", "maxBank", "bank<30m", "rRev", "yRev", "hdgRms", "maxG", "gLate", "learn A/B"));
        foreach (F4ETests.Result r in fl)
            Console.WriteLine(string.Format("{0,-34} {1,6} {2,8:0.0} {3,8:0.0} {4,8:0.0} {5,8:0.0} {6,5} {7,5} {8,8:0.00} {9,6:0.0} {10,6:0.0} {11,9}",
                r.Name, r.T3 < 0f ? "never" : r.T3.ToString("0.0"), r.FinalOff, r.LateOff, r.MaxBank, r.MaxBankLow, r.RollReversals, r.YawReversals, r.HeadingErrRms,
                r.MaxG, r.MaxGLate, r.LearnedA > 0f ? r.LearnedA.ToString("0.0") + "/" + r.LearnedB.ToString("0.0") : "-"));

        Dictionary<string, F4ETests.Result> by = new Dictionary<string, F4ETests.Result>();
        foreach (F4ETests.Result r in fl) by[r.Name] = r;
        if (haveCsv)
        {
            F4ETests.Result oldClimb = by["1.1.0: recorded climb-out 30-46 s"], newClimb = by["recorded climb-out 30-46 s"];
            F4ETests.Result oldRecTaxi = by["1.1.0: recorded taxi 2-12 s"], newRecTaxi = by["recorded taxi 2-12 s"];
            Expect(oldClimb.RollReversals >= 4,
                "with the recorded aim, the 1.1.0 law rocks the wings in the model as in the game (" + oldClimb.RollReversals + " roll reversals, max roll rate " + oldClimb.MaxRollRate.ToString("0") + " deg/s)");
            // The recorded aim includes the pilot's reactions to the old wing rock, so some rolling is legitimate.
            Expect(newClimb.RollReversals <= oldClimb.RollReversals / 3 && newClimb.RollRateRms < 0.7f * oldClimb.RollRateRms && newClimb.MaxBank < 120f,
                "with the same recorded aim, the new law does not (" + newClimb.RollReversals + " vs " + oldClimb.RollReversals + " reversals, roll rate rms " +
                newClimb.RollRateRms.ToString("0") + " vs " + oldClimb.RollRateRms.ToString("0") + " deg/s, max bank " + newClimb.MaxBank.ToString("0") + ")");
            Expect(oldRecTaxi.YawReversals >= 2 * Math.Max(1, newRecTaxi.YawReversals),
                "recorded taxi: nose sawing at least halved (" + oldRecTaxi.YawReversals + " -> " + newRecTaxi.YawReversals + " yaw-rate reversals)");
        }
        F4ETests.Result newTaxi = by["taxi, aim dragged 8 deg/s"];
        Expect(newTaxi.YawReversals <= 2, "taxi with a dragged aim: no sawing (" + newTaxi.YawReversals + " yaw-rate reversals)");
        F4ETests.Result lo = by["lift-off, aim 5 right 8 up"];
        Expect(lo.TipIntrusion <= -1f && lo.RollReversals <= 2, "lift-off: no wing rock, lower wing tip at least 1 m off the ground (tip " +
            (-lo.TipIntrusion).ToString("0.0") + " m up, bank below 30 m " + lo.MaxBankLow.ToString("0") + " deg, " + lo.RollReversals + " reversals)");
        Expect(lo.FinalOff < 3f, "lift-off: reaches the aim (" + lo.FinalOff.ToString("0.0") + " deg)");
        foreach (string n in new[] { "learning: 115 m/s L135 R90 L45", "learning: 250 m/s R90 L90 R30" })
            Expect(by[n].FinalOff < 3f && by[n].RollReversals <= 6 && by[n].LearnedA > 2f && by[n].LearnedB < 1f,
                n + ": the roll learner finds an undamped airframe and the turns stay clean (A " + by[n].LearnedA.ToString("0.0") + ", B " + by[n].LearnedB.ToString("0.00") + ", " + by[n].RollReversals + " reversals)");
        Expect(by["250 m/s right 135, no g limit"].MaxGLate > 6.5f && by["250 m/s right 135, g limit 5.5"].MaxGLate < 6.3f && by["250 m/s right 135, g limit 5.5"].FinalOff < 3f,
            "blackout protection holds the g limit and still completes the turn (" + by["250 m/s right 135, no g limit"].MaxGLate.ToString("0.0") + " g -> " +
            by["250 m/s right 135, g limit 5.5"].MaxGLate.ToString("0.0") + " g after the first 1.5 s)");
        foreach (string n in new[] { "115 m/s right 90", "115 m/s left 135", "250 m/s right 90" })
            Expect(by[n].FinalOff < 3f && by[n].RollReversals <= 2, n + ": converges without wing rock (" + by[n].FinalOff.ToString("0.0") + " deg, " + by[n].RollReversals + " reversals)");
        foreach (string n in new[] { "115 m/s fine 3 right", "250 m/s fine 3 right" })
            Expect(by[n].LateOff < 1.5f && by[n].RollReversals <= 2, n + ": settles (" + by[n].LateOff.ToString("0.00") + " deg late, " + by[n].RollReversals + " reversals)");
        Expect(by["160 m/s track 5 deg/s"].LateOff < 8f, "tracks a 5 deg/s aim at 160 m/s (lag " + by["160 m/s track 5 deg/s"].LateOff.ToString("0.0") + " deg)");
        F4ETests.Result taxi = by["taxi 10 m/s, aim 8 right"];
        Expect(taxi.YawReversals <= 2 && taxi.HeadingErrRms < 2f,
            "taxi: heading settles without sawing (" + taxi.YawReversals + " yaw-rate reversals, heading error rms " + taxi.HeadingErrRms.ToString("0.00") + " deg after 2 s)");
        Expect(by["take-off roll 60 m/s, aim 2 left"].YawReversals <= 2, "take-off roll: no nose sawing (" + by["take-off roll 60 m/s, aim 2 left"].YawReversals + " reversals)");
    }

    private static AgileModel Fs20(float speed, float alt)
    {
        AgileModel m = new AgileModel(speed, false);
        m.Rho = AgileModel.Density(alt);
        return m;
    }

    /// <summary>
    /// A KR-67-like fast roller (9.4 g at 237 m/s near the ground, 280 deg/s of roll per unit stick). With fcs its roll
    /// and yaw go straight to the surfaces and the pitch follows the stick with half a second of lag - as recorded on
    /// a KR-67 whose controls another mod's flight-control system owns (flight_20261201_181112.csv).
    /// </summary>
    private static AgileModel Kr67(float speed, float alt, bool fcs)
    {
        AgileModel m = new AgileModel(speed, false);
        m.FbwCorner = 160f; m.MaxRollAngVel = 10f; m.RollTightness = 0.2f; m.PFactor = 6f; m.DFactor = 1.5f; m.IFactor = 0f;
        m.AlphaLimiter = 27f; m.AlphaStrength = 0.05f; m.RollA = 12.9f; m.RollB = 4f;
        m.LiftSlope = 0.036f; m.LiftZero = 0.8f; m.LiftKnee = 20f; m.LiftTop = 27f; m.SetTips(7.11f, -0.03f, -2.46f, 2.3f);
        if (fcs) { m.DirectRollYaw = true; m.PitchStickLag = 0.5f; }
        m.Rho = AgileModel.Density(alt);
        return m;
    }

    /// <summary>
    /// Agile fly-by-wire fighters at altitude (FS-20, KR-67, FS-12, ...: the records of 2026-12-01, 1.3.4): hard turns
    /// rocking and departing, the tail flapping at the angle-of-attack limit, a pull-down ending upside down and
    /// rocking, and the keyboard pull that sent the aircraft barrel-rolling. Closed loop on the model fitted to the
    /// FS-20 records (AgileModel.cs), the pilot's recorded aim and keyboard first, then scripted cases.
    /// </summary>
    private static void AgileSection(InstructorParams prm)
    {
        Console.WriteLine();
        Console.WriteLine("Agile fighters at altitude, model fitted to the FS-20 records of 2026-12-01 (1.3.4 against the current law):");
        string dir = System.IO.Path.GetFullPath(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(typeof(InstructorSim).Assembly.Location), "..", "data"));
        InstructorParams now = Clone(prm), old = Clone(prm);
        now.AoALimit = 25f;                 // the FS-20's own alpha limit, as the mod reads it from the fly-by-wire
        old.AoALimit = 25f;
        old.Legacy134 = true;
        System.Globalization.CultureInfo ci = System.Globalization.CultureInfo.InvariantCulture;
        string head = string.Format("  {0,-46} {1,6} {2,5} {3,6} {4,5} {5,5} {6,6} {7,6} {8,6} {9,6} {10,7}",
            "case", "settle", "rRev", "rTrav", "pRev", "qMax", "aoaMx", "aoaMn", "slipMx", "finOff", "altLoss");
        Func<F4ETests.Result, float, string> row = (r, alt0) => string.Format(ci, "  {0,-46} {1,6:0.0} {2,5} {3,6:0} {4,5} {5,5:0} {6,6:0.0} {7,6:0.0} {8,6:0.0} {9,6:0.0} {10,7:0}",
            r.Name, r.SettleTime, r.RollRateReversals, r.RollTravel, r.PitchStickReversals, r.MaxPitchRate, r.MaxAoA, r.MinAoA, r.MaxSlip, r.FinalOff, alt0 - r.MinAlt);

        // 1. The recorded aim (and the recorded keyboard), flown again by both laws.
        string c3 = System.IO.Path.Combine(dir, "flight_20261201_182321.csv"), c4 = System.IO.Path.Combine(dir, "flight_20261201_182443.csv"), c5 = System.IO.Path.Combine(dir, "flight_20261201_183643.csv");
        if (System.IO.File.Exists(c3) && System.IO.File.Exists(c4) && System.IO.File.Exists(c5))
        {
            Func<float, bool, CalibratedModel> make = (v, g) => new AgileModel(v, g);
            Func<bool, F4ETests.FlyOptions> opt = stick =>
            {
                F4ETests.FlyOptions o = new F4ETests.FlyOptions();
                o.Preset = true; o.PresetA = 7.2f; o.PresetB = 0.4f;    // what the mod had learned in those flights
                o.RecordedStick = stick;
                o.WindowFrom = 0f; o.WindowTo = 999f;
                return o;
            };
            object[][] cases = {
                new object[] { "pull-down into a dive (182321)", c3, 0.5f, 13f, false },
                new object[] { "hard turn and roll-out (182443)", c4, 7.5f, 20.4f, false },
                new object[] { "slicing turn at the alpha limit (183643)", c5, 29.5f, 47.5f, false },
                new object[] { "turn, keyboard pull, release (182443)", c4, 33f, 49.9f, true },
                new object[] { "keyboard pull held through the aim (183643)", c5, 18.5f, 29.8f, true },
            };
            F4ETests.Result[] ro = new F4ETests.Result[cases.Length], rn = new F4ETests.Result[cases.Length];
            Console.WriteLine(head);
            for (int i = 0; i < cases.Length; i++)
            {
                object[] x = cases[i];
                ro[i] = F4ETests.FlyRecorded("1.3.4: " + (string)x[0], (string)x[1], (float)x[2], (float)x[3], old, false, make, opt((bool)x[4]));
                rn[i] = F4ETests.FlyRecorded((string)x[0], (string)x[1], (float)x[2], (float)x[3], now, false, make, opt((bool)x[4]));
                ro[i].MinAlt = -ro[i].AltLoss; rn[i].MinAlt = -rn[i].AltLoss;
                Console.WriteLine(row(ro[i], 0f));
                Console.WriteLine(row(rn[i], 0f));
            }
            Expect(ro[2].PitchStickReversals >= 8 && ro[2].MaxPitchRate > 60f && ro[2].MaxAoA > 35f && ro[2].MinAoA < -10f,
                "model check: with the 1.3.4 law the model porpoises at the alpha limit as the FS-20 did (" + ro[2].PitchStickReversals + " pitch-stick reversals, pitch rate up to " +
                ro[2].MaxPitchRate.ToString("0") + " deg/s, angle of attack " + ro[2].MinAoA.ToString("0") + " to " + ro[2].MaxAoA.ToString("0") + " deg; recorded: +-83 deg/s, -22 to +36 deg)");
            Expect(rn[2].PitchStickReversals <= 1 && rn[2].MaxPitchRate < 35f && rn[2].MaxAoA < 26f && rn[2].MinAoA > -3f && rn[2].AltLoss < ro[2].AltLoss - 300f,
                "slicing turn at the alpha limit: the limit is held, no porpoising (" + ro[2].PitchStickReversals + " -> " + rn[2].PitchStickReversals + " pitch-stick reversals, pitch rate max " +
                ro[2].MaxPitchRate.ToString("0") + " -> " + rn[2].MaxPitchRate.ToString("0") + " deg/s, angle of attack at most " + rn[2].MaxAoA.ToString("0.0") + " deg, height lost " +
                ro[2].AltLoss.ToString("0") + " -> " + rn[2].AltLoss.ToString("0") + " m)");
            Expect(ro[0].RollRateReversals >= 3 && ro[0].SettleTime > 8f && rn[0].RollRateReversals <= 1 && rn[0].SettleTime < 6.5f && rn[0].RollTravel < 0.6f * ro[0].RollTravel,
                "pull-down into a dive: one roll in, one roll out, no rocking upside down (on the aim after " + ro[0].SettleTime.ToString("0.0") + " -> " + rn[0].SettleTime.ToString("0.0") +
                " s, roll-rate reversals " + ro[0].RollRateReversals + " -> " + rn[0].RollRateReversals + ", " + ro[0].RollTravel.ToString("0") + " -> " + rn[0].RollTravel.ToString("0") + " deg rolled in all)");
            Expect(ro[1].RollRateReversals >= 4 && rn[1].RollRateReversals <= 1,
                "hard turn and roll-out: the wings no longer rock at the end of the turn (roll-rate reversals " + ro[1].RollRateReversals + " -> " + rn[1].RollRateReversals + ")");
            Expect(ro[3].MaxSlip > 25f && rn[3].MaxSlip < 10f && rn[3].MaxPitchRate < 40f && rn[3].RollRateReversals <= 1,
                "keyboard pull to 39 deg of angle of attack, then released: no departure (sideslip up to " + ro[3].MaxSlip.ToString("0") + " -> " + rn[3].MaxSlip.ToString("0") +
                " deg, pitch rate max " + ro[3].MaxPitchRate.ToString("0") + " -> " + rn[3].MaxPitchRate.ToString("0") + " deg/s)");
            Expect(rn[4].RollTravel < 0.6f * ro[4].RollTravel && rn[4].MaxSlip < 10f,
                "keyboard pull held through the aim: the bank is kept (" + ro[4].RollTravel.ToString("0") + " -> " + rn[4].RollTravel.ToString("0") + " deg rolled in all, sideslip up to " +
                ro[4].MaxSlip.ToString("0") + " -> " + rn[4].MaxSlip.ToString("0") + " deg)");
        }
        else Console.WriteLine("  (FS-20 flight records not found, recorded cases skipped)");

        // 2. Scripted: the aim jumps at 0.5 s. FS-20 fit in thin air and at low level, the KR-67-like fast roller.
        Func<float, float, Func<float, Vector3>> step = (az, el) => (t => F4ETests.Dir(t < 0.5f ? 0f : az, t < 0.5f ? 0f : el));
        Func<AgileModel, F4ETests.FlyOptions> learned = m =>
        {
            F4ETests.FlyOptions o = new F4ETests.FlyOptions();
            o.Preset = true; o.PresetA = m.RollA; o.PresetB = m.RollB;
            return o;
        };
        const float Alt0 = 14000f;   // the height handed to the ground guard: out of its way
        Func<string, Func<AgileModel>, Func<float, Vector3>, float, InstructorParams, F4ETests.Result> fly = (name, mk, aim, limit, p) =>
        {
            AgileModel m = mk();
            InstructorParams q = Clone(p);
            q.AoALimit = limit;
            return F4ETests.Fly(name, m, Alt0, 0f, aim, 14f, q, false, learned(m));
        };
        Console.WriteLine(head);
        // pull-down: aim 45 deg below the nose
        object[][] dives = {
            new object[] { "FS-20 250 m/s, 9 km: aim 45 down", (Func<AgileModel>)(() => Fs20(250f, 9300f)), 25f },
            new object[] { "FS-20 440 m/s, 15 km: aim 45 down", (Func<AgileModel>)(() => Fs20(440f, 15000f)), 25f },
            new object[] { "fast roller 240 m/s, 1 km: aim 45 down", (Func<AgileModel>)(() => Kr67(240f, 1000f, false)), 27f },
            new object[] { "fast roller, own flight controls: aim 45 down", (Func<AgileModel>)(() => Kr67(240f, 1000f, true)), 27f },
        };
        bool divesOk = true; string diveText = "";
        foreach (object[] x in dives)
        {
            F4ETests.Result a = fly("1.3.4: " + (string)x[0], (Func<AgileModel>)x[1], step(0f, -45f), (float)x[2], old);
            F4ETests.Result b = fly((string)x[0], (Func<AgileModel>)x[1], step(0f, -45f), (float)x[2], now);
            Console.WriteLine(row(a, Alt0)); Console.WriteLine(row(b, Alt0));
            divesOk &= b.RollRateReversals <= 1 && b.RollTravel < 400f && b.SettleTime <= a.SettleTime + 0.2f && b.FinalOff < 1.5f && b.MaxSlip < 8f;
            diveText += (diveText.Length > 0 ? "; " : "") + a.SettleTime.ToString("0.0") + " -> " + b.SettleTime.ToString("0.0") + " s, " + a.RollTravel.ToString("0") + " -> " + b.RollTravel.ToString("0") + " deg";
        }
        Expect(divesOk, "aim pulled 45 deg below the nose: half roll, pull, half roll back - at most one roll-rate reversal, under 400 deg rolled, no slower than 1.3.4 (on the aim / rolled in all: " + diveText + ")");

        // hard turns where the aircraft sits at its alpha limit
        F4ETests.Result t90o = fly("1.3.4: FS-20 250 m/s, 9 km: aim 90 right", () => Fs20(250f, 9300f), step(90f, 0f), 25f, old);
        F4ETests.Result t90 = fly("FS-20 250 m/s, 9 km: aim 90 right", () => Fs20(250f, 9300f), step(90f, 0f), 25f, now);
        F4ETests.Result t90lo = fly("1.3.4: FS-20 150 m/s, 5 km: aim 90 right", () => Fs20(150f, 5000f), step(90f, 0f), 25f, old);
        F4ETests.Result t90l = fly("FS-20 150 m/s, 5 km: aim 90 right", () => Fs20(150f, 5000f), step(90f, 0f), 25f, now);
        Func<float, Vector3> track12 = t => F4ETests.Dir(t < 0.5f ? 0f : 12f * (t - 0.5f), 0f);
        F4ETests.Result tro = fly("1.3.4: FS-20 250 m/s, 9 km: aim moving 12 deg/s", () => Fs20(250f, 9300f), track12, 25f, old);
        F4ETests.Result trn = fly("FS-20 250 m/s, 9 km: aim moving 12 deg/s", () => Fs20(250f, 9300f), track12, 25f, now);
        foreach (F4ETests.Result r in new[] { t90o, t90, t90lo, t90l, tro, trn }) Console.WriteLine(row(r, Alt0));
        Expect(t90o.PitchStickReversals >= 8 && t90o.FinalOff > 10f && t90.PitchStickReversals == 0 && t90.FinalOff < 3f && t90.MaxAoA < 26f && t90.MaxSlip < 8f && t90.RollRateReversals <= 1,
            "90 deg turn in thin air (the aircraft sits on its alpha limit): 1.3.4 never gets there (" + t90o.PitchStickReversals + " pitch-stick reversals, sideslip " + t90o.MaxSlip.ToString("0") +
            " deg, still " + t90o.FinalOff.ToString("0") + " deg off after 13.5 s), now on the aim after " + t90.SettleTime.ToString("0.0") + " s with the angle of attack held at " + t90.MaxAoA.ToString("0.0") + " deg");
        Expect(t90lo.PitchStickReversals >= 6 && t90l.PitchStickReversals == 0 && t90l.FinalOff < 3f && t90l.MaxAoA < 26f,
            "the same at 150 m/s, below the fly-by-wire's corner speed (" + t90lo.PitchStickReversals + " -> " + t90l.PitchStickReversals + " pitch-stick reversals, on the aim after " + t90l.SettleTime.ToString("0.0") + " s)");
        // (Aircraft without a rate-command fly-by-wire keep the old limiter bands, see Instructor.cs; no model of one here.)
        Expect(tro.PitchStickReversals >= 5 && trn.PitchStickReversals == 0 && trn.MaxPitchRate < 20f && trn.MaxAoA < 26f,
            "following an aim that moves faster than the aircraft can turn: steady at the limit (" + tro.PitchStickReversals + " -> " + trn.PitchStickReversals +
            " pitch-stick reversals, pitch rate max " + tro.MaxPitchRate.ToString("0") + " -> " + trn.MaxPitchRate.ToString("0") + " deg/s)");

        // a small turn onto an aim below (rolling in on a ground target)
        bool smallOk = true; string smallText = "";
        object[][] smalls = {
            new object[] { "FS-20 250 m/s, 9 km: aim 20 right, 10 down", (Func<AgileModel>)(() => Fs20(250f, 9300f)), 25f },
            new object[] { "FS-20 250 m/s, 1 km: aim 20 right, 10 down", (Func<AgileModel>)(() => Fs20(250f, 1000f)), 25f },
            new object[] { "fast roller 240 m/s, 1 km: aim 20 right, 10 down", (Func<AgileModel>)(() => Kr67(240f, 1000f, false)), 27f },
            new object[] { "fast roller, own flight controls: 20 right, 10 down", (Func<AgileModel>)(() => Kr67(240f, 1000f, true)), 27f },
            new object[] { "fast roller 240 m/s, 1 km: aim 60 right, 30 down", (Func<AgileModel>)(() => Kr67(240f, 1000f, false)), 27f },
        };
        foreach (object[] x in smalls)
        {
            bool big = ((string)x[0]).Contains("60 right");
            Func<float, Vector3> aim = big ? step(60f, -30f) : step(20f, -10f);
            F4ETests.Result a = fly("1.3.4: " + (string)x[0], (Func<AgileModel>)x[1], aim, (float)x[2], old);
            F4ETests.Result b = fly((string)x[0], (Func<AgileModel>)x[1], aim, (float)x[2], now);
            Console.WriteLine(row(a, Alt0)); Console.WriteLine(row(b, Alt0));
            smallOk &= b.RollRateReversals <= 1 && b.PitchStickReversals <= 1 && b.SettleTime <= a.SettleTime + 1f && b.FinalOff < 1.5f;
            smallText += (smallText.Length > 0 ? "; " : "") + a.RollRateReversals + " -> " + b.RollRateReversals + " reversals, " + a.SettleTime.ToString("0.0") + " -> " + b.SettleTime.ToString("0.0") + " s";
        }
        Expect(smallOk, "turns onto an aim below the horizon: at most one roll-rate reversal and no more than 1 s slower than 1.3.4 (" + smallText + ")");

        // 3. The player holds full pull on the keyboard from 1.5 s to 9 s, far past the aim, then lets go.
        Func<InstructorParams, float, F4ETests.Result> held = (p, dur) =>
        {
            AgileModel m = Kr67(240f, 1000f, false);
            F4ETests.FlyOptions o = learned(m);
            o.ManualPitch = t => t > 1.5f && t < 9f ? -1f : 0f;
            InstructorParams q = Clone(p);
            q.AoALimit = 27f;
            return F4ETests.Fly((p.Legacy134 ? "1.3.4: " : "") + "full keyboard pull from 1.5 s, aim 90 right" + (dur > 9f ? ", let go at 9 s" : ""), m, Alt0, 0f, step(90f, 0f), dur, q, false, o);
        };
        F4ETests.Result ho = held(old, 9f), hn = held(now, 9f), hr = held(now, 16f);
        Console.WriteLine(row(ho, Alt0)); Console.WriteLine(row(hn, Alt0)); Console.WriteLine(row(hr, Alt0));
        Expect(ho.RollTravel > 300f && hn.RollTravel < 130f && hn.MaxSlip < 8f && hr.FinalOff < 3f,
            "full pull held on the keyboard for 7.5 s, far past the aim: the aircraft keeps its bank and turns on instead of barrel-rolling around the aim (" + ho.RollTravel.ToString("0") + " -> " + hn.RollTravel.ToString("0") +
            " deg rolled while the key is down); let go 85 deg past the aim, it turns back and is on it " + (hr.SettleTime - 9f).ToString("0.0") + " s later");

        // 4. Blackout governor on an aircraft whose g follows the stick slowly, in a turn the player keeps going.
        Func<InstructorParams, F4ETests.Result> sustained = p =>
        {
            AgileModel m = Kr67(237f, 1000f, true);
            F4ETests.FlyOptions o = learned(m);
            o.Blackout = true;
            InstructorParams q = Clone(p);
            q.AoALimit = 27f;
            Func<float, Vector3> aim = t =>
            {
                Vector3 f = m.Q * Vector3.forward;
                return F4ETests.Dir(t < 1f ? 0f : Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg + 80f, 0f);
            };
            return F4ETests.Fly(p.Legacy134 ? "1.3.4: sustained 9 g turn, slow pitch" : "sustained 9 g turn, slow pitch", m, Alt0, 0f, aim, 14f, q, false, o);
        };
        F4ETests.Result go = sustained(old), gn = sustained(now);
        Console.WriteLine(string.Format(ci, "  {0,-46} pull cap down to {1:0.00}, largest g drop {2:0.0}, blood pressure down to {3:0.00}", go.Name, go.MinPullCap, go.GDip, go.MinBlood));
        Console.WriteLine(string.Format(ci, "  {0,-46} pull cap down to {1:0.00}, largest g drop {2:0.0}, blood pressure down to {3:0.00}", gn.Name, gn.MinPullCap, gn.GDip, gn.MinBlood));
        Expect(go.MinPullCap < 0.62f && go.GDip > 2.8f && gn.MinPullCap > 0.7f && gn.GDip < 2.4f && gn.MinBlood > 0.65f,
            "blackout protection where the g follows the stick with half a second of lag: the pull settles instead of swinging (cap down to " + go.MinPullCap.ToString("0.00") + " -> " + gn.MinPullCap.ToString("0.00") +
            ", largest g drop " + go.GDip.ToString("0.0") + " -> " + gn.GDip.ToString("0.0") + " g, blood pressure stays above " + gn.MinBlood.ToString("0.00") + ")");

        // 5. The recorded KR-67 turn (181112, a 9 g turn at 290 m/s): what each law commands in the recorded states.
        string c1 = System.IO.Path.Combine(dir, "flight_20261201_181112.csv");
        if (System.IO.File.Exists(c1))
        {
            F4ETests.Decisions d0 = F4ETests.Decide("1.3.4, turn exit", c1, 46f, 48.3f, old, true, 27f, 27f, 12.88f, 3.99f, 0.2f, 5.7f, 180f);
            F4ETests.Decisions d1 = F4ETests.Decide("turn exit", c1, 46f, 48.3f, now, true, 27f, 27f, 12.88f, 3.99f, 0.2f, 5.7f, 180f);
            Expect(d0.StickReversals >= 1 && d0.MaxBankGoal > 130f && d1.StickReversals == 0 && d1.MaxBankGoal < 95f && d1.RollJitter < 0.6f * d0.RollJitter,
                "fed the recorded end of the KR-67's 9 g turn (nose 5 deg high, 280 deg/s of roll per unit stick): the roll goal stays within " + d1.MaxBankGoal.ToString("0") +
                " deg of bank (1.3.4 asked for a roll through inverted), no full-stick reversal (" + d0.StickReversals + " -> " + d1.StickReversals + "), roll stick motion " +
                d0.RollJitter.ToString("0.000") + " -> " + d1.RollJitter.ToString("0.000") + " per step");
        }
    }

    public static InstructorParams Clone(InstructorParams p)
    {
        return (InstructorParams)typeof(object).GetMethod("MemberwiseClone", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(p, null);
    }

    /// <summary>The defaults shipped in 1.0.0, for before/after comparisons.</summary>
    private static InstructorParams V1Defaults()
    {
        InstructorParams p = new InstructorParams();
        p.AngularAccelWeight = 0.5f;
        p.RateFilterTime = 0f;
        p.AimLeadTime = 0f;
        p.SpeedScheduling = false;
        p.YawGain = 1.5f;
        p.PitchDamping = 0.1f;
        p.YawDamping = 0.3f;
        p.BankStartAngle = 2f;
        p.BankFullAngle = 12f;
        p.RudderLargeAngleFactor = 0.2f;
        p.PitchBrake = 0f;
        return p;
    }
}
