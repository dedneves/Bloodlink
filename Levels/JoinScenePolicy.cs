namespace ULTRAKILL.Bloodlink.Levels
{
    public enum JoinSceneAction { Ignore, CompleteBarrier, ResyncExisting, DeferLoad, Load }
    public static class JoinScenePolicy
    {
        public static JoinSceneAction Resolve(bool mainMenu, bool targetLoaded, bool matchingBarrier, bool pendingLoad)
        {
            if (matchingBarrier) return JoinSceneAction.CompleteBarrier;
            if (targetLoaded) return mainMenu ? JoinSceneAction.Ignore : JoinSceneAction.ResyncExisting;
            return pendingLoad ? JoinSceneAction.DeferLoad : JoinSceneAction.Load;
        }
    }
}
