using System;
using System.Text;

namespace ULTRAKILL.Bloodlink.Enemies
{
    // Native explosion prefabs keep their Explosion components on children
    // ("Explosion Big/Sphere_8", "Explosion Big/Sphere_8 (1)"), while the
    // instantiated root owns ExplosionController, particles and RemoveOnTime.
    // A child name alone ("Sphere_8") is shared by every explosion prefab, so
    // the wire identity is "<root prefab>|<child path below the root>".
    internal static class RemoteExplosionIdentityPolicy
    {
        internal const char Separator = '|';

        internal static string Key(string rootName, string childPath, int maximumUtf8Bytes)
        {
            if (string.IsNullOrEmpty(rootName) || rootName.IndexOf(Separator) >= 0 || childPath == null || childPath.IndexOf(Separator) >= 0) return null;
            var key = rootName + Separator + childPath;
            return Encoding.UTF8.GetByteCount(key) <= maximumUtf8Bytes ? key : null;
        }

        internal static bool TrySplit(string key, out string rootName, out string childPath)
        {
            rootName = childPath = null;
            if (string.IsNullOrEmpty(key)) return false;
            int index = key.IndexOf(Separator);
            if (index <= 0 || key.IndexOf(Separator, index + 1) >= 0) return false;
            rootName = key.Substring(0, index); childPath = key.Substring(index + 1);
            return true;
        }

        // Explosion.Collide: 'damage' is the sphere's own live value (its
        // FixedUpdate already divided it by 1.5 past half the maximum size), and
        // ultrabooster or playerDamageOverride replace it. A sphere without
        // damage only pushes.
        internal static int PlayerDamage(int damage, float distance, bool ultraBooster, int playerDamageOverride)
        {
            if (damage <= 0 || float.IsNaN(distance)) return 0;
            if (playerDamageOverride >= 0) return playerDamageOverride;
            return ultraBooster ? distance < 3f ? 35 : 50 : damage;
        }

        // A client can create its own native copy of an enemy explosion (for
        // example from a replica's native death code) and also receive the
        // host's event for the same burst. Both copies double the light count.
        internal static bool IsSameBurst(string rootA, float ax, float ay, float az, float timeA,
            string rootB, float bx, float by, float bz, float timeB, float window = 1.5f, float distance = 4f)
        {
            if (string.IsNullOrEmpty(rootA) || !string.Equals(rootA, rootB, StringComparison.Ordinal)) return false;
            float elapsed = Math.Abs(timeA - timeB);
            if (float.IsNaN(elapsed) || elapsed > window) return false;
            float dx = ax - bx, dy = ay - by, dz = az - bz;
            float squared = dx * dx + dy * dy + dz * dz;
            return !float.IsNaN(squared) && squared <= distance * distance;
        }
    }
}
