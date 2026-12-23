using System;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Levels
{
    internal static class EncounterRecoveryPolicy
    {
        internal static bool CanRecover(bool alive, bool levelOver, bool exiting, bool transitioning, bool snapshotsReady) =>
            alive && !levelOver && !exiting && !transitioning && snapshotsReady;

        // Segment/AABB intersection, bounded to a nearby locked gate. Uses no
        // physics query so both the host verifier and tests share the geometry.
        internal static bool CrossesGate(Vector3 from, Vector3 to, Vector3 minimum, Vector3 maximum)
        {
            var delta = to - from;
            if (float.IsNaN(delta.sqrMagnitude) || float.IsInfinity(delta.sqrMagnitude) ||
                delta.sqrMagnitude < 9f || delta.sqrMagnitude > 25600f) return false;
            var enter = 0f; var leave = 1f;
            return Clip(from.x, delta.x, minimum.x, maximum.x, ref enter, ref leave) &&
                Clip(from.y, delta.y, minimum.y, maximum.y, ref enter, ref leave) &&
                Clip(from.z, delta.z, minimum.z, maximum.z, ref enter, ref leave) && enter < 0.98f && leave > 0.001f;
        }
        // A door may slide away from its closed plane and the route through a
        // room may bend. Compare sides of the authored closed gate as well as a
        // direct segment, without pulling distant players across unrelated gates.
        internal static bool OutsideGate(Vector3 from, Vector3 inside, Vector3 minimum, Vector3 maximum)
        {
            if (CrossesGate(from, inside, minimum, maximum)) return true;
            var delta = inside - from;
            if (float.IsNaN(delta.sqrMagnitude) || float.IsInfinity(delta.sqrMagnitude) || delta.sqrMagnitude > 25600f) return false;
            var center = (minimum + maximum) * 0.5f;
            var size = maximum - minimum;
            var xNormal = size.x < size.z;
            var a = xNormal ? from.x - center.x : from.z - center.z;
            var b = xNormal ? inside.x - center.x : inside.z - center.z;
            if (a * b >= 0f || System.Math.Abs(a) < 0.4f || System.Math.Abs(b) < 0.4f) return false;
            var tangent = xNormal ? from.z : from.x;
            var low = xNormal ? minimum.z : minimum.x;
            var high = xNormal ? maximum.z : maximum.x;
            return tangent >= low - 12f && tangent <= high + 12f && System.Math.Abs(from.y - inside.y) < 24f;
        }
        private static bool Clip(float origin, float direction, float minimum, float maximum, ref float enter, ref float leave)
        {
            if (Math.Abs(direction) < 0.00001f) return origin >= minimum && origin <= maximum;
            var first = (minimum - origin) / direction; var last = (maximum - origin) / direction;
            if (first > last) { var swap = first; first = last; last = swap; }
            enter = Math.Max(enter, first); leave = Math.Min(leave, last);
            return enter <= leave;
        }
    }
}
