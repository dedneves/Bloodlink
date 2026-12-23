using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace ULTRAKILL.Bloodlink.Core
{
    // A whiplash thrown through a portal is not one line any more: the game turns
    // the arm's own renderer off and draws one world space piece per side of each
    // portal (LineRendererPortalHelper). Those pieces are recorded as lines of
    // their own; without portals the rope is rebuilt from the hand and the hook,
    // which is smoother than any recorded line.
    public sealed partial class BloodlinkPlugin
    {
        private static readonly string[] ReplayRopePieces = { "@vm/arm/hook/rope/0", "@vm/arm/hook/rope/1", "@vm/arm/hook/rope/2", "@vm/arm/hook/rope/3", "@vm/arm/hook/rope/4", "@vm/arm/hook/rope/5" };
        private readonly ReplayLineRecord[] replayRopeRecords = new ReplayLineRecord[ReplayRopePieces.Length];

        private void CaptureReplayPortalRope(ref List<ReplayLine> lines)
        {
            if (!MonoSingleton<HookArm>.TryGetInstance(out var hook) || hook == null || hook.lineRendererPortalHelper == null || hook.lineRendererPortalHelper.segmentManager == null) return;
            int piece = 0;
            foreach (var segment in hook.lineRendererPortalHelper.segmentManager.renderers)
            {
                if (piece == ReplayRopePieces.Length) break;
                if (segment == null || !segment.enabled || !segment.gameObject.activeInHierarchy || segment.positionCount < 2) continue;
                var points = new Vector3[segment.positionCount]; segment.GetPositions(points);
                ReplayLineWidths(replayRopeRecords[piece] ??= new ReplayLineRecord(), segment, out float start, out float end);
                (lines ??= new List<ReplayLine>()).Add(new ReplayLine { path = ReplayRopePieces[piece++], points = points, world = true, start = start, end = end, a = segment.startColor, b = segment.endColor });
            }
        }

        private static ReplayLine ReplayLineOf(ReplayFrame frame, string path)
        {
            foreach (var line in frame.lines ?? Array.Empty<ReplayLine>())
                if (line != null && line.points != null && line.points.Length >= 2 && string.Equals(line.path, path, StringComparison.Ordinal)) return line;
            return null;
        }

        private static int ReplayRopePieceCount(ReplayFrame frame)
        {
            int count = 0;
            while (count < ReplayRopePieces.Length && ReplayLineOf(frame, ReplayRopePieces[count]) != null) count++;
            return count;
        }

        // Piece n of two samples is the same stretch of rope only while the player
        // and the hook stay on their sides: the inner ends then stay at their
        // portals. A line drawn between two different stretches would cut through
        // the level.
        internal static bool SameReplayRope(Vector3[][] from, Vector3[][] to)
        {
            if (from.Length == 0 || from.Length != to.Length) return false;
            for (int i = 0; i < from.Length; i++)
            {
                Vector3[] a = from[i], b = to[i];
                if (a.Length != b.Length || i > 0 && (a[0] - b[0]).sqrMagnitude > 9f || i < from.Length - 1 && (a[a.Length - 1] - b[b.Length - 1]).sqrMagnitude > 9f) return false;
            }
            return true;
        }

        private ReplayFrame replayRopeFrame;
        private Vector3[][] replayRopeFrom = Array.Empty<Vector3[]>(), replayRopeTo = Array.Empty<Vector3[]>();
        private static Vector3[][] ReplayRopePoints(ReplayFrame frame)
        {
            var points = new Vector3[ReplayRopePieceCount(frame)][];
            for (int i = 0; i < points.Length; i++) points[i] = ReplayLineOf(frame, ReplayRopePieces[i]).points;
            return points;
        }

        private void ApplyReplayPortalRope(ReplayPovRig rig)
        {
            int shown = 0;
            if (!rig.Rope.enabled)
            {
                // The arm's flags are recorded 60 times a second, the pieces 20.
                var frame = ReplayLineOf(replayA, ReplayRopePieces[0]) != null ? replayA : replayB;
                if (!ReferenceEquals(replayRopeFrame, replayA))
                {
                    replayRopeFrame = replayA; replayRopeFrom = ReplayRopePoints(frame); replayRopeTo = ReferenceEquals(frame, replayB) ? replayRopeFrom : ReplayRopePoints(replayB);
                    if (!SameReplayRope(replayRopeFrom, replayRopeTo)) replayRopeTo = Array.Empty<Vector3[]>();
                }
                bool steady = replayRopeTo.Length != 0; float blend = steady && !ReferenceEquals(replayA, replayB) ? Mathf.InverseLerp(replayA.t, replayB.t, replayClock) : 0f, length = 0f;
                for (; shown < replayRopeFrom.Length; shown++)
                {
                    var points = replayRopeFrom[shown]; var line = ReplayLineOf(frame, ReplayRopePieces[shown]); var piece = ReplayPortalRopePiece(rig, shown); var before = Vector3.zero;
                    if (piece.positionCount != points.Length) piece.positionCount = points.Length;
                    for (int i = 0; i < points.Length; i++)
                    {
                        var point = steady ? Vector3.Lerp(points[i], replayRopeTo[shown][i], blend) : points[i];
                        // The hand is known in every frame.
                        if (steady && shown == 0 && i == 0) point = rig.Hand.position;
                        piece.SetPosition(i, point);
                        if (i > 0) length += Vector3.Distance(before, point);
                        before = point;
                    }
                    piece.startWidth = line.start; piece.endWidth = line.end; piece.startColor = line.a; piece.endColor = line.b;
                    if (!piece.enabled) piece.enabled = true;
                }
                for (int i = 0; i < shown; i++) StretchReplayRope(rig.PortalRope[i], length / 300f);
            }
            if (rig.PortalRope == null) return;
            for (int i = shown; i < rig.PortalRope.Count; i++) if (rig.PortalRope[i] != null && rig.PortalRope[i].enabled) rig.PortalRope[i].enabled = false;
        }

        private static LineRenderer ReplayPortalRopePiece(ReplayPovRig rig, int index)
        {
            var pieces = rig.PortalRope ??= new List<LineRenderer>();
            while (pieces.Count <= index)
            {
                // Like the game's own pieces: in the world, not on the arm's layer.
                var item = new GameObject("Replay rope through portal"); item.transform.SetParent(rig.Object.transform, false);
                var line = item.AddComponent<LineRenderer>(); var rope = rig.Rope;
                line.sharedMaterials = rope.sharedMaterials; line.useWorldSpace = true; line.widthMultiplier = 1f;
                line.shadowCastingMode = ShadowCastingMode.Off; line.receiveShadows = false; line.lightProbeUsage = rope.lightProbeUsage; line.reflectionProbeUsage = rope.reflectionProbeUsage;
                line.alignment = rope.alignment; line.textureMode = rope.textureMode; line.numCapVertices = rope.numCapVertices; line.numCornerVertices = rope.numCornerVertices;
                line.sortingLayerID = rope.sortingLayerID; line.sortingOrder = rope.sortingOrder; line.enabled = false;
                pieces.Add(line);
            }
            return pieces[index];
        }
    }
}
