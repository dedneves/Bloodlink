using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using ULTRAKILL.Bloodlink.UI;

namespace ULTRAKILL.Bloodlink.Core
{
    public sealed partial class BloodlinkPlugin
    {
        private EventSystem terminalEventSystem;
        private NativeTerminalPointerModule terminalInputModule;
        private EventSystem terminalPreviousEventSystem;
        private readonly Dictionary<EventSystem, GameObject> terminalPausedEventSystems = new Dictionary<EventSystem, GameObject>();
        private bool terminalInputLogged;
        private bool terminalInputCaptured;

        private void BuildTerminalInput()
        {
            // The Canvas is inactive here. Configure all actions before enabling
            // this EventSystem; it must not use the gameplay InputSource asset.
            var input = new GameObject("Bloodlink UI EventSystem");
            input.SetActive(false);
            input.transform.SetParent(terminalCanvas.transform, false);
            terminalEventSystem = input.AddComponent<EventSystem>();
            terminalEventSystem.sendNavigationEvents = true;
            terminalInputModule = input.AddComponent<NativeTerminalPointerModule>();
            input.SetActive(true);
        }

        private void CaptureTerminalInput()
        {
            if (terminalInputCaptured) return;
            terminalInputCaptured = true;
            terminalPreviousEventSystem = EventSystem.current;
            terminalInputLogged = false;
            foreach (var system in FindObjectsOfType<EventSystem>()) PauseTerminalForeignInput(system);
        }

        private void PauseTerminalForeignInput(EventSystem system)
        {
            if (system == null || system == terminalEventSystem || !system.enabled) return;
            if (!terminalPausedEventSystems.ContainsKey(system))
                terminalPausedEventSystems.Add(system, system.currentSelectedGameObject);
            system.enabled = false;
        }

        private void EnsureTerminalInput()
        {
            if (Levels.SceneLoadPatch.IsGameLoading || terminalEventSystem == null || terminalInputModule == null) return;
            CaptureTerminalInput();
            // A level can replace the game's EventSystem while this panel is open.
            // Keep one active input owner and restore the originals on close.
            if (EventSystem.current != terminalEventSystem)
            {
                PauseTerminalForeignInput(EventSystem.current);
                EventSystem.current = terminalEventSystem;
            }
            terminalEventSystem.enabled = true;
            terminalInputModule.enabled = true;
            terminalInputModule.FocusRoot = terminalModal != null ? terminalModal.transform : showPanel ? terminalPanel :
                terminalReadinessRoot != null && terminalReadinessRoot.activeSelf ? terminalReadinessRoot.transform : null;
            terminalInputModule.Pump();
            if (!terminalInputLogged)
            {
                terminalInputLogged = true;
                Logger.LogInfo("Native terminal input active: direct Unity pointer event delivery.");
            }
        }

        private void RestoreTerminalInput()
        {
            terminalInputCaptured = false;
            if (terminalEventSystem != null) { terminalEventSystem.SetSelectedGameObject(null);terminalEventSystem.enabled=false; }
            if (terminalInputModule != null)terminalInputModule.enabled=false;
            foreach (var pair in terminalPausedEventSystems)
            {
                if (pair.Key == null) continue;
                pair.Key.enabled = true;
                if (pair.Value != null && pair.Value.activeInHierarchy) pair.Key.SetSelectedGameObject(pair.Value);
            }
            terminalPausedEventSystems.Clear();
            if (terminalPreviousEventSystem != null && terminalPreviousEventSystem.isActiveAndEnabled)
                EventSystem.current = terminalPreviousEventSystem;
            else
            {
                foreach(var system in FindObjectsOfType<EventSystem>())if(system!=terminalEventSystem&&system.isActiveAndEnabled){EventSystem.current=system;break;}
            }
            terminalPreviousEventSystem = null;
        }
    }
}
