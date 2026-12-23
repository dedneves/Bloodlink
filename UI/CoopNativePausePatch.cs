using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using ULTRAKILL.Bloodlink.Core;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.UI
{
    [HarmonyPatch(typeof(OptionsManager), "LateUpdate")]
    internal static class CoopNativePausePatch
    {
        internal static bool KeepWorldRunning()
        {
            var plugin = BloodlinkPlugin.Instance;
            var network = plugin?.Network;
            if (network == null || !network.IsConnected || !network.SceneSnapshotSyncReady || network.Players.Count <= 1) return false;
            foreach (var player in network.Players.Values)
                if (player != null && player.PlayerId != network.LocalPlayerId && player.Health > 0 &&
                    (player.MovementFlags & 4) == 0 && network.HasFreshPlayerSnapshot(player.PlayerId, 1f)) return true;
            return false;
        }

        private static bool menuFroze;
        private static void SetMenuTimeScale(float timeScale)
        {
            if (timeScale != 0f) { menuFroze = false; Time.timeScale = timeScale; return; }
            if (!KeepWorldRunning()) { menuFroze = true; Time.timeScale = 0f; return; }
            // The other player's snapshots came back while this menu was open: the
            // zero written above would otherwise stay until the menu is closed.
            if (!menuFroze) return;
            menuFroze = false;
            var clock = MonoSingleton<TimeController>.Instance;
            if (clock != null && clock.currentStop <= 0f && Time.timeScale == 0f) Time.timeScale = clock.timeScale * clock.timeScaleModifier;
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var setter = AccessTools.PropertySetter(typeof(Time), nameof(Time.timeScale));
            var route = AccessTools.Method(typeof(CoopNativePausePatch), nameof(SetMenuTimeScale));
            foreach (var instruction in instructions)
                yield return instruction.Calls(setter) ? new CodeInstruction(instruction) { operand = route } : instruction;
        }
    }

    [HarmonyPatch(typeof(TimeController), "FixedUpdate")]
    internal static class CoopTimeControllerPausePatch
    {
        private static bool SimulationPaused(OptionsManager options) => options.paused && !CoopNativePausePatch.KeepWorldRunning();

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var paused = AccessTools.Field(typeof(OptionsManager), nameof(OptionsManager.paused));
            var route = AccessTools.Method(typeof(CoopTimeControllerPausePatch), nameof(SimulationPaused));
            foreach (var instruction in instructions)
                yield return instruction.LoadsField(paused) ? new CodeInstruction(instruction) { opcode = OpCodes.Call, operand = route } : instruction;
        }
    }
}
