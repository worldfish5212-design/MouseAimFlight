// An aircraft put together the way the game does it: every part with a wing area gets lift and drag from the airflow where it is,
// from the chart the game keeps for its airfoil (NuclearOption.Jobs.AeroJob_Math), and the control surfaces turn at the speed of
// their servos (ControlSurfaceJob_Math). The numbers were read from the game, in flight.
using UnityEngine;

internal sealed class Airframe
{
    // mass, inertia (pitch, yaw, roll, product of the last two), and how much further up and back the centre of mass is, m
    private static readonly float[][] Loads =
    {
        new[] { 12530f, 75400f, 109900f, 40600f, 2360f, 0f, 0f },               // the aircraft's own loadout, 70 % fuel
        new[] { 8765f, 69200f, 78700f, 14460f, 2740f, 0.018f, 0.163f },         // no weapons, 15 % fuel
        new[] { 18784f, 102300f, 156300f, 64000f, 3120f, -0.056f, -0.146f }     // the heaviest weapons, full tanks
    };
    internal static readonly string[] LoadNames = { "own loadout", "light", "heavy" };

    /// <summary>
    /// The modded F-16M King Viper in game 0.35. Along its flight records this gives the pitch, roll and yaw accelerations and the
    /// g that were measured, the roll within a few percent when it is light. Its ailerons take 0.7 s from stop to stop.
    /// </summary>
    public static Airframe KingViper(int load)
    {
        return new Airframe(Loads[load], new[,]
        {
            // area drag | right, up, ahead of the centre of mass | hinge to centre of lift | attitude (quaternion) | deg for pitch, roll, yaw; deg/s | airflow channelling
            { 6f,    0.6f,  2.515f, -0.215f, 0.06f, 0f, 0f, 0f,     0f, 0f, 0f, 1f,                     0f, 0f, 0f, 0f,       0f },     // wing
            { 3f,    0.18f, 4.45f,   0f,    -0.77f, 0f, 0f, 0.1f,   0f, 0f, 0f, 1f,                     0f, 0f, 0f, 0f,       0f },     // its tip
            { 2f,    0f,    2.34f,   0.095f, -1.63f, 0f, 0f, -0.25f, 0f, 0.0816f, 0f, 0.9967f,          0f, 12f, 0f, 90f,     0f },     // flap
            { 1.5f,  0f,    4.1f,    0.09f, -1.83f, 1f, 0f, -0.25f, -0.0157f, 0.0816f, 0f, 0.9965f,     0f, 30f, 0f, 90f,     0f },     // aileron
            { 1.5f,  0.1f,  1.25f,   0.15f,  1.08f, 0f, 0f, 0f,     0f, 0f, 0f, 1f,                     0f, 0f, 0f, 0f,       0f },     // wing root
            { 3.6f,  0.1f,  0.9f,    0.17f,  3.29f, 0f, 0f, 0f,     0f, 0f, 0f, 1f,                     0f, 0f, 0f, 0f,       0f },     // leading-edge extension
            { 0.5f,  0.01f, 0.58f,  -0.93f, -2.23f, 0f, 0f, 0f,     0f, 0f, -0.5183f, 0.8552f,          0f, 0f, 0f, 0f,       0f },     // ventral fin
            { 3.9f,  0.2f,  1.93f,  -0.17f, -5.11f, 1f, 0f, 0.4f,   0f, 0f, -0.1046f, 0.9945f,          -30f, 10f, 0f, 70f,   0.1f },   // elevator
            { 3.35f, 0.25f, 0f,      0.41f,  4.93f, 0f, 0f, 0f,     0f, 0f, 0f, 1f,                     0f, 0f, 0f, 0f,       0f },     // cockpit
            { 3f,    1f,    0f,      0.34f,  1.04f, 0f, 0f, 0f,     0f, 0f, 0f, 1f,                     0f, 0f, 0f, 0f,       0f },     // fuselage
            { 5f,    0.22f, 0f,      2.33f, -4.77f, 0f, 0f, 0f,     0f, 0f, 0.7071f, 0.7071f,           0f, 0f, 0f, 0f,       0f },     // fin
            { 2f,    0f,    0f,      2.49f, -5.71f, 0f, 0f, 0f,     -0.2029f, -0.2029f, -0.6774f, 0.6774f, 0f, 0f, 30f, 70f,  0f }      // rudder
        });
    }

    // the two curves that come with it, from 0 deg on, a value every 2.8125 deg
    private static readonly float[] Lift = { 0f, 0.1334f, 0.266f, 0.3904f, 0.5078f, 0.6164f, 0.7153f, 0.8089f, 0.8914f, 0.9561f, 0.9942f, 0.9967f, 0.9699f, 0.926f, 0.8757f, 0.8301f, 0.8f };
    private static readonly float[] Drag = { 0f, 0.002813f, 0.01125f, 0.02533f, 0.04516f, 0.07043f, 0.1006f, 0.1347f, 0.1728f, 0.2149f, 0.2632f, 0.3198f, 0.383f, 0.4503f, 0.5189f, 0.5863f, 0.65f };
    private static readonly float[] BodyLift = { 0f, 0.09639f, 0.1917f, 0.2767f, 0.3494f, 0.4171f, 0.4853f, 0.551f, 0.6175f, 0.6882f, 0.7676f, 0.8455f, 0.9267f, 1.009f, 1.087f, 1.153f, 1.2f };
    private static readonly float[] BodyDrag = { 0f, 0.009229f, 0.03164f, 0.05982f, 0.09422f, 0.1351f, 0.1811f, 0.2312f, 0.2862f, 0.3471f, 0.4187f, 0.4958f, 0.5754f, 0.657f, 0.7392f, 0.8207f, 0.9f };

    private sealed class Part
    {
        public bool Body; public float Area, DragArea, PitchTravel, RollTravel, YawTravel, Servo, Channel, Pitch, Roll, Yaw;   // the last three: deg, where the servo is
        public Vector3 At, Centre;
        public Quaternion Attitude;
    }

    private readonly Part[] parts;
    private readonly float mass, pitchInertia, yawInertia, rollInertia, product;

    private Airframe(float[] load, float[,] t)
    {
        mass = load[0];
        pitchInertia = load[1];
        yawInertia = load[2];
        rollInertia = load[3] * 1.17f;     // else it rolls 10 to 25 % more readily than in the records
        product = load[4];
        System.Collections.Generic.List<Part> all = new System.Collections.Generic.List<Part>();
        for (int i = 0; i < t.GetLength(0); i++)
            foreach (float side in t[i, 2] > 0f ? new[] { 1f, -1f } : new[] { 1f })     // what is not in the middle is there twice
                all.Add(new Part
                {
                    Body = i == 4 || i == 5 || i == 8,
                    Area = t[i, 0], DragArea = t[i, 1], At = new Vector3(side * t[i, 2], t[i, 3] - load[5], t[i, 4] + load[6]), Centre = new Vector3(side * t[i, 5], t[i, 6], t[i, 7]),
                    Attitude = new Quaternion(t[i, 8], side * t[i, 9], side * t[i, 10], t[i, 11]), PitchTravel = t[i, 12], RollTravel = side * t[i, 13], YawTravel = t[i, 14],
                    Servo = t[i, 15], Channel = t[i, 16]
                });
        parts = all.ToArray();
    }

    /// <summary>1/s: how often the ailerons could turn from neutral to a stop in a second.</summary>
    public float AileronSpeed
    {
        get
        {
            float most = 1f, speed = 0f;
            foreach (Part p in parts)
                if (Mathf.Abs(p.RollTravel) > most)
                {
                    most = Mathf.Abs(p.RollTravel);
                    speed = p.Servo / most;
                }
            return speed;
        }
    }

    private static float Curve(float[] y, float deg)
    {
        float x = Mathf.Min(Mathf.Abs(deg) / 2.8125f, y.Length - 1.001f);
        return Mathf.Lerp(y[(int)x], y[(int)x + 1], x - (int)x);
    }

    private static float Follow(float now, float want, float most) { return now + Mathf.Clamp(want - now, -most, most); }

    /// <summary>One physics step. Everything in the game's body axes: right, up, ahead; the turning rates nose down, nose right, roll to the left.</summary>
    /// <param name="turn">rad/s^2</param>
    /// <param name="push">m/s^2, without gravity</param>
    public void Step(Vector3 velocity, Vector3 spin, float rho, float elevator, float aileron, float rudder, float dt, out Vector3 turn, out Vector3 push)
    {
        Vector3 force = Vector3.zero, moment = Vector3.zero;
        foreach (Part p in parts)
        {
            p.Pitch = Follow(p.Pitch, p.PitchTravel * elevator, p.Servo * dt);
            p.Roll = Follow(p.Roll, p.RollTravel * aileron, p.Servo * dt);
            p.Yaw = Follow(p.Yaw, p.YawTravel * rudder, p.Servo * dt);
            Vector3 air = velocity + Vector3.Cross(spin, p.At);
            float speed = air.magnitude;
            if (p.Channel > 0f)
            {
                float off = Mathf.Acos(Mathf.Clamp(air.z / speed, -1f, 1f)), left = Mathf.Max(0f, off - p.Channel), aside = Mathf.Sqrt(air.x * air.x + air.y * air.y);
                air = aside > 1e-4f ? new Vector3(air.x / aside * Mathf.Sin(left), air.y / aside * Mathf.Sin(left), Mathf.Cos(left)) * speed : air;
            }
            Quaternion attitude = p.Attitude * Quaternion.AngleAxis(p.Pitch + p.Roll + p.Yaw, Vector3.right);
            Vector3 own = Quaternion.Inverse(attitude) * air;
            float angle = Mathf.Atan2(-own.y, own.z) * Mathf.Rad2Deg, q = 0.5f * rho * speed * speed;
            Vector3 up = Vector3.Cross(air, attitude * Vector3.right).normalized;
            float lift = Mathf.Sign(angle) * Curve(p.Body ? BodyLift : Lift, angle) * q * p.Area, drag = (Curve(p.Body ? BodyDrag : Drag, angle) * p.Area + 0.5f * p.DragArea) * q;
            Vector3 f = up * lift - air * (drag / speed);
            force += f;
            moment += Vector3.Cross(p.At + attitude * p.Centre, f);
        }
        moment -= Vector3.Cross(spin, new Vector3(pitchInertia * spin.x, yawInertia * spin.y + product * spin.z, product * spin.y + rollInertia * spin.z));
        float d = yawInertia * rollInertia - product * product;
        turn = new Vector3(moment.x / pitchInertia, (moment.y * rollInertia - moment.z * product) / d, (moment.z * yawInertia - moment.y * product) / d);
        push = force * (1f / mass);
    }
}
