using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Levels
{
    [HarmonyPatch]
    internal static class CampaignGateAuthority
    {
        private static LimboSwitchLock applying;

        private static bool Supported(LimboSwitchLock gate)
        {
            if (gate == null || gate.type == SwitchLockType.None || gate.locks == null) return false;
            int extra = gate.primeBossLocks != null && gate.primeBossLocks.Length != 0 ? 1 : 0;
            return gate.locks.Length > 0 && gate.locks.Length + extra <= 31 &&
                SceneObjectIdentity.HasPrimedIdentity(gate.transform) && !SceneObjectIdentity.IsCheckpointBackup(gate.transform);
        }

        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(LimboSwitchLock), nameof(LimboSwitchLock.CheckSaves));
            yield return AccessTools.Method(typeof(LimboSwitchLock), nameof(LimboSwitchLock.OpenLock));
            yield return AccessTools.Method(typeof(LimboSwitchLock), "CheckLocks");
        }

        private static bool Prefix(LimboSwitchLock __instance)
        {
            var plugin = BloodlinkPlugin.Instance;
            return plugin == null || !plugin.IsConnected || plugin.IsHost || applying == __instance || !Supported(__instance);
        }

        internal static bool Capture(LimboSwitchLock gate, MechanismState state)
        {
            if (!Supported(gate) || gate.lockStates == null) return false;
            int mask = 0;
            for (int i = 0; i < gate.lockStates.Length; i++) if (gate.lockStates[i]) mask |= 1 << i;
            state.Point = mask;
            state.Flags = gate.openedLocks == gate.lockStates.Length ? (byte)1 : (byte)0;
            return true;
        }

        internal static bool Apply(LimboSwitchLock gate, MechanismState state, ref bool opened)
        {
            if (!Supported(gate)) return true;
            if (gate.lockStates == null || gate.block == null || gate.lockIntensities == null) return false;
            bool complete = (state.Flags & 1) != 0;
            int allowedMask = (int)((1u << gate.lockStates.Length) - 1u);
            if ((state.Point & ~allowedMask) != 0 || complete && state.Point != allowedMask) return true;
            for (int i = 0; i < gate.lockStates.Length; i++)
            {
                bool lit = (state.Point & (1 << i)) != 0;
                bool changed = gate.lockStates[i] != lit;
                gate.lockStates[i] = lit;
                if (!changed && (!complete || gate.lockIntensities[i] >= 2f)) continue;
                if (i < gate.locks.Length)
                {
                    if (lit && !complete) continue; // Native Update animates the lock.
                    gate.lockIntensities[i] = lit ? 2f : 0f;
                    SetLight(gate.locks[i], gate.block, gate.lockIntensities[i]);
                }
                else
                {
                    gate.lockIntensities[i] = lit ? 2f : 0f;
                    foreach (var renderer in gate.primeBossLocks)
                        SetLight(renderer, gate.block, gate.lockIntensities[i]);
                }
            }
            if (complete && !opened)
            {
                opened = true;
                gate.openedLocks = gate.lockStates.Length;
                var previous = applying;
                applying = gate;
                try { gate.CheckLocks(); }
                finally { applying = previous; }
            }
            return true;
        }

        private static void SetLight(Renderer renderer, MaterialPropertyBlock block, float intensity)
        {
            if (renderer == null) return;
            renderer.GetPropertyBlock(block);
            block.SetFloat(UKShaderProperties.EmissiveIntensity, intensity);
            renderer.SetPropertyBlock(block);
        }
    }
}
