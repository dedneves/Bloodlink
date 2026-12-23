using TMPro;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.UI;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace ULTRAKILL.Bloodlink.Players
{
    // The card above a teammate: Steam avatar, name in the game's font, a health bar
    // that behaves like ULTRAKILL's own (red, green overheal, trailing after-image)
    // and the player's armour colour. Drawn over walls, but dimmed behind them.
    [DefaultExecutionOrder(3000)]
    internal sealed class PlayerNameplate : MonoBehaviour
    {
        private const float Width = 440f, Height = 92f, Scale = .0036f, HeadHeight = 2.15f;
        private static readonly int zTest = Shader.PropertyToID("unity_GUIZTestMode");
        private static Material graphicMaterial, textMaterial;
        private static TMP_FontAsset textMaterialFont;

        private uint playerId;
        private Transform root;
        private CanvasGroup group;
        private Image border, accent, fill, overheal, trail, barBack, voice;
        private RawImage avatar;
        private TMP_Text title, health, initial, eliminated;
        private float shownHealth = -1f, trailHealth = -1f, alpha, nextAvatar, nextSight, sight = 1f, voiceLevel;
        private int targetHealth = -1, writtenHealth = int.MinValue;
        private bool dead, hidden, portuguese;
        private string shownName;
        private uint shownColor = uint.MaxValue;
        private Color accentColor = Color.white;

        internal static PlayerNameplate Create(Transform player, uint id, string name)
        {
            var host = new GameObject("Remote Player Nameplate");
            host.transform.SetParent(player, false);
            host.transform.localPosition = new Vector3(0f, HeadHeight, 0f);
            var plate = host.AddComponent<PlayerNameplate>();
            plate.playerId = id;
            try { plate.Build(); plate.SetName(name); }
            catch (System.Exception error)
            {
                // The card is optional: never prevent the teammate from appearing.
                BloodlinkPlugin.Instance?.LogPresentationWarning("Player nameplate unavailable: " + error.Message);
                Destroy(host); return null;
            }
            return plate;
        }

        private static Material Graphic()
        {
            if (graphicMaterial != null) return graphicMaterial;
            graphicMaterial = new Material(Canvas.GetDefaultCanvasMaterial()) { name = "Bloodlink nameplate", hideFlags = HideFlags.HideAndDontSave };
            graphicMaterial.SetInt(zTest, (int)CompareFunction.Always);
            return graphicMaterial;
        }
        private static Material TextMaterial(TMP_FontAsset font)
        {
            if (textMaterial != null && textMaterialFont == font) return textMaterial;
            if (textMaterial != null) UnityEngine.Object.Destroy(textMaterial);
            textMaterialFont = font;
            textMaterial = new Material(font.material) { name = "Bloodlink nameplate text", hideFlags = HideFlags.HideAndDontSave };
            textMaterial.SetInt(zTest, (int)CompareFunction.Always);
            return textMaterial;
        }

        private RectTransform Box(string label, Transform parent, float x, float y, float width, float height)
        {
            var rect = (RectTransform)new GameObject(label, typeof(RectTransform)).transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(x, -y); rect.sizeDelta = new Vector2(width, height);
            return rect;
        }
        private Image Panel(string label, Transform parent, float x, float y, float width, float height, Color color, Sprite sprite = null)
        {
            var image = Box(label, parent, x, y, width, height).gameObject.AddComponent<Image>();
            image.material = Graphic(); image.color = color; image.raycastTarget = false;
            if (sprite != null) { image.sprite = sprite; image.type = Image.Type.Sliced; }
            return image;
        }
        private TMP_Text Label(string label, Transform parent, float x, float y, float width, float height, float size, TextAlignmentOptions alignment, TMP_FontAsset font)
        {
            var text = Box(label, parent, x, y, width, height).gameObject.AddComponent<TextMeshProUGUI>();
            text.font = font; text.fontSharedMaterial = TextMaterial(font);
            text.fontSize = size; text.alignment = alignment; text.color = Color.white;
            text.richText = false; text.raycastTarget = false; text.enableWordWrapping = false; text.overflowMode = TextOverflowModes.Ellipsis;
            return text;
        }

        private void Build()
        {
            var plugin = BloodlinkPlugin.Instance;
            var font = (plugin != null ? plugin.NativeHudTextFont : null) ?? TMP_Settings.defaultFontAsset;
            if (font == null) throw new System.InvalidOperationException("no TMP font is loaded.");
            var sprite = plugin != null ? plugin.NativePanelSprite : null;
            var canvasObject = new GameObject("Card", typeof(RectTransform), typeof(Canvas), typeof(CanvasGroup));
            var canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace; canvas.sortingOrder = 100;
            canvas.additionalShaderChannels = AdditionalCanvasShaderChannels.TexCoord1 | AdditionalCanvasShaderChannels.Normal | AdditionalCanvasShaderChannels.Tangent;
            group = canvasObject.GetComponent<CanvasGroup>(); group.interactable = group.blocksRaycasts = false; group.alpha = 0f;
            var rect = (RectTransform)canvasObject.transform;
            rect.SetParent(transform, false);
            rect.sizeDelta = new Vector2(Width, Height); rect.pivot = new Vector2(.5f, 0f); rect.localPosition = Vector3.zero;
            rect.localScale = Vector3.one * Scale;
            root = rect;

            Panel("Background", rect, 0, 0, Width, Height, new Color(0f, 0f, 0f, .66f));
            accent = Panel("Player colour", rect, 0, 0, 6, Height, Color.white);
            Panel("Avatar background", rect, 14, 8, 76, 76, new Color(.1f, .1f, .1f, .95f));
            initial = Label("Initial", rect, 14, 8, 76, 76, 50, TextAlignmentOptions.Center, font);
            avatar = Box("Avatar", rect, 14, 8, 76, 76).gameObject.AddComponent<RawImage>();
            avatar.material = Graphic(); avatar.raycastTarget = false; avatar.color = Color.clear;
            // Steam delivers rows top to bottom, Unity reads them bottom to top.
            avatar.uvRect = new Rect(0f, 1f, 1f, -1f);
            title = Label("Name", rect, 102, 5, Width - 116, 46, 34, TextAlignmentOptions.MidlineLeft, font);
            title.enableAutoSizing = true; title.fontSizeMin = 18; title.fontSizeMax = 34;

            const float barX = 102f, barY = 58f, barWidth = 254f, barHeight = 22f;
            barBack = Panel("Health back", rect, barX, barY, barWidth, barHeight, new Color(.16f, 0f, 0f, .95f));
            trail = Panel("Health after-image", barBack.transform, 0, 0, barWidth, barHeight, new Color(1f, .55f, 0f, 1f));
            fill = Panel("Health", barBack.transform, 0, 0, barWidth, barHeight, new Color(1f, 0f, 0f, 1f));
            overheal = Panel("Overheal", barBack.transform, 0, 0, barWidth, barHeight, new Color(0f, 1f, 0f, 1f));
            health = Label("Health value", rect, barX + barWidth + 6, barY - 5, Width - barX - barWidth - 16, barHeight + 10, 30, TextAlignmentOptions.MidlineRight, font);
            eliminated = Label("Eliminated", rect, barX, barY - 6, Width - 116, barHeight + 12, 28, TextAlignmentOptions.MidlineLeft, font);
            eliminated.color = new Color(1f, .18f, .18f, 1f); eliminated.gameObject.SetActive(false);
            voice = Panel("Speaking", rect, 14, 84, 76, 4, Color.clear);
            border = Panel("Border", rect, 0, 0, Width, Height, Color.white, sprite);
            if (sprite != null) { border.fillCenter = false; border.pixelsPerUnitMultiplier = plugin.NativePanelSpriteScale; }
            else border.enabled = false;
            ApplyNativeColours();
        }

        // Same colours the player chose for their own HUD (colour-blind settings).
        private void ApplyNativeColours()
        {
            var settings = MonoSingleton<ColorBlindSettings>.Instance; if (settings == null) return;
            fill.color = settings.GetHudColor(HudColorType.health);
            trail.color = settings.GetHudColor(HudColorType.healthAfterImage);
            overheal.color = settings.GetHudColor(HudColorType.overheal);
        }

        internal void SetName(string value)
        {
            value = string.IsNullOrWhiteSpace(value) ? "PLAYER " + playerId : value.Trim();
            if (value == shownName) return;
            shownName = value; title.text = value;
            initial.text = value.Substring(0, char.IsHighSurrogate(value[0]) && value.Length > 1 ? 2 : 1).ToUpperInvariant();
        }

        internal void SetState(string playerName, int hp, bool isDead, uint primaryColor)
        {
            SetName(playerName);
            targetHealth = Mathf.Clamp(hp, 0, 200);
            if (shownHealth < 0f) shownHealth = trailHealth = targetHealth;
            if (primaryColor != shownColor && primaryColor <= 0xFFFFFF)
            {
                shownColor = primaryColor;
                accentColor = Readable(Networking.PlayerAppearanceColor.Unpack(primaryColor));
                accent.color = accentColor; initial.color = accentColor;
            }
            if (isDead != dead || isDead && portuguese != BloodlinkLocalization.Portuguese)
            {
                dead = isDead; portuguese = BloodlinkLocalization.Portuguese;
                barBack.gameObject.SetActive(!dead); health.gameObject.SetActive(!dead); eliminated.gameObject.SetActive(dead);
                eliminated.text = BloodlinkLocalization.Text("ELIMINATED");
                title.color = dead ? new Color(.62f, .62f, .62f, 1f) : Color.white;
                avatar.color = avatar.texture == null ? Color.clear : dead ? new Color(.4f, .4f, .4f, 1f) : Color.white;
            }
        }

        // Black armour is a legitimate choice; its accent still has to be visible.
        internal static Color Readable(Color color)
        {
            Color.RGBToHSV(color, out var hue, out var saturation, out var value);
            return Color.HSVToRGB(hue, saturation, Mathf.Max(.72f, value));
        }

        internal void SetHidden(bool value)
        {
            if (hidden == value) return;
            hidden = value; alpha = 0f;
            if (root != null) root.gameObject.SetActive(!hidden);
        }

        // Constant size nearby; far away it shrinks slower than perspective would.
        internal static float DistanceScale(float distance) => distance <= 10f ? 1f : Mathf.Min(9f, Mathf.Pow(distance / 10f, .82f));
        // Fades when the teammate is in the camera's face and, gently, far away.
        internal static float DistanceAlpha(float distance) => distance < 2.2f ? Mathf.InverseLerp(1f, 2.2f, distance) : Mathf.Lerp(1f, .55f, Mathf.InverseLerp(45f, 140f, distance));

        private void LateUpdate()
        {
            if (hidden || root == null) return;
            var camera = Camera.main; if (camera == null) return;
            var offset = transform.position - camera.transform.position;
            float distance = offset.magnitude;
            if (distance < .01f) return;
            // Upright and parallel to the screen: no perspective skew at the edges.
            transform.rotation = camera.transform.rotation;
            root.localScale = Vector3.one * (Scale * DistanceScale(distance));
            float now = Time.unscaledTime, step = Time.unscaledDeltaTime;
            if (now >= nextSight)
            {
                nextSight = now + .2f;
                sight = Physics.Linecast(camera.transform.position, transform.position, LayerMaskDefaults.Get(LMD.Environment), QueryTriggerInteraction.Ignore) ? .5f : 1f;
            }
            float wanted = DistanceAlpha(distance) * sight * (dead ? .8f : 1f);
            float next = Mathf.MoveTowards(alpha, wanted, step * 4f);
            if (next != alpha) { alpha = next; group.alpha = alpha; }

            UpdateHealth(step); UpdateVoice(step);
            if (avatar.texture == null && now >= nextAvatar)
            {
                nextAvatar = now + 5f;
                BloodlinkPlugin.Instance?.LoadWorldAvatar(playerId, avatar);
            }
            if (avatar.texture != null && initial.gameObject.activeSelf) initial.gameObject.SetActive(false);
        }

        private void UpdateHealth(float step)
        {
            if (dead || targetHealth < 0) return;
            // HealthBar.Update: gains count up, damage lands at once and the
            // after-image catches up.
            if (shownHealth < targetHealth) shownHealth = Mathf.MoveTowards(shownHealth, targetHealth, step * ((targetHealth - shownHealth) * 5f + 5f));
            else shownHealth = targetHealth;
            if (trailHealth < shownHealth) trailHealth = shownHealth;
            else if (trailHealth > shownHealth) trailHealth = Mathf.MoveTowards(trailHealth, shownHealth, step * ((trailHealth - shownHealth) * 5f + 5f));
            Stretch(fill, shownHealth / 100f); Stretch(trail, trailHealth / 100f); Stretch(overheal, (shownHealth - 100f) / 100f);
            int value = Mathf.RoundToInt(shownHealth);
            if (value == writtenHealth) return;
            writtenHealth = value; health.SetText("{0}", value);
            health.color = value <= 30 ? new Color(1f, .2f, .2f, 1f) : Color.white;
        }
        private static void Stretch(Image bar, float amount)
        {
            amount = Mathf.Clamp01(amount);
            if (!Mathf.Approximately(bar.transform.localScale.x, amount)) bar.transform.localScale = new Vector3(amount, 1f, 1f);
        }

        private void UpdateVoice(float step)
        {
            var plugin = BloodlinkPlugin.Instance;
            bool speaking = plugin != null && plugin.IsVoicePlayerSpeaking(playerId);
            float level = Mathf.MoveTowards(voiceLevel, speaking ? 1f : 0f, step * 6f);
            if (level == voiceLevel && level == 0f && border.color == Color.white) return;
            voiceLevel = level;
            float pulse = level * (.75f + .25f * Mathf.Sin(Time.unscaledTime * 12f));
            voice.color = new Color(.3f, 1f, .45f, pulse);
            border.color = Color.Lerp(Color.white, new Color(.3f, 1f, .45f, 1f), pulse);
        }
    }
}
