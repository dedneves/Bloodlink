using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;
namespace ULTRAKILL.Bloodlink.Levels
{
    [HarmonyPatch(typeof(ObjectActivator), nameof(ObjectActivator.Activate), new[] { typeof(bool) })]
    internal static class SharedActivatorStartPatch
    {
        private static Exception Finalizer(Exception __exception, bool __state) { if (__state) ItemSync.EndScenario(__exception); return __exception; }
        private static bool Prefix(ObjectActivator __instance, bool ignoreDisabled, out bool __state)
        { __state = false; var p = BloodlinkPlugin.Instance; return p == null || p.NativeMechanisms.BeforeActivator(__instance, true, ignoreDisabled, out __state); }
        private static void Postfix(ObjectActivator __instance, bool __state) => BloodlinkPlugin.Instance?.NativeMechanisms.AfterActivator(__instance, true, __state);
    }
    [HarmonyPatch(typeof(ObjectActivator), nameof(ObjectActivator.Deactivate))]
    internal static class SharedActivatorStopPatch
    {
        private static Exception Finalizer(Exception __exception, bool __state) { if (__state) ItemSync.EndScenario(__exception); return __exception; }
        private static bool Prefix(ObjectActivator __instance, out bool __state)
        { __state = false; var p = BloodlinkPlugin.Instance; return p == null || p.NativeMechanisms.BeforeActivator(__instance, false, false, out __state); }
        private static void Postfix(ObjectActivator __instance, bool __state) => BloodlinkPlugin.Instance?.NativeMechanisms.AfterActivator(__instance, false, __state);
    }
    [HarmonyPatch]
    internal static class SharedActivatorContactsPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        { yield return AccessTools.Method(typeof(ObjectActivator), "OnTriggerEnter"); yield return AccessTools.Method(typeof(ObjectActivator), "OnTriggerExit"); }
        private static bool Prefix(ObjectActivator __instance)
        {
            var p = BloodlinkPlugin.Instance;
            return p == null || (p.IsHost && __instance.forEnemies) || !p.NativeMechanisms.OwnsActivator(__instance);
        }
    }
    [HarmonyPatch(typeof(ObjectActivator), "get_playerDead")]
    internal static class SharedActivatorAlivePatch
    {
        private static void Postfix(ObjectActivator __instance, ref bool __result)
        { var p = BloodlinkPlugin.Instance; if (p != null && p.NativeMechanisms.OwnsActivator(__instance)) __result = !NativeMechanismCoordinator.PartyAlive(p.Network); }
    }
    [HarmonyPatch(typeof(ObjectActivator), "Update")]
    internal static class SharedActivatorDecisionPatch
    {
        private static bool Prefix(ObjectActivator __instance)
        { var p = BloodlinkPlugin.Instance; return p == null || p.IsHost || !p.NativeMechanisms.OwnsActivator(__instance); }
    }
    internal struct SecretMechanismCall { internal int Before; internal bool Scope; }
    [HarmonyPatch(typeof(SecretCode), nameof(SecretCode.Input), new[] { typeof(char) })]
    internal static class SharedSecretInputPatch
    {
        private static Exception Finalizer(Exception __exception, SecretMechanismCall __state) { if (__state.Scope) ItemSync.EndScenario(__exception); return __exception; }
        private static bool Prefix(SecretCode __instance, char entry, out SecretMechanismCall __state)
        { __state = default; var p = BloodlinkPlugin.Instance; return p == null || p.NativeMechanisms.BeforeCode(__instance, MechanismAction.Input, entry, out __state.Before, out __state.Scope); }
        private static void Postfix(SecretCode __instance, char entry, SecretMechanismCall __state) => BloodlinkPlugin.Instance?.NativeMechanisms.AfterCode(__instance, MechanismAction.Input, entry, __state.Before);
    }
    [HarmonyPatch(typeof(SecretCode), nameof(SecretCode.Reset))]
    internal static class SharedSecretResetPatch
    {
        private static Exception Finalizer(Exception __exception, SecretMechanismCall __state) { if (__state.Scope) ItemSync.EndScenario(__exception); return __exception; }
        private static bool Prefix(SecretCode __instance, out SecretMechanismCall __state)
        { __state = default; var p = BloodlinkPlugin.Instance; return p == null || p.NativeMechanisms.BeforeCode(__instance, MechanismAction.Reset, 0, out __state.Before, out __state.Scope); }
        private static void Postfix(SecretCode __instance, SecretMechanismCall __state) => BloodlinkPlugin.Instance?.NativeMechanisms.AfterCode(__instance, MechanismAction.Reset, 0, __state.Before);
    }
    [HarmonyPatch(typeof(TerribleTasteBook), nameof(TerribleTasteBook.ActivateBookShelf))]
    internal static class SharedBookshelfPatch
    {
        private static bool Prefix(TerribleTasteBook __instance)
        { var p = BloodlinkPlugin.Instance; return p == null || p.NativeMechanisms.BeforeBook(__instance); }
    }
    [HarmonyPatch]
    internal static class SharedPlatformSimulationPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(MovingPlatform), "FixedUpdate");
            yield return AccessTools.Method(typeof(MovingPlatform), "NextPoint");
            yield return AccessTools.Method(typeof(MovingPlatform), "MoveToCurrentPoint");
            yield return AccessTools.Method(typeof(MovingPlatform), nameof(MovingPlatform.ResetPosition));
        }
        private static bool Prefix(MovingPlatform __instance)
        { var p = BloodlinkPlugin.Instance; return p == null || p.IsHost || !p.NativeMechanisms.OwnsPlatform(__instance); }
    }
    [HarmonyPatch(typeof(MovingPlatform), nameof(MovingPlatform.StartMoving))]
    internal static class SharedPlatformStartPatch
    { private static bool Prefix(MovingPlatform __instance) => BloodlinkPlugin.Instance == null || BloodlinkPlugin.Instance.NativeMechanisms.BeforePlatformCommand(__instance, MechanismAction.PlatformStart, 0); }
    [HarmonyPatch(typeof(MovingPlatform), nameof(MovingPlatform.StopMoving))]
    internal static class SharedPlatformStopPatch
    { private static bool Prefix(MovingPlatform __instance) => BloodlinkPlugin.Instance == null || BloodlinkPlugin.Instance.NativeMechanisms.BeforePlatformCommand(__instance, MechanismAction.PlatformStop, 0); }
    [HarmonyPatch(typeof(MovingPlatform), nameof(MovingPlatform.SkipWait))]
    internal static class SharedPlatformSkipPatch
    { private static bool Prefix(MovingPlatform __instance) => BloodlinkPlugin.Instance == null || BloodlinkPlugin.Instance.NativeMechanisms.BeforePlatformCommand(__instance, MechanismAction.PlatformSkip, 0); }
    [HarmonyPatch(typeof(MovingPlatform), nameof(MovingPlatform.TeleportToPoint))]
    internal static class SharedPlatformTeleportPatch
    { private static bool Prefix(MovingPlatform __instance, int newPoint) => BloodlinkPlugin.Instance == null || BloodlinkPlugin.Instance.NativeMechanisms.BeforePlatformCommand(__instance, MechanismAction.PlatformTeleport, newPoint); }
    [HarmonyPatch(typeof(MovingPlatform), nameof(MovingPlatform.MoveFastTo))]
    internal static class SharedPlatformMovePatch
    { private static bool Prefix(MovingPlatform __instance, int newPoint) => BloodlinkPlugin.Instance == null || BloodlinkPlugin.Instance.NativeMechanisms.BeforePlatformCommand(__instance, MechanismAction.PlatformMove, newPoint); }

    [HarmonyPatch(typeof(Elevator), "FixedUpdate")]
    internal static class SharedElevatorSimulationPatch
    { private static bool Prefix(Elevator __instance) => BloodlinkPlugin.Instance == null || BloodlinkPlugin.Instance.IsHost || !BloodlinkPlugin.Instance.NativeMechanisms.OwnsElevator(__instance); }
    [HarmonyPatch(typeof(Elevator), nameof(Elevator.MoveToFloor))]
    internal static class SharedElevatorMovePatch
    { private static bool Prefix(Elevator __instance, int target) => BloodlinkPlugin.Instance == null || BloodlinkPlugin.Instance.NativeMechanisms.BeforeElevatorCommand(__instance, MechanismAction.ElevatorMove, target); }
    [HarmonyPatch(typeof(Elevator), nameof(Elevator.TeleportToFloor))]
    internal static class SharedElevatorTeleportPatch
    { private static bool Prefix(Elevator __instance, int target) => BloodlinkPlugin.Instance == null || BloodlinkPlugin.Instance.NativeMechanisms.BeforeElevatorCommand(__instance, MechanismAction.ElevatorTeleport, target); }

}
