using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Levels;
using ULTRAKILL.Bloodlink.Networking;
using ULTRAKILL.Portal;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Combat
{
    internal static class PropForceBridge
    {
        private static int enemyExplosionDepth;
        internal static bool EnterExplosion(Explosion explosion)
        {
            var p = BloodlinkPlugin.Instance;
            bool suppress = p != null && p.IsConnected && !p.IsHost && (explosion.enemy || explosion.harmless);
            if (suppress) enemyExplosionDepth++;
            return suppress;
        }
        internal static void ExitExplosion(bool entered) { if (entered) enemyExplosionDepth = Math.Max(0, enemyExplosionDepth - 1); }
        private static bool Route(Rigidbody body, Vector3 value, Vector3 point, ForceMode mode, PropForceAction action)
        {
            var p = BloodlinkPlugin.Instance;
            return enemyExplosionDepth == 0 && p != null && p.RoutePropForce(body, value, point, mode, action);
        }
        internal static void Add(Rigidbody body, Vector3 force, ForceMode mode)
        {
            if (body == null) return;
            bool routed = Route(body, force, body.worldCenterOfMass, mode, PropForceAction.Add);
            if (!routed || !body.isKinematic) body.AddForce(force, mode);
        }
        internal static void AddDefault(Rigidbody body, Vector3 force) { Add(body, force, ForceMode.Force); }
        internal static void AtPoint(Rigidbody body, Vector3 force, Vector3 point, ForceMode mode)
        {
            if (body == null) return;
            bool routed = Route(body, force, point, mode, PropForceAction.AtPoint);
            if (!routed || !body.isKinematic) body.AddForceAtPosition(force, point, mode);
        }
        internal static void Velocity(Rigidbody body, Vector3 velocity)
        {
            if (body == null) return;
            bool routed = Route(body, velocity, body.worldCenterOfMass, ForceMode.VelocityChange, PropForceAction.Velocity);
            if (!routed || !body.isKinematic) body.velocity = velocity;
        }
    }

    // Only these managed producers are rewritten. Unity native methods, the
    // assembly as a whole and per-frame reflection are deliberately avoided.
    [HarmonyPatch]
    internal static class PropForceRoutingPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            foreach (var method in AccessTools.GetDeclaredMethods(typeof(PortalUtils)))
                if (method.Name == nameof(PortalUtils.AddForcePortalAware) || method.Name == nameof(PortalUtils.AddForceAtPositionPortalAware)) yield return method;
            yield return AccessTools.Method(typeof(Explosion), "Collide");
            yield return AccessTools.Method(typeof(HookArm), "Update");
            yield return AccessTools.Method(typeof(HookArm), "FixedUpdate");
            yield return AccessTools.Method(typeof(HookArm), "Cancel");
            yield return AccessTools.Method(typeof(Magnet), "Launch");
            yield return AccessTools.Method(typeof(Magnet), "Update");
        }
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var add = AccessTools.Method(typeof(Rigidbody), nameof(Rigidbody.AddForce), new[] { typeof(Vector3), typeof(ForceMode) });
            var addDefault = AccessTools.Method(typeof(Rigidbody), nameof(Rigidbody.AddForce), new[] { typeof(Vector3) });
            var at = AccessTools.Method(typeof(Rigidbody), nameof(Rigidbody.AddForceAtPosition), new[] { typeof(Vector3), typeof(Vector3), typeof(ForceMode) });
            var velocity = AccessTools.PropertySetter(typeof(Rigidbody), nameof(Rigidbody.velocity));
            foreach (var instruction in instructions)
            {
                MethodInfo replacement = null;
                if (instruction.Calls(add)) replacement = AccessTools.Method(typeof(PropForceBridge), nameof(PropForceBridge.Add));
                else if (instruction.Calls(addDefault)) replacement = AccessTools.Method(typeof(PropForceBridge), nameof(PropForceBridge.AddDefault));
                else if (instruction.Calls(at)) replacement = AccessTools.Method(typeof(PropForceBridge), nameof(PropForceBridge.AtPoint));
                else if (instruction.Calls(velocity)) replacement = AccessTools.Method(typeof(PropForceBridge), nameof(PropForceBridge.Velocity));
                if (replacement != null) { instruction.opcode = OpCodes.Call; instruction.operand = replacement; }
                yield return instruction;
            }
        }
    }
    [HarmonyPatch(typeof(Explosion), "Collide")]
    internal static class PropEnemyExplosionScopePatch
    {
        private static void Prefix(Explosion __instance, out bool __state) { __state = PropForceBridge.EnterExplosion(__instance); }
        private static Exception Finalizer(Exception __exception, bool __state)
        { PropForceBridge.ExitExplosion(__state); return __exception; }
    }
}
