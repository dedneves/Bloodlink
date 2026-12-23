using HarmonyLib;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Combat
{
    internal static class SpectatorNativeSafety
    {
        internal static bool HasCameraParent(CameraController controller)
        {
            return controller != null && controller.transform.parent != null;
        }
    }

    // A dead player's body is held still while its owner watches the others. The game
    // kept moving it anyway: refused by the physics engine with a warning 125 times a
    // second, each one written to the log and kept by the in-game console.
    [HarmonyPatch(typeof(NewMovement), "FixedUpdate")]
    internal static class SpectatorBodyStillPatch
    {
        private static bool Prefix(NewMovement __instance)
        {
            var held = Players.SpectatorController.FrozenBody;
            return ReferenceEquals(held, null) || !ReferenceEquals(held, __instance.rb) || !held.isKinematic;
        }
    }

    [HarmonyPatch(typeof(NewMovement), "get_travellerPosition")]
    internal static class TravellerPositionGuardPatch
    {
        private static bool Prefix(NewMovement __instance, ref Vector3 __result)
        {
            if (SpectatorNativeSafety.HasCameraParent(__instance != null ? __instance.cc : null)) return true;
            __result = __instance != null ? __instance.transform.position + Vector3.up : Vector3.zero;
            return false;
        }
    }

    [HarmonyPatch(typeof(CameraController), nameof(CameraController.GetDefaultPos))]
    internal static class CameraDefaultPositionGuardPatch
    {
        private static bool Prefix(CameraController __instance, ref Vector3 __result)
        {
            if (__instance != null && __instance.transform.parent != null) return true;
            __result = __instance != null ? __instance.transform.position : Vector3.zero;
            return false;
        }
    }
}
