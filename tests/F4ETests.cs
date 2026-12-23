// Tests on the calibrated aircraft models (F4EModel.cs, PB22Model.cs): replays of the recorded flights to validate
// the models, the instructor flying the models with the pilot's recorded aim (old and new laws), and scripted cases.
// The roll learner runs in the loop exactly as in the game when FlyOptions.Learn is set.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;
using MouseAimFlight;

internal static class F4ETests
{
    public static string TraceName; // set by InstructorSim.exe trace "<case name>"
    public static int TraceStride = 6; // physics steps between trace lines of FlyRecorded

    public sealed class FlyOptions
    {
        public bool Learn;              // run the roll learner on the model's data, as the game does
        public bool Preset;             // start with these learned values (a learner that has converged)
        public float PresetA, PresetB;
        public bool Old120;             // 1.2.0: no learned roll rate per stick / damping (authority at its floor)
        public float OldAuthority = 2f;
        public float GLimit;            // blackout protection limit handed to the instructor (0 = none)
        public bool NoSpan;             // hide the wing span (no wing-tip bank limit)
        public float WindowFrom = -1f, WindowTo = -1f; // seconds (relative) for the altitude-loss / bank metrics
        public Func<float, float> ManualPitch;  // the player's own pitch stick over time (game convention, 0 = hands off)
        public bool RecordedStick;      // FlyRecorded: the player's pitch stick as recorded (stockPitch)
        public bool Blackout;           // run the game's blood-pressure model and hand the instructor its g limit
    }

    public static readonly FlyOptions Default = new FlyOptions();

    /// <summary>Sideslip of a model, deg (+ = moving right of the nose).</summary>
    public static float SlipDeg(CalibratedModel m)
    {
        Vector3 vb = Quaternion.Inverse(m.Q) * m.V;
        return vb.sqrMagnitude > 1f ? Mathf.Atan2(vb.x, vb.z) * Mathf.Rad2Deg : 0f;
    }

    /// <summary>Angle of attack of a model, deg.</summary>
    public static float AoADeg(CalibratedModel m)
    {
        Vector3 vb = Quaternion.Inverse(m.Q) * m.V;
        return vb.sqrMagnitude > 1f ? Mathf.Atan2(-vb.y, vb.z) * Mathf.Rad2Deg : 0f;
    }

    /// <summary>Where the aim is from the nose, deg: x to the right along the horizon, y up (level frame).</summary>
    public static Vector2 LevelError(Quaternion q, Vector3 aim)
    {
        Vector3 f = q * Vector3.forward;
        Vector3 right = Vector3.Cross(Vector3.up, f);
        if (right.sqrMagnitude < 1e-6f) return Vector2.zero;
        right = right.normalized;
        Vector3 upL = Vector3.Cross(f, right);
        return new Vector2(Mathf.Atan2(Vector3.Dot(aim, right), Vector3.Dot(aim, f)), Mathf.Atan2(Vector3.Dot(aim, upL), Vector3.Dot(aim, f))) * Mathf.Rad2Deg;
    }

    /// <summary>Feeds the recorded stick through a model and compares roll rate and fly-by-wire output.</summary>
    public static bool Replay(string csv, float from, float to, out string report)
    {
        return Replay(csv, from, to, (v) => new F4EModel(v, false), 0.7f, 99f, out report);
    }

    public static bool Replay(string csv, float from, float to, Func<float, CalibratedModel> make, float corrMin, float gMax, out string report)
    {
        CultureInfo ci = CultureInfo.InvariantCulture;
        List<string> lines = File.ReadAllLines(csv).Where(l => !l.StartsWith("#") && l.Trim().Length > 0).ToList();
        string[] cols = lines[0].Split(',');
        Func<string, int> ix = name => Array.IndexOf(cols, name);
        int T = ix("t"), SPD = ix("speed"), OUTR = ix("outRoll"), FBWR = ix("fbwRoll"), RR = ix("rollRate"), GF = ix("gForce");
        List<float[]> rows = new List<float[]>();
        foreach (string l in lines.Skip(1))
        {
            string[] f = l.Split(',');
            float[] r = new float[cols.Length];
            for (int i = 0; i < cols.Length; i++) r[i] = f[i].Length == 0 ? float.NaN : float.Parse(f[i], ci);
            rows.Add(r);
        }
        float t0 = rows[0][T];
        CalibratedModel m = null;
        double se = 0, sp = 0, spm = 0, sfe = 0; int n = 0, nf = 0;
        double sxy = 0, sxx = 0, syy = 0, mx = 0, my = 0;
        List<float> sim = new List<float>(), rec = new List<float>();
        foreach (float[] r in rows)
        {
            float t = r[T] - t0;
            if (t < from || t > to) continue;
            float pRec = r[RR] * Mathf.Deg2Rad;
            if (m == null)
            {
                m = make(r[SPD]);
                m.P = pRec;
            }
            m.Speed = r[SPD];
            // the fly-by-wire formula alone, against the recorded surface command
            float fbw = m.FbwRoll(r[OUTR], pRec);
            if (!float.IsNaN(r[FBWR])) { sfe += (fbw - r[FBWR]) * (fbw - r[FBWR]); nf++; }
            m.Step(0f, r[OUTR], 0f);
            if (Mathf.Abs(r[GF]) > gMax)
            {
                m.P = pRec; // the fitted roll model holds below gMax: restart from the record above it
                continue;
            }
            sim.Add(m.P); rec.Add(pRec);
            se += (m.P - pRec) * (m.P - pRec); sp += pRec * pRec; spm += m.P * m.P; n++;
        }
        mx = sim.Average(); my = rec.Average();
        for (int i = 0; i < sim.Count; i++) { sxy += (sim[i] - mx) * (rec[i] - my); sxx += (sim[i] - mx) * (sim[i] - mx); syy += (rec[i] - my) * (rec[i] - my); }
        double corr = sxy / Math.Sqrt(sxx * syy);
        double rmsRec = Math.Sqrt(sp / n) * Mathf.Rad2Deg, rmsSim = Math.Sqrt(spm / n) * Mathf.Rad2Deg, rmsErr = Math.Sqrt(se / n) * Mathf.Rad2Deg;
        double fbwErr = nf > 0 ? Math.Sqrt(sfe / nf) : double.NaN;
        report = string.Format(ci, "replay t {0}-{1} s: roll rate rms recorded {2:0.0} deg/s, model {3:0.0} deg/s, error rms {4:0.0} deg/s, correlation {5:0.00}; fly-by-wire roll formula error rms {6:0.000}",
            from, to, rmsRec, rmsSim, rmsErr, corr, fbwErr);
        return corr > corrMin && fbwErr < 0.05;
    }

    public sealed class Result
    {
        public string Name;
        public float MaxBank, MaxBankLow, FinalOff, LateOff, MaxRollRate;
        public int RollReversals, YawReversals;
        public float T3 = -1f;
        public float HeadingErrRms;
        public float RollRateRms;
        public float AltLoss, MaxBankWin, MinAlt = float.MaxValue, MaxG, MaxGLate, TipIntrusion = -99f;
        public float PitchRateSd, PitchJitter, GSd, StabSd, YawRateRms; // second half of a run: pitch-rate and g wobble, stick and tail motion
        // FlyRecorded: pitch-rate rms and reversals (past +-5 deg/s), mean |change| per step of the roll stick and of the
        // control surfaces after the fly-by-wire (roll surface; stabilator where the model has one)
        public float PitchRateRms, RollStickJitter, RollSurfaceJitter, StabJitter, MaxPitchRate;
        public int PitchReversals;
        public float LearnedA, LearnedB, RollEff;
        // agile-fighter runs: angle of attack and sideslip extremes, total roll travel (deg), roll-rate reversals past
        // +-30 deg/s, pitch-stick reversals past +-0.2, time (s) from which the nose stays within 3 deg of the aim,
        // lowest blood pressure with the blackout model on, g wobble (largest drop from a running maximum once pulling)
        public float MaxAoA, MinAoA, MaxSlip, RollTravel, SettleTime = -1f, MinBlood = 1f, GDip, MaxElevRate, MinPullCap = 1f;
        public int RollRateReversals, PitchStickReversals;
    }

    private static float Bank(Quaternion q)
    {
        Vector3 f = q * Vector3.forward, u = q * Vector3.up;
        Vector3 rh = Vector3.Cross(Vector3.up, f);
        if (rh.sqrMagnitude < 1e-6f) return 0f;
        rh = rh.normalized;
        return Mathf.Atan2(Vector3.Dot(u, rh), Vector3.Dot(u, Vector3.up)) * Mathf.Rad2Deg;
    }

    public static Vector3 Dir(float azimuthDeg, float elevationDeg)
    {
        return Quaternion.Euler(-elevationDeg, azimuthDeg, 0f) * Vector3.forward;
    }

    /// <summary>What the game hands the instructor, from the model (and the learner, as MouseAimController.BuildState does).</summary>
    private static AircraftState State(CalibratedModel m, bool ground, RollLearner learner, FlyOptions opt)
    {
        AircraftState s = new AircraftState();
        s.Rotation = m.Q;
        s.AngularVelocity = m.AngularVelocityWorld;
        s.Velocity = m.V;
        s.RadarAltitude = ground ? 0f : m.Alt;
        s.OnGround = ground;
        s.CornerSpeed = m.ApCornerSpeed;
        s.QRatio = m.QRatio;
        s.FlyByWire = true;
        s.FbwActive = true;
        s.RollRatePerStick = m.RollRatePerStick;
        s.HalfSpan = opt.NoSpan ? 0f : m.HalfSpan;
        s.GForce = m.G;
        s.GLimit = opt.GLimit;
        s.PitchRatePerStick = m.PitchRatePerStick;
        s.FbwQ = m.FbwQ;
        if (opt.Old120)
        {
            s.RollAuthority = opt.OldAuthority;
        }
        else if (learner != null && learner.Valid)
        {
            float qr = m.QRatio;
            s.RollAuthority = learner.A;
            s.RollDamping = learner.B * Mathf.Sqrt(qr);
            s.RollRateEff = RollLearner.SteadyRatePerStick(learner.A, learner.B, qr, true, m.FbwRemap, m.RollTightnessValue, m.RollRatePerStick);
            s.FbwRemap = m.FbwRemap;
            s.FbwRollTightness = m.RollTightnessValue;
        }
        return s;
    }

    /// <summary>The roll learner fed the way MouseAimController.UpdateRollLearner does it.</summary>
    private sealed class LearnerFeed
    {
        public readonly RollLearner L = new RollLearner();
        private readonly float[] ail = new float[12], rate = new float[12];
        private int count;

        public void After(CalibratedModel m, bool ground)
        {
            for (int i = ail.Length - 1; i > 0; i--) { ail[i] = ail[i - 1]; rate[i] = rate[i - 1]; }
            ail[0] = m.LastAileron;
            rate[0] = m.P;
            count++;
            if (count < ail.Length || ground || m.Alt < 10f || m.Speed < 50f || m.G > 3.5f) return;
            float dt = CalibratedModel.Dt;
            int d = 3;
            float pdot = (rate[0] - rate[2]) / (2f * dt);
            L.Add(ail[d], rate[1], pdot, m.QRatio, dt);
        }
    }

    /// <summary>
    /// What MouseAimController does around the instructor: the player's own pitch input takes the axis over
    /// (ManualOverrideDeadzone 0.15, full authority 0.25 later), and the game's blackout model (GLOC.SimulateGLOC:
    /// blood pressure changes at 0.28 - 0.04 g per second) gives the g the pilot may pull.
    /// </summary>
    private sealed class Pilot
    {
        private float blood = 1f;
        private const float Deadzone = 0.15f;
        public float Recorded = float.NaN;      // the recorded stock pitch stick of this step

        public float Before(ref AircraftState s, CalibratedModel m, FlyOptions opt, float t)
        {
            if (opt.Blackout)
            {
                blood = Mathf.Clamp(blood + (0.28f - 0.04f * Mathf.Abs(m.G)) * CalibratedModel.Dt, 0f, 1f);
                s.GLimit = blood >= 0.9f ? 0f : Mathf.Lerp(5.5f, 8.5f, Mathf.InverseLerp(0.55f, 0.9f, blood));
            }
            float manual = opt.ManualPitch != null ? opt.ManualPitch(t) : (opt.RecordedStick && !float.IsNaN(Recorded) ? Recorded : 0f);
            if (Mathf.Abs(manual) > Deadzone)
            {
                s.ManualPitch = manual;
                s.ManualPitchWeight = Mathf.Clamp01((Mathf.Abs(manual) - Deadzone) / 0.25f);
            }
            return manual;
        }

        public void After(ref InstructorOutput o, float manual, Result r)
        {
            r.MinBlood = Mathf.Min(r.MinBlood, blood);
            if (Mathf.Abs(manual) <= Deadzone) return;
            float w = Mathf.Clamp01((Mathf.Abs(manual) - Deadzone) / 0.25f);
            o.Pitch = Mathf.Clamp(Mathf.Lerp(o.Pitch, manual, w), -1f, 1f);
        }
    }

    /// <summary>The measures of the agile-fighter runs (Result.MaxAoA and following).</summary>
    private sealed class Extra
    {
        private float prevP, prevStick, gMax, lastOff, prevElev;
        private bool hasElev;

        public void After(CalibratedModel m, InstructorOutput o, Vector3 aim, float t, Result r)
        {
            Vector3 vb = Quaternion.Inverse(m.Q) * m.V;
            float aoa = Mathf.Atan2(-vb.y, vb.z) * Mathf.Rad2Deg, slip = Mathf.Atan2(vb.x, vb.z) * Mathf.Rad2Deg;
            r.MaxAoA = Mathf.Max(r.MaxAoA, aoa);
            r.MinAoA = Mathf.Min(r.MinAoA, aoa);
            r.MaxSlip = Mathf.Max(r.MaxSlip, Mathf.Abs(slip));
            r.MaxPitchRate = Mathf.Max(r.MaxPitchRate, Mathf.Abs(m.Qr) * Mathf.Rad2Deg);
            float pd = m.P * Mathf.Rad2Deg;
            r.RollTravel += Mathf.Abs(pd) * CalibratedModel.Dt;
            if (Mathf.Abs(pd) > 30f)
            {
                float sg = Mathf.Sign(pd);
                if (prevP != 0f && sg != prevP) r.RollRateReversals++;
                prevP = sg;
            }
            if (Mathf.Abs(o.Pitch) > 0.2f)
            {
                float sg = Mathf.Sign(o.Pitch);
                if (prevStick != 0f && sg != prevStick) r.PitchStickReversals++;
                prevStick = sg;
            }
            if (Vector3.Angle(m.Q * Vector3.forward, aim) > 3f) lastOff = t + CalibratedModel.Dt;
            r.SettleTime = lastOff;
            if (m.G > 3f)
            {
                gMax = Mathf.Max(gMax, m.G);
                r.GDip = Mathf.Max(r.GDip, gMax - m.G);
            }
            r.MinPullCap = Mathf.Min(r.MinPullCap, o.PullLimit);
            AgileModel am = m as AgileModel;
            if (am != null)
            {
                if (hasElev) r.MaxElevRate = Mathf.Max(r.MaxElevRate, Mathf.Abs(am.LastElevator - prevElev) / CalibratedModel.Dt);
                prevElev = am.LastElevator;
                hasElev = true;
            }
        }
    }

    /// <summary>The current instructor flying the F-4E model.</summary>
    public static Result Fly(string name, float speed, float alt0, float climbDeg, Func<float, Vector3> aimAt, float duration, InstructorParams prm, bool ground)
    {
        return Fly(name, new F4EModel(speed, ground), alt0, climbDeg, aimAt, duration, prm, ground, Default);
    }

    public static Result Fly(string name, CalibratedModel m, float alt0, float climbDeg, Func<float, Vector3> aimAt, float duration, InstructorParams prm, bool ground, FlyOptions opt)
    {
        m.Q = Quaternion.Euler(-climbDeg, 0f, 0f);
        m.V = (m.Q * Vector3.forward) * m.Speed;
        m.Alt = alt0;
        Instructor ins = new Instructor();
        LearnerFeed feed = opt.Learn || opt.Preset ? new LearnerFeed() : null;
        if (opt.Preset) PresetLearner(feed.L, opt.PresetA, opt.PresetB);
        Result r = new Result();
        r.Name = name;
        float prevRoll = 0f, prevYawRate = 0f, sumH = 0f; int nH = 0;
        Pilot pilot = new Pilot();
        Extra extra = new Extra();
        for (float t = 0f; t < duration; t += CalibratedModel.Dt)
        {
            Vector3 aim = aimAt(t);
            AircraftState s = State(m, ground, feed != null ? feed.L : null, opt);
            float manual = pilot.Before(ref s, m, opt, t);
            InstructorOutput o = ins.Step(s, aim, prm, CalibratedModel.Dt);
            pilot.After(ref o, manual, r);
            if (name == TraceName && ((int)(t / CalibratedModel.Dt)) % 6 == 0)
                Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                    "  t {0,5:0.00} alt {1,6:0.0} | off {2,5:0.0} rollErr {3,6:0.0} | bank {4,6:0.0} p {5,6:0.0} pCmd {6,6:0.0} stick {7,5:0.00} pitch {8,5:0.00} G {9,4:0.0} cap {10:0.00} yield {11} | nose {12,5:0.0} aoa {13,5:0.0} q {14,5:0.0} slip {15,5:0.0} aoaCap {16,5:0.00} hold {17:0.0} | aim right {19,5:0.0} up {20,5:0.0} r {21,5:0.0} yaw {22,5:0.00}{18}",
                    t, m.Alt, o.OffAngle, o.RollError, Bank(m.Q), m.P * Mathf.Rad2Deg, o.RollRateCmd, o.Roll, o.Pitch, m.G, o.PullLimit, o.GroundYield ? "Y" : "N",
                    Mathf.Asin(Mathf.Clamp((m.Q * Vector3.forward).y, -1f, 1f)) * Mathf.Rad2Deg, AoADeg(m), m.Qr * Mathf.Rad2Deg, SlipDeg(m), o.PitchCap, o.RollHold, o.PushMode ? " P" : "",
                    LevelError(m.Q, aim).x, LevelError(m.Q, aim).y, m.R * Mathf.Rad2Deg, o.Yaw));
            m.Step(o.Pitch, o.Roll, o.Yaw);
            extra.After(m, o, aim, t, r);
            if (feed != null && opt.Learn) feed.After(m, ground);
            float off = Vector3.Angle(m.Q * Vector3.forward, aim);
            if (r.T3 < 0f && off < 3f) r.T3 = t;
            if (t > duration * 2f / 3f) r.LateOff = Mathf.Max(r.LateOff, off);
            float bank = Mathf.Abs(Bank(m.Q));
            r.MaxBank = Mathf.Max(r.MaxBank, bank);
            r.MinAlt = Mathf.Min(r.MinAlt, m.Alt);
            r.MaxG = Mathf.Max(r.MaxG, m.G);
            if (t > 1.5f) r.MaxGLate = Mathf.Max(r.MaxGLate, m.G);
            if (!ground && m.Alt < 30f)
            {
                r.MaxBankLow = Mathf.Max(r.MaxBankLow, bank);
                if (bank < 120f) r.TipIntrusion = Mathf.Max(r.TipIntrusion, m.HalfSpan * Mathf.Sin(bank * Mathf.Deg2Rad) - m.Alt);
            }
            r.MaxRollRate = Mathf.Max(r.MaxRollRate, Mathf.Abs(m.P) * Mathf.Rad2Deg);
            if (Mathf.Abs(o.Roll) > 0.3f && prevRoll != 0f && Mathf.Sign(o.Roll) != prevRoll) r.RollReversals++;
            if (Mathf.Abs(o.Roll) > 0.3f) prevRoll = Mathf.Sign(o.Roll);
            if (ground)
            {
                float yr = m.R * Mathf.Rad2Deg;
                if (Mathf.Abs(yr) > 1f && prevYawRate != 0f && Mathf.Sign(yr) != prevYawRate) r.YawReversals++;
                if (Mathf.Abs(yr) > 1f) prevYawRate = Mathf.Sign(yr);
                if (t > 2f) { Vector3 f = m.Q * Vector3.forward; float he = Mathf.DeltaAngle(Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg, Mathf.Atan2(aim.x, aim.z) * Mathf.Rad2Deg); sumH += he * he; nH++; }
            }
        }
        r.FinalOff = Vector3.Angle(m.Q * Vector3.forward, aimAt(duration));
        r.HeadingErrRms = nH > 0 ? Mathf.Sqrt(sumH / nH) : 0f;
        if (feed != null) { r.LearnedA = feed.L.A; r.LearnedB = feed.L.B; }
        return r;
    }

    private static void PresetLearner(RollLearner l, float a, float b)
    {
        l.A = a;
        l.B = b;
        l.Valid = true;
    }

    public static Result FlyRecorded(string name, string csv, float from, float to, InstructorParams prm, bool ground)
    {
        return FlyRecorded(name, csv, from, to, prm, ground, (v, g) => new F4EModel(v, g), Default);
    }

    /// <summary>
    /// Closed loop with the pilot's recorded aim: starts from the recorded attitude, follows the recorded speed,
    /// and lets the instructor (old or new) fly the model toward the aim the pilot actually moved.
    /// </summary>
    public static Result FlyRecorded(string name, string csv, float from, float to, InstructorParams prm, bool ground, Func<float, bool, CalibratedModel> make, FlyOptions opt)
    {
        CultureInfo ci = CultureInfo.InvariantCulture;
        List<string> lines = File.ReadAllLines(csv).Where(l => !l.StartsWith("#") && l.Trim().Length > 0).ToList();
        string[] cols = lines[0].Split(',');
        Func<string, int> ix = c => Array.IndexOf(cols, c);
        int T = ix("t"), SPD = ix("speed"), ALT = ix("radarAlt"), AZ = ix("aimAz"), EL = ix("aimEl");
        int PA = ix("pitchAngle"), HD = ix("heading"), BK = ix("bank"), RR = ix("rollRate"), PR = ix("pitchRate"), YR = ix("yawRate");
        int SP = ix("stockPitch"), AOA = ix("aoa"), SL = ix("slip");
        List<float[]> rows = new List<float[]>();
        float t0 = float.NaN;
        foreach (string l in lines.Skip(1))
        {
            string[] f = l.Split(',');
            float[] r = new float[cols.Length];
            for (int i = 0; i < cols.Length; i++) r[i] = f[i].Length == 0 ? float.NaN : float.Parse(f[i], ci);
            if (float.IsNaN(t0)) t0 = r[T];
            float t = r[T] - t0;
            if (t >= from && t <= to) rows.Add(r);
        }
        float[] first = rows[0];
        CalibratedModel m = make(first[SPD], ground);
        m.Q = Quaternion.Euler(-first[PA], first[HD], -first[BK]);
        m.P = first[RR] * Mathf.Deg2Rad;
        m.Qr = first[PR] * Mathf.Deg2Rad;
        m.R = first[YR] * Mathf.Deg2Rad;
        m.V = (m.Q * Vector3.forward) * first[SPD];
        if (m is AgileModel && AOA >= 0 && SL >= 0)   // a model with a lift curve starts at the recorded angle of attack
            m.V = m.Q * (new Vector3(Mathf.Tan(first[SL] * Mathf.Deg2Rad), -Mathf.Tan(first[AOA] * Mathf.Deg2Rad), 1f).normalized * first[SPD]);
        m.Alt = first[ALT];
        m.SetAltitudeForAir(first[ALT]);
        Instructor ins = new Instructor();
        LearnerFeed feed = opt.Learn || opt.Preset ? new LearnerFeed() : null;
        if (opt.Preset) PresetLearner(feed.L, opt.PresetA, opt.PresetB);
        Result res = new Result();
        res.Name = name;
        float prevRoll = 0f, prevYawRate = 0f, sumP2 = 0f, sumR2 = 0f, winAlt0 = float.NaN;
        float sumQ2 = 0f, prevQSign = 0f, sumRollJit = 0f, sumSurfJit = 0f, sumStabJit = 0f, sumPitchJit = 0f;
        float prevRollOut = 0f, prevAil = 0f, prevStab = 0f, prevPitchOut = 0f;
        int step = 0, nP = 0;
        Pilot pilot = new Pilot();
        Extra extra = new Extra();
        foreach (float[] r in rows)
        {
            float trel = r[T] - t0;
            m.Speed = r[SPD];
            m.SetAltitudeForAir(r[ALT]);
            Vector3 aim = Dir(r[AZ], r[EL]);
            AircraftState s = State(m, ground, feed != null ? feed.L : null, opt);
            pilot.Recorded = SP >= 0 ? r[SP] : float.NaN;
            float manual = pilot.Before(ref s, m, opt, trel - from);
            InstructorOutput o = ins.Step(s, aim, prm, CalibratedModel.Dt);
            pilot.After(ref o, manual, res);
            if (name == TraceName && (step++ % TraceStride) == 0)
            {
                Vector3 dc = Quaternion.Inverse(m.Q) * aim;
                Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                    "  t {0,5:0.00} spd {1,4:0} alt {2,5:0} | aim body x {3,6:0.0} y {4,6:0.0} deg | off {5,5:0.0} rollErr {6,6:0.0} | bank {7,6:0.0} pitch {8,5:0.0} p {9,6:0.0} pCmd {10,6:0.0} stick {11,5:0.00} pull {12,5:0.00} G {13,4:0.0} eff {14:0.00} | r {15,6:0.0} rud {16,5:0.00} slip {17,5:0.00} | aoa {18,5:0.0} q {19,6:0.0} cap {20,5:0.00} hold {21:0.0}{22}",
                    trel, m.Speed, m.Alt, Mathf.Atan2(dc.x, dc.z) * Mathf.Rad2Deg, Mathf.Atan2(dc.y, dc.z) * Mathf.Rad2Deg,
                    o.OffAngle, o.RollError, Bank(m.Q), Mathf.Asin(Mathf.Clamp((m.Q * Vector3.forward).y, -1f, 1f)) * Mathf.Rad2Deg,
                    m.P * Mathf.Rad2Deg, o.RollRateCmd, o.Roll, -o.Pitch, m.G, s.RollRateEff,
                    m.R * Mathf.Rad2Deg, o.Yaw, SlipDeg(m),
                    AoADeg(m), m.Qr * Mathf.Rad2Deg, o.PitchCap, o.RollHold, o.PushMode ? " P" : ""));
            }
            m.Step(o.Pitch, o.Roll, o.Yaw);
            extra.After(m, o, aim, trel - from, res);
            if (feed != null && opt.Learn) feed.After(m, ground);
            float bank = Mathf.Abs(Bank(m.Q));
            res.MaxBank = Mathf.Max(res.MaxBank, bank);
            res.MinAlt = Mathf.Min(res.MinAlt, m.Alt);
            res.MaxG = Mathf.Max(res.MaxG, m.G);
            if (!ground && m.Alt < 30f) res.MaxBankLow = Mathf.Max(res.MaxBankLow, bank);
            res.MaxRollRate = Mathf.Max(res.MaxRollRate, Mathf.Abs(m.P) * Mathf.Rad2Deg);
            sumP2 += m.P * m.P * Mathf.Rad2Deg * Mathf.Rad2Deg; nP++;
            res.RollRateRms = Mathf.Sqrt(sumP2 / nP);
            if (Mathf.Abs(o.Roll) > 0.3f && prevRoll != 0f && Mathf.Sign(o.Roll) != prevRoll) res.RollReversals++;
            if (Mathf.Abs(o.Roll) > 0.3f) prevRoll = Mathf.Sign(o.Roll);
            float yr = m.R * Mathf.Rad2Deg;
            if (Mathf.Abs(yr) > 1f && prevYawRate != 0f && Mathf.Sign(yr) != prevYawRate) res.YawReversals++;
            if (Mathf.Abs(yr) > 1f) prevYawRate = Mathf.Sign(yr);
            sumR2 += yr * yr;
            res.YawRateRms = Mathf.Sqrt(sumR2 / nP);
            float qd = m.Qr * Mathf.Rad2Deg;
            sumQ2 += qd * qd;
            res.PitchRateRms = Mathf.Sqrt(sumQ2 / nP);
            res.MaxPitchRate = Mathf.Max(res.MaxPitchRate, Mathf.Abs(qd));
            if (Mathf.Abs(qd) > 5f && prevQSign != 0f && Mathf.Sign(qd) != prevQSign) res.PitchReversals++;
            if (Mathf.Abs(qd) > 5f) prevQSign = Mathf.Sign(qd);
            float stabNow = m is F16Model ? ((F16Model)m).LastStab : 0f;
            if (nP > 1)
            {
                sumRollJit += Mathf.Abs(o.Roll - prevRollOut);
                sumSurfJit += Mathf.Abs(m.LastAileron - prevAil);
                sumStabJit += Mathf.Abs(stabNow - prevStab);
                sumPitchJit += Mathf.Abs(o.Pitch - prevPitchOut);
                res.RollStickJitter = sumRollJit / (nP - 1);
                res.RollSurfaceJitter = sumSurfJit / (nP - 1);
                res.StabJitter = sumStabJit / (nP - 1);
                res.PitchJitter = sumPitchJit / (nP - 1);
            }
            prevRollOut = o.Roll; prevAil = m.LastAileron; prevStab = stabNow; prevPitchOut = o.Pitch;
            res.LateOff = Mathf.Max(res.LateOff, Vector3.Angle(m.Q * Vector3.forward, aim));
            if (opt.WindowFrom >= 0f && trel >= opt.WindowFrom && trel <= opt.WindowTo)
            {
                if (float.IsNaN(winAlt0)) winAlt0 = m.Alt;
                res.AltLoss = Mathf.Max(res.AltLoss, winAlt0 - m.Alt);
                res.MaxBankWin = Mathf.Max(res.MaxBankWin, bank);
            }
        }
        if (feed != null)
        {
            res.LearnedA = feed.L.A;
            res.LearnedB = feed.L.B;
            res.RollEff = feed.L.Valid ? RollLearner.SteadyRatePerStick(feed.L.A, feed.L.B, m.QRatio, true, m.FbwRemap, m.RollTightnessValue, m.RollRatePerStick) : 0f;
        }
        return res;
    }

    public sealed class Decisions
    {
        public string Name;
        public float PullHighAoA = float.NaN;   // mean pull (stick, + = nose up) where the recorded AoA exceeded HighAoA
        public float MaxBankGoal;               // largest |bank + roll still wanted| (deg)
        public float RollBackOverbanked = float.NaN; // mean roll stick toward wings level where the recorded |bank| > 100
        public float MaxRudder;                 // largest |yaw stick|
        public int GoalFlips;                   // roll goal jumping by more than 90 deg from one step to the next
        public int StickReversals;              // roll stick swinging past +-0.5 the other way
        public int Steps;
        public float PitchJitter;               // mean |change| of the pitch stick per physics step
        public float RollJitter;                // mean |change| of the roll stick per physics step
        public float GoalJitter;                // mean |change| of the roll goal per physics step (deg)
    }

    /// <summary>
    /// Open loop over a flight record: hands an instructor the recorded states (attitude, rates, speed, AoA, aim)
    /// one physics step after the other and collects what it would have commanded there - the old and the new law
    /// judged on exactly the situations the pilot flew, including the high-AoA roll-off no model here reproduces.
    /// </summary>
    public static Decisions Decide(string name, string csv, float from, float to, InstructorParams prm, bool newLaw, float aoaLimit, float highAoA,
                                   float learnedA, float learnedB, float tightness, float halfSpan, float corner)
    {
        CultureInfo ci = CultureInfo.InvariantCulture;
        List<string> lines = File.ReadAllLines(csv).Where(l => !l.StartsWith("#") && l.Trim().Length > 0).ToList();
        string[] cols = lines[0].Split(',');
        Func<string, int> ix = c => Array.IndexOf(cols, c);
        int T = ix("t"), SPD = ix("speed"), ALT = ix("radarAlt"), AOA = ix("aoa"), BK = ix("bank"), PA = ix("pitchAngle"), HD = ix("heading");
        int RR = ix("rollRate"), PR = ix("pitchRate"), YR = ix("yawRate"), GF = ix("gForce"), AZ = ix("aimAz"), EL = ix("aimEl");
        int RPS = ix("rollRatePerStick"), REM = ix("fbwRemap");
        InstructorParams p = (InstructorParams)typeof(object).GetMethod("MemberwiseClone", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(prm, null);
        p.AoALimit = aoaLimit;
        Instructor ins = new Instructor();
        Decisions d = new Decisions();
        d.Name = name;
        float t0 = float.NaN, sumPull = 0f, sumBack = 0f, prevGoal = float.NaN, prevStick = 0f, prevPitch = float.NaN, sumJit = 0f; int nPull = 0, nBack = 0, nJit = 0;
        float prevRollStick = 0f, sumRollJit = 0f, sumGoalJit = 0f;
        foreach (string l in lines.Skip(1))
        {
            string[] f = l.Split(',');
            Func<int, float> v = i => f[i].Length == 0 ? float.NaN : float.Parse(f[i], ci);
            if (float.IsNaN(t0)) t0 = v(T);
            float t = v(T) - t0;
            if (t < from || t > to) continue;
            float bank = v(BK), aoa = v(AOA), speed = v(SPD);
            Quaternion q = Quaternion.Euler(-v(PA), v(HD), -bank);
            AircraftState s = new AircraftState();
            s.Rotation = q;
            s.AngularVelocity = q * (new Vector3(-v(PR), v(YR), -v(RR)) * Mathf.Deg2Rad);
            s.Velocity = q * (new Vector3(0f, -Mathf.Sin(aoa * Mathf.Deg2Rad), Mathf.Cos(aoa * Mathf.Deg2Rad)) * speed);
            s.RadarAltitude = v(ALT);
            s.CornerSpeed = corner;
            s.QRatio = speed * speed / (corner * corner);
            s.FlyByWire = true;
            s.FbwActive = true;
            s.RollRatePerStick = float.IsNaN(v(RPS)) ? 3f : v(RPS);
            s.GForce = Mathf.Abs(v(GF));
            if (newLaw)
            {
                float remap = float.IsNaN(v(REM)) ? 1f : v(REM);
                s.RollAuthority = learnedA;
                s.RollDamping = learnedB * Mathf.Sqrt(s.QRatio);
                s.RollRateEff = RollLearner.SteadyRatePerStick(learnedA, learnedB, s.QRatio, true, remap, tightness, s.RollRatePerStick);
                s.FbwRemap = remap;
                s.FbwRollTightness = tightness;
                s.HalfSpan = halfSpan;
            }
            else s.RollAuthority = 2f; // what 1.2.0 had learned for this aircraft (its floor)
            InstructorOutput o = ins.Step(s, Dir(v(AZ), v(EL)), p, CalibratedModel.Dt);
            float pull = -o.Pitch;
            if (aoa > highAoA) { sumPull += pull; nPull++; }
            if (Mathf.Abs(bank) < 135f) d.MaxBankGoal = Mathf.Max(d.MaxBankGoal, Mathf.Abs(bank + o.RollError));
            if (Mathf.Abs(bank) > 100f) { sumBack += -Mathf.Sign(bank) * o.Roll; nBack++; }
            d.MaxRudder = Mathf.Max(d.MaxRudder, Mathf.Abs(o.Yaw));
            float goal = bank + o.RollError;
            if (!float.IsNaN(prevGoal) && Mathf.Abs(Mathf.DeltaAngle(prevGoal, goal)) > 90f) d.GoalFlips++;
            if (!float.IsNaN(prevGoal)) sumGoalJit += Mathf.Min(Mathf.Abs(Mathf.DeltaAngle(prevGoal, goal)), 90f);
            prevGoal = goal;
            if (!float.IsNaN(prevPitch))
            {
                sumJit += Mathf.Abs(o.Pitch - prevPitch);
                sumRollJit += Mathf.Abs(o.Roll - prevRollStick);
                nJit++;
            }
            prevPitch = o.Pitch;
            prevRollStick = o.Roll;
            if (Mathf.Abs(o.Roll) > 0.5f)
            {
                if (prevStick != 0f && Mathf.Sign(o.Roll) != prevStick) d.StickReversals++;
                prevStick = Mathf.Sign(o.Roll);
            }
            d.Steps++;
            if (name == TraceName && d.Steps % 3 == 0)
                Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "  t {0,6:0.00} bank {1,6:0.0} aoa {2,5:0.0} off {3,5:0.0} rollErr {4,7:0.0} goal {5,7:0.0} stick {6,5:0.00} pull {7,5:0.00} push {8}",
                    t, bank, aoa, o.OffAngle, o.RollError, goal, o.Roll, pull, o.PushMode ? "Y" : "N"));
        }
        if (nPull > 0) d.PullHighAoA = sumPull / nPull;
        if (nBack > 0) d.RollBackOverbanked = sumBack / nBack;
        if (nJit > 0)
        {
            d.PitchJitter = sumJit / nJit;
            d.RollJitter = sumRollJit / nJit;
            d.GoalJitter = sumGoalJit / nJit;
        }
        return d;
    }

    /// <summary>Instructor parameters that fly the 1.1.0 roll law and ground steering (test hook).</summary>
    public static InstructorParams Legacy110()
    {
        InstructorParams p = new InstructorParams();
        p.Legacy110 = true;
        return p;
    }

    /// <summary>
    /// An aim dragged sideways by the mouse: on average ratePerSec, but delivered in uneven steps per frame like
    /// real mouse input, until dragUntil seconds, then held.
    /// </summary>
    public static Func<float, Vector3> DraggedAim(float ratePerSec, float dragUntil, float elevation)
    {
        int frames = (int)(dragUntil / CalibratedModel.Dt) + 1;
        float[] az = new float[frames + 1];
        System.Random rnd = new System.Random(7);
        for (int k = 1; k <= frames; k++)
        {
            // most frames bring little, some bring a lot (bursty, mean = ratePerSec * dt)
            float u = (float)rnd.NextDouble();
            float step = u < 0.6f ? 0.2f : 2.2f;
            az[k] = az[k - 1] + ratePerSec * CalibratedModel.Dt * step;
        }
        return t =>
        {
            int k = Mathf.Max(0, Mathf.Min(frames, (int)(t / CalibratedModel.Dt)));
            return Dir(az[k], elevation);
        };
    }
}
