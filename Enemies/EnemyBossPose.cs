using System;
using System.Collections.Generic;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Enemies
{
    internal sealed partial class EnemyVisualBinding
    {
        private V2 v2;
        private MinosPrime minos;
        private SisyphusPrime sisyphus;
        private Drone providence;
        private MaliciousFace maliciousFace;
        private bool poseTypesKnown;
        private readonly List<EnemyBossPose> poseCaptureScratch = new List<EnemyBossPose>(12);
        private EnemyBossPose[] bossPoses = Array.Empty<EnemyBossPose>();
        private sealed class PoseBinding
        {
            internal Transform Target;
            internal Quaternion Before, Last;
            internal Vector3 BeforePosition, LastPosition, BeforeScale, LastScale;
            internal bool FullTransform;
            internal bool Controlled;
        }
        private readonly Dictionary<byte, PoseBinding> poseBindings = new Dictionary<byte, PoseBinding>();
        private void DiscoverPoseTypes()
        {
            if (poseTypesKnown || owner == null) return;
            poseTypesKnown = true; maliciousFace=owner.GetComponent<MaliciousFace>();
            v2 = owner.GetComponent<V2>(); minos = owner.GetComponent<MinosPrime>(); sisyphus = owner.GetComponent<SisyphusPrime>();
            providence = owner.GetComponent<Drone>();
            DiscoverNativePoseTargets();
        }
        private Transform PoseTarget(byte role)
        {
            DiscoverPoseTypes();
            if (role > 16) return NativePoseTarget(role);
            Transform target = null;
            if(role==16&&maliciousFace!=null)target=maliciousFace.headModel;
            if (v2 != null)
            {
                if (role == 1 && v2.anim != null) target = v2.anim.transform;
                if ((role == 2 || role == 3) && v2.aimAtTarget != null && v2.aimAtTarget.Length > role - 2) target = v2.aimAtTarget[role - 2];
            }
            if (role == 6 || role == 7) { DiscoverSpecial(); if (cleaner != null) target = role == 6 ? cleaner.aimBone : cleaner.flameThrowerBone; }
            if (role == 4 && minos != null) target = minos.aimingBone;
            if (role == 5 && sisyphus != null) target = sisyphus.aimingBone;
            if (role >= 8 && role <= 15 && providence != null && providence.rotatorWings != null && role - 8 < providence.rotatorWings.Length)
                target = providence.rotatorWings[role - 8];
            return target != null && target != owner.transform && Owned(target) ? target : null;
        }
        internal EnemyBossPose[] CaptureBossPoses()
        {
            DiscoverPoseTypes();
            DiscoverSpecial();
            if (v2 == null && minos == null && sisyphus == null && cleaner == null && providence == null && maliciousFace == null && nativePoseTargets.Count == 0) return null;
            var poses = poseCaptureScratch; poses.Clear();
            if(maliciousFace!=null)AddPose(poses,16);
            if (v2 != null)
            {
                AddPose(poses, 1);
                if (owner.target != null && (v2.escaping || v2.active && v2.aiming)) { AddPose(poses, 2); AddPose(poses, 3); }
            }
            if (minos != null && minos.aiming && minos.inAction && minos.activated && owner.target != null) AddPose(poses, 4);
            if (sisyphus != null && sisyphus.aiming && sisyphus.inAction && sisyphus.activated && owner.target != null) AddPose(poses, 5);
            if (cleaner != null) { AddPose(poses, 6); AddPose(poses, 7); }
            if (providence != null && providence.rotatorWings != null)
                for (int i = 0; i < Math.Min(8, providence.rotatorWings.Length); i++) AddPose(poses, (byte)(8 + i));
            foreach (var pair in nativePoseTargets)
                if (pair.Key < 64 || nativeLeviathanHead != null && nativeLeviathanHead.freezeTail) AddPose(poses, pair.Key);
            return poses.ToArray();
        }
        private void AddPose(List<EnemyBossPose> poses, byte role)
        {
            var target = PoseTarget(role);
            if (target == null) return;
            var pose = new EnemyBossPose { Role = role, Rotation = target.localRotation, HasTransform = role > 16,
                Position = target.localPosition, Scale = target.localScale };
            if (EnemyPresentationCodec.ValidPose(pose)) poses.Add(pose);
        }
        internal void ReceiveBossPoses(EnemyBossPose[] poses) { bossPoses = poses ?? Array.Empty<EnemyBossPose>(); }
        private void ApplyBossPoses()
        {
            foreach (var pair in poseBindings)
            {
                bool present = false;
                foreach (var pose in bossPoses) if (pose.Role == pair.Key) { present = true; break; }
                if (!present) RestorePose(pair.Value);
            }
            foreach (var pose in bossPoses)
            {
                var target = PoseTarget(pose.Role); if (target == null) continue;
                PoseBinding binding;
                if (!poseBindings.TryGetValue(pose.Role, out binding) || binding.Target != target)
                { binding = new PoseBinding { Target = target }; poseBindings[pose.Role] = binding; }
                if (!binding.Controlled)
                { binding.Before = target.localRotation; binding.BeforePosition = target.localPosition; binding.BeforeScale = target.localScale; }
                binding.Controlled = true;
                binding.FullTransform = pose.HasTransform;
                binding.Last = Quaternion.Slerp(target.localRotation, pose.Rotation, 1f - Mathf.Exp(-30f * Time.unscaledDeltaTime));
                target.localRotation = binding.Last;
                if (pose.HasTransform)
                {
                    float blend = 1f - Mathf.Exp(-30f * Time.unscaledDeltaTime);
                    binding.LastPosition = Vector3.Lerp(target.localPosition, pose.Position, blend);
                    binding.LastScale = pose.Scale;
                    target.localPosition = binding.LastPosition; target.localScale = binding.LastScale;
                }
            }
        }
        private void RestorePose(PoseBinding binding)
        {
            if (binding.Controlled && Owned(binding.Target))
            {
                if (Quaternion.Angle(binding.Target.localRotation, binding.Last) < .01f) binding.Target.localRotation = binding.Before;
                if (binding.FullTransform)
                {
                    if ((binding.Target.localPosition - binding.LastPosition).sqrMagnitude < .000001f) binding.Target.localPosition = binding.BeforePosition;
                    if ((binding.Target.localScale - binding.LastScale).sqrMagnitude < .000001f) binding.Target.localScale = binding.BeforeScale;
                }
            }
            binding.Controlled = false;
        }
        private void RestoreBossPoses()
        {
            foreach (var binding in poseBindings.Values) RestorePose(binding);
            poseBindings.Clear(); bossPoses = Array.Empty<EnemyBossPose>();
        }
    }
}
