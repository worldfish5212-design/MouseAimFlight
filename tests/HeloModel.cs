// A model of the SAH-46 attack helicopter (AttackHelo1) for the helicopter instructor checks.
//   Fly-by-wire: Nuclear Option's HeloControlsFilter.HeloFlyByWire as in the game's code - rate command
//     (stick x maxAngularVel, this aircraft 0.8 / 1.0 / 1.2 rad/s pitch / yaw / roll, the pitch rate limited to
//     gLimit * 9.81 / max(speed, 10)) closed by a PI loop: output = 0.7 x rate error + integral (2 /s).
//   Airframe: cyclic and pedals give angular acceleration after 3 physics steps; roll fitted from
//     flight_20261128_100803.csv above 35 m/s: d(p)/dt = 3.5 cyclic - 1.9 p (the constant roll bias in the record
//     is left out: the fly-by-wire integral trims it away). At speed the fin turns the nose into the airflow
//     (weathervane, ~ V^2) and rolling yaws the nose the other way (adverse yaw: in the record the nose swung
//     against the roll at ~0.1 x the roll rate).
//   Thrust along the rotor axis; a simple "pilot" on the collective holds the starting altitude (the player's job
//   in the game). Quadratic drag, side force on the fuselage.
using System;
using System.Globalization;
using UnityEngine;
using MouseAimFlight;

internal sealed class HeloModel
{
    public const float Dt = 1f / 60f;
    public static readonly Vector3 MaxRates = new Vector3(0.8f, 1f, 1.2f);
    public const float GLimit = 3f, DirectFactor = 0.7f, PFactor = 2f, DFactor = 0.01f;
    public const float RollA = 3.5f, RollB = 1.9f, PitchA = 3.5f, PitchB = 2f, YawA = 3f, YawB = 1.5f;
    public float Weathervane = 1f;    // rad/s^2 of yaw per rad of sideslip at 50 m/s (~ V^2)
    public float AdverseYaw = 0.15f;  // rad/s^2 of yaw per rad/s of roll rate at 50 m/s (~ V)

    public Quaternion Q = Quaternion.identity;
    public Vector3 W;            // local angular velocity: x nose-down, y nose-right, z roll-left (rad/s)
    public Vector3 V;            // world velocity
    public float Alt = 100f, AltHold = 100f;
    public bool Ground;
    private Vector3 comp, errPrev;
    private readonly Vector3[] outHist = new Vector3[8];
    private int hist;

    public Vector3 AngularVelocityWorld { get { return Q * W; } }

    public void Step(float pitch, float roll, float yaw)
    {
        float speed = V.magnitude;
        // HeloFlyByWire.Filter
        float pMax = GLimit * 9.81f / Mathf.Max(speed, 10f);
        Vector3 target = new Vector3(Mathf.Clamp(pitch * MaxRates.x, -pMax, pMax), yaw * MaxRates.y, -roll * MaxRates.z);
        Vector3 err = W - target;
        Vector3 derr = (err - errPrev) / Dt;
        errPrev = err;
        comp = comp - (err * PFactor + derr * DFactor) * Dt;
        comp = new Vector3(Mathf.Clamp(comp.x, -1f, 1f), Mathf.Clamp(comp.y, -1f, 1f), Mathf.Clamp(comp.z, -1f, 1f));
        if (Ground) comp = Vector3.zero;
        Vector3 o = new Vector3(Mathf.Clamp(-err.x * DirectFactor + comp.x, -1f, 1f), Mathf.Clamp(-err.y * DirectFactor + comp.y, -1f, 1f),
                                Mathf.Clamp(-err.z * DirectFactor + comp.z, -1f, 1f));
        // o.x = inputs.pitch (nose down), o.y = inputs.yaw (right), -o.z = inputs.roll (right)
        outHist[hist % outHist.Length] = o;
        Vector3 od = outHist[(hist - 3 + 64) % outHist.Length];
        hist++;
        if (Ground)
        {
            W = Vector3.zero;
            return;
        }
        Vector3 vb0 = Quaternion.Inverse(Q) * V;
        float beta = speed > 5f ? Mathf.Atan2(vb0.x, Mathf.Max(vb0.z, 1f)) : 0f;
        float vs = speed / 50f;
        float pRight = -W.z;
        W.x += (PitchA * od.x - PitchB * W.x) * Dt;
        W.y += (YawA * od.y - YawB * W.y + Weathervane * beta * vs * vs - AdverseYaw * pRight * vs) * Dt;
        W.z += (RollA * od.z - RollB * W.z) * Dt;
        Vector3 w = Q * W;
        float m = w.magnitude;
        if (m > 1e-7f) Q = Quaternion.Normalize(Quaternion.AngleAxis(m * Dt * Mathf.Rad2Deg, w / m) * Q);
        Vector3 up = Q * Vector3.up;
        float aWant = 9.81f + 1.2f * (AltHold - Alt) - 1.8f * V.y;
        float thrust = Mathf.Clamp(aWant / Mathf.Max(up.y, 0.3f), 0f, 25f);
        Vector3 vb = Quaternion.Inverse(Q) * V;
        Vector3 side = Q * new Vector3(-0.6f * vb.x, 0f, 0f);
        Vector3 acc = up * thrust + new Vector3(0f, -9.81f, 0f) - V * (0.0009f * speed) + side;
        V += acc * Dt;
        Alt += V.y * Dt;
    }
}

internal static class HeloTests
{
    public sealed class Result
    {
        public string Name;
        public float FinalHeadingErr, MaxBank, MinPitch = 90f, MaxPitch = -90f, FinalPitch, FinalSpeed, Overshoot, T3 = -1f;
        public float MaxBankLate;   // largest |bank| in the second half of the run (a sustained sway shows here)
        public int BankReversals, YawReversals;
    }

    private static float Heading(Quaternion q)
    {
        Vector3 f = q * Vector3.forward;
        return Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
    }

    private static float Pitch(Quaternion q)
    {
        return Mathf.Asin(Mathf.Clamp((q * Vector3.forward).y, -1f, 1f)) * Mathf.Rad2Deg;
    }

    public static Result Fly(string name, float speed0, float pitch0, Vector3 aim, float duration, HeloParams prm, string trace)
    {
        HeloModel m = new HeloModel();
        m.Q = Quaternion.Euler(-pitch0, 0f, 0f);
        m.V = new Vector3(0f, 0f, speed0);
        HeloInstructor ins = new HeloInstructor();
        Result r = new Result();
        r.Name = name;
        float aimHeading = Mathf.Atan2(aim.x, aim.z) * Mathf.Rad2Deg;
        float prevBankSign = 0f, prevYawSign = 0f;
        bool reached = false;
        int step = 0;
        for (float t = 0f; t < duration; t += HeloModel.Dt)
        {
            AircraftState s = new AircraftState();
            s.Rotation = m.Q;
            s.AngularVelocity = m.AngularVelocityWorld;
            s.Velocity = m.V;
            s.RadarAltitude = m.Alt;
            s.OnGround = m.Ground;
            InstructorOutput o = ins.Step(s, aim, prm, HeloModel.MaxRates, HeloModel.Dt);
            if (name == trace && (step++ % 6) == 0)
                Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                    "  t {0,5:0.00} hdg {1,7:0.0} pitch {2,6:0.0} bank {3,6:0.0} spd {4,5:0.0} | P {5,5:0.00} R {6,5:0.00} Y {7,5:0.00}",
                    t, Heading(m.Q), Pitch(m.Q), Instructor.Bank(m.Q) * Mathf.Rad2Deg, m.V.magnitude, o.Pitch, o.Roll, o.Yaw));
            m.Step(o.Pitch, o.Roll, o.Yaw);
            float bank = Instructor.Bank(m.Q) * Mathf.Rad2Deg;
            float herr = Mathf.Abs(Mathf.DeltaAngle(Heading(m.Q), aimHeading));
            if (!reached && herr < 3f) { reached = true; r.T3 = t; }
            if (reached) r.Overshoot = Mathf.Max(r.Overshoot, herr);
            r.MaxBank = Mathf.Max(r.MaxBank, Mathf.Abs(bank));
            if (t > duration / 2f) r.MaxBankLate = Mathf.Max(r.MaxBankLate, Mathf.Abs(bank));
            float pitch = Pitch(m.Q);
            r.MinPitch = Mathf.Min(r.MinPitch, pitch);
            r.MaxPitch = Mathf.Max(r.MaxPitch, pitch);
            float bs = Mathf.Abs(o.Roll) > 0.2f ? Mathf.Sign(o.Roll) : 0f;
            if (bs != 0f && prevBankSign != 0f && bs != prevBankSign) r.BankReversals++;
            if (bs != 0f) prevBankSign = bs;
            float ys = Mathf.Abs(o.Yaw) > 0.2f ? Mathf.Sign(o.Yaw) : 0f;
            if (ys != 0f && prevYawSign != 0f && ys != prevYawSign) r.YawReversals++;
            if (ys != 0f) prevYawSign = ys;
        }
        r.FinalHeadingErr = Mathf.Abs(Mathf.DeltaAngle(Heading(m.Q), aimHeading));
        r.FinalPitch = Pitch(m.Q);
        r.FinalSpeed = m.V.magnitude;
        return r;
    }

    public static InstructorOutput FirstStep(Quaternion q, Vector3 vel, Vector3 aim, HeloParams prm, bool ground)
    {
        AircraftState s = new AircraftState();
        s.Rotation = q;
        s.Velocity = vel;
        s.RadarAltitude = ground ? 0f : 100f;
        s.OnGround = ground;
        return new HeloInstructor().Step(s, aim, prm, HeloModel.MaxRates, HeloModel.Dt);
    }
}
