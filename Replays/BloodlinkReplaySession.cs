using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
namespace ULTRAKILL.Bloodlink.Core
{
    public sealed partial class BloodlinkPlugin
    {
        private sealed class ReplaySegment { internal string Directory; internal ReplayInfo Info; internal float Start; }
        private string replaySessionId;
        private readonly List<ReplaySegment> replaySegments = new List<ReplaySegment>();
        private int replaySegmentIndex;
        private float replayPendingStart, replayRequestedSeek = -1;
        private bool replayResumePaused;
        private float ReplayTotalSeconds
        {
            get
            {
                if (replaySegments.Count == 0) return replayInfo.duration;
                float total = 0f; foreach (var segment in replaySegments) total += segment.Info.duration;
                return total;
            }
        }
        private float ReplayGlobalClock => (replaySegments.Count == 0 ? 0 : replaySegments[replaySegmentIndex].Start) + replayClock;
        private List<ReplaySegment> FindReplaySegments(string directory)
        {
            var selected = ULTRAKILL.Bloodlink.Replays.ReplayJson.FromJson<ReplayInfo>(File.ReadAllText(Path.Combine(directory, "info.json")));
            var matches = new List<ReplaySegment>();
            foreach (var candidate in Directory.GetDirectories(ReplayFolder))
            {
                try
                {
                    var text = File.ReadAllText(Path.Combine(candidate, "info.json"));
                    // Other sessions are recognised without parsing or opening them.
                    if (candidate != directory && (string.IsNullOrEmpty(selected.session) || text.IndexOf(selected.session, StringComparison.Ordinal) < 0)) continue;
                    var info = ULTRAKILL.Bloodlink.Replays.ReplayJson.FromJson<ReplayInfo>(text);
                    ULTRAKILL.Bloodlink.Replays.ReplayFormat.Validate(info.format, info.protocol);
                    if (float.IsNaN(info.duration) || float.IsInfinity(info.duration) || info.duration < 0) continue;
                    if (candidate != directory && info.session != selected.session) continue;
                    if ((info.format >= 8 && !File.Exists(Path.Combine(candidate, "frames.blr.ready"))) || !IsReplayCampaignScene(info.scene) || !ULTRAKILL.Bloodlink.Replays.ReplayRecordingProbe.HasPlayers(Path.Combine(candidate, "frames.blr"), info.format)) continue;
                    matches.Add(new ReplaySegment { Directory = candidate, Info = info });
                }
                catch (IOException) { }
                catch (ArgumentException) { }
            }
            matches = matches.OrderBy(s => s.Info.date, StringComparer.Ordinal).ToList(); float start = 0;
            foreach (var segment in matches) { segment.Start = start; start += Mathf.Max(0, segment.Info.duration); }
            return matches;
        }
        // The chosen view goes on in the next level of the session.
        private bool replayKeepView, replayKeptMouse, replayKeptHidden;
        private int replayKeptPov;
        private string replayKeptName;
        private void ChangeReplaySegment(int index, float position)
        {
            if (replayActive)
            {
                replayKeepView = true; replayKeptPov = replayPov; replayKeptMouse = replayMouse; replayKeptHidden = replayHideControls;
                replayKeptName = replayPov >= 0 ? ReplayPlayerOf(replayA, (uint)replayPov)?.PlayerName : null;
            }
            replayResumePaused = replayPaused; replayPendingStart = position;
            ReleaseReplayPlayback();
            replaySegmentIndex = index; LoadReplaySegment(replaySegments[index].Directory);
        }
        private bool ProcessReplaySessionSeek()
        {
            if (replayRequestedSeek < 0) return false;
            float requested = replayRequestedSeek; replayRequestedSeek = -1;
            if (replaySegments.Count == 0) { replayClock = requested; replaySeeking = true; return false; }
            int index = ULTRAKILL.Bloodlink.Replays.ReplayTimeline.Locate(replaySegments.Select(s => s.Info.duration).ToArray(), requested, out var local);
            if (index != replaySegmentIndex) { ChangeReplaySegment(index, local); return true; }
            // Holding the handle still asks for the same moment again and again.
            if (Mathf.Abs(local - replayClock) < .001f) return false;
            replayClock = local; replaySeeking = true; return false;
        }
    }
}
