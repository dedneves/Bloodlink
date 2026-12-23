namespace ULTRAKILL.Bloodlink.UI
{
    internal static class NativePauseRoutingPolicy
    {
        internal static bool AllowNativeUpdate(bool mainMenu,bool bloodlinkOwnsInput,int consumedFrame,int frame)=>
            mainMenu||(!bloodlinkOwnsInput&&consumedFrame!=frame);
        internal static bool CanResume(bool bloodlinkOwnsInput,bool paused,bool frozen,bool mainMenu,bool loading)=>
            !bloodlinkOwnsInput&&!paused&&!frozen&&!mainMenu&&!loading;
    }
}
