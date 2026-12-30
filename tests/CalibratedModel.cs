// Base of the calibrated aircraft models (F4EModel, PB22Model): body rates, attitude, a flight path that turns
// toward the nose at the recorded speed, and what the mod reads from the game for the instructor (fly-by-wire roll
// values, dynamic pressure, wing span). Physics at 60 Hz like the game.
using MouseAimFlight;
using UnityEngine;

internal abstract class CalibratedModel
{
    public const float Dt = 1f / 60f;

    public float Speed;
    public bool Ground;
    public Quaternion Q = Quaternion.identity;
    public float P, Qr, R;          // body rates: roll right, pitch up, yaw right (rad/s)
    public Vector3 V;
    public float Alt;
    public float LastAileron;       // control-surface roll command of the last step (after the fly-by-wire)
    public float G = 1f;            // load factor of the last step (what the pilot feels)

    public abstract string Name { get; }
    public abstract float ApCornerSpeed { get; }      // AircraftParameters.cornerSpeed (the mod's QRatio)
    public abstract float RollRatePerStick { get; }   // what the mod reads from the fly-by-wire
    public abstract float FbwRemap { get; }
    public abstract float RollTightnessValue { get; }
    public abstract float HalfSpan { get; }
    public float TipUp, TipAhead, OriginHeight;       // where the wing tips are (see AircraftState), for the models that know it
    public abstract float FbwRoll(float stick, float rollRate);
    public abstract void Step(float pitchStick, float rollStick, float yawStick);

    public virtual float QRatio { get { return Speed * Speed / (ApCornerSpeed * ApCornerSpeed); } }
    /// <summary>Dynamic pressure over the one at the fly-by-wire's own corner speed.</summary>
    public virtual float FbwQ { get { return QRatio; } }
    /// <summary>rad/s of pitch rate the game's fly-by-wire asks per unit stick (what the mod works out from its values).</summary>
    public virtual float PitchRatePerStick { get { return 9f * 9.81f / Mathf.Max(Speed, 0.75f * ApCornerSpeed); } }
    /// <summary>With the game's flight assist off: what it asks for with the assist on. 0 = the assist is on.</summary>
    public virtual float PitchRateAssist { get { return 0f; } }
    /// <summary>Models with an atmosphere take the air density from the altitude of the record they fly.</summary>
    public virtual void SetAltitudeForAir(float alt) { }
    /// <summary>s: how fast the flight path follows the nose sideways (the lift's 0.4 s by default).</summary>
    protected virtual float SideForceTime { get { return 0.4f; } }
    /// <summary>m above the ground: the lower of the two wing tips.</summary>
    public float TipHeight
    {
        get
        {
            float right = (Q * new Vector3(HalfSpan, TipUp, TipAhead)).y, left = (Q * new Vector3(-HalfSpan, TipUp, TipAhead)).y;
            return Alt + OriginHeight + Mathf.Min(left, right);
        }
    }

    /// <summary>What the mod knows of them.</summary>
    public void TipsInto(ref AircraftState s)
    {
        s.HalfSpan = HalfSpan;
        s.TipUp = TipUp;
        s.TipAhead = TipAhead;
        s.OriginHeight = OriginHeight;
    }

    public Vector3 AngularVelocityWorld { get { return Q * new Vector3(-Qr, R, -P); } }

    /// <summary>Turns the attitude by the body rates and the flight path toward the nose; gravity bends it down.</summary>
    protected void Integrate(float dt)
    {
        Vector3 wB = new Vector3(-Qr, R, -P);   // x nose-down, y nose-right, z roll-left
        Vector3 w = Q * wB;
        float m = w.magnitude;
        if (m > 1e-7f) Q = Quaternion.Normalize(Quaternion.AngleAxis(m * dt * Mathf.Rad2Deg, w / m) * Q);
        Vector3 nose = Q * Vector3.forward;
        if (Ground)
        {
            V = new Vector3(nose.x, 0f, nose.z).normalized * Speed;
            G = 1f;
            return;
        }
        Vector3 vdir = V.normalized;
        Vector3 perp = nose - vdir * Vector3.Dot(nose, vdir);
        Vector3 lift = perp * (Speed / 0.4f);
        float tSide = SideForceTime;
        if (tSide != 0.4f && tSide > 0f)
        {
            Vector3 right = Q * Vector3.right;
            float side = Vector3.Dot(perp, right);
            lift = (perp - right * side) * (Speed / 0.4f) + right * (side * Speed / tSide);
        }
        G = lift.magnitude / 9.81f;
        Vector3 accel = lift + new Vector3(0f, -9.81f, 0f);
        Vector3 aPerp = accel - vdir * Vector3.Dot(accel, vdir);
        V = (V + aPerp * dt).normalized * Speed;
        Alt += V.y * dt;
    }
}
