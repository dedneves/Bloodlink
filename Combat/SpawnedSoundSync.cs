using System.Collections.Generic;
using HarmonyLib;
using ULTRAKILL.Bloodlink.Core;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Combat
{
    // Most attack sounds are prefabs that start by themselves. They never call
    // AudioSource.Play, which is where the relay and the recorder listen. Their
    // creator sets the pitch right after creating them, so they are read at the
    // end of the frame.
    internal static class SpawnedSoundSync
    {
        private struct Pending { internal AudioSource Source; internal int Frame; internal bool Relay; }
        private static readonly List<Pending> pending = new List<Pending>();
        private static readonly List<AudioSource> scratch = new List<AudioSource>();

        // Clients run no enemy attack code, so the host tells them what it plays.
        internal static void Relay(GameObject instance)
        {
            var source = instance.GetComponent<AudioSource>();
            if (source == null || !source.playOnAwake || !IsOnlySound(instance)) return;
            for (int i = pending.Count - 1; i >= 0; i--)
                if (pending[i].Source == source) { pending[i] = new Pending { Source = source, Frame = pending[i].Frame, Relay = true }; return; }
            Add(source, true);
        }
        internal static void Record(PlayOnAwakeTracker tracker)
        {
            tracker.GetComponents(scratch);
            foreach (var source in scratch)
                if (source.playOnAwake && !source.loop && source.GetComponentInParent<NewMovement>() == null && !IsPlayerShot(source)) Add(source, false);
            scratch.Clear();
        }
        // The recorder replays a player's shot, sound included, from its fire event.
        private static bool IsPlayerShot(AudioSource source)
        { var beam = source.GetComponentInParent<RevolverBeam>(); return beam != null && beam.sourceWeapon != null; }
        private static bool IsOnlySound(GameObject instance) =>
            instance.GetComponentInChildren<Renderer>(true) == null && instance.GetComponentInChildren<Light>(true) == null &&
            instance.GetComponentInChildren<Collider>(true) == null;
        private static void Add(AudioSource source, bool relay)
        { if (pending.Count < 256) pending.Add(new Pending { Source = source, Frame = Time.frameCount, Relay = relay }); }

        internal static void Flush()
        {
            if (pending.Count == 0) return;
            var plugin = BloodlinkPlugin.Instance;
            foreach (var sound in pending)
                if (sound.Source != null && sound.Source.clip != null) plugin.PublishSpawnedSound(sound.Source, sound.Frame, sound.Relay);
            pending.Clear();
        }
        internal static void Reset() => pending.Clear();
    }

    [HarmonyPatch(typeof(PlayOnAwakeTracker), "OnEnable")]
    internal static class SpawnedSoundRecordingPatch
    {
        private static void Postfix(PlayOnAwakeTracker __instance)
        { if (BloodlinkPlugin.Instance != null && BloodlinkPlugin.Instance.RecordsReplaySounds) SpawnedSoundSync.Record(__instance); }
    }
}
