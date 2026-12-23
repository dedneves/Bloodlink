using System;
using System.Collections.Generic;
using HarmonyLib;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Enemies;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Levels
{
    internal static class CyberGrindSync
    {
        private static readonly Dictionary<ArenaPattern, uint> patternKeys = new Dictionary<ArenaPattern, uint>();
        private static int publishedWave, publishedRemaining, pendingWave, pendingRemaining, appliedWave, displayedRemaining;
        private static uint publishedPattern, pendingPattern, appliedPattern;
        private static float nextCheck;
        private static uint missingPattern;

        internal static bool Connected => BloodlinkPlugin.Instance?.IsConnected == true &&
            SceneObjectIdentity.IsCurrentScene(SecretMissionCatalog.CyberGrindScene);
        internal static bool IsReplica => Connected && !BloodlinkPlugin.Instance.IsHost;

        internal static void Reset()
        {
            patternKeys.Clear();
            publishedWave = publishedRemaining = pendingWave = pendingRemaining = appliedWave = 0;
            publishedPattern = pendingPattern = appliedPattern = missingPattern = 0;
            displayedRemaining = -1;
            nextCheck = 0f;
        }

        private static uint GetPatternKey(ArenaPattern pattern)
        {
            if (pattern == null) return 0;
            if (!patternKeys.TryGetValue(pattern, out uint key))
            {
                key = EnemyIdentityKey.HashPath(pattern.name + "\n" + pattern.heights + "\n" + pattern.prefabs);
                patternKeys[pattern] = key;
            }
            return key;
        }

        internal static void Receive(byte[] payload)
        {
            if (!IsReplica) return;
            CyberGrindStateCodec.Decode(payload, out int wave, out uint pattern, out int remaining);
            if (wave < pendingWave) return;
            pendingWave = wave;
            pendingPattern = pattern;
            pendingRemaining = remaining;
        }

        internal static void Update(NetworkService network)
        {
            if (!Connected || !network.SceneSnapshotSyncReady || SceneLoadPatch.BlocksSharedWorldSimulation ||
                Time.unscaledTime < nextCheck || !MonoSingleton<EndlessGrid>.TryGetInstance(out var grid) || grid == null) return;
            nextCheck = Time.unscaledTime + .15f;
            if (network.IsHost)
            {
                if (network.Players.Count > 1) Publish(network, grid);
            }
            else if (pendingWave > 0 && grid.cubes != null) Apply(grid);
        }

        internal static void SendCurrent(NetworkService network, uint recipient)
        {
            if (network.IsHost && Connected && MonoSingleton<EndlessGrid>.TryGetInstance(out var grid) && grid != null)
                Publish(network, grid, recipient);
        }

        private static void Publish(NetworkService network, EndlessGrid grid, uint recipient = 0)
        {
            int wave = grid.currentWave;
            uint pattern = GetPatternKey(grid.currentPattern);
            if (wave <= 0 || pattern == 0 || grid.anw == null) return;
            int remaining = Math.Max(0, grid.tempEnemyAmount - grid.anw.deadEnemies);
            if (recipient == 0 && (wave, pattern, remaining) == (publishedWave, publishedPattern, publishedRemaining)) return;
            var bytes = CyberGrindStateCodec.Encode(wave, pattern, remaining);
            if (recipient != 0) network.SendToPlayer(recipient, MessageType.CyberGrindState, bytes);
            else
            {
                network.BroadcastReliable(MessageType.CyberGrindState, bytes);
                publishedWave = wave;
                publishedPattern = pattern;
                publishedRemaining = remaining;
            }
        }

        private static void Apply(EndlessGrid grid)
        {
            if (appliedWave != pendingWave || appliedPattern != pendingPattern)
            {
                if (missingPattern == pendingPattern) return;
                ArenaPattern pattern = null;
                if (grid.patterns != null)
                    foreach (var candidate in grid.patterns)
                        if (GetPatternKey(candidate) == pendingPattern) { pattern = candidate; break; }
                if (pattern == null)
                {
                    missingPattern = pendingPattern;
                    BloodlinkPlugin.Instance.LogPresentationWarning("Cyber Grind pattern is unavailable in this installation.");
                    return;
                }
                // Finish or retire existing cube movements before applying the
                // next pattern. Only the host's wave logic can spawn enemies.
                foreach (var row in grid.cubes)
                    foreach (var cube in row)
                    {
                        cube.CancelInvoke("StartMoving");
                        cube.active = false;
                    }
                foreach (var prop in grid.spawnedPrefabs)
                    if (prop != null && prop.TryGetComponent<EndlessPrefabAnimator>(out var animator)) animator.reverse = true;
                grid.spawnedPrefabs.Clear();
                grid.incompleteBlocks = grid.incompletePrefabs = 0;
                grid.points = 0; // Prevent the native 'H' tile from spawning an extra Mass.
                grid.currentWave = pendingWave;
                var trigger = grid.GetComponent<Collider>();
                if (trigger != null) trigger.enabled = false;
                bool custom = grid.customPatternMode;
                grid.customPatternMode = false;
                try { grid.LoadPattern(pattern); }
                finally { grid.customPatternMode = custom; }
                grid.SetGlowColor(roundDown: pendingWave % 5 != 0);
                foreach (var material in grid.mats)
                    if (material != null) material.SetColor(UKShaderProperties.EmissiveColor, grid.targetColor);
                appliedWave = pendingWave;
                appliedPattern = pendingPattern;
                if (grid.waveNumberText != null)
                {
                    grid.waveNumberText.transform.parent.parent.gameObject.SetActive(true);
                    grid.waveNumberText.text = pendingWave.ToString();
                }
            }
            if (grid.enemiesLeftText != null && displayedRemaining != pendingRemaining)
            {
                grid.enemiesLeftText.text = pendingRemaining.ToString();
                displayedRemaining = pendingRemaining;
            }
        }
    }

    [HarmonyPatch(typeof(EndlessGrid), "Update")]
    internal static class CyberGrindNativeUpdatePatch
    {
        private static bool Prefix() => !CyberGrindSync.IsReplica;
    }

    [HarmonyPatch(typeof(EndlessGrid), "OnTriggerEnter")]
    internal static class CyberGrindArenaEntryPatch
    {
        private static bool Prefix() => !CyberGrindSync.IsReplica;
    }

    [HarmonyPatch(typeof(EndlessGrid), "GetEnemies")]
    internal static class CyberGrindEnemyRosterPatch
    {
        private static bool Prefix() => !CyberGrindSync.IsReplica;
    }

    [HarmonyPatch(typeof(EndlessGrid), "NextWave")]
    internal static class CyberGrindWavePatch
    {
        private static bool Prefix(EndlessGrid __instance, out bool __state)
        {
            __state = __instance.customPatternMode;
            if (CyberGrindSync.IsReplica) return false;
            if (CyberGrindSync.Connected) __instance.customPatternMode = false;
            return true;
        }

        private static void Finalizer(EndlessGrid __instance, bool __state) => __instance.customPatternMode = __state;
    }

    [HarmonyPatch(typeof(FinalCyberRank), nameof(FinalCyberRank.GameOver))]
    internal static class CyberGrindScorePatch
    {
        // Individual deaths use BLOODLINK spectating. A cooperative match must
        // not stop the group or write its result to the player's solo ranking.
        private static bool Prefix() => !CyberGrindSync.Connected;
    }

    [HarmonyPatch(typeof(Sandbox.Arm.SandboxArm), "Update")]
    internal static class SandboxArmOwnershipPatch
    {
        internal static bool Prefix()
        {
            var plugin = BloodlinkPlugin.Instance;
            return plugin == null || !plugin.IsConnected || plugin.IsHost ||
                !SceneObjectIdentity.IsCurrentScene(SecretMissionCatalog.SandboxScene);
        }
    }

    [HarmonyPatch(typeof(Sandbox.Arm.SandboxArm), "FixedUpdate")]
    internal static class SandboxArmPhysicsOwnershipPatch
    {
        private static bool Prefix() => SandboxArmOwnershipPatch.Prefix();
    }
}
