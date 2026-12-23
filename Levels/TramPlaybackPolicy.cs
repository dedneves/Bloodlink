using System;
namespace ULTRAKILL.Bloodlink.Levels
{
    internal static class TramPlaybackPolicy
    {
        internal static float PredictDistance(float distance, float speed, float age, float timeScale, float length)
        {
            // Native traversal uses scaled deltaTime. Extrapolating in real time
            // made remote carts advance during pause and overshoot in slow motion.
            double elapsed = Math.Max(0, Math.Min(.1, age)) * Math.Max(0, Math.Min(100, timeScale));
            return (float)Math.Max(0, Math.Min(Math.Max(0, length), distance + speed * elapsed));
        }
    }
}
