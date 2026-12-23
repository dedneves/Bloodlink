using UnityEngine;
namespace ULTRAKILL.Bloodlink.Core
{
    public sealed partial class BloodlinkPlugin
    {
        private int inputRestoreFrame=-1,bloodlinkEscapeConsumedFrame=-1;
        private bool nativeResumeRequested;
        private OptionsManager nativeResumeSource;
        private void RequestGameplayInputRestore(){inputRestoreFrame=Time.frameCount+1;}
        private void RepairGameplayInputAfterMenu()
        {
            if (cinemaCamera != null || replayActive || replayLoading) return;
            if(inputRestoreFrame<0||Time.frameCount<inputRestoreFrame)return;
            OptionsManager options=nativeResumeSource;
            if(options==null)MonoSingleton<OptionsManager>.TryGetInstance(out options);
            if(!UI.NativePauseRoutingPolicy.CanResume(showPanel||loadingOverlayInputActive||chatTyping,
                options!=null&&options.paused,options!=null&&options.frozen,options!=null&&options.mainMenu,
                Levels.SceneLoadPatch.IsGameLoading||Levels.SceneLoadPatch.IsTransitionInProgress))return;
            inputRestoreFrame=-1;
            if(terminalCanvas==null||!terminalCanvas.activeSelf)RestoreTerminalInput();
            EnforceMultiplayerPanelInputStatePatch.Restore(GameStateManager.Instance,false,false,true);
            // F7/chat closure must not rewrite native game-state or time values.
            if(!nativeResumeRequested)return;
            nativeResumeRequested=false;nativeResumeSource=null;
            // Rebind the world and HUD MRT destinations once, after native pause
            // has closed. Do not change camera clear flags or allocate textures.
            bool renderTargetsRestored=RestoreNativeRenderTargets();
            var manager=GameStateManager.Instance;if(manager==null)return;
            if(manager.IsStateActive("pause")&&(options==null||options.pauseMenu==null||!options.pauseMenu.activeInHierarchy))manager.PopState("pause");
            manager.PlayerInputLocked=false;manager.CameraLocked=false;manager.CursorLocked=true;manager.EvaluateState();
            if(localPlayer==null||localPlayer.dead||!localPlayer.activated||localPlayer.levelOver)return;
            if(!manager.PlayerInputLocked)
            {
                InputManager input;
                if(MonoSingleton<InputManager>.TryGetInstance(out input)&&input.InputSource!=null)input.InputSource.Enable();
                localPlayer.enabled=true;
            }
            if(!manager.CameraLocked&&localPlayer.cc!=null)localPlayer.cc.activated=true;
            TimeController time;
            if(Time.timeScale<=0 && !manager.PlayerInputLocked && MonoSingleton<TimeController>.TryGetInstance(out time)&&time.controlTimeScale&&time.currentStop<=0)
            {
                var expected=time.timeScale*time.timeScaleModifier;
                if(expected>0&&!float.IsNaN(expected)&&!float.IsInfinity(expected))Time.timeScale=expected;
            }
            Cursor.lockState=manager.CursorLocked?CursorLockMode.Locked:CursorLockMode.None;Cursor.visible=!manager.CursorLocked;
            Logger.LogInfo("Native pause resumed: paused="+(options!=null&&options.paused)+", time="+Time.timeScale+", playerLock="+manager.PlayerInputLocked+", cameraLock="+manager.CameraLocked+", renderTargets="+renderTargetsRestored+".");
        }
    }
}
