using System;
using UnityEngine;
namespace ULTRAKILL.Bloodlink.Enemies
{
    internal static class NativeAttackContactPolicy
    {
        internal static float DistanceSquared(Vector3 point, Vector3 a, Vector3 b)
        {
            var direction = b - a;
            float t = direction.sqrMagnitude > .000001f ? Math.Max(0f, Math.Min(1f, Vector3.Dot(point - a, direction) / direction.sqrMagnitude)) : 0f;
            return (point - a - direction * t).sqrMagnitude;
        }
        internal static int BlackHoleDamage(int health) => health > 10 ? health - 1 : 10;
    }
}
