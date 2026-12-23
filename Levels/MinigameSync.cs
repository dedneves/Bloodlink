using System.Collections.Generic;
using HarmonyLib;
using ULTRAKILL.Bloodlink.Combat;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Networking;
using ULTRAKILL.Bloodlink.Players;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Levels
{
    // The parts of a level that only ever looked at the local player. Whoever
    // causes one reports it, the host passes it on, and every machine runs the
    // same native reaction.
    internal static class MinigameSync
    {
        private const float PollInterval = .25f, ToolInterval = .1f, ToolHeartbeat = 1f;
        private static readonly WeaponFireRateLimiter receiveRate = new WeaponFireRateLimiter(40, 160);
        private static readonly Dictionary<uint, RemoteLevelTool> tools = new Dictionary<uint, RemoteLevelTool>();
        // What the host sent a joining player before START.
        private static readonly List<byte[]> early = new List<byte[]>();
        private static bool applying;
        private static float nextPoll, nextTool, toolHeartbeat;
        private static int challenge = -1;
        private static GameObject toolWeapon;
        private static Washer washer;
        private static Vacuum vacuum;
        private static FishingRodWeapon rod;
        private static MinigameEvent lastTool;

        private static BloodlinkPlugin Plugin => BloodlinkPlugin.Instance;
        private static bool Shared => Plugin != null && Plugin.IsConnected && Plugin.Network.SceneSnapshotSyncReady &&
            !SceneLoadPatch.BlocksSharedWorldSimulation && string.IsNullOrEmpty(SceneHelper.PendingScene);
        internal static bool IsGuest => Plugin != null && Plugin.IsConnected && !Plugin.IsHost;
        private static bool Reports => !applying && Shared && Plugin.Network.Players.Count > 1;

        internal static void Report(MinigameEvent value) { if (Reports) Relay(MinigameCodec.Encode(value), 0); }
        private static void Relay(byte[] payload, uint except)
        {
            var network = Plugin.Network;
            if (!network.IsHost) { network.SendToHost(MessageType.Minigame, payload); return; }
            foreach (var id in network.Players.Keys)
                if (id != network.LocalPlayerId && id != except) network.SendToPlayer(id, MessageType.Minigame, payload);
        }
        internal static bool TryName(Component target, MinigameEventKind kind, out MinigameEvent value)
        {
            value = default;
            if (!Shared || !SceneObjectIdentity.TryBuild(target, out var scene, out var path, out var index)) return false;
            value = new MinigameEvent { Kind = kind, Scene = scene, Path = path, Component = index };
            return true;
        }
        internal static void Report(Component target, MinigameEventKind kind) { if (Reports && TryName(target, kind, out var value)) Report(value); }

        internal static void Update()
        {
            if (!Shared) { if (tools.Count != 0) ClearTools(); return; }
            if (early.Count != 0)
            {
                var waiting = early.ToArray(); early.Clear();
                foreach (var payload in waiting)
                    try { Receive(1, payload); }
                    catch (System.IO.InvalidDataException error) { Debug.LogWarning("Bloodlink skipped a level state: " + error.Message); }
            }
            foreach (var pair in tools)
                if (pair.Value != null && Plugin.Network.Players.TryGetValue(pair.Key, out var player)) pair.Value.Follow(player);
            float now = Time.unscaledTime;
            if (now >= nextTool) { nextTool = now + ToolInterval; ReportTool(now); }
            if (now < nextPoll) return;
            nextPoll = now + PollInterval;
            PollChallenge();
            CleaningSync.Poll();
        }

        internal static void Receive(uint sender, byte[] payload)
        {
            var network = Plugin.Network;
            if (network.IsHost)
            { if (!network.Players.ContainsKey(sender) || !receiveRate.TryAccept(sender, Time.unscaledTime)) return; }
            else if (sender != 1) return;
            var value = MinigameCodec.Decode(payload);
            if (network.IsHost) value.Player = sender;
            if (!Shared)
            {
                if (!network.IsHost && value.Kind != MinigameEventKind.Tool && early.Count < 512) early.Add(payload);
                return;
            }
            if (value.Scene != null && !SceneObjectIdentity.IsCurrentScene(value.Scene)) return;
            applying = true;
            try { Apply(value); }
            finally { applying = false; }
            // The challenge goes back to its sender too: two changes that
            // crossed on the way have to end the same everywhere.
            if (network.IsHost) Relay(MinigameCodec.Encode(value), value.Kind == MinigameEventKind.Challenge ? 0 : sender);
        }

        private static void Apply(MinigameEvent value)
        {
            switch (value.Kind)
            {
                case MinigameEventKind.Challenge: ApplyChallenge(value.Flags); break;
                case MinigameEventKind.FishFound: ApplyFish(value); break;
                case MinigameEventKind.CutsceneSkip:
                    var cutscene = SceneObjectIdentity.Resolve<CutsceneSkip>(value.Scene, value.Path, value.Component);
                    if (cutscene != null) Skip(cutscene);
                    break;
                case MinigameEventKind.Crushers:
                    var crushers = SceneObjectIdentity.Resolve<ScriptActivator>(value.Scene, value.Path, value.Component);
                    if (crushers == null) break;
                    foreach (var piston in crushers.pistons) if (piston != null) piston.off = false;
                    foreach (var pillar in crushers.lightpillars) if (pillar != null) pillar.ActivatePillar();
                    Object.Destroy(crushers);
                    break;
                case MinigameEventKind.GhostKilled:
                    var ghost = SceneObjectIdentity.Resolve<GhostDrone>(value.Scene, value.Path, value.Component);
                    if (ghost != null) ghost.KillGhost();
                    break;
                case MinigameEventKind.CorkPulled:
                    CleaningSync.PullCork(SceneObjectIdentity.Resolve<Cork>(value.Scene, value.Path, value.Component));
                    break;
                case MinigameEventKind.SurfaceClean: CleaningSync.CleanSurface(value.Index); break;
                case MinigameEventKind.LitterClean: CleaningSync.CleanLitter(value.Index); break;
                case MinigameEventKind.Tool:
                    if (value.Player == Plugin.Network.LocalPlayerId || !Plugin.Network.Players.TryGetValue(value.Player, out var player)) break;
                    if (!tools.TryGetValue(value.Player, out var tool) || tool == null)
                    {
                        if (value.Tool == MinigameTool.None) break;
                        tools[value.Player] = tool = RemoteLevelTool.Create(value.Player);
                    }
                    tool.Show(value, player);
                    break;
            }
        }

        // ---- Challenge: one per party. Everybody's save gets it. ----
        private static int Challenge
        {
            get => !MonoSingleton<ChallengeManager>.TryGetInstance(out var manager) || manager == null ? -1 :
                (manager.challengeDone ? 1 : 0) | (manager.challengeFailed ? 2 : 0) | (manager.challengeFailedPermanently ? 4 : 0);
        }
        private static void PollChallenge()
        {
            int current = Challenge;
            if (current < 0 || current == challenge) return;
            bool first = challenge < 0; challenge = current;
            // The state a level starts with is the same on every machine.
            if (!first) Report(new MinigameEvent { Kind = MinigameEventKind.Challenge, Flags = (byte)current });
        }
        private static void ApplyChallenge(byte flags)
        {
            if (!MonoSingleton<ChallengeManager>.TryGetInstance(out var manager) || manager == null) return;
            manager.challengeDone = (flags & 1) != 0; manager.challengeFailed = (flags & 2) != 0; manager.challengeFailedPermanently = (flags & 4) != 0;
            challenge = flags;
        }

        // ---- Cutscenes ----
        internal static void Skip(CutsceneSkip cutscene)
        {
            bool waited = cutscene.waitingForInput;
            cutscene.waitingForInput = false; cutscene.printLengthOfCutscene = false;
            if (IsGuest) Plugin.NativeMechanisms.ReplayAuthoritative(cutscene.onSkip); else cutscene.onSkip.Invoke();
            if (MonoSingleton<CutsceneSkipText>.TryGetInstance(out var text) && text != null) text.Hide();
            float left = waited ? cutscene.timeLeft : 0f;
            if (left <= 0f) return;
            MonoSingleton<StatsManager>.Instance.seconds += left;
            MonoSingleton<WeaponCharges>.Instance.Charge(left);
        }

        // ---- 5-S ----
        private static List<FishObject> Fishes()
        {
            var list = new List<FishObject>();
            if (MonoSingleton<FishManager>.TryGetInstance(out var manager) && manager != null) list.AddRange(manager.recognizedFishes.Keys);
            return list;
        }
        internal static FishObject Fish(int index) { var list = Fishes(); return index < list.Count ? list[index] : null; }
        internal static void FishFound(FishObject fish)
        {
            int index = Reports ? Fishes().IndexOf(fish) : -1;
            if (index >= 0) Report(new MinigameEvent { Kind = MinigameEventKind.FishFound, Index = (ushort)index, Player = Plugin.Network.LocalPlayerId });
        }
        private static void ApplyFish(MinigameEvent value)
        {
            var fish = Fish(value.Index);
            if (fish == null || !MonoSingleton<FishManager>.Instance.UnlockFish(fish) || value.Player == 0) return;
            var name = Plugin.Network.Players.TryGetValue(value.Player, out var player) ? player.PlayerName : null;
            if (!string.IsNullOrEmpty(name)) Plugin.AddSystemChat("fish" + value.Index, name + " CAUGHT: " + fish.fishName, name + " PESCOU: " + fish.fishName, 0f);
        }

        // ---- The tool in this player's hands ----
        private static void ReportTool(float now)
        {
            var guns = MonoSingleton<GunControl>.Instance;
            var weapon = guns != null ? guns.currentWeapon : null;
            if (weapon != toolWeapon)
            {
                toolWeapon = weapon;
                washer = weapon != null ? weapon.GetComponentInChildren<Washer>(true) : null;
                vacuum = weapon != null ? weapon.GetComponentInChildren<Vacuum>(true) : null;
                rod = weapon != null && washer == null ? weapon.GetComponent<FishingRodWeapon>() : null;
            }
            var value = new MinigameEvent { Kind = MinigameEventKind.Tool, Index = MinigameEvent.NoFish, Player = Plugin.Network.LocalPlayerId };
            if (weapon != null && weapon.activeInHierarchy)
            {
                if (washer != null && washer.isSpraying) { value.Tool = MinigameTool.Washer; value.Flags = (byte)washer.nozzleMode; }
                else if (vacuum != null && (vacuum._isSucking || vacuum._isBlowing)) value.Tool = vacuum._isBlowing ? MinigameTool.Blower : MinigameTool.Vacuum;
                else if (rod != null && rod.spawnedBaitCon != null && rod.spawnedBaitCon.baitPoint != null)
                {
                    value.Tool = MinigameTool.FishingRod; value.Point = rod.spawnedBaitCon.baitPoint.position;
                    if (rod.spawnedBaitCon.returnToRod && rod.hookedFishe != null)
                    { int fish = Fishes().IndexOf(rod.hookedFishe.fish); if (fish >= 0) value.Index = (ushort)fish; }
                }
            }
            bool same = value.Tool == lastTool.Tool && value.Flags == lastTool.Flags && value.Index == lastTool.Index && (value.Point - lastTool.Point).sqrMagnitude < .0025f;
            if (same && (value.Tool == MinigameTool.None || now < toolHeartbeat)) return;
            lastTool = value; toolHeartbeat = now + ToolHeartbeat;
            Report(value);
        }

        internal static void SendCurrent(uint player)
        {
            void Send(MinigameEvent value) => Plugin.Network.SendToPlayer(player, MessageType.Minigame, MinigameCodec.Encode(value));
            int current = Challenge;
            if (current >= 0) Send(new MinigameEvent { Kind = MinigameEventKind.Challenge, Flags = (byte)current });
            if (MonoSingleton<FishManager>.TryGetInstance(out var manager) && manager != null)
            {
                int index = 0;
                foreach (var found in manager.recognizedFishes.Values)
                { if (found) Send(new MinigameEvent { Kind = MinigameEventKind.FishFound, Index = (ushort)index }); index++; }
            }
            CleaningSync.SendCurrent(Send);
        }

        internal static void RemovePlayer(uint player)
        {
            receiveRate.Remove(player);
            if (tools.TryGetValue(player, out var tool) && tool != null) Object.Destroy(tool.gameObject);
            tools.Remove(player);
        }
        private static void ClearTools()
        {
            foreach (var tool in tools.Values) if (tool != null) Object.Destroy(tool.gameObject);
            tools.Clear();
        }
        internal static void Reset()
        {
            ClearTools(); CleaningSync.Reset(); RemoteLevelTool.Forget(); early.Clear();
            challenge = -1; nextPoll = nextTool = toolHeartbeat = 0f; lastTool = default; applying = false;
            toolWeapon = null; washer = null; vacuum = null; rod = null;
        }
    }

    // 7-S. Blood lands in slightly different places on every machine, so the
    // last drop one player cannot see would keep the whole house dirty: a
    // surface or a room that is clean for one of them is clean for all.
    internal static class CleaningSync
    {
        private static readonly List<BloodAbsorber> surfaces = new List<BloodAbsorber>();
        private static bool[] dirty = new bool[0], litter = new bool[0];
        private static Cork[] corks;
        private static MinigameEvent[] corkNames;
        private static BloodCheckerManager house;

        private static bool Find()
        {
            if (!MonoSingleton<BloodCheckerManager>.TryGetInstance(out var found) || found == null || found.rooms.Count == 0) return false;
            if (found == house) return true;
            house = found; surfaces.Clear();
            foreach (var room in found.trackedRooms) if (found.rooms.TryGetValue(room, out var absorbers)) surfaces.AddRange(absorbers);
            dirty = new bool[surfaces.Count]; litter = new bool[found.trackedRooms.Count];
            corks = Object.FindObjectsOfType<Cork>(true); corkNames = new MinigameEvent[corks.Length];
            return true;
        }

        internal static void Poll()
        {
            if (!Find()) return;
            for (int i = 0; i < corks.Length; i++)
            {
                // The cork removes itself a second after it comes loose.
                if (corks[i] == null) continue;
                if (!corks[i].disallowWiggle) { if (corkNames[i].Path == null) MinigameSync.TryName(corks[i], MinigameEventKind.CorkPulled, out corkNames[i]); continue; }
                corks[i] = null;
                if (corkNames[i].Path != null) MinigameSync.Report(corkNames[i]);
            }
            if (!house.startedWashing) return;
            for (int i = 0; i < surfaces.Count; i++)
            {
                var surface = surfaces[i];
                if (surface == null) continue;
                // 999 until the first measurement comes back from the graphics card.
                if (!surface.isCompleted) { if (surface.fillAmount < 900f && surface.fillAmount >= surface.forgivenessCutoff) dirty[i] = true; continue; }
                if (dirty[i]) { dirty[i] = false; MinigameSync.Report(new MinigameEvent { Kind = MinigameEventKind.SurfaceClean, Index = (ushort)i }); }
            }
            for (int i = 0; i < litter.Length && i < house.roomLitterCounts.Length; i++)
            {
                if (house.roomLitterCounts[i] > 0) litter[i] = true;
                else if (litter[i]) { litter[i] = false; MinigameSync.Report(new MinigameEvent { Kind = MinigameEventKind.LitterClean, Index = (ushort)i }); }
            }
        }

        internal static void CleanSurface(int index)
        {
            if (!Find() || index >= surfaces.Count || surfaces[index] == null || surfaces[index].isCompleted || surfaces[index].bloodMap == null) return;
            // Its own check then finds nothing left and finishes it natively.
            surfaces[index].InitializeRTs(); dirty[index] = false;
        }
        internal static void CleanLitter(int index)
        {
            if (!Find() || index >= house.trackedRooms.Count) return;
            var room = house.trackedRooms[index]; litter[index] = false;
            foreach (var gore in new List<GoreSplatter>(house.roomGore[room])) Repool(gore);
            foreach (var limb in new List<EnemyIdentifierIdentifier>(house.roomGibs[room])) Discard(limb);
            // Its next count would hand whatever is still listed to the pool again.
            house.roomGore[room].Clear(); house.roomGibs[room].Clear();
            if (house.pond == null || house.pond.owningRoom != room) return;
            foreach (var item in new List<GameObject>(house.pondLitter))
                if (item != null) { if (item.TryGetComponent<GoreSplatter>(out var gore)) Repool(gore); else Discard(item.GetComponent<EnemyIdentifierIdentifier>()); }
            house.pondLitter.Clear();
        }
        // The house forgets finished litter a little later than it removes it;
        // the same piece handed to the pool twice would come out of it twice.
        private static void Repool(GoreSplatter gore) { if (gore != null && gore.gameObject.activeInHierarchy) gore.Repool(); }
        private static void Discard(EnemyIdentifierIdentifier limb)
        { if (limb != null && limb.gameObject.activeInHierarchy && limb.TryGetComponent<Collider>(out var collider)) GibDestroyer.LimbBegone(collider); }

        internal static void PullCork(Cork cork)
        {
            if (cork == null || cork.disallowWiggle) return;
            if (cork.rb != null) { cork.rb.isKinematic = false; cork.rb.AddForce(Vector3.up); }
            if (cork.floater != null) cork.floater.enabled = true;
            if (cork.vortex != null) cork.vortex.SetActive(true);
            if (cork.tinter != null) cork.tinter.isDraining = true;
            cork.disallowWiggle = true;
            if (corks != null) for (int i = 0; i < corks.Length; i++) if (corks[i] == cork) corks[i] = null;
            Object.Destroy(cork);
        }

        internal static void SendCurrent(System.Action<MinigameEvent> send)
        {
            if (!Find() || !house.startedWashing) return;
            for (int i = 0; i < surfaces.Count; i++) if (surfaces[i] != null && surfaces[i].isCompleted) send(new MinigameEvent { Kind = MinigameEventKind.SurfaceClean, Index = (ushort)i });
            for (int i = 0; i < litter.Length && i < house.roomLitterCounts.Length; i++) if (house.roomLitterCounts[i] <= 0) send(new MinigameEvent { Kind = MinigameEventKind.LitterClean, Index = (ushort)i });
            for (int i = 0; i < corks.Length; i++) if (corks[i] == null && corkNames[i].Path != null) send(corkNames[i]);
        }
        internal static void Reset() { surfaces.Clear(); house = null; corks = null; corkNames = null; dirty = new bool[0]; litter = new bool[0]; }
    }

    [HarmonyPatch(typeof(CutsceneSkip), "LateUpdate")]
    internal static class SharedCutsceneSkipPatch
    {
        private static bool Prefix(CutsceneSkip __instance)
        {
            var plugin = BloodlinkPlugin.Instance;
            if (plugin == null || !plugin.IsConnected) return true;
            if (!__instance.waitingForInput || !MonoSingleton<InputManager>.Instance.InputSource.Pause.WasPerformedThisFrame) return false;
            if (MonoSingleton<OptionsManager>.Instance.paused) MonoSingleton<OptionsManager>.Instance.UnPause();
            // Named before the skip: it may destroy the object that carries it.
            bool named = MinigameSync.TryName(__instance, MinigameEventKind.CutsceneSkip, out var value);
            MinigameSync.Skip(__instance);
            if (named) MinigameSync.Report(value);
            return false;
        }
    }

    [HarmonyPatch(typeof(ScriptActivator), "OnTriggerEnter")]
    internal static class SharedCrusherTriggerPatch
    {
        private static void Prefix(ScriptActivator __instance, Collider other)
        { if (other.gameObject.CompareTag("Player")) MinigameSync.Report(__instance, MinigameEventKind.Crushers); }
    }

    [HarmonyPatch(typeof(GhostDrone), nameof(GhostDrone.KillGhost))]
    internal static class SharedGhostDeathPatch
    { private static void Prefix(GhostDrone __instance) => MinigameSync.Report(__instance, MinigameEventKind.GhostKilled); }

    [HarmonyPatch(typeof(FishManager), nameof(FishManager.UnlockFish))]
    internal static class SharedFishPatch
    { private static void Postfix(FishObject fish, bool __result) { if (__result) MinigameSync.FishFound(fish); } }

    // The kill count and the exit belong to the host. A guest's own idea of
    // them would argue with the shared challenge and open the house early.
    [HarmonyPatch(typeof(KillAmountChallenge), "Update")]
    internal static class SharedKillChallengePatch
    { private static bool Prefix() => !MinigameSync.IsGuest; }

    [HarmonyPatch(typeof(BloodCheckerManager), "CheckLevelCompletion")]
    internal static class SharedCleanHousePatch
    {
        private static bool Prefix(BloodCheckerManager __instance)
        {
            if (!MinigameSync.IsGuest) return true;
            foreach (var room in __instance.trackedRooms) __instance.IsRoomCompleted(room);
            return false;
        }
    }
}
