using System;
using UnityEngine;
namespace ULTRAKILL.Bloodlink.Core
{
    public sealed partial class BloodlinkPlugin
    {
        private BepInEx.Configuration.ConfigEntry<int> replayCaptureRate;
        private void EnsureReplayConfiguration()
        {
            if(replayRecordingEnabled!=null)return;
            replayRecordingEnabled=Config.Bind("Replay","RecordOnlineSessions",false,"Optional lightweight recording. Disabled by default to keep online gameplay independent of capture.");
            replayDetailedCapture=Config.Bind("Replay","DetailedVisualCapture",false,"Experimental expensive particle/mesh capture. Keep disabled for normal play.");
            replayCaptureRate=Config.Bind("Replay","CaptureRate",20,new BepInEx.Configuration.ConfigDescription("World samples per second (players and cameras are always sampled at 60 Hz).",new BepInEx.Configuration.AcceptableValueRange<int>(10,30)));
            var nativeCameraMigration=Config.Bind("Replay","NativeCamera0149Applied",false,"Reset legacy auto-record options once when migrating to the native-camera viewer.");
            if(!nativeCameraMigration.Value){replayRecordingEnabled.Value=false;replayDetailedCapture.Value=false;nativeCameraMigration.Value=true;}
            var migrated=Config.Bind("Replay","PerformanceFix0127Applied",false,"One-time migration after the old recorder performance regression.");
            if(!migrated.Value){replayRecordingEnabled.Value=false;replayDetailedCapture.Value=false;migrated.Value=true;Config.Save();}
        }
        private static bool IsReplayCampaignScene(string scene)
        => ULTRAKILL.Bloodlink.Replays.ReplayCapturePolicy.IsPlayableScene(scene);
        private bool ReplayCameraIsReady()
        {
            var active=UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if(!active.IsValid()||!active.isLoaded)return false;
            var player=FindObjectOfType<NewMovement>();return player!=null&&player.gameObject.scene==active&&player.cc!=null&&player.cc.cam!=null;
        }
    }
}

