using System.Collections.Generic;
using UnityEngine;
namespace ULTRAKILL.Bloodlink.Enemies
{
    internal sealed partial class EnemyVisualBinding
    {
        private readonly SortedDictionary<byte, Transform> nativePoseTargets = new SortedDictionary<byte, Transform>();
        private LeviathanHead nativeLeviathanHead;
        private bool scriptedDeathPoses;
        // Typed, cached binding. No scene scan or reflective field reads in the
        // snapshot/render loops. Roles are wire identities, never instance IDs.
        private void DiscoverNativePoseTargets()
        {
            var leviathan = owner.GetComponent<LeviathanController>();
            scriptedDeathPoses = leviathan != null || owner.GetComponent<MinosBoss>() != null || owner.GetComponent<MinosArm>() != null;
            if (leviathan != null)
            {
                nativeLeviathanHead = leviathan.head;
                var head = leviathan.head;
                if (head != null)
                {
                    AddNativePose(17, head.transform); AddNativePose(18, head.tracker);
                    if (head.tailBone != null)
                    {
                        // Match native Start's authored traversal before adding
                        // attack instances. Scene-primed nodes exclude spawned FX.
                        var nodes = head.tailBone.GetComponentsInChildren<Transform>(); int index = 0;
                        foreach (var node in nodes)
                        {
                            if (!Levels.SceneObjectIdentity.HasPrimedIdentity(node)) continue;
                            if (index == 64) { Debug.LogWarning("Bloodlink Leviathan tail pose exceeds 64 authored nodes."); break; }
                            AddNativePose((byte)(64 + index++), node);
                        }
                    }
                }
                if (leviathan.tail != null) AddNativePose(19, leviathan.tail.transform);
            }
            var arm = owner.GetComponent<MinosArm>(); if (arm != null) AddNativePose(20, arm.hand);
            var sisyphusBody = owner.GetComponent<Sisyphus>(); if (sisyphusBody != null) AddNativePose(21, sisyphusBody.m_Boulder);
            var turretBody = owner.GetComponent<Turret>(); if (turretBody != null) { AddNativePose(22, turretBody.torso); AddNativePose(23, turretBody.turret); }
            var gutterman = owner.GetComponent<Gutterman>(); if (gutterman != null) { AddNativePose(24, gutterman.torsoAimBone); AddNativePose(25, gutterman.gunAimBone); }
            var tank = owner.GetComponent<Guttertank>(); if (tank != null) AddNativePose(26, tank.aimBone);
            var flayer = owner.GetComponent<Mindflayer>(); if (flayer != null) { AddNativePose(27, flayer.model); AddNativePose(28, flayer.rightHand); }
            var zombie = owner.GetComponent<ZombieProjectiles>(); if (zombie != null) AddNativePose(29, zombie.aimer);
            var mannequin = owner.GetComponent<Mannequin>(); if (mannequin != null) AddNativePose(30, mannequin.aimBone);
            var mass = owner.GetComponent<Mass>(); if (mass != null) AddNativePose(31, mass.tailEnd);
            var corpse = owner.GetComponent<MinosBoss>(); if (corpse != null)
            { AddNativePose(32, corpse.head); AddNativePose(33, corpse.rightArm); AddNativePose(34, corpse.rightHand); AddNativePose(35, corpse.leftArm); AddNativePose(36, corpse.leftHand); }
        }
        private void AddNativePose(byte role, Transform target)
        { if (target != null && target != owner.transform && Owned(target)) nativePoseTargets[role] = target; }
        private Transform NativePoseTarget(byte role)
        { return nativePoseTargets.TryGetValue(role, out var target) && target != null && Owned(target) ? target : null; }
        private bool ScriptedDeathPoses { get { DiscoverPoseTypes(); return scriptedDeathPoses; } }
    }
}
