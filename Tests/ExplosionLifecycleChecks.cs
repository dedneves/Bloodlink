using System;
using ULTRAKILL.Bloodlink.Enemies;

internal static class ExplosionLifecycleChecks
{
    private static int checks;
    private static void Check(bool value, string message) { checks++; if (!value) throw new Exception(message); }
    private static void Near(float actual, float expected, string message) => Check(Math.Abs(actual - expected) < .0001f, message);
    private static void Main()
    {
        Check(ShockwaveSpawnTiming.TryAdvance(1, 2, 10, .5f, 20, out var sx, out var sz), "deferred wave remains live");
        Near(sx, 6, "native scaled X growth recovered"); Near(sz, 7, "native scaled Z growth recovered");
        Check(!ShockwaveSpawnTiming.TryAdvance(1, 2, 10, 2, 20, out _, out _), "expired wave is not restarted as a new damage ring");
        Check(ShockwaveSpawnTiming.TryAdvance(1, 2, 10, 0, 20, out sx, out sz), "pause retains authored scale");
        Near(sx, 1, "paused X does not advance"); Near(sz, 2, "paused Z does not advance");
        foreach (float invalid in new[] {float.NaN, float.PositiveInfinity, float.NegativeInfinity, -1f})
            Check(!ShockwaveSpawnTiming.TryAdvance(1, 2, 10, invalid, 20, out _, out _), "invalid age cannot create a damaging wave");
        Near(RemoteExplosionLifetimePolicy.Calculate(10, 1, 2, 1), 6, "native radial growth and half-second alpha fade plus grace");
        Near(RemoteExplosionLifetimePolicy.Calculate(1, 2, 10, 1), 1.5f, "already-grown explosion leaves native fade time");
        Near(RemoteExplosionLifetimePolicy.Calculate(200, 0, .01f, 1), 6, "malformed or extremely slow cosmetic is bounded");
        foreach (float invalid in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
        {
            Near(RemoteExplosionLifetimePolicy.Calculate(invalid, 1, 1, 1), 4, "invalid radius fallback");
            Near(RemoteExplosionLifetimePolicy.Calculate(1, invalid, 1, 1), 4, "invalid initial scale fallback");
            Near(RemoteExplosionLifetimePolicy.Calculate(1, 0, invalid, 1), 4, "invalid growth fallback");
            Near(RemoteExplosionLifetimePolicy.Calculate(1, 0, 1, invalid), 4, "invalid opacity fallback");
        }
        foreach (float speed in new[] { 0f, -1f, -100f })
            Near(RemoteExplosionLifetimePolicy.Calculate(10, 1, speed, 1), 4, "non-growing explosion watchdog");
        foreach (float global in new[] { .25f, .5f, 1f, 2f, 4f })
        foreach (float radius in new[] { .5f, 2f, 10f, 80f, 200f })
        {
            float ratio = RemoteExplosionLifetimePolicy.ExpansionMultiplier(radius, 10, global);
            Near(10 * ratio * global, radius, "native Start applies globalSizeMulti exactly once");
            Near(5 * ratio * global, radius * .5f, "nested shell preserves authored radius proportion");
        }
        for (int radius = 1; radius <= 200; radius++)
        foreach (float speed in new[] { .01f, 1f, 20f, 100f })
        {
            var seconds = RemoteExplosionLifetimePolicy.Calculate(radius, .5f, speed, 1);
            Check(seconds >= 1.5f && seconds <= 6 && !float.IsNaN(seconds), "all supported explosion sizes have finite cleanup");
        }
        Near(RemoteExplosionLifetimePolicy.ExpansionMultiplier(10, 0, 2), 1, "invalid native prefab radius does not divide by zero");
        Near(RemoteExplosionLifetimePolicy.ExpansionMultiplier(10, 5, float.NaN), 2, "invalid global multiplier fallback");
        Near(RemoteExplosionLifetimePolicy.Calculate(10, 0, 0, 1), 4, "missing native SphereCollider receives finite watchdog fallback");
        Check(RemoteExplosionLifetimePolicy.Calculate(10, 0, 20, 1) > 0, "missing renderer assumes conservative alpha with finite cleanup");
        var resources = new OwnedEffectResources<object>();
        Near(RemoteExplosionLifetimePolicy.CleanupStep(.01f,.1f,false),.01f,"slow motion retains native effect timing");
        Near(RemoteExplosionLifetimePolicy.CleanupStep(0,.1f,false),.1f,"unpaused zero timescale cannot hold remote cosmetics forever");
        Near(RemoteExplosionLifetimePolicy.CleanupStep(0,.1f,true),0,"actual pause suspends cosmetic fallback");
        Check(!RemoteExplosionLifetimePolicy.SuspendCleanup(true,false),"stale pause flag without actual pause menu cannot preserve flashes forever");
        Check(RemoteExplosionLifetimePolicy.SuspendCleanup(true,true),"visible native pause menu preserves effect lifetime");
        Check(!RemoteExplosionLifetimePolicy.SuspendCleanup(false,true),"an unpaused game cannot suspend cleanup");
        var hidden=new OwnedEffectResources<object>();var asset=new object();var initialClone=new object();
        hidden.RegisterAuthored(asset);hidden.Observe(initialClone);hidden.Observe(new object());hidden.Observe(new object());
        Check(hidden.Count==3,"initial native originalMaterial clone is owned even after replacement on the renderer");
        var sharedA = new object(); var sharedB = new object();
        var blankA = new object(); var colorA = new object(); var blankB = new object(); var colorB = new object();
        resources.RegisterAuthored(sharedA); resources.RegisterAuthored(sharedB);
        resources.Observe(blankA); resources.Observe(blankA); resources.Observe(colorA);
        resources.Observe(blankB); resources.Observe(colorB);
        resources.Observe(sharedA); resources.Observe(sharedB); resources.Observe(null);
        Check(resources.Count == 4, "multiple native renderers retain all unique per-instance material allocations");
        int cleaned = 0; foreach (var resource in resources.Owned)
        { Check(!ReferenceEquals(resource, sharedA) && !ReferenceEquals(resource, sharedB), "authored materials never enter instance cleanup"); cleaned++; }
        Check(cleaned == 4, "each native material cleaned exactly once");
        resources.RegisterAuthored(colorA); Check(resources.Count == 3, "later-known shared resource is removed from owned ledger");
        resources.Clear(); Check(resources.Count == 0, "reset clears resource ledger");
        // Native Explosion components live on children named Sphere_8 shared by
        // every explosion prefab; the wire identity names the instantiated root.
        Check(RemoteExplosionIdentityPolicy.Key("Explosion Big", "Sphere_8 (1)", 112) == "Explosion Big|Sphere_8 (1)", "root and child path identify one prefab sphere");
        Check(RemoteExplosionIdentityPolicy.Key("Explosion Sisyphus Prime Charged", "ExplosionSuper/Sphere_8", 112) == "Explosion Sisyphus Prime Charged|ExplosionSuper/Sphere_8", "nested child path is preserved");
        Check(RemoteExplosionIdentityPolicy.Key("Explosion", "", 112) == "Explosion|", "a root that is itself the Explosion has an empty child path");
        Check(RemoteExplosionIdentityPolicy.Key(new string('x', 120), "Sphere_8", 112) == null, "oversized identity falls back to legacy naming");
        Check(RemoteExplosionIdentityPolicy.Key("a|b", "Sphere_8", 112) == null && RemoteExplosionIdentityPolicy.Key("", "Sphere_8", 112) == null, "separator and empty roots are refused");
        Check(RemoteExplosionIdentityPolicy.TrySplit("Explosion Big|Sphere_8", out var splitRoot, out var splitChild) && splitRoot == "Explosion Big" && splitChild == "Sphere_8", "identity splits into root and child");
        Check(!RemoteExplosionIdentityPolicy.TrySplit("Sphere_8", out _, out _), "legacy child-only names keep the legacy lookup");
        Check(!RemoteExplosionIdentityPolicy.TrySplit("|Sphere_8", out _, out _) && !RemoteExplosionIdentityPolicy.TrySplit("a|b|c", out _, out _), "malformed identities are rejected");
        Check(RemoteExplosionIdentityPolicy.PlayerDamage(50, 2, false, -1) == 50, "the sphere's live damage is what hurts");
        Check(RemoteExplosionIdentityPolicy.PlayerDamage(33, 10, false, -1) == 33, "damage already reduced by Explosion.FixedUpdate is not reduced twice");
        Check(RemoteExplosionIdentityPolicy.PlayerDamage(0, 1, false, 40) == 0, "a zero-damage push sphere never hurts even with an override");
        Check(RemoteExplosionIdentityPolicy.PlayerDamage(50, 10, false, 15) == 15, "playerDamageOverride replaces native damage");
        Check(RemoteExplosionIdentityPolicy.PlayerDamage(50, 2, true, -1) == 35 && RemoteExplosionIdentityPolicy.PlayerDamage(50, 5, true, -1) == 50, "ultrabooster distance damage");
        Check(RemoteExplosionIdentityPolicy.PlayerDamage(50, float.NaN, false, -1) == 0, "invalid distance cannot damage");
        Check(RemoteExplosionIdentityPolicy.IsSameBurst("Explosion Big", 0, 0, 0, 10, "Explosion Big", 2, 1, 0, 10.8f), "local replica copy matches the host copy of one burst");
        Check(!RemoteExplosionIdentityPolicy.IsSameBurst("Explosion Big", 0, 0, 0, 10, "Explosion", 0, 0, 0, 10), "different prefabs are distinct bursts");
        Check(!RemoteExplosionIdentityPolicy.IsSameBurst("Explosion Big", 0, 0, 0, 10, "Explosion Big", 6, 0, 0, 10), "distant same-prefab bursts are distinct");
        Check(!RemoteExplosionIdentityPolicy.IsSameBurst("Explosion Big", 0, 0, 0, 10, "Explosion Big", 0, 0, 0, 12), "old bursts are distinct");
        Check(!RemoteExplosionIdentityPolicy.IsSameBurst(null, 0, 0, 0, 10, null, 0, 0, 0, 10), "unknown identities never deduplicate");
        Console.WriteLine("PASS: " + checks + " production explosion lifetime/radius checks. No Unity or Steam launched.");
    }
}
