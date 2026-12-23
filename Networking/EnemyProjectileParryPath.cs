using UnityEngine;

namespace ULTRAKILL.Bloodlink.Networking
{
    internal static class EnemyProjectileParryPath
    {
        internal static Vector3 Nearest(Vector3 point, Vector3 from, Vector3 to)
        {
            var path = to - from;
            float length = path.sqrMagnitude;
            if (length < .000001f) return to;
            float fraction = Vector3.Dot(point - from, path) / length;
            return from + path * (fraction < 0f ? 0f : fraction > 1f ? 1f : fraction);
        }
    }
}
