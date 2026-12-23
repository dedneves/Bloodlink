using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ULTRAKILL.Bloodlink.Core
{
    public sealed partial class BloodlinkPlugin
    {
        private Camera replayHudCamera;
        private Vector3 replayNativeHudRestPosition;
        private Quaternion replayNativeHudRestRotation = Quaternion.identity;
        private void CaptureNativeReplayHudRestPose()
        {
            var hud = HudController.Instance;
            if (hud == null || hud.gunCanvas == null || !MonoSingleton<PostProcessV2_Handler>.TryGetInstance(out var pipeline) || pipeline.hudCam == null) return;
            replayNativeHudRestPosition = pipeline.hudCam.transform.InverseTransformPoint(hud.gunCanvas.transform.position);
            replayNativeHudRestRotation = Quaternion.Inverse(pipeline.hudCam.transform.rotation) * hud.gunCanvas.transform.rotation;
            // The viewer's classic/none HUD type parks the GunCanvas at z = -100.
            if (replayNativeHudRestPosition.z < .1f) { replayNativeHudRestPosition = new Vector3(-1.06f, -.53f, 1f); replayNativeHudRestRotation = Quaternion.identity; }
        }
        private void CreateNativeReplayHudCamera()
        {
            if (!MonoSingleton<PostProcessV2_Handler>.TryGetInstance(out var pipeline) || pipeline == null || pipeline.hudCam == null)
                throw new InvalidOperationException("The native HUD camera is unavailable.");
            replayHudCamera = new GameObject("Replay native HUD output").AddComponent<Camera>();
            replayHudCamera.CopyFrom(pipeline.hudCam);
            replayHudCamera.targetTexture = null;
            replayHudCamera.forceIntoRenderTexture = false;
            replayHudCamera.clearFlags = CameraClearFlags.Depth;
            replayHudCamera.depth = replayCamera.depth + 1f;
            replayHudCamera.useOcclusionCulling = false;
            UpdateNativeReplayHudCamera(false);
        }
        private void UpdateNativeReplayHudCamera(bool visible)
        {
            if (replayHudCamera == null) return;
            replayHudCamera.enabled = visible;
            if (!visible || !MonoSingleton<PostProcessV2_Handler>.TryGetInstance(out var pipeline) || pipeline.hudCam == null) return;
            var source = pipeline.hudCam;
            replayHudCamera.transform.SetPositionAndRotation(source.transform.position, source.transform.rotation);
            replayHudCamera.transform.localScale = source.transform.lossyScale;
            replayHudCamera.fieldOfView = source.fieldOfView;
            replayHudCamera.ResetWorldToCameraMatrix();
        }
        private void RememberNativeReplayHud(GameObject root)
        {
            var restore = new List<Action>();
            foreach (var behaviour in root.GetComponentsInChildren<Behaviour>(true))
            { var enabled = behaviour.enabled; restore.Add(() => { if (behaviour != null) behaviour.enabled = enabled; }); }
            foreach (var target in root.GetComponentsInChildren<Transform>(true))
            {
                var active = target.gameObject.activeSelf; var p = target.localPosition; var r = target.localRotation; var s = target.localScale;
                restore.Add(() => { if (target != null) { target.localPosition = p; target.localRotation = r; target.localScale = s; target.gameObject.SetActive(active); } });
            }
            foreach (var canvas in root.GetComponentsInChildren<Canvas>(true))
            { var camera = canvas.worldCamera; restore.Add(() => { if (canvas != null) canvas.worldCamera = camera; }); }
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
            { var enabled = renderer.enabled; restore.Add(() => { if (renderer != null) renderer.enabled = enabled; }); }
            foreach (var image in root.GetComponentsInChildren<Image>(true))
            { var color = image.color; var sprite = image.sprite; var enabled = image.enabled; var fill = image.fillAmount; restore.Add(() => { if (image != null) { image.color = color; image.sprite = sprite; image.enabled = enabled; image.fillAmount = fill; } }); }
            foreach (var text in root.GetComponentsInChildren<TMP_Text>(true))
            { var value = text.text; var color = text.color; restore.Add(() => { if (text != null) { text.text = value; text.color = color; } }); }
            foreach (var group in root.GetComponentsInChildren<CanvasGroup>(true))
            { var alpha = group.alpha; var interactable = group.interactable; var raycasts = group.blocksRaycasts; restore.Add(() => { if (group != null) { group.alpha = alpha; group.interactable = interactable; group.blocksRaycasts = raycasts; } }); }
            foreach (var slider in root.GetComponentsInChildren<Slider>(true))
            { var value = slider.value; var interactable = slider.interactable; restore.Add(() => { if (slider != null) { slider.SetValueWithoutNotify(value); slider.interactable = interactable; } }); }
            foreach (var graphic in root.GetComponentsInChildren<Graphic>(true))
            { var raycasts = graphic.raycastTarget; restore.Add(() => { if (graphic != null) graphic.raycastTarget = raycasts; }); }
            replayWorldState.Remember(new object(), () => { for (int i = restore.Count - 1; i >= 0; i--) restore[i](); });
        }
        private void PrepareNativeReplayHud(GameObject root)
        {
            // Bind recorded values to the original native widgets. Their scripts
            // must not read the offline player's health/input over the replay data.
            // Panels the native HudOpenEffect left mid-animation (or reset to
            // its 0.05 start scale) would stay that size once the script is
            // disabled: settle them on the authored size first.
            foreach (var effect in root.GetComponentsInChildren<HudOpenEffect>(true)) SettleReplayHudOpenEffect(effect);
            foreach (var script in root.GetComponentsInChildren<MonoBehaviour>(true))
                if (script != null && script.GetType().Assembly == typeof(NewMovement).Assembly) SetReplayEnabled(script, false);
            // Renderer and CanvasGroup states are left as the native HUD set
            // them: forcing them on showed widgets the game keeps hidden.
        }

        private static void SettleReplayHudOpenEffect(HudOpenEffect effect)
        {
            if (effect == null || !effect.gotValues || !(effect.transform is RectTransform rect)) return;
            Vector2 target = effect.animating ? effect.targetDimensions : effect.originalDimensions;
            // A closing (reverse) animation ends hidden; only opening ones settle.
            if (effect.reverse || target.x <= .05f || target.y <= .05f) { effect.animating = false; return; }
            if (effect.dontUseScale) { if (effect.animating) rect.sizeDelta = effect.originalDimensions; }
            else if (effect.animating || rect.localScale.x < target.x * .5f || rect.localScale.y < target.y * .5f)
                rect.localScale = new Vector3(target.x, target.y, rect.localScale.z);
            effect.animating = false;
        }
        private void CaptureReplayNativeHudPose(ReplayView view)
        {
            var hud = HudController.Instance;
            if (view == null || hud == null || hud.gunCanvas == null || !MonoSingleton<PostProcessV2_Handler>.TryGetInstance(out var pipeline) || pipeline.hudCam == null) return;
            view.hasNativeHudPose = true;
            view.nativeHudFov = pipeline.hudCam.fieldOfView;
            view.nativeHudPosition = pipeline.hudCam.transform.InverseTransformPoint(hud.gunCanvas.transform.position);
            view.nativeHudRotation = Quaternion.Inverse(pipeline.hudCam.transform.rotation) * hud.gunCanvas.transform.rotation;
        }
        private void ApplyRecordedNativeHudPose(uint player)
        {
            var hud = HudController.Instance;
            if (hud != null && hud.gunCanvas != null && replayHudCamera != null &&
                TryReplayFastMotion(ReplayMotionName(player, 2), out var fastPosition, out var fastRotation, out var fastFov) && fastPosition.z >= .1f)
            {
                hud.gunCanvas.transform.SetPositionAndRotation(replayHudCamera.transform.TransformPoint(fastPosition), replayHudCamera.transform.rotation * fastRotation);
                replayHudCamera.fieldOfView = Mathf.Clamp(fastFov, 10f, 170f);
                return;
            }
            if (hud == null || hud.gunCanvas == null || replayHudCamera == null) return;
            var viewTracks = replayFrames?.ViewTracks;
            if (viewTracks != null && viewTracks.TryGetValue(player, out var track) && track.EvaluateHud(replayClock, out var trackPosition, out var trackRotation, out var trackFov) && trackPosition.z >= .1f)
            {
                if (trackFov >= 10f && trackFov <= 170f) replayHudCamera.fieldOfView = trackFov;
                hud.gunCanvas.transform.SetPositionAndRotation(replayHudCamera.transform.TransformPoint(trackPosition), replayHudCamera.transform.rotation * trackRotation);
                return;
            }
            var view = ReplayViewOf(replayA, player);
            // A recorder using a classic HUD parks the GunCanvas behind the HUD
            // camera (z = -100): present the standard HUD at its rest pose.
            if (view != null && view.hasNativeHudPose && view.nativeHudPosition.z < .1f) view = null;
            if (view == null || !view.hasNativeHudPose)
            {
                // Switching to a POV without a saved HUD pose must not inherit
                // the last selected player's pose.
                hud.gunCanvas.transform.SetPositionAndRotation(replayHudCamera.transform.TransformPoint(replayNativeHudRestPosition), replayHudCamera.transform.rotation * replayNativeHudRestRotation);
                return;
            }
            replayFollowingViews.TryGetValue(player, out var next);
            float blend = Mathf.InverseLerp(replayA.t, replayB.t, replayClock);
            bool interpolate = next != null && next.hasNativeHudPose;
            if (view.nativeHudFov >= 10f && view.nativeHudFov <= 170f) replayHudCamera.fieldOfView = interpolate && next.nativeHudFov >= 10f && next.nativeHudFov <= 170f ? Mathf.Lerp(view.nativeHudFov, next.nativeHudFov, blend) : view.nativeHudFov;
            var position = interpolate ? Vector3.Lerp(view.nativeHudPosition, next.nativeHudPosition, blend) : view.nativeHudPosition;
            var rotation = interpolate ? Quaternion.Slerp(view.nativeHudRotation, next.nativeHudRotation, blend) : view.nativeHudRotation;
            hud.gunCanvas.transform.SetPositionAndRotation(replayHudCamera.transform.TransformPoint(position), replayHudCamera.transform.rotation * rotation);
        }
        private void CaptureReplayNativeHudMotion()
        {
            var hud = HudController.Instance;
            if (hud == null || hud.gunCanvas == null || !MonoSingleton<PostProcessV2_Handler>.TryGetInstance(out var pipeline) || pipeline.hudCam == null) return;
            AddReplayMotion(ReplayMotionName(network.LocalPlayerId, 2), Time.unscaledTime - replayStarted,
                pipeline.hudCam.transform.InverseTransformPoint(hud.gunCanvas.transform.position),
                Quaternion.Inverse(pipeline.hudCam.transform.rotation) * hud.gunCanvas.transform.rotation,
                Vector3.one, pipeline.hudCam.fieldOfView);
        }
    }
}
