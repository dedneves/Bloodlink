using UnityEngine;
namespace ULTRAKILL.Bloodlink.Enemies
{
    // Per-enemy review index shipped in the mod. These are adapter routes,
    // never claims that all private native callbacks have been reproduced.
    internal sealed class EnemyReplicationProfile
    {
        internal readonly EnemyType Type;
        internal readonly string Animations,Attacks,Effects;
        internal EnemyReplicationProfile(EnemyType type,string animations,string attacks,string effects)
        {Type=type;Animations=animations;Attacks=attacks;Effects=effects;}
        internal bool RuntimeValidated=>false;
    }
    internal static class EnemyReplicationCatalog
    {
        internal static readonly EnemyReplicationProfile[] Entries={
            new EnemyReplicationProfile(EnemyType.BigJohnator, "EnemyAnimatorReplication (generic rigs/layers)", "EnemyProjectileSync + EnemyMeleeSync (generic; special attacks require review)", "EnemyVisualBinding + EnemyExplosionSync; native-only effects require review"),
            new EnemyReplicationProfile(EnemyType.CancerousRodent, "EnemyAnimatorReplication (generic rigs/layers)", "EnemyProjectileSync + EnemyMeleeSync (generic; special attacks require review)", "EnemyVisualBinding + EnemyExplosionSync; native-only effects require review"),
            new EnemyReplicationProfile(EnemyType.Centaur, "EnemyAnimatorReplication (generic rigs/layers)", "EnemyProjectileSync + EnemyMeleeSync (generic; special attacks require review)", "EnemyVisualBinding + EnemyExplosionSync; native-only effects require review"),
            new EnemyReplicationProfile(EnemyType.Cerberus, "EnemyAnimatorReplication (generic rigs/layers)", "EnemyProjectileSync + EnemyMeleeSync (generic; special attacks require review)", "EnemyVisualBinding + EnemyExplosionSync; native-only effects require review"),
            new EnemyReplicationProfile(EnemyType.Deathcatcher, "EnemyAnimatorReplication + model/charge state", "FraudAttackSync 7-8", "EnemyVisualBinding + EnemyExplosionSync; native-only effects require review"),
            new EnemyReplicationProfile(EnemyType.Drone, "EnemyAnimatorReplication (generic rigs/layers)", "EnemyProjectileSync + EnemyMeleeSync (generic; special attacks require review)", "EnemyVisualBinding + EnemyExplosionSync; native-only effects require review"),
            new EnemyReplicationProfile(EnemyType.Ferryman, "EnemyAnimatorReplication (generic rigs/layers)", "EnemyProjectileSync + EnemyMeleeSync (generic; special attacks require review)", "EnemyVisualBinding + EnemyExplosionSync; native-only effects require review"),
            new EnemyReplicationProfile(EnemyType.Filth, "EnemyAnimatorReplication (generic rigs/layers)", "EnemyProjectileSync + EnemyMeleeSync (generic; special attacks require review)", "EnemyVisualBinding + EnemyExplosionSync; native-only effects require review"),
            new EnemyReplicationProfile(EnemyType.FleshPanopticon, "EnemyAnimatorReplication (generic rigs/layers)", "EnemyProjectileSync + EnemyMeleeSync (generic; special attacks require review)", "EnemyVisualBinding + EnemyExplosionSync; native-only effects require review"),
            new EnemyReplicationProfile(EnemyType.FleshPrison, "EnemyAnimatorReplication (generic rigs/layers)", "EnemyProjectileSync + EnemyMeleeSync (generic; special attacks require review)", "EnemyVisualBinding + EnemyExplosionSync; native-only effects require review"),
            new EnemyReplicationProfile(EnemyType.Gabriel, "EnemyAnimatorReplication (generic rigs/layers)", "EnemyProjectileSync + EnemyMeleeSync (generic; special attacks require review)", "EnemyVisualBinding + EnemyExplosionSync; native-only effects require review"),
            new EnemyReplicationProfile(EnemyType.GabrielSecond, "EnemyAnimatorReplication (generic rigs/layers)", "EnemyProjectileSync + EnemyMeleeSync (generic; special attacks require review)", "EnemyVisualBinding + EnemyExplosionSync; native-only effects require review"),
            new EnemyReplicationProfile(EnemyType.Geryon, "EnemyAnimatorReplication", "FraudAttackSync 1-6", "EnemyVisualBinding + EnemyExplosionSync; native-only effects require review"),
            new EnemyReplicationProfile(EnemyType.Gutterman, "EnemyAnimatorReplication (generic rigs/layers)", "EnemyProjectileSync + EnemyMeleeSync (generic; special attacks require review)", "EnemyVisualBinding + EnemyExplosionSync; native-only effects require review"),
            new EnemyReplicationProfile(EnemyType.Guttertank, "EnemyAnimatorReplication (generic rigs/layers)", "EnemyProjectileSync + EnemyMeleeSync (generic; special attacks require review)", "EnemyVisualBinding + EnemyExplosionSync; native-only effects require review"),
            new EnemyReplicationProfile(EnemyType.HideousMass, "EnemyAnimatorReplication (generic rigs/layers)", "EnemyProjectileSync + EnemyMeleeSync (generic; special attacks require review)", "EnemyVisualBinding + EnemyExplosionSync; native-only effects require review"),
            new EnemyReplicationProfile(EnemyType.Idol, "EnemyAnimatorReplication (generic rigs/layers)", "EnemyProjectileSync + EnemyMeleeSync (generic; special attacks require review)", "EnemyVisualBinding + EnemyExplosionSync; native-only effects require review"),
            new EnemyReplicationProfile(EnemyType.Leviathan, "EnemyAnimatorReplication (generic rigs/layers)", "EnemyProjectileSync + EnemyMeleeSync (generic; special attacks require review)", "EnemyVisualBinding + EnemyExplosionSync; native-only effects require review"),
            new EnemyReplicationProfile(EnemyType.MaliciousFace, "EnemyBossPose role 16", "FraudAttackSync 10-13 + projectile/explosion authority", "EnemyVisualBinding + EnemyExplosionSync; native-only effects require review"),
            new EnemyReplicationProfile(EnemyType.Mandalore, "EnemyAnimatorReplication (generic rigs/layers)", "EnemyProjectileSync + EnemyMeleeSync (generic; special attacks require review)", "EnemyVisualBinding + EnemyExplosionSync; native-only effects require review"),
            new EnemyReplicationProfile(EnemyType.Mannequin, "EnemyAnimatorReplication (generic rigs/layers)", "EnemyProjectileSync + EnemyMeleeSync (generic; special attacks require review)", "EnemyVisualBinding + EnemyExplosionSync; native-only effects require review"),
            new EnemyReplicationProfile(EnemyType.Mindflayer, "EnemyAnimatorReplication (generic rigs/layers)", "EnemyProjectileSync + EnemyMeleeSync (generic; special attacks require review)", "EnemyVisualBinding + EnemyExplosionSync; native-only effects require review"),
            new EnemyReplicationProfile(EnemyType.Minos, "EnemyAnimatorReplication (generic rigs/layers)", "EnemyProjectileSync + EnemyMeleeSync (generic; special attacks require review)", "EnemyVisualBinding + EnemyExplosionSync; native-only effects require review"),
            new EnemyReplicationProfile(EnemyType.MinosPrime, "EnemyAnimatorReplication + EnemyBossPose 4", "PrimeAttackEffectSync + EnemyMeleeSync + projectile/explosion authority", "EnemyVisualBinding + EnemyExplosionSync; native-only effects require review"),
            new EnemyReplicationProfile(EnemyType.Minotaur, "EnemyAnimatorReplication (generic rigs/layers)", "EnemyProjectileSync + EnemyMeleeSync (generic; special attacks require review)", "EnemyVisualBinding + EnemyExplosionSync; native-only effects require review"),
            new EnemyReplicationProfile(EnemyType.MirrorReaper, "EnemyAnimatorReplication (generic rigs/layers)", "FraudAttackSync 14-15 GroundWave/teleport + EnemyProjectileSync + EnemyMeleeSync", "EnemyVisualBinding + EnemyExplosionSync; native-only effects require review"),
            new EnemyReplicationProfile(EnemyType.Power, "EnemyAnimatorReplication (generic rigs/layers)", "EnemyProjectileSync + EnemyMeleeSync (generic; special attacks require review)", "EnemyVisualBinding + EnemyExplosionSync; native-only effects require review"),
            new EnemyReplicationProfile(EnemyType.Providence, "EnemyBossPose roles 8-15", "FraudAttackSync 9 + EnemyProjectileSync", "EnemyVisualBinding + EnemyExplosionSync; native-only effects require review"),
            new EnemyReplicationProfile(EnemyType.Puppet, "EnemyAnimatorReplication (generic rigs/layers)", "EnemyProjectileSync + EnemyMeleeSync (generic; special attacks require review)", "EnemyVisualBinding + EnemyExplosionSync; native-only effects require review"),
            new EnemyReplicationProfile(EnemyType.Schism, "EnemyAnimatorReplication (generic rigs/layers)", "EnemyProjectileSync + EnemyMeleeSync (generic; special attacks require review)", "EnemyVisualBinding + EnemyExplosionSync; native-only effects require review"),
            new EnemyReplicationProfile(EnemyType.Sisyphus, "EnemyAnimatorReplication (generic rigs/layers)", "EnemyProjectileSync + EnemyMeleeSync (generic; special attacks require review)", "EnemyVisualBinding + EnemyExplosionSync; native-only effects require review"),
            new EnemyReplicationProfile(EnemyType.SisyphusPrime, "EnemyAnimatorReplication + EnemyBossPose 5", "PrimeAttackEffectSync + EnemyMeleeSync", "EnemyVisualBinding + EnemyExplosionSync; native-only effects require review"),
            new EnemyReplicationProfile(EnemyType.Soldier, "EnemyAnimatorReplication (generic rigs/layers)", "EnemyProjectileSync + EnemyMeleeSync (generic; special attacks require review)", "EnemyVisualBinding + EnemyExplosionSync; native-only effects require review"),
            new EnemyReplicationProfile(EnemyType.Stalker, "EnemyAnimatorReplication (generic rigs/layers)", "EnemyProjectileSync + EnemyMeleeSync (generic; special attacks require review)", "EnemyVisualBinding + EnemyExplosionSync; native-only effects require review"),
            new EnemyReplicationProfile(EnemyType.Stray, "EnemyAnimatorReplication (generic rigs/layers)", "EnemyProjectileSync + EnemyMeleeSync (generic; special attacks require review)", "EnemyVisualBinding + EnemyExplosionSync; native-only effects require review"),
            new EnemyReplicationProfile(EnemyType.Streetcleaner, "EnemyAnimatorReplication + EnemyBossPose 6-7", "EnemySpecialPresentation flamethrower", "EnemyVisualBinding + EnemyExplosionSync; native-only effects require review"),
            new EnemyReplicationProfile(EnemyType.Swordsmachine, "EnemyAnimatorReplication (generic rigs/layers)", "EnemyProjectileSync + EnemyMeleeSync (generic; special attacks require review)", "EnemyVisualBinding + EnemyExplosionSync; native-only effects require review"),
            new EnemyReplicationProfile(EnemyType.Turret, "EnemyAnimatorReplication (generic rigs/layers)", "EnemyProjectileSync + EnemyMeleeSync (generic; special attacks require review)", "EnemyVisualBinding + EnemyExplosionSync; native-only effects require review"),
            new EnemyReplicationProfile(EnemyType.V2, "EnemyAnimatorReplication + EnemyBossPose 1-3", "EnemySpecialPresentation + weapon/projectile authority", "EnemyVisualBinding + EnemyExplosionSync; native-only effects require review"),
            new EnemyReplicationProfile(EnemyType.V2Second, "EnemyAnimatorReplication + EnemyBossPose 1-3", "EnemySpecialPresentation + weapon/projectile authority", "EnemyVisualBinding + EnemyExplosionSync; native-only effects require review"),
            new EnemyReplicationProfile(EnemyType.VeryCancerousRodent, "EnemyAnimatorReplication (generic rigs/layers)", "EnemyProjectileSync + EnemyMeleeSync (generic; special attacks require review)", "EnemyVisualBinding + EnemyExplosionSync; native-only effects require review"),
            new EnemyReplicationProfile(EnemyType.Virtue, "EnemyAnimatorReplication", "FraudAttackSync 16 (native insignia) + projectile authority", "EnemyVisualBinding + EnemyExplosionSync; native-only effects require review"),
            new EnemyReplicationProfile(EnemyType.Wicked, "EnemyAnimatorReplication (generic rigs/layers)", "EnemyProjectileSync + EnemyMeleeSync (generic; special attacks require review)", "EnemyVisualBinding + EnemyExplosionSync; native-only effects require review"),
        };
    }
}
