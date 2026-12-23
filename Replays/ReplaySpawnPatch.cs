using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
namespace ULTRAKILL.Bloodlink.Replays
{
    // Spawned gameplay objects (enemies, projectiles, blood, explosions, beams,
    // gore) are queued for incremental registration; the postfix itself is O(1).
    [HarmonyPatch]
    internal static class ReplaySpawnPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            var targets = new[]
            {
                AccessTools.Method(typeof(EnemyIdentifier),"OnEnable"),
                AccessTools.Method(typeof(Projectile),"OnEnable"),
                AccessTools.Method(typeof(Bloodsplatter),"OnEnable"),
                AccessTools.Method(typeof(Explosion),"Start"),
                AccessTools.Method(typeof(Coin),"Start"),
                AccessTools.Method(typeof(Nail),"Start"),
                AccessTools.Method(typeof(Chainsaw),"Start"),
                AccessTools.Method(typeof(Grenade),"Start"),
                AccessTools.Method(typeof(Cannonball),"Start"),
                AccessTools.Method(typeof(GasolineProjectile),"Start"),
                AccessTools.Method(typeof(RevolverBeam),"Start"),
                AccessTools.Method(typeof(ContinuousBeam),"Start"),
                AccessTools.Method(typeof(Harpoon),"Start"),
                AccessTools.Method(typeof(Landmine),"Start"),
                AccessTools.Method(typeof(ExplosionController),"Start"),
                AccessTools.Method(typeof(GoreSplatter),"OnEnable"),
                AccessTools.Method(typeof(PhysicalShockwave),"Start"),
                AccessTools.Method(typeof(VirtueInsignia),"Start"),
                AccessTools.Method(typeof(LightningStrikeExplosive),"Start"),
            };
            // A renamed native method must not abort the whole patch class.
            foreach (var target in targets) if (target != null && target.DeclaringType != null) yield return target;
        }
        // A recorder fault must never surface inside native gameplay code.
        private static void Postfix(Component __instance) { try { Core.BloodlinkPlugin.Instance?.TrackReplaySpawn(__instance); } catch (Exception) { } }
    }

    // Pooled gibs are handed out by BloodsplatterManager.GetGib without an
    // OnEnable on a hooked type; the caller then places and re-parents them.
    [HarmonyPatch]
    internal static class ReplayGibPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        { var target = AccessTools.Method(typeof(BloodsplatterManager), "GetGib"); if (target != null) yield return target; }
        private static void Postfix(GameObject __result)
        { try { if (__result != null) Core.BloodlinkPlugin.Instance?.TrackReplaySpawn(__result.transform); } catch (Exception) { } }
    }

    // Glass: Shatter destroys the panes (end of frame) and instantiates the
    // shatter particle under the glass. Before this hook the panes vanished
    // only when the slow sweep reached them, and the particle object was
    // found by the 15 s rescan (if it still existed), recorded as ambient.
    [HarmonyPatch]
    internal static class ReplayGlassPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        { var target = AccessTools.Method(typeof(Glass), "Shatter"); if (target != null) yield return target; }
        private static void Prefix(Glass __instance, out bool __state)
        {
            __state = false;
            try { if (__instance != null && !__instance.broken) { __state = true; Core.BloodlinkPlugin.Instance?.MarkReplaySubtreeChanged(__instance.transform); } }
            catch (Exception) { }
        }
        private static void Postfix(Glass __instance, bool __state)
        {
            if (!__state || __instance == null || !__instance.broken) return;
            try
            {
                var plugin = Core.BloodlinkPlugin.Instance; var transform = __instance.transform;
                // Object.Instantiate(shatterParticle, transform) appended it last.
                if (plugin != null && transform.childCount > 0) plugin.TrackReplaySpawn(transform.GetChild(transform.childCount - 1));
            }
            catch (Exception) { }
        }
    }

    // Breakable: children with rigidbodies are re-parented as debris, the
    // object is destroyed, activateOnBreak/destroyOnBreak toggle, and the
    // break particle is instantiated at the scene root (CreateParticle).
    [HarmonyPatch]
    internal static class ReplayBreakablePatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        { var target = AccessTools.Method(typeof(Breakable), "Break", new[] { typeof(float) }); if (target != null) yield return target; }
        private static void Prefix(Breakable __instance, out bool __state)
        {
            __state = false;
            try { if (__instance != null && !__instance.broken) { __state = true; Core.BloodlinkPlugin.Instance?.MarkReplaySubtreeChanged(__instance.transform); } }
            catch (Exception) { }
        }
        private static void Postfix(Breakable __instance, bool __state)
        {
            if (!__state || __instance == null || !__instance.broken) return;
            try
            {
                var plugin = Core.BloodlinkPlugin.Instance; if (plugin == null) return;
                plugin.MarkReplayObjectsChanged(__instance.activateOnBreak);
                plugin.MarkReplayObjectsChanged(__instance.destroyOnBreak);
            }
            catch (Exception) { }
        }
    }

    [HarmonyPatch]
    internal static class ReplayBreakableParticlePatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        { var target = AccessTools.Method(typeof(Breakable), "CreateParticle"); if (target != null) yield return target; }
        internal static GameObject Instantiate(GameObject prefab, Vector3 position, Quaternion rotation)
        {
            var created = UnityEngine.Object.Instantiate(prefab, position, rotation);
            try { if (created != null) Core.BloodlinkPlugin.Instance?.TrackReplaySpawn(created.transform); } catch (Exception) { }
            return created;
        }
        // Only the exact Instantiate<GameObject>(GameObject, Vector3, Quaternion)
        // call is redirected; anything else in the method is left untouched.
        internal static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
            Redirect(instructions, AccessTools.Method(typeof(ReplayBreakableParticlePatch), nameof(Instantiate)));
        internal static IEnumerable<CodeInstruction> Redirect(IEnumerable<CodeInstruction> instructions, MethodInfo helper)
        {
            foreach (var instruction in instructions)
            {
                if (instruction.operand is MethodInfo method && method.DeclaringType == typeof(UnityEngine.Object) && method.Name == "Instantiate" && method.IsGenericMethod &&
                    method.GetGenericArguments()[0] == typeof(GameObject))
                {
                    var parameters = method.GetParameters();
                    if (parameters.Length == 3 && parameters[1].ParameterType == typeof(Vector3) && parameters[2].ParameterType == typeof(Quaternion))
                    { instruction.opcode = OpCodes.Call; instruction.operand = helper; }
                }
                yield return instruction;
            }
        }
    }

    // The flash of the recording player's own guns is a loose object without a
    // script of its own; a rescan finds it long after it is gone. Other players'
    // flashes and every enemy's are reported where they are created.
    [HarmonyPatch]
    internal static class ReplayMuzzleFlashPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            var targets = new[]
            {
                AccessTools.Method(typeof(Shotgun), "Shoot"), AccessTools.Method(typeof(Shotgun), "ShootSinks"),
                AccessTools.Method(typeof(Nailgun), "Shoot"), AccessTools.Method(typeof(Nailgun), "BurstFire"), AccessTools.Method(typeof(Nailgun), "SuperSaw"),
                AccessTools.Method(typeof(RocketLauncher), "Shoot"), AccessTools.Method(typeof(RocketLauncher), "ShootCannonball"),
            };
            foreach (var target in targets) if (target != null) yield return target;
        }
        internal static GameObject Instantiate(GameObject prefab, Vector3 position, Quaternion rotation)
        {
            var created = UnityEngine.Object.Instantiate(prefab, position, rotation);
            // Bullets have a body and report themselves.
            try { if (created != null && created.GetComponent<Rigidbody>() == null) Core.BloodlinkPlugin.Instance?.TrackReplaySpawn(created.transform); } catch (Exception) { }
            return created;
        }
        internal static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
            ReplayBreakableParticlePatch.Redirect(instructions, AccessTools.Method(typeof(ReplayMuzzleFlashPatch), nameof(Instantiate)));
    }

    // Limbs and corpses: native code detaches limbs to the gore zone and gib
    // zone. Poll the touched subtree on the next samples so the re-parent and
    // the scale-to-zero of broken limbs are recorded when they happen.
    [HarmonyPatch]
    internal static class ReplayLimbPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            var targets = new[]
            {
                AccessTools.Method(typeof(EnemyIdentifierIdentifier), "Detach"),
                AccessTools.Method(typeof(EnemyIdentifierIdentifier), "DetachChildren"),
                AccessTools.Method(typeof(EnemyIdentifierIdentifier), "Break", new[] { typeof(bool), typeof(bool) }),
            };
            foreach (var target in targets) if (target != null) yield return target;
        }
        private static void Postfix(Component __instance) => Changed(__instance != null ? __instance.transform : null);
        internal static void Changed(Transform target)
        {
            try { if (target != null) Core.BloodlinkPlugin.Instance?.MarkReplaySubtreeChanged(target); }
            catch (Exception) { }
        }
    }
    [HarmonyPatch(typeof(EnemyIdentifier), nameof(EnemyIdentifier.DestroyLimb))]
    internal static class ReplayDestroyedLimbPatch
    {
        private static void Postfix(EnemyIdentifier __instance, Transform __0) => ReplayLimbPatch.Changed(__0 != null ? __0 : __instance != null ? __instance.transform : null);
    }

    // Scripted room/door toggles are the state changes a budgeted sweep would
    // otherwise notice late. Mark exactly the touched objects for the next
    // sample; the hook does no capture work itself.
    [HarmonyPatch]
    internal static class ReplayActivationPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            var targets = new[]
            {
                AccessTools.Method(typeof(UltrakillEvent), "Invoke"),
                AccessTools.Method(typeof(UltrakillEvent), "Revert"),
            };
            foreach (var target in targets) if (target != null) yield return target;
        }
        private static void Postfix(UltrakillEvent __instance)
        {
            var plugin = Core.BloodlinkPlugin.Instance;
            if (plugin == null || __instance == null) return;
            try { plugin.MarkReplayObjectsChanged(__instance.toActivateObjects); plugin.MarkReplayObjectsChanged(__instance.toDisActivateObjects); }
            catch (Exception) { }
        }
    }

    [HarmonyPatch]
    internal static class ReplayDoorPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            var targets = new[] { AccessTools.Method(typeof(Door), "Open"), AccessTools.Method(typeof(Door), "Close") };
            foreach (var target in targets) if (target != null) yield return target;
        }
        private static void Postfix(Door __instance)
        {
            var plugin = Core.BloodlinkPlugin.Instance;
            if (plugin == null || __instance == null) return;
            try
            {
                plugin.MarkReplaySubtreeChanged(__instance.transform);
                plugin.MarkReplayObjectsChanged(__instance.activatedRooms);
                plugin.MarkReplayObjectsChanged(__instance.deactivatedRooms);
            }
            catch (Exception) { }
        }
    }
}
