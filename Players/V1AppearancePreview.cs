using System;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Players
{
    internal sealed class V1AppearancePreview : IDisposable
    {
        private const int PreviewLayer = 29;
        private readonly RemotePlayerVisual visual;
        private readonly Transform modelRoot;
        private readonly Camera camera;
        private readonly RenderTexture texture;
        private readonly Light keyLight;
        private float yaw;
        private float distance = 4.1f;
        private uint tick;
        private float lastRender = -1f;
        public bool AutoRotate = true;
        public void Rotate(float amount) { yaw = Mathf.Repeat(yaw + amount, 360f); AutoRotate = false; }
        public void Zoom(float amount) { distance = Mathf.Clamp(distance + amount, 2.5f, 6f); }
        public void ResetView() { yaw = 0f; distance = 4.1f; AutoRotate = true; }
        public void PlayAction(PlayerAnimationAction action) { visual?.PlayPlayerAnimation(new PlayerAnimationEvent { Action = action, Speed = 1f }); }

        public Texture Texture { get { return texture; } }
        public bool IsAvailable { get { return visual != null && modelRoot != null && camera != null; } }

        private V1AppearancePreview(RemotePlayerVisual visual, Transform modelRoot, Camera camera, RenderTexture texture, Light keyLight)
        {
            this.visual = visual;
            this.modelRoot = modelRoot;
            this.camera = camera;
            this.texture = texture;
            this.keyLight = keyLight;
        }

        public static V1AppearancePreview Create(PlayerAnimations template)
        {
            if (template == null) return null;
            var visual = RemotePlayerVisual.Create(template, uint.MaxValue, "APPEARANCE PREVIEW");
            visual.name = "Bloodlink V1 Appearance Preview";
            // Far enough to stay out of every level, near enough that skinned vertices
            // keep sub-millimetre float precision (at 50 000 units they shimmered).
            visual.transform.position = new Vector3(5000f, 5000f, 5000f);
            var model = visual.transform.Find("Remote V1 Runtime Model");
            if (model == null)
            {
                UnityEngine.Object.Destroy(visual.gameObject);
                return null;
            }

            SetLayerRecursively(visual.transform, PreviewLayer);
            var cameraObject = new GameObject("Bloodlink Appearance Preview Camera");
            cameraObject.hideFlags = HideFlags.HideAndDontSave;
            SetLayerRecursively(cameraObject.transform, PreviewLayer);
            var camera = cameraObject.AddComponent<Camera>();
            camera.enabled = false;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.02f, 0.02f, 0.02f, 1f);
            camera.cullingMask = 1 << PreviewLayer;
            camera.fieldOfView = 34f;
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 40f;
            camera.allowHDR = false;
            camera.allowMSAA = true;
            var texture = new RenderTexture(438, 600, 16, RenderTextureFormat.ARGB32)
            {
                name = "Bloodlink V1 Appearance Preview",
                antiAliasing = 2,
                hideFlags = HideFlags.HideAndDontSave
            };
            texture.Create();
            camera.targetTexture = texture;

            var lightObject = new GameObject("Bloodlink Appearance Preview Light");
            lightObject.hideFlags = HideFlags.HideAndDontSave;
            SetLayerRecursively(lightObject.transform, PreviewLayer);
            var light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = new Color(1f, 0.78f, 0.72f);
            light.intensity = 1.15f;
            light.cullingMask = 1 << PreviewLayer;
            lightObject.transform.rotation = Quaternion.Euler(28f, -32f, 0f);

            return new V1AppearancePreview(visual, model, camera, texture, light);
        }

        public void Render(uint primary, uint secondary, uint lights, byte glow, byte weaponSlot, byte weaponVariation)
        {
            if (visual == null || modelRoot == null || camera == null) return;
            float elapsed = lastRender < 0f ? 0f : Mathf.Clamp(Time.unscaledTime - lastRender, 0f, .15f);
            lastRender = Time.unscaledTime;
            if (AutoRotate) yaw = Mathf.Repeat(yaw + elapsed * 18f, 360f);
            modelRoot.localRotation = Quaternion.Euler(0f, yaw, 0f);
            visual.Push(new PlayerSnapshot
            {
                PlayerId = uint.MaxValue,
                PlayerName = string.Empty,
                // A zero-initialized snapshot is a dead player to Animate().
                // The preview must stay alive to hold its weapon and idle pose.
                Health = 100,
                Position = visual.transform.position,
                Rotation = visual.transform.rotation,
                ViewRotation = Quaternion.identity,
                WeaponSlot = (byte)Mathf.Clamp(weaponSlot, 1, 5),
                WeaponVariation = weaponVariation,
                PrimaryColor = primary,
                SecondaryColor = secondary,
                LightColor = lights,
                GlowIntensity = glow,
                MovementFlags = 8,
                Tick = ++tick
            });
            // Weapons and effects are instantiated by the visual after Create().
            // Keep them on the preview layer, or the preview camera never sees them.
            SetLayerRecursively(visual.transform, PreviewLayer);
            var center = modelRoot.position + Vector3.up * 1f;
            camera.transform.position = center + new Vector3(0f, 0.16f, distance);
            camera.transform.rotation = Quaternion.LookRotation(center - camera.transform.position, Vector3.up);
            var active = RenderTexture.active;
            try { camera.Render(); }
            finally { RenderTexture.active = active; }
        }

        public void Dispose()
        {
            if (camera != null) UnityEngine.Object.Destroy(camera.gameObject);
            if (keyLight != null) UnityEngine.Object.Destroy(keyLight.gameObject);
            if (texture != null)
            {
                texture.Release();
                UnityEngine.Object.Destroy(texture);
            }
            if (visual != null) UnityEngine.Object.Destroy(visual.gameObject);
        }

        private static void SetLayerRecursively(Transform root, int layer)
        {
            root.gameObject.layer = layer;
            for (var i = 0; i < root.childCount; i++) SetLayerRecursively(root.GetChild(i), layer);
        }
    }
}
