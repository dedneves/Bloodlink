using System;
using System.Collections.Generic;
using HarmonyLib;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Levels
{
    // Internal state is separate from GameObject.activeSelf. No arbitrary method
    // names, material resources or portal transforms are accepted over the wire.
    internal static class WorldMechanismSync
    {
        private sealed class Entry
        {
            internal Component Target;
            internal WorldMechanismState Identity, Last;
            internal bool MaterialsActive;
            internal float NextError;
        }
        private static readonly Dictionary<Component, Entry> entries = new Dictionary<Component, Entry>();
        private static readonly List<Entry> ordered = new List<Entry>();
        private static readonly Dictionary<string, WorldMechanismState> pending = new Dictionary<string, WorldMechanismState>(StringComparer.Ordinal);
        private static readonly Dictionary<string, uint> applied = new Dictionary<string, uint>(StringComparer.Ordinal);
        private static readonly List<string> completed = new List<string>();
        private static readonly List<string> pendingKeys = new List<string>();
        private static int discoveryStage, cursor, applyDepth, pendingCursor;
        private static uint revision;
        private static float discoverAt, captureAt;
        private static BloodlinkPlugin Plugin => BloodlinkPlugin.Instance;
        private static bool Ready => Plugin != null && Plugin.IsConnected && Plugin.Network.SceneSnapshotSyncReady &&
            !SceneLoadPatch.BlocksSharedWorldSimulation && string.IsNullOrEmpty(SceneHelper.PendingScene);
        // NativeEventRelay shares this lifecycle (scene load, party restart,
        // disconnect), its join baseline and its client pump.
        internal static void Reset()
        {
            NativeEventRelay.Reset();
            entries.Clear(); ordered.Clear(); pending.Clear(); applied.Clear(); completed.Clear(); pendingKeys.Clear();
            discoveryStage = cursor = applyDepth = pendingCursor = 0; revision = 0; discoverAt = captureAt = 0;
        }
        internal static void InvalidateDiscovery() { discoverAt = 0; discoveryStage = 0; }
        internal static bool Eligible(Component target) => target != null &&
            SceneObjectIdentity.IsCurrentScene(target.gameObject.scene.name) && SceneObjectIdentity.HasPrimedIdentity(target.transform) &&
            !SceneObjectIdentity.IsCheckpointBackup(target.transform) && target.GetComponentInParent<EnemyIdentifier>(true) == null &&
            target.GetComponentInParent<NewMovement>(true) == null && target.GetComponentInParent<Canvas>(true) == null;
        private static string Key(WorldMechanismState state) => state.Path + "|" + (byte)state.Kind + "|" + state.Index;
        private static Entry Register(Component target, WorldMechanismKind kind)
        {
            if (target == null) return null;
            if (entries.TryGetValue(target, out var found)) return found;
            if (!Eligible(target) || entries.Count >= 8192) return null;
            if (!SceneObjectIdentity.TryBuild(target, out var scene, out var path, out var index)) return null;
            var entry = new Entry { Target = target, Identity = new WorldMechanismState { Scene = scene, Path = path, Index = index, Kind = kind } };
            if (target is ChangeMaterials materials) entry.MaterialsActive = MaterialMatches(materials);
            entries[target] = entry; ordered.Add(entry); return entry;
        }
        private static bool MaterialMatches(ChangeMaterials target)
        {
            var renderer = target.GetComponentInParent<Renderer>();
            if (renderer == null || target.materials == null) return false;
            var current = renderer.sharedMaterials;
            if (current.Length != target.materials.Length || current.Length == 0) return false;
            for (int i = 0; i < current.Length; i++) if (current[i] != target.materials[i]) return false;
            return true;
        }
        // Periodic stages take a native scan only on a frame without another
        // one (SceneScanGate) and report false to retry next frame. A join
        // baseline (periodic=false) always scans immediately.
        private static bool Discover(int stage, bool periodic = false)
        {
            switch (stage)
            {
                case 0: return Discover<HookPoint>(WorldMechanismKind.HookPoint, periodic, true);
                case 1: return Discover<ObjectActivationCheck>(WorldMechanismKind.ActivationCheck, periodic, false);
                case 2: return Discover<ChangeMaterials>(WorldMechanismKind.Materials, periodic, false);
                case 3: return Discover<PortalFlipper>(WorldMechanismKind.PortalFlipper, periodic, false);
                default: return Discover<Piston>(WorldMechanismKind.Piston, periodic, false);
            }
        }
        private static bool Discover<T>(WorldMechanismKind kind, bool periodic, bool prune) where T : Component
        {
            T[] found;
            if (!periodic) found = SceneQuery.Find<T>(true);
            else if (!SceneQuery.TryFindPeriodic(true, out found)) return false;
            if (prune)
            {
                for (int i = ordered.Count - 1; i >= 0; i--)
                    if (ordered[i].Target == null) { entries.Remove(ordered[i].Target); ordered.RemoveAt(i); }
                cursor = Math.Min(cursor, ordered.Count);
            }
            foreach (var target in found) Register(target, kind);
            return true;
        }
        private static WorldMechanismState Capture(Entry entry, bool force)
        {
            if (entry.Target == null) return null;
            bool active; float timer = 0f;
            if (entry.Target is Piston piston) return CapturePiston(entry, piston, force);
            if (entry.Target is HookPoint hook) { active = hook.active; timer = Mathf.Clamp(hook.timer, 0, 3600); }
            else if (entry.Target is ObjectActivationCheck check) active = check.readyToActivate;
            else if (entry.Target is PortalFlipper portal) active = portal.invert;
            else active = entry.MaterialsActive;
            if (!force && entry.Last != null && entry.Last.Active == active &&
                Mathf.Abs(entry.Last.Timer - timer) < .2f && (entry.Last.Timer == 0) == (timer == 0)) return null;
            var identity = entry.Identity;
            return new WorldMechanismState { Scene = identity.Scene, Path = identity.Path, Kind = identity.Kind,
                Index = identity.Index, Revision = 1, Active = active, Timer = timer };
        }
        // Each stroke starts from the host's clock. In between the piston runs
        // natively, or every hitstop would pull the machines further apart.
        private static WorldMechanismState CapturePiston(Entry entry, Piston piston, bool force)
        {
            byte phase = piston.targetPos == Vector3.one ? (byte)0 : piston.targetPos == piston.maxPos ? (byte)1 : (byte)2;
            if (!force && entry.Last != null && entry.Last.Active == !piston.off && entry.Last.Phase == phase) return null;
            // Only for a joining player: natively it is still "on its way down"
            // while it rests on the floor, and theirs would come down once more.
            if (force && phase == 1 && piston.transform.localPosition == piston.maxPos) phase = 3;
            var identity = entry.Identity;
            return new WorldMechanismState { Scene = identity.Scene, Path = identity.Path, Kind = identity.Kind, Index = identity.Index,
                Revision = 1, Active = !piston.off, Timer = Mathf.Clamp(piston.timer, 0f, 3600f), Phase = phase };
        }
        private static bool ApplyPiston(Piston piston, WorldMechanismState state)
        {
            if (piston.dzone == null) return false; // not awake yet
            piston.off = !state.Active; piston.timer = state.Timer;
            var target = state.Phase == 0 ? Vector3.one : state.Phase == 2 ? piston.minPos : piston.maxPos;
            bool changed = piston.targetPos != target;
            piston.targetPos = target;
            if (state.Phase == 3) { piston.transform.localPosition = target; piston.dzone.enabled = piston.basedzone.enabled = false; return true; }
            if (!changed) return true;
            if (state.Phase == 1) { piston.dzone.enabled = true; piston.basedzone.enabled = false; }
            return true;
        }
        private static void Publish(Entry entry, uint? player = null)
        {
            var state = Capture(entry, player.HasValue); if (state == null) return;
            if (++revision == 0) revision = 1; state.Revision = revision;
            byte[] payload;
            try { payload = WorldMechanismCodec.Encode(state); }
            catch (System.IO.InvalidDataException error)
            {
                if (Time.unscaledTime >= entry.NextError)
                { entry.NextError = Time.unscaledTime + 5; Debug.LogWarning("Bloodlink skipped invalid world mechanism " + state.Path + ": " + error.Message); }
                return;
            }
            if (player.HasValue) Plugin.Network.SendToPlayer(player.Value, MessageType.WorldMechanismState, payload);
            else { entry.Last = state; Plugin.Network.BroadcastReliable(MessageType.WorldMechanismState, payload); }
        }
        internal static void Record(Component target, WorldMechanismKind kind, bool? materialActive = null)
        {
            if (applyDepth != 0 || Plugin == null || !Plugin.IsConnected || !Plugin.IsHost || target == null) return;
            var entry = Register(target, kind); if (entry == null) return;
            if (materialActive.HasValue) entry.MaterialsActive = materialActive.Value;
            if (Ready) Publish(entry);
        }
        internal static void Update()
        {
            if (!Ready) return;
            NativeEventRelay.Update();
            if (Plugin.IsHost && Plugin.Network.Players.Count <= 1) { discoverAt = 0; discoveryStage = 0; return; }
            if (Plugin.IsHost)
            {
                if (Time.unscaledTime >= discoverAt)
                {
                    if (Discover(discoveryStage, true) && ++discoveryStage == 5) { discoveryStage = 0; discoverAt = Time.unscaledTime + 5; }
                }
                if (Time.unscaledTime < captureAt) return;
                int end = Math.Min(ordered.Count, cursor + 128);
                for (; cursor < end; cursor++) Publish(ordered[cursor]);
                if (cursor == ordered.Count) { cursor = 0; captureAt = Time.unscaledTime + .25f; }
            }
            else
            {
                completed.Clear(); pendingKeys.Clear(); pendingKeys.AddRange(pending.Keys);
                int total = pendingKeys.Count, count = Math.Min(128, total);
                for (int i = 0; i < count; i++)
                {
                    var key = pendingKeys[(pendingCursor + i) % total];
                    if (TryApply(pending[key])) completed.Add(key);
                }
                foreach (var key in completed) pending.Remove(key);
                pendingCursor = total == 0 ? 0 : (pendingCursor + count) % total;
            }
        }
        internal static void SendCurrent(uint player)
        {
            if (Plugin == null || !Plugin.IsConnected || !Plugin.IsHost) return;
            for (int stage = 0; stage < 5; stage++) Discover(stage);
            foreach (var entry in ordered) Publish(entry, player);
            NativeEventRelay.SendCurrent(player);
        }
        internal static void Receive(uint sender, byte[] payload)
        {
            if (Plugin == null || !Plugin.IsConnected || Plugin.IsHost || sender != 1) return;
            var state = WorldMechanismCodec.Decode(payload); if (!SceneObjectIdentity.IsCurrentScene(state.Scene)) return;
            var key = Key(state);
            if (applied.TryGetValue(key, out var previous) && unchecked((int)(state.Revision - previous)) <= 0) return;
            if (pending.TryGetValue(key, out var waiting) && unchecked((int)(state.Revision - waiting.Revision)) <= 0) return;
            if (Ready && TryApply(state)) pending.Remove(key);
            else if (pending.Count < 8192 || pending.ContainsKey(key)) pending[key] = state;
        }
        private static float nextApplyError;
        private static bool TryApply(WorldMechanismState state)
        {
            try { return Apply(state); }
            catch (Exception error)
            {
                if (Time.unscaledTime >= nextApplyError)
                { nextApplyError = Time.unscaledTime + 5; Debug.LogWarning("Bloodlink world mechanism deferred: " + state.Path + ": " + error.Message); }
                return false;
            }
        }
        private static bool Apply(WorldMechanismState state)
        {
            Component target;
            switch (state.Kind)
            {
                case WorldMechanismKind.HookPoint: target = SceneObjectIdentity.Resolve<HookPoint>(state.Scene, state.Path, state.Index); break;
                case WorldMechanismKind.ActivationCheck: target = SceneObjectIdentity.Resolve<ObjectActivationCheck>(state.Scene, state.Path, state.Index); break;
                case WorldMechanismKind.Materials: target = SceneObjectIdentity.Resolve<ChangeMaterials>(state.Scene, state.Path, state.Index); break;
                case WorldMechanismKind.Piston: target = SceneObjectIdentity.Resolve<Piston>(state.Scene, state.Path, state.Index); break;
                default: target = SceneObjectIdentity.Resolve<PortalFlipper>(state.Scene, state.Path, state.Index); break;
            }
            if (!Eligible(target)) return false;
            if (target is HookPoint uninitialized && !uninitialized.valuesSet) return false;
            if (target is Piston piston) { if (!ApplyPiston(piston, state)) return false; applied[Key(state)] = state.Revision; return true; }
            applyDepth++; ItemSync.BeginScenario();
            try
            {
                if (target is HookPoint hook)
                {
                    if (state.Active != hook.active) { if (state.Active) hook.Activate(); else hook.Deactivate(); }
                    hook.timer = state.Timer;
                }
                else if (target is ObjectActivationCheck check) check.StateChange(state.Active);
                else if (target is ChangeMaterials materials) { if (state.Active) materials.Activate(); else materials.Reverse(); }
                else ((PortalFlipper)target).SetInvert(state.Active);
                applied[Key(state)] = state.Revision;
                return true;
            }
            finally { ItemSync.EndScenario(null); applyDepth--; }
        }
    }
    [HarmonyPatch(typeof(ObjectActivationCheck), nameof(ObjectActivationCheck.StateChange))]
    internal static class ActivationConditionStatePatch { private static void Postfix(ObjectActivationCheck __instance) => WorldMechanismSync.Record(__instance, WorldMechanismKind.ActivationCheck); }
    [HarmonyPatch(typeof(ChangeMaterials), nameof(ChangeMaterials.Activate))]
    internal static class WorldMaterialActivationPatch { private static void Postfix(ChangeMaterials __instance) => WorldMechanismSync.Record(__instance, WorldMechanismKind.Materials, true); }
    [HarmonyPatch(typeof(ChangeMaterials), nameof(ChangeMaterials.Reverse))]
    internal static class WorldMaterialReversePatch { private static void Postfix(ChangeMaterials __instance) => WorldMechanismSync.Record(__instance, WorldMechanismKind.Materials, false); }
    [HarmonyPatch(typeof(PortalFlipper), nameof(PortalFlipper.SetInvert))]
    internal static class PortalInvertStatePatch { private static void Postfix(PortalFlipper __instance) => WorldMechanismSync.Record(__instance, WorldMechanismKind.PortalFlipper); }
    [HarmonyPatch(typeof(HookPoint), nameof(HookPoint.Activate))]
    internal static class HookActivationStatePatch { private static void Postfix(HookPoint __instance) => WorldMechanismSync.Record(__instance, WorldMechanismKind.HookPoint); }
    [HarmonyPatch(typeof(HookPoint), nameof(HookPoint.Deactivate))]
    internal static class HookDeactivationStatePatch { private static void Postfix(HookPoint __instance) => WorldMechanismSync.Record(__instance, WorldMechanismKind.HookPoint); }
}
