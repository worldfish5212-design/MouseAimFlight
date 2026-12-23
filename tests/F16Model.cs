// A model of the F-16M King Viper (modded aircraft) as flown in Nuclear Option, from flight_20261128_120046.csv
// (MouseAimFlight 1.3.1). Fly-by-wire roll and yaw as in ControlsFilter.FlyByWire.Filter with this aircraft's
// values from the record header (maxRollAngularVel 4, maxRollSpeed 210, cornerSpeed 175, rollTightness 0.45,
// gLimitPositive 9, yawTightness 2.5); airframe roll as the mod learned it in that flight: d(p)/dt = 4.52 (V/170)^2
// aileron(t - 5 steps), no aerodynamic damping (an integrator, like the F-4E).
using UnityEngine;

internal sealed class F16Model : CalibratedModel
{
    public const float FbwCorner = 175f, ApCorner = 170f, MaxRollAngVel = 4f, MaxRollSpeed = 210f, RollTightness = 0.45f;
    public const float YawTightness = 2.5f, GLimit = 9f, RollA = 4.52f;

    private readonly float[] aileronHist = new float[8];
    private readonly float[] rudderHist = new float[8];
    private readonly float[] elevHist = new float[8];
    private int hist;
    // Fly-by-wire pitch loop as in ControlsFilter.FlyByWire.Filter: PID on the pitch-rate error drives the stabilator
    // through an integrator limited to 2 /s (pitchAdjuster). Airframe pitch from flight_20261128_124110.csv:
    // d(q)/dt = Md (V/270)^2 stab(t-2) - Mq q + Ma alpha, slightly unstable in alpha (relaxed stability).
    public const float PFactor = 12f, DFactor = 1.6f, IFactor = 0.01f;
    public float Md = 14f, Mq = 2.5f; // stabilator power (1/s^2) and pitch damping (1/s), at 270 m/s
    public float Ma = 4f;           // 1/s^2 per rad of AoA (> 0: unstable), at 270 m/s, ~ (V/270)^2
    // flight_20261128_150542.csv, the pitch bob at 232 m/s (259-262 s, R2 0.976): q' = -15.4 stab(t-2) - 1.2 q - 1.75 aoa,
    // i.e. at 270 m/s Md 20.9, Mq 1.4, Ma -2.4: more stabilator power and less damping than the 124110 cruise fit.
    public void UseBobFit() { Md = 20.9f; Mq = 1.4f; Ma = -2.4f; }
    public bool SimplePitch;        // the older first-order pitch response (0.1 s lag)
    private float fbwI, fbwPrev, stab;
    public float LastStab;
    // Optional lateral-directional coupling, least squares on flight_20261128_124110.csv at 379 m/s (244.5-250.8 s,
    // surfaces through a 0.08 s lag, R2 0.995 / 0.976):
    //   r' += (V/379)^2 (6.8 rudder + 3.1 aileron + 49.5 slip) + (V/379)(3.8 r - 0.6 p)
    //   p' += (V/379)^2 (-98 slip + 20.7 rudder) + (V/379) 14.5 r
    // and a weak side force (the slip decays at ~0.6 /s). The roll surfaces yaw the aircraft hard at high speed.
    public bool Lateral;
    public float Nda = 3.1f, Ndr = 6.8f, Nb = 49.5f, Nr = 3.8f, Np = -0.6f, Lb = -98f, Ldr = 20.7f, Lr = 14.5f;
    private float ailLag, rudLag;
    protected override float SideForceTime { get { return Lateral ? 1.6f : 0.4f; } }

    public F16Model(float speed, bool ground)
    {
        Speed = speed;
        Ground = ground;
    }

    public override string Name { get { return "F-16"; } }
    public override float ApCornerSpeed { get { return ApCorner; } }
    public override float RollTightnessValue { get { return RollTightness; } }
    public override float HalfSpan { get { return 4.9f; } }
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

    public override float FbwRoll(float stick, float rollRate)
    {
        float remap = FbwRemap;
        float loop = RollTightness * (RollRatePerStick * stick - rollRate);
        return Mathf.Clamp(Mathf.Lerp(stick, loop, remap), -1f, 1f);
    }

    public override void Step(float pitchStick, float rollStick, float yawStick)
    {
        float dt = Dt;
        float aileron = FbwRoll(rollStick, P);
        float rudder = Mathf.Clamp(YawTightness * FbwRemap * (yawStick - R), -1f, 1f);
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
            float vr = Speed / ApCorner;
            P += (RollA * vr * vr * aileronDelayed - 0.05f * P) * dt;
            float target = pitchStick * GLimit * 9.81f / Mathf.Max(Speed, 0.75f * FbwCorner); // nose-down rate wanted
            if (SimplePitch)
            {
                Qr += (-target - Qr) * Mathf.Min(1f, dt / 0.1f);
            }
            else
            {
                float err = Mathf.Clamp(-Qr - target, -0.25f, 0.25f);    // local x rate (nose down) minus target
                fbwI = Mathf.Clamp(fbwI + err * dt, -0.2f, 0.2f);
                float d = (err - fbwPrev) / dt;
                fbwPrev = err;
                float u = -(err * PFactor + fbwI * IFactor + d * DFactor) * FbwRemap;
                stab = Mathf.Clamp(stab + Mathf.Clamp(u, -2f, 2f) * dt, -1f, 1f);
                elevHist[hist % elevHist.Length] = stab;
                float stabDelayed = elevHist[(hist - 2 + 64) % elevHist.Length];
                float vp = Speed / 270f;
                Vector3 vb = Quaternion.Inverse(Q) * V;
                float alpha = vb.sqrMagnitude > 1f ? Mathf.Atan2(-vb.y, vb.z) : 0f;
                Qr += (-Md * vp * vp * stabDelayed - Mq * vp * Qr + Ma * vp * vp * alpha) * dt;
                LastStab = stab;
            }
            if (Lateral)
            {
                float vl = Speed / 379f;
                float lag = 1f - Mathf.Exp(-dt / 0.08f);
                ailLag += (aileronHist[(hist - 2 + 64) % aileronHist.Length] - ailLag) * lag;
                rudLag += (rudderHist[(hist - 2 + 64) % rudderHist.Length] - rudLag) * lag;
                Vector3 vbl = Quaternion.Inverse(Q) * V;
                float beta = vbl.sqrMagnitude > 1f ? Mathf.Atan2(vbl.x, vbl.z) : 0f;   // + = moving right of the nose
                float r0 = R;
                R += (vl * vl * (Ndr * rudLag + Nda * ailLag + Nb * beta) + vl * (Nr * R + Np * P)) * dt;
                P += (vl * vl * (Lb * beta + Ldr * rudLag) + vl * Lr * r0) * dt;
            }
            else R += (1.5f * rudderDelayed - 0.5f * R) * dt;
        }
        Integrate(dt);
    }
}
