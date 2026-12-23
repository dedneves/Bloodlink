using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Networking;
using ULTRAKILL.Bloodlink.Players;

namespace ULTRAKILL.Bloodlink.Enemies
{
    // V2's nailgun. A nail is not a Projectile: Nail.OnCollisionEnter hurts the
    // one NewMovement it touches, and a guest has none on the host. Viewers fly
    // each launch on their own (SprayProjectileSync); the host decides the hits.
    internal static class EnemyNailSync
    {
        private const int NativeDamage = 8, MaximumFlights = 256;
        private const float Reach = .2f; // the nail's own width plus a guest's snapshot error
        private struct Flight { internal Nail Nail; internal Rigidbody Body; internal Vector3 Previous; }
        private static readonly List<Flight> flights = new List<Flight>();
        private static GameObject nailPrefab, altNailPrefab;
        private static float nextPrefabSearch;

        internal static void Launched(EnemyNailgun gun, GameObject prefab, GameObject instance)
        {
            var nail = instance.GetComponent<Nail>(); var body = instance.GetComponent<Rigidbody>();
            if (nail == null || body == null) return;
            SprayProjectileSync.RegisterEnemyNail(body, prefab == gun.altNail && gun.altNail != gun.nail);
            if (nail.enemy && flights.Count < MaximumFlights)
                flights.Add(new Flight { Nail = nail, Body = body, Previous = instance.transform.position });
        }

        internal static void Update()
        {
            if (flights.Count == 0) return;
            var network = BloodlinkPlugin.Instance?.Network;
            if (network == null || !network.IsConnected || !network.IsHost || network.Players.Count <= 1) { flights.Clear(); return; }
            if (Time.timeScale <= 0f || Levels.SceneLoadPatch.BlocksSharedWorldSimulation) return;
            for (int i = flights.Count - 1; i >= 0; i--)
            {
                var flight = flights[i];
                if (flight.Nail == null || flight.Body == null) { RemoveAt(i); continue; }
                // A nail that has just struck a wall still flew the way there.
                bool ended = flight.Nail.hit;
                var position = flight.Nail.transform.position; var previous = flight.Previous;
                // A portal moves it to the exit mouth in one step; it never flew the line between them.
                float reachable = flight.Body.velocity.magnitude * Time.deltaTime * 2f + 5f;
                if (!ended && (position - previous).sqrMagnitude > reachable * reachable) previous = position;
                if (HitsGuest(network, previous, position))
                {
                    flight.Nail.hit = true;
                    Object.Destroy(flight.Nail.gameObject);
                    ended = true;
                }
                if (ended) { RemoveAt(i); continue; }
                flight.Previous = position; flights[i] = flight;
            }
        }

        // It went into the host's own player: one nail, one body.
        internal static void Forget(Nail nail)
        {
            for (int i = 0; i < flights.Count; i++) if (flights[i].Nail == nail) { RemoveAt(i); return; }
        }

        private static bool HitsGuest(NetworkService network, Vector3 from, Vector3 to)
        {
            foreach (var pair in network.Players)
            {
                var player = pair.Value;
                // A dashing or just-hurt player lets nails through, as natively.
                if (player == null || !GuestCombat.CanBeHit(network, player, .25f)) continue;
                if (PlayerCapsule.Of(player, player.Position + player.Velocity * (Time.deltaTime * .5f)).TouchesSegment(from, to, Reach) &&
                    GuestCombat.Hit(network, player, NativeDamage)) return true;
            }
            return false;
        }

        // Order does not matter: the last one takes the free place.
        private static void RemoveAt(int index)
        { flights[index] = flights[flights.Count - 1]; flights.RemoveAt(flights.Count - 1); }

        internal static GameObject Prefab(bool alternate)
        {
            var found = alternate ? altNailPrefab : nailPrefab;
            if (found != null || Time.unscaledTime < nextPrefabSearch) return found;
            nextPrefabSearch = Time.unscaledTime + 2f;
            foreach (var gun in AssetCatalog.Get<EnemyNailgun>(true))
            {
                if (gun == null) continue;
                if (nailPrefab == null) nailPrefab = gun.nail;
                if (altNailPrefab == null) altNailPrefab = gun.altNail;
            }
            return alternate ? altNailPrefab : nailPrefab;
        }

        internal static void Reset() { flights.Clear(); nailPrefab = altNailPrefab = null; nextPrefabSearch = 0f; }
    }

    [HarmonyPatch(typeof(Nail), "OnCollisionEnter")]
    internal static class EnemyNailHostHitPatch
    {
        // The branch of the native method that hurts NewMovement.
        private static void Prefix(Nail __instance, Collision other)
        { if (__instance.enemy && !__instance.hit && other.gameObject.layer == 2) EnemyNailSync.Forget(__instance); }
    }
}
