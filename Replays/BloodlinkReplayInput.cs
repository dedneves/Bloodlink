using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ULTRAKILL.Bloodlink.Core
{
    public sealed partial class BloodlinkPlugin
    {
        private int replayIgnoreMouseUntil;
        private static bool ReplayPressed(Key key, KeyCode fallback) => Keyboard.current != null ? Keyboard.current[key].wasPressedThisFrame : Input.GetKeyDown(fallback);
        private static bool ReplayHeld(Key key, KeyCode fallback) => Keyboard.current != null ? Keyboard.current[key].isPressed : Input.GetKey(fallback);
        private bool replayTimelineDragging;
        private int replayTimelineControl;
        private int replayPointerDownFrame = -1, replayPointerUpFrame = -1, replayPointerHotControl, replayPointerClickConsumedFrame = -1;
        private Vector2 replayPointerInPanel;
        private Rect replayControlsArea;

        private void CaptureReplayPointerInput()
        {
            var mouse = Mouse.current;
            if (mouse == null) return;
            var screen = mouse.position.ReadValue();
            replayPointerInPanel = new Vector2(screen.x - replayControlsArea.x,
                Screen.height - screen.y - replayControlsArea.y);
            if (mouse.leftButton.wasPressedThisFrame) replayPointerDownFrame = Time.frameCount;
            if (mouse.leftButton.wasReleasedThisFrame) replayPointerUpFrame = Time.frameCount;
        }

        private bool ReplayControlButton(string label)
        {
            var content = new GUIContent(label);
            var style = GUI.skin.button;
            var rect = GUILayoutUtility.GetRect(content, style, GUILayout.ExpandWidth(true), GUILayout.Height(30f));
            int id = GUIUtility.GetControlID(FocusType.Passive, rect);
            bool hovered = rect.Contains(replayPointerInPanel);
            bool clicked = false;
            bool pointerAvailable = Mouse.current != null;
            if (!pointerAvailable) return GUI.Button(rect, content, style);
            bool repaint = Event.current != null && Event.current.type == EventType.Repaint;
            if (repaint && replayPointerDownFrame == Time.frameCount && replayPointerHotControl == 0 && hovered)
            {
                replayPointerHotControl = id;
            }
            if (repaint && replayPointerUpFrame == Time.frameCount && replayPointerHotControl == id && replayPointerClickConsumedFrame != Time.frameCount)
            {
                clicked = hovered;
                replayPointerHotControl = 0;
                replayPointerClickConsumedFrame = Time.frameCount;
            }
            bool held = replayPointerHotControl == id && pointerAvailable && Mouse.current.leftButton.isPressed;
            style.Draw(rect, content, held, false, hovered, false);
            return clicked;
        }

        private void ReplayTimeline(float min, float max)
        {
            var rect = GUILayoutUtility.GetRect(GUIContent.none, GUI.skin.horizontalSlider,
                GUILayout.ExpandWidth(true), GUILayout.Height(20f));
            int id = GUIUtility.GetControlID(FocusType.Passive, rect);
            bool hovered = rect.Contains(replayPointerInPanel);
            if (Mouse.current == null)
            {
                float fallback = GUI.HorizontalSlider(rect, ReplayGlobalClock, min, max);
                if (!Mathf.Approximately(fallback, ReplayGlobalClock)) replayRequestedSeek = fallback;
                return;
            }
            bool repaint = Event.current != null && Event.current.type == EventType.Repaint;
            if (repaint && replayPointerDownFrame == Time.frameCount && replayPointerHotControl == 0 && hovered)
            {
                replayTimelineDragging = true;
                replayTimelineControl = id;
                replayPointerHotControl = id;
            }
            if (repaint && replayTimelineDragging && replayTimelineControl == id && Mouse.current != null && Mouse.current.leftButton.isPressed)
            {
                SetReplayTimelineFromPointer(rect, min, max, replayPointerInPanel.x);
            }
            if (repaint && replayTimelineDragging && replayTimelineControl == id && replayPointerUpFrame == Time.frameCount)
            {
                SetReplayTimelineFromPointer(rect, min, max, replayPointerInPanel.x);
                replayTimelineDragging = false;
                replayTimelineControl = 0;
                replayPointerHotControl = 0;
                replayPointerClickConsumedFrame = Time.frameCount;
            }

            float normalized = max > min ? Mathf.Clamp01((ReplayGlobalClock - min) / (max - min)) : 0f;
            GUI.skin.horizontalSlider.Draw(rect, GUIContent.none, id, false);
            float thumbWidth = Mathf.Max(14f, GUI.skin.horizontalSliderThumb.fixedWidth);
            float x = rect.x + normalized * Mathf.Max(0f, rect.width - thumbWidth);
            var thumb = new Rect(x, rect.y, thumbWidth, rect.height);
            GUI.skin.horizontalSliderThumb.Draw(thumb, GUIContent.none, replayTimelineDragging && replayTimelineControl == id, false, hovered, false);
        }

        private void SetReplayTimelineFromPointer(Rect rect, float min, float max, float pointerX)
        {
            if (max <= min || rect.width <= 0f) return;
            float thumbWidth = Mathf.Max(14f, GUI.skin.horizontalSliderThumb.fixedWidth);
            float normalized = Mathf.Clamp01((pointerX - rect.x - thumbWidth * .5f) / Mathf.Max(1f, rect.width - thumbWidth));
            replayRequestedSeek = Mathf.Lerp(min, max, normalized);
        }
        private void SetReplayCameraMode(int player)
        {
            replayPov = player; replayMouse = player >= 0; replayCameraVelocity = Vector3.zero;
            if (replayCamera != null) replayFreeAngles = replayCamera.transform.eulerAngles;
            replayIgnoreMouseUntil = Time.frameCount + 1;
            ResetReplayPovViewmodelPose();
            if(replayPovViewmodel!=null)replayPovViewmodel.SetActive(false);
            if(player<0){foreach(var root in replayHudRoots)if(root!=null)root.SetActive(false);if(replayPovIdentityCanvas!=null)replayPovIdentityCanvas.gameObject.SetActive(false);}
            Cursor.lockState=replayMouse?CursorLockMode.None:CursorLockMode.Locked;Cursor.visible=replayMouse;
            Logger.LogInfo(player < 0 ? "Replay camera: free camera selected." : "Replay camera: POV player " + player + " selected.");
        }
        private void CycleReplayPov()
        {
            var players = replayA?.players;
            if (players == null || players.Length == 0) return;
            int selected = Array.FindIndex(players, player => unchecked((int)player.PlayerId) == replayPov);
            SetReplayCameraMode(unchecked((int)players[(selected + 1) % players.Length].PlayerId));
        }
        private void ReadReplayControls()
        {
            if (ReplayPressed(Key.F10, KeyCode.F10)) replayHideControls = !replayHideControls;
            if (ReplayPressed(Key.Escape, KeyCode.Escape) || ReplayPressed(Key.Enter, KeyCode.Return) || ReplayPressed(Key.NumpadEnter, KeyCode.KeypadEnter))
            {
                replayMouse = !replayMouse;
                if (!replayMouse) { replayTimelineDragging = false; replayTimelineControl = 0; replayPointerHotControl = 0; }
                bloodlinkEscapeConsumedFrame = Time.frameCount; replayIgnoreMouseUntil = Time.frameCount + 1;
            }
            if (ReplayPressed(Key.Tab, KeyCode.Tab)) CycleReplayPov();
            if (ReplayPressed(Key.F, KeyCode.F)) SetReplayCameraMode(-1);
            int jump = (ReplayPressed(Key.RightArrow, KeyCode.RightArrow) ? 1 : 0) - (ReplayPressed(Key.LeftArrow, KeyCode.LeftArrow) ? 1 : 0);
            if (jump != 0) replayRequestedSeek = Mathf.Clamp(ReplayGlobalClock + jump * 5f, 0f, ReplayTotalSeconds);
            if (ReplayPressed(Key.Space, KeyCode.Space)) replayPaused = !replayPaused;
            Cursor.lockState = replayMouse ? CursorLockMode.None : CursorLockMode.Locked; Cursor.visible = replayMouse;
        }
    }
}
