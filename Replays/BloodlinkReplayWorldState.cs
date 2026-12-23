using UnityEngine;
using ULTRAKILL.Bloodlink.Replays;

namespace ULTRAKILL.Bloodlink.Core
{
    public sealed partial class BloodlinkPlugin
    {
        private int replayWorldSceneHandle = -1;
        private readonly ReplayStateScope replayWorldState = new ReplayStateScope();

        private void SetReplayEnabled(Behaviour component, bool enabled)
        {
            if (component == null || component.enabled == enabled) return;
            bool previous = component.enabled;
            replayWorldState.Remember(component, () => { if (component != null) component.enabled = previous; });
            component.enabled = enabled;
        }

        private void HideReplayRenderer(Renderer renderer)
        {
            if (renderer == null || !renderer.enabled) return;
            replayWorldState.Remember(renderer, () => { if (renderer != null) renderer.enabled = true; });
            renderer.enabled = false;
        }

        private void SuspendReplayAudio(AudioSource source)
        {
            if (source == null || !source.enabled) return;
            bool playing = source.isPlaying;
            replayWorldState.Remember(source, () =>
            {
                if (source == null) return;
                source.enabled = true;
                if (playing) source.UnPause();
            });
            if (playing) source.Pause();
            source.enabled = false;
        }

        private void CaptureReplayEnvironment()
        {
            var fog = RenderSettings.fog;
            var color = RenderSettings.fogColor;
            var density = RenderSettings.fogDensity;
            var ambient = RenderSettings.ambientLight;
            var mode = RenderSettings.fogMode; float start = RenderSettings.fogStartDistance, end = RenderSettings.fogEndDistance; var sky = RenderSettings.skybox;
            replayWorldState.Remember(replayWorldState, () =>
            {
                RenderSettings.fog = fog;
                RenderSettings.fogColor = color;
                RenderSettings.fogDensity = density;
                RenderSettings.ambientLight = ambient;
                RenderSettings.fogMode = mode; RenderSettings.fogStartDistance = start; RenderSettings.fogEndDistance = end; if (sky != null) RenderSettings.skybox = sky;
            });
        }

        private void RestoreReplayWorld()
        {
            // Restore the existing native camera and game's MRT render buffers.
            // ReleaseReplayPlayback owns and destroys the separate output camera.
            replayWorldState.Restore(error => Logger.LogWarning("Replay restore: " + error.Message));
            RestoreNativeRenderTargets();
        }

    }
}
