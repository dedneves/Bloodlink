using System;
using System.Collections.Generic;
using System.Text;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Players
{
    public sealed class RemotePlayerVisual : MonoBehaviour
    {
        private struct TimedSnapshot
        {
            public PlayerSnapshot State;
            public float ReceivedAt;
        }

        private readonly List<TimedSnapshot> buffer = new List<TimedSnapshot>(8);
        private readonly List<Animator> animators = new List<Animator>();
        private readonly Dictionary<Animator, HashSet<int>> animatorParameterHashes = new Dictionary<Animator, HashSet<int>>();
        private readonly List<GameObject> remoteSprayInstances = new List<GameObject>();
        private Renderer[] visualRenderers;
        private MaterialPropertyBlock[] appearanceBlocks;
        private uint lastPrimaryColor = uint.MaxValue;
        private uint lastSecondaryColor = uint.MaxValue;
        private uint lastLightColor = uint.MaxValue;
        private byte lastGlowIntensity;
        private GameObject[] baseWeapons;
        private GameObject[] alternateWeapons;
        private Transform modelRoot;
        private Transform remoteHead;
        private Transform remoteRightArm;
        private Transform remoteChest;
        private Quaternion modelBaseLocalRotation = Quaternion.identity;
        private float landingLayerWeight;
        private PlayerNameplate nameplate;
        internal void SetNameplateHidden(bool hidden) { if (nameplate != null) nameplate.SetHidden(hidden); }
        private uint lastReceivedTick;
        private bool hasReceivedSnapshot;
        private Transform recoilingWeapon;
        private Vector3 weaponRestPosition;
        private Quaternion weaponRestRotation;
        private float recoilRemaining;
        private int lastDeadState = -1;
        private int lastVisualHealth = -1;
        private float authoritativeBloodUntil;
        private bool lastVisualDead;
        private float deathStartedAt;
        private Vector3 standingModelPosition;
        private bool deathPoseActive;
        private float nextAnimatorDiagnosticAt;
        private byte lastWeaponSlot = byte.MaxValue;
        private byte lastWeaponVariation = byte.MaxValue;
        private bool hasWeaponState;
        private bool lastWeaponAlternate;
        private Vector3 sampledPlanarVelocity;
        private bool hasRenderedPosition;

        public uint PlayerId { get; private set; }
        internal bool HasRenderableModel
        {
            get
            {
                if (visualRenderers == null || visualRenderers.Length == 0) return false;
                for (var i = 0; i < visualRenderers.Length; i++)
                {
                    var renderer = visualRenderers[i];
                    if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy) continue;
                    var skinned = renderer as SkinnedMeshRenderer;
                    if (skinned != null && skinned.sharedMesh != null) return true;
                    var filter = renderer.GetComponent<MeshFilter>();
                    if (filter != null && filter.sharedMesh != null) return true;
                }
                return false;
            }
        }

        public static RemotePlayerVisual Create(PlayerAnimations template, uint playerId, string playerName)
        {
            return Create(template, null, playerId, playerName);
        }

        public static RemotePlayerVisual Create(PlayerAnimations template, Transform sourcePlayerRoot, uint playerId, string playerName)
        {
            var root = new GameObject("Bloodlink Remote Player " + playerId);
            var visual = root.AddComponent<RemotePlayerVisual>();
            visual.PlayerId = playerId;

            var model = new GameObject("Remote V1 Runtime Model");
            model.transform.SetParent(root.transform, false);
            model.SetActive(false);

            // The V1 rig has renderers and its Animator on PlayerAnimations' root.
            // Clone its full transform hierarchy so those root renderers and the
            // controller's bone bindings survive. The parent stays inactive while
            // the clone is sanitized, so none of the copied singleton scripts run.
            var rig = Instantiate(template.gameObject, model.transform, false);
            rig.name = "Remote V1 Rig";
            rig.transform.localPosition = sourcePlayerRoot != null
                ? sourcePlayerRoot.InverseTransformPoint(template.transform.position)
                : template.transform.localPosition;
            // A remote V1 body follows the player's yaw. Do not inherit the local
            // camera pitch or PlayerAnimations' temporary slide-facing rotation.
            rig.transform.localRotation = Quaternion.identity;
            rig.transform.localScale = GetRelativeScale(template.transform, sourcePlayerRoot);
            foreach (var behaviour in rig.GetComponentsInChildren<Behaviour>(true))
            {
                var animator = behaviour as Animator;
                if (animator != null)
                {
                    animator.enabled = true;
                    animator.applyRootMotion = false;
                    animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                    animator.updateMode = AnimatorUpdateMode.UnscaledTime;
                    if (!visual.animators.Contains(animator)) visual.animators.Add(animator);
                }
                else behaviour.enabled = false;
            }
            foreach (var collider in rig.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
            foreach (var body in rig.GetComponentsInChildren<Rigidbody>(true))
            {
                body.isKinematic = true;
                body.useGravity = false;
            }
            foreach (var camera in rig.GetComponentsInChildren<Camera>(true)) camera.enabled = false;
            foreach (var audio in rig.GetComponentsInChildren<AudioSource>(true))
            {
                audio.Stop();
                audio.enabled = false;
            }
            visual.modelRoot = rig.transform;
            visual.standingModelPosition = rig.transform.localPosition;
            visual.modelBaseLocalRotation = Quaternion.identity;

            foreach (var renderer in model.GetComponentsInChildren<Renderer>(true))
            {
                renderer.enabled = true;
                renderer.gameObject.layer = 0;
                var skinned = renderer as SkinnedMeshRenderer;
                if (skinned != null) skinned.updateWhenOffscreen = true;
            }
            visual.visualRenderers = model.GetComponentsInChildren<Renderer>(true);
            visual.appearanceBlocks = new MaterialPropertyBlock[visual.visualRenderers.Length];
            for (var i = 0; i < visual.appearanceBlocks.Length; i++) visual.appearanceBlocks[i] = new MaterialPropertyBlock();

            visual.baseWeapons = RemapWeapons(template.weapons, template.transform, rig.transform);
            visual.alternateWeapons = RemapWeapons(template.altweapons, template.transform, rig.transform);
            var copiedAnimations = rig.GetComponent<PlayerAnimations>();
            visual.remoteHead = copiedAnimations != null ? copiedAnimations.head : null;
            visual.remoteRightArm = copiedAnimations != null ? copiedAnimations.rightArm : null;
            visual.remoteChest = copiedAnimations != null ? copiedAnimations.chest : null;
            // Disabled MonoBehaviours still receive Awake when their clone becomes
            // active. Remove local singleton/controllers before activating this rig.
            foreach (var script in rig.GetComponentsInChildren<MonoBehaviour>(true))
                DestroyImmediate(script);
            model.SetActive(true);
            rig.SetActive(true);
            foreach (var animator in visual.animators)
            {
                // The source player controller is deliberately disabled on the
                // clone. Keep the Animator itself fully live and detach its pose
                // from the source player's camera/root-motion settings.
                animator.Rebind();
                animator.enabled = true;
                animator.applyRootMotion = false;
                animator.speed = 1f;
                animator.updateMode = AnimatorUpdateMode.UnscaledTime;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                animator.Update(0f);
                visual.CacheAnimatorParameters(animator);
            }

            var plugin = Core.BloodlinkPlugin.Instance;
            if (plugin != null)
            {
                foreach (var animator in visual.animators)
                {
                    var controller = animator.runtimeAnimatorController;
                    plugin.LogRemoteAnimatorDiagnostics("Remote V1 animator initialized for player " + playerId +
                        ": controller=" + (controller != null ? controller.name : "<none>") +
                        ", avatar=" + (animator.avatar != null ? animator.avatar.name : "<none>") +
                        ", parameters=" + GetAnimatorParameterSummary(animator) +
                        ", enabled=" + animator.isActiveAndEnabled + ".");
                }
            }

            // The settings preview is a body on a turntable, not a teammate.
            if (playerId != uint.MaxValue) visual.nameplate = PlayerNameplate.Create(root.transform, playerId, playerName);
            return visual;
        }

        private static Vector3 GetRelativeScale(Transform source, Transform sourceRoot)
        {
            if (sourceRoot == null) return source.localScale;
            var sourceScale = source.lossyScale;
            var rootScale = sourceRoot.lossyScale;
            return new Vector3(
                Mathf.Abs(rootScale.x) > 0.0001f ? sourceScale.x / rootScale.x : sourceScale.x,
                Mathf.Abs(rootScale.y) > 0.0001f ? sourceScale.y / rootScale.y : sourceScale.y,
                Mathf.Abs(rootScale.z) > 0.0001f ? sourceScale.z / rootScale.z : sourceScale.z);
        }

        private static Transform RemapTransform(Transform source, Transform sourceRoot, Transform cloneRoot)
        {
            if (source == null) return null;
            var path = GetRelativePath(source, sourceRoot);
            return string.IsNullOrEmpty(path) ? null : cloneRoot.Find(path);
        }

        private static GameObject[] RemapWeapons(GameObject[] source, Transform sourceRoot, Transform cloneRoot)
        {
            if (source == null) return Array.Empty<GameObject>();
            var result = new GameObject[source.Length];
            for (var i = 0; i < source.Length; i++)
            {
                if (source[i] == null) continue;
                var path = GetRelativePath(source[i].transform, sourceRoot);
                var mapped = string.IsNullOrEmpty(path) ? null : cloneRoot.Find(path);
                result[i] = mapped != null ? mapped.gameObject : null;
            }
            return result;
        }

        private static string GetRelativePath(Transform target, Transform root)
        {
            var names = new List<string>();
            var current = target;
            while (current != null && current != root)
            {
                names.Insert(0, current.name);
                current = current.parent;
            }
            return current == root ? string.Join("/", names.ToArray()) : string.Empty;
        }

        private bool replayPresentation;
        internal void ApplyReplaySnapshot(PlayerSnapshot state, bool seek, float speed, float animationDelta = 0f)
        {
            replayPresentation = true;
            buffer.Clear();
            transform.SetPositionAndRotation(state.Position, Quaternion.Euler(0, state.Rotation.eulerAngles.y, 0));
            hasRenderedPosition = false;
            // LateUpdate leaves a replay actor alone, so its recoil and landing
            // weight run on the recording's clock here.
            if (seek) { RestoreWeaponRecoil(); landingLayerWeight = Mathf.Min(landingLayerWeight, 0.0001f); }
            float elapsed = seek ? 1f : speed <= 0f ? 0f : Mathf.Max(0f, animationDelta);
            UpdateWeaponRecoil(elapsed); UpdateAnimationLayers(elapsed);
            Push(state);
            Animate(state);
            foreach (var animator in animators)
                if (animator != null)
                {
                    // Replay owns animation time; do not also tick it through the
                    // live network visual's unscaled Animator update.
                    animator.enabled = false;
                    animator.speed = 1f;
                    animator.Update(seek || speed <= 0f ? 0f : Mathf.Max(0f, animationDelta));
                }
        }
        public void Push(PlayerSnapshot state)
        {
            if (state == null) return;
            var newlyDead = state.Health == 0 || (state.MovementFlags & 4) != 0;
            if (!replayPresentation && lastVisualHealth >= 0 && !lastVisualDead && state.Health < lastVisualHealth && Time.unscaledTime >= authoritativeBloodUntil)
                PlayerBloodEffects.Spawn(state.Position + Vector3.up * 0.5f, -transform.forward);
            lastVisualHealth = state.Health;
            lastVisualDead = newlyDead;
            if (!hasReceivedSnapshot || state.Tick != lastReceivedTick)
            {
                if (buffer.Count > 0)
                {
                    var previous = buffer[buffer.Count - 1];
                    var elapsed = Time.unscaledTime - previous.ReceivedAt;
                    if (elapsed > 0.005f && elapsed < 0.5f)
                    {
                        var observed = Vector3.ProjectOnPlane((state.Position - previous.State.Position) / elapsed, Vector3.up);
                        if (observed.sqrMagnitude < 260f * 260f) sampledPlanarVelocity = observed;
                    }
                }
                buffer.Add(new TimedSnapshot { State = state, ReceivedAt = Time.unscaledTime });
                lastReceivedTick = state.Tick;
                hasReceivedSnapshot = true;
                while (buffer.Count > 24) buffer.RemoveAt(0);
            }
            if (nameplate != null) nameplate.SetState(state.PlayerName, state.Health, (state.MovementFlags & 4) != 0, state.PrimaryColor);
            if ((state.MovementFlags & 4) != 0) SetWeapon(0, 0);
            else SetWeapon(state.WeaponSlot, state.WeaponVariation, state.WeaponAlternate);
            ApplyAppearance(state.PrimaryColor, state.SecondaryColor, state.LightColor, state.GlowIntensity);
        }

        private void LateUpdate()
        {
            if (replayPresentation) return;
            UpdateWeaponRecoil(Time.unscaledDeltaTime);
            UpdateAnimationLayers(Time.unscaledDeltaTime);
            if (buffer.Count == 0) return;
            var renderTime = Time.unscaledTime - 0.1f;
            var first = buffer[0];
            var last = buffer[buffer.Count - 1];
            if (renderTime <= first.ReceivedAt)
            {
                Apply(first.State.Position, first.State.Rotation);
                Animate(first.State);
                return;
            }
            for (var i = 1; i < buffer.Count; i++)
            {
                var next = buffer[i];
                if (renderTime <= next.ReceivedAt)
                {
                    var previous = buffer[i - 1];
                    var duration = Mathf.Max(0.001f, next.ReceivedAt - previous.ReceivedAt);
                    var t = Mathf.Clamp01((renderTime - previous.ReceivedAt) / duration);
                    Apply(Vector3.Lerp(previous.State.Position, next.State.Position, t), Quaternion.Slerp(previous.State.Rotation, next.State.Rotation, t));
                    Animate(next.State);
                    return;
                }
            }
            var extrapolation = Mathf.Clamp(renderTime - last.ReceivedAt, 0f, 0.1f);
            Apply(last.State.Position + last.State.Velocity * extrapolation, last.State.Rotation);
            Animate(last.State);
        }

        public void PlayWeaponFire(byte slot, byte variation, byte fireKind, Quaternion aimRotation, bool weaponAlternate = false,
            byte detail = 0, bool hasPoint = false, Vector3 point = default)
        {
            SetWeapon(slot, variation, weaponAlternate);
            var selected = slot > 0 ? slot - 1 : byte.MaxValue;
            var weapons = lastWeaponAlternate ? alternateWeapons : baseWeapons;
            if (selected >= weapons.Length || weapons[selected] == null) return;
            var weapon = weapons[selected].transform;
            if (!replayPresentation)
            {
                // Beams (revolver, railcannon, coins, ricochets) arrive as
                // resolved WeaponBeam records; explosions as WeaponExplosion.
                PlayMuzzleFlash(weapon.gameObject, slot, variation, fireKind, aimRotation, weaponAlternate);
                PlayWeaponSound(weapon.position, slot, variation, fireKind, weaponAlternate, detail);
                if (slot == 2 && fireKind == 2 && !weaponAlternate) PlayShotgunPellets(weapon.gameObject, variation, aimRotation, detail);
                else if (slot == 2 && fireKind == 10 && hasPoint) PlayHammerImpact(variation, detail, point, aimRotation);
            }
            foreach (var animator in animators)
            {
                SetFloatIfPresent(animator, "ShootSpeed", 1f);
                SetTriggerIfPresent(animator, slot == 5 && fireKind == 9 ? "Spray" : "Shoot");
            }
            if (recoilingWeapon != weapon)
            {
                RestoreWeaponRecoil();
                recoilingWeapon = weapon;
                weaponRestPosition = weapon.localPosition;
                weaponRestRotation = weapon.localRotation;
            }
            recoilRemaining = 0.075f;
            weapon.localPosition = weaponRestPosition + Vector3.back * 0.055f;
            weapon.localRotation = weaponRestRotation * Quaternion.Euler(-5f, 0f, 0f);
        }

        public void PlayPlayerAnimation(PlayerAnimationEvent animation)
        {
            if (animation == null) return;
            foreach (var animator in animators)
            {
                if (animation.Action == PlayerAnimationAction.Punch)
                {
                    SetFloatIfPresent(animator, "PunchSpeed", animation.Speed);
                    SetTriggerIfPresent(animator, "Punch");
                }
                else if (animation.Action == PlayerAnimationAction.CoinToss)
                {
                    SetTriggerIfPresent(animator, "CoinToss");
                }
                else if (animation.Action == PlayerAnimationAction.Parry)
                {
                    SetTriggerIfPresent(animator, "Parry");
                }
                else if (animation.Action == PlayerAnimationAction.Jump)
                {
                    SetTriggerIfPresent(animator, "Jump");
                }
                else if (animation.Action == PlayerAnimationAction.Land)
                {
                    landingLayerWeight = Mathf.Clamp01(animation.Speed);
                    if (animator.layerCount > 1) animator.SetLayerWeight(1, landingLayerWeight);
                }
            }
        }

        internal void PlaySpray(SprayProjectile launch, Vector3 gravity)
        {
            GameObject prefab;
            if (launch.Kind == SprayProjectileKind.Gasoline)
            {
                var launcher = PlayerWeaponResources.Find<RocketLauncher>(launch.Variation);
                prefab = launcher != null && launcher.napalmProjectile != null ? launcher.napalmProjectile.gameObject : null;
            }
            else
            {
                var nailgun = PlayerWeaponResources.Find<Nailgun>(launch.Variation);
                prefab = nailgun == null ? null : launch.Kind == SprayProjectileKind.HeatedNail ? nailgun.heatedNail : nailgun.nail;
            }
            LaunchSpray(prefab, launch, gravity, remoteSprayInstances, 64);
        }

        private static readonly List<GameObject> enemyNails = new List<GameObject>();
        internal static void PlayEnemyNail(GameObject prefab, SprayProjectile launch, Vector3 gravity) =>
            LaunchSpray(prefab, launch, gravity, enemyNails, 128);

        private static void LaunchSpray(GameObject prefab, SprayProjectile launch, Vector3 gravity, List<GameObject> instances, int maximum)
        {
            if (prefab == null) return;
            TrimInstances(instances, maximum);
            var instance = InstantiateCosmeticProjectile(prefab, launch.Position, Quaternion.LookRotation(launch.Velocity),
                launch.Velocity, gravity, Vector3.zero, 3f, "Bloodlink remote spray");
            if (instance == null) return;
            var flight = instance.GetComponent<CosmeticProjectileFlight>();
            if (launch.Kind == SprayProjectileKind.Gasoline) flight.SetImpact(CosmeticImpact.Vanish);
            else
            {
                flight.SetImpact(CosmeticImpact.Stick, 1f);
                flight.FaceAgainstVelocity();
                // The native nail clears/starts its trail at spawn; a copy instantiated at
                // the muzzle must not draw a streak from the prefab origin.
                foreach (var trail in instance.GetComponentsInChildren<TrailRenderer>(true)) trail.Clear();
            }
            instances.Add(instance);
        }

        internal GameObject CreateProjectile(PlayerProjectileState state)
        {
            var prefab = FindProjectilePrefab(state.Kind, state.Variation, state.Alternate);
            if (prefab == null) return null;
            if (state.Kind == PlayerProjectileKind.Coin) PlayPrefabOneShots(prefab, state.Position);
            var instance = InstantiateCosmeticProjectile(prefab, state.Position, state.Rotation, Vector3.zero, Vector3.zero, Vector3.zero, 10f, "Bloodlink remote projectile");
            // Its owner reports where it is; nothing is simulated here.
            if (instance != null) instance.GetComponent<CosmeticProjectileFlight>().enabled = false;
            return instance;
        }

        private static GameObject FindProjectilePrefab(PlayerProjectileKind kind, byte variation, bool alternate)
        {
            switch (kind)
            {
                case PlayerProjectileKind.Coin:
                {
                    var revolver = PlayerWeaponResources.Find<Revolver>(variation, alternate) ?? PlayerWeaponResources.Find<Revolver>(variation);
                    return revolver != null ? revolver.coin : null;
                }
                case PlayerProjectileKind.Saw: case PlayerProjectileKind.HeatedSaw:
                {
                    var nailgun = PlayerWeaponResources.Find<Nailgun>(variation, true);
                    return nailgun == null ? null : kind == PlayerProjectileKind.HeatedSaw ? nailgun.heatedNail : nailgun.nail;
                }
                case PlayerProjectileKind.Chainsaw:
                {
                    var shotgun = PlayerWeaponResources.Find<Shotgun>(variation);
                    if (shotgun != null && shotgun.chainsaw != null) return shotgun.chainsaw.gameObject;
                    var hammer = PlayerWeaponResources.Find<ShotgunHammer>(variation, true);
                    return hammer != null && hammer.chainsaw != null ? hammer.chainsaw.gameObject : null;
                }
                case PlayerProjectileKind.Core:
                {
                    var hammer = alternate ? PlayerWeaponResources.Find<ShotgunHammer>(variation, true) : null;
                    if (hammer != null && hammer.grenade != null) return hammer.grenade;
                    var shotgun = PlayerWeaponResources.Find<Shotgun>(variation);
                    return shotgun != null ? shotgun.grenade : null;
                }
                case PlayerProjectileKind.Rocket: case PlayerProjectileKind.Cannonball:
                {
                    var launcher = PlayerWeaponResources.Find<RocketLauncher>(variation);
                    if (launcher == null) return null;
                    return kind == PlayerProjectileKind.Rocket ? launcher.rocket : launcher.cannonBall != null ? launcher.cannonBall.gameObject : null;
                }
                case PlayerProjectileKind.Drill:
                {
                    var rail = PlayerWeaponResources.Find<Railcannon>(variation);
                    return rail != null && rail.beam != null && rail.beam.GetComponent<Harpoon>() != null ? rail.beam : null;
                }
                default:
                {
                    var nailgun = PlayerWeaponResources.Find<Nailgun>(variation, alternate) ?? PlayerWeaponResources.Find<Nailgun>(variation);
                    if (nailgun == null) return null;
                    return kind == PlayerProjectileKind.Magnet ? nailgun.magnetNail : nailgun.zapper != null ? nailgun.zapper.gameObject : null;
                }
            }
        }

        internal bool TryGetMuzzle(out Vector3 muzzle)
        {
            var selected = lastWeaponSlot > 0 ? lastWeaponSlot - 1 : byte.MaxValue;
            var weapons = lastWeaponAlternate ? alternateWeapons : baseWeapons;
            bool held = selected < weapons.Length && weapons[selected] != null;
            muzzle = held ? weapons[selected].transform.position : transform.position;
            return held;
        }

        private readonly List<GameObject> remoteBeams = new List<GameObject>();
        private readonly List<GameObject> remoteExplosions = new List<GameObject>();

        // A beam segment resolved by the shooter's own native RevolverBeam
        // (primary shot, ricochet, coin reflection, railcannon). Drawn with the
        // same prefab in its native visual-only mode (fake = true).
        public void PlayWeaponBeam(WeaponBeamEvent beam)
        {
            if (beam == null || beam.OwnerPlayerId != PlayerId || replayPresentation) return;
            var prefab = PlayerWeaponResources.FindBeamPrefab(beam.PrefabName);
            if (prefab == null)
            {
                // The viewer has not loaded that exact prefab: fall back to the
                // same weapon's beam when the viewer owns it.
                if (beam.WeaponSlot == 1)
                {
                    var revolver = PlayerWeaponResources.Find<Revolver>(beam.WeaponVariation, beam.WeaponAlternate) ?? PlayerWeaponResources.Find<Revolver>(beam.WeaponVariation);
                    if (revolver != null) prefab = beam.PrefabName.IndexOf("Super", StringComparison.OrdinalIgnoreCase) >= 0 ? revolver.revolverBeamSuper : revolver.revolverBeam;
                }
                else if (beam.WeaponSlot == 4)
                {
                    var rail = PlayerWeaponResources.Find<Railcannon>(beam.WeaponVariation);
                    if (rail != null) prefab = rail.beam;
                }
            }
            var start = beam.Start;
            if (beam.Primary)
            {
                // The shooter's line starts at their first-person barrel; start
                // ours at the avatar's gun when it is where the shot came from.
                if (TryGetMuzzle(out var muzzle))
                {
                    var toEnd = beam.End - muzzle;
                    if ((muzzle - beam.Start).sqrMagnitude < 16f && toEnd.sqrMagnitude > 0.25f) start = muzzle + toEnd.normalized * .35f;
                }
            }
            TrimInstances(remoteBeams, 32);
            var instance = PlayNativeBeam(prefab, start, beam.End, beam.HitSurface);
            if (instance != null) remoteBeams.Add(instance);
        }

        // An Explosion the shooter's own weapon created (rocket, core, pump,
        // malicious beam, knuckleblaster...). Presented harmless; any damage
        // or knockback already happened on the authoritative path.
        public void PlayWeaponExplosion(WeaponExplosionEvent explosion)
        {
            if (explosion == null || explosion.OwnerPlayerId != PlayerId || replayPresentation) return;
            var prefab = PlayerWeaponResources.FindExplosionPrefab(explosion.PrefabName);
            if (prefab == null) return;
            TrimInstances(remoteExplosions, 10);
            var instance = SpawnCosmeticExplosion(prefab, explosion.Position, explosion.Rotation, explosion.MaxSize);
            if (instance == null) return;
            instance.GetComponent<RemoteWeaponEffectMarker>().OwnerPlayerId = PlayerId;
            remoteExplosions.Add(instance);
        }

        // Presents the game's own RevolverBeam prefab in its native visual-only
        // mode: with fake = true, Start() skips Shoot() (no raycast damage, no
        // ricochet, no coin interaction) and only fades the line, light and
        // muzzle child. The native hit particle is placed at the impact point.
        private GameObject PlayNativeBeam(GameObject prefab, Vector3 origin, Vector3 end, bool hitSurface)
        {
            if (prefab == null || prefab.GetComponent<RevolverBeam>() == null || prefab.GetComponent<LineRenderer>() == null) return null;
            var direction = end - origin;
            if (direction.sqrMagnitude < 0.0001f) return null;
            direction.Normalize();
            var guard = new GameObject("Bloodlink inactive remote beam"); guard.SetActive(false);
            GameObject go = null;
            try
            {
                go = Instantiate(prefab, origin, Quaternion.LookRotation(direction), guard.transform);
                go.name = "Bloodlink remote beam " + PlayerId;
                go.AddComponent<RemoteWeaponEffectMarker>().OwnerPlayerId = PlayerId;
                var beam = go.GetComponent<RevolverBeam>();
                beam.fake = true; beam.aimAssist = false; beam.ricochetAmount = 0; beam.sourceWeapon = null;
                beam.alternateStartPoint = Vector3.zero; beam.canHitProjectiles = false; beam.hitAmount = 1;
                PrepareVisualOnly(go);
                // Same work as RevolverBeam.FakeShoot, which needs the LineRenderer
                // cached by Start(); set it here so the first frame is already correct.
                var line = go.GetComponent<LineRenderer>();
                line.useWorldSpace = true; line.positionCount = 2; line.SetPosition(0, origin); line.SetPosition(1, end);
                if (go.transform.childCount > 0)
                {
                    var child = go.transform.GetChild(0);
                    if (beam.noMuzzleflash) child.gameObject.SetActive(false);
                    else child.SetPositionAndRotation(origin, go.transform.rotation);
                }
                go.transform.SetParent(null, true); go.SetActive(true);
                Destroy(go, 3f); // fallback; the native fade normally destroys it first
                Core.BloodlinkPlugin.Instance?.TrackReplaySpawn(line);
                if (hitSurface && beam.hitParticle != null)
                {
                    var rotation = Quaternion.LookRotation(direction);
                    // HitSomething orients the native hit particle to the surface normal.
                    if (Physics.Raycast(end - direction * .5f, direction, out var hit, 1f, LayerMaskDefaults.Get(LMD.Environment), QueryTriggerInteraction.Ignore))
                        rotation = Quaternion.LookRotation(hit.normal);
                    SpawnHarmlessEffect(beam.hitParticle, end, rotation, 3f);
                }
                return go;
            }
            catch (Exception error)
            {
                if (go != null) Destroy(go);
                Core.BloodlinkPlugin.Instance?.LogPresentationWarning("Remote beam presentation failed: " + error.Message);
                return null;
            }
            finally { Destroy(guard); }
        }

        // Native MonoBehaviours that only animate, fade or self-destruct an
        // effect. Every other script on a remote presentation is destroyed
        // before activation, so its Awake/OnEnable never run (no ObjectTracker
        // registration, no ObjectActivator, no gasoline ignition, no damage).
        private static readonly HashSet<string> visualOnlyScripts = new HashSet<string>(StringComparer.Ordinal)
        {
            "Explosion", "ExplosionController", "RevolverBeam", "RemoveOnTime", "ScaleNFade", "ScrollingTexture",
            "AlwaysLookAtCamera", "AnimatedTexture", "Spin", "PortalAwareLight", "PortalAwareRenderer",
            "LightningStrikeDecorative_Animated", "Screenshaker", "CheckForScroller", "DestroyOnCheckpointRestart",
            "PlayOnAwakeTracker", "RemoteWeaponEffectMarker", "CosmeticProjectileFlight", "RemoteMuzzleLightFade",
            "RemoteEnemyExplosionLifetime", "SpriteController", "CopyLineRenderer", "ElectricityLine", "SpriteGetVariationColor",
            // Presentation-only helpers found on player projectile prefabs (atlas):
            "PortalAwareParticleSystem", "PortalAwareRendererIgnore", "PortalAwareRendererTarget", "CopyColor", "Crossfade",
            "FloatingPointErrorPreventer", "RemoteProjectileLook"
        };

        private static readonly List<AudioSource> relayedSources = new List<AudioSource>(4);

        // RandomPitch (playOnEnable) restarts its source through AudioSource.Play().
        // On the shooter's machine that source sits on a world-space native
        // effect, so WorldAudioSync already relays it to us when it is a spatial
        // one-shot (same filter as WorldAudioSync.ShouldSendLocal). Those
        // sources must stay silent here, or every viewer hears them twice.
        private static void CollectShooterRelayedSources(GameObject root, List<AudioSource> into)
        {
            foreach (var pitch in root.GetComponentsInChildren<RandomPitch>(true))
            {
                if (!pitch.playOnEnable) continue;
                var source = pitch.aud != null ? pitch.aud : pitch.GetComponent<AudioSource>();
                if (source == null || source.clip == null || source.loop || source.spatialBlend < 0.05f || source.clip.length > 8f) continue;
                if (!into.Contains(source)) into.Add(source);
            }
        }

        private static void PrepareVisualOnly(GameObject instance)
        {
            CollectShooterRelayedSources(instance, relayedSources);
            foreach (var source in instance.GetComponentsInChildren<AudioSource>(true))
            {
                if (relayedSources.Contains(source)) { source.playOnAwake = false; source.enabled = false; continue; }
                // A remote shot is never a 2D sound for this viewer.
                if (source.spatialBlend < 1f) { source.spatialBlend = 1f; source.maxDistance = Mathf.Min(source.maxDistance, 80f); }
            }
            relayedSources.Clear();
            foreach (var controller in instance.GetComponentsInChildren<ExplosionController>(true)) controller.tryIgniteGasoline = false;
            var scripts = instance.GetComponentsInChildren<MonoBehaviour>(true);
            for (var i = scripts.Length - 1; i >= 0; i--)
            {
                var script = scripts[i];
                if (script == null || visualOnlyScripts.Contains(script.GetType().Name)) continue;
                try { DestroyImmediate(script); } catch { }
                if (script != null) script.enabled = false; // kept alive by a RequireComponent dependency
            }
            foreach (var collider in instance.GetComponentsInChildren<Collider>(true))
                if (collider.GetComponent<Explosion>() == null) collider.enabled = false;
            foreach (var body in instance.GetComponentsInChildren<Rigidbody>(true))
            {
                body.isKinematic = true;
                body.useGravity = false;
                body.detectCollisions = false;
            }
            // The game draws the shooter's own flashes with the weapon camera,
            // over everything. A teammate's flash is part of the world.
            foreach (var part in instance.GetComponentsInChildren<Transform>(true))
                if (part.gameObject.layer == AlwaysOnTopLayer) part.gameObject.layer = 0;
            if (instance.GetComponentInChildren<SpriteController>(true) != null) instance.AddComponent<RemoteSpriteEnd>();
        }
        private const int AlwaysOnTopLayer = 13;

        // Spawns a native hit/impact effect for presentation only. Effects that
        // carry an Explosion go through the harmless explosion path.
        internal static GameObject SpawnHarmlessEffect(GameObject prefab, Vector3 point, Quaternion rotation, float lifetime)
        {
            if (prefab == null) return null;
            if (prefab.GetComponentInChildren<Explosion>(true) != null) return SpawnCosmeticExplosion(prefab, point, rotation, 0f);
            var guard = new GameObject("Bloodlink inactive remote hit"); guard.SetActive(false);
            GameObject effect = null;
            try
            {
                effect = Instantiate(prefab, point, rotation, guard.transform);
                effect.AddComponent<RemoteWeaponEffectMarker>();
                PrepareVisualOnly(effect);
                effect.transform.SetParent(null, true); effect.SetActive(true);
                Destroy(effect, Mathf.Clamp(lifetime, .1f, 10f));
                Core.BloodlinkPlugin.Instance?.TrackReplaySpawn(effect.transform);
                return effect;
            }
            catch (Exception error)
            {
                if (effect != null) Destroy(effect);
                Core.BloodlinkPlugin.Instance?.LogPresentationWarning("Remote hit effect presentation failed: " + error.Message);
                return null;
            }
            finally { Destroy(guard); }
        }

        // Native Explosion in its harmless mode: harmless gates OnTriggerEnter
        // and portal overlaps, Collide is refused by RemoteWeaponExplosionCollideGuard,
        // and all damage/push values are zeroed. Growth, light, chunks and fade
        // stay native; RemoteEnemyExplosionLifetime is the watchdog.
        internal static GameObject SpawnCosmeticExplosion(GameObject prefab, Vector3 position, Quaternion rotation, float reportedMaxSize)
        {
            if (prefab == null) return null;
            var authored = prefab.GetComponentInChildren<Explosion>(true);
            if (authored == null) return null;
            var multiplier = reportedMaxSize > 0f && authored.maxSize > 0f ? Mathf.Clamp(reportedMaxSize / authored.maxSize, .25f, 4f) : 1f;
            var guard = new GameObject("Bloodlink inactive remote explosion"); guard.SetActive(false);
            GameObject instance = null;
            try
            {
                instance = Instantiate(prefab, position, rotation, guard.transform);
                instance.name = "Bloodlink remote weapon explosion";
                instance.AddComponent<RemoteWeaponEffectMarker>();
                var effects = instance.GetComponentsInChildren<Explosion>(true);
                float radius = 0f;
                foreach (var effect in effects)
                {
                    effect.harmless = true; effect.enemy = false; effect.damage = 0; effect.playerDamageOverride = 0;
                    effect.enemyDamageMultiplier = 0f; effect.pushForceMultiplier = 0f; effect.sourceWeapon = null;
                    effect.ignite = false; effect.friendlyFire = false; effect.ultrabooster = false; effect.boosted = false;
                    effect.playerProjectileForceDirection = null;
                    effect.maxSize *= multiplier;
                    radius = Mathf.Max(radius, effect.maxSize * Explosion.globalSizeMulti);
                }
                PrepareVisualOnly(instance);
                instance.AddComponent<Enemies.RemoteEnemyExplosionLifetime>().Prepare(effects, Mathf.Max(.5f, radius));
                instance.transform.SetParent(null, true); instance.SetActive(true);
                Core.BloodlinkPlugin.Instance?.TrackReplaySpawn(instance.transform);
                return instance;
            }
            catch (Exception error)
            {
                if (instance != null) Destroy(instance);
                Core.BloodlinkPlugin.Instance?.LogPresentationWarning("Remote weapon explosion presentation failed: " + error.Message);
                return null;
            }
            finally { Destroy(guard); }
        }

        private readonly List<GameObject> remotePellets = new List<GameObject>();
        private void PlayShotgunPellets(GameObject weapon, byte variation, Quaternion aim, byte charge)
        {
            var shotgun = PlayerWeaponResources.Find<Shotgun>(variation);
            if (shotgun == null || shotgun.bullet == null) return;
            // Shotgun.Shoot: 12 pellets; pump (variation 1) fires 10/16/24 by
            // charge with spread /1.5, x1, x2; an overpumped shot (3) fires no
            // pellets and its explosion arrives as a WeaponExplosion record.
            int count = 12; float spreadScale = 1f;
            if (variation == 1)
            {
                switch (charge)
                {
                    case 0: count = 10; spreadScale = 1f / 1.5f; break;
                    case 1: count = 16; break;
                    case 2: count = 24; spreadScale = 2f; break;
                    default: count = 0; break;
                }
            }
            if (count == 0) return;
            var projectile = shotgun.bullet.GetComponent<Projectile>();
            float speed = projectile != null && projectile.speed > 1f ? projectile.speed : 250f;
            float spread = Mathf.Max(0f, shotgun.spread) * spreadScale;
            // Pellet impacts: the native explosionEffect when it is a pure hit
            // effect. An Explosion would already be relayed by the shooter.
            var impact = projectile != null && projectile.explosionEffect != null &&
                projectile.explosionEffect.GetComponentInChildren<Explosion>(true) == null ? projectile.explosionEffect : null;
            for (var i = remotePellets.Count - 1; i >= 0; i--) if (remotePellets[i] == null) remotePellets.RemoveAt(i);
            Vector3 origin = weapon.transform.position + aim * Vector3.forward * .35f;
            for (int i = 0; i < count && remotePellets.Count < 48; i++)
            {
                // Same per-pellet random rotation the native Shotgun.Shoot applies.
                var rotation = aim * Quaternion.Euler(UnityEngine.Random.Range(-spread, spread), UnityEngine.Random.Range(-spread, spread), UnityEngine.Random.Range(-spread, spread));
                var direction = rotation * Vector3.forward;
                var pellet = InstantiateCosmeticProjectile(shotgun.bullet, origin, rotation, direction * speed, Vector3.zero, Vector3.zero,
                    1f, "Bloodlink Remote Pellet " + PlayerId);
                if (pellet == null) continue;
                pellet.GetComponent<CosmeticProjectileFlight>().SetImpact(CosmeticImpact.Vanish, 0f, i < 6 ? impact : null);
                remotePellets.Add(pellet);
            }
        }

        private void PlayHammerImpact(byte variation, byte detail, Vector3 point, Quaternion aim)
        {
            var hammer = PlayerWeaponResources.Find<ShotgunHammer>(variation, true);
            if (hammer == null || hammer.hitImpactParticle == null || hammer.hitImpactParticle.Length == 0) return;
            var tier = Mathf.Clamp(detail & 3, 0, hammer.hitImpactParticle.Length - 1);
            SpawnHarmlessEffect(hammer.hitImpactParticle[tier], point, aim, 3f);
        }

        private static void TrimInstances(List<GameObject> instances, int maximum)
        {
            for (var i = instances.Count - 1; i >= 0; i--)
                if (instances[i] == null) instances.RemoveAt(i);
            while (instances.Count >= maximum)
            {
                if (instances[0] != null) Destroy(instances[0]);
                instances.RemoveAt(0);
            }
        }

        private static GameObject InstantiateCosmeticProjectile(GameObject prefab, Vector3 position, Quaternion rotation,
            Vector3 velocity, Vector3 gravity, Vector3 angularVelocity, float lifetime, string objectName)
        {
            if (prefab == null) return null;
            try
            {
                var template = ProjectileTemplate(prefab);
                if (template == null) return null;
                var instance = Instantiate(template, position, rotation);
                instance.name = objectName;
                var flight = instance.GetComponent<CosmeticProjectileFlight>();
                flight.Initialize(velocity, gravity, angularVelocity, lifetime);
                instance.SetActive(true);
                Core.BloodlinkPlugin.Instance?.TrackReplaySpawn(flight);
                return instance;
            }
            catch (Exception error)
            {
                Core.BloodlinkPlugin.Instance?.LogPresentationWarning("Remote projectile presentation failed: " + error.Message);
                return null;
            }
        }

        // Stripping a native projectile down to what can be seen is the costly
        // part. It is done once per prefab; every shot copies the result.
        private static readonly Dictionary<GameObject, GameObject> projectileTemplates = new Dictionary<GameObject, GameObject>();
        private static GameObject templateHolder;
        private static readonly Dictionary<GameObject, GameObject> flashTemplates = new Dictionary<GameObject, GameObject>();
        internal static void ClearProjectileTemplates()
        {
            projectileTemplates.Clear(); flashTemplates.Clear();
            if (templateHolder != null) Destroy(templateHolder);
            templateHolder = null;
        }
        private static void EnsureTemplateHolder()
        {
            if (templateHolder != null) return;
            templateHolder = new GameObject("Bloodlink remote projectile templates");
            templateHolder.SetActive(false);
            DontDestroyOnLoad(templateHolder);
        }
        // The flash fades with the game's own scripts: without them its star
        // stayed at full size until the copy was destroyed.
        private static GameObject FlashTemplate(GameObject prefab)
        {
            if (flashTemplates.TryGetValue(prefab, out var template)) return template;
            EnsureTemplateHolder();
            flashTemplates[prefab] = null; // never retried, as above
            GameObject instance = null;
            try
            {
                instance = Instantiate(prefab, templateHolder.transform);
                instance.SetActive(false);
                instance.name = prefab.name;
                PrepareVisualOnly(instance);
                // The shot's sound is played once by PlayPrefabOneShots.
                foreach (var audio in instance.GetComponentsInChildren<AudioSource>(true)) { audio.playOnAwake = false; audio.enabled = false; }
                foreach (var particle in instance.GetComponentsInChildren<ParticleSystem>(true)) { var main = particle.main; main.playOnAwake = true; }
                instance.AddComponent<RemoteWeaponEffectMarker>();
                instance.AddComponent<RemoteMuzzleLightFade>();
                flashTemplates[prefab] = instance;
                return instance;
            }
            catch { if (instance != null) Destroy(instance); throw; }
        }
        private static GameObject ProjectileTemplate(GameObject prefab)
        {
            if (projectileTemplates.TryGetValue(prefab, out var template)) return template;
            EnsureTemplateHolder();
            // Never retried: a prefab that fails once fails on every shot.
            projectileTemplates[prefab] = null;
            GameObject instance = null;
            try
            {
                instance = Instantiate(prefab, templateHolder.transform);
                instance.SetActive(false);
                instance.AddComponent<RemoteWeaponEffectMarker>();
                RemoteProjectileLook.Read(instance);
                // Gameplay scripts (Grenade, Nail, Harpoon, Magnet, Zapper...) are
                // destroyed before activation: their Awake would register the copy
                // with ObjectTracker/WeaponCharges and their collisions deal damage.
                PrepareVisualOnly(instance);
                foreach (var behaviour in instance.GetComponentsInChildren<Behaviour>(true))
                {
                    if (behaviour is MonoBehaviour) continue; // already filtered above
                    if (behaviour is Light) continue; // keep the authored glow (rocket, core, nail)
                    // Keep authored model/sprite animation running; never fire its events.
                    if (behaviour is Animator animator) { animator.fireEvents = false; animator.applyRootMotion = false; continue; }
                    if (behaviour is AudioSource source)
                    {
                        // Loops (rocket engine, saw hum) are never relayed as world
                        // audio, so the native looping source plays here; one-shots
                        // either come through world audio or are not part of flight.
                        if (source.loop && source.playOnAwake) continue;
                        source.Stop();
                        source.enabled = false;
                        continue;
                    }
                    behaviour.enabled = false;
                }
                // Keep the prefab's authored renderer states. Forcing every renderer on
                // showed placeholder/disabled sprites as flat "PNG" cards. Only when the
                // prefab relies on its (destroyed) gameplay script to reveal the model
                // later, reveal its 3D renderers - never its sprite cards.
                bool anyVisible = false;
                foreach (var renderer in instance.GetComponentsInChildren<Renderer>(true))
                    if (renderer.enabled && !(renderer is SpriteRenderer)) { anyVisible = true; break; }
                if (!anyVisible)
                    foreach (var renderer in instance.GetComponentsInChildren<Renderer>(true))
                        if (!(renderer is SpriteRenderer)) renderer.enabled = true;
                instance.AddComponent<CosmeticProjectileFlight>();
                projectileTemplates[prefab] = instance;
                return instance;
            }
            catch { if (instance != null) Destroy(instance); throw; }
        }

        private void PlayMuzzleFlash(GameObject weapon, byte slot, byte variation, byte fireKind, Quaternion aimRotation, bool alternate)
        {
            if (weapon == null) return;
            GameObject flashPrefab = null;
            Transform muzzle = weapon.transform;
            switch (slot)
            {
                case 2:
                    // The hammer has no muzzle flash; its impact is presented separately.
                    if (alternate) return;
                    var shotgun = PlayerWeaponResources.Find<Shotgun>(variation);
                    if (shotgun != null && fireKind != 4) flashPrefab = shotgun.muzzleFlash;
                    break;
                case 3:
                    var nailgun = PlayerWeaponResources.Find<Nailgun>(variation, alternate);
                    // Magnet and zapper shots have no muzzle flash natively.
                    if (fireKind == 7) return;
                    if (nailgun != null) flashPrefab = nailgun.muzzleFlash;
                    break;
                case 5:
                    var launcher = PlayerWeaponResources.Find<RocketLauncher>(variation);
                    if (launcher != null && fireKind != 9) flashPrefab = launcher.muzzleFlash;
                    break;
            }

            if (flashPrefab != null)
            {
                PlayPrefabOneShots(flashPrefab, muzzle.position);
                var template = FlashTemplate(flashPrefab);
                if (template == null) return;
                var flash = Instantiate(template, muzzle.position, aimRotation);
                flash.GetComponent<RemoteWeaponEffectMarker>().OwnerPlayerId = PlayerId;
                flash.SetActive(true);
                Core.BloodlinkPlugin.Instance?.TrackReplaySpawn(flash.transform);
                Destroy(flash, 1.25f); // the native fade normally ends it first
                return;
            }

            var lightObject = new GameObject("Bloodlink Remote Muzzle Flash");
            lightObject.transform.SetPositionAndRotation(muzzle.position, aimRotation);
            var light = lightObject.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = slot == 4 ? new Color(0.2f, 0.8f, 1f) : new Color(1f, 0.32f, 0.08f);
            light.intensity = slot == 4 ? 5f : 2.5f;
            light.range = slot == 4 ? 5f : 2.25f;
            Destroy(lightObject, 0.08f);
        }

        // The shooter hears these from their first-person gun AudioSources,
        // which sit under the local player and are never relayed as world audio.
        private void PlayWeaponSound(Vector3 position, byte slot, byte variation, byte fireKind, bool alternate, byte detail)
        {
            switch (slot)
            {
                case 1:
                {
                    var revolver = PlayerWeaponResources.Find<Revolver>(variation, alternate) ?? PlayerWeaponResources.Find<Revolver>(variation);
                    if (revolver == null) return;
                    if (fireKind == 0)
                    {
                        if (revolver.gunShots != null && revolver.gunShots.Length > 0)
                            PlayClip(revolver.gunShots[UnityEngine.Random.Range(0, revolver.gunShots.Length)], position, .55f, UnityEngine.Random.Range(.9f, 1.1f));
                    }
                    else
                    {
                        if (revolver.superGunSound != null) PlayClip(revolver.superGunSound.clip, position, revolver.superGunSound.volume, revolver.superGunSound.pitch);
                        if (variation == 2 && revolver.twirlShotSound != null) PlayPrefabOneShots(revolver.twirlShotSound, position);
                    }
                    break;
                }
                case 2:
                {
                    if (alternate)
                    {
                        var hammer = PlayerWeaponResources.Find<ShotgunHammer>(variation, true);
                        if (hammer == null) return;
                        if (fireKind == 10 && hammer.hitSound != null) PlayClip(hammer.hitSound.clip, position, hammer.hitSound.volume, hammer.hitSound.pitch);
                        else if ((fireKind == 3 || fireKind == 4) && hammer.nadeSpawnSound != null) PlayClip(hammer.nadeSpawnSound.clip, position, hammer.nadeSpawnSound.volume, 1f);
                        return;
                    }
                    var shotgun = PlayerWeaponResources.Find<Shotgun>(variation);
                    if (shotgun == null || shotgun.shootSound == null) return;
                    var pitch = UnityEngine.Random.Range(.95f, 1.05f);
                    if (fireKind == 3) pitch = UnityEngine.Random.Range(.75f, .85f);
                    else if (fireKind == 2 && variation == 1)
                        pitch = detail == 0 ? UnityEngine.Random.Range(1.15f, 1.25f) : detail == 1 ? UnityEngine.Random.Range(.95f, 1.05f) : UnityEngine.Random.Range(.75f, .85f);
                    PlayClip(shotgun.shootSound, position, .45f, pitch);
                    break;
                }
                case 3:
                {
                    if (fireKind != 7) return; // nail shots: the muzzle flash prefab carries the sound
                    var nailgun = PlayerWeaponResources.Find<Nailgun>(variation, alternate) ?? PlayerWeaponResources.Find<Nailgun>(variation);
                    if (nailgun != null && nailgun.magnetShotSound != null) PlayClip(nailgun.magnetShotSound.clip, position, nailgun.magnetShotSound.volume, nailgun.magnetShotSound.pitch);
                    break;
                }
                case 4:
                {
                    var rail = PlayerWeaponResources.Find<Railcannon>(variation);
                    if (rail != null) PlayPrefabOneShots(rail.fireSound, position);
                    break;
                }
                case 5:
                {
                    if (fireKind == 9) return;
                    var launcher = PlayerWeaponResources.Find<RocketLauncher>(variation);
                    var source = launcher != null ? launcher.GetComponent<AudioSource>() : null;
                    if (source != null) PlayClip(source.clip, position, source.volume, fireKind == 8 ? UnityEngine.Random.Range(.6f, .8f) : UnityEngine.Random.Range(.9f, 1.1f));
                    break;
                }
            }
        }

        private static void PlayPrefabOneShots(GameObject prefab, Vector3 position)
        {
            if (prefab == null) return;
            var sources = prefab.GetComponentsInChildren<AudioSource>(true);
            CollectShooterRelayedSources(prefab, relayedSources);
            var played = 0;
            for (var i = 0; i < sources.Length && played < 4; i++)
            {
                var template = sources[i];
                if (template == null || template.clip == null || template.loop || relayedSources.Contains(template)) continue;
                PlayClip(template.clip, position, template.volume, template.pitch, template.minDistance, template.maxDistance, template.rolloffMode);
                played++;
            }
            relayedSources.Clear();
        }

        private static void PlayClip(AudioClip clip, Vector3 position, float volume, float pitch,
            float minDistance = 1f, float maxDistance = 80f, AudioRolloffMode rolloff = AudioRolloffMode.Logarithmic)
        {
            if (clip == null) return;
            // Built inactive with playOnAwake and then activated: AudioSource.Play()
            // is patched for world-audio relay and would echo this remote sound
            // back to every other player as if this viewer had made it.
            var soundObject = new GameObject("Bloodlink remote weapon sound");
            soundObject.SetActive(false);
            soundObject.transform.position = position;
            var source = soundObject.AddComponent<AudioSource>();
            source.clip = clip;
            source.volume = Mathf.Clamp01(volume);
            source.pitch = Mathf.Clamp(pitch, 0.25f, 3f);
            source.spatialBlend = 1f;
            source.minDistance = Mathf.Max(0.1f, minDistance);
            source.maxDistance = Mathf.Max(source.minDistance + 0.1f, Mathf.Min(80f, maxDistance));
            source.rolloffMode = rolloff;
            source.dopplerLevel = 0f;
            source.playOnAwake = true;
            var mixer = MonoSingleton<AudioMixerController>.Instance;
            if (mixer != null) source.outputAudioMixerGroup = mixer.allGroup;
            soundObject.SetActive(true);
            Destroy(soundObject, Mathf.Max(0.25f, clip.length / Mathf.Max(0.25f, Mathf.Abs(source.pitch)) + 0.2f));
        }

        private void UpdateWeaponRecoil(float elapsed)
        {
            if (recoilingWeapon == null) return;
            recoilRemaining -= elapsed;
            if (recoilRemaining <= 0f)
            {
                RestoreWeaponRecoil();
                return;
            }
            var remaining = Mathf.Clamp01(recoilRemaining / 0.075f);
            recoilingWeapon.localPosition = weaponRestPosition + Vector3.back * (0.055f * remaining);
            recoilingWeapon.localRotation = weaponRestRotation * Quaternion.Euler(-5f * remaining, 0f, 0f);
        }

        private void RestoreWeaponRecoil()
        {
            if (recoilingWeapon != null)
            {
                recoilingWeapon.localPosition = weaponRestPosition;
                recoilingWeapon.localRotation = weaponRestRotation;
            }
            recoilingWeapon = null;
            recoilRemaining = 0f;
        }

        private void Apply(Vector3 position, Quaternion rotation)
        {
            // Network body transforms can carry camera pitch/roll on some game
            // states. Only yaw belongs on a standing V1 body model.
            var yaw = rotation.eulerAngles.y;
            if (hasRenderedPosition && (position - transform.position).sqrMagnitude < 20f * 20f)
                position = Vector3.Lerp(transform.position, position, PlayerPositionCorrectionPolicy.RemoteBlend(Time.unscaledDeltaTime));
            hasRenderedPosition = true;
            transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
        }

        private void Animate(PlayerSnapshot state)
        {
            if (animators.Count == 0) return;
            var planarVelocity = Vector3.ProjectOnPlane(state.Velocity, Vector3.up);
            if (planarVelocity.sqrMagnitude < 0.25f && sampledPlanarVelocity.sqrMagnitude > 0.25f)
                planarVelocity = sampledPlanarVelocity;
            var localVelocity = transform.InverseTransformDirection(planarVelocity) / 15f;
            var dodging = (state.MovementFlags & 1) != 0;
            var sliding = (state.MovementFlags & 2) != 0;
            var grounded = (state.MovementFlags & 8) != 0;
            var bigWeapon = state.WeaponSlot >= 3;
            // A stale lifecycle packet can leave the death flag set after health was
            // restored. Do not pin the V1 locomotion blend tree to idle in that case.
            var dead = (state.MovementFlags & 4) != 0 || state.Health == 0;
            if (lastDeadState != (dead ? 1 : 0))
            {
                lastDeadState = dead ? 1 : 0;
                deathPoseActive = dead;
                if (dead) deathStartedAt = Time.unscaledTime;
                else if (modelRoot != null)
                {
                    modelRoot.localPosition = standingModelPosition;
                    modelRoot.localRotation = modelBaseLocalRotation;
                }
                foreach (var animator in animators)
                {
                    SetBoolIfPresent(animator, "Dead", dead);
                    SetBoolIfPresent(animator, "IsDead", dead);
                    if (dead)
                    {
                        SetTriggerIfPresent(animator, "Death");
                        SetTriggerIfPresent(animator, "Die");
                    }
                }
                if (!dead) SetWeapon(state.WeaponSlot, state.WeaponVariation, state.WeaponAlternate);
            }
            foreach (var animator in animators)
            {
                SetBoolIfPresent(animator, "Dodging", dodging && !sliding);
                SetBoolIfPresent(animator, "Sliding", sliding);
                SetBoolIfPresent(animator, "InAir", !grounded);
                SetBoolIfPresent(animator, "BigWeapon", bigWeapon);
                SetFloatIfPresent(animator, "VelX", dead ? 0f : localVelocity.x);
                SetFloatIfPresent(animator, "VelY", dead ? 0f : localVelocity.z);
                // Locomotion on ULTRAKILL's remote V1 body is a blend tree driven by
                // VelX/VelY. The host's first-person viewmodel state hash is unrelated
                // to this controller and can pin the body to its idle state.
            }
            if (Time.unscaledTime >= nextAnimatorDiagnosticAt)
            {
                nextAnimatorDiagnosticAt = Time.unscaledTime + 5f;
                var plugin = Core.BloodlinkPlugin.Instance;
                if (plugin != null)
                {
                    foreach (var animator in animators)
                    {
                        if (animator == null || !animator.isInitialized || animator.runtimeAnimatorController == null || animator.layerCount == 0) continue;
                        var current = animator.GetCurrentAnimatorStateInfo(0);
                        plugin.LogRemoteAnimatorDiagnostics("Remote V1 animation state player " + PlayerId +
                            ": state=" + current.fullPathHash +
                            ", time=" + current.normalizedTime.ToString("F2") +
                            ", SnapshotVel=" + state.Velocity.ToString("F2") +
                            ", LocalVel=" + localVelocity.ToString("F2") +
                            ", Flags=" + state.MovementFlags +
                            ", Dead=" + dead +
                            ", VelX=" + animator.GetFloat("VelX").ToString("F2") +
                            ", VelY=" + animator.GetFloat("VelY").ToString("F2") +
                            ", InAir=" + animator.GetBool("InAir") +
                            ", Sliding=" + animator.GetBool("Sliding") +
                            ", Dodging=" + animator.GetBool("Dodging") + ".");
                    }
                }
            }
            if (dead)
            {
                UpdateDeathPose();
                return;
            }
            UpdateModelFacing(state, sliding);
            ApplyRemoteAim(state.ViewRotation, bigWeapon);
        }

        internal void MarkAuthoritativeBlood() { authoritativeBloodUntil = Time.unscaledTime + 0.25f; }

        private void UpdateDeathPose()
        {
            if (!deathPoseActive || modelRoot == null) return;
            // The shipped V1 locomotion controller has no guaranteed death state.
            // Animate a deterministic collapse as well as any native death trigger.
            var progress = Mathf.SmoothStep(0f, 1f, (Time.unscaledTime - deathStartedAt) / 0.55f);
            modelRoot.localPosition = standingModelPosition + Vector3.down * (0.75f * progress);
            modelRoot.localRotation = modelBaseLocalRotation * Quaternion.Euler(0f, 0f, 85f * progress);
        }

        private void UpdateModelFacing(PlayerSnapshot state, bool sliding)
        {
            if (modelRoot == null) return;
            var bodyYaw = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
            var target = bodyYaw * modelBaseLocalRotation;
            var planarVelocity = Vector3.ProjectOnPlane(state.Velocity, Vector3.up);
            if (sliding && planarVelocity.sqrMagnitude > 1f)
                target = Quaternion.LookRotation(planarVelocity.normalized, Vector3.up) * modelBaseLocalRotation;
            modelRoot.rotation = Quaternion.Slerp(modelRoot.rotation, target, 1f - Mathf.Exp(-12f * Time.unscaledDeltaTime));
        }

        private void UpdateAnimationLayers(float elapsed)
        {
            if (landingLayerWeight <= 0f) return;
            landingLayerWeight = Mathf.MoveTowards(landingLayerWeight, 0f, elapsed * 3f);
            foreach (var animator in animators)
                if (animator != null && animator.layerCount > 1) animator.SetLayerWeight(1, landingLayerWeight);
        }

        private void ApplyRemoteAim(Quaternion viewRotation, bool bigWeapon)
        {
            if (remoteHead != null) remoteHead.rotation = viewRotation;
            if (remoteChest != null)
            {
                var pitch = viewRotation.eulerAngles.x;
                if (pitch > 180f) pitch -= 360f;
                remoteChest.localRotation = Quaternion.Euler(pitch * 0.35f, 0f, 0f);
            }
            if (remoteRightArm == null) return;
            if (!bigWeapon) AimRemoteArm(remoteRightArm, viewRotation);
            if (remoteRightArm.childCount > 0) AimRemoteArm(remoteRightArm.GetChild(0), viewRotation);
        }

        private static void AimRemoteArm(Transform arm, Quaternion viewRotation)
        {
            if (arm == null) return;
            arm.rotation = viewRotation;
            arm.Rotate(Vector3.right, 90f, Space.Self);
            arm.Rotate(Vector3.up, 180f, Space.Self);
        }

        private void SetWeapon(byte slot, byte variation, bool? alternate = null)
        {
            var useAlternate = alternate ?? lastWeaponAlternate;
            if (hasWeaponState && lastWeaponSlot == slot && lastWeaponVariation == variation && lastWeaponAlternate == useAlternate) return;
            var changed = hasWeaponState;
            hasWeaponState = true;
            lastWeaponSlot = slot;
            lastWeaponVariation = variation;
            lastWeaponAlternate = useAlternate;
            var selected = slot > 0 ? slot - 1 : byte.MaxValue;
            for (var i = 0; i < baseWeapons.Length; i++)
                if (baseWeapons[i] != null) baseWeapons[i].SetActive(i == selected && !useAlternate);
            for (var i = 0; i < alternateWeapons.Length; i++)
                if (alternateWeapons[i] != null) alternateWeapons[i].SetActive(i == selected && useAlternate);
            if (changed)
                foreach (var animator in animators) SetTriggerIfPresent(animator, "ChangeWeapon");
        }

        private void ApplyAppearance(uint primary, uint secondary, uint light, byte glow)
        {
            if (primary == lastPrimaryColor && secondary == lastSecondaryColor && light == lastLightColor && glow == lastGlowIntensity) return;
            lastPrimaryColor = primary;
            lastSecondaryColor = secondary;
            lastLightColor = light;
            lastGlowIntensity = glow;
            var primaryTint = PlayerAppearanceColor.Unpack(primary);
            var secondaryTint = PlayerAppearanceColor.Unpack(secondary);
            var lightTint = PlayerAppearanceColor.Unpack(light);
            var emission = lightTint * (glow / 255f);
            var colorId = Shader.PropertyToID("_Color");
            var baseColorId = Shader.PropertyToID("_BaseColor");
            var emissionId = Shader.PropertyToID("_EmissionColor");
            for (var i = 0; i < visualRenderers.Length; i++)
            {
                var renderer = visualRenderers[i];
                if (renderer == null) continue;
                var materialName = renderer.sharedMaterial != null ? renderer.sharedMaterial.name : string.Empty;
                var hint = (renderer.gameObject.name + " " + materialName).ToLowerInvariant();
                var tint = IsLightDetail(hint) ? lightTint : IsSecondaryDetail(hint) ? secondaryTint : primaryTint;
                var block = appearanceBlocks[i];
                renderer.GetPropertyBlock(block);
                block.SetColor(colorId, tint);
                block.SetColor(baseColorId, tint);
                block.SetColor(emissionId, emission);
                renderer.SetPropertyBlock(block);
            }
        }

        private static bool IsLightDetail(string hint)
        {
            return hint.Contains("eye") || hint.Contains("light") || hint.Contains("glow") || hint.Contains("emiss") || hint.Contains("led");
        }

        private static bool IsSecondaryDetail(string hint)
        {
            return hint.Contains("secondary") || hint.Contains("accent") || hint.Contains("trim") || hint.Contains("panel") || hint.Contains("joint");
        }

        private void SetBoolIfPresent(Animator animator, string name, bool value)
        {
            if (HasParameter(animator, name, AnimatorControllerParameterType.Bool)) animator.SetBool(name, value);
        }

        private void SetFloatIfPresent(Animator animator, string name, float value)
        {
            if (HasParameter(animator, name, AnimatorControllerParameterType.Float)) animator.SetFloat(name, value);
        }

        private void SetTriggerIfPresent(Animator animator, string name)
        {
            if (HasParameter(animator, name, AnimatorControllerParameterType.Trigger)) animator.SetTrigger(name);
        }

        private void CacheAnimatorParameters(Animator animator)
        {
            if (animator == null) return;
            var hashes = new HashSet<int>();
            foreach (var parameter in animator.parameters)
                hashes.Add(ParameterKey(parameter.nameHash, parameter.type));
            animatorParameterHashes[animator] = hashes;
        }

        private static string GetAnimatorParameterSummary(Animator animator)
        {
            if (animator == null) return "<no animator>";
            var parameters = animator.parameters;
            var builder = new StringBuilder(parameters.Length * 16);
            for (var i = 0; i < parameters.Length; i++)
            {
                if (i != 0) builder.Append(", ");
                builder.Append(parameters[i].name).Append(':').Append(parameters[i].type);
            }
            return builder.ToString();
        }

        private bool HasParameter(Animator animator, string name, AnimatorControllerParameterType type)
        {
            if (animator == null) return false;
            HashSet<int> hashes;
            if (!animatorParameterHashes.TryGetValue(animator, out hashes) || hashes.Count == 0)
                CacheAnimatorParameters(animator);
            return animatorParameterHashes.TryGetValue(animator, out hashes) &&
                hashes.Contains(ParameterKey(Animator.StringToHash(name), type));
        }

        private static int ParameterKey(int nameHash, AnimatorControllerParameterType type)
        {
            unchecked { return (nameHash * 397) ^ (int)type; }
        }
    }
}
