// LevelHold.cs - how high the aim has to stand for level flight at one altitude and over the hills in the way: who flies
// while the HUD is arranged (MouseAimController.HoldFlight). Numbers only, so that the offline tests can fly it on the
// aircraft models.
//
// The nose has to stand above the flight path by the angle of attack, whatever that is here. That is measured, not
// searched for: a transport's nose follows the aim more than two seconds late (C-75: 7 deg/s at full stick), and an
// integral that looked for it swung the aircraft up and down by 70 m.
using UnityEngine;

namespace MouseAimFlight
{
    internal sealed class LevelHold
    {
        private const float Settle = 8f;            // s: how fast an altitude error is flown out ...
        private const float MaxClimb = 4f;          // deg: ... and no steeper than this
        private const float LevelEnough = 1.5f;     // deg: flying this level, the altitude is the one to keep ...
        private const float Steep = 6f;             // deg: ... until it climbs or sinks like this, having swung past level
        private const float AimSpeed = 25f;         // deg/s
        // deg: no aircraft flies level with its nose further below the path. A push out of a steep climb, however, puts the
        // nose far below it, and an aim that followed would push harder and harder (VL-49, whose path takes 8 s to follow).
        private const float NoseLow = -5f, NoseHigh = 15f;
        // deg: the nose is pushed down to an aim this far below it. To one further down (InstructorParams.PushAngle) the
        // instructor rolls over and pulls, and a transport does not get that done: opened in a 45 deg climb it went on climbing
        // and rocked from side to side.
        private const float PushReach = 20f;

        private float altitude;                     // to keep; NaN until the aircraft has levelled off
        private float above;                        // deg the nose stands above the flight path
        private float rest;                         // deg the nose stays below the aim
        private float levelAoA;                     // deg level flight needs here

        /// <summary>Degrees above the horizon: where the aim is to stand.</summary>
        public float Elevation { get; private set; }

        /// <summary>From where the aim stands now; path and nose are degrees above the horizon.</summary>
        public void Start(float aim, float path, float nose)
        {
            Elevation = aim;
            altitude = float.NaN;
            above = Mathf.Clamp(nose - path, NoseLow, 10f);
            rest = 0f;
        }

        /// <summary>The altitude is no longer one to keep: the next one at which it flies level is.</summary>
        public void Forget() { altitude = float.NaN; }

        /// <summary>
        /// The speed at which level flight leaves the wing no reserve, m/s; no less than the speed now means too slow. The
        /// hold does not touch the throttle, and with too little of it the altitude is paid for with speed until the aircraft
        /// falls. The angle of attack tells, whatever the load and the altitude are. To be asked every quarter of a second.
        /// </summary>
        /// <param name="aoa">degrees</param>
        /// <param name="g">how hard the path is being bent, 0 in level flight (Aircraft.gForce)</param>
        /// <param name="limiter">degrees that the fly-by-wire or the instructor (AoALimit) holds it to; 0 or less without one</param>
        public float Slowest(float speed, float aoa, float g, float limiter, bool first)
        {
            float most = limiter > 0f ? Mathf.Min(limiter * 0.65f, 11f) : 11f, now = aoa / (1f + g);
            levelAoA = first ? now : Mathf.Lerp(levelAoA, now, 0.3f);
            return speed * Mathf.Sqrt(Mathf.Max(0f, levelAoA / most));
        }

        /// <param name="over">degrees: the path that takes it over the ground ahead (GroundAhead.Climb)</param>
        public void Step(float altitudeNow, float speed, float path, float nose, float over, float dt)
        {
            if (Mathf.Abs(path) > Steep) altitude = float.NaN;
            else if (float.IsNaN(altitude) && Mathf.Abs(path) < LevelEnough) altitude = altitudeNow;
            float climb = 0f;
            if (!float.IsNaN(altitude)) climb = Mathf.Clamp((altitude - altitudeNow) * Mathf.Rad2Deg / (Settle * Mathf.Max(speed, 30f)), -MaxClimb, MaxClimb);
            if (over > climb)
            {
                // it stays up there afterwards
                climb = over;
                altitude = float.NaN;
            }
            float off = climb - path;
            // in the pull-out of a dive the angle of attack is not the one level flight needs
            float time = Mathf.Abs(off) < 6f ? 1f : 4f;
            above = Mathf.Clamp(Mathf.Lerp(above, nose - path, 1f - Mathf.Exp(-dt / time)), NoseLow, NoseHigh);
            rest = Mathf.Clamp(rest + Mathf.Clamp(off, -3f, 3f) * 0.06f * dt, -2f, 2f);
            Elevation = Mathf.MoveTowards(Elevation, Mathf.Max(climb + above + rest, nose - PushReach), AimSpeed * dt);
        }
    }
}
