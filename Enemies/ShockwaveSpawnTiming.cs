using System;

namespace ULTRAKILL.Bloodlink.Enemies
{
    internal static class ShockwaveSpawnTiming
    {
        // PhysicalShockwave.Update grows X/Z by scaled deltaTime * speed.
        // A deferred asset lookup must not restart a dangerous ring at birth.
        internal static bool TryAdvance(float x, float z, float speed, float elapsed, float maximum,
            out float advancedX, out float advancedZ)
        {
            advancedX = x; advancedZ = z;
            if (!Finite(x) || !Finite(z) || !Finite(speed) || !Finite(elapsed) || !Finite(maximum) || elapsed < 0 || maximum < 0)
                return false;
            advancedX = x + speed * elapsed;
            advancedZ = z + speed * elapsed;
            return Finite(advancedX) && Finite(advancedZ) && advancedX <= maximum && advancedZ <= maximum;
        }
        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
