using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.InputSystem;
using ULTRAKILL.Bloodlink.Enemies;
using ULTRAKILL.Bloodlink.Levels;
using ULTRAKILL.Bloodlink.Networking;
using ULTRAKILL.Bloodlink.Players;
using ULTRAKILL.Bloodlink.Replays;

namespace ULTRAKILL.Bloodlink.Core
{
    public sealed partial class BloodlinkPlugin
    {
        private PlayerAnimations replayPlayerTemplate;
        private readonly Dictionary<uint, Renderer[]> replayActorRenderers = new Dictionary<uint, Renderer[]>();
        private readonly Dictionary<uint, PlayerSnapshot> replayFollowingPlayers = new Dictionary<uint, PlayerSnapshot>();
        private readonly Dictionary<uint, ReplayView> replayFollowingViews = new Dictionary<uint, ReplayView>();
        private Camera replayNativeCamera;
        private int replayMainCameraPreCull, replayMainCameraPostRender;
        private readonly HashSet<uint> replayPresentPlayers = new HashSet<uint>();
        private bool replaySegmentEnding;

        private static Vector3 ReplayHermite(Vector3 p1, Vector3 m1, Vector3 p2, Vector3 m2, float u) => new Vector3(
            ULTRAKILL.Bloodlink.Replays.ReplayInterpolation.Hermite(p1.x, m1.x, p2.x, m2.x, u),
            ULTRAKILL.Bloodlink.Replays.ReplayInterpolation.Hermite(p1.y, m1.y, p2.y, m2.y, u),
            ULTRAKILL.Bloodlink.Replays.ReplayInterpolation.Hermite(p1.z, m1.z, p2.z, m2.z, u));

        private static ReplayView ReplayViewOf(ReplayFrame frame, uint player)
        {
            var views = frame?.views; if (views == null) return null;
            foreach (var view in views) if (view != null && view.player == player) return view;
            return null;
        }

        private static PlayerSnapshot ReplayPlayerOf(ReplayFrame frame, uint player)
        {
            var players = frame?.players; if (players == null) return null;
            foreach (var value in players) if (value != null && value.PlayerId == player) return value;
            return null;
        }

        private void ReplayMainCameraPreCull(Camera camera)
        {
            if (!replayActive || camera == null || camera != replayCamera) return;
            // ULTRAKILL's native camera controller can leave a cached view matrix
            // on the camera when its LateUpdate is suspended for replay. Reset it
            // at the last safe point before culling so rendering follows the
            // replay-owned Transform rather than a stale player view.
            camera.ResetWorldToCameraMatrix();
            replayMainCameraPreCull++;
        }

        private void ReplayMainCameraPostRender(Camera camera)
        {
            if (replayActive && camera != null && camera == replayCamera) replayMainCameraPostRender++;
        }

        private void AttachReplayRenderProbe()
        {
            replayMainCameraPreCull = replayMainCameraPostRender = 0;
            Camera.onPreCull -= ReplayMainCameraPreCull;
            Camera.onPostRender -= ReplayMainCameraPostRender;
            Camera.onPreCull += ReplayMainCameraPreCull;
            Camera.onPostRender += ReplayMainCameraPostRender;
        }

        private void DetachReplayRenderProbe()
        {
            Camera.onPreCull -= ReplayMainCameraPreCull;
            Camera.onPostRender -= ReplayMainCameraPostRender;
        }

        private void BeginReplayWorld()
        {
            if (network.IsRunning || network.IsConnected) throw new InvalidOperationException("Replay playback requires an offline world.");
            var scene = SceneManager.GetActiveScene();
            if (scene.handle != replayObservedScene || !scene.isLoaded) throw new InvalidOperationException("Replay scene ownership was lost.");
            var player = ReplaySceneComponents<NewMovement>().FirstOrDefault(p => p != null && p.cc != null && p.cc.cam != null);
            if (player == null) throw new InvalidOperationException("The loaded scene has no initialized player camera.");
            replayPlayerTemplate = player.GetComponentInChildren<PlayerAnimations>(true) ?? ReplaySceneComponents<PlayerAnimations>().FirstOrDefault();
            if (replayPlayerTemplate == null) throw new InvalidOperationException("The loaded scene has no player model template.");
            int startIndex = replayPendingStart >= replayTimes[replayTimes.Count - 1] ? replayTimes.Count - 1 : replayReader.FindInterval(replayPendingStart);
            if (!replayFrames.TryGetSample(startIndex, out var startSample)) throw new InvalidOperationException("Replay startup samples are not ready.");
            // Nobody was in the room at that very sample: open at the nearest one with a player.
            for (int distance = 1; startSample.Frame.players.Length == 0 && distance < replayTimes.Count; distance++)
            {
                if (replayFrames.TryGetSample(startIndex + distance, out var later) && later.Frame.players.Length != 0) { startSample = later; replayPendingStart = replayTimes[startIndex + distance]; }
                else if (replayFrames.TryGetSample(startIndex - distance, out var earlier) && earlier.Frame.players.Length != 0) { startSample = earlier; replayPendingStart = replayTimes[startIndex - distance]; }
            }
            replayA = replayB = startSample.Frame;
            if (replayA.players.Length == 0) throw new InvalidDataException("Replay has no recorded players to display.");
            localPlayer = player;
            replayWorldSceneHandle = scene.handle;
            PostProcessV2_Handler renderPipeline;
            if (!MonoSingleton<PostProcessV2_Handler>.TryGetInstance(out renderPipeline) || renderPipeline == null || renderPipeline.mainCam == null)
                throw new InvalidOperationException("ULTRAKILL's main render camera is unavailable for replay playback.");
            var playerCamera = player.cc.cam;
            replayNativeCamera = renderPipeline.mainCam;
            replayPreviousScale = Time.timeScale > 0f ? Time.timeScale : 1f;
            CaptureReplayEnvironment();
            PrepareReplayVisualResources(replayPlaybackDirectory);
            replayAudioClips.Clear();
            foreach (var clip in Resources.FindObjectsOfTypeAll<AudioClip>())
                if (clip != null && !replayAudioClips.ContainsKey(clip.name)) replayAudioClips.Add(clip.name, clip);

            // Keep the native ULTRAKILL camera available to portal/post-process
            // services, but present playback through an independent camera that
            // writes directly to the display instead of the game's MRT composite.
            var cameraTransform = replayNativeCamera.transform;
            var parent = cameraTransform.parent;
            var position = cameraTransform.localPosition;
            var rotation = cameraTransform.localRotation;
            var fov = replayNativeCamera.fieldOfView;
            var cameraEnabled = replayNativeCamera.enabled;
            replayWorldState.Remember(replayNativeCamera, () =>
            {
                if (cameraTransform == null) return;
                cameraTransform.SetParent(parent, false);
                cameraTransform.localPosition = position; cameraTransform.localRotation = rotation;
                if (replayNativeCamera != null) { replayNativeCamera.fieldOfView = fov; replayNativeCamera.enabled = cameraEnabled; }
            });

            FreezeReplayScene();
            // The sleeping player follows the view (portals are culled around it).
            var body = localPlayer != null ? localPlayer.transform : null;
            if (body != null)
            {
                var stood = body.localPosition;
                replayWorldState.Remember(body, () => { if (body != null) body.localPosition = stood; });
            }
            RestoreNativeRenderTargets();
            replayCamera = CreateReplayViewport(replayNativeCamera);
            replayTargets.Clear();
            // The recorder saw the rooms each checkpoint runs under their shared
            // names; offline nothing has given these copies that name yet.
            foreach (var checkpoint in ReplaySceneComponents<CheckPoint>())
                if (checkpoint != null) SceneObjectIdentity.RegisterCheckpointRooms(checkpoint);
            foreach (var target in ReplaySceneComponents<Transform>()) replayTargets[ReplayPath(target)] = target;
            ClearReplayObjectPlayback();
            PrepareReplayStains();
            BuildReplayPovHud();
            // Health/weapon cards of the other recorded players (was never built).
            // Optional presentation: a failure must not prevent playback.
            try { BuildReplayFriendHud(); }
            catch (Exception error) { Logger.LogWarning("Replay friend HUD disabled: " + error.Message); ClearReplayFriendHud(); }
            SceneHelper.DismissBlockers();

            replayClock = Mathf.Clamp(replayPendingStart, replayTimes[0], replayInfo.duration);
            replayIndex = -1; replayAppliedIndex = -1; replaySeeking = true; replayLastEventClock = -1;
            replayPaused = replayResumePaused; replayMouse = true; replayHideControls = false;
            var owner = replayA.players.FirstOrDefault(p => p.PlayerId == replayInfo.recordedBy) ?? replayA.players[0];
            bool freeView = false;
            if (replayKeepView)
            {
                replayMouse = replayKeptMouse; replayHideControls = replayKeptHidden; freeView = replayKeptPov < 0;
                if (!freeView) owner = replayA.players.FirstOrDefault(p => unchecked((int)p.PlayerId) == replayKeptPov && p.PlayerName == replayKeptName) ??
                    replayA.players.FirstOrDefault(p => !string.IsNullOrEmpty(replayKeptName) && p.PlayerName == replayKeptName) ?? owner;
            }
            replayPov = unchecked((int)owner.PlayerId);
            replayCameraVelocity = Vector3.zero; replaySegmentEnding = false;
            replayActive = true; replayLoading = false; Time.timeScale = 0f; AttachReplayRenderProbe();
            RenderReplayFrame();
            SynchronizeReplayNativeCamera();
            replayFreeAngles = replayCamera.transform.eulerAngles;
            if (freeView) { SetReplayCameraMode(-1); replayMouse = replayKeptMouse; }
            Logger.LogInfo("Replay: playback started; scene='" + replayLoadScene + "', handle=" + scene.handle +
                ", frames=" + replayTimes.Count + ", players=" + replayA.players.Length + ", POV=" + replayPov +
                ", format=" + replayInfo.format + ", bound world paths=" + replayBindings.Count + ", outputCamera='" + replayCamera.name +
                "', nativeCamera='" + replayNativeCamera.name + "', playerCameraMatch=" + (playerCamera == replayNativeCamera) +
                ", outputDepth=" + replayCamera.depth + ", outputClear=" + replayCamera.clearFlags +
                ", outputTargetTexture=" + (replayCamera.targetTexture != null) + ", outputMask=" + replayCamera.cullingMask + ".");
            if (replayInfo.format < 9) Logger.LogWarning("Replay: legacy file has no complete room-visibility track. Only previously recorded state can be reconstructed.");
        }

        private void FreezeReplayScene()
        {
            // Collect once before creating replay actors and HUD copies. Inactive
            // originals are included so applying a saved activation cannot wake AI.
            int renderServices = 0;
            foreach (var script in ReplaySceneComponents<MonoBehaviour>())
            {
                if (script == null) continue;
                if (IsReplayRenderingService(script)) { renderServices++; continue; }
                bool gameplay = script is NewMovement || script is CameraController || script is GunControl ||
                    script is PlayerAnimations || script is Door || script is ActivateArena || script.GetComponentInParent<EnemyIdentifier>() != null;
                var parentCanvas = script.GetComponentInParent<Canvas>(true);
                bool nativeWorld = script.GetType().Assembly == typeof(NewMovement).Assembly &&
                    script.GetComponentInParent<Camera>(true) == null && (parentCanvas == null || parentCanvas.renderMode == RenderMode.WorldSpace);
                if (gameplay || nativeWorld) SetReplayEnabled(script, false);
            }
            foreach (var animator in ReplaySceneComponents<Animator>()) SetReplayEnabled(animator, false);
            foreach (var canvas in ReplaySceneComponents<Canvas>()) if (canvas.renderMode != RenderMode.WorldSpace) SetReplayEnabled(canvas, false);
            foreach (var raycaster in ReplaySceneComponents<GraphicRaycaster>()) SetReplayEnabled(raycaster, false);
            foreach (var audio in ReplaySceneComponents<AudioSource>()) SuspendReplayAudio(audio);
            PrepareReplaySceneParticles();
            foreach (var renderer in localPlayer.GetComponentsInChildren<Renderer>(true)) HideReplayRenderer(renderer);
            Logger.LogInfo("Replay: kept " + renderServices + " native rendering components active; playback data is prefetched off the main thread.");
        }

        private Camera CreateReplayViewport(Camera source)
        {
            if (source == null) throw new InvalidOperationException("Cannot create replay output without ULTRAKILL's native camera.");
            var viewportObject = new GameObject("Bloodlink Replay Viewport");
            viewportObject.transform.SetPositionAndRotation(source.transform.position, source.transform.rotation);
            var viewport = viewportObject.AddComponent<Camera>();
            viewport.CopyFrom(source);
            viewport.name = "Bloodlink Replay Viewport Camera";
            viewport.transform.SetPositionAndRotation(source.transform.position, source.transform.rotation);
            viewport.targetTexture = null;
            viewport.forceIntoRenderTexture = false;
            viewport.useOcclusionCulling = false;
            viewport.clearFlags = source.clearFlags == CameraClearFlags.Skybox ? CameraClearFlags.Skybox : CameraClearFlags.SolidColor;
            viewport.depth = 10000f;
            var sourceSkybox = source.GetComponent<Skybox>();
            if (sourceSkybox != null)
            {
                var viewportSkybox = viewportObject.AddComponent<Skybox>();
                viewportSkybox.material = sourceSkybox.material;
                viewportSkybox.enabled = sourceSkybox.enabled;
            }
            viewport.enabled = true;
            viewport.ResetWorldToCameraMatrix();
            return viewport;
        }

        private void SynchronizeReplayNativeCamera()
        {
            if (replayCamera == null || replayNativeCamera == null) return;
            replayNativeCamera.transform.SetPositionAndRotation(replayCamera.transform.position, replayCamera.transform.rotation);
            replayNativeCamera.fieldOfView = replayCamera.fieldOfView;
        }

        private static bool IsReplayRenderingService(MonoBehaviour script)
        {
            // PortalManagerV2.LateUpdate rebuilds the view/projection command
            // buffers. Stopping it freezes the displayed view even if the camera
            // transform and replay clock continue moving.
            // A disabled Portal leaves the portal scene: mirrors, TV rooms and
            // Fraud's doors were plain walls in every replay.
            return script is PostProcessV2_Handler || script is ULTRAKILL.Portal.Portal || script is ULTRAKILL.Portal.PortalManagerV2 ||
                script is ULTRAKILL.Portal.PortalRenderV2 || script is ULTRAKILL.Portal.PortalAwareRenderer ||
                script is ULTRAKILL.Portal.PortalAwareRendererClone || script is ULTRAKILL.Portal.PortalAwareRendererTarget ||
                script is BloodsplatterManager || script is StainVoxelManager ||
                script is LimboSkybox || script is SpaceSkybox;
        }

        private void TickReplay()
        {
            if (replayExitRequested) { replayExitRequested = false; ExitReplay(); return; }
            if (!replayActive || replayCamera == null) throw new InvalidOperationException("Replay lost its playback camera.");
            if (SceneManager.GetActiveScene().handle != replayWorldSceneHandle)
                throw new InvalidOperationException("The replay scene was replaced during playback.");
            Time.timeScale = 0f;
            ReadReplayControls();
            if (ProcessReplaySessionSeek()) return;
            // Recording timestamps are wall-clock seconds, including hitstop.
            // Only the viewer's speed changes that timeline.
            if (!replayPaused && !replayBuffering)
                replayClock = ULTRAKILL.Bloodlink.Replays.ReplayTiming.Advance(replayClock, Time.unscaledDeltaTime, replaySpeed, replayInfo.duration);
            if (replayClock >= replayInfo.duration)
            {
                bool goesOn = !replayPaused && replaySegmentIndex + 1 < replaySegments.Count;
                // The last sample is shown once before the next level loads.
                if (goesOn && replaySegmentEnding) { ChangeReplaySegment(replaySegmentIndex + 1, 0f); return; }
                replaySegmentEnding = goesOn;
                if (!goesOn) replayPaused = true;
            }
            else replaySegmentEnding = false;
            replayClock = Mathf.Clamp(replayClock, replayTimes[0], replayInfo.duration);
            RenderReplayFrame();
            if (replayPov < 0 && !replayMouse) MoveReplayFreeCamera();
            SynchronizeReplayNativeCamera();
            PresentReplayPortals();
        }

        private void RenderReplayFrame()
        {
            int last = replayTimes.Count - 1;
            int index = replayClock >= replayTimes[last] ? last : replayReader.FindInterval(replayClock);
            bool sampleChanged = index != replayIndex;
            BeginReplayFrame();
            if (sampleChanged)
            {
                if (!replayFrames.TryGetSample(index, out var first)) throw new InvalidDataException("Prepared replay lost a required sample.");
                ReplaySample second = first;
                if (index < last && !replayFrames.TryGetSample(index + 1, out second)) throw new InvalidDataException("Prepared replay lost a required sample.");
                replayBuffering = false;
                replayA = first.Frame; replayB = second.Frame;
                EnsureLegacyReplayEnemies();
                // Forward playback applies only the transitions of the samples
                // crossed since the last frame; seeks rebuild the world once.
                if (replayAppliedIndex >= 0 && index > replayAppliedIndex && index - replayAppliedIndex <= 64)
                {
                    for (int sample = replayAppliedIndex + 1; sample <= index; sample++)
                    {
                        if (!replayFrames.TryGetSample(sample, out var step)) throw new InvalidDataException("Prepared replay lost a required sample.");
                        ApplyReplaySampleTransitions(step);
                    }
                }
                else if (index != replayAppliedIndex) ApplyReplayFullState(index);
                replayAppliedIndex = index; replayIndex = index;
                BindReplayMotion(index < last ? second : null);
                replayFollowingPlayers.Clear(); replayFollowingViews.Clear();
                foreach (var player in replayB.players) replayFollowingPlayers[player.PlayerId] = player;
                foreach (var view in replayB.views ?? Array.Empty<ReplayView>()) replayFollowingViews[view.player] = view;
                ApplyReplayLines(replayA);
                ApplyReplayAmbientSample();
            }
            // Seeking inside one sample dropped its loops as well.
            else if (replayDiscontinuity) ApplyReplayAmbientSample();
            float blend = ReferenceEquals(replayA, replayB) ? 0f : Mathf.InverseLerp(replayA.t, replayB.t, replayClock);
            InterpolateReplayMotion(blend);
            ApplyReplayFastMotion();
            UpdateReplayLineInterpolation(blend);
            UpdateReplayStains();
            ApplyReplayVisualEffects(replayA, replayB, blend);
            UpdateReplayAmbientParticles();
            PresentReplayPlayers(blend);
            PositionReplayPovCamera(blend);
            // The HUD camera copies the native HUD camera (a child of the
            // native main camera). Sync the native camera to this frame's POV
            // first: copying it afterwards drew the HUD, the native info cards
            // and the POV weapon one frame behind the view (visible swim/jitter).
            SynchronizeReplayNativeCamera();
            UpdateReplayPovHud(sampleChanged);
            UpdateReplayHeldItem(); UpdateReplaySky(); UpdateReplaySand();
            UpdateReplayPovScreen(replayPov >= 0 ? ReplayPlayerOf(replayA, (uint)replayPov) : null);
            try { UpdateReplayFriendHud(); }
            catch (Exception error) { Logger.LogWarning("Replay friend HUD disabled: " + error.Message); ClearReplayFriendHud(); }
            ReplayTransientEvents();
            ApplyReplayLoopPause();
        }

        private void PresentReplayPlayers(float blend)
        {
            replayPresentPlayers.Clear();
            foreach (var original in replayA.players)
            {
                var state = original.Clone(); replayPresentPlayers.Add(state.PlayerId);
                if (!replayActors.TryGetValue(state.PlayerId, out var actor) || actor == null)
                {
                    actor = RemotePlayerVisual.Create(replayPlayerTemplate, localPlayer.transform, state.PlayerId, state.PlayerName);
                    if (actor == null) throw new InvalidOperationException("Could not create the recorded player model.");
                    replayActors[state.PlayerId] = actor;
                    replayActorRenderers[state.PlayerId] = actor.GetComponentsInChildren<Renderer>(true);
                }
                if (!actor.gameObject.activeSelf) actor.gameObject.SetActive(true);
                if (replayFollowingPlayers.TryGetValue(state.PlayerId, out var next) &&
                    !ReplayInterpolation.IsTeleport((next.Position - state.Position).sqrMagnitude, replayB.t - replayA.t) && (next.MovementFlags & 4) == (state.MovementFlags & 4))
                {
                    // Cubic Hermite with the recorded velocities: no velocity
                    // discontinuity at sample boundaries (linear interpolation
                    // visibly "ticks" at 20 Hz while strafing or falling).
                    // Velocities are per scaled second; the timeline is unscaled.
                    float span = Mathf.Max(0f, replayB.t - replayA.t) * Mathf.Clamp((replayA.timescale + replayB.timescale) * .5f, 0f, 4f);
                    var displacement = next.Position - state.Position;
                    // Only trust the tangents when they agree with the actual
                    // displacement (teleports, landings, stale remote velocity).
                    bool hermite = span > 0f && replayB.t - replayA.t <= .25f && state.Velocity.sqrMagnitude < 40000f && next.Velocity.sqrMagnitude < 40000f &&
                        (displacement - (state.Velocity + next.Velocity) * (.5f * span)).magnitude <= .25f + .5f * displacement.magnitude;
                    state.Position = hermite ? ReplayHermite(state.Position, state.Velocity * span, next.Position, next.Velocity * span, blend) : Vector3.Lerp(state.Position, next.Position, blend);
                    state.Rotation = Quaternion.Slerp(state.Rotation, next.Rotation, blend);
                    state.ViewRotation = Quaternion.Slerp(state.ViewRotation, next.ViewRotation, blend);
                    state.Velocity = Vector3.Lerp(state.Velocity, next.Velocity, blend);
                }
                if (TryReplayFastMotion(ReplayMotionName(state.PlayerId, 0), out var fastPosition, out var fastRotation, out _))
                { state.Position = fastPosition; state.Rotation = fastRotation; }
                state.Tick = unchecked((uint)(Time.frameCount + 1));
                actor.ApplyReplaySnapshot(state, replayDiscontinuity, replayPaused ? 0f : replaySpeed,
                    replayLastEventClock < 0 ? 0f : Mathf.Max(0f, replayClock - replayLastEventClock));
                foreach (var renderer in replayActorRenderers[state.PlayerId])
                    if (renderer != null) renderer.enabled = replayPov != unchecked((int)state.PlayerId);
                actor.SetNameplateHidden(replayPov == unchecked((int)state.PlayerId));
            }
            foreach (var pair in replayActors)
                if (!replayPresentPlayers.Contains(pair.Key) && pair.Value != null && pair.Value.gameObject.activeSelf) pair.Value.gameObject.SetActive(false);
            if (replayPov >= 0 && !replayPresentPlayers.Contains((uint)replayPov))
            { replayPov = -1; replayCameraVelocity = Vector3.zero; replayFreeAngles = replayCamera.transform.eulerAngles; }
        }

        private void PositionReplayPovCamera(float blend)
        {
            if (replayPov < 0) return;
            uint id = (uint)replayPov;
            if (TryReplayFastMotion(ReplayMotionName(id, 1), out var fastPosition, out var fastRotation, out var fastFov))
            {
                replayCamera.transform.SetPositionAndRotation(fastPosition, fastRotation);
                replayCamera.fieldOfView = Mathf.Clamp(fastFov, 10f, 170f);
                return;
            }
            // Remote cameras arrive over the network at their own cadence; the
            // arrival-timed track interpolates them without the 20 Hz staircase.
            var viewTracks = replayFrames?.ViewTracks;
            if (viewTracks != null && viewTracks.TryGetValue(id, out var viewTrack) && viewTrack.Evaluate(replayClock, out var trackPosition, out var trackRotation, out var trackFov))
            {
                replayCamera.transform.SetPositionAndRotation(trackPosition, trackRotation);
                replayCamera.fieldOfView = Mathf.Clamp(trackFov, 10f, 170f);
                return;
            }
            var view = ReplayViewOf(replayA, id);
            if (view != null)
            {
                replayFollowingViews.TryGetValue(id, out var next);
                bool continuous = next != null && !ReplayInterpolation.IsTeleport((view.position - next.position).sqrMagnitude, replayB.t - replayA.t);
                replayCamera.transform.SetPositionAndRotation(continuous ? Vector3.Lerp(view.position, next.position, blend) : view.position,
                    continuous ? Quaternion.Slerp(view.rotation, next.rotation, blend) : view.rotation);
                replayCamera.fieldOfView = Mathf.Clamp(continuous ? Mathf.Lerp(view.fov, next.fov, blend) : view.fov, 10f, 170f);
                return;
            }
            // Legacy files may have body snapshots but no per-player camera track.
            var player = ReplayPlayerOf(replayA, id);
            if (player == null) return;
            replayFollowingPlayers.TryGetValue(id, out var following);
            bool interpolate = following != null && !ReplayInterpolation.IsTeleport((following.Position - player.Position).sqrMagnitude, replayB.t - replayA.t);
            replayCamera.transform.SetPositionAndRotation((interpolate ? Vector3.Lerp(player.Position, following.Position, blend) : player.Position) + Vector3.up * 1.1f,
                interpolate ? Quaternion.Slerp(player.ViewRotation, following.ViewRotation, blend) : player.ViewRotation);
        }

        private void MoveReplayFreeCamera()
        {
            float dt = Mathf.Min(Time.unscaledDeltaTime, .1f);
            Vector2 mouse = Mouse.current != null ? Mouse.current.delta.ReadValue() * .12f : new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y")) * 2f;
            if (Time.frameCount <= replayIgnoreMouseUntil) mouse = Vector2.zero;
            // Past straight up/down the controls would invert.
            replayFreeAngles.x = Mathf.Clamp(Mathf.DeltaAngle(0f, replayFreeAngles.x) - mouse.y, -89.5f, 89.5f); replayFreeAngles.y += mouse.x;
            replayFreeAngles.z += ((ReplayHeld(Key.Z, KeyCode.Z) ? 1 : 0) - (ReplayHeld(Key.X, KeyCode.X) ? 1 : 0)) * dt * 75f;
            replayCamera.transform.rotation = Quaternion.Slerp(replayCamera.transform.rotation, Quaternion.Euler(replayFreeAngles), 1f - Mathf.Exp(-12f * dt));
            float wheel = Mouse.current != null ? Mouse.current.scroll.ReadValue().y / 120f : Input.mouseScrollDelta.y;
            replayCamera.fieldOfView = Mathf.Clamp(replayCamera.fieldOfView - wheel * 2f, 15f, 120f);
            var direction = new Vector3((ReplayHeld(Key.D, KeyCode.D) ? 1 : 0) - (ReplayHeld(Key.A, KeyCode.A) ? 1 : 0),
                (ReplayHeld(Key.E, KeyCode.E) ? 1 : 0) - (ReplayHeld(Key.Q, KeyCode.Q) ? 1 : 0),
                (ReplayHeld(Key.W, KeyCode.W) ? 1 : 0) - (ReplayHeld(Key.S, KeyCode.S) ? 1 : 0));
            float speed = ReplayHeld(Key.LeftShift, KeyCode.LeftShift) ? 24f : ReplayHeld(Key.LeftCtrl, KeyCode.LeftControl) ? 2f : 8f;
            replayCameraVelocity = Vector3.Lerp(replayCameraVelocity, replayCamera.transform.TransformDirection(Vector3.ClampMagnitude(direction, 1f)) * speed, 1f - Mathf.Exp(-8f * dt));
            replayCamera.transform.position += replayCameraVelocity * dt;
            replayCamera.ResetWorldToCameraMatrix();
            SynchronizeReplayNativeCamera();
            if (Time.unscaledTime >= replayNextCameraDiagnostics)
            {
                replayNextCameraDiagnostics = Time.unscaledTime + 2f;
                PostProcessV2_Handler postProcess;
                bool postProcessActive = MonoSingleton<PostProcessV2_Handler>.TryGetInstance(out postProcess) &&
                    postProcess != null && postProcess.isActiveAndEnabled;
                bool colorBufferReady = postProcessActive && postProcess.mainTex != null && postProcess.mainTex.IsCreated();
                bool portalRendererActive = MonoSingleton<ULTRAKILL.Portal.PortalManagerV2>.TryGetInstance(out var portalManager) &&
                    portalManager != null && portalManager.isActiveAndEnabled;
                Logger.LogInfo("Replay free-camera tick: pos=" + replayCamera.transform.position.ToString("F1") +
                    ", input=" + direction.ToString("F0") + ", mouse=" + mouse.ToString("F1") +
                    ", locked=" + (Cursor.lockState == CursorLockMode.Locked) + ", cameraActive=" + replayCamera.isActiveAndEnabled +
                    ", cameraRenders=" + replayMainCameraPreCull + "/" + replayMainCameraPostRender +
                    ", postProcess=" + postProcessActive + ", colorBuffer=" + colorBufferReady +
                    ", portalRenderer=" + portalRendererActive + ".");
            }
        }

        private void EnsureLegacyReplayEnemies()
        {
            if (replayInfo.format >= 5) return;
            foreach (var enemy in replayA.enemies ?? Array.Empty<ReplayEnemy>())
            {
                if (replayTargets.TryGetValue(enemy.path, out var existing) && existing != null) continue;
                var replica = EnemyReplicaFactory.Create((EnemyType)enemy.type, ULTRAKILL.Bloodlink.Networking.EnemyArchetypeKey.ForName(enemy.name), enemy.p, enemy.r); if (replica == null) continue;
                if (!string.IsNullOrEmpty(enemy.name)) replica.name = enemy.name;
                foreach (var behaviour in replica.GetComponentsInChildren<MonoBehaviour>(true)) behaviour.enabled = false;
                foreach (var animator in replica.GetComponentsInChildren<Animator>(true)) animator.enabled = false;
                string root = ReplayPath(replica.transform);
                foreach (var target in replica.GetComponentsInChildren<Transform>(true))
                { string path = ReplayPath(target); replayTargets[enemy.path + path.Substring(root.Length)] = target; }
                replayTargetsGeneration++;
            }
        }
    }
}

