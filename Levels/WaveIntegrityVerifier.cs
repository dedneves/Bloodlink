using System;
using System.Collections.Generic;
using HarmonyLib;
using ULTRAKILL.Bloodlink.Core;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Levels
{
    // Repair only counts whose original slots are all identifiable enemies.
    // Missing/inactive objects alone never count as kills (boss phases use both).
    [HarmonyPatch(typeof(ActivateNextWave), "Awake")]
    internal static class ObserveWaveBeforeDeathsPatch
    {
        private static void Postfix(ActivateNextWave __instance)
        {
            var p = BloodlinkPlugin.Instance;
            if (p != null && p.IsConnected && p.IsHost) WaveIntegrityVerifier.Observe(__instance);
        }
    }
    internal static class WaveIntegrityVerifier
    {
        private sealed class Observation
        {
            internal ActivateNextWave Wave;
            internal EnemyIdentifier[] Enemies;
            internal int[] InstanceIds;
            internal DeathMarker[] Markers;
            internal float NativeOutroSince = -1f;
        }
        private static readonly Dictionary<int, Observation> waves = new Dictionary<int, Observation>();
        private static readonly HashSet<int> confirmedDeaths = new HashSet<int>();
        // A wave whose children hold no slot of its own (nested waves, empty
        // bookkeeping parents) produced no observation and was walked again,
        // with GetComponentsInChildren and two GetComponentInParent per enemy,
        // every second for the whole level. Remember the child count that gave
        // nothing and walk it again when its direct children change, or after
        // ten seconds in case a slot appeared deeper in the hierarchy.
        private static readonly Dictionary<int, (int Children, float RetryAt)> emptyObservations = new Dictionary<int, (int, float)>();
        private static readonly List<int> expiredScratch = new List<int>();
        private static float nextScan;
        internal static bool IsConfirmedDead(int id) => confirmedDeaths.Contains(id);
        internal static void Reset() { waves.Clear(); confirmedDeaths.Clear(); emptyObservations.Clear(); expiredScratch.Clear(); nextScan = 0f; ArenaIntegrityMonitor.Reset(); }
        internal static void RecordDeath(EnemyIdentifier enemy) { if (enemy != null) confirmedDeaths.Add(enemy.GetInstanceID()); }
        internal static void Observe(ActivateNextWave wave)
        {
            if (wave == null || wave.activated || wave.enemyCount <= 0 || waves.ContainsKey(wave.GetInstanceID())) return;
            int childCount = wave.transform.childCount;
            if (emptyObservations.TryGetValue(wave.GetInstanceID(), out var empty) && empty.Children == childCount && Time.unscaledTime < empty.RetryAt) return;
            // Not every child of a wave is an enemy slot. DeathMarker and other
            // authored bookkeeping objects live under the same transform; the
            // old childCount check silently disabled repair for 0-4 Wave 2 and
            // similar arenas. Collect the actual EnemyIdentifier slots instead.
            var enemies = new List<EnemyIdentifier>(Math.Max(1, wave.enemyCount));
            var ids = new List<int>(Math.Max(1, wave.enemyCount));
            var markers = new List<DeathMarker>();
            for (var i = 0; i < wave.transform.childCount; i++)
            {
                var candidates = wave.transform.GetChild(i).GetComponentsInChildren<EnemyIdentifier>(true);
                if (candidates.Length == 0)
                {
                    var marker = wave.transform.GetChild(i).GetComponent<DeathMarker>();
                    if (marker != null && marker.GetComponentInParent<ActivateNextWave>() != null && marker.GetComponentInParent<ActivateNextWave>().transform == wave.transform) markers.Add(marker);
                    continue;
                }
                foreach (var candidate in candidates)
                {
                    if (candidate == null || (candidate.GetComponentInParent<ActivateNextWave>() == null || candidate.GetComponentInParent<ActivateNextWave>().transform != wave.transform) || candidate.dontCountAsKills || ids.Contains(candidate.GetInstanceID())) continue;
                    // Bosses can be observed safely: only EI.dead or a committed
                    // ProcessDeath counts; health zero, phase hides and null do not.
                    enemies.Add(candidate); ids.Add(candidate.GetInstanceID());
                }
            }
            // The authored count may include non-enemy bookkeeping children. A
            // complete observation requires one identifiable enemy per required
            // kill; fewer are left to the native wave, more are not invented.
            if (enemies.Count > 0 || markers.Count > 0)
            {
                emptyObservations.Remove(wave.GetInstanceID());
                waves[wave.GetInstanceID()] = new Observation { Wave = wave, Enemies = enemies.ToArray(), InstanceIds = ids.ToArray(), Markers = markers.ToArray() };
            }
            else if (emptyObservations.Count < 4096) emptyObservations[wave.GetInstanceID()] = (childCount, Time.unscaledTime + 10f);
        }
        internal static void Update(BloodlinkPlugin plugin)
        {
            if (!plugin.IsHost || !plugin.IsConnected || !plugin.Network.SceneSnapshotSyncReady ||
                plugin.Network.Players.Count <= 1 ||
                LevelExitCoordinator.IsExiting || Time.unscaledTime < nextScan) return;
            if (!ULTRAKILL.Bloodlink.Core.SceneQuery.TryFindPeriodic<ActivateNextWave>(false, out var found)) return;
            nextScan = Time.unscaledTime + 1f;
            foreach (var wave in found) Observe(wave);
            var expired = expiredScratch; expired.Clear();
            foreach (var pair in waves)
            {
                var observed = pair.Value;
                if (observed.Wave == null || observed.Wave.activated) { expired.Add(pair.Key); continue; }
                bool outro = false;
                foreach (var enemy in observed.Enemies) if (ArenaIntegrityMonitor.HasPrimeOutro(enemy)) { outro = true; break; }
                if (!outro) observed.NativeOutroSince = -1f;
                else
                {
                    if (observed.NativeOutroSince < 0f) observed.NativeOutroSince = Time.time;
                    if (ArenaGatePolicy.AwaitNativeOutro(true, Time.time - observed.NativeOutroSince)) continue;
                }
                var dead = 0;
                for (var i = 0; i < observed.Enemies.Length; i++)
                    if (confirmedDeaths.Contains(observed.InstanceIds[i]) || (observed.Enemies[i] != null && observed.Enemies[i].dead)) dead++;
                // 0-4 has authored DeathMarker bookkeeping slots alongside
                // enemies. Their activated bit is native proof of completion;
                // absence or inactivity is never treated as a kill.
                foreach (var marker in observed.Markers)
                    if (marker != null && marker.activated) dead++;
                dead = Mathf.Min(dead, observed.Wave.enemyCount);
                if (dead <= observed.Wave.deadEnemies) continue;
                observed.Wave.deadEnemies = dead;
                plugin.LogLevelTransition("Repaired wave death count from confirmed host deaths: " + dead + "/" + observed.Wave.enemyCount);
            }
            foreach (var id in expired) waves.Remove(id);
            expired.Clear();
        }
    }
}
