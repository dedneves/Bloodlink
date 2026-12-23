using System.Collections.Generic;
using HarmonyLib;
using ULTRAKILL.Bloodlink.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ULTRAKILL.Bloodlink.Levels
{
    // Scene-independent host watchdog. Ownership comes from authored arena/wave
    // links or a locked gate's GoreZone, never from the whole level being empty.
    internal static class ArenaIntegrityMonitor
    {
        private sealed class Member { internal EnemyIdentifier Enemy; internal int Id; }
        private sealed class Encounter
        {
            internal readonly HashSet<Door> Doors = new HashSet<Door>();
            internal readonly HashSet<Door> ForcedClosed = new HashSet<Door>();
            internal readonly Dictionary<int, Member> Members = new Dictionary<int, Member>();
            internal readonly HashSet<GameObject> Roots = new HashSet<GameObject>();
            internal readonly HashSet<ActivateNextWave> Waves = new HashSet<ActivateNextWave>();
            internal readonly HashSet<ActivateNextWaveHP> HealthWaves = new HashSet<ActivateNextWaveHP>();
            internal readonly HashSet<ActivateArena> Arenas = new HashSet<ActivateArena>();
            internal readonly HashSet<GoreZone> Zones = new HashSet<GoreZone>();
            internal bool Retired;
            internal float EmptySince = -1f, NativeOutroSince = -1f, RetryAfter, NextMemberScan;
            internal bool InvalidGraph;
        }
        private static readonly List<Encounter> encounters = new List<Encounter>();
        private static readonly Dictionary<Door, Encounter> owners = new Dictionary<Door, Encounter>();
        private static float nextTick, nextDiscovery;
        private static int discoveryStage;
        private static readonly List<GoreZone> zoneScratch = new List<GoreZone>();
        private static readonly List<EnemyIdentifier> memberScratch = new List<EnemyIdentifier>();
        private static int repairs;
        internal static string Diagnostics => "arena-watch: groups=" + encounters.Count + ", repairs=" + repairs;
        private static BloodlinkPlugin Plugin => BloodlinkPlugin.Instance;
        private static bool Host => Plugin != null && Plugin.IsConnected && Plugin.IsHost;
        internal static void Reset() { encounters.Clear(); owners.Clear(); nextTick = nextDiscovery = 0; discoveryStage = 0; repairs = 0; zoneScratch.Clear(); memberScratch.Clear(); }
        private static bool InScene(Component c) => c != null && c.gameObject.scene == SceneManager.GetActiveScene();
        private static Encounter ForDoors(Door[] doors)
        {
            Encounter e = null;
            if (doors != null) foreach (var door in doors) if (door != null && owners.TryGetValue(door, out e)) break;
            if (e == null) { e = new Encounter(); encounters.Add(e); }
            AddDoors(e, doors);
            return e;
        }
        internal static void ObserveArena(ActivateArena arena)
        {
            if (!Host || !InScene(arena) || arena.forEnemy) return;
            var e = ForDoors(arena.doors); e.Arenas.Add(arena);
            var zone = arena.GetComponentInParent<GoreZone>(); if (zone != null) e.Zones.Add(zone);
            if (arena.enemies != null) foreach (var root in arena.enemies) AddRoot(e, root);
        }
        internal static void ObserveLock(Door door, bool forced = false)
        {
            if (!Host || !InScene(door) || (!door.locked && !forced)) return;
            if (owners.TryGetValue(door, out var existing)) { if (forced) existing.ForcedClosed.Add(door); return; }
            var zone = door.GetComponentInParent<GoreZone>();
            // A puzzle/key lock without identified combatants is not an arena.
            if (zone == null || door.locks.Count > 0) return;
            // A GoreZone with a live enemy is not enough evidence that this
            // door belongs to a combat encounter: button/switch/sealed puzzle
            // doors share rooms with enemies too. Only doors whose controllers
            // are authored as combat gates (enemyIn) take the watchdog path;
            // arena doors already arrive through ObserveArena's authored links.
            if (!HasCombatController(door)) return;
            bool combat = false;
            ActiveEnemies(zone, lockScratch);
            foreach (var enemy in lockScratch) if (!enemy.dead) { combat = true; break; }
            lockScratch.Clear();
            if (!combat) return;
            var e = ForDoors(new[] { door }); e.Zones.Add(zone); if (forced) e.ForcedClosed.Add(door);
            AddRoot(e, zone.gameObject);
        }
        // A room holds thousands of objects and a few enemies: ask the live index
        // which enemies are in it instead of walking the room every two seconds.
        private static readonly List<EnemyIdentifier> lockScratch = new List<EnemyIdentifier>();
        private static void ActiveEnemies(GoreZone zone, List<EnemyIdentifier> result)
        {
            result.Clear();
            if (SceneIndex.TryLive<EnemyIdentifier>(out var live))
            {
                foreach (var enemy in live)
                    if (enemy != null && enemy.gameObject.activeInHierarchy && enemy.GetComponentInParent<GoreZone>() == zone) result.Add(enemy);
                return;
            }
            zone.GetComponentsInChildren(false, result);
            for (int i = result.Count - 1; i >= 0; i--)
                if (result[i] == null || result[i].GetComponentInParent<GoreZone>() != zone) result.RemoveAt(i);
        }
        private static T[] Under<T>(GameObject root) where T : MonoBehaviour
        {
            // Only for whole rooms, and only when the index already knows clones.
            if (root.GetComponent<GoreZone>() == null || !SceneIndex.TryLive<T>(out var live, true)) return root.GetComponentsInChildren<T>(true);
            var found = new List<T>();
            foreach (var item in live) if (item != null && item.transform.IsChildOf(root.transform)) found.Add(item);
            return found.ToArray();
        }
        private static bool HasCombatController(Door door)
        {
            if (door.docons == null) return false;
            foreach (var controller in door.docons) if (controller != null && controller.enemyIn) return true;
            return false;
        }
        private static void AddRoot(Encounter e, GameObject root)
        {
            if (root == null || root.scene != SceneManager.GetActiveScene() || !e.Roots.Add(root)) return;
            if (e.Roots.Count > 2048) { e.InvalidGraph = true; return; }
            foreach (var enemy in Under<EnemyIdentifier>(root))
            {
                if (!InScene(enemy)) continue;
                int id = enemy.GetInstanceID();
                if (!e.Members.ContainsKey(id))
                {
                    e.Members.Add(id, new Member { Enemy = enemy, Id = id });
                    AddRoots(e, enemy.activateOnDeath);
                    if (enemy.onDeath != null)
                        for (int n = 0; n < enemy.onDeath.GetPersistentEventCount(); n++)
                        {
                            var target = enemy.onDeath.GetPersistentTarget(n);
                            string method = enemy.onDeath.GetPersistentMethodName(n);
                            if (target is GameObject go && method == "SetActive") AddRoot(e, go);
                            else if (target is ActivateArena arena && method == "Activate") AddRoot(e, arena.gameObject);
                            else if (target is ObjectActivator activator && method == "Activate") AddRoots(e, activator.events.toActivateObjects);
                        }
                }
            }
            foreach (var arena in Under<ActivateArena>(root))
            {
                if (arena.forEnemy || !e.Arenas.Add(arena)) continue;
                AddDoors(e, arena.doors); AddRoots(e, arena.enemies);
            }
            foreach (var wave in Under<ActivateNextWave>(root))
            {
                if (!e.Waves.Add(wave)) continue;
                AddDoors(e, wave.doors);
                AddRoots(e, wave.nextEnemies); AddRoots(e, wave.toActivate);
            }
            foreach (var wave in Under<ActivateNextWaveHP>(root))
            {
                if (!e.HealthWaves.Add(wave)) continue;
                if (wave.target != null) AddRoot(e, wave.target.gameObject);
                AddDoors(e, wave.doors);
                AddRoots(e, wave.nextEnemies); AddRoots(e, wave.toActivate);
            }
            // The wave controller often lives on the parent of an enemy seed.
            foreach (var wave in root.GetComponentsInParent<ActivateNextWave>(true)) AddRoot(e, wave.gameObject);
            foreach (var wave in root.GetComponentsInParent<ActivateNextWaveHP>(true)) AddRoot(e, wave.gameObject);
        }
        private static void AddRoots(Encounter e, GameObject[] roots) { if (roots != null) foreach (var root in roots) AddRoot(e, root); }
        private static void AddDoors(Encounter e, Door[] doors)
        {
            if (doors == null) return;
            foreach (var door in doors)
            {
                if (!InScene(door)) continue;
                if (owners.TryGetValue(door, out var other) && other != e && !other.Retired)
                {
                    // A later wave may reuse doors from multiple groups. Union
                    // their evidence so the smaller group cannot unlock early.
                    other.Retired = true;
                    e.Doors.UnionWith(other.Doors); e.ForcedClosed.UnionWith(other.ForcedClosed);
                    foreach (var pair in other.Members) if (!e.Members.ContainsKey(pair.Key)) e.Members.Add(pair.Key, pair.Value);
                    e.Roots.UnionWith(other.Roots); e.Waves.UnionWith(other.Waves);
                    e.HealthWaves.UnionWith(other.HealthWaves); e.Arenas.UnionWith(other.Arenas); e.Zones.UnionWith(other.Zones);
                    e.InvalidGraph |= other.InvalidGraph; e.EmptySince = -1;
                    foreach (var shared in other.Doors) if (shared != null) owners[shared] = e;
                }
                e.Doors.Add(door); owners[door] = e;
            }
        }
        private static bool Dead(Member m)
        {
            if (WaveIntegrityVerifier.IsConfirmedDead(m.Id)) return true;
            if (m.Enemy == null) return false; // Missing is not evidence of death.
            if (m.Enemy.dead) return true;
            var v2 = m.Enemy.GetComponent<V2>();
            // Knockout / firstPhase=false is not the end of the 4-4 chase.
            return v2 != null && v2.secondEncounter && v2.dead;
        }
        internal static bool HasPrimeOutro(EnemyIdentifier enemy)
        {
            if (enemy == null || !enemy.dead || !enemy.gameObject.activeInHierarchy) return false;
            if (enemy.enemyType == EnemyType.MinosPrime)
            { var prime = enemy.GetComponent<MinosPrime>(); return prime != null && prime.bossVersion && !prime.activated; }
            if (enemy.enemyType == EnemyType.SisyphusPrime)
            { var prime = enemy.GetComponent<SisyphusPrime>(); return prime != null && prime.bossVersion && !prime.activated; }
            return false;
        }
        private static bool Pending(Encounter e)
        {
            bool outro = false;
            foreach (var member in e.Members.Values) if (HasPrimeOutro(member.Enemy)) { outro = true; break; }
            if (!outro) e.NativeOutroSince = -1f;
            else
            {
                if (e.NativeOutroSince < 0f) e.NativeOutroSince = Time.time;
                if (ArenaGatePolicy.AwaitNativeOutro(true, Time.time - e.NativeOutroSince)) return true;
            }
            foreach (var arena in e.Arenas) if (arena != null && arena.IsInvoking("SpawnEnemy")) return true;
            foreach (var wave in e.Waves)
                if (wave != null && (!wave.activated || wave.IsInvoking("SpawnEnemy") || wave.IsInvoking("EndWaves"))) return true;
            foreach (var wave in e.HealthWaves)
                if (wave != null && (!wave.activated || wave.IsInvoking("SpawnEnemy") || wave.IsInvoking("EndWaves"))) return true;
            return false;
        }
        internal static void Update()
        {
            if (!Host || Plugin.Network.Players.Count <= 1 || !Plugin.Network.SceneSnapshotSyncReady || SceneLoadPatch.BlocksSharedWorldSimulation ||
                LevelExitCoordinator.IsExiting || !string.IsNullOrEmpty(SceneHelper.PendingScene) || Time.timeScale <= 0f || Time.unscaledTime < nextTick) return;
            nextTick = Time.unscaledTime + .5f;
            // The two discovery scans run on separate frames, each only on a frame
            // without another native scan (SceneScanGate); a deferred stage keeps
            // its place and is retried on the next half-second tick.
            if (Time.unscaledTime >= nextDiscovery && discoveryStage == 0 &&
                ULTRAKILL.Bloodlink.Core.SceneQuery.TryFindInActiveScenePeriodic<ActivateArena>(false, out var arenas))
            {
                discoveryStage = 1;
                foreach (var arena in arenas)
                {
                    if(arena==null||!arena.activated)continue;
                    bool needsDiscovery=arena.doors==null||arena.doors.Length==0;
                    if(arena.doors!=null)foreach(var door in arena.doors)
                        if(door!=null&&(door.locked||(owners.TryGetValue(door,out var owner)&&owner.ForcedClosed.Contains(door)&&!door.open)))
                        {needsDiscovery=true;break;}
                    // Native Activate/Close hooks still observe encounters as
                    // they begin. Do not rebuild completed encounter graphs
                    // throughout a large map every five seconds.
                    if(needsDiscovery)ObserveArena(arena);
                }
            }
            else if (discoveryStage == 1 && ULTRAKILL.Bloodlink.Core.SceneQuery.TryFindInActiveScenePeriodic<Door>(false, out var doors))
            {
                discoveryStage = 0;
                nextDiscovery = Time.unscaledTime + 5f;
                foreach (var door in doors) if (door.locked) ObserveLock(door);
            }
            for (int i = encounters.Count - 1; i >= 0; i--)
            {
                var e = encounters[i]; if (e.Retired) { Remove(i); continue; }
                bool locked = false;
                foreach (var door in e.Doors) if (InScene(door) && (door.locked || (e.ForcedClosed.Contains(door) && !door.open))) { locked = true; break; }
                if (!locked) { Remove(i); continue; }
                // Discover runtime spawns in the same room without a global scan.
                if (Time.unscaledTime >= e.NextMemberScan)
                {
                    e.NextMemberScan = Time.unscaledTime + 2f;
                    // AddRoot may merge zones into e.Zones: iterate a copy (reused).
                    zoneScratch.Clear(); zoneScratch.AddRange(e.Zones);
                    foreach (var zone in zoneScratch)
                    {
                        if (zone == null) continue;
                        ActiveEnemies(zone, memberScratch);
                        foreach (var enemy in memberScratch) AddRoot(e, enemy.gameObject);
                    }
                    zoneScratch.Clear(); memberScratch.Clear();
                }
                bool complete = !e.InvalidGraph && e.Members.Count > 0;
                foreach (var member in e.Members.Values) if (!Dead(member)) { complete = false; break; }
                if (!complete || Pending(e)) { e.EmptySince = -1; continue; }
                if (e.EmptySince < 0) { e.EmptySince = Time.time; continue; }
                if (Time.time - e.EmptySince < 3f || Time.unscaledTime < e.RetryAfter) continue;
                int opened = 0; bool failed = false;
                foreach (var door in e.Doors)
                {
                    if (!InScene(door) || (!door.locked && (!e.ForcedClosed.Contains(door) || door.open))) continue;
                    try
                    {
                        // Skull/key puzzles stay fully native: the combat-end
                        // rule must never clear locks or replicate an Unlock for
                        // a door that still has pending skulls.
                        if (ArenaGatePolicy.SkullLockPending(door.locks.Count, door.openLocks)) continue;
                        e.ForcedClosed.Add(door);
                        door.Unlock();
                        RoomStreaming.OpenForPlayer(door, Plugin.Network.LocalPlayerId, true, true);
                        Plugin.BroadcastDoorMutation(door, DoorMutation.Unlock);
                        opened++;
                    }
                    catch (System.Exception error)
                    {
                        failed = true;
                        Plugin.LogLevelTransition("Arena gate repair will retry: " + door.name + ": " + error.Message);
                    }
                }
                if (failed) { e.RetryAfter = Time.unscaledTime + 5f; continue; }
                repairs++;
                Plugin.NotifyArenaReleased(opened);
                Plugin.LogLevelTransition("Arena watchdog repaired " + opened + " gates after " + e.Members.Count + " confirmed deaths.");
                Remove(i);
            }
        }
        private static void Remove(int index)
        {
            var e = encounters[index];
            foreach (var door in e.Doors) if (door != null && owners.TryGetValue(door, out var owner) && owner == e) owners.Remove(door);
            encounters.RemoveAt(index);
        }
    }
    [HarmonyPatch(typeof(ActivateArena), nameof(ActivateArena.Activate))]
    internal static class ArenaWatchActivationPatch
    {
        private static void Prefix(ActivateArena __instance) { ArenaIntegrityMonitor.ObserveArena(__instance); }
    }
    [HarmonyPatch(typeof(Door), nameof(Door.Close))]
    internal static class ArenaWatchForcedClosePatch
    {
        private static void Postfix(Door __instance, bool force)
        {
            bool combat = force;
            if (!combat && __instance.docons != null)
                foreach (var controller in __instance.docons) if (controller != null && controller.enemyIn) { combat = true; break; }
            if (combat) ArenaIntegrityMonitor.ObserveLock(__instance, true);
        }
    }
    [HarmonyPatch(typeof(Door), nameof(Door.Lock))]
    internal static class ArenaWatchLockPatch
    {
        private static void Postfix(Door __instance) { ArenaIntegrityMonitor.ObserveLock(__instance); }
    }
}
