using HarmonyLib;
using ULTRAKILL.Portal;
using UnityEngine;
using UnityEngine.Rendering;

namespace ULTRAKILL.Bloodlink.Core
{
    // The view through a portal (mirrors, the TV rooms of 8-1, Fraud's doors) is
    // rendered by PortalRenderV2 for the game's main camera only and then drawn as
    // a surface textured in screen space. The replay picture comes from its own
    // camera at the same pose, so the same draw works there: attach it.
    public sealed partial class BloodlinkPlugin
    {
        private CommandBuffer replayPortalDraw;
        private PortalManagerV2 replayPortalManager;
        private IPortalTraveller replayPortalTraveller;

        private void PresentReplayPortals()
        {
            if (replayCamera == null || replayNativeCamera == null) return;
            if (!MonoSingleton<PortalManagerV2>.TryGetInstance(out var portals) || portals == null || !portals.isActiveAndEnabled ||
                portals.portalCount == 0 || !portals.initialized || portals.render == null || portals.Scene == null) { DetachReplayPortals(); return; }
            // The offline player stands at the level start, asleep. Portals out of
            // its range are culled, so it follows the view; as a traveller it would
            // be teleported (and turn the camera) when that view crosses a portal.
            if (portals != replayPortalManager) { RestoreReplayPortalTraveller(); replayPortalManager = portals; }
            if (portals.playerTraveller != null) replayPortalTraveller = portals.playerTraveller;
            portals.playerTraveller = null;
            if (localPlayer != null) { localPlayer.transform.position = replayCamera.transform.position; SynchronizeReplayNativeCamera(); }
            // The only build of this frame: see ReplayPortalBuildPatch.
            portals.render.Setup(portals.Scene, replayNativeCamera, portals.portalCamera);
            var draw = portals.render.mainPortalDraw;
            if (ReferenceEquals(draw, replayPortalDraw)) return;
            DetachReplayPortals();
            if (draw == null) return;
            // The surface samples textures laid out like a render target; drawn
            // straight to the back buffer it would come out upside down on Direct3D.
            replayCamera.forceIntoRenderTexture = true;
            replayCamera.AddCommandBuffer(CameraEvent.BeforeForwardOpaque, draw);
            replayPortalDraw = draw;
        }

        // While a replay plays, the game's own build would use last frame's pose.
        internal bool BuildsReplayPortals => replayActive && replayCamera != null && replayNativeCamera != null;

        // The level left behind lives on for some frames with time running again,
        // and its physics step reads the player without asking whether there is one.
        private void RestoreReplayPortalTraveller()
        {
            if (replayPortalManager != null && replayPortalTraveller != null)
            {
                // No last position: the way back from the view is not a crossing.
                replayPortalManager.lastTravellerPositions.Remove(replayPortalTraveller.id);
                replayPortalManager.playerTraveller = replayPortalTraveller;
            }
            replayPortalManager = null; replayPortalTraveller = null;
        }

        private void DetachReplayPortals()
        {
            if (replayPortalDraw == null) return;
            if (replayCamera != null) { replayCamera.RemoveCommandBuffer(CameraEvent.BeforeForwardOpaque, replayPortalDraw); replayCamera.forceIntoRenderTexture = false; }
            replayPortalDraw = null;
        }
    }

    // PortalRenderV2.Setup rebuilds the meshes, sorts the portals and draws their
    // depth. PortalManagerV2 calls it at order 999 and the replay again once its
    // camera has moved: in 8-1 that was everything twice per frame. LateUpdate is
    // the only reader of 'initialized'; the rest of it still runs.
    [HarmonyPatch(typeof(PortalManagerV2), "LateUpdate")]
    internal static class ReplayPortalBuildPatch
    {
        private static void Prefix(PortalManagerV2 __instance, out bool __state)
        {
            __state = __instance.initialized && BloodlinkPlugin.Instance != null && BloodlinkPlugin.Instance.BuildsReplayPortals;
            if (__state) __instance.initialized = false;
        }
        private static void Finalizer(PortalManagerV2 __instance, bool __state) { if (__state) __instance.initialized = true; }
    }
}
