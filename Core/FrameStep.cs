using System;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Core
{
    // One subsystem of the per-frame update. An exception stays inside its own step:
    // before this, a single bad object state skipped every system after it in that
    // frame (mechanisms, rooms, trams, damage...), on host and client alike.
    internal sealed class FrameStep
    {
        private readonly string name;
        private readonly PerformanceStage stage;
        private readonly Action run;
        private float nextReportAt;
        private int suppressed;

        internal FrameStep(string name, PerformanceStage stage, Action run) { this.name = name; this.stage = stage; this.run = run; }

        internal void Run(Action<string> report)
        {
            try { using (PerformanceTrace.Measure(stage)) run(); }
            catch (Exception error)
            {
                if (Time.unscaledTime < nextReportAt) { suppressed++; return; }
                nextReportAt = Time.unscaledTime + 10f;
                report("Subsystem '" + name + "' failed this frame; the others continue" +
                    (suppressed > 0 ? " (" + suppressed + " repeats since the last report)" : "") + ": " + error);
                suppressed = 0;
            }
        }
    }
}
