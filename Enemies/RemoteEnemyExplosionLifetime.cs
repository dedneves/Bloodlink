using System;
using System.Collections.Generic;
using HarmonyLib;
using ULTRAKILL.Bloodlink.Core;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Enemies
{
    // Runs only on a cosmetic instance created by EnemyExplosionSync. Native
    // growth/fade is retained; a corrupt script/material cannot leave it forever.
    internal sealed class RemoteEnemyExplosionLifetime : MonoBehaviour
    {
        private sealed class NativeMaterial
        {
            internal MeshRenderer Renderer;
        }
        private readonly Dictionary<Explosion, NativeMaterial> renderers = new Dictionary<Explosion, NativeMaterial>();
        private readonly OwnedEffectResources<Material> materials = new OwnedEffectResources<Material>();
        private float remaining = RemoteExplosionLifetimePolicy.MaximumSeconds, inspectAt;
        private Light[] ownedLights = Array.Empty<Light>();
        private float[] lightIntensity = Array.Empty<float>();
        private float initialRemaining = 1f;
        private static float nextFailureWarning;
        private static readonly List<RemoteEnemyExplosionLifetime> lit = new List<RemoteEnemyExplosionLifetime>();

        internal void Prepare(Explosion[] effects, float radius)
        {
            ownedLights = GetComponentsInChildren<Light>(true);
            foreach (var fade in GetComponentsInChildren<ScaleNFade>(true))
                foreach (var renderer in fade.GetComponentsInChildren<Renderer>(true)) materials.RegisterAuthored(renderer.sharedMaterial);
            float duration = 0f;
            foreach (var explosion in effects)
            {
                var renderer = explosion.GetComponent<MeshRenderer>();
                renderers[explosion] = new NativeMaterial { Renderer = renderer };
                materials.RegisterAuthored(renderer != null ? renderer.sharedMaterial : null);
                var sphere = explosion.GetComponent<SphereCollider>();
                float colliderRadius = sphere != null ? Mathf.Abs(sphere.radius) : 0f;
                float speed = explosion.speed == 0 ? 1 : explosion.speed;
                float global = Explosion.globalSizeMulti;
                float radialSpeed = .05f * speed * global * colliderRadius / Mathf.Max(.001f, Time.fixedDeltaTime);
                float initial = colliderRadius * Mathf.Abs(explosion.transform.lossyScale.x);
                float alpha = renderer != null && renderer.sharedMaterial != null && renderer.sharedMaterial.HasProperty("_Color")
                    ? renderer.sharedMaterial.GetColor("_Color").a : 1f;
                duration = Mathf.Max(duration, RemoteExplosionLifetimePolicy.Calculate(radius, initial, radialSpeed, alpha));
            }
            remaining = Mathf.Clamp(duration, 1.5f, RemoteExplosionLifetimePolicy.MaximumSeconds);
            initialRemaining = remaining;
            lightIntensity = new float[ownedLights.Length];
            for (int i = 0; i < ownedLights.Length; i++) lightIntensity[i] = ownedLights[i] != null ? ownedLights[i].intensity : 0f;
            if (ownedLights.Length > 0)
            {
                lit.RemoveAll(entry => entry == null);
                while (lit.Count >= RemoteExplosionLifetimePolicy.MaximumLitExplosions)
                {
                    var oldest = lit[0]; lit.RemoveAt(0);
                    if (oldest != null) oldest.DisableLights();
                }
                lit.Add(this);
            }
        }

        // Native spheres push on contact while they still grow. The replica is
        // harmless, so it asks for the push itself, once.
        private EnemyExplosionEvent launch;
        private Explosion launchSphere;
        internal void LaunchOnContact(EnemyExplosionEvent state, Explosion sphere)
        { if (state.Launched) return; launch = state; launchSphere = sphere; }
        private void EndLaunch() { launch = null; }

        private void FixedUpdate()
        {
            if (launch == null) return;
            if (launch.Launched) { EndLaunch(); return; }
            var player = MonoSingleton<NewMovement>.Instance;
            var shape = launchSphere != null ? launchSphere.scol : null;
            if (player == null || launchSphere == null) { EndLaunch(); return; }
            if (shape == null) return;
            float radius = Mathf.Min(launch.Radius, launchSphere.transform.lossyScale.x * shape.radius);
            var body = player.playerCollider;
            var point = body != null ? body.ClosestPoint(launchSphere.transform.position) : player.transform.position;
            if ((point - launchSphere.transform.position).sqrMagnitude <= radius * radius)
            {
                if (player.gameObject.layer == 15) return;
                var state = launch; EndLaunch();
                EnemyExplosionSync.Launch(state);
            }
            else if (launchSphere.fading) EndLaunch();
        }

        private void DisableLights()
        {
            foreach (var light in ownedLights) if (light != null) light.enabled = false;
            ownedLights = Array.Empty<Light>();
        }

        // The native script fades only the first child light and only once its
        // collider-driven growth reaches maxSize. Guarantee every owned light is
        // gone by the end of the cosmetic's lifetime.
        private void FadeLights()
        {
            if (ownedLights.Length == 0) return;
            float window = Mathf.Min(0.6f, initialRemaining * 0.5f);
            if (remaining > window) return;
            float k = Mathf.Clamp01(remaining / Mathf.Max(0.01f, window));
            for (int i = 0; i < ownedLights.Length; i++)
            {
                var light = ownedLights[i];
                if (light != null && light.intensity > lightIntensity[i] * k) light.intensity = lightIntensity[i] * k;
            }
        }

        internal void Abort(Exception error)
        {
            // A failed native Start/Update otherwise retries every frame while
            // its white shell and light wait for the conservative watchdog.
            foreach (var light in ownedLights) if (light != null) light.enabled = false;
            gameObject.SetActive(false);
            Destroy(gameObject);
            if (Time.unscaledTime >= nextFailureWarning)
            {
                nextFailureWarning = Time.unscaledTime + 5f;
                BloodlinkPlugin.Instance?.LogPresentationWarning(
                    "Removed a failed remote explosion visual: " + error.GetType().Name + ": " + error.Message);
            }
        }

        // ScaleNFade.Start fades its own copy of the material.
        internal void CaptureFade(Renderer renderer) { if (renderer != null) materials.Observe(renderer.sharedMaterial); }
        internal void CaptureMaterial(Explosion explosion)
        {
            if (!renderers.TryGetValue(explosion, out var entry) || entry.Renderer == null) return;
            var material = entry.Renderer.sharedMaterial;
            // Explosion.Start/Update explicitly create these material instances.
            // Never destroy the authored shared material from the loaded prefab.
            if (material != null) materials.Observe(material);
            // Start first clones Renderer.material, stores that clone in
            // originalMaterial, then replaces the renderer with a white shell.
            // Observing only sharedMaterial misses this first allocation.
            if(explosion.originalMaterial!=null)materials.Observe(explosion.originalMaterial);
        }
        private void Update()
        {
            // A paused game can retain the native effect until play resumes.
            // Hitstop/time-scale errors otherwise cannot keep a cosmetic forever.
            bool suspended=MonoSingleton<OptionsManager>.TryGetInstance(out var options)&&options!=null&&
                RemoteExplosionLifetimePolicy.SuspendCleanup(options.paused,options.pauseMenu!=null&&options.pauseMenu.activeInHierarchy);
            remaining-=RemoteExplosionLifetimePolicy.CleanupStep(Time.deltaTime,Time.unscaledDeltaTime,suspended);
            if (Time.unscaledTime >= inspectAt)
            {
                inspectAt = Time.unscaledTime + .2f;
                foreach (var explosion in renderers.Keys) if (explosion != null) CaptureMaterial(explosion);
            }
            FadeLights();
            if (remaining <= 0) Destroy(gameObject);
        }
        private void OnDestroy()
        {
            lit.Remove(this);
            foreach (var explosion in renderers.Keys) if (explosion != null) CaptureMaterial(explosion);
            foreach (var material in materials.Owned) if (material != null) Destroy(material);
            materials.Clear(); renderers.Clear();
        }
    }

    [HarmonyPatch]
    internal static class RemoteExplosionFailureCleanupPatch
    {
        private static IEnumerable<System.Reflection.MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(Explosion), "Start");
            yield return AccessTools.Method(typeof(Explosion), "Update");
            yield return AccessTools.Method(typeof(Explosion), "FixedUpdate");
        }

        private static Exception Finalizer(Explosion __instance, Exception __exception)
        {
            if (__exception == null || __instance == null) return __exception;
            var lifetime = __instance.GetComponentInParent<RemoteEnemyExplosionLifetime>(true);
            if (lifetime == null) return __exception;
            lifetime.Abort(__exception);
            return null;
        }
    }

    [HarmonyPatch(typeof(Explosion), "Start")]
    internal static class RemoteExplosionMaterialOwnershipPatch
    {
        private static void Postfix(Explosion __instance)
        {
            var plugin = BloodlinkPlugin.Instance;
            if (plugin == null || !plugin.IsConnected || plugin.IsHost) return;
            __instance.GetComponentInParent<RemoteEnemyExplosionLifetime>(true)?.CaptureMaterial(__instance);
        }
    }
    [HarmonyPatch(typeof(ScaleNFade), "Start")]
    internal static class RemoteExplosionFadeOwnershipPatch
    {
        private static void Postfix(ScaleNFade __instance)
        {
            var plugin = BloodlinkPlugin.Instance;
            if (plugin == null || !plugin.IsConnected || plugin.IsHost || __instance.rend == null) return;
            __instance.GetComponentInParent<RemoteEnemyExplosionLifetime>(true)?.CaptureFade(__instance.rend);
        }
    }
    [HarmonyPatch(typeof(Explosion), "Collide")]
    internal static class RemoteExplosionDamageAuthorityPatch
    {
        private static bool Prefix(Explosion __instance)
        {
            var plugin = BloodlinkPlugin.Instance;
            return plugin == null || !plugin.IsConnected || plugin.IsHost ||
                __instance.GetComponentInParent<RemoteEnemyExplosionLifetime>(true) == null;
        }
    }
}
