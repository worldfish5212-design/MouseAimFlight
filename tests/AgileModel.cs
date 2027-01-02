// A model of an agile fly-by-wire fighter at altitude, fitted to the FS-20 records of 2026-12-01
// (flight_20261201_182321 / 182443 / 183643.csv, MouseAimFlight 1.3.4). Unlike the other models here it has a real
// lift curve and a flight path that lags the nose by the angle of attack, because that is what these records are about:
//   lift    load factor per kPa of dynamic pressure: 0.0235 /deg from 1.5 deg, flat at 0.305 from 17 deg on
//           (the lift stops growing at ~15 deg; the fly-by-wire's own limit of 25 deg lies far past the knee)
//   pitch   the game's fly-by-wire (ControlsFilter.FlyByWire.Filter): PID on the pitch-rate error drives the elevator
//           through an integrator limited to 2 /s; its angle-of-attack limiter only below corner-speed dynamic
//           pressure, and soft. With the flight assist off and up to 1.2 times that pressure the stick asks for a share of
//           maxPitchAngularVel instead, without that limiter (a second to change over). Airframe, least squares at 250 m/s / 9 km (16 kPa):
//           q' = -Md(alpha) elev(t-2) - Mq q + M(alpha), Md 7.8 below 15 deg falling to 3.2 at 30 deg, Mq 0.3,
//           M(alpha) restoring up to ~21 deg and flat beyond
//   roll    as the mod learned it: p' = A q aileron(t-3) - B sqrt(q) p (A 7.2, B 0.4), fly-by-wire roll channel with its trim:
//           that adds up what the roll rate is short of the asked one, but only while the nose hardly moves, and stays in a turn
//   yaw     weathervane fitted to the sideslip swing of 182443.csv (period ~3.6 s at 15 kPa)
// Rolling about the body axis turns angle of attack into sideslip, as in the game.
using MouseAimFlight;
using UnityEngine;

internal sealed class AgileModel : CalibratedModel
{
    public float FbwCorner = 155f, ApCorner = 180f, MaxRollAngVel = 5f, MaxRollSpeed = 300f, RollTightness = 0.5f;
    public float YawTightness = 1f, GLimit = 9f, PFactor = 8f, DFactor = 1f, IFactor = 0.01f, AlphaLimiter = 25f, AlphaStrength = 0.08f;
    public float RollA = 7.2f, RollB = 0.4f;
    public float TrimRate = 0.05f, TrimLimit = 1f, RollTrim;     // 1/s; -1..1
    public bool AileronsStall;              // as on the T/A-30
    public float OneSided;                  // rad/s^2 per g: a load on one side rolls it to the right (one of a pair of missiles gone from an F-16M: 0.3 to 0.65)
    private float pull = 1f;                // g along the lift
    public float Rho = 0.45f;               // kg/m^3 (9.3 km)
    public float LiftSlope = 0.0235f, LiftZero = 1.5f, LiftKnee = 12f, LiftTop = 17f; // g per deg per kPa; deg
    public float PitchPower = 7.8f;         // rad/s^2 per unit elevator at 16 kPa, below 15 deg of angle of attack
    public float PitchDamp = 0.3f, PitchStiffness = 1f; // the latter a factor on the restoring moment below
    public float[] ElevatorResponse;        // instead of PitchPower: what the elevator does now, one step later, two steps later ...
    public float AileronSpeed;              // 1/s: how often the ailerons could turn from neutral to a stop in a second (0 = they follow their command at once)
    public int AileronSteps = 3;            // steps until they act
    private float aileronAt;
    public Airframe Parts;                  // instead of everything the air does in this model
    public float Nb = 3f, Nr = 0.8f, Ndr = 2f, Lb = -4f, SideSlope = 3f; // at 15 kPa; side force m/s^2 per rad per kPa
    public float RollLeft = 1f;             // share of RollA and RollB that is left from 20 deg of angle of attack on, where the wing has stalled (all of it up to 10 deg)
    public float Lr, Np, Ldr;               // at 15 kPa: what yawing does to the roll, rolling to the yaw (1/s), and the rudder to the roll (rad/s^2)
    public float Span;                      // half of it (tests/BankLimitTests.cs has the wing tips of all aircraft)
    public bool DirectControls;             // no fly-by-wire filter at all (an aircraft whose controls another mod owns)
    public bool DirectRollYaw;              // ... or only roll and yaw go straight to the surfaces (as recorded on a KR-67 with its own flight-control mod)
    public float PitchStickLag;             // s: a flight-control system that follows the pitch stick slowly (0 = none)
    private float stickLagged;
    public bool Assist = true;              // the game's flight assist
    public float MaxPitchAngVel = 0.7f;     // rad/s at full stick without it
    private float limited = -1f;            // how much of the change-over is done, 1 = as with the assist
    private bool wasOff;
    public bool SeesChange = true;          // the instructor is told that it lasts, in this direction too

    private readonly float[] aileronHist = new float[8], elevHist = new float[8], rudderHist = new float[8];
    private int hist;
    private float fbwI, fbwPrev, elev;
    public float LastElevator, Alpha, Beta;

    public AgileModel(float speed, bool ground)
    {
        Speed = speed;
        Ground = ground;
        SetTips(4.65f, -0.27f, -4.08f, 2.3f);
    }

    public void SetTips(float side, float up, float ahead, float origin)
    {
        Span = side;
        TipUp = up;
        TipAhead = ahead;
        OriginHeight = origin;
    }

    /// <summary>Air density of the game against altitude, fitted to the fly-by-wire values in the records.</summary>
    public static float Density(float alt)
    {
        return 1.225f * Mathf.Exp(-8.0433e-5f * alt - 2.8704e-9f * alt * alt);
    }

    public override string Name { get { return "FS-20"; } }
    public override float ApCornerSpeed { get { return ApCorner; } }
    public override float RollTightnessValue { get { return RollTightness; } }
    public override float HalfSpan { get { return Span; } }
    public override float QRatio { get { return Speed * Speed * Rho / (ApCorner * ApCorner * 1.225f); } }
    public override float FbwQ { get { return Speed * Speed * Rho / (FbwCorner * FbwCorner * 1.225f); } }
    public float QBar { get { return 0.5f * Rho * Speed * Speed / 1000f; } }   // kPa
    public override float FbwRemap { get { return DirectControls || DirectRollYaw ? 0f : 1f / Mathf.Max(FbwQ, 1f); } }
    public override float RollRatePerStick { get { return MaxRollAngVel * Mathf.Clamp(FbwQ / MaxRollSpeed, 0.5f, 1f); } }

    public override float PitchRatePerStick
    {
        get
        {
            return Unassisted ? FbwRatePerStick : RateWithAssist;
        }
    }

    private float RateWithAssist
    {
        get
        {
            float q = GLimit * 9.81f / Mathf.Max(Speed, 0.75f * FbwCorner);
            return FbwQ < 1f ? q * Mathf.Clamp(FbwQ, 0.3f, 1f) : q;
        }
    }

    public override float PitchRateAssist { get { return Unassisted ? RateWithAssist : 0f; } }

    /// <summary>The assist is off, or has been and the fly-by-wire is still changing over (as MouseAimController.BuildState has it).</summary>
    private bool Unassisted { get { return Instructor.StillUnassisted(Assist, SeesChange && wasOff, NextLimited, limited, true); } }

    /// <summary>A new aircraft: the fly-by-wire starts as if the assist had been off, and changes over as soon as it runs.</summary>
    public void Spawned()
    {
        limited = 0f;
        wasOff = true;
    }

    /// <summary>Share of the pitch rate with the assist in what the fly-by-wire asks for in the next step.</summary>
    private float NextLimited
    {
        get
        {
            float want = Assist || FbwQ > 1.2f ? 1f : 0f;
            return limited < 0f ? want : Mathf.Lerp(limited, want, Dt);
        }
    }

    /// <summary>rad/s of pitch rate per unit stick the fly-by-wire asks for in the next step.</summary>
    public float FbwRatePerStick { get { return Mathf.Lerp(MaxPitchAngVel, RateWithAssist, NextLimited); } }

    public override void SetAltitudeForAir(float alt) { Rho = Density(alt); }

    public override float FbwRoll(float stick, float rollRate)
    {
        if (DirectControls || DirectRollYaw) return Mathf.Clamp(stick, -1f, 1f);
        float remap = FbwRemap;
        float loop = RollTightness * (RollRatePerStick * stick - rollRate);
        return Mathf.Clamp(Mathf.Lerp(stick, loop, remap) + RollTrim * remap, -1f, 1f);
    }

    /// <summary>Load factor per kPa of dynamic pressure at an angle of attack (deg).</summary>
    public float LiftPerKPa(float alphaDeg)
    {
        float top = LiftSlope * (LiftKnee - LiftZero) + 0.5f * LiftSlope * (LiftTop - LiftKnee); // parabola joins with the slope
        float a = Mathf.Abs(alphaDeg - LiftZero), sign = alphaDeg >= LiftZero ? 1f : -1f;
        float knee = LiftKnee - LiftZero, end = LiftTop - LiftZero;
        if (a <= knee) return sign * LiftSlope * a;
        if (a >= end) return sign * top;
        float c = 0.5f * LiftSlope / (end - knee);
        return sign * (top - c * (end - a) * (end - a));
    }

    private static float Table(float x, float[] xs, float[] ys)
    {
        if (x <= xs[0]) return ys[0];
        for (int i = 1; i < xs.Length; i++)
            if (x <= xs[i]) return Mathf.Lerp(ys[i - 1], ys[i], (x - xs[i - 1]) / (xs[i] - xs[i - 1]));
        return ys[ys.Length - 1];
    }

    private static readonly float[] MaX = { -20f, -10f, 0f, 8.5f, 15f, 21f, 30f, 45f };
    private static readonly float[] MaY = { 1.2f, 0.7f, 0.1f, -0.44f, -0.84f, -1.35f, -1.47f, -1.3f };   // rad/s^2 at 16 kPa
    private static readonly float[] StallX = { 0f, 0.125f, 0.25f, 0.5f, 0.75f, 1f };
    private static readonly float[] StallY = { 0f, 0.125f, 0.238f, 0.378f, 0.313f, 0.331f };                // from the T/A-30's airfoils in the game
    private static readonly float[] MdX = { 0f, 15f, 21f, 30f };
    private static readonly float[] MdY = { 1f, 1f, 0.72f, 0.41f };                                     // share of PitchPower

    public override void Step(float pitchStick, float rollStick, float yawStick)
    {
        float dt = Dt;
        Vector3 vb = Quaternion.Inverse(Q) * V;
        Alpha = vb.sqrMagnitude > 1f ? Mathf.Atan2(-vb.y, vb.z) * Mathf.Rad2Deg : 0f;
        Beta = vb.sqrMagnitude > 1f ? Mathf.Atan2(vb.x, vb.z) * Mathf.Rad2Deg : 0f;
        float qf = FbwQ, remap = 1f / Mathf.Max(qf, 1f), kq = QBar / 16f, ky = QBar / 15f;
        if (PitchStickLag > 0f)
        {
            stickLagged += (pitchStick - stickLagged) * (1f - Mathf.Exp(-dt / PitchStickLag));
            pitchStick = stickLagged;
        }

        // fly-by-wire, as ControlsFilter.FlyByWire.Filter
        float aileron, rudder;
        if (DirectControls)
        {
            aileron = Mathf.Clamp(rollStick, -1f, 1f);
            rudder = Mathf.Clamp(yawStick, -1f, 1f);
            elev = Mathf.Clamp(pitchStick, -1f, 1f);
        }
        else
        {
            if (!DirectRollYaw && !Ground && Mathf.Abs(Qr) < 0.1f)
            {
                float most = Mathf.Min(0.1f, TrimRate * dt);
                RollTrim = Mathf.Clamp(RollTrim + Mathf.Clamp(RollRatePerStick * rollStick - P, -most, most), -TrimLimit, TrimLimit);
            }
            aileron = FbwRoll(rollStick, P);
            rudder = DirectRollYaw ? Mathf.Clamp(yawStick, -1f, 1f) : Mathf.Clamp(YawTightness * remap * (yawStick - R), -1f, 1f);
            float target = pitchStick * GLimit * 9.81f / Mathf.Max(Speed, 0.75f * FbwCorner); // nose-down rate wanted
            if (qf < 1f)
            {
                target *= Mathf.Clamp(qf, 0.3f, 1f);
                float aFbw = -Alpha;   // the game measures it nose-down positive
                if (Mathf.Abs(aFbw) > AlphaLimiter && Mathf.Sign(aFbw) == Mathf.Sign(target))
                    target *= 1f - Mathf.Clamp(Mathf.Abs(aFbw) - AlphaLimiter, 0f, 10f) * AlphaStrength;
            }
            wasOff = Unassisted;
            limited = NextLimited;
            target = Mathf.Lerp(pitchStick * MaxPitchAngVel, target, limited);
            float err = Mathf.Clamp(-Qr - target, -0.25f, 0.25f);
            fbwI = Mathf.Clamp(fbwI + err * dt, -0.2f, 0.2f);
            float d = (err - fbwPrev) / dt;
            fbwPrev = err;
            float u = -(err * PFactor + fbwI * IFactor + d * DFactor) * remap;
            elev = Mathf.Clamp(elev + Mathf.Clamp(u, -2f, 2f) * dt, -1f, 1f);
        }
        LastAileron = aileron;
        LastElevator = elev;
        aileronAt = AileronSpeed > 0f ? aileronAt + Mathf.Clamp(aileron - aileronAt, -AileronSpeed * dt, AileronSpeed * dt) : aileron;
        aileronHist[hist % 8] = aileronAt; elevHist[hist % 8] = elev; rudderHist[hist % 8] = rudder;
        float ailD = aileronHist[(hist - AileronSteps + 64) % 8], elevD = elevHist[(hist - 2 + 64) % 8], rudD = rudderHist[(hist - 3 + 64) % 8];
        float tail = -PitchPower * Table(Mathf.Abs(Alpha), MdX, MdY) * kq * elevD;
        if (ElevatorResponse != null)
        {
            float sum = 0f;
            for (int j = 0; j < ElevatorResponse.Length; j++) sum += ElevatorResponse[j] * elevHist[(hist - j + 64) % 8];
            tail = -sum * Table(Mathf.Abs(Alpha), MdX, MdY) * kq;
        }
        hist++;

        if (Ground)
        {
            P = 0f; Qr = 0f;
            R += (1.3f * rudD - 1.4f * R) * dt;
            Integrate(dt);
            return;
        }
        float qr = QRatio, betaRad = Beta * Mathf.Deg2Rad;
        Vector3 turn = Vector3.zero, push = Vector3.zero;
        if (Parts != null)
        {
            Parts.Step(vb, new Vector3(-Qr, R, -P), Rho, elevHist[(hist - 2 + 64) % 8], aileronHist[(hist - 2 + 64) % 8], rudderHist[(hist - 2 + 64) % 8], dt, out turn, out push);
            Qr -= turn.x * dt;
            P -= turn.z * dt;
            R += turn.y * dt;
        }
        else
        {
            Qr += (tail - PitchDamp * kq * Qr + PitchStiffness * Table(Alpha, MaX, MaY) * kq) * dt;
            if (AileronsStall) ailD = Mathf.Sign(ailD) * Table(Mathf.Abs(ailD), StallX, StallY);
            float p = P, r = R, left = Mathf.Lerp(1f, RollLeft, (Mathf.Abs(Alpha) - 10f) / 10f);
            P += (left * (RollA * qr * ailD - RollB * Mathf.Sqrt(qr) * p) + Lb * ky * betaRad + Lr * Mathf.Sqrt(ky) * r + Ldr * ky * rudD) * dt;
            R += (Nb * ky * betaRad - Nr * Mathf.Sqrt(ky) * r + Np * Mathf.Sqrt(ky) * p + Ndr * ky * rudD) * dt;
        }

        P += OneSided * pull * dt;

        // attitude
        Vector3 w = Q * new Vector3(-Qr, R, -P);
        float m = w.magnitude;
        if (m > 1e-7f) Q = Quaternion.Normalize(Quaternion.AngleAxis(m * dt * Mathf.Rad2Deg, w / m) * Q);

        // flight path: lift in the plane of symmetry, side force against the sideslip, gravity
        Vector3 vdir = V.normalized, upB = Q * Vector3.up, rightB = Q * Vector3.right;
        Vector3 liftDir = upB - vdir * Vector3.Dot(upB, vdir);
        Vector3 sideDir = rightB - vdir * Vector3.Dot(rightB, vdir);
        float lift = 9.81f * QBar * LiftPerKPa(Alpha);
        float side = -SideSlope * QBar * betaRad;
        Vector3 aero = (liftDir.sqrMagnitude > 1e-8f ? liftDir.normalized * lift : Vector3.zero) + (sideDir.sqrMagnitude > 1e-8f ? sideDir.normalized * side : Vector3.zero);
        if (Parts != null) aero = Q * push;
        G = aero.magnitude / 9.81f;
        pull = Vector3.Dot(aero, upB) / 9.81f;
        Vector3 accel = aero + new Vector3(0f, -9.81f, 0f);
        Vector3 aPerp = accel - vdir * Vector3.Dot(accel, vdir);
        V = (V + aPerp * dt).normalized * Speed;
        Alt += V.y * dt;
    }
}

/// <summary>
/// What the mod learns in flight of how an aircraft rolls, from nothing (MouseAimController.UpdateRollLearner). How quickly the
/// ailerons turn is given to it; that the mod finds this in the game is checked there (tests/ingame, AileronsKnown).
/// </summary>
internal sealed class RollMemory
{
    private readonly RollLearner commands = new RollLearner();
    private readonly AileronLearner ailerons = new AileronLearner();
    private readonly float[] command = new float[4], rate = new float[3];
    private int steps;

    /// <param name="power">what it learns of the ailerons' power is wrong by this factor, and damping of the damping</param>
    /// <param name="prm">the law it is for: with the older ones the mod learned in another way, too</param>
    public RollMemory(AgileModel m, InstructorParams prm, float power = 1f, float damping = 1f)
    {
        if (prm.Legacy154) ailerons.AsIn154();
        ailerons.Speed = m.Parts != null ? m.Parts.AileronSpeed : m.AileronSpeed;
        ailerons.WrongA = power;
        ailerons.WrongB = damping;
    }

    /// <summary>Of the ailerons, as far as it knows (0: not yet).</summary>
    public float Power { get { return ailerons.Valid ? ailerons.A : 0f; } }

    public void Into(ref AircraftState s, AgileModel m)
    {
        float q = m.QRatio;
        s.RollAuthority = commands.Valid ? commands.A : 0f;
        s.RollDamping = commands.Valid ? commands.B * Mathf.Sqrt(q) : 0f;
        s.RollRateEff = commands.Valid ? RollLearner.SteadyRatePerStick(commands.A, commands.B, q, true, m.FbwRemap, m.RollTightnessValue, m.RollRatePerStick) : 0f;
        s.AileronPower = ailerons.Valid ? ailerons.A : 0f;
        s.AileronDamping = ailerons.Valid ? ailerons.B * Mathf.Sqrt(q) : 0f;
        s.AileronSpeed = ailerons.Speed;
        s.RollPush = ailerons.Push;
        s.RollTrim = m.RollTrim * m.FbwRemap;
    }

    /// <summary>After every step of the model.</summary>
    public void Add(AgileModel m)
    {
        System.Array.Copy(command, 0, command, 1, 3);
        System.Array.Copy(rate, 0, rate, 1, 2);
        command[0] = m.LastAileron;
        rate[0] = m.P;
        ailerons.Turn(command[0], CalibratedModel.Dt);
        if (++steps < 4) return;
        bool learn = m.G <= 3.5f;
        float accel = (rate[0] - rate[2]) / (2f * CalibratedModel.Dt);
        if (learn) commands.Add(command[3], rate[1], accel, m.QRatio, CalibratedModel.Dt);
        ailerons.Add(rate[1], accel, m.QRatio, m.Alpha, CalibratedModel.Dt, learn);
    }
}
