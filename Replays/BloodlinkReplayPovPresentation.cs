using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Steamworks;
using TMPro;
using ULTRAKILL.Bloodlink.Networking;
using ULTRAKILL.Bloodlink.Replays;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace ULTRAKILL.Bloodlink.Core
{
    public sealed partial class BloodlinkPlugin
    {
        private Canvas replayPovIdentityCanvas;
        private RawImage replayPovIdentityAvatar;
        private TMP_Text replayPovIdentityName, replayPovIdentityWeapon, replayPovIdentityNotice, replayPovIdentityHealth;
        private Image replayPovIdentityHealthFill;
        private GameObject replayPovViewmodel;
        private PlayerAnimations replayPovViewmodelTemplate;
        private int replayPovViewmodelSlot = -1;
        private string replayPovViewmodelName;
        private bool replayPovViewmodelUnavailable;
        private readonly List<WeaponIdentifier> replayWeaponSources = new List<WeaponIdentifier>();
        private byte replayPovViewmodelVariation;
        private bool replayPovViewmodelAlternate, replayPovViewmodelRecorded;
        private Vector3 replayPovViewmodelRestPosition;
        private Quaternion replayPovViewmodelRestRotation;
        private float replayPovViewmodelRecoil;
        private readonly List<Animator> replayPovViewmodelAnimators = new List<Animator>();
        private float replayPovSwayPhase;
        private ulong replayPovAvatarSteamId;
        private readonly Dictionary<ulong, Texture2D> replayAvatarCache = new Dictionary<ulong, Texture2D>();
        private readonly Dictionary<RawImage,ulong> replayAvatarTargets = new Dictionary<RawImage,ulong>();
        private readonly HashSet<ulong> replayAvatarRequests = new HashSet<ulong>();
        private readonly ConcurrentQueue<Action> replayAvatarCompletions = new ConcurrentQueue<Action>();
        private int replayAvatarGeneration;

        private void BuildReplayPovIdentity()
        {
            ClearReplayPovIdentity();
            var root = new GameObject("Replay POV identity", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            root.transform.SetParent(transform, false);
            replayPovIdentityCanvas = root.GetComponent<Canvas>();
            replayPovIdentityCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            replayPovIdentityCanvas.sortingOrder = 205;
            var scaler = root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = .5f;
            var panel=new GameObject("POV identity panel",typeof(RectTransform));panel.transform.SetParent(root.transform,false);
            var rect = (RectTransform)panel.transform;
            rect.anchorMin = rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(1f, 1f);
            rect.anchoredPosition = new Vector2(-24f, -24f);
            rect.sizeDelta = new Vector2(410f, 76f);
            var background = new GameObject("Background", typeof(RectTransform), typeof(Image));
            background.transform.SetParent(panel.transform, false);
            var backgroundRect = (RectTransform)background.transform;
            backgroundRect.anchorMin = Vector2.zero; backgroundRect.anchorMax = Vector2.one;
            backgroundRect.offsetMin = Vector2.zero; backgroundRect.offsetMax = Vector2.zero;
            var backgroundImage = background.GetComponent<Image>();
            backgroundImage.color = new Color(0f, 0f, 0f, .62f);
            backgroundImage.raycastTarget = false;
            var avatarObject = new GameObject("Avatar", typeof(RectTransform), typeof(RawImage));
            avatarObject.transform.SetParent(panel.transform, false);
            var avatarRect = (RectTransform)avatarObject.transform;
            avatarRect.anchorMin = avatarRect.anchorMax = new Vector2(0f, 1f);
            avatarRect.pivot = new Vector2(0f, 1f);
            avatarRect.anchoredPosition = new Vector2(8f, -8f);
            avatarRect.sizeDelta = new Vector2(60f, 60f);
            replayPovIdentityAvatar = avatarObject.GetComponent<RawImage>();
            replayPovIdentityAvatar.uvRect = new Rect(0f, 1f, 1f, -1f);
            replayPovIdentityAvatar.raycastTarget = false;
            replayPovIdentityAvatar.color = new Color(.35f, .35f, .35f, 1f);
            var font = terminalFont;
            if (font == null)
            {
                var health = FindObjectOfType<HealthBar>();
                if (health != null && health.hpText != null) font = health.hpText.font;
            }
            // The stock HUD already shows the POV's health; this card only
            // names whose eyes the camera is using (no duplicate health bar).
            var label = CreateReplayLabel(panel.transform, "P O V", 76f, -8f, 120f, 14f, 11f, font);
            label.color = new Color(.85f, .1f, .12f, 1f); label.characterSpacing = 4f;
            replayPovIdentityName = CreateReplayLabel(panel.transform, "POV", 76f, -22f, 320f, 26f, 20f, font);
            replayPovIdentityWeapon = CreateReplayLabel(panel.transform, "", 76f, -50f, 226f, 20f, 13f, font);
            replayPovIdentityWeapon.color = new Color(.78f, .78f, .78f, 1f);
            replayPovIdentityNotice = CreateReplayLabel(panel.transform, "", 300f, -50f, 102f, 20f, 13f, font);
            replayPovIdentityNotice.alignment = TextAlignmentOptions.TopRight;
            replayPovIdentityHealth = null; replayPovIdentityHealthFill = null;
            if (terminalTemplate != null)
            {
                var source = terminalTemplate.GetComponent<Image>();
                var border = new GameObject("Native sliced border", typeof(RectTransform), typeof(Image));
                border.transform.SetParent(panel.transform, false);
                var borderRect = (RectTransform)border.transform;
                borderRect.anchorMin = Vector2.zero; borderRect.anchorMax = Vector2.one; borderRect.offsetMin = borderRect.offsetMax = Vector2.zero;
                var borderImage = border.GetComponent<Image>();
                if (source != null) { borderImage.sprite = source.sprite; borderImage.type = Image.Type.Sliced; borderImage.pixelsPerUnitMultiplier = source.pixelsPerUnitMultiplier; }
                borderImage.fillCenter = false; borderImage.raycastTarget = false;
            }
            replayPovIdentityCanvas.gameObject.SetActive(false);
        }

        private static TMP_Text CreateReplayLabel(Transform parent, string value, float x, float y, float width, float height, float size, TMP_FontAsset font)
        {
            var go = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(x, y);
            rect.sizeDelta = new Vector2(width, height);
            var text = go.GetComponent<TextMeshProUGUI>();
            if (font != null) text.font = font;
            text.text = value;
            text.fontSize = size;
            text.color = Color.white;
            text.enableWordWrapping = false;
            text.overflowMode = TextOverflowModes.Ellipsis;
            text.raycastTarget = false;
            return text;
        }

        private void ClearReplayPovIdentity()
        {
            if (replayPovIdentityCanvas != null) Destroy(replayPovIdentityCanvas.gameObject);
            replayPovIdentityCanvas = null;
            replayPovIdentityAvatar = null;
            replayPovIdentityName = replayPovIdentityWeapon = replayPovIdentityNotice = replayPovIdentityHealth = null;
            replayPovIdentityHealthFill = null;
            replayPovAvatarSteamId = 0;
        }

        private void PrepareReplayPovViewmodel()
        {
            replayPovViewmodelTemplate = FindObjectOfType<PlayerAnimations>();
            replayWeaponSources.Clear();
            replayWeaponSources.AddRange(Resources.FindObjectsOfTypeAll<WeaponIdentifier>().Where(w => w != null && !w.transform.IsChildOf(transform)));
        }

        private void UpdateReplayPovPresentation(PlayerSnapshot player, ReplayHudStats hud, bool refresh = true)
        {
            while (replayAvatarCompletions.TryDequeue(out var completion))
            {
                try { completion(); } catch (Exception error) { Logger.LogWarning("Replay avatar: " + error.Message); }
            }
            if (replayPovIdentityCanvas != null)
            {
                bool identityVisible = player != null && !replayHideControls;
                if (replayPovIdentityCanvas.gameObject.activeSelf != identityVisible) replayPovIdentityCanvas.gameObject.SetActive(identityVisible);
                if (refresh && player != null && replayPovIdentityName != null)
                {
                    replayPovIdentityName.text = player.PlayerName ?? ("PLAYER " + player.PlayerId);
                    if (replayPovIdentityWeapon != null) replayPovIdentityWeapon.text = WeaponDisplayName(player);
                    if (replayPovIdentityHealth != null) replayPovIdentityHealth.text = "HP " + Mathf.Clamp(player.Health, 0, 999).ToString("000");
                    if (replayPovIdentityHealthFill != null) replayPovIdentityHealthFill.fillAmount = Mathf.Clamp01(player.Health / 100f);
                    if (replayPovIdentityNotice != null)
                    {
                        replayPovIdentityNotice.text = hud == null ? ReplayUiWord("NO HUD DATA", "SEM DADOS DE HUD") :
                            (player.Health == 0 || (player.MovementFlags & 4) != 0) ? ReplayUiWord("DEAD", "MORTO") : "";
                        replayPovIdentityNotice.color = player.Health == 0 || (player.MovementFlags & 4) != 0
                            ? new Color(.95f, .35f, .35f) : new Color(.75f, .75f, .75f);
                    }
                    if (replayPovAvatarSteamId != 0 && !TryGetReplaySteamId(player.PlayerId, out replayPovAvatarSteamId))
                        replayPovAvatarSteamId = 0;
                    if (replayPovAvatarSteamId == 0) TryGetReplaySteamId(player.PlayerId, out replayPovAvatarSteamId);
                    if (replayPovIdentityAvatar != null)
                    {
                        if (replayPovAvatarSteamId == 0)
                        {
                            replayPovIdentityAvatar.texture = null;
                            replayPovIdentityAvatar.color = new Color(.35f, .35f, .35f, 1f);
                        }
                        else LoadReplayAvatar(replayPovAvatarSteamId, replayPovIdentityAvatar);
                    }
                }
            }
            UpdateReplayPovViewmodel(player);
        }

        private string WeaponDisplayName(PlayerSnapshot player)
        {
            if (player == null || player.WeaponSlot == 0) return "UNARMED";
            var name = string.IsNullOrEmpty(player.WeaponName) ? "WEAPON " + player.WeaponSlot : player.WeaponName;
            return name + (player.WeaponAlternate ? "  //  ALT" : "") + "  //  VAR " + (player.WeaponVariation + 1);
        }

        private void UpdateReplayPovViewmodel(PlayerSnapshot player)
        {
            bool want = player != null && replayPov >= 0 && player.Health > 0 &&
                (player.MovementFlags & 4) == 0;
            bool recorded = want && ReplayRigRecorded(replayPov);
            UpdateReplayPovArms(recorded);
            string weaponName = player?.WeaponName; bool alternate = player != null && player.WeaponAlternate;
            if (recorded)
            {
                string gun = ReplayStateNow("gun");
                if (string.IsNullOrEmpty(gun)) want = false;
                else { alternate = gun.EndsWith("+", StringComparison.Ordinal); weaponName = gun.Substring(4, gun.Length - 4 - (alternate ? 1 : 0)); }
            }
            if (!want)
            {
                if (replayPovViewmodel != null) replayPovViewmodel.SetActive(false);
                return;
            }
            if (replayPovViewmodelTemplate == null) PrepareReplayPovViewmodel();
            if (replayPovViewmodelTemplate == null) return;
            if ((!replayPovViewmodelUnavailable && replayPovViewmodel == null) || replayPovViewmodelSlot != player.WeaponSlot ||
                replayPovViewmodelVariation != player.WeaponVariation || replayPovViewmodelAlternate != alternate || replayPovViewmodelName != weaponName || replayPovViewmodelRecorded != recorded)
            {
                SelectReplayPovViewmodel(player.WeaponSlot, player.WeaponVariation, alternate, weaponName, recorded);
            }
            if (replayPovViewmodel == null) return;
            if (!replayPovViewmodel.activeSelf) replayPovViewmodel.SetActive(true);
            if (replayPovGunRig != null) { ApplyReplayPovRig(replayPovGunRig); return; }
            // The weapon's own draw and fire animations, on the recording's clock.
            float rate = replayPaused ? 0f : replaySpeed;
            foreach (var animator in replayPovViewmodelAnimators) if (animator != null && animator.speed != rate) animator.speed = rate;
            if (replayPovViewmodelRecoil > 0f && (replayPovViewmodelRecoil -= Time.unscaledDeltaTime * rate) <= 0f)
            {
                replayPovViewmodel.transform.localPosition = replayPovViewmodelRestPosition;
                replayPovViewmodel.transform.localRotation = replayPovViewmodelRestRotation;
                replayPovViewmodelRecoil = 0f;
            }
            // Procedural sway driven by the recorded velocity: the weapon moves
            // with the POV owner instead of being welded to the camera, without
            // running any gameplay animation script.
            Vector3 target = replayPovViewmodelRestPosition;
            if (!replayPaused)
            {
                float planar = new Vector3(player.Velocity.x, 0f, player.Velocity.z).magnitude;
                if (planar > .4f)
                {
                    replayPovSwayPhase += Time.unscaledDeltaTime * replaySpeed * Mathf.Clamp(planar / 8f, .4f, 1.4f) * Mathf.PI * 2f;
                    target += new Vector3(Mathf.Cos(replayPovSwayPhase) * .006f, Mathf.Sin(replayPovSwayPhase * 2f) * .004f, 0f);
                }
            }
            replayPovViewmodel.transform.localPosition = Vector3.Lerp(replayPovViewmodel.transform.localPosition, target,
                1f - Mathf.Exp(-10f * Time.unscaledDeltaTime));
        }

        // Weapons already built stay for the next swap: players change them
        // several times a second.
        private void SelectReplayPovViewmodel(byte slot, byte variation, bool alternate, string recordedName, bool recorded)
        {
            if (replayPovViewmodel != null) replayPovViewmodel.SetActive(false);
            string key = slot + "|" + variation + "|" + (alternate ? "+" : "") + (recorded ? "@" : "") + recordedName;
            if (replayPovWeapons.TryGetValue(key, out var known) && (known == null || known.Object != null))
            {
                replayPovViewmodel = known?.Object; replayPovViewmodelUnavailable = known == null; replayPovGunRig = known?.Rig; replayPovViewmodelRecoil = 0f;
                replayPovViewmodelSlot = slot; replayPovViewmodelVariation = variation; replayPovViewmodelAlternate = alternate; replayPovViewmodelName = recordedName; replayPovViewmodelRecorded = recorded;
                replayPovViewmodelAnimators.Clear();
                if (known == null) return;
                replayPovViewmodelAnimators.AddRange(known.Animators); replayPovViewmodelRestPosition = known.RestPosition; replayPovViewmodelRestRotation = known.RestRotation;
                replayPovViewmodel.transform.localPosition = known.RestPosition; replayPovViewmodel.transform.localRotation = known.RestRotation;
                // A weapon recorded at one single place has to be put there again.
                if (known.Rig != null) known.Rig.Base.Placed = false;
                return;
            }
            BuildReplayPovViewmodel(slot, variation, alternate, recordedName);
            replayPovViewmodelRecorded = recorded;
            if (replayPovViewmodel == null) { replayPovWeapons[key] = null; return; }
            if (recorded)
            {
                replayPovGunRig = BindReplayPovRig(replayPovViewmodel, ReplayGunKey(recordedName, alternate));
                if (replayPovGunRig != null) { foreach (var animator in replayPovViewmodel.GetComponentsInChildren<Animator>(true)) animator.enabled = false; replayPovViewmodelAnimators.Clear(); }
            }
            var weapon = new ReplayPovWeapon { Object = replayPovViewmodel, RestPosition = replayPovViewmodelRestPosition, RestRotation = replayPovViewmodelRestRotation, Rig = replayPovGunRig };
            weapon.Animators.AddRange(replayPovViewmodelAnimators);
            replayPovWeapons[key] = weapon;
        }

        private void BuildReplayPovViewmodel(byte slot, byte variation, bool alternate, string recordedName)
        {
            replayPovViewmodel = null; replayPovGunRig = null;
            replayPovViewmodelSlot = slot;
            replayPovViewmodelVariation = variation;
            replayPovViewmodelAlternate = alternate;
            replayPovViewmodelName = recordedName;
            replayPovViewmodelUnavailable = true;
            replayPovViewmodelAnimators.Clear(); replayPovViewmodelRecoil = 0f;
            if (replayPovViewmodelTemplate == null || replayCamera == null || slot == 0) return;
            var source = SelectReplayViewmodelSource(replayPovViewmodelTemplate, slot, variation, alternate, recordedName);
            if (source == null) return;
            try
            {
                replayPovViewmodel = CreateReplayViewmodel(source, "Replay POV viewmodel", copy =>
                {
                if(MonoSingleton<ColorBlindSettings>.TryGetInstance(out var colors)&&colors.variationColors!=null&&variation<colors.variationColors.Length)
                {
                    var tint=colors.variationColors[variation];var block=new MaterialPropertyBlock();
                    foreach(var icon in copy.GetComponentsInChildren<WeaponIcon>(true))
                    {
                        foreach(var renderer in icon.variationColoredRenderers??Array.Empty<Renderer>())
                        {
                            if(renderer==null||renderer.sharedMaterial==null)continue;
                            renderer.GetPropertyBlock(block);block.SetColor(renderer.sharedMaterial.HasProperty("_EmissiveColor")?"_EmissiveColor":"_Color",tint);renderer.SetPropertyBlock(block);
                        }
                        foreach(var image in icon.variationColoredImages??Array.Empty<Image>())if(image!=null)image.color=new Color(tint.r,tint.g,tint.b,image.color.a);
                    }
                }
                });
                foreach (var animator in replayPovViewmodel.GetComponentsInChildren<Animator>(true))
                {
                    animator.fireEvents = false; animator.applyRootMotion = false; animator.updateMode = AnimatorUpdateMode.UnscaledTime;
                    animator.cullingMode = AnimatorCullingMode.AlwaysAnimate; animator.speed = replayPaused ? 0f : replaySpeed;
                    if (animator.enabled && animator.runtimeAnimatorController != null) replayPovViewmodelAnimators.Add(animator); else animator.enabled = false;
                }
                // Pose the clone exactly where the live weapon sits relative to
                // the player camera, so every POV sees the same first-person
                // framing as the original rig.
                Vector3 localPosition = replayCamera.transform.InverseTransformPoint(source.transform.position);
                Quaternion localRotation = Quaternion.Inverse(replayCamera.transform.rotation) * source.transform.rotation;
                if (float.IsNaN(localPosition.x) || float.IsNaN(localPosition.y) || float.IsNaN(localPosition.z) || localPosition.sqrMagnitude > 9f)
                {
                    localPosition = new Vector3(.24f, -.18f, .55f);
                    localRotation = source.transform.localRotation;
                }
                Vector3 scale = source.transform.lossyScale;
                if (float.IsNaN(scale.x) || float.IsNaN(scale.y) || float.IsNaN(scale.z) || scale.x <= 0f || scale.y <= 0f || scale.z <= 0f)
                    scale = Vector3.one;
                replayPovViewmodel.transform.localPosition = localPosition;
                replayPovViewmodel.transform.localRotation = localRotation;
                replayPovViewmodel.transform.localScale = scale;
                replayPovViewmodelRestPosition = replayPovViewmodel.transform.localPosition;
                replayPovViewmodelRestRotation = replayPovViewmodel.transform.localRotation;
                replayPovSwayPhase = 0f;
                replayPovViewmodel.SetActive(true);
                replayPovViewmodelUnavailable = false;
            }
            catch (Exception error)
            {
                Logger.LogWarning("Replay POV viewmodel: " + error.Message);
                if (replayPovViewmodel != null) Destroy(replayPovViewmodel);
                replayPovViewmodel = null;
            }
        }

        private GameObject SelectReplayViewmodelSource(PlayerAnimations template, byte slot, byte variation, bool alternate, string recordedName)
        {
            var gun=FindObjectOfType<GunControl>();
            if(gun!=null && slot>0 && slot<=gun.slots.Count)
                foreach(var candidate in gun.slots[slot-1])
                    if(candidate!=null && CleanReplayWeaponName(candidate.name)==CleanReplayWeaponName(recordedName))
                    {var id=candidate.GetComponent<WeaponIdentifier>();if(id==null || id.alternateVersion==alternate)return candidate;}
            if (!string.IsNullOrEmpty(recordedName))
                foreach (var candidate in replayWeaponSources)
                    if (candidate != null && candidate.alternateVersion == alternate &&
                        CleanReplayWeaponName(candidate.name) == CleanReplayWeaponName(recordedName))
                        return candidate.gameObject;
            var weapons = alternate && template.altweapons != null && template.altweapons.Length > 0
                ? template.altweapons : template.weapons;
            if (weapons == null || weapons.Length == 0) return null;
            int slotIndex=slot-1;
            if(slotIndex<0||slotIndex>=weapons.Length)return null;
            var fallback=weapons[slotIndex];
            if(fallback==null)return null;
            // A different weapon is not a valid visual substitute.
            return string.IsNullOrEmpty(recordedName)||CleanReplayWeaponName(fallback.name)==CleanReplayWeaponName(recordedName)?fallback:null;
        }

        private static string CleanReplayWeaponName(string name)=>(name??"").Replace("(Clone)","").Trim();

        private void PlayReplayPovViewmodelFire(WeaponFireEvent fire)
        {
            if (replayPovViewmodel == null || fire == null) return;
            if (replayPovGunRig == null && !PlayReplayViewmodelMotion(ReplayViewmodelMotion.Names(fire.WeaponSlot, fire.WeaponVariation, fire.WeaponAlternate, fire.FireKind, fire.Detail)))
            {
                replayPovViewmodelRecoil = .08f;
                replayPovViewmodel.transform.localPosition = replayPovViewmodelRestPosition + Vector3.back * .055f;
                replayPovViewmodel.transform.localRotation = replayPovViewmodelRestRotation * Quaternion.Euler(-5f, 0f, 0f);
            }
            // Files since protocol 105 carry the native muzzle flash and its light,
            // except the one of the Firestarter, which is a part of the gun itself.
            if (replayInfo.protocol >= 105 && !(fire.WeaponSlot == 5 && fire.FireKind == ReplayViewmodelMotion.RocketNapalm)) return;
            var flashObject = new GameObject("Replay POV muzzle");
            flashObject.transform.SetParent(replayCamera.transform, false);
            flashObject.transform.localPosition = replayPovViewmodel.transform.localPosition + Vector3.forward * .6f;
            var flash = flashObject.AddComponent<Light>();
            flash.color = fire.WeaponSlot == 4 ? new Color(.2f, .8f, 1f) : new Color(1f, .35f, .1f);
            flash.intensity = fire.WeaponSlot == 4 ? 4f : 2f;
            flash.range = 2.5f;
            replayEffects.Add(new ReplayEffect { Object = flashObject, Until = Time.unscaledTime + .05f });
        }

        private bool PlayReplayViewmodelMotion(string[] names)
        {
            foreach (var animator in replayPovViewmodelAnimators)
            {
                if (animator == null || !animator.isActiveAndEnabled) continue;
                foreach (var name in names)
                {
                    foreach (var parameter in animator.parameters)
                        if (parameter.type == AnimatorControllerParameterType.Trigger && parameter.name == name) { animator.SetTrigger(name); return true; }
                    int state = Animator.StringToHash(name);
                    if (animator.HasState(0, state)) { animator.Play(state, 0, 0f); return true; }
                }
            }
            return false;
        }

        private void ResetReplayPovViewmodelPose()
        {
            if (replayPovViewmodel == null || replayPovGunRig != null) return;
            foreach (var animator in replayPovViewmodelAnimators)
                // Past the draw animation, resting: a seek lands in the middle of play.
                if (animator != null && animator.isActiveAndEnabled) { animator.speed = 1f; animator.Rebind(); animator.Update(2f); }
            replayPovViewmodel.transform.localPosition = replayPovViewmodelRestPosition;
            replayPovViewmodel.transform.localRotation = replayPovViewmodelRestRotation;
            replayPovViewmodelRecoil = 0f;
        }

        private void ClearReplayPovViewmodel()
        {
            ClearReplayPovRigs();
            if (replayPovViewmodel != null) Destroy(replayPovViewmodel);
            replayPovViewmodel = null; replayPovViewmodelRecorded = false;
            replayPovViewmodelTemplate = null; replayPovViewmodelAnimators.Clear();
            replayPovViewmodelSlot = -1;
            replayPovViewmodelName = null;
            replayPovViewmodelUnavailable = false;
            replayWeaponSources.Clear();
        }

        private void LoadReplayAvatar(ulong steamId, RawImage target)
        {
            if (steamId == 0 || target == null) return;
            if(!replayAvatarTargets.TryGetValue(target,out var currentTarget)||currentTarget!=steamId){target.texture=null;target.color=Color.gray;}
            replayAvatarTargets[target]=steamId;
            if (replayAvatarCache.TryGetValue(steamId, out var cached))
            {
                if (cached != null) { target.texture = cached; target.color = Color.white; }
                return;
            }
            if (!SteamClient.IsValid || !replayAvatarRequests.Add(steamId)) return;
            var generation = replayAvatarGeneration;
            var requestedTarget = target;
            SteamFriends.GetMediumAvatarAsync(steamId).ContinueWith(task =>
            {
                if (task.IsFaulted || task.IsCanceled || !task.Result.HasValue)
                { replayAvatarCompletions.Enqueue(() => replayAvatarRequests.Remove(steamId)); return; }
                var image = task.Result;
                replayAvatarCompletions.Enqueue(() =>
                {
                    if (generation != replayAvatarGeneration) return;
                    replayAvatarRequests.Remove(steamId);
                    if (replayAvatarCache.TryGetValue(steamId, out var existing) && existing != null)
                    { if (requestedTarget != null && replayAvatarTargets.TryGetValue(requestedTarget,out var wanted) && wanted==steamId) { requestedTarget.texture = existing; requestedTarget.color = Color.white; } return; }
                    var texture = new Texture2D((int)image.Value.Width, (int)image.Value.Height, TextureFormat.RGBA32, false);
                    texture.LoadRawTextureData(image.Value.Data);
                    texture.Apply();
                    replayAvatarCache[steamId] = texture;
                    if (requestedTarget != null && replayAvatarTargets.TryGetValue(requestedTarget,out var wantedTexture) && wantedTexture==steamId) { requestedTarget.texture = texture; requestedTarget.color = Color.white; }
                });
            });
        }

        private void ClearReplayAvatars()
        {
            replayAvatarGeneration++;
            replayAvatarRequests.Clear();replayAvatarTargets.Clear();
            foreach (var texture in replayAvatarCache.Values) if (texture != null) Destroy(texture);
            replayAvatarCache.Clear();
        }
    }
}







