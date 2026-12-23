using System;
using System.Collections.Generic;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Enemies
{
    // The beams carried by a guest's copy of an enemy shot.
    internal static class RemoteProjectileBeams
    {
        // Called while the copy is still inactive. Returns the beams that run.
        internal static ContinuousBeam[] Prepare(GameObject instance)
        {
            var beams = instance.GetComponentsInChildren<ContinuousBeam>(true);
            if (beams.Length == 0) return beams;
            var running = new List<ContinuousBeam>(beams.Length);
            foreach (var beam in beams)
            {
                if (!EnemyProjectileBeamPolicy.RunsAlone(beam.useProjectileRef, beam.endPoint != null, beam.cancelIfEndPointBlocked, beam.destroyIfEndPointDestroyed))
                {
                    // Left as authored it is a loose five-unit line in the air.
                    beam.enabled = false; beam.gameObject.SetActive(false);
                    continue;
                }
                // The host resolves what the beam does to enemies and glass.
                beam.canHitEnemy = false; beam.enabled = true;
                foreach (var tracker in beam.GetComponentsInChildren<PlayOnAwakeTracker>(true)) tracker.enabled = true;
                beam.gameObject.AddComponent<ReplicaBeamMarker>();
                running.Add(beam);
            }
            return running.ToArray();
        }
        internal static void Disarm(ContinuousBeam[] beams)
        {
            foreach (var beam in beams) if (beam != null) beam.canHitPlayer = false;
        }
        // As ContinuousBeam.OnProjectileTraversal: the sweep between the last
        // beam and this one must not cross the level.
        internal static void Jumped(ContinuousBeam[] beams)
        {
            foreach (var beam in beams)
            {
                if (beam == null) continue;
                beam.lastRays = Array.Empty<(Ray, float)>();
                beam.lastTraversals = Array.Empty<PortalTraversalV2>();
            }
        }
    }
}
