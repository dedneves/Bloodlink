using System;
using System.Linq;
using TMPro;
using UnityEngine.UI;
using System.Collections.Generic;
using Steamworks;
using UnityEngine;
using ULTRAKILL.Bloodlink.Networking;
namespace ULTRAKILL.Bloodlink.Core
{
    public sealed partial class BloodlinkPlugin
    {
        private struct ChatLine { public string Text; public bool Local, System; public float At; }
        private readonly Queue<ChatLine> chatLines = new Queue<ChatLine>();
        private SteamLobbyService chatSource;
        private bool chatTyping, chatPlayerLock, chatCameraLock, chatCursorLock, chatCursorVisible;
        private CursorLockMode chatCursorMode;
        private void CloseChatInput()
        {
            if (!chatTyping) return;
            chatTyping = false;
            bloodlinkEscapeConsumedFrame=Time.frameCount;
            RequestGameplayInputRestore();
            EnforceMultiplayerPanelInputStatePatch.Restore(GameStateManager.Instance, chatPlayerLock, chatCameraLock, chatCursorLock);
            if (!showPanel && !loadingOverlayInputActive) { Cursor.lockState = chatCursorMode; Cursor.visible = chatCursorVisible; }
        }
        private string chatDraft = "";
        private float chatNextSend;
        private BepInEx.Configuration.ConfigEntry<KeyCode> chatKeyConfig;
        private bool chatRebinding;
        private void EnsureChatConfig() { if (chatKeyConfig == null) chatKeyConfig = Config.Bind("Chat", "OpenKey", KeyCode.Return, "Key used to open the room chat."); }
        private void CaptureChatBinding()
        {
            if (!chatRebinding || !VoiceAnyKeyDown()) return;
            foreach (KeyCode key in Enum.GetValues(typeof(KeyCode)))
                if (key >= KeyCode.Backspace && key < KeyCode.Mouse0 && VoiceKeyDown(key))
                {
                    if (key != KeyCode.Escape && key != menuKeyConfig.Value) chatKeyConfig.Value = key;
                    chatRebinding = false; chatBoundFrame = Time.frameCount; break;
                }
        }
        private int chatBoundFrame = -1;
        private readonly Dictionary<string, float> chatSystemCooldowns = new Dictionary<string, float>();
        internal void AddSystemChat(string key, string english, string portuguese, float cooldown = 3f)
        {
            if (chatSystemCooldowns.TryGetValue(key, out var until) && Time.unscaledTime < until) return;
            chatSystemCooldowns[key] = Time.unscaledTime + cooldown;
            var message = languageConfig != null && languageConfig.Value == "pt-BR" ? portuguese : english;
            chatLines.Enqueue(new ChatLine { Text = "[BLOODLINK] " + message, System = true, At = Time.unscaledTime });
            while (chatLines.Count > 100) chatLines.Dequeue();
            chatHistoryDirty = true; chatScroll = 1f;
        }
        private static bool ReadOptionsKeyForChat(KeyCode key)
        {
            var plugin = Instance;
            // OptionsManager polls Alt+Enter before processing pause controls.
            // Suppress only its Enter read while the room chat owns that key.
            if (key == KeyCode.Return && plugin != null &&
                (plugin.chatTyping || (plugin.ChatAvailable &&
                !plugin.showPanel && !plugin.loadingOverlayInputActive && plugin.chatKeyConfig != null &&
                plugin.chatKeyConfig.Value == KeyCode.Return))) return false;
            return Input.GetKeyDown(key);
        }
        [HarmonyLib.HarmonyPatch(typeof(OptionsManager), "Update")]
        private static class ChatFullscreenShortcutPatch
        {
            private static IEnumerable<HarmonyLib.CodeInstruction> Transpiler(IEnumerable<HarmonyLib.CodeInstruction> instructions)
            {
                var original = HarmonyLib.AccessTools.Method(typeof(Input), nameof(Input.GetKeyDown), new[] { typeof(KeyCode) });
                var replacement = HarmonyLib.AccessTools.Method(typeof(BloodlinkPlugin), nameof(ReadOptionsKeyForChat));
                foreach (var instruction in instructions)
                {
                    if (HarmonyLib.CodeInstructionExtensions.Calls(instruction, original)) { instruction.opcode = System.Reflection.Emit.OpCodes.Call; instruction.operand = replacement; }
                    yield return instruction;
                }
            }
        }
        private void ReceiveChatLine(ulong sender, string name, string text) => AppendChatLine(name, text, sender == SteamClient.SteamId.Value);

        // Steam lobby chat when there is a lobby; otherwise (LocalTest sessions:
        // two game windows, no lobby) the mod's own connection, relayed by the host.
        private bool ChatAvailable => (chatSource != null && chatSource.HasRoom) || NetworkChatActive;
#if BLOODLINK_LOCAL_TEST
        private bool NetworkChatActive => network.IsLocalTestSession && network.IsConnected;
#else
        private bool NetworkChatActive => false;
#endif
        private bool SendRoomChat(string text)
        {
            if (chatSource != null && chatSource.HasRoom) return chatSource.SendChat(text);
            var clean = ChatMessageCodec.Sanitize(text);
            if (!NetworkChatActive || clean == null) return false;
            if (network.IsHost)
            {
                AppendChatLine(NetworkChatName(network.LocalPlayerId), clean, true);
                network.BroadcastReliable(MessageType.ChatMessage, ChatMessageCodec.Encode(network.LocalPlayerId, clean));
                return true;
            }
            return network.SendToHost(MessageType.ChatMessage, ChatMessageCodec.Encode(0, clean));
        }
        private readonly DamageRequestRateLimiter chatRelayRateLimiter = new DamageRequestRateLimiter(2f, 4f);
        internal void ReceiveNetworkChat(uint sender, byte[] payload)
        {
            if (!NetworkChatActive) return;
            ChatMessageCodec.Decode(payload, out var owner, out var text);
            if (network.IsHost)
            {
                if (sender == network.LocalPlayerId || !network.Players.ContainsKey(sender) ||
                    !chatRelayRateLimiter.TryAccept(sender, network.NetworkTimeSeconds)) return;
                AppendChatLine(NetworkChatName(sender), text, false);
                network.BroadcastReliable(MessageType.ChatMessage, ChatMessageCodec.Encode(sender, text));
            }
            else if (sender == 1 && owner != 0)
                AppendChatLine(NetworkChatName(owner), text, owner == network.LocalPlayerId);
        }
        private string NetworkChatName(uint playerId) =>
            network.Players.TryGetValue(playerId, out var player) && player != null && !string.IsNullOrEmpty(player.PlayerName)
                ? player.PlayerName : "PLAYER " + playerId;

        private void AppendChatLine(string name, string text, bool local)
        {
            text = text.Replace('\n', ' ').Replace('\r', ' ');
            name = (name ?? "PLAYER").Replace('\n', ' ').Replace('\r', ' ');
            if (name.Length > 40) name = name.Substring(0, 40);
            chatLines.Enqueue(new ChatLine { Text = name + ": " + text, Local = local, At = Time.unscaledTime });
            chatHistoryDirty = true; chatScroll = 1f;
            while (chatLines.Count > 100) chatLines.Dequeue();
        }
        private void UpdateChat()
        {
            EnsureChatConfig();
            CaptureChatBinding();
            if (chatSource != steamLobbies)
            {
                if (chatSource != null) chatSource.ChatReceived -= ReceiveChatLine;
                chatSource = steamLobbies;
                if (chatSource != null) chatSource.ChatReceived += ReceiveChatLine;
                chatLines.Clear();
            }
            if (!ChatAvailable) { CloseChatInput(); chatDraft = ""; chatLines.Clear(); return; }
            if (!chatTyping && !showPanel && !loadingOverlayInputActive && !chatRebinding && chatBoundFrame != Time.frameCount && Input.GetKeyDown(chatKeyConfig.Value)) {
                var manager = GameStateManager.Instance;
                chatPlayerLock = manager != null && manager.PlayerInputLocked;
                chatCameraLock = manager != null && manager.CameraLocked;
                chatCursorLock = manager != null && manager.CursorLocked;
                chatCursorMode = Cursor.lockState; chatCursorVisible = Cursor.visible;
                chatTyping = true;
                return;
            }
            if (chatTyping)
            {
                EnforceMultiplayerPanelInputStatePatch.Apply(GameStateManager.Instance);
                UpdateChatScroll();
                if (Input.GetKeyDown(KeyCode.Escape)) { CloseChatInput(); chatDraft = ""; return; }
                if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
                {
                    if (string.IsNullOrWhiteSpace(chatDraft) || (Time.unscaledTime >= chatNextSend && (TrySlashCommand(chatDraft.Trim()) || SendRoomChat(chatDraft.Trim()))))
                    { chatNextSend = Time.unscaledTime + .75f; CloseChatInput(); chatDraft = ""; }
                    return;
                }
                foreach (char ch in Input.inputString)
                {
                    if (ch == '\b') { if (chatDraft.Length > 0) chatDraft = chatDraft.Substring(0, chatDraft.Length - 1); }
                    else if (!char.IsControl(ch) && chatDraft.Length < 240) chatDraft += ch;
                }
            }
        }
        private RectTransform chatHud, chatAnimatedPanel;
        private CanvasGroup chatAnimationGroup;
        private float chatReveal;
        private const float ChatDisplaySeconds = 2.8f;
        private void AnimateChat(bool wanted)
        {
            chatReveal = Mathf.MoveTowards(chatReveal, wanted ? 1f : 0f, Time.unscaledDeltaTime / (wanted ? .14f : .11f));
            float snap = 1f - Mathf.Pow(1f - chatReveal, 3);
            chatAnimatedPanel.localScale = new Vector3(Mathf.Lerp(.97f,1f,snap), Mathf.Lerp(.035f,1f,snap),1);
            chatAnimatedPanel.anchoredPosition = new Vector2(40 - (1-snap)*18,208);
            chatAnimationGroup.alpha = Mathf.Clamp01(chatReveal * 3);
            chatHud.gameObject.SetActive(chatReveal > 0);
        }
        private TMP_Text chatHistory;
        private RectTransform chatInput;
        private TMP_Text chatDraftLabel, chatPlaceholder;
        private RectTransform chatViewport, chatScrollTrack, chatScrollHandle;
        private float chatScroll = 1f;
        private bool chatHistoryDirty = true, chatDraggingScroll;
        private const float ChatTextWidth = 590f;
        private void UpdateChatScroll()
        {
            if (!chatTyping || chatViewport == null) return;
            float overflow = Mathf.Max(0, chatHistory.rectTransform.sizeDelta.y - chatViewport.rect.height);
            if (overflow <= 0) { chatScroll = 1; return; }
            Vector2 point;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(chatScrollTrack, Input.mousePosition, null, out point);
            if (Input.GetMouseButtonDown(0) && chatScrollTrack.rect.Contains(point)) chatDraggingScroll = true;
            if (!Input.GetMouseButton(0)) chatDraggingScroll = false;
            if (chatDraggingScroll) chatScroll = Mathf.Clamp01(1f - point.y / chatScrollTrack.rect.height);
            else if (Mathf.Abs(Input.mouseScrollDelta.y) > 0) chatScroll = Mathf.Clamp01(chatScroll - Input.mouseScrollDelta.y * 60f / overflow);
        }
        private float nextChatHudSearch;
        private void EnsureChatHud()
        {
            if (chatHud != null || Time.unscaledTime < nextChatHudSearch) return;
            nextChatHudSearch = Time.unscaledTime + 1;
            // The game's own pixel font on a screen-scaled transparent canvas.
            var font = nativeInfoFont != null ? nativeInfoFont : terminalFont;
            var source = font != null ? null : Resources.FindObjectsOfTypeAll<TMP_Text>().FirstOrDefault(t => t != null && t.gameObject.scene.IsValid() && t.gameObject.activeInHierarchy &&
                t.GetComponentsInParent<Transform>(true).Any(x => x.name.IndexOf("hud", StringComparison.OrdinalIgnoreCase) >= 0) && t.font != null);
            if (font == null && source == null) return;
            if (font == null) font = source.font;
            var overlay = new GameObject("Bloodlink chat overlay", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            var overlayCanvas = overlay.GetComponent<Canvas>(); overlayCanvas.renderMode = RenderMode.ScreenSpaceOverlay; overlayCanvas.sortingOrder = 100;
            var scaler = overlay.GetComponent<CanvasScaler>(); scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; scaler.referenceResolution = new Vector2(1920,1080); scaler.matchWidthOrHeight = .5f;
            chatHud = overlay.GetComponent<RectTransform>();
            var panel = ChatRect(chatHud, "Terminal chat", new Vector2(40, 208), new Vector2(650, 360));
            chatAnimatedPanel = panel;
            chatAnimationGroup = panel.gameObject.AddComponent<CanvasGroup>();
            chatAnimationGroup.blocksRaycasts = false; chatAnimationGroup.interactable = false; chatAnimationGroup.alpha = 0;
            ChatFrame(panel, new Color(.075f,.105f,.135f,.82f), new Color(.83f,.88f,.91f,.85f), 2, 9);
            chatViewport = ChatRect(panel, "History viewport", new Vector2(14, 53), new Vector2(ChatTextWidth, 292));
            chatViewport.gameObject.AddComponent<RectMask2D>();
            chatHistory = MakeChatText(chatViewport, "Messages", font, Vector2.zero, new Vector2(ChatTextWidth, 292));
            chatHistory.alignment = TextAlignmentOptions.TopLeft;
            chatHistory.rectTransform.pivot = new Vector2(0,1);
            chatHistory.rectTransform.anchorMin = chatHistory.rectTransform.anchorMax = new Vector2(0,1);
            chatHistory.fontSize = 23; chatHistory.lineSpacing = 2;
            chatScrollTrack = ChatRect(panel, "Scroll rail", new Vector2(616, 52), new Vector2(22, 294));
            ChatFrame(chatScrollTrack, new Color(.015f,.02f,.025f,.95f), new Color(.9f,.92f,.94f,.95f), 2, 7);
            chatScrollHandle = ChatRect(chatScrollTrack, "Scroll handle", new Vector2(4,4), new Vector2(14,42));
            ChatFrame(chatScrollHandle, Color.white, Color.white, 0, 3);
            chatInput = ChatRect(panel, "Write message", new Vector2(10,9), new Vector2(598,34));
            ChatFrame(chatInput, new Color(.015f,.02f,.025f,.92f), new Color(.85f,.89f,.92f,.9f), 2, 7);
            chatDraftLabel = MakeChatText(chatInput, "Draft", font, new Vector2(10,5), new Vector2(578,25));
            chatPlaceholder = MakeChatText(chatInput, "Hint", font, new Vector2(10,5), new Vector2(578,25));
            chatDraftLabel.fontSize = chatPlaceholder.fontSize = 20;
            chatDraftLabel.enableWordWrapping = false; chatDraftLabel.overflowMode = TextOverflowModes.Overflow;
            chatPlaceholder.color = new Color(.72f,.77f,.81f,.9f);
            chatHistoryDirty = true;
        }
        private RectTransform ChatRect(Transform parent, string name, Vector2 position, Vector2 size)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>(); rect.SetParent(parent,false);
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.zero; rect.anchoredPosition = position; rect.sizeDelta = size; return rect;
        }
        private void ChatFrame(RectTransform rect, Color fill, Color border, float thickness, float corner)
        {
            var frame = rect.gameObject.AddComponent<ULTRAKILL.Bloodlink.UI.BloodlinkChatFrame>();
            frame.Fill = fill; frame.Border = border; frame.Thickness = thickness; frame.Corner = corner; frame.raycastTarget = false;
        }
        private TMP_Text MakeChatText(Transform parent, string name, TMP_FontAsset font, Vector2 position, Vector2 size)
        {
            var label = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
            label.transform.SetParent(parent, false); var rect = label.rectTransform; rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.zero; rect.anchoredPosition = position; rect.sizeDelta = size;
            label.font = font; label.fontSize = 26; label.color = Color.white; label.richText = false; label.raycastTarget = false; label.enableWordWrapping = true;
            return label;
        }
        private static string ChatEscape(string text) => text.Replace("<", "\uFF1C").Replace(">", "\uFF1E");
        private readonly System.Text.StringBuilder chatBuilder = new System.Text.StringBuilder(512);
        private int chatShownLines = -1; private bool chatShownTyping;
        private string chatMeasuredDraft, chatTail = "";
        private void HideChat() { if (chatHud != null && chatHud.gameObject.activeSelf) { chatReveal = 0; chatHud.gameObject.SetActive(false); } }
        private void UpdateChatHud()
        {
            bool available = ChatAvailable && !showPanel && !loadingOverlayInputActive;
            if (!available) { HideChat(); return; }
            EnsureChatHud();
            if (chatHud == null) return;
            // Lines are queued in time order: the recent ones are at the end.
            int recent = 0; float now = Time.unscaledTime;
            foreach (var line in chatLines) if (now - line.At <= ChatDisplaySeconds) recent++;
            bool wanted = chatTyping || recent > 0;
            AnimateChat(wanted);
            if (chatReveal <= 0) return;
            // Keep the last rendered text intact while the panel folds closed.
            int shown = chatTyping ? chatLines.Count : recent;
            if (wanted && (chatHistoryDirty || shown != chatShownLines || chatTyping != chatShownTyping))
            {
                chatHistoryDirty = false; chatShownLines = shown; chatShownTyping = chatTyping;
                chatBuilder.Clear(); int skip = chatLines.Count - shown;
                foreach (var line in chatLines)
                {
                    if (skip-- > 0) continue;
                    if (chatBuilder.Length > 0) chatBuilder.Append('\n');
                    chatBuilder.Append(line.System ? "<color=#FF0000>" : line.Local ? "<color=#FFFFFF>" : "<color=#FF801F>").Append(ChatEscape(line.Text)).Append("</color>");
                }
                var history = chatBuilder.ToString();
                chatHistory.richText = true; chatHistory.text = history;
                chatHistory.rectTransform.sizeDelta = new Vector2(ChatTextWidth, Mathf.Max(chatViewport.rect.height, chatHistory.GetPreferredValues(history, ChatTextWidth, 0).y + 4));
            }
            float overflow = Mathf.Max(0, chatHistory.rectTransform.sizeDelta.y - chatViewport.rect.height);
            chatHistory.rectTransform.anchoredPosition = new Vector2(0, overflow * chatScroll);
            float trackHeight = chatScrollTrack.rect.height;
            float handleHeight = Mathf.Clamp(trackHeight * chatViewport.rect.height / chatHistory.rectTransform.sizeDelta.y, 32, trackHeight - 8);
            chatScrollHandle.sizeDelta = new Vector2(14,handleHeight);
            chatScrollHandle.anchoredPosition = new Vector2(4,4 + (trackHeight - 8 - handleHeight) * (1-chatScroll));
            var hint = chatTyping ? (languageConfig != null && languageConfig.Value == "pt-BR" ? "ESCREVA AQUI..." : "WRITE HERE...") : "[" + chatKeyConfig.Value.ToString().ToUpperInvariant() + "]  CHAT";
            if (chatPlaceholder.text != hint) chatPlaceholder.text = hint;
            chatPlaceholder.gameObject.SetActive(!chatTyping || chatDraft.Length == 0);
            chatDraftLabel.gameObject.SetActive(chatTyping && chatDraft.Length != 0);
            if (chatTyping && chatDraft.Length != 0)
            {
                if (chatMeasuredDraft != chatDraft)
                {
                    chatMeasuredDraft = chatTail = chatDraft;
                    while (chatTail.Length > 1 && chatDraftLabel.GetPreferredValues(chatTail + "_", 10000, 0).x > 578) chatTail = chatTail.Substring(1);
                }
                string caret = Mathf.FloorToInt(Time.unscaledTime * 2) % 2 == 0 ? chatTail + "_" : chatTail;
                if (chatDraftLabel.text != caret) chatDraftLabel.text = caret;
            }
        }
    }
}
