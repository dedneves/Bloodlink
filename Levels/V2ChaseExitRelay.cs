using System;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Levels
{
    // 4-4: when the first V2 fight ends, the boss runs into ExitTrigger, which swaps
    // "Wall" for "Wall (Broken)" (holding the next checkpoint). Playtest logs showed
    // the generic mechanism path never registered that trigger on the host ("no
    // addressable identity" / "not eligible": the arena is a checkpoint-restored
    // copy), so the client's wall never broke. This relay needs no hierarchy
    // identity: the host sends the trigger position; the client resolves its own
    // exit trigger by type (V2ChasePassage.IsExit) and proximity.
    internal static class V2ChaseExitRelay
    {
        private static readonly List<Vector3> fired = new List<Vector3>();
        private sealed class Pending { internal Vector3 Position; internal float Until, NextTry; }
        private static readonly List<Pending> pending = new List<Pending>();
        private static readonly HashSet<ObjectActivator> applied = new HashSet<ObjectActivator>();

        internal static void Reset() { fired.Clear(); pending.Clear(); applied.Clear(); }

        internal static byte[] Encode(Vector3 position)
        {
            if (!Finite(position)) throw new ArgumentException("Invalid V2 exit position.");
            using (var stream = new MemoryStream(12))
            using (var writer = new BinaryWriter(stream))
            { writer.Write(position.x); writer.Write(position.y); writer.Write(position.z); return stream.ToArray(); }
        }

        internal static Vector3 Decode(byte[] payload)
        {
            if (payload == null || payload.Length != 12) throw new InvalidDataException("Invalid V2 exit payload.");
            var position = new Vector3(BitConverter.ToSingle(payload, 0), BitConverter.ToSingle(payload, 4), BitConverter.ToSingle(payload, 8));
            if (!Finite(position)) throw new InvalidDataException("Invalid V2 exit position.");
            return position;
        }

        private static bool Finite(Vector3 v) =>
            !float.IsNaN(v.x) && !float.IsInfinity(v.x) && !float.IsNaN(v.y) && !float.IsInfinity(v.y) &&
            !float.IsNaN(v.z) && !float.IsInfinity(v.z) && v.sqrMagnitude < 100000f * 100000f;

        internal static void HostFired(ObjectActivator exit)
        {
            var plugin = BloodlinkPlugin.Instance;
            if (plugin == null || !plugin.IsConnected || !plugin.IsHost || exit == null) return;
            var position = exit.transform.position;
            foreach (var known in fired) if ((known - position).sqrMagnitude < 1f) return;
            fired.Add(position);
            V2ChasePassage.Trace("host relayed exit at " + position + " " + V2ChasePassage.DescribeGeometry(exit.events));
            if (plugin.Network.Players.Count > 1) plugin.Network.BroadcastReliable(MessageType.V2ChaseExit, Encode(position));
        }

        internal static void SendCurrent(uint player)
        {
            var plugin = BloodlinkPlugin.Instance;
            if (plugin == null || !plugin.IsHost) return;
            foreach (var position in fired) plugin.Network.SendToPlayer(player, MessageType.V2ChaseExit, Encode(position));
        }

        internal static void Receive(uint sender, byte[] payload)
        {
            var plugin = BloodlinkPlugin.Instance;
            if (plugin == null || plugin.IsHost || sender != 1) return;
            var position = Decode(payload);
            V2ChasePassage.Trace("client received exit relay at " + position);
            pending.Add(new Pending { Position = position, Until = Time.unscaledTime + 30f });
            Update();
        }

        internal static void Update()
        {
            if (pending.Count == 0) return;
            var plugin = BloodlinkPlugin.Instance;
            if (plugin == null || !plugin.IsConnected || plugin.IsHost) { pending.Clear(); return; }
            float now = Time.unscaledTime;
            for (int i = pending.Count - 1; i >= 0; i--)
            {
                var p = pending[i];
                if (now > p.Until) { V2ChasePassage.Trace("client could not find the exit trigger near " + p.Position); pending.RemoveAt(i); continue; }
                if (now < p.NextTry) continue;
                p.NextTry = now + .5f;
                var exit = FindExit(p.Position);
                if (exit == null) continue;
                Apply(exit, p.Position);
                pending.RemoveAt(i);
            }
        }

        private static ObjectActivator FindExit(Vector3 position)
        {
            ObjectActivator best = null; float bestDistance = 40f * 40f;
            foreach (var candidate in SceneQuery.Find<ObjectActivator>(true))
            {
                if (candidate == null || !SceneObjectIdentity.IsCurrentScene(candidate.gameObject.scene.name) ||
                    SceneObjectIdentity.IsCheckpointBackup(candidate.transform) || !V2ChasePassage.IsExit(candidate)) continue;
                float distance = (candidate.transform.position - position).sqrMagnitude;
                if (distance < bestDistance) { best = candidate; bestDistance = distance; }
            }
            return best;
        }

        private static void Apply(ObjectActivator exit, Vector3 position)
        {
            var plugin = BloodlinkPlugin.Instance;
            V2ChasePassage.Trace("client applying exit relay: before " + V2ChasePassage.DescribeGeometry(exit.events));
            exit.activated = true; exit.activating = false; exit.CancelInvoke("Activate");
            V2ChasePassage.ApplyGeometry(exit.events);
            plugin?.AcknowledgeNativeMechanism(exit.events);
            EncounterRecovery.MarkV2ChaseExit(position);
            applied.Add(exit);
            V2ChasePassage.Trace("client applied exit relay: after " + V2ChasePassage.DescribeGeometry(exit.events));
        }
    }

    [HarmonyPatch(typeof(ObjectActivator), nameof(ObjectActivator.Activate), new[] { typeof(bool) })]
    internal static class V2ChaseExitRelayPatch
    {
        private static void Prefix(ObjectActivator __instance, out bool __state) { __state = __instance != null && __instance.activated; }
        private static void Postfix(ObjectActivator __instance, bool __state)
        {
            try
            {
                var plugin = BloodlinkPlugin.Instance;
                if (plugin == null || !plugin.IsConnected || !plugin.IsHost || __state || __instance == null || !__instance.activated) return;
                if (!V2ChasePassage.IsExit(__instance)) return;
                V2ChaseExitRelay.HostFired(__instance);
            }
            catch (Exception error) { V2ChasePassage.Trace("host relay failed: " + error.Message); }
        }
    }
}

namespace ULTRAKILL.Bloodlink.Levels
{
    // Client playtest log: NullReferenceException in Gutterman.ShieldBashStop during
    // Death on a replica (its shield state is host-only). Swallow only that case on
    // clients so the rest of the native death sequence is not aborted.
    [HarmonyLib.HarmonyPatch(typeof(Gutterman), "ShieldBashStop")]
    internal static class ReplicaGuttermanShieldBashStopPatch
    {
        private static System.Exception Finalizer(System.Exception __exception)
        {
            var plugin = ULTRAKILL.Bloodlink.Core.BloodlinkPlugin.Instance;
            if (__exception is System.NullReferenceException && plugin != null && plugin.IsConnected && !plugin.IsHost) return null;
            return __exception;
        }
    }
}
