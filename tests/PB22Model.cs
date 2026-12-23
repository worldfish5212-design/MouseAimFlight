// A model of the PB-22 Trident as flown in Nuclear Option, calibrated from flight_20261128_081712.csv (1.2.0).
// The fly-by-wire roll channel follows ControlsFilter.FlyByWire.Filter with this aircraft's values from the record
// header (maxRollAngularVel 6, maxRollSpeed 200, cornerSpeed 200, rollTightness 0.3, gLimitPositive 8,
// maxPitchAngularVel 0.5, yawTightness 2). The airframe roll is a least-squares fit of the record below 3 g:
//   d(p)/dt = 1.76 (V/220)^2 aileron(t - 3 steps) - 2.89 (V/220) p      (simulation error 1.8 deg/s rms)
// A heavily damped airframe: ~35 deg/s at full aileron at 220 m/s, where the fly-by-wire nominally asks for
// 172 deg/s per unit stick - the mismatch that left 1.2.0 giving half stick while rolling out at 10 deg/s.
// Above 3 g the record shows yaw/sideslip coupling the fit does not capture; the model ignores it.
using UnityEngine;

internal sealed class PB22Model : CalibratedModel
{
    public const float FbwCorner = 200f, ApCorner = 180f, MaxRollAngVel = 6f, MaxRollSpeed = 200f, RollTightness = 0.3f;
    public const float YawTightness = 2f, GLimit = 8f, MaxPitchRate = 0.5f;
    public const float RollA = 1.76f, RollB = 2.89f, Vref = 220f;
    // the same, referred to the corner speed the mod uses (AircraftParameters.cornerSpeed = 180): what the learner should find
    public static readonly float LearnedA = RollA * (ApCorner / Vref) * (ApCorner / Vref);
    public static readonly float LearnedB = RollB * (ApCorner / Vref);

    private readonly float[] aileronHist = new float[8];
    private readonly float[] rudderHist = new float[8];
    private int hist;

    public PB22Model(float speed, bool ground)
    {
        Speed = speed;
        Ground = ground;
    }

    public override string Name { get { return "PB-22"; } }
    public override float ApCornerSpeed { get { return ApCorner; } }
    public override float RollTightnessValue { get { return RollTightness; } }
    public override float HalfSpan { get { return 11f; } }
    public override float PitchRatePerStick { get { return GLimit * 9.81f / Mathf.Max(Speed, 0.75f * FbwCorner); } }

    public override float FbwQ { get { return Speed * Speed / (FbwCorner * FbwCorner); } }
    public override float FbwRemap { get { return 1f / Mathf.Max(FbwQ, 1f); } }

    public override float RollRatePerStick
    {
        get
        {
            float qr = Speed * Speed / (FbwCorner * FbwCorner);
            return MaxRollAngVel * Mathf.Clamp(qr / MaxRollSpeed, 0.5f, 1f);
        }
    }

    public const float RollTrim = -0.035f; // the fly-by-wire's auto roll trim, its average over the record (fitted)

    public override float FbwRoll(float stick, float rollRate)
    {
        float remap = FbwRemap;
        float loop = RollTightness * (RollRatePerStick * stick - rollRate);
        return Mathf.Clamp(Mathf.Lerp(stick, loop, remap) + RollTrim * remap, -1f, 1f);
    }

    public override void Step(float pitchStick, float rollStick, float yawStick)
    {
        float dt = Dt;
        float aileron = FbwRoll(rollStick, P);
        float rudder = Mathf.Clamp(YawTightness * FbwRemap * (yawStick - R), -1f, 1f);
        LastAileron = aileron;
        aileronHist[hist % aileronHist.Length] = aileron;
        rudderHist[hist % rudderHist.Length] = rudder;
        float aileronDelayed = aileronHist[(hist - 3 + 64) % aileronHist.Length];
        float rudderDelayed = rudderHist[(hist - 3 + 64) % rudderHist.Length];
        hist++;
        if (Ground)
        {
            P = 0f;
            Qr = 0f;
            R += (1.0f * rudderDelayed - 1.2f * R) * dt;
        }
        else
        {
            float vr = Speed / Vref;
            P += (RollA * vr * vr * aileronDelayed - RollB * vr * P) * dt;
            float qCmd = Mathf.Clamp(-pitchStick * GLimit * 9.81f / Mathf.Max(Speed, 0.75f * FbwCorner), -MaxPitchRate, MaxPitchRate);
            Qr += (qCmd - Qr) * Mathf.Min(1f, dt / 0.15f);
            R += (1.0f * rudderDelayed - 0.8f * R) * dt;
        }
        Integrate(dt);
    }
}
