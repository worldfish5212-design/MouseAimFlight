// GroundAhead.cs - the ground in the way of an aircraft while its pilot arranges the HUD (MouseAimController.HoldFlight): how
// steeply it has to climb to pass over it, and when the pilot has to take over. Numbers only, for the offline tests.
//
// The ground guard of the instructor does not do this: it knows the height above the ground straight below, not the hill
// ahead. Without a look at that, most flights low over hills ended in one.
// It looks at strips, and not at single places: at 200 m/s these would be 100 m apart, and the towers of the cities are 40 m
// wide and up to 450 m high.
using UnityEngine;

namespace MouseAimFlight
{
    internal static class GroundAhead
    {
        private const float Reach = 30f, ReachMetres = 6000f;   // s and m: how far it looks, the longer one of the two
        private const float Room = 100f, Low = 60f;             // m above the ground
        private const float HandOver = 8f;                      // s before the ground: time enough to turn away

        /// <summary>
        /// The highest place of the ground between two distances ahead: x how far away it is, y how high (m). Ground that is not
        /// higher than floor does not matter; without any above it the answer is that height.
        /// </summary>
        public delegate Vector2 Strip(float from, float to, float floor);

        /// <summary>
        /// The path an aeroplane needs, in degrees above the horizon, to pass over the ground ahead with Room to spare from ten
        /// seconds from here on. Closer by the room there is now will do, up to Low: near the ground that makes a gentle climb,
        /// and it does not come closer than that over the top of a hill. No steeper than its speed allows, which the climb eats
        /// up.
        /// Blocked: the way it climbs now, and a little more, it does not get over the ground of the next seconds. Or it has
        /// hardly any speed left to climb with, and there is higher ground further on.
        /// </summary>
        /// <param name="height">above the ground straight below</param>
        /// <param name="spare">m/s above the lowest speed at which the level is held</param>
        public static float Climb(Strip ground, float altitude, float height, float speed, float spare, float path, out bool blocked)
        {
            float here = Mathf.Clamp(height, 10f, Low), touch = Mathf.Clamp(height * 0.5f, 0f, 15f);
            float over = -90f, soon = -90f, later = -90f, able = Mathf.Lerp(2f, 30f, spare / 60f);
            // From the far end on: what lies below the line to the highest place found so far makes no difference. Most strips are
            // done with at once that way, which takes a tenth of the time.
            for (float end = Mathf.Max(Reach, ReachMetres / speed), t; end > 0.5f; end = t)
            {
                t = Mathf.Max(0.5f, end - (end > 15f ? 1f : 0.5f));
                float line = Mathf.Tan(Mathf.Clamp(over, -80f, 0f) * Mathf.Deg2Rad) * speed * end;
                Vector2 top = ground(speed * t, speed * end, altitude + line - Room);
                float d = top.x, rise = top.y - altitude, close = Angle(rise + touch, d);
                over = Mathf.Max(over, Angle(rise + Mathf.Lerp(here, Room, d / (speed * 10f)), d));
                later = Mathf.Max(later, close);
                if (t < HandOver) soon = Mathf.Max(soon, close);
            }
            blocked = soon > Mathf.Max(path, -2f) + 2f || spare < 15f && later > able;      // a dive is pulled out of
            return Mathf.Min(over, able);
        }

        /// <summary>
        /// Whether a helicopter, or an aeroplane as slow as one, is about to run into the ground the way it moves now: nobody but
        /// the pilot can do anything about its height. Touching down slowly is no harm.
        /// </summary>
        /// <param name="height">above the ground straight below</param>
        /// <param name="speed">over the ground, m/s</param>
        /// <param name="climb">m/s</param>
        public static bool Hit(Strip ground, float altitude, float height, float speed, float climb)
        {
            if (speed < 5f && climb > -3f) return false;
            float touch = Mathf.Clamp(height * 0.25f, 0f, 5f);
            for (float t = 0f; t < HandOver; t += 0.5f)
            {
                float low = altitude + climb * (climb < 0f ? t + 0.5f : t) - touch;
                if (ground(speed * t, speed * (t + 0.5f), low).y > low) return true;
            }
            return false;
        }

        private static float Angle(float up, float ahead) { return Mathf.Atan2(up, ahead) * Mathf.Rad2Deg; }
    }
}
