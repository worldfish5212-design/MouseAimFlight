// Mouse Aim Flight - where the wing tips are: how far to the side, how high and how far back.
// That decides how steeply the aircraft may bank near the ground (Instructor.BankLimit).
using System;
using System.Collections.Generic;
using System.Globalization;
using BepInEx.Logging;
using UnityEngine;

namespace MouseAimFlight
{
    /// <summary>
    /// The outermost points of an aircraft, in its own axes from its origin (the point whose height the game measures).
    /// Taken from the colliders, which are what touches the ground, and part by part from the aircraft's own list: in flight the
    /// game takes the wings out of the aircraft's object (AeroPart.CreateRB), so that its children are little more than the
    /// fuselage - until 1.5.3 only those were measured, and the span came out at 37 to 80 % of what it is.
    /// The tips are followed all the time, since wings bend under load and some are swept in flight, and looked for again
    /// every few seconds: wings may still be folded after take-off from a ship, and missiles leave their rails at the tips.
    /// A tip that has been shot or torn off is left behind at once. The game itself may take a second to notice.
    /// </summary>
    internal sealed class WingTips
    {
        public float HalfSpan;      // m to the side (0 = not known yet)
        public float Up;            // m above the origin, the lowest point of the tips
        public float Ahead;         // m before the origin, their rearmost point (below 0: behind it)

        private const float LookEvery = 5f, LookSooner = 1f;    // s
        private const float FollowTime = 0.5f;                  // s, low-pass: the wings also shake
        private const float Doubt = 1.5f;                       // s that tips which jump away are not believed

        private readonly List<Collider> tips = new List<Collider>();
        private readonly List<UnitPart> partOf = new List<UnitPart>();      // the part each of them belongs to
        private readonly List<Collider> found = new List<Collider>();
        private readonly Vector3[] corners = new Vector3[8];
        private float since = -1f, nextLook, jumped;
        private bool told;

        public void Reset()
        {
            tips.Clear();
            HalfSpan = Up = Ahead = 0f;
            since = -1f;
            nextLook = jumped = 0f;
            told = false;
        }

        public void Update(Aircraft ac, ManualLogSource log)
        {
            if (ac.cockpit == null || ac.partLookup == null) return;
            if (since < 0f) since = Time.time;
            Quaternion toAircraft = Quaternion.Inverse(ac.cockpit.xform.rotation);
            Vector3 origin = ac.transform.position;
            Vector3 tip;
            bool seen = Measure(ac, origin, toAircraft, out tip);
            if (Time.time >= nextLook || !seen && tips.Count > 0)
            {
                Look(ac, origin, toAircraft);
                // an aircraft may still be put together
                nextLook = Time.time + (tips.Count > 0 ? LookEvery : LookSooner);
                seen = Measure(ac, origin, toAircraft, out tip);
            }
            if (seen)
            {
                float k = HalfSpan > 0f ? 1f - Mathf.Exp(-Time.deltaTime / FollowTime) : 1f;
                if (HalfSpan > 0f && (tip - new Vector3(HalfSpan, Up, Ahead)).magnitude > 2f + 0.1f * HalfSpan)
                {
                    // Wings do not move as fast as that: one has come off. Is it still there after a while, it is so.
                    jumped += Time.deltaTime;
                    k = jumped > Doubt ? 1f : 0f;
                }
                else jumped = 0f;
                HalfSpan = Mathf.Lerp(HalfSpan, tip.x, k);
                Up = Mathf.Lerp(Up, tip.y, k);
                Ahead = Mathf.Lerp(Ahead, tip.z, k);
            }
            else
            {
                // nothing found that could be a wing: the game's own figure, which leaves the height of the tips open
                if (HalfSpan <= 0f && Time.time > since + 20f)
                    HalfSpan = ac.definition != null && ac.definition.width > 2f ? 0.5f * ac.definition.width : 0.6f * Mathf.Max(ac.maxRadius, 0f);
            }
            if (told || HalfSpan <= 0f || Time.time < since + 5f) return;       // the wings may still be unfolding
            told = true;
            CultureInfo ci = CultureInfo.InvariantCulture;
            log.LogInfo("Wing tips of " + (ac.definition != null ? ac.definition.name : "aircraft") + ": " + HalfSpan.ToString("0.0", ci) + " m to the side, " +
                        Up.ToString("0.0", ci) + " m up, " + (-Ahead).ToString("0.0", ci) + " m back" + (tips.Count > 0 ? "" : " (not found, taken from the game's catalogue)"));
        }

        /// <summary>The colliders that reach farthest to the side.</summary>
        private void Look(Aircraft ac, Vector3 origin, Quaternion toAircraft)
        {
            tips.Clear();
            partOf.Clear();
            float radius = ac.maxRadius, far = 0f;
            for (int pass = 0; pass < 2; pass++)
            {
                foreach (UnitPart part in ac.partLookup)
                {
                    if (part == null || part.IsDetached()) continue;
                    part.GetComponentsInChildren(false, found);
                    foreach (Collider c in found)
                    {
                        if (!Corners(c, origin, toAircraft) || Gone(radius)) continue;
                        float x = Farthest();
                        if (pass == 0) far = Mathf.Max(far, x);
                        else if (x >= far - Margin(far) && !tips.Contains(c))
                        {
                            tips.Add(c);
                            partOf.Add(part);
                        }
                    }
                }
                if (far <= 1f || far < 0.3f * radius) return;      // only a fuselage so far
            }
        }

        /// <summary>So far inwards it is still the tip. (The lower edge of the C-75's begins 0.9 m from its end.)</summary>
        private static float Margin(float far) { return 0.05f + 0.03f * far; }

        /// <summary>The tips now, in the aircraft's axes. False when there are none, or one of them is gone.</summary>
        private bool Measure(Aircraft ac, Vector3 origin, Quaternion toAircraft, out Vector3 tip)
        {
            tip = Vector3.zero;
            if (tips.Count == 0) return false;
            float far = 0f;
            for (int i = 0; i < tips.Count; i++)
            {
                if (partOf[i] == null || partOf[i].IsDetached() || !Corners(tips[i], origin, toAircraft) || Gone(ac.maxRadius)) return false;
                far = Mathf.Max(far, Farthest());
            }
            tip = new Vector3(far, float.MaxValue, float.MaxValue);
            foreach (Collider c in tips)
            {
                Corners(c, origin, toAircraft);
                foreach (Vector3 v in corners)
                {
                    if (Mathf.Abs(v.x) < far - Margin(far)) continue;
                    tip.y = Mathf.Min(tip.y, v.y);
                    tip.z = Mathf.Min(tip.z, v.z);
                }
            }
            return true;
        }

        /// <summary>Twice the aircraft's size away: not a part of it any more, whatever its list says.</summary>
        private bool Gone(float radius)
        {
            foreach (Vector3 v in corners)
                if (v.magnitude > (radius > 1f ? 2f * radius : 100f)) return true;
            return false;
        }

        private float Farthest()
        {
            float far = 0f;
            foreach (Vector3 v in corners) far = Mathf.Max(far, Mathf.Abs(v.x));
            return far;
        }

        /// <summary>The corners of the box around a collider. False for one that touches nothing: a trigger, switched off or gone.</summary>
        private bool Corners(Collider c, Vector3 origin, Quaternion toAircraft)
        {
            if (c == null || c.isTrigger || !c.enabled || !c.gameObject.activeInHierarchy) return false;
            BoxCollider box = c as BoxCollider;
            MeshCollider mesh = c as MeshCollider;
            SphereCollider ball = c as SphereCollider;
            CapsuleCollider capsule = c as CapsuleCollider;
            Vector3 middle, half;
            if (box != null)
            {
                middle = box.center;
                half = box.size * 0.5f;
            }
            else if (mesh != null && mesh.sharedMesh != null)
            {
                middle = mesh.sharedMesh.bounds.center;
                half = mesh.sharedMesh.bounds.extents;
            }
            else if (ball != null)
            {
                middle = ball.center;
                half = Vector3.one * ball.radius;
            }
            else if (capsule != null)
            {
                middle = capsule.center;
                half = Vector3.one * capsule.radius;
                half[capsule.direction] = Mathf.Max(capsule.radius, capsule.height * 0.5f);
            }
            else return false;
            Transform on = c.transform;
            for (int i = 0; i < 8; i++)
                corners[i] = toAircraft * (on.TransformPoint(middle + Vector3.Scale(half, new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f))) - origin);
            return true;
        }
    }
}
