// A model of the F-4E Phantom II (modded aircraft) as flown in Nuclear Option, calibrated from the flight record
// flight_20261127_175829.csv (MouseAimFlight 1.1.0). The fly-by-wire roll and yaw channels follow
// ControlsFilter.FlyByWire.Filter from the game's code with this aircraft's parameters (from the record header);
// the airframe responses are least-squares fits of that record:
//   roll   d(p)/dt = A(V) * aileron(t - 5 steps),  A ~ 5 * (V / 180)^2 rad/s^2, almost no damping
//   pitch  fast and well damped (1 step delay)  -> modelled as a g-command with a short lag
//   yaw    on the ground d(r)/dt = 1.3 * rudder(t - 3 steps) - 1.4 * r   (fly-by-wire yaw loop active on the ground)
using System;
using UnityEngine;

internal sealed class F4EModel : CalibratedModel
{
    public const float FbwCorner = 160f, ApCorner = 180f, MaxRollAngVel = 6f, MaxRollSpeed = 300f, RollTightness = 0.75f;
    public const float YawTightness = 4f, GLimit = 9f;

    private readonly float[] aileronHist = new float[8];
    private readonly float[] rudderHist = new float[8];
    private int hist;

    public F4EModel(float speed, bool ground)
    {
        Speed = speed;
        Ground = ground;
    }

    public override string Name { get { return "F-4E"; } }
    public override float ApCornerSpeed { get { return ApCorner; } }
    public override float RollTightnessValue { get { return RollTightness; } }
    public override float HalfSpan { get { return 5.9f; } }
    public override float PitchRatePerStick { get { return GLimit * 9.81f / Mathf.Max(Speed, 0.75f * FbwCorner); } }

    public override float FbwQ { get { return Speed * Speed / (FbwCorner * FbwCorner); } }
    public override float FbwRemap { get { return 1f / Mathf.Max(FbwQ, 1f); } }

    /// <summary>Roll rate per unit stick asked by the fly-by-wire (what the mod reads from the game).</summary>
    public override float RollRatePerStick
    {
        get
        {
            float qr = Speed * Speed / (FbwCorner * FbwCorner);
            return MaxRollAngVel * Mathf.Clamp(qr / MaxRollSpeed, 0.5f, 1f);
        }
    }

    /// <summary>FlyByWire.Filter, roll part (roll trim left out).</summary>
    public override float FbwRoll(float stick, float rollRate)
    {
        float remap = FbwRemap;
        float loop = RollTightness * (RollRatePerStick * stick - rollRate);
        return Mathf.Clamp(Mathf.Lerp(stick, loop, remap), -1f, 1f);
    }

    /// <summary>FlyByWire.Filter, yaw part (no weathervaning on this aircraft).</summary>
    public float FbwYaw(float stick, float yawRate)
    {
        return Mathf.Clamp(YawTightness * FbwRemap * (stick - yawRate), -1f, 1f);
    }

    public float RollAuthority { get { return 5f * (Speed / ApCorner) * (Speed / ApCorner); } }

    public override void Step(float pitchStick, float rollStick, float yawStick)
    {
        float dt = Dt;
        float aileron = FbwRoll(rollStick, P);
        float rudder = FbwYaw(yawStick, R);
        LastAileron = aileron;
        aileronHist[hist % aileronHist.Length] = aileron;
        rudderHist[hist % rudderHist.Length] = rudder;
        float aileronDelayed = aileronHist[(hist - 5 + 64) % aileronHist.Length];
        float rudderDelayed = rudderHist[(hist - 3 + 64) % rudderHist.Length];
        hist++;
        if (Ground)
        {
            P = 0f;
            Qr = 0f;
            R += (1.3f * rudderDelayed - 1.4f * R) * dt;
        }
        else
        {
            P += (RollAuthority * aileronDelayed - 0.05f * P) * dt;
            float qCmd = -pitchStick * GLimit * 9.81f / Mathf.Max(Speed, 0.75f * FbwCorner);
            Qr += (qCmd - Qr) * Mathf.Min(1f, dt / 0.1f);
            R += (1.5f * rudderDelayed - 0.5f * R) * dt;
        }
        Integrate(dt);
    }
}
