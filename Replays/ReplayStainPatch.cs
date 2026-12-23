using System;
using HarmonyLib;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Replays
{
    // Blood on walls and floors is not an object: BloodsplatterManager keeps it
    // in one instanced buffer fed only through BloodstainParent.
    [HarmonyPatch(typeof(BloodstainParent), nameof(BloodstainParent.CreateChild))]
    internal static class ReplayStainCreatePatch
    {
        private static void Prefix(BloodstainParent __instance, Vector3 pos, Vector3 norm)
        { try { Core.BloodlinkPlugin.Instance?.RecordReplayStain(__instance, pos, norm); } catch (Exception) { } }
    }

    [HarmonyPatch(typeof(BloodstainParent), nameof(BloodstainParent.ClearChildren))]
    internal static class ReplayStainParentClearPatch
    {
        private static void Prefix(BloodstainParent __instance)
        { try { Core.BloodlinkPlugin.Instance?.RecordReplayStainParentCleared(__instance); } catch (Exception) { } }
    }

    [HarmonyPatch(typeof(GasolineStain), nameof(GasolineStain.AttachTo))]
    internal static class ReplayGasolinePatch
    {
        private static void Postfix(GasolineStain __instance)
        { try { Core.BloodlinkPlugin.Instance?.RecordReplayGasoline(__instance); } catch (Exception) { } }
    }

    // Flames are pooled: nothing in them runs a hooked Start or OnEnable.
    [HarmonyPatch(typeof(FireObjectPool), nameof(FireObjectPool.GetFire))]
    internal static class ReplayFirePatch
    {
        private static void Postfix(GameObject __result)
        { try { if (__result != null) Core.BloodlinkPlugin.Instance?.TrackReplaySpawn(__result.transform); } catch (Exception) { } }
    }

    [HarmonyPatch(typeof(BloodsplatterManager), nameof(BloodsplatterManager.SaveBloodstains))]
    internal static class ReplayStainSavePatch
    { private static void Postfix() => Core.BloodlinkPlugin.Instance?.RecordReplayStainState("stain-save"); }

    [HarmonyPatch(typeof(BloodsplatterManager), nameof(BloodsplatterManager.LoadBloodstains))]
    internal static class ReplayStainLoadPatch
    { private static void Postfix() => Core.BloodlinkPlugin.Instance?.RecordReplayStainState("stain-load"); }

    [HarmonyPatch(typeof(BloodsplatterManager), nameof(BloodsplatterManager.ClearStains))]
    internal static class ReplayStainClearPatch
    { private static void Postfix() => Core.BloodlinkPlugin.Instance?.RecordReplayStainState("stain-clear"); }
}
