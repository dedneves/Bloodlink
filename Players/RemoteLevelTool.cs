using System;
using System.Collections.Generic;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Levels;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ULTRAKILL.Bloodlink.Players
{
    // What another player is doing with the tool a secret level gave them. The
    // washer and the vacuum really wash and really pull here as well: blood and
    // gibs are this machine's own, so watching would leave them behind.
    internal sealed class RemoteLevelTool : MonoBehaviour
    {
        private static readonly Vector3 eye = Vector3.up * .65f, hand = new Vector3(.45f, .2f, .6f);
        private static readonly Collider[] reached = new Collider[256];
        private static Washer washerTemplate;
        private static Vacuum vacuumTemplate;
        private static FishBait baitTemplate;

        private MinigameTool tool;
        private byte nozzle;
        private bool placed;
        private float heardAt;
        private Vector3 position;
        private Quaternion aim;

        private ParticleSystem spray, suction, blow;
        private AudioSource spraySound, vacuumSound;
        private Vector3 boxCentre, boxExtents, suckPoint;
        private Quaternion boxRotation;
        private float strength, stuckDistance;

        private Transform bait;
        private LineRenderer line;
        private GameObject fish;
        private int fishIndex = -1;
        private Vector3 baitTarget;

        internal static RemoteLevelTool Create(uint player) => new GameObject("Bloodlink level tool " + player).AddComponent<RemoteLevelTool>();
        internal static void Forget() { washerTemplate = null; vacuumTemplate = null; baitTemplate = null; }

        internal void Show(MinigameEvent value, PlayerSnapshot player)
        {
            heardAt = Time.unscaledTime;
            Follow(player);
            if (tool != value.Tool || nozzle != value.Flags)
            {
                Stop(); tool = value.Tool; nozzle = value.Flags;
                if (tool == MinigameTool.Washer) StartWasher();
                else if (tool == MinigameTool.Vacuum || tool == MinigameTool.Blower) StartVacuum();
                else if (tool == MinigameTool.FishingRod) StartFishing(value.Point);
            }
            if (tool != MinigameTool.FishingRod) return;
            baitTarget = value.Point; ShowFish(value.Index);
        }

        internal void Follow(PlayerSnapshot player)
        {
            if (player.Health == 0) { Stop(); return; }
            var target = player.Position + eye; float blend = 1f - Mathf.Exp(-20f * Time.unscaledDeltaTime);
            if (!placed || (target - position).sqrMagnitude > 64f) { placed = true; position = target; aim = player.ViewRotation; }
            else { position = Vector3.Lerp(position, target, blend); aim = Quaternion.Slerp(aim, player.ViewRotation, blend); }
            transform.SetPositionAndRotation(position, aim);
        }

        private void Update()
        {
            // One heartbeat a second while the tool runs.
            if (tool != MinigameTool.None && Time.unscaledTime - heardAt > 3f) Stop();
            if (tool == MinigameTool.Vacuum || tool == MinigameTool.Blower) Pull();
            if (tool != MinigameTool.FishingRod || bait == null) return;
            bait.position = Vector3.Lerp(bait.position, baitTarget, 1f - Mathf.Exp(-14f * Time.unscaledDeltaTime));
            if (line == null) return;
            line.SetPosition(0, line.transform.InverseTransformPoint(transform.TransformPoint(hand)));
            line.SetPosition(1, line.transform.InverseTransformPoint(bait.position));
        }

        private void Stop()
        {
            tool = MinigameTool.None;
            if (spray != null) spray.Stop();
            if (suction != null) suction.Stop();
            if (blow != null) blow.Stop();
            if (spraySound != null) spraySound.Stop();
            if (vacuumSound != null) vacuumSound.Stop();
            if (bait != null) Destroy(bait.gameObject);
            if (line != null) Destroy(line.gameObject);
            bait = null; line = null; fish = null; fishIndex = -1;
        }
        private void OnDestroy() => Stop();

        private static T Template<T>(ref T cached) where T : Component
        {
            if (cached != null) return cached;
            foreach (var candidate in Resources.FindObjectsOfTypeAll<T>()) if (candidate != null) return cached = candidate;
            return null;
        }
        // Built asleep, so that nothing of the first-person tool ever wakes up.
        private T Copy<T>(T template) where T : Component
        {
            var nursery = new GameObject("Bloodlink nursery"); nursery.SetActive(false); nursery.transform.SetParent(transform, false);
            var copy = Instantiate(template, nursery.transform);
            foreach (var part in copy.GetComponentsInChildren<Transform>(true)) part.gameObject.layer = 0;
            return copy;
        }
        private void Adopt(Transform copy, Vector3 scale)
        {
            var nursery = copy.parent;
            copy.localScale = scale; copy.gameObject.SetActive(true);
            copy.SetParent(transform, false); copy.localPosition = Vector3.zero; copy.localRotation = Quaternion.identity;
            Destroy(nursery.gameObject);
        }
        private static AudioSource InWorld(AudioSource source)
        {
            if (source == null) return null;
            source.playOnAwake = false; source.spatialBlend = 1f; source.minDistance = 5f; source.maxDistance = 60f;
            return source;
        }

        private void StartWasher()
        {
            var template = Template(ref washerTemplate); if (template == null) return;
            if (spray == null)
            {
                var copy = Copy(template); var body = copy.gameObject;
                spray = body.GetComponent<ParticleSystem>(); spraySound = InWorld(body.GetComponent<AudioSource>());
                DestroyImmediate(copy);
                body.AddComponent<RemoteWasherSpray>().Music = template.music;
                Adopt(body.transform, template.transform.lossyScale);
            }
            // Washer.SwitchNozzle.
            var main = spray.main; var shape = spray.shape; var emission = spray.emission;
            main.startLifetime = nozzle == 2 ? 1.2f : .5f; main.startSpeed = 100f;
            emission.rateOverTime = nozzle == 2 ? 700f : 1000f;
            shape.angle = nozzle == 2 ? .75f : 11f; shape.scale = nozzle == 2 ? Vector3.one : new Vector3(.1f, 1f, 1f);
            shape.rotation = new Vector3(0f, 0f, nozzle == 1 ? 90f : 0f);
            spray.Play();
            if (spraySound != null) { spraySound.SetPitch(nozzle == 2 ? 2.1f : 1.1f); spraySound.Play(); }
        }

        private void StartVacuum()
        {
            var template = Template(ref vacuumTemplate); if (template == null) return;
            if (suction == null)
            {
                var origin = template.transform; var inverse = Quaternion.Inverse(origin.rotation); var box = template._suckBox;
                boxCentre = inverse * (box.transform.TransformPoint(box.center) - origin.position); boxRotation = inverse * box.transform.rotation;
                var scaled = Vector3.Scale(box.size, box.transform.lossyScale) * .5f;
                boxExtents = new Vector3(Mathf.Abs(scaled.x), Mathf.Abs(scaled.y), Mathf.Abs(scaled.z));
                suckPoint = inverse * (template._suckPoint.position - origin.position);
                strength = template._suckStrength; stuckDistance = template._stuckDistance;
                var copy = Copy(template); var body = copy.gameObject;
                suction = copy._suckSystem; blow = copy._blowSystem; vacuumSound = InWorld(copy._suckSound); InWorld(copy._consumeSound);
                DestroyImmediate(copy);
                foreach (var collider in body.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
                Adopt(body.transform, origin.lossyScale);
            }
            var system = tool == MinigameTool.Blower ? blow : suction;
            if (system != null) system.Play();
            if (vacuumSound == null) return;
            vacuumSound.clip = tool == MinigameTool.Blower ? template.blowLoopSound : template.suckLoopSound;
            vacuumSound.loop = true; vacuumSound.SetPitch(1.1f); vacuumSound.Play();
        }

        // Vacuum.SuckObjects for litter only: corks, ghosts and carried items
        // are reported by the player who actually holds the vacuum.
        private void Pull()
        {
            if (boxExtents == Vector3.zero) return;
            int count = Physics.OverlapBoxNonAlloc(position + aim * boxCentre, boxExtents, reached, aim * boxRotation);
            var mouth = position + aim * suckPoint;
            for (int i = 0; i < count; i++)
            {
                var body = reached[i].attachedRigidbody; reached[i] = null;
                if (body == null || body.isKinematic) continue;
                bool gore = body.TryGetComponent<GoreSplatter>(out var splatter);
                if (!gore && (!body.TryGetComponent<EnemyIdentifierIdentifier>(out var limb) || limb.eid == null || !limb.eid.dead)) continue;
                if (tool == MinigameTool.Blower) { body.velocity = aim * Vector3.forward * strength * 2f; continue; }
                var way = mouth - body.worldCenterOfMass; float distance = way.magnitude;
                if (distance >= stuckDistance) body.velocity = way / distance * strength;
                else if (gore) splatter.Repool();
                // A limb is carried on the nozzle until the vacuum stops.
                else body.velocity = way / Time.fixedDeltaTime;
            }
        }

        private void StartFishing(Vector3 point)
        {
            if (baitTemplate == null)
                foreach (var rod in Resources.FindObjectsOfTypeAll<FishingRodWeapon>()) if (rod != null && rod.baitPrefab != null) { baitTemplate = rod.baitPrefab; break; }
            if (baitTemplate == null) return;
            var copy = Copy(baitTemplate); var body = copy.gameObject;
            bait = copy.baitPoint; line = copy.lineRenderer;
            foreach (var script in body.GetComponentsInChildren<MonoBehaviour>(true)) if (script is FishBait || script is FishBaitCollisionProxy) DestroyImmediate(script);
            foreach (var collider in body.GetComponentsInChildren<Collider>(true)) DestroyImmediate(collider);
            foreach (var rigid in body.GetComponentsInChildren<Rigidbody>(true)) DestroyImmediate(rigid);
            Adopt(body.transform, Vector3.one);
            baitTarget = point;
            if (bait != null) { bait.SetParent(null, true); bait.position = point; }
            if (line != null && line.gameObject != body) line.transform.SetParent(transform, true);
        }

        private void ShowFish(int index)
        {
            if (index == fishIndex || bait == null) return;
            fishIndex = index;
            if (fish != null) Destroy(fish);
            var caught = index == MinigameEvent.NoFish ? null : MinigameSync.Fish(index);
            if (caught == null || caught.worldObject == null) return;
            fish = caught.InstantiateWorld(bait.position); fish.transform.SetParent(bait, true);
        }
    }

    // The particles tell where they landed; the surface takes it from there.
    internal sealed class RemoteWasherSpray : MonoBehaviour
    {
        internal GameObject Music;
        private ParticleSystem system;
        private List<ParticleCollisionEvent> hits = new List<ParticleCollisionEvent>();

        private void OnParticleCollision(GameObject other)
        {
            if (system == null) system = GetComponent<ParticleSystem>();
            var origin = transform.position;
            if (other.TryGetComponent<BloodAbsorber>(out var surface))
            { system.GetCollisionEvents(other, hits); surface.ProcessWasherSpray(ref hits, origin, null); }
            else if (other.TryGetComponent<BloodAbsorberChild>(out var part))
            {
                system.GetCollisionEvents(other, hits); part.ProcessWasherSpray(ref hits, origin);
                if (other.TryGetComponent<SpinFromForce>(out var spin)) spin.AddSpin(ref hits);
            }
            else return;
            if (Music == null) return;
            if (!Music.activeSelf) Music.SetActive(true);
            Music = null;
        }
    }
}
