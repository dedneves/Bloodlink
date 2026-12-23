using System.Threading;
using System.Collections.Generic;
using ULTRAKILL.Bloodlink.Networking;
using ULTRAKILL.Enemy;
using ULTRAKILL.Portal;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Enemies
{
    /// <summary>
    /// Registers a network teammate with ULTRAKILL's native enemy vision target tracker.
    /// The host's AI can then select remote players using the same targeting queries as the local player.
    /// </summary>
    internal sealed class RemotePlayerTargetProxy : MonoBehaviour, ITarget
    {
        private static readonly List<RemotePlayerTargetProxy> activeTargets = new List<RemotePlayerTargetProxy>(4);
        // Every living proxy, disabled ones included. The game asks for an
        // enemy's target several times a frame; three references compared here
        // replace a component lookup each time.
        private static readonly List<RemotePlayerTargetProxy> proxies = new List<RemotePlayerTargetProxy>(4);
        private Transform root;
        internal static RemotePlayerTargetProxy At(Transform target)
        {
            for (int i = 0; i < proxies.Count; i++)
                if (ReferenceEquals(proxies[i].root, target)) return proxies[i];
            return null;
        }
        private static int legacySelectionCursor;
        private CancellationTokenSource registrationLifetime;
        private Transform headTarget;
        private uint playerId;
        private Vector3 snapshotPosition;
        private Quaternion snapshotRotation = Quaternion.identity;
        private Vector3 snapshotVelocity;
        private float snapshotReceivedAt;
        private bool hasSnapshot;
        private bool snapshotIsFresh;
        private bool isDead;

        // Arena recovery is for player placement. Using its NavMesh/door test
        // in ITarget.Type also hid living players from portal vision in Fraud.
        // Enemies keep ITarget references; a proxy destroyed when a player left or
        // respawned threw NullReferenceException from isActiveAndEnabled inside
        // native vision (ZombieProjectiles.VisionUpdate), breaking that enemy's AI.
        private bool IsValidTarget => this != null && isActiveAndEnabled && hasSnapshot && snapshotIsFresh && !isDead;
        private EnemyTarget legacyTarget;
        // V2's aim, the Malicious Face's beam and the Minotaur's hammer read
        // target.rigidbody without asking whether there is one: aiming at a
        // teammate failed on every frame. This body only carries the velocity.
        private Rigidbody motion;
        internal EnemyTarget LegacyTarget => legacyTarget ?? (legacyTarget = new EnemyTarget(transform) { isPlayer = true, rigidbody = motion });
        public int Id => unchecked((int)(0x80000000u | (playerId & 0x7fffffffu)));
        internal uint PlayerId => playerId;
        public TargetType Type => IsValidTarget ? TargetType.PLAYER : TargetType.GLASS;
        public EnemyIdentifier EID => null;
        public GameObject GameObject => gameObject;
        public Rigidbody Rigidbody => null;
        public Transform Transform => transform;
        public Vector3 Position { get; private set; }
        public Vector3 HeadPosition { get; private set; }
        public Vector3 Velocity => snapshotVelocity;
        internal Transform HeadTransform => headTarget != null ? headTarget : transform;
        internal bool ValidForLegacyTarget => IsValidTarget;
        public bool IsGrounded => (movementFlags & 8) != 0;
        internal bool IsSliding => (movementFlags & 2) != 0;

        private byte movementFlags;

        private void Awake()
        {
            root = transform; proxies.Add(this);
            var head = new GameObject("Bloodlink Remote Player Aim Point");
            head.transform.SetParent(transform, false);
            head.transform.localPosition = Vector3.up * 1.35f;
            headTarget = head.transform;
            motion = gameObject.AddComponent<Rigidbody>();
            motion.useGravity = false; motion.drag = 0f; motion.detectCollisions = false;
            motion.constraints = RigidbodyConstraints.FreezeRotation; motion.interpolation = RigidbodyInterpolation.None;
        }

        private void OnEnable()
        {
            if (!activeTargets.Contains(this)) activeTargets.Add(this);
        }

        public void SetState(PlayerSnapshot state, bool isFresh)
        {
            if (state == null || state.PlayerId == 0) return;
            playerId = state.PlayerId;
            snapshotPosition = state.Position;
            snapshotRotation = state.Rotation;
            snapshotVelocity = state.Velocity;
            movementFlags = state.MovementFlags;
            snapshotReceivedAt = Time.unscaledTime;
            snapshotIsFresh = isFresh;
            isDead = (state.MovementFlags & 4) != 0 || state.Health == 0;
            hasSnapshot = true;
            UpdateCachedTransformData();
            transform.SetPositionAndRotation(Position, snapshotRotation);
            motion.velocity = isDead || !isFresh ? Vector3.zero : snapshotVelocity;
        }

        private void Update()
        {
            if (registrationLifetime == null && MonoSingleton<PortalManagerV2>.TryGetInstance(out var portalManager))
            {
                registrationLifetime = new CancellationTokenSource();
                portalManager.TargetTracker.RegisterTarget(this, registrationLifetime.Token);
            }
            UpdateCachedTransformData();
            if (hasSnapshot) transform.SetPositionAndRotation(Position, snapshotRotation);
        }

        public void SetData(ref TargetData data)
        {
            data.position = Position;
            data.headPosition = HeadPosition;
            data.realPosition = Position;
            data.realHeadPosition = HeadPosition;
            data.rotation = snapshotRotation;
            data.velocity = snapshotVelocity;
        }

        public void UpdateCachedTransformData()
        {
            if (!hasSnapshot)
            {
                Position = transform.position;
                HeadPosition = Position + Vector3.up * 1.35f;
                return;
            }

            var elapsed = Mathf.Clamp(Time.unscaledTime - snapshotReceivedAt, 0f, 0.1f);
            Position = snapshotPosition + snapshotVelocity * elapsed;
            HeadPosition = Position + Vector3.up * 1.35f;
        }

        public Transform LegacyHeadTransform => headTarget != null ? headTarget : transform;

        public static bool TryGetNextLegacyTarget(out RemotePlayerTargetProxy target)
        {
            target = null;
            var count = activeTargets.Count;
            if (count == 0) return false;
            var start = legacySelectionCursor % count;
            if (start < 0) start = 0;
            for (var i = 0; i < count; i++)
            {
                var index = (start + i) % count;
                var candidate = activeTargets[index];
                if (candidate == null || !candidate.IsValidTarget) continue;
                target = candidate;
                legacySelectionCursor = (index + 1) % count;
                return true;
            }
            return false;
        }

        private void OnDisable()
        {
            activeTargets.Remove(this);
        }

        private void OnDestroy()
        {
            activeTargets.Remove(this); proxies.Remove(this);
            if (registrationLifetime == null) return;
            registrationLifetime.Cancel();
            registrationLifetime.Dispose();
            registrationLifetime = null;
        }
    }
}
