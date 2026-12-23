using System;
using HarmonyLib;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Networking;

namespace ULTRAKILL.Bloodlink.Levels
{
    [HarmonyPatch(typeof(ItemIdentifier), "PickUp")]
    internal static class ItemPickedUpSyncPatch
    {
        private static bool Prefix(ItemIdentifier __instance, out ItemSync.NativeTransition __state)
        {
            ItemSync.BeginScenario();
            var p = BloodlinkPlugin.Instance;
            __state = p != null ? p.ItemSync.PrepareTransition(__instance, ItemAction.PickUp, p.Network) : null;
            return !ItemSync.IsRestoringHand && (p == null || !p.IsConnected || p.IsHost || ItemSync.IsApplyingRemote);
        }
        private static void Postfix(ItemSync.NativeTransition __state)
        {
            var p = BloodlinkPlugin.Instance;
            if (p != null) p.ItemSync.PublishTransition(__state, p.Network);
        }
        private static Exception Finalizer(Exception __exception) => ItemSync.EndScenario(__exception);
    }
    [HarmonyPatch(typeof(ItemIdentifier), "PutDown")]
    internal static class ItemPutDownSyncPatch
    {
        private static bool Prefix(ItemIdentifier __instance, out ItemSync.NativeTransition __state)
        {
            ItemSync.BeginScenario();
            var p = BloodlinkPlugin.Instance;
            __state = p != null ? p.ItemSync.PrepareTransition(__instance, ItemAction.PutDown, p.Network) : null;
            return !ItemSync.IsRestoringHand && (p == null || !p.IsConnected || p.IsHost || ItemSync.IsApplyingRemote);
        }
        private static void Postfix(ItemSync.NativeTransition __state)
        {
            var p = BloodlinkPlugin.Instance;
            if (p != null) p.ItemSync.PublishTransition(__state, p.Network);
        }
        private static Exception Finalizer(Exception __exception) => ItemSync.EndScenario(__exception);
    }
    [HarmonyPatch(typeof(ItemIdentifier), nameof(ItemIdentifier.CreateCopy))]
    internal static class ItemCopySyncPatch
    { private static void Postfix(ItemIdentifier __instance, ItemIdentifier __result) { var plugin = BloodlinkPlugin.Instance; if (plugin != null) plugin.ItemSync.RegisterCopy(__instance, __result, plugin.Network); } }

    [HarmonyPatch(typeof(ItemPlaceZone), nameof(ItemPlaceZone.CheckItem))]
    internal static class ItemPlaceZoneAuthorityPatch
    {
        private static bool Prefix(bool prelim)
        { var plugin = BloodlinkPlugin.Instance; return prelim || plugin == null || !plugin.IsConnected || plugin.IsHost || ItemSync.IsApplyingRemote; }
    }
    [HarmonyPatch(typeof(Punch), nameof(Punch.ForceHold))]
    internal static class ItemPriorZonePatch
    {
        private static void Prefix(ItemIdentifier itid)
        {
            var p = BloodlinkPlugin.Instance;
            if (p != null && p.IsConnected && !p.IsHost) p.ItemSync.RememberPriorZones(itid);
        }
    }
    [HarmonyPatch(typeof(Punch), nameof(Punch.ForceThrow))]
    internal static class ItemThrowSyncPatch
    {
        private static void Prefix(Punch __instance, out ItemIdentifier __state) { __state = __instance.heldItem; }
        private static void Postfix(ItemIdentifier __state)
        {
            var p = BloodlinkPlugin.Instance;
            if (p != null) p.ItemSync.NotifyThrow(__state, p.Network);
        }
    }
}
