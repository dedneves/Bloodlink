using System;
using System.Collections.Generic;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Core
{
    // Resources.FindObjectsOfTypeAll walks every loaded asset (tens of ms). It used to
    // run in the middle of a fight, on the first remote enemy, shot, explosion or
    // sound of a kind. Each type is now scanned once while the level is loading; a
    // name that is still missing may rescan later, with growing pauses.
    internal static class AssetCatalog
    {
        private static class Cache<T> where T : UnityEngine.Object
        {
            internal static T[] Value;
            internal static float ScannedAt, Pause;
            internal static int Generation;
        }
        private static int generation = 1;
        private static readonly Queue<Action> warming = new Queue<Action>();
        private const float FirstPause = 4f, LongestPause = 20f;

        // missing: the caller did not find what it needed in the previous result.
        internal static T[] Get<T>(bool missing = false) where T : UnityEngine.Object
        {
            float now = Time.unscaledTime;
            bool stale = Cache<T>.Value == null || Cache<T>.Generation != generation;
            if (!stale && !(missing && now - Cache<T>.ScannedAt >= Cache<T>.Pause)) return Cache<T>.Value;
            Cache<T>.Pause = stale ? FirstPause : Mathf.Min(LongestPause, Cache<T>.Pause * 2f);
            using (PerformanceTrace.Measure(PerformanceStage.AssetScan)) Cache<T>.Value = Resources.FindObjectsOfTypeAll<T>();
            Cache<T>.ScannedAt = now; Cache<T>.Generation = generation;
            return Cache<T>.Value;
        }

        internal static void Warm<T>() where T : UnityEngine.Object => warming.Enqueue(() => Get<T>());

        // One type per frame, right after a level loads (READY screen still up).
        internal static void BeginLevel()
        {
            generation++; warming.Clear();
            Warm<EnemyIdentifier>(); Warm<Projectile>(); Warm<Explosion>(); Warm<RevolverBeam>(); Warm<PhysicalShockwave>(); Warm<AudioClip>();
            Warm<Revolver>(); Warm<Shotgun>(); Warm<ShotgunHammer>(); Warm<Nailgun>(); Warm<RocketLauncher>(); Warm<Railcannon>();
        }
        internal static void Tick() { if (warming.Count != 0) warming.Dequeue()(); }
    }
}
