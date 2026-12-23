using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ULTRAKILL.Bloodlink.Core
{
    public sealed partial class BloodlinkPlugin
    {
        private bool appearancePaletteEditing;
        private int appearanceColorPart;
        private void CancelAppearancePalette()
        {
            if (!appearancePaletteEditing) return;
            appearancePaletteEditing = false;
            primaryColorText = primaryColorConfig.Value; secondaryColorText = secondaryColorConfig.Value; lightColorText = lightColorConfig.Value;
            UpdateAppearanceConfig();
        }

        private void BuildInteractiveAppearancePalette()
        {
            var modal = OpenTerminalModal(ULTRAKILL.Bloodlink.UI.BloodlinkLocalization.Portuguese ? "CORES DO V1" : "V1 COLORS", 550);
            modal.anchoredPosition = new Vector2(634, -55);
            terminalModal.GetComponent<Image>().color = new Color(0, 0, 0, .32f);
            appearancePaletteEditing = true;
            var parts = ULTRAKILL.Bloodlink.UI.BloodlinkLocalization.Portuguese ? new[] { "ARMADURA", "DETALHES", "LUZES" } : new[] { "ARMOR", "DETAILS", "LIGHTS" };
            var channels = new Slider[3]; var values = new TMP_Text[3];
            var selected = TerminalLabel(modal, "", 24, 118, 360, 30, 18);
            var swatch = TerminalRect("Current color", modal, 422, 118, 74, 30).gameObject.AddComponent<Image>(); swatch.raycastTarget = false;
            string Current() => appearanceColorPart == 0 ? primaryColorText : appearanceColorPart == 1 ? secondaryColorText : lightColorText;
            void ShowColor()
            {
                ColorUtility.TryParseHtmlString(Current(), out var color);
                selected.text = parts[Mathf.Clamp(appearanceColorPart, 0, 2)] + " // " + Current(); swatch.color = color;
                float[] rgb = { color.r, color.g, color.b };
                for (int i = 0; i < 3; i++) { channels[i].SetValueWithoutNotify(Mathf.RoundToInt(rgb[i] * 255)); values[i].text = channels[i].value.ToString("0"); }
            }
            void SetColor(string hex)
            {
                if (appearanceColorPart == 0) primaryColorText = hex;
                else if (appearanceColorPart == 1) secondaryColorText = hex;
                else lightColorText = hex;
                ShowColor(); terminalNextRender = 0;
            }
            for (int i = 0; i < 3; i++)
            {
                int part = i;
                TerminalButton(modal, parts[i], 24 + i * 160, 64, 152, 42, () => { appearanceColorPart = part; ShowColor(); });
            }
            for (int i = 0; i < 3; i++)
            {
                float y = 166 + i * 46;
                TerminalLabel(modal, new[] { "R", "G", "B" }[i], 24, y, 32, 30, 18);
                var rect = TerminalRect("Color channel", modal, 64, y, 370, 30);
                rect.gameObject.AddComponent<Image>().color = new Color(.12f, .12f, .12f, 1);
                var slider = rect.gameObject.AddComponent<Slider>(); slider.minValue = 0; slider.maxValue = 255; slider.wholeNumbers = true;
                var track = TerminalRect("Channel fill area", rect, 4, 10, 362, 10);
                var fill = TerminalRect("Channel fill", track, 0, 0, 362, 10).gameObject.AddComponent<Image>();
                fill.color = i == 0 ? new Color(1, .22f, .2f) : i == 1 ? new Color(.3f, 1, .4f) : new Color(.25f, .65f, 1);
                fill.raycastTarget = false; slider.fillRect = fill.rectTransform;
                var handles = TerminalRect("Channel handle area", rect, 4, 0, 362, 30);
                var handle = TerminalRect("Channel handle", handles, 0, 0, 8, 30).gameObject.AddComponent<Image>();
                handle.color = Color.white; slider.handleRect = handle.rectTransform; slider.targetGraphic = handle;
                channels[i] = slider; values[i] = TerminalLabel(modal, "0", 448, y, 48, 30, 18);
                slider.onValueChanged.AddListener(_ => SetColor("#" + ColorUtility.ToHtmlStringRGB(new Color(channels[0].value / 255f, channels[1].value / 255f, channels[2].value / 255f))));
            }
            var colors = new[] { "#CC2F3D", "#236B9B", "#C99A32", "#FFFFFF", "#30343B", "#101010", "#75D9FF", "#54FF9F", "#FFF0A6", "#FF8A32", "#9B54FF", "#FF54A0", "#3A506B", "#00B5AD", "#AAAAAA" };
            for (int i = 0; i < colors.Length; i++)
            {
                string hex = colors[i];
                var button = TerminalButton(modal, "", 24 + i % 5 * 96, 316 + i / 5 * 44, 88, 36, () => SetColor(hex));
                var sample = TerminalRect("Palette color", button.transform, 8, 6, 72, 24).gameObject.AddComponent<Image>();
                ColorUtility.TryParseHtmlString(hex, out var color); sample.color = color; sample.raycastTarget = false;
            }
            TerminalLabel(modal, ULTRAKILL.Bloodlink.UI.BloodlinkLocalization.Portuguese ? "PREVIEW AO VIVO // ARRASTE OS CANAIS RGB" : "LIVE PREVIEW // DRAG RGB CHANNELS", 24, 454, 472, 28, 15);
            TerminalButton(modal, ULTRAKILL.Bloodlink.UI.BloodlinkLocalization.Portuguese ? "APLICAR" : "APPLY", 24, 492, 228, 36, () =>
            {
                appearancePaletteEditing = false; UpdateAppearanceConfig(); CloseTerminalModal(); terminalNextRefresh = 0f;
            });
            TerminalButton(modal, ULTRAKILL.Bloodlink.UI.BloodlinkLocalization.Portuguese ? "CANCELAR" : "CANCEL", 268, 492, 228, 36, CloseTerminalModal);
            ShowColor();
        }
    }
}
