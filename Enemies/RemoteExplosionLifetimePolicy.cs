using System;

namespace ULTRAKILL.Bloodlink.Enemies
{
    // Pure estimate of Explosion.FixedUpdate growth plus its native alpha fade.
    // The fallback is a watchdog for broken cosmetic prefabs, not gameplay damage.
    internal static class RemoteExplosionLifetimePolicy
    {
        // Native explosions grow and fade in a few seconds. 30 s kept white shells and
        // full-intensity lights alive on clients whenever an input was unusual.
        internal const float MaximumSeconds = 6f;
        internal const float FallbackSeconds = 4f;
        // Concurrent remote explosion lights: beyond Unity's pixel-light budget lights
        // pop and swap every frame on the client.
        internal const int MaximumLitExplosions = 4;
        internal static bool SuspendCleanup(bool paused,bool menuVisible)=>paused&&menuVisible;
        internal static float CleanupStep(float scaled,float unscaled,bool suspended)
        {
            if(suspended)return 0;
            // Respect real slow motion; a zero timescale without a visible
            // pause menu must not hold a remote cosmetic forever.
            if(Finite(scaled)&&scaled>0)return scaled;
            return Finite(unscaled)&&unscaled>0?unscaled:0;
        }
        internal static float ExpansionMultiplier(float authorizedRadius, float authoredRadius, float globalScale)
        {
            if (!Finite(authorizedRadius) || authorizedRadius <= 0 || !Finite(authoredRadius) || authoredRadius <= 0) return 1f;
            if (!Finite(globalScale) || globalScale <= 0) globalScale = 1f;
            double authored = (double)authoredRadius * globalScale;
            if (authored <= .0001d) return 1f;
            double ratio = authorizedRadius / authored;
            return ratio > 0 && ratio <= float.MaxValue ? (float)ratio : 1f;
        }
        internal static float Calculate(float maximumRadius, float initialRadius, float radialSpeed, float alpha)
        {
            if (!Finite(maximumRadius) || !Finite(initialRadius) || !Finite(radialSpeed) || !Finite(alpha) ||
                maximumRadius <= 0 || initialRadius < 0 || radialSpeed <= 0) return FallbackSeconds;
            double growth = Math.Max(0d, maximumRadius - initialRadius) / radialSpeed;
            double fade = Math.Max(0d, Math.Min(1d, alpha)) / 2d;
            // Give the native script a full second to finish and destroy itself.
            return (float)Math.Max(1.5d, Math.Min(MaximumSeconds, growth + fade + 1d));
        }
        internal static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
