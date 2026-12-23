using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine.LowLevel;

namespace ULTRAKILL.Bloodlink.Core
{
    // Times the engine's own passes over every script, the physics simulation and the
    // enemies' navigation. "Physics" in the report is all of a frame's fixed steps in
    // one number; these say which part of them was slow.
    internal static class EngineLoopTrace
    {
        private struct Marker { }
        private static bool installed;
        private static readonly long[] started = new long[(int)PerformanceStage.Count];

        internal static void Install(Action<string> report)
        {
            if (installed) return;
            installed = true;
            try
            {
                var loop = PlayerLoop.GetCurrentPlayerLoop();
                int found = 0;
                for (int i = 0; loop.subSystemList != null && i < loop.subSystemList.Length; i++)
                    if (loop.subSystemList[i].subSystemList != null) found += Wrap(ref loop.subSystemList[i]);
                if (found > 0) PlayerLoop.SetPlayerLoop(loop);
            }
            catch (Exception error) { report?.Invoke("Engine timing is not available: " + error.Message); }
        }

        private static bool StageOf(Type type, out PerformanceStage stage)
        {
            stage = PerformanceStage.Count;
            if (type == typeof(UnityEngine.PlayerLoop.FixedUpdate.ScriptRunBehaviourFixedUpdate)) stage = PerformanceStage.FixedScripts;
            else if (type == typeof(UnityEngine.PlayerLoop.FixedUpdate.PhysicsFixedUpdate)) stage = PerformanceStage.Simulation;
            else if (type == typeof(UnityEngine.PlayerLoop.PreUpdate.AIUpdate)) stage = PerformanceStage.Navigation;
            else if (type == typeof(UnityEngine.PlayerLoop.Update.ScriptRunBehaviourUpdate)) stage = PerformanceStage.UpdateScripts;
            else if (type == typeof(UnityEngine.PlayerLoop.PreLateUpdate.ScriptRunBehaviourLateUpdate)) stage = PerformanceStage.LateScripts;
            return stage != PerformanceStage.Count;
        }

        private static int Wrap(ref PlayerLoopSystem phase)
        {
            var steps = new List<PlayerLoopSystem>(phase.subSystemList.Length + 4);
            int found = 0;
            foreach (var step in phase.subSystemList)
            {
                if (!StageOf(step.type, out var stage)) { steps.Add(step); continue; }
                int index = (int)stage; found++;
                steps.Add(new PlayerLoopSystem { type = typeof(Marker), updateDelegate = () => started[index] = PerformanceTrace.Enabled ? Stopwatch.GetTimestamp() : 0 });
                steps.Add(step);
                steps.Add(new PlayerLoopSystem { type = typeof(Marker), updateDelegate = () =>
                {
                    if (started[index] == 0) return;
                    PerformanceTrace.Record(stage, Stopwatch.GetTimestamp() - started[index]); started[index] = 0;
                } });
            }
            if (found > 0) phase.subSystemList = steps.ToArray();
            return found;
        }
    }
}
