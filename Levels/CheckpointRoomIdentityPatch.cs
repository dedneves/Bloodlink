using HarmonyLib;
using ULTRAKILL.Bloodlink.Core;

namespace ULTRAKILL.Bloodlink.Levels
{
    internal static class CheckpointRoomIdentity
    {
        internal static void Register(CheckPoint checkpoint, bool roomsReset = false)
        {
            var p = BloodlinkPlugin.Instance;
            if (p == null || !p.IsConnected) return;
            SceneObjectIdentity.RegisterCheckpointRooms(checkpoint);
            if (roomsReset) p.TrackReplayRooms(checkpoint);
            p.InvalidateNativeRoomDiscovery();
            if (!roomsReset) return;
            // Only the rooms this checkpoint restored lost the host's state. What
            // already ran elsewhere must not run a second time.
            var restored = new System.Collections.Generic.List<string>();
            if (checkpoint.newRooms != null)
                foreach (var room in checkpoint.newRooms)
                    if (room != null && SceneObjectIdentity.TryBuildPath(room.transform, out var path)) restored.Add(path);
            NativeEventRelay.OnRoomsReset(restored);
            p.ForgetAppliedRoomState(restored);
            p.ScheduleCheckpointWorldResync();
        }
    }
    [HarmonyPatch(typeof(CheckPoint), "Start")]
    internal static class CheckpointInitialRoomIdentityPatch
    {
        private static void Prefix() => CheckpointIdentityHold.Begin();
        private static void Postfix(CheckPoint __instance) => CheckpointRoomIdentity.Register(__instance);
        private static System.Exception Finalizer(System.Exception __exception)
        { CheckpointIdentityHold.End(); return __exception; }
    }

    // SwordsMachine leaving for its second phase puts fresh copies in place
    // outside of a restart.
    [HarmonyPatch(typeof(CheckPoint), nameof(CheckPoint.UpdateRooms))]
    internal static class CheckpointUpdateRoomsIdentityPatch
    {
        private static int depth;
        private static void Prefix(out bool __state) { CheckpointIdentityHold.Begin(); __state = depth++ == 0; }
        private static void Postfix(CheckPoint __instance, bool __state)
        { if (__state) CheckpointRoomIdentity.Register(__instance, true); }
        private static System.Exception Finalizer(System.Exception __exception)
        { depth = System.Math.Max(0, depth - 1); CheckpointIdentityHold.End(); return __exception; }
    }

    [HarmonyPatch(typeof(CheckPoint), nameof(CheckPoint.ResetRoom))]
    internal static class CheckpointResetRoomIdentityPatch
    {
        private static int depth;
        private static void Prefix(out bool __state) { CheckpointIdentityHold.Begin(); __state = depth++ == 0; }
        private static void Postfix(CheckPoint __instance, bool __state)
        { if (__state) CheckpointRoomIdentity.Register(__instance, true); }
        private static System.Exception Finalizer(System.Exception __exception)
        { depth = System.Math.Max(0, depth - 1); CheckpointIdentityHold.End(); return __exception; }
    }
}
