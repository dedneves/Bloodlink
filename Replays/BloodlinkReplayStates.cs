using System;
using System.Collections.Generic;
using System.Text;
using TMPro;
using ULTRAKILL.Bloodlink.Combat;
using ULTRAKILL.Bloodlink.Replays;
using UnityEngine;
using UnityEngine.UI;

namespace ULTRAKILL.Bloodlink.Core
{
    // What the recording player's screen showed besides the world and the stock
    // HUD: boss bars, screen messages, subtitles, water, the parry flash, the
    // power-up, the results, the weapon and arm in front of the camera. Each is
    // written only when it changes and read back at any moment of the timeline.
    public sealed partial class BloodlinkPlugin
    {
        private readonly Dictionary<string, string> replayStates = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly StringBuilder replayStateText = new StringBuilder(256);
        private readonly List<ReplayPanel> replayPanels = new List<ReplayPanel>();
        private readonly List<ReplayNodeRecord> replayMovers = new List<ReplayNodeRecord>();
        private struct ReplaySky { internal FogMode Mode; internal float Start, End; internal Material Sky; internal CameraClearFlags Clear; internal Color Back; }
        private ReplaySky replaySky; private bool replaySkyKnown;

        private void ResetReplayStates()
        {
            replayStates.Clear(); replayPanels.Clear(); replayMovers.Clear(); replaySkyKnown = false;
            ResetReplayRigCapture();
        }

        private bool AddReplayState(string key, string value)
        {
            if (replayWriter == null || replayActive || replayPendingEvents.Count >= 4096) return false;
            replayPendingEvents.Add(new ReplayEvent { t = Time.unscaledTime - replayStarted, kind = ReplayStateTracks.Mark + key, payload = value });
            return true;
        }
        private bool RecordReplayState(string key, string value)
        {
            if (replayStates.TryGetValue(key, out var known) && string.Equals(known, value, StringComparison.Ordinal)) return true;
            if (!AddReplayState(key, value)) return false;
            replayStates[key] = value; return true;
        }

        internal void RecordReplayParry(bool visible) { if (visible) { if (AddReplayState("parry", "1")) replayStates["parry"] = "1"; } else RecordReplayState("parry", ""); }
        internal void RecordReplaySubtitle(string caption, bool forced) { if (!string.IsNullOrEmpty(caption)) AddReplayState("sub", (forced ? "1" : "0") + ReplayStateText.Field + ReplayStateText.Clean(caption)); }
        // A repeated message opens the box again.
        internal void RecordReplayMessage(string message)
        { string value = ReplayStateText.Clean(message); if (AddReplayState("msg", value)) replayStates["msg"] = value; }
        internal void RecordReplayMessageClosed() => RecordReplayState("msg", "");

        private static float ReplayAssistSpeed() => MonoSingleton<AssistController>.TryGetInstance(out var assist) && assist != null && assist.majorEnabled ? assist.gameSpeed : 1f;
        private static string ReplayColor(Color color) => ReplayStateText.Color(color.r, color.g, color.b, color.a);

        private void CaptureReplayStates()
        {
            CaptureReplaySky();
            CaptureReplayWater();
            CaptureReplayPowerUp();
            CaptureReplayBosses();
            CaptureReplayPanels();
            foreach (var enemy in replayEnemyRecords)
                if (enemy.E != null && enemy.E.sandified != enemy.Sand && RecordReplayState("sand/" + enemy.Path, enemy.E.sandified ? "1" : "")) enemy.Sand = enemy.E.sandified;
            foreach (var mover in replayMovers)
                if (!mover.Dead && !mover.InHot && mover.G != null && mover.G.activeInHierarchy) PollReplayRecord(mover);
        }

        private void CaptureReplaySky()
        {
            var camera = localPlayer != null && localPlayer.cc != null ? localPlayer.cc.cam : null;
            if (camera == null) return;
            var now = new ReplaySky { Mode = RenderSettings.fogMode, Start = RenderSettings.fogStartDistance, End = RenderSettings.fogEndDistance, Sky = RenderSettings.skybox, Clear = camera.clearFlags, Back = camera.backgroundColor };
            if (replaySkyKnown && now.Mode == replaySky.Mode && now.Start == replaySky.Start && now.End == replaySky.End && ReferenceEquals(now.Sky, replaySky.Sky) && now.Clear == replaySky.Clear && now.Back == replaySky.Back) return;
            replaySky = now; replaySkyKnown = true;
            RecordReplayState("sky", ((int)now.Mode).ToString() + ReplayStateText.Field + ReplayStateText.Number(now.Start) + ReplayStateText.Field + ReplayStateText.Number(now.End) + ReplayStateText.Field +
                (now.Sky != null ? ReplayStateText.Clean(now.Sky.name) : "") + ReplayStateText.Field + (int)now.Clear + ReplayStateText.Field + ReplayColor(now.Back));
        }

        private void CaptureReplayWater()
        {
            bool under = MonoSingleton<UnderwaterController>.TryGetInstance(out var water) && water != null && water.inWater;
            RecordReplayState("water", under ? ReplayColor(Shader.GetGlobalColor("_UnderwaterOverlay")) : "");
        }

        private void CaptureReplayPowerUp()
        {
            if (!MonoSingleton<PowerUpMeter>.TryGetInstance(out var power) || power == null || power.juice <= 0f || power.latestMaxJuice <= 0f) { RecordReplayState("power", ""); return; }
            RecordReplayState("power", Mathf.CeilToInt(Mathf.Clamp01(power.juice / power.latestMaxJuice) * 100f).ToString() + ReplayStateText.Field + ReplayColor(power.powerUpColor));
        }

        private void CaptureReplayBosses()
        {
            if (!MonoSingleton<BossBarManager>.TryGetInstance(out var manager) || manager == null || manager.bossBars == null || manager.bossBars.Count == 0) { RecordReplayState("boss", ""); return; }
            replayStateText.Clear();
            foreach (var pair in manager.bossBars)
            {
                var bar = pair.Value;
                if (bar == null || !bar.gameObject.activeSelf || bar.hpSlider == null || bar.source == null || (bar.source is UnityEngine.Object owner && owner == null)) continue;
                if (replayStateText.Length != 0) replayStateText.Append(ReplayStateText.Record);
                float health = bar.source.Dead ? 0f : bar.source.Health;
                replayStateText.Append(pair.Key).Append(ReplayStateText.Field).Append(ReplayStateText.Clean(bar.bossNameText != null ? bar.bossNameText.text : ""))
                    .Append(ReplayStateText.Field).Append(bar.source.Blessed ? '1' : '0').Append(ReplayStateText.Field).Append(ReplayStateText.Number(Mathf.Round(health * 100f) / 100f)).Append(ReplayStateText.Field);
                if (bar.secondarySlider != null)
                    replayStateText.Append(ReplayStateText.Number(Mathf.Round(bar.secondarySlider.value * 100f) / 100f)).Append(ReplayStateText.Field)
                        .Append(bar.secondarySlider.targetGraphic != null ? ReplayColor(bar.secondarySlider.targetGraphic.color) : "ffffffff");
                else replayStateText.Append(ReplayStateText.Field);
                foreach (var layer in bar.hpSlider) if (layer != null) replayStateText.Append(ReplayStateText.Field).Append(ReplayStateText.Number(layer.maxValue));
            }
            RecordReplayState("boss", replayStateText.ToString());
        }

        // A native panel recorded part by part, each under its place in the
        // hierarchy: the same scene builds the same panel at playback.
        private sealed class ReplayPanelNode
        {
            internal Transform T; internal GameObject G; internal TMP_Text Text; internal Text Legacy; internal Image Image; internal string Key;
            internal ReplayStateTrack Track; internal int Index = -2;
            internal bool Known, Active, Enabled; internal string Shown; internal Color Color; internal float Fill; internal Vector3 P, S;
        }
        private sealed class ReplayPanel { internal string Name; internal Transform Root; internal readonly List<ReplayPanelNode> Nodes = new List<ReplayPanelNode>(); }

        private static void ReplayPanelNodes(Transform target, string key, List<ReplayPanelNode> nodes)
        {
            nodes.Add(new ReplayPanelNode { T = target, G = target.gameObject, Key = key, Text = target.GetComponent<TMP_Text>(), Legacy = target.GetComponent<Text>(), Image = target.GetComponent<Image>() });
            for (int i = 0; i < target.childCount && nodes.Count < 400; i++) ReplayPanelNodes(target.GetChild(i), key + "/" + i.ToString(), nodes);
        }

        private void CaptureReplayPanels()
        {
            var results = localPlayer != null && localPlayer.levelOver && MonoSingleton<FinalRank>.TryGetInstance(out var rank) && rank != null && rank.gameObject.activeInHierarchy ? ReplayResultsRoot(rank) : null;
            CaptureReplayPanel("rank", results);
            var wave = replayCyberGrind && MonoSingleton<EndlessGrid>.TryGetInstance(out var grid) && grid != null ? ReplayWaveRoot(grid) : null;
            CaptureReplayPanel("wave", wave != null && wave.gameObject.activeInHierarchy ? wave : null);
        }
        private static Transform ReplayResultsRoot(FinalRank rank) { var canvas = rank.GetComponentInParent<Canvas>(true); return canvas != null ? canvas.transform : rank.transform; }
        private static Transform ReplayWaveRoot(EndlessGrid grid)
        { var text = grid.waveNumberText != null ? grid.waveNumberText.transform : null; return text != null && text.parent != null ? text.parent.parent : null; }

        private void CaptureReplayPanel(string name, Transform root)
        {
            RecordReplayState("panel/" + name, root != null ? "1" : "");
            if (root == null) return;
            ReplayPanel panel = null;
            foreach (var item in replayPanels) if (item.Name == name && item.Root == root) { panel = item; break; }
            if (panel == null) { panel = new ReplayPanel { Name = name, Root = root }; ReplayPanelNodes(root, "panel/" + name + "/0", panel.Nodes); replayPanels.Add(panel); }
            foreach (var node in panel.Nodes)
            {
                if (node.T == null) continue;
                bool active = node.G.activeSelf;
                // Hidden parts can wait until they are shown.
                if (node.Known && !active && !node.Active) continue;
                string text = node.Text != null ? node.Text.text : node.Legacy != null ? node.Legacy.text : null;
                bool enabled = node.Text != null ? node.Text.enabled : node.Legacy != null ? node.Legacy.enabled : node.Image == null || node.Image.enabled;
                var color = node.Text != null ? node.Text.color : node.Legacy != null ? node.Legacy.color : node.Image != null ? node.Image.color : Color.white;
                float fill = node.Image != null ? node.Image.fillAmount : 0f;
                var position = node.T.localPosition; var scale = node.T.localScale;
                if (node.Known && active == node.Active && enabled == node.Enabled && fill == node.Fill && color == node.Color && position == node.P && scale == node.S && string.Equals(text, node.Shown, StringComparison.Ordinal)) continue;
                node.Known = true; node.Active = active; node.Enabled = enabled; node.Fill = fill; node.Color = color; node.P = position; node.S = scale; node.Shown = text;
                replayStateText.Clear();
                replayStateText.Append(active ? '1' : '0').Append(enabled ? '1' : '0').Append(ReplayStateText.Field).Append(ReplayStateText.Clean(text)).Append(ReplayStateText.Field).Append(ReplayColor(color)).Append(ReplayStateText.Field)
                    .Append(ReplayStateText.Number(fill)).Append(ReplayStateText.Field).Append(ReplayStateText.Number(position.x)).Append(ReplayStateText.Field).Append(ReplayStateText.Number(position.y)).Append(ReplayStateText.Field).Append(ReplayStateText.Number(position.z))
                    .Append(ReplayStateText.Field).Append(ReplayStateText.Number(scale.x)).Append(ReplayStateText.Field).Append(ReplayStateText.Number(scale.y)).Append(ReplayStateText.Field).Append(ReplayStateText.Number(scale.z));
                RecordReplayState(node.Key, replayStateText.ToString());
            }
        }

        // Platforms, pistons, trams and spinning parts start on their own: a few
        // dozen per level, looked at on every sample.
        private static bool IsReplayMover(Component part) => part is MovingPlatform || part is Piston || part is Spin || part is Train.Tram || part is Elevator || part is Wobble || part is RotateOverTime || part is MoveTowards;
        private void TrackReplayMover(ReplayNodeRecord node) { if (node != null && replayMovers.Count < 512 && !replayMovers.Contains(node)) replayMovers.Add(node); }

        // An enemy turned to sand keeps its own materials; the shader draws it so.
        private sealed class ReplaySandBinding { internal string Path; internal ReplayStateTrack Track; internal int Index = -1; }
        private List<ReplaySandBinding> replaySand;
        private int replaySandSample = -1;
        private void UpdateReplaySand()
        {
            if (replaySand == null)
            {
                replaySand = new List<ReplaySandBinding>(); replaySandSample = -1;
                foreach (var pair in replayFrames.States.Under("sand/")) replaySand.Add(new ReplaySandBinding { Path = pair.Key.Substring(5), Track = pair.Value });
            }
            if (replaySand.Count == 0 || replaySandSample == replayIndex) return;
            replaySandSample = replayIndex;
            foreach (var item in replaySand)
            {
                int index = item.Track.IndexAt(replayClock);
                if (index == item.Index || !replayTargets.TryGetValue(item.Path, out var target) || target == null) continue;
                item.Index = index;
                float amount = index >= 0 && item.Track.Values[index].Length != 0 ? 1f : 0f; var block = new MaterialPropertyBlock();
                foreach (var renderer in target.GetComponentsInChildren<Renderer>(true))
                {
                    if (!(renderer is SkinnedMeshRenderer) && !(renderer is MeshRenderer)) continue;
                    renderer.GetPropertyBlock(block); block.SetFloat("_HasSandBuff", amount); block.SetFloat("_Sanded", amount); renderer.SetPropertyBlock(block);
                }
            }
        }

        // ------------------------------------------------------------ weapon and arms

        private sealed class ReplayRigNode { internal Transform T; internal GameObject G; internal Renderer Renderer; internal string Track, State; internal bool Known; internal int Flags = -1; internal Vector3 P, S; internal Quaternion R; internal float Written, Tick; internal string LookState; internal int LookSlot = -1; internal bool Heats, Swaps; internal ReplayLook Look; }
        private sealed class ReplayRig { internal string Key; internal Transform Root; internal int Children; internal float NextCheck; internal ReplayRigNode Base; internal readonly List<ReplayRigNode> Nodes = new List<ReplayRigNode>(); }
        private readonly Dictionary<int, ReplayRig> replayRigs = new Dictionary<int, ReplayRig>();
        private readonly ReplaySampleClock replayRigClock = new ReplaySampleClock(ReplayRigTiming.SamplesPerSecond);

        private void ResetReplayRigCapture() { replayRigs.Clear(); replayLookNames.Clear(); replayRigClock.Reset(); replayHeldNode = new ReplayRigNode(); }

        private static string ReplayGunKey(string weapon, bool alternate) => "gun/" + CleanReplayWeaponName(weapon) + (alternate ? "+" : "");

        // The part of a rig, named the way playback finds it in a fresh copy.
        // Effects the weapon creates while it fires are recorded as the objects
        // they are; nothing here may depend on them.
        private static void VisitReplayRig(Transform root, string path, Action<Transform, string> visit)
        {
            for (int i = 0; i < root.childCount; i++)
            {
                var child = root.GetChild(i); string name = child.name;
                if (name.EndsWith("(Clone)", StringComparison.Ordinal)) continue;
                int ordinal = 0;
                for (int n = 0; n < i; n++) if (root.GetChild(n).name == name) ordinal++;
                string childPath = path + "/" + ordinal.ToString() + ":" + name;
                visit(child, childPath);
                VisitReplayRig(child, childPath, visit);
            }
        }

        private ReplayRig ReplayRigFor(Transform root, string key)
        {
            int id = root.GetInstanceID();
            if (replayRigs.TryGetValue(id, out var rig) && rig.Root == root && rig.Key == key)
            {
                if (Time.unscaledTime < rig.NextCheck) return rig;
                rig.NextCheck = Time.unscaledTime + 1f;
                int count = root.GetComponentsInChildren<Transform>(true).Length;
                if (count == rig.Children) return rig;
                rig.Children = count;
            }
            else
            {
                rig = new ReplayRig { Key = key, Root = root, NextCheck = Time.unscaledTime + 1f, Children = root.GetComponentsInChildren<Transform>(true).Length, Base = new ReplayRigNode { T = root, G = root.gameObject, Renderer = root.GetComponent<Renderer>(), Track = "@vm/" + key, State = "vm/" + key } };
                replayRigs[id] = rig;
            }
            var known = new Dictionary<Transform, ReplayRigNode>();
            foreach (var node in rig.Nodes) if (node.T != null) known[node.T] = node;
            rig.Nodes.Clear();
            VisitReplayRig(root, key, (child, path) =>
            {
                if (rig.Nodes.Count >= 256) return;
                rig.Nodes.Add(known.TryGetValue(child, out var node) ? node : new ReplayRigNode { T = child, G = child.gameObject, Renderer = child.GetComponent<Renderer>(), Track = "@vm/" + path, State = "vm/" + path, LookState = "look/" + path });
            });
            DescribeReplayRigLooks(rig);
            return rig;
        }

        private void CaptureReplayRigs()
        {
            if (!replayRigClock.Due(Time.unscaledTimeAsDouble) || replayPendingMotion.Count >= 8192) return;
            var camera = localPlayer != null && localPlayer.cc != null ? localPlayer.cc.cam : null;
            if (camera == null) return;
            float t = Time.unscaledTime - replayStarted;
            var gun = MonoSingleton<GunControl>.TryGetInstance(out var control) ? control : null;
            var weapon = gun != null && gun.currentWeapon != null && gun.currentWeapon.activeInHierarchy ? gun.currentWeapon : null;
            if (weapon != null)
            {
                // The same gun keeps its key: building it reads the object's name.
                string key = replayRigs.TryGetValue(weapon.transform.GetInstanceID(), out var known) && known.Root == weapon.transform ? known.Key :
                    ReplayGunKey(weapon.name, weapon.TryGetComponent<WeaponIdentifier>(out var identifier) && identifier.alternateVersion);
                RecordReplayState("gun", key);
                CaptureReplayRig(ReplayRigFor(weapon.transform, key), camera.transform, t);
            }
            else RecordReplayState("gun", "");
            GameObject arm = null; int number = -1;
            if (MonoSingleton<FistControl>.TryGetInstance(out var fist) && fist != null && fist.spawnedArms != null && fist.currentOrderNum >= 0 && fist.currentOrderNum < fist.spawnedArms.Count && fist.currentOrderNum < fist.spawnedArmNums.Count)
            { arm = fist.spawnedArms[fist.currentOrderNum]; number = fist.spawnedArmNums[fist.currentOrderNum]; }
            if (arm != null && arm.activeInHierarchy)
            {
                string key = number == 0 ? "arm/0" : number == 1 ? "arm/1" : "arm/" + number.ToString();
                RecordReplayState("arm", key);
                CaptureReplayRig(ReplayRigFor(arm.transform, key), camera.transform, t);
            }
            else RecordReplayState("arm", "");
            bool hooking = MonoSingleton<HookArm>.TryGetInstance(out var hook) && hook != null && hook.model != null && hook.model.activeInHierarchy;
            RecordReplayState("hook", hooking ? "arm/hook" : "");
            if (hooking) CaptureReplayRig(ReplayRigFor(hook.transform, "arm/hook"), camera.transform, t);
            var held = fist != null && fist.heldObject != null ? fist.heldObject.transform : null;
            if (!ReferenceEquals(held, replayHeldNode.T))
            {
                string path = held != null ? ReplayRecordPath(held) : "";
                replayHeldNode = new ReplayRigNode { T = held, Track = "@vm/held/" + path };
                RecordReplayState("held", path);
            }
            if (held != null) CaptureReplayRigBase(replayHeldNode, held, camera.transform, t);
        }
        private ReplayRigNode replayHeldNode = new ReplayRigNode();

        private void CaptureReplayRig(ReplayRig rig, Transform camera, float t)
        {
            CaptureReplayRigBase(rig.Base, rig.Root, camera, t); CaptureReplayRigFlags(rig.Base);
            foreach (var node in rig.Nodes)
            {
                if (node.T == null) continue;
                CaptureReplayRigFlags(node); CaptureReplayRigLook(node);
                node.T.GetLocalPositionAndRotation(out var position, out var rotation);
                CaptureReplayRigNode(node, position, rotation, node.T.localScale, t);
            }
        }

        private void CaptureReplayRigFlags(ReplayRigNode node)
        {
            int flags = (node.G.activeSelf ? 1 : 0) | (node.Renderer == null || node.Renderer.enabled ? 2 : 0);
            if (flags != node.Flags && RecordReplayState(node.State, flags.ToString())) node.Flags = flags;
        }
        // Where the root stands in front of the camera.
        private void CaptureReplayRigBase(ReplayRigNode node, Transform root, Transform camera, float t)
        {
            var size = root.lossyScale; var space = camera.lossyScale;
            CaptureReplayRigNode(node, camera.InverseTransformPoint(root.position), Quaternion.Inverse(camera.rotation) * root.rotation,
                new Vector3(space.x == 0f ? size.x : size.x / space.x, space.y == 0f ? size.y : size.y / space.y, space.z == 0f ? size.z : size.z / space.z), t);
        }
        private void CaptureReplayRigNode(ReplayRigNode node, Vector3 position, Quaternion rotation, Vector3 scale, float t)
        {
            if (node.Known && (position - node.P).sqrMagnitude < 1e-10f && (scale - node.S).sqrMagnitude < 1e-10f && Mathf.Abs(Quaternion.Dot(rotation, node.R)) > .9999998f) { node.Tick = t; return; }
            if (node.Known && ReplayRigTiming.NeedsRest(node.Written, node.Tick)) AddReplayMotion(node.Track, node.Tick, node.P, node.R, node.S);
            node.Known = true; node.P = position; node.R = rotation; node.S = scale; node.Written = node.Tick = t;
            AddReplayMotion(node.Track, t, position, rotation, scale);
        }
    }
}
