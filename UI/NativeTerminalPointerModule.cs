using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace ULTRAKILL.Bloodlink.UI
{
    internal sealed class NativeTerminalPointerModule : PointerInputModule
    {
        private const float RepeatDelay = .4f, RepeatInterval = .09f;
        private readonly PointerClickLatch<GameObject> click = new PointerClickLatch<GameObject>();
        private int lastFrame = -1;
        private bool cancel;
        private Vector2Int heldDirection;
        private float nextRepeat;
        internal GameObject LastHit { get; private set; }
        internal int DeliveredClicks { get; private set; }
        // Where keys and controllers land when nothing is selected yet.
        internal Transform FocusRoot { get; set; }
        internal bool NavigatedByKeys { get; private set; }
        internal bool ConsumeCancel() { var value = cancel; cancel = false; return value; }
        public override bool IsModuleSupported() => true;
        public override bool ShouldActivateModule() => isActiveAndEnabled;
        // The plugin pumps this module after the game's input updates, where the
        // cursor is unlocked. EventSystem's earlier Update must not duplicate it.
        public override void Process() { }
        internal void Pump()
        {
            if (!isActiveAndEnabled || eventSystem == null || lastFrame == Time.frameCount) return;
            lastFrame = Time.frameCount; cancel = false;
            Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
            var typing = IsTyping(eventSystem.currentSelectedGameObject);
            var selected = GetBaseEventData();
            if (eventSystem.currentSelectedGameObject != null)
                ExecuteEvents.Execute(eventSystem.currentSelectedGameObject, selected, ExecuteEvents.updateSelectedHandler);
            ProcessKeys(typing || selected.used);
            if (!isActiveAndEnabled) return;
            var mouse = Mouse.current;
            if (mouse == null) return;
            GetPointerData(-1, out var pointer, true);
            var previous = pointer.position;
            pointer.Reset(); pointer.button = PointerEventData.InputButton.Left;
            pointer.position = mouse.position.ReadValue(); pointer.delta = pointer.position - previous;
            if (pointer.delta.sqrMagnitude > 4f) NavigatedByKeys = false;
            pointer.scrollDelta = mouse.scroll.ReadValue() / 120f;
            eventSystem.RaycastAll(pointer, m_RaycastResultCache);
            pointer.pointerCurrentRaycast = FindFirstRaycast(m_RaycastResultCache);
            m_RaycastResultCache.Clear();
            LastHit = pointer.pointerCurrentRaycast.gameObject;
            HandlePointerExitAndEnter(pointer, LastHit);
            if (pointer.scrollDelta.sqrMagnitude > 0f) ExecuteEvents.ExecuteHierarchy(LastHit, pointer, ExecuteEvents.scrollHandler);
            if (!isActiveAndEnabled || !click.Observe(mouse.leftButton.isPressed)) return;
            if (mouse.leftButton.wasPressedThisFrame)
            {
                NavigatedByKeys = false;
                pointer.eligibleForClick = true; pointer.dragging = false; pointer.useDragThreshold = true;
                pointer.pressPosition = pointer.position; pointer.pointerPressRaycast = pointer.pointerCurrentRaycast;
                // Same as the stock module: pressing elsewhere leaves the old control.
                DeselectIfSelectionChanged(LastHit, pointer);
                var pressed = ExecuteEvents.ExecuteHierarchy(LastHit, pointer, ExecuteEvents.pointerDownHandler);
                if (pressed == null) pressed = ExecuteEvents.GetEventHandler<IPointerClickHandler>(LastHit);
                pointer.clickCount = pointer.lastPress == pressed && Time.unscaledTime - pointer.clickTime < 0.3f ? pointer.clickCount + 1 : 1;
                pointer.clickTime = Time.unscaledTime;
                pointer.pointerPress = pressed; pointer.rawPointerPress = LastHit;
                click.Press(pressed);
                pointer.pointerDrag = ExecuteEvents.GetEventHandler<IDragHandler>(LastHit);
                if (pointer.pointerDrag != null) ExecuteEvents.Execute(pointer.pointerDrag, pointer, ExecuteEvents.initializePotentialDrag);
            }
            ProcessDrag(pointer);
            if (mouse.leftButton.wasReleasedThisFrame)
            {
                ExecuteEvents.Execute(pointer.pointerPress, pointer, ExecuteEvents.pointerUpHandler);
                var target = ExecuteEvents.GetEventHandler<IPointerClickHandler>(LastHit);
                var clicked = click.Release(target, pointer.eligibleForClick);
                if (clicked != null) { DeliveredClicks++; ExecuteEvents.Execute(clicked, pointer, ExecuteEvents.pointerClickHandler); }
                else if (pointer.dragging) ExecuteEvents.ExecuteHierarchy(LastHit, pointer, ExecuteEvents.dropHandler);
                if (pointer.dragging) ExecuteEvents.Execute(pointer.pointerDrag, pointer, ExecuteEvents.endDragHandler);
                pointer.eligibleForClick = false; pointer.pointerPress = null; pointer.rawPointerPress = null;
                pointer.dragging = false; pointer.pointerDrag = null;
            }
        }
        private static bool IsTyping(GameObject target) => target != null && target.TryGetComponent<TMPro.TMP_InputField>(out var field) && field.isFocused;

        private void ProcessKeys(bool typing)
        {
            var keyboard = Keyboard.current; var pad = Gamepad.current;
            var back = keyboard != null && keyboard.escapeKey.wasPressedThisFrame;
            var submit = false;
            var direction = Vector2Int.zero;
            // Letters, arrows and Escape belong to the text field while it is edited.
            if (keyboard != null && !typing)
            {
                direction.x = (keyboard.rightArrowKey.isPressed ? 1 : 0) - (keyboard.leftArrowKey.isPressed ? 1 : 0);
                direction.y = (keyboard.upArrowKey.isPressed ? 1 : 0) - (keyboard.downArrowKey.isPressed ? 1 : 0);
                submit = keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame || keyboard.spaceKey.wasPressedThisFrame;
            }
            if (typing) back = false;
            if (pad != null)
            {
                var stick = pad.leftStick.ReadValue(); var cross = pad.dpad.ReadValue();
                if (direction.x == 0) direction.x = cross.x > .5f || stick.x > .6f ? 1 : cross.x < -.5f || stick.x < -.6f ? -1 : 0;
                if (direction.y == 0) direction.y = cross.y > .5f || stick.y > .6f ? 1 : cross.y < -.5f || stick.y < -.6f ? -1 : 0;
                submit |= pad.buttonSouth.wasPressedThisFrame;
                back |= pad.buttonEast.wasPressedThisFrame;
            }
            cancel = back;
            // One axis at a time, so a diagonal stick does not change a slider while moving down a list.
            if (direction.y != 0) direction.x = 0;
            var move = false;
            if (direction == Vector2Int.zero) heldDirection = direction;
            else if (direction != heldDirection) { heldDirection = direction; nextRepeat = Time.unscaledTime + RepeatDelay; move = true; }
            else if (Time.unscaledTime >= nextRepeat) { nextRepeat = Time.unscaledTime + RepeatInterval; move = true; }
            if (!move && !submit) return;
            NavigatedByKeys = true;
            var current = eventSystem.currentSelectedGameObject;
            if (current == null || !current.activeInHierarchy)
            {
                var first = FirstControl();
                if (first == null) return;
                eventSystem.SetSelectedGameObject(first);
                return;
            }
            if (move) ExecuteEvents.Execute(current, GetAxisEventData(direction.x, direction.y, 0.5f), ExecuteEvents.moveHandler);
            if (submit) ExecuteEvents.Execute(current, GetBaseEventData(), ExecuteEvents.submitHandler);
        }
        private GameObject FirstControl()
        {
            if (FocusRoot == null) return null;
            foreach (var control in FocusRoot.GetComponentsInChildren<Selectable>(false))
                if (control.IsInteractable() && control.navigation.mode != Navigation.Mode.None && !(control is Scrollbar)) return control.gameObject;
            return null;
        }
        protected override void OnDisable()
        {
            ClearSelection(); click.Reset(); lastFrame = -1; LastHit = null; cancel = false; heldDirection = Vector2Int.zero;
            base.OnDisable();
        }
    }
}
