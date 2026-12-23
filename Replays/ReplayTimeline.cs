using System;
using System.Collections.Generic;
namespace ULTRAKILL.Bloodlink.Replays
{
    internal static class ReplayTimeline
    {
        internal static int Locate(IReadOnlyList<float> durations,float time,out float local)
        {
            if(durations==null||durations.Count==0)throw new ArgumentException("No replay segments.");
            if(float.IsNaN(time)||float.IsInfinity(time))throw new ArgumentOutOfRangeException(nameof(time));
            float remaining=Math.Max(0,time);
            for(int i=0;i<durations.Count;i++)
            {
                float duration=durations[i];if(float.IsNaN(duration)||float.IsInfinity(duration)||duration<0)throw new ArgumentException("Invalid segment duration.");
                if(remaining<duration||i==durations.Count-1){local=Math.Min(remaining,duration);return i;}remaining-=duration;
            }
            throw new InvalidOperationException();
        }
    }
}
