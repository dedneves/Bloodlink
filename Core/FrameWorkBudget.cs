using System;
using System.Diagnostics;
namespace ULTRAKILL.Bloodlink.Core
{
    internal readonly struct FrameWorkBudget
    {
        private readonly long started,ticks;
        private readonly int minimum;
        internal FrameWorkBudget(long started,long ticks,int minimum)
        {this.started=started;this.ticks=Math.Max(0,ticks);this.minimum=Math.Max(1,minimum);}
        internal static FrameWorkBudget Start(double milliseconds,int minimum)
            =>new FrameWorkBudget(Stopwatch.GetTimestamp(),(long)(Stopwatch.Frequency*milliseconds/1000d),minimum);
        internal bool Allows(int completed)=>Allows(completed,Stopwatch.GetTimestamp());
        internal bool Allows(int completed,long now)=>completed<minimum||now-started<ticks;
    }
}
