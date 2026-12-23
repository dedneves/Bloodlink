using System.Collections.Generic;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Players
{
    // Water only answers to rigidbodies, which the other players do not have.
    internal static class PlayerSplashes
    {
        private const float Interval = .05f, SoftSpeed = 4f, HardSpeed = 25f;
        private static readonly Collider[] touched = new Collider[8];
        private static readonly Dictionary<uint, Water> waters = new Dictionary<uint, Water>();
        private static float nextCheck;

        internal static void Update()
        {
            var plugin = BloodlinkPlugin.Instance;
            if (plugin == null || !plugin.IsConnected || Time.time < nextCheck) return;
            nextCheck = Time.time + Interval;
            foreach (var pair in plugin.Network.Players)
            {
                if (pair.Key == plugin.Network.LocalPlayerId || pair.Value.Health == 0) continue;
                waters.TryGetValue(pair.Key, out var before);
                var water = Touching(pair.Value.Position);
                if (water == before) continue;
                waters[pair.Key] = water;
                if (water == null || before == null) Splash(water != null ? water : before, pair.Value);
            }
        }
        private static Water Touching(Vector3 position)
        {
            int count = Physics.OverlapSphereNonAlloc(position, .5f, touched, 1 << 4, QueryTriggerInteraction.Collide);
            for (int i = 0; i < count; i++) { var water = touched[i].GetComponentInParent<Water>(); if (water != null) return water; }
            return null;
        }
        private static void Splash(Water water, PlayerSnapshot player)
        {
            float speed = Mathf.Abs(player.Velocity.y);
            if (water == null || !water.isActiveAndEnabled || water.waterStore == null || speed < SoftSpeed) return;
            var surface = player.Position; float best = float.MaxValue;
            foreach (var collider in water.waterColliders)
            {
                if (collider == null) continue;
                var top = collider.ClosestPointOnBounds(new Vector3(player.Position.x, collider.bounds.max.y, player.Position.z));
                float distance = (top - player.Position).sqrMagnitude;
                if (distance < best) { best = distance; surface = top; }
            }
            // Through a side wall of the water, or far below its surface.
            if (best > 16f) return;
            var splash = water.SpawnBasicSplash(speed >= HardSpeed ? Water.WaterGOType.big : Water.WaterGOType.small);
            if (splash == null) return;
            splash.transform.SetPositionAndRotation(surface, Quaternion.LookRotation(Vector3.up));
            splash.transform.localScale = Vector3.one * 3f * new Vector3(PlayerCapsule.Radius * 2f, 3.5f, PlayerCapsule.Radius * 2f).magnitude;
            // It already chose its pitch when it left the pool, and goes back there
            // for whatever falls into the water next.
            if (!splash.TryGetComponent<PooledSplash>(out var sound)) return;
            // OnEnable is already playing it: only the pitch changes.
            if (sound.aud != null) sound.aud.SetPitch(Random.Range(.45f - sound.pitchVariation, .45f + sound.pitchVariation));
        }
        internal static void Reset() { waters.Clear(); nextCheck = 0f; }
    }
}
