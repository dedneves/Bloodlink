using System;
using System.Linq;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using ULTRAKILL.Bloodlink.Networking;
using ULTRAKILL.Bloodlink.Replays;
namespace ULTRAKILL.Bloodlink.Core
{
    // Recorded POV presented through the stock ULTRAKILL HUD widgets. The
    // native scripts are disabled (they would read the offline viewer), so
    // each widget is driven here with the same rules the script applies:
    // HealthBar, StaminaMeter, RailcannonMeter, WeaponHUD, StyleHUD, the
    // HudController fist icon and the Speedometer.
    public sealed partial class BloodlinkPlugin
    {
        private sealed class ReplayHealthBinding { internal Slider[] Health, After; internal Slider Hard; internal Image HardFill; internal TMP_Text Text; internal bool AntiText, ChangeTextColor, YellowColor; internal Color NormalTextColor; }
        private sealed class ReplayStaminaBinding { internal Slider Slider; internal Image Bar, Flash; internal TMP_Text Text; internal bool RedEmpty, ChangeTextColor; internal Color NormalTextColor; }
        private sealed class ReplayRailBinding { internal Image Self, Background, Colorless; internal Image[] Meters; internal GameObject Mini; internal GameObject[] AltPanels; }
        private sealed class ReplayStyleBinding { internal GameObject Content; internal Image Rank; internal Sprite[] Ranks; internal Slider Meter; internal TMP_Text Info, FreshText; internal Slider[] FreshSliders; internal Vector3 RankPosition; }
        private sealed class ReplayWeaponBinding { internal Image Icon, Glow; }
        private sealed class ReplayFistBinding { internal Image Fill, Background; internal Sprite[] Icons; }
        private sealed class ReplaySpeedBinding { internal TextMeshProUGUI Text; internal bool Classic; }
        private readonly List<GameObject> replayHudRoots = new List<GameObject>();
        private readonly List<ReplayHealthBinding> replayHealthBindings = new List<ReplayHealthBinding>();
        private readonly List<ReplayStaminaBinding> replayStaminaBindings = new List<ReplayStaminaBinding>();
        private readonly List<ReplayRailBinding> replayRailBindings = new List<ReplayRailBinding>();
        private readonly List<ReplayStyleBinding> replayStyleBindings = new List<ReplayStyleBinding>();
        private readonly List<ReplayWeaponBinding> replayWeaponBindings = new List<ReplayWeaponBinding>();
        private readonly List<ReplaySpeedBinding> replaySpeedBindings = new List<ReplaySpeedBinding>();
        private ReplayFistBinding replayFistBinding;
        private Canvas replayGunCanvas;
        private bool replayShowStandardHud = true;
        private int replaySpeedometerType;
        private readonly Dictionary<string, Sprite> replayHudSprites = new Dictionary<string, Sprite>();
        private readonly Dictionary<string, Sprite> replayWeaponGlows = new Dictionary<string, Sprite>();
        private readonly Dictionary<string, Sprite> replayWeaponIcons = new Dictionary<string, Sprite>();

        private ReplayHudStats CaptureReplayHudStats()
        {
            if (localPlayer == null) return null;
            var data = new ReplayHudStats { hardDamage = Mathf.Clamp(localPlayer.antiHp, 0, 10000), stamina = Mathf.Clamp(localPlayer.boostCharge, 0, 10000) };
            WeaponCharges charges; if (MonoSingleton<WeaponCharges>.TryGetInstance(out charges))
            { data.rail = Mathf.Clamp(charges.raicharge, 0, 10000); data.punchStamina = Mathf.Clamp(charges.punchStamina, 0f, 10f); }
            StyleHUD style; if (MonoSingleton<StyleHUD>.TryGetInstance(out style) && style.ranks != null && style.rankIndex >= 0 && style.rankIndex < style.ranks.Count)
            {
                data.styleRank = style.rankIndex; data.styleMeter = Mathf.Clamp01(style.currentMeter / Mathf.Max(1, style.currentRank.maxMeter));
                data.comboActive = style.comboActive || style.forceMeterOn;
                data.styleInfo = style.styleInfo != null ? ReplayHudRules.ClampStyleInfo(style.styleInfo.text) : "";
                data.freshness = float.IsNaN(style.freshnessSliderValue) ? 0f : Mathf.Clamp(style.freshnessSliderValue, 0f, 100f);
                data.freshnessText = style.freshnessSliderText != null && style.freshnessSliderText.gameObject.activeSelf ? style.freshnessSliderText.text : "";
            }
            WeaponHUD weapon; if (MonoSingleton<WeaponHUD>.TryGetInstance(out weapon))
            {
                var icon = weapon.GetComponent<Image>(); data.weaponIcon = icon != null && icon.sprite != null ? icon.sprite.name : "";
                var glow = weapon.transform.childCount > 0 ? weapon.transform.GetChild(0).GetComponent<Image>() : null; data.weaponGlow = glow != null && glow.sprite != null ? glow.sprite.name : "";
            }
            var hud = HudController.Instance;
            if (hud != null && hud.fistFill != null && hud.fistFill.sprite != null) data.fistIcon = hud.fistFill.sprite.name;
            FistControl fist; if (MonoSingleton<FistControl>.TryGetInstance(out fist))
            { var c = fist.fistIconColor; data.fistR = Mathf.Clamp(c.r, 0f, 4f); data.fistG = Mathf.Clamp(c.g, 0f, 4f); data.fistB = Mathf.Clamp(c.b, 0f, 4f); data.fistA = Mathf.Clamp01(c.a); }
            data.extended = true;
            return data;
        }

        private void BuildReplayPovHud()
        {
            ClearReplayPovHud();
            var nativeHud = HudController.Instance;
            CreateNativeReplayHudCamera();
            int hudType = MonoSingleton<PrefsManager>.TryGetInstance(out var prefs) ? prefs.GetInt("hudType") : 1;
            replaySpeedometerType = prefs != null ? prefs.GetInt("speedometer") : 0;
            // hudType 0 hides the stock gun HUD. The classic HUDs (2/3) live on
            // the overlay canvas shared with menus and the crosshair, so the
            // replay presents the standard HUD for them instead of mixing both.
            replayShowStandardHud = hudType != 0;
            var roots = new List<Canvas>();
            if (nativeHud != null && nativeHud.gunCanvas != null)
            {
                replayGunCanvas = nativeHud.gunCanvas.GetComponent<Canvas>();
                if (replayGunCanvas != null) roots.Add(replayGunCanvas.rootCanvas);
            }
            foreach (var style in ReplaySceneComponents<StyleHUD>())
            {
                var canvas = style != null ? style.GetComponentInParent<Canvas>(true) : null;
                if (canvas != null && (nativeHud == null || style.transform.IsChildOf(nativeHud.transform))) roots.Add(canvas.rootCanvas);
            }
            foreach (var source in roots.Where(c => c != null).Distinct())
            {
                var hudRoot = source.gameObject; RememberNativeReplayHud(hudRoot);
                foreach (var health in hudRoot.GetComponentsInChildren<HealthBar>(true))
                    replayHealthBindings.Add(new ReplayHealthBinding { Health = health.hpSliders, After = health.afterImageSliders, Hard = health.antiHpSlider, HardFill = health.antiHpSliderFill, Text = health.hpText, AntiText = health.antiHpText, ChangeTextColor = health.changeTextColor, YellowColor = health.yellowColor, NormalTextColor = health.normalTextColor });
                foreach (var meter in hudRoot.GetComponentsInChildren<StaminaMeter>(true)) replayStaminaBindings.Add(BindReplayStamina(meter));
                foreach (var rail in hudRoot.GetComponentsInChildren<RailcannonMeter>(true))
                    replayRailBindings.Add(new ReplayRailBinding { Self = rail.GetComponent<Image>(), Background = rail.meterBackground, Colorless = rail.colorlessMeter,
                        Meters = (rail.meters ?? Array.Empty<Image>()).Where(m => m != null).ToArray(), Mini = rail.miniVersion, AltPanels = rail.altHudPanels ?? Array.Empty<GameObject>() });
                foreach (var style in hudRoot.GetComponentsInChildren<StyleHUD>(true)) replayStyleBindings.Add(BindReplayStyle(style));
                foreach (var weapon in hudRoot.GetComponentsInChildren<WeaponHUD>(true)) replayWeaponBindings.Add(new ReplayWeaponBinding { Icon = weapon.GetComponent<Image>(), Glow = weapon.transform.childCount > 0 ? weapon.transform.GetChild(0).GetComponent<Image>() : null });
                foreach (var speed in hudRoot.GetComponentsInChildren<Speedometer>(true)) if (speed.textMesh != null) replaySpeedBindings.Add(new ReplaySpeedBinding { Text = speed.textMesh, Classic = speed.classicVersion });
                PrepareNativeReplayHud(hudRoot);
                foreach (var slider in hudRoot.GetComponentsInChildren<Slider>(true)) slider.interactable = false;
                foreach (var graphic in hudRoot.GetComponentsInChildren<Graphic>(true)) graphic.raycastTarget = false;
                foreach (var audio in hudRoot.GetComponentsInChildren<AudioSource>(true)) { audio.Stop(); audio.enabled = false; }
                foreach (var animator in hudRoot.GetComponentsInChildren<Animator>(true)) animator.enabled = false;
                foreach (var camera in hudRoot.GetComponentsInChildren<Camera>(true)) camera.enabled = false;
                // FreezeReplayScene disabled every screen canvas. Re-enable only
                // the HUD canvases; the gun canvas follows the native HUD type.
                foreach (var canvas in hudRoot.GetComponentsInChildren<Canvas>(true))
                {
                    bool gun = replayGunCanvas != null && (canvas == replayGunCanvas || canvas.transform.IsChildOf(replayGunCanvas.transform));
                    SetReplayEnabled(canvas, !gun || replayShowStandardHud);
                    if (canvas.renderMode == RenderMode.ScreenSpaceCamera) canvas.worldCamera = replayHudCamera;
                }
                foreach (var scaler in hudRoot.GetComponentsInChildren<CanvasScaler>(true)) scaler.enabled = true;
                hudRoot.SetActive(false);
                replayHudRoots.Add(hudRoot);
            }
            if (nativeHud != null && nativeHud.fistFill != null)
                replayFistBinding = new ReplayFistBinding { Fill = nativeHud.fistFill, Background = nativeHud.fistBackground, Icons = nativeHud.fistIcons ?? Array.Empty<Sprite>() };
            foreach (var sprite in Resources.FindObjectsOfTypeAll<Sprite>()) if (sprite != null && !replayHudSprites.ContainsKey(sprite.name)) replayHudSprites.Add(sprite.name, sprite);
            foreach (var icon in Resources.FindObjectsOfTypeAll<WeaponIcon>())
            {
                if (icon == null || icon.weaponDescriptor == null) continue;
                var root = icon.GetComponentInParent<WeaponIdentifier>();
                var name = CleanReplayWeaponName(root != null ? root.name : icon.name);
                if (icon.weaponDescriptor.icon != null) replayWeaponIcons[name] = icon.weaponDescriptor.icon;
                if (icon.weaponDescriptor.glowIcon != null) replayWeaponGlows[name] = icon.weaponDescriptor.glowIcon;
            }
            CaptureNativeReplayHudRestPose();
            BuildReplayPovIdentity();
            try { BuildReplayPovScreen(); }
            catch (Exception error) { Logger.LogWarning("Replay screen disabled: " + error.Message); ClearReplayPovScreen(); }
        }

        private static ReplayStaminaBinding BindReplayStamina(StaminaMeter meter)
        {
            var binding = new ReplayStaminaBinding { Slider = meter.GetComponent<Slider>(), Text = meter.GetComponent<TMP_Text>(), RedEmpty = meter.redEmpty, ChangeTextColor = meter.changeTextColor, NormalTextColor = meter.normalTextColor };
            binding.Bar = meter.staminaBar; binding.Flash = meter.staminaFlash;
            // Start() caches these; resolve them the same way when it has not run.
            if (binding.Slider != null && binding.Bar == null && meter.transform.childCount > 1 && meter.transform.GetChild(1).childCount > 0)
            {
                binding.Bar = meter.transform.GetChild(1).GetChild(0).GetComponent<Image>();
                if (binding.Bar != null && binding.Bar.transform.childCount > 0) binding.Flash = binding.Bar.transform.GetChild(0).GetComponent<Image>();
            }
            return binding;
        }

        private static ReplayStyleBinding BindReplayStyle(StyleHUD style)
        {
            // StyleHUD.Start caches styleHud/styleSlider/styleInfo; prefer the
            // cached references so playback drives exactly the native widgets.
            var binding = new ReplayStyleBinding
            {
                Content = style.styleHud != null ? style.styleHud : style.transform.childCount > 0 ? style.transform.GetChild(0).gameObject : null,
                Rank = style.rankImage, Ranks = style.ranks?.Select(r => r.sprite).ToArray(),
                Meter = style.styleSlider != null ? style.styleSlider : style.GetComponentInChildren<Slider>(true),
                Info = style.styleInfo != null ? style.styleInfo : style.GetComponentInChildren<TMP_Text>(true),
                FreshText = style.freshnessSliderText,
                FreshSliders = (style.freshnessStateData ?? new List<StyleFreshnessData>()).Where(d => d != null && d.slider != null).Select(d => d.slider).ToArray(),
                RankPosition = style.rankImage != null ? style.defaultPos : Vector3.zero
            };
            return binding;
        }

        private int replayHudPov = int.MinValue; private bool replayHudHidden;
        // Recorded HUD values only change at sample boundaries (or on a POV
        // switch); rewriting every widget each rendered frame rebuilt TMP text
        // meshes and allocated strings for nothing. The 3D pose is per frame.
        private void UpdateReplayPovHud(bool sampleChanged = true)
        {
            var player = replayPov >= 0 ? ReplayPlayerOf(replayA, (uint)replayPov) : null;
            if (replayPov >= 0 && player == null) { replayPov = -1; replayCameraVelocity = Vector3.zero; }
            bool visible = player != null && !replayHideControls;
            foreach (var root in replayHudRoots) if (root != null && root.activeSelf != visible) root.SetActive(visible);
            // This camera also draws the weapon and the arms: they stay when the
            // viewer hides the interface.
            UpdateNativeReplayHudCamera(player != null);
            if (player == null) { replayHudPov = int.MinValue; UpdateReplayPovPresentation(null, null); return; }
            bool switched = replayHudPov != replayPov;
            bool refresh = sampleChanged || replayHudPov != replayPov || replayHudHidden != replayHideControls;
            replayHudPov = replayPov; replayHudHidden = replayHideControls;
            var hud = ReplayViewOf(replayA, player.PlayerId)?.hud;
            if (visible) AnimateReplayHud(player, hud, switched);
            if (!refresh || !visible) { if (visible) ApplyRecordedNativeHudPose(player.PlayerId); UpdateReplayPovPresentation(player, hud, refresh); return; }
            ApplyReplayHudValues(player, hud);
            ApplyRecordedNativeHudPose(player.PlayerId);
            UpdateReplayPovPresentation(player, hud, true);
        }

        // HealthBar and StaminaMeter move these two between the recorded values.
        private float replayHudTrail, replayHudFlash; private bool replayHudStaminaFull;
        private void AnimateReplayHud(PlayerSnapshot player, ReplayHudStats hud, bool switched)
        {
            float health = Mathf.Clamp(player.Health, 0f, 200f), stamina = hud?.stamina ?? 300f, elapsed = Mathf.Max(0f, replayClock - replayLastEventClock);
            bool full = stamina >= 300f;
            if (switched || replayDiscontinuity || replayLastEventClock < 0f) { replayHudTrail = health; replayHudFlash = 0f; }
            else
            {
                replayHudTrail = replayHudTrail <= health ? health : Mathf.MoveTowards(replayHudTrail, health, elapsed * ((replayHudTrail - health) * 5f + 5f));
                replayHudFlash = full && !replayHudStaminaFull ? 1f : Mathf.Max(0f, replayHudFlash - elapsed);
            }
            replayHudStaminaFull = full;
            foreach (var binding in replayHealthBindings)
                foreach (var bar in binding.After ?? Array.Empty<Slider>()) if (bar != null) SetReplaySlider(bar, replayHudTrail);
            foreach (var binding in replayStaminaBindings)
                if (binding.Flash != null) { var flash = new Color(1f, 1f, 1f, replayHudFlash); if (binding.Flash.color != flash) binding.Flash.color = flash; }
        }

        private void ApplyReplayHudValues(PlayerSnapshot player, ReplayHudStats hud)
        {
            MonoSingleton<ColorBlindSettings>.TryGetInstance(out var colors);
            float health = Mathf.Clamp(player.Health, 0f, 200f);
            float hard = hud?.hardDamage ?? 0f;
            foreach (var binding in replayHealthBindings)
            {
                foreach (var bar in binding.Health ?? Array.Empty<Slider>()) if (bar != null) bar.SetValueWithoutNotify(Mathf.Clamp(health, bar.minValue, bar.maxValue));
                if (binding.Hard != null) binding.Hard.SetValueWithoutNotify(Mathf.Clamp(hard, binding.Hard.minValue, binding.Hard.maxValue));
                if (binding.HardFill != null) binding.HardFill.enabled = hard > 0f;
                if (binding.Text == null) continue;
                if (binding.AntiText) binding.Text.text = ReplayHudRules.HardDamageText(hard);
                else
                {
                    binding.Text.text = health.ToString("F0", System.Globalization.CultureInfo.InvariantCulture);
                    if (binding.ChangeTextColor || binding.NormalTextColor == Color.white)
                        binding.Text.color = NativeHealthTextColor(health, binding.ChangeTextColor, binding.YellowColor, binding.NormalTextColor);
                }
            }
            // Remote views without HUD data keep a full meter rather than the
            // viewer's frozen value.
            float stamina = hud?.stamina ?? 300f;
            foreach (var binding in replayStaminaBindings)
            {
                if (binding.Slider != null)
                {
                    binding.Slider.SetValueWithoutNotify(Mathf.Clamp(stamina, binding.Slider.minValue, binding.Slider.maxValue));
                    bool full = stamina >= binding.Slider.maxValue;
                    if (binding.Bar != null && colors != null) binding.Bar.color = full ? colors.staminaColor : binding.RedEmpty ? colors.staminaEmptyColor : colors.staminaChargingColor;
                }
                if (binding.Text != null)
                {
                    binding.Text.text = ReplayHudRules.StaminaText(stamina);
                    if (colors != null && binding.ChangeTextColor) binding.Text.color = stamina < 100f ? Color.red : colors.GetHudColor(HudColorType.stamina);
                    else if (colors != null && binding.NormalTextColor == Color.white) binding.Text.color = stamina < 100f ? Color.red : colors.GetHudColor(HudColorType.healthText);
                }
            }
            float rail = hud?.rail ?? 5f;
            bool hasRail = (player.WeaponInventoryMask >> ((4 - 1) * WeaponInventoryPolicy.VariationsPerSlot) & 0xFFUL) != 0;
            bool railMeter = SettingsMenu.Components.Pages.HUDSettings.railcannonMeterEnabled && hasRail;
            bool railIcon = railMeter && SettingsMenu.Components.Pages.HUDSettings.weaponIconEnabled;
            foreach (var binding in replayRailBindings)
            {
                if (binding.Self != null) binding.Self.enabled = railIcon;
                if (binding.Mini != null && binding.Mini.activeSelf != (railMeter && !railIcon)) binding.Mini.SetActive(railMeter && !railIcon);
                foreach (var panel in binding.AltPanels) if (panel != null && panel.activeSelf != railMeter) panel.SetActive(railMeter);
                bool shown = railIcon || (railMeter && !railIcon);
                var color = colors == null ? Color.white : colors.GetHudColor(ReplayHudRules.RailFull(rail) ? HudColorType.railcannonFull : HudColorType.railcannonCharging);
                for (int i = 0; i < binding.Meters.Length; i++)
                {
                    var meter = binding.Meters[i];
                    meter.enabled = shown && (railIcon || i != 0);
                    meter.fillAmount = ReplayHudRules.RailFill(rail); meter.color = color;
                }
                if (binding.Colorless != null) { binding.Colorless.enabled = shown; binding.Colorless.fillAmount = ReplayHudRules.RailFill(rail); binding.Colorless.color = Color.white; }
                if (binding.Background != null) binding.Background.enabled = railIcon && !ReplayHudRules.RailFull(rail);
            }
            bool extended = hud != null && hud.extended;
            foreach (var binding in replayStyleBindings)
            {
                bool valid = hud != null && hud.styleRank >= 0 && binding.Ranks != null && hud.styleRank < binding.Ranks.Length;
                bool combo = valid && (extended ? hud.comboActive : hud.styleMeter > 0f || hud.styleRank > 0);
                if (binding.Content != null && binding.Content.activeSelf != combo) binding.Content.SetActive(combo);
                if (binding.Rank != null)
                {
                    if (valid) binding.Rank.sprite = binding.Ranks[hud.styleRank];
                    binding.Rank.transform.localPosition = binding.RankPosition; binding.Rank.transform.localScale = Vector3.one;
                }
                if (binding.Meter != null) binding.Meter.SetValueWithoutNotify(valid ? Mathf.Clamp01(hud.styleMeter) : 0f);
                if (binding.Info != null) binding.Info.text = extended ? hud.styleInfo ?? "" : "";
                bool fresh = extended && !string.IsNullOrEmpty(hud.freshnessText);
                if (binding.FreshText != null)
                {
                    if (binding.FreshText.gameObject.activeSelf != fresh) binding.FreshText.gameObject.SetActive(fresh);
                    if (fresh) binding.FreshText.text = hud.freshnessText;
                }
                foreach (var slider in binding.FreshSliders)
                {
                    if (slider.gameObject.activeSelf != fresh) slider.gameObject.SetActive(fresh);
                    if (fresh) slider.SetValueWithoutNotify(Mathf.Clamp(hud.freshness, slider.minValue, slider.maxValue));
                }
            }
            foreach (var binding in replayWeaponBindings)
            {
                Sprite icon = null;
                if (hud != null && replayHudSprites.TryGetValue(hud.weaponIcon ?? "", out var hudIcon)) icon = hudIcon;
                if (icon == null && !string.IsNullOrEmpty(player.WeaponName)) replayWeaponIcons.TryGetValue(CleanReplayWeaponName(player.WeaponName), out icon);
                Sprite glow = null; if (hud != null) replayHudSprites.TryGetValue(hud.weaponGlow ?? "", out glow);
                if (glow == null && !string.IsNullOrEmpty(player.WeaponName)) replayWeaponGlows.TryGetValue(CleanReplayWeaponName(player.WeaponName), out glow);
                bool armed = player.WeaponSlot != 0;
                var tint = colors != null && colors.variationColors != null && player.WeaponVariation < colors.variationColors.Length ? colors.variationColors[player.WeaponVariation] : Color.white;
                if (binding.Icon != null) { binding.Icon.enabled = armed && icon != null; if (icon != null) binding.Icon.sprite = icon; binding.Icon.color = tint; }
                if (binding.Glow != null) { binding.Glow.enabled = armed && glow != null; if (glow != null) binding.Glow.sprite = glow; binding.Glow.color = tint; }
            }
            if (replayFistBinding != null)
            {
                Sprite fistIcon = null;
                if (extended && !string.IsNullOrEmpty(hud.fistIcon))
                {
                    foreach (var candidate in replayFistBinding.Icons) if (candidate != null && candidate.name == hud.fistIcon) { fistIcon = candidate; break; }
                    if (fistIcon == null) replayHudSprites.TryGetValue(hud.fistIcon, out fistIcon);
                }
                // The other player's arm must not stay on the icon of the last one.
                if (fistIcon == null && replayFistBinding.Icons.Length != 0) fistIcon = replayFistBinding.Icons[0];
                float punch = extended ? hud.punchStamina : 2f;
                var fistColor = extended ? new Color(hud.fistR, hud.fistG, hud.fistB, hud.fistA)
                    : colors != null && colors.variationColors != null && colors.variationColors.Length > 0 ? colors.variationColors[0] : Color.white;
                if (replayFistBinding.Fill != null)
                {
                    if (fistIcon != null) replayFistBinding.Fill.sprite = fistIcon;
                    replayFistBinding.Fill.fillAmount = ReplayHudRules.FistFill(punch);
                    replayFistBinding.Fill.color = punch >= 1f ? fistColor : fistColor * new Color(.6f, .6f, .6f, 1f);
                }
                if (replayFistBinding.Background != null)
                {
                    if (fistIcon != null) replayFistBinding.Background.sprite = fistIcon;
                    replayFistBinding.Background.color = fistColor * new Color(.2f, .2f, .2f, 1f);
                }
            }
            foreach (var binding in replaySpeedBindings)
                if (binding.Text != null && replaySpeedometerType > 0)
                    binding.Text.text = ReplayHudRules.Speed(replaySpeedometerType, player.Velocity.x, player.Velocity.y, player.Velocity.z, binding.Classic);
        }

        private void ClearReplayPovHud()
        {
            ClearReplayPovScreen();
            replayHudRoots.Clear(); if (replayHudCamera != null) Destroy(replayHudCamera.gameObject); replayHudCamera = null;
            replayHealthBindings.Clear(); replayStaminaBindings.Clear(); replayRailBindings.Clear(); replayStyleBindings.Clear(); replayWeaponBindings.Clear(); replaySpeedBindings.Clear();
            replayFistBinding = null; replayGunCanvas = null; replayHudPov = int.MinValue;
            replayHudSprites.Clear(); replayWeaponIcons.Clear(); replayWeaponGlows.Clear(); ClearReplayPovIdentity(); ClearReplayPovViewmodel(); ClearReplayFriendHud(); ClearReplayAvatars();
        }
    }
}
