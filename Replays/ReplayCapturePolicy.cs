using System;
namespace ULTRAKILL.Bloodlink.Replays
{
    internal static class ReplayCapturePolicy
    {
        internal const string CyberGrind="Endless", Sandbox="uk_construct";
        internal static bool IsPlayableScene(string scene)=>!string.IsNullOrEmpty(scene)&&(scene.StartsWith("Level ",StringComparison.OrdinalIgnoreCase)||
            string.Equals(scene,CyberGrind,StringComparison.OrdinalIgnoreCase)||string.Equals(scene,Sandbox,StringComparison.OrdinalIgnoreCase));
        // The results are part of the level, but a party that waits on them must
        // not grow the file forever.
        internal const float ResultsSeconds=12f, SettleSeconds=.5f;
        // The assist that slows the game down also delays the results.
        internal static bool RecordsPlayer(bool levelOver,float levelOverFor,bool recording,float gameSpeed=1f)=>!levelOver||(recording&&levelOverFor<ResultsSeconds/Math.Max(.2f,Math.Min(1f,gameSpeed)));
        internal static bool CanCapture(bool enabled,bool connected,bool snapshotsReady,bool hasPlayer,bool blocked,bool pendingScene,string scene)=>
            enabled&&connected&&snapshotsReady&&hasPlayer&&!blocked&&!pendingScene&&IsPlayableScene(scene);
    }
}
