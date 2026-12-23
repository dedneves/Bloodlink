using System;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Networking
{
    // The stock player's collider (FirstRoom/Player): radius .5, centre .25 above
    // the origin, 3.5 tall and 1.25 while sliding. The host has no such collider
    // for a guest, so its attacks are tested against this shape instead.
    internal struct PlayerCapsule
    {
        internal const float Radius = .5f;
        private const float Centre = .25f, StandingHalf = 3.5f / 2f - Radius, SlidingHalf = 1.25f / 2f - Radius;
        internal Vector3 Bottom, Top;

        internal static PlayerCapsule At(Vector3 position, Quaternion rotation, bool sliding)
        {
            var up = rotation * Vector3.up;
            float half = sliding ? SlidingHalf : StandingHalf;
            return new PlayerCapsule { Bottom = position + up * (Centre - half), Top = position + up * (Centre + half) };
        }

        internal static PlayerCapsule Of(PlayerSnapshot player) => At(player.Position, player.Rotation, (player.MovementFlags & PlayerMovementFlags.Sliding) != 0);
        internal static PlayerCapsule Of(PlayerSnapshot player, Vector3 position) => At(position, player.Rotation, (player.MovementFlags & PlayerMovementFlags.Sliding) != 0);

        internal Vector3 Center => (Bottom + Top) * .5f;

        internal Vector3 ClosestAxisPoint(Vector3 point)
        {
            var axis = Top - Bottom;
            float length = axis.sqrMagnitude;
            return length <= .000001f ? Bottom : Bottom + axis * Clamp01(Vector3.Dot(point - Bottom, axis) / length);
        }

        // Distance from the body's surface; zero or less means contact.
        internal float Distance(Vector3 point) => (float)Math.Sqrt((point - ClosestAxisPoint(point)).sqrMagnitude) - Radius;

        // Squared distance between the body's axis and a segment (a shot's path
        // during one frame, a beam). Ericson, Real-Time Collision Detection 5.1.9.
        internal float SegmentDistanceSquared(Vector3 start, Vector3 end)
        {
            Vector3 d1 = Top - Bottom, d2 = end - start, r = Bottom - start;
            float a = d1.sqrMagnitude, e = d2.sqrMagnitude, f = Vector3.Dot(d2, r), s, t;
            if (a <= .000001f && e <= .000001f) return r.sqrMagnitude;
            if (a <= .000001f) { s = 0f; t = Clamp01(f / e); }
            else
            {
                float c = Vector3.Dot(d1, r);
                if (e <= .000001f) { t = 0f; s = Clamp01(-c / a); }
                else
                {
                    float b = Vector3.Dot(d1, d2), denominator = a * e - b * b;
                    s = denominator > .000001f ? Clamp01((b * f - c * e) / denominator) : 0f;
                    t = (b * s + f) / e;
                    if (t < 0f) { t = 0f; s = Clamp01(-c / a); }
                    else if (t > 1f) { t = 1f; s = Clamp01((b - c) / a); }
                }
            }
            return (Bottom + d1 * s - (start + d2 * t)).sqrMagnitude;
        }

        internal bool TouchesSegment(Vector3 start, Vector3 end, float width)
        {
            float reach = Radius + Math.Max(0f, width);
            return SegmentDistanceSquared(start, end) <= reach * reach;
        }

        // Live collider against the body, optionally swept back along 'travel'.
        // Alternating projection settles in a few steps for convex shapes.
        internal bool Touches(Collider collider, float slack = 0f, Vector3 travel = default)
        {
            if (collider == null || !collider.enabled || !collider.gameObject.activeInHierarchy) return false;
            float reach = Radius + slack;
            // Unity cannot project onto a concave mesh; its box is the best answer.
            if (collider is MeshCollider mesh && !mesh.convex)
                return collider.bounds.SqrDistance(ClosestAxisPoint(collider.bounds.center)) <= reach * reach;
            // A swing tests every guest in the room every frame. The box around the
            // collider and the way it came from settles the distant ones at once.
            var bounds = collider.bounds;
            if (travel == Vector3.zero || collider is BoxCollider || collider is SphereCollider || collider is CapsuleCollider || collider is MeshCollider)
                if (!WithinSweep(bounds, travel, reach)) return false;
            var axis = ClosestAxisPoint(bounds.center);
            for (int i = 0; i < 4; i++)
            {
                var surface = collider.ClosestPoint(axis);
                if (SegmentDistanceSquared(surface - travel, surface) <= reach * reach) return true;
                var next = ClosestAxisPoint(surface);
                if ((next - axis).sqrMagnitude < .0004f) return false;
                axis = next;
            }
            return false;
        }

        // Never rejects a pair the projection above would accept: the box holds
        // every point of the swept collider, the sphere holds the whole body.
        internal bool WithinSweep(Bounds bounds, Vector3 travel, float reach)
        {
            Vector3 low = Vector3.Min(bounds.min, bounds.min - travel), high = Vector3.Max(bounds.max, bounds.max - travel), center = Center;
            float x = Math.Max(0f, Math.Max(low.x - center.x, center.x - high.x)), y = Math.Max(0f, Math.Max(low.y - center.y, center.y - high.y)),
                z = Math.Max(0f, Math.Max(low.z - center.z, center.z - high.z));
            return x * x + y * y + z * z <= Square(reach + Vector3.Distance(Bottom, Top) * .5f + .001f);
        }

        private static float Square(float value) => value * value;
        private static float Clamp01(float value) => value < 0f ? 0f : value > 1f ? 1f : value;
    }
}
