using System;
using System.Linq;
using ULTRAKILL.Bloodlink.Players;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.UI;
using ULTRAKILL.Bloodlink.UI;

namespace ULTRAKILL.Bloodlink.Core
{
    public sealed partial class BloodlinkPlugin
    {
        private AsyncOperationHandle<GameObject> terminalPreviewAsset;
        private bool terminalPreviewLoadStarted;
        private float terminalNextPreviewAttempt, terminalNextRender;
        private string terminalPreviewError;
        private Button terminalPreviewRetry;
        private void UpdateTerminalPreview()
        {
            if (Time.unscaledTime < terminalNextRender || terminalPreview == null) return;
            terminalNextRender = Time.unscaledTime + 0.05f;
            if (!appearancePaletteEditing) UpdateAppearanceConfig();
            if (appearancePreview != null && !appearancePreview.IsAvailable) { appearancePreview.Dispose(); appearancePreview = null; }
            if (appearancePreview == null && Time.unscaledTime >= terminalNextPreviewAttempt && terminalPreviewError == null)
            {
                terminalNextPreviewAttempt = Time.unscaledTime + 1f;
                try
                {
                    var template = FindObjectOfType<PlayerAnimations>();
                    // Search all loaded assets once; while the Addressables load runs,
                    // repeating this full scan every second stalled the options menu.
                    if (template == null && !terminalPreviewLoadStarted)
                        template = Resources.FindObjectsOfTypeAll<PlayerAnimations>().FirstOrDefault(candidate => candidate != null && candidate.GetComponent<Animator>() != null);
                    if (template == null)
                    {
                        if (!terminalPreviewLoadStarted)
                        {
                            terminalPreviewLoadStarted = true;
                            terminalPreviewAsset = Addressables.LoadAssetAsync<GameObject>("Assets/Prefabs/Player/Player.prefab");
                        }
                        if (terminalPreviewAsset.IsValid() && terminalPreviewAsset.IsDone)
                        {
                            if (terminalPreviewAsset.Status != AsyncOperationStatus.Succeeded)
                                throw new InvalidOperationException("The game's V1 prefab could not be loaded.", terminalPreviewAsset.OperationException);
                            template = terminalPreviewAsset.Result.GetComponentInChildren<PlayerAnimations>(true);
                            if (template == null) throw new InvalidOperationException("The game's V1 prefab has no PlayerAnimations rig.");
                        }
                    }
                    if (template != null)
                    {
                        appearancePreview = V1AppearancePreview.Create(template);
                        if (appearancePreview == null) throw new InvalidOperationException("The V1 preview rig could not be created.");
                    }
                }
                catch (Exception error)
                {
                    terminalPreviewError = "MODEL NOT AVAILABLE. TRY LOADING IT AGAIN.";
                    Logger.LogWarning("Native terminal preview: " + error);
                }
            }
            if (appearancePreview != null)
            {
                appearancePreview.Render(
                    appearancePaletteEditing ? ParseAppearanceColor(primaryColorText, localPrimaryColor) : localPrimaryColor,
                    appearancePaletteEditing ? ParseAppearanceColor(secondaryColorText, localSecondaryColor) : localSecondaryColor,
                    appearancePaletteEditing ? ParseAppearanceColor(lightColorText, localLightColor) : localLightColor,
                    localGlowIntensity, previewWeaponSlot, previewWeaponVariation);
                if (terminalPreview.texture != appearancePreview.Texture) { terminalPreview.texture = appearancePreview.Texture; terminalPreview.color = Color.white; }
                NativeMenuKit.SetCaption(terminalPreviewStatus, "DRAG TO TURN  //  WHEEL TO ZOOM");
            }
            else NativeMenuKit.SetCaption(terminalPreviewStatus, terminalPreviewError ?? "LOADING V1...");
            if (terminalPreviewRetry != null) terminalPreviewRetry.gameObject.SetActive(terminalPreviewError != null);
        }
        private void RetryTerminalPreview()
        {
            if (appearancePreview != null) { appearancePreview.Dispose(); appearancePreview = null; }
            if (terminalPreviewAsset.IsValid()) Addressables.Release(terminalPreviewAsset);
            terminalPreviewAsset = default;
            terminalPreviewLoadStarted = false;
            terminalPreviewError = null;
            terminalNextPreviewAttempt = 0;
        }
    }
}
