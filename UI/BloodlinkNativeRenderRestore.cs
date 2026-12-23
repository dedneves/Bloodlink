using UnityEngine;
namespace ULTRAKILL.Bloodlink.Core
{
    public sealed partial class BloodlinkPlugin
    {
        private static bool RestoreNativeRenderTargets()
        {
            PostProcessV2_Handler handler;
            if (!MonoSingleton<PostProcessV2_Handler>.TryGetInstance(out handler) || handler == null ||
                handler.mainCam == null || handler.hudCam == null || handler.mainTex == null ||
                handler.depthBuffer == null || !handler.mainTex.IsCreated() || !handler.depthBuffer.IsCreated() ||
                handler.buffers == null || handler.buffers.Length != 3) return false;

            // targetTexture=null does NOT restore SetTargetBuffers. ULTRAKILL
            // renders color, outlines and normals into three separate buffers.
            handler.mainCam.SetTargetBuffers(handler.buffers, handler.depthBuffer.depthBuffer);
            handler.hudCam.SetTargetBuffers(handler.mainTex.colorBuffer, handler.depthBuffer.depthBuffer);
            return true;
        }
    }
}
