using System;
using System.Text;

namespace ULTRAKILL.Bloodlink.Core
{
    internal enum ReplicationState : byte
    {
        ImplementedStatic = 1,
        RuntimePending = 2,
        AdapterGap = 3
    }

    internal sealed class ReplicationAdapter
    {
        internal string Category;
        internal string NativeType;
        internal string Adapter;
        internal string Strategy;
        internal ReplicationState State;
        internal ReplicationAdapter(string category, string nativeType, string adapter, string strategy, ReplicationState state)
        { Category = category; NativeType = nativeType; Adapter = adapter; Strategy = strategy; State = state; }
    }

    // BURR coverage registry. It is deliberately a table of explicit adapters,
    // not a claim that every serialized component is synchronized. Runtime
    // systems still decide which instances are eligible in the active scene.
    internal static class ReplicationManifest
    {
        internal static readonly ReplicationAdapter[] Entries =
        {
            new ReplicationAdapter("scene", "SceneHelper / Addressables", "SceneObjectIdentity + LevelTransitionCoordinator", "Stable hierarchy identity, host-selected transitions, ready barrier", ReplicationState.RuntimePending),
            new ReplicationAdapter("traversal", "Portal / TeleportPlayer / TeleportFinalPit", "NativeTraversalAuthority + TraversalClaim", "Host-validated native result, camera/root result, authored portal chain", ReplicationState.RuntimePending),
            new ReplicationAdapter("streaming", "Door activatedRooms/deactivatedRooms", "RoomStreaming + RoomStreamingPolicy", "Union of every participant's own native room list; unreleased rooms held by reach, portal view or occupancy", ReplicationState.RuntimePending),
            new ReplicationAdapter("doors", "Door / BigDoor / DoorController", "DoorStateSync + DoorPresence", "Authoritative open/lock state; close deferred while a teammate is inside", ReplicationState.RuntimePending),
            new ReplicationAdapter("activators", "ObjectActivator", "NativeMechanismCoordinator", "Host counts living party contacts; solo host keeps native authority", ReplicationState.RuntimePending),
            new ReplicationAdapter("television", "OnCameraVisible / PortalAwareRenderer", "LocalViewCulling", "Camera visibility is local presentation; cosmetic audio/FadeOut targets excluded", ReplicationState.RuntimePending),
            new ReplicationAdapter("enemies", "EnemyIdentifier / Enemy", "EnemySyncRegistry + EnemyReplicaAuthority", "Host AI/health, client visuals, impact replay", ReplicationState.RuntimePending),
            new ReplicationAdapter("animation", "Animator (multiple rigs)", "EnemyAnimatorReplication", "Stable rig identity, parameters, layer states and blends", ReplicationState.RuntimePending),
            new ReplicationAdapter("projectiles", "Projectile / Nail / Coin / Rocket", "EnemyProjectileSync + codecs", "Authoritative lifecycle, bounded unreliable snapshots", ReplicationState.RuntimePending),
            new ReplicationAdapter("bosses", "Geryon / V2 / Prime / Deathcatcher", "EnemyBossPose + PrimeAttackEffectSync + FraudAttackSync", "Typed attacks and poses; private phase callbacks remain gaps", ReplicationState.AdapterGap),
            new ReplicationAdapter("providence", "Drone + Pincer + ContinuousBeam", "FraudAttackSync", "Authored Pincer hierarchy, world-space portal segments, display-state interpolation", ReplicationState.RuntimePending),
            new ReplicationAdapter("native-effects", "41 native controllers + nested attack factories", "NativeEnemyEffectResources + NativeEnemyEffectFactoryPatch", "Typed prefab roles, native overloads and actor identity; existing projectile/explosion routes retained", ReplicationState.RuntimePending),
            new ReplicationAdapter("native-contact", "RevolverBeam / ThrownSword / MassSpear / BlackHole / Landmine / Grenade / Wicked", "NativeHostAttackContact", "Host remote-player contacts through the shared hit ledger; spear attachment/parry interactions remain gaps", ReplicationState.AdapterGap),
            new ReplicationAdapter("procedural-poses", "Leviathan / Minos / Turret / Gutterman / Guttertank / Mindflayer", "NativeEnemyPoseTargets", "Cached typed local transforms, bounded bone roles and scripted-death poses", ReplicationState.RuntimePending),
            new ReplicationAdapter("explosions", "Explosion / PhysicalShockwave", "EnemyExplosionSync + PhysicalShockwaveSync", "Authoritative damage, bounded visual lifetime", ReplicationState.RuntimePending),
            new ReplicationAdapter("items", "ItemIdentifier / ItemPlaceZone", "ItemSync + ItemReplicaState", "Ownership and transitions; personal saves stay local", ReplicationState.RuntimePending),
            new ReplicationAdapter("mechanisms", "MovingPlatform / Elevator / SecretCode / TerribleTasteBook", "NativeMechanismCoordinator", "Typed requests and projections; no free method names", ReplicationState.RuntimePending),
            new ReplicationAdapter("trams", "Tram / ConnectedTram / TramControl", "TramSync", "Host route and speed authority along the authored spline", ReplicationState.RuntimePending),
            new ReplicationAdapter("world", "Breakable / Glass / props", "WorldObjectSync + SceneObjectStateSync", "Host commitments and bounded pose/force projections", ReplicationState.RuntimePending),
            new ReplicationAdapter("puzzles", "PuzzleController / PuzzlePanel / BloodFiller / CoinActivated", "SharedPuzzleSync / BloodFillerSync / CoinMechanismSync", "Typed panel state and host-validated interactions", ReplicationState.RuntimePending),
            new ReplicationAdapter("audio", "World audio one-shots", "WorldAudioSync", "Event relay without duplicate native damage", ReplicationState.RuntimePending),
            new ReplicationAdapter("voice", "Steam voice", "BloodlinkVoice", "Independent PCM stream, local playback", ReplicationState.RuntimePending)
        };

        internal static string Summary()
        {
            int staticOnly = 0, pending = 0, gaps = 0;
            foreach (var entry in Entries)
            {
                if (entry.State == ReplicationState.ImplementedStatic) staticOnly++;
                else if (entry.State == ReplicationState.RuntimePending) pending++;
                else gaps++;
            }
            var text = new StringBuilder(96);
            text.Append("BURR adapters=").Append(Entries.Length).Append(", runtime-pending=").Append(pending)
                .Append(", gaps=").Append(gaps).Append(", static-only=").Append(staticOnly);
            return text.ToString();
        }

        internal static string Describe()
        {
            var text = new StringBuilder(2048);
            text.AppendLine(Summary());
            foreach(var profile in ULTRAKILL.Bloodlink.Enemies.EnemyReplicationCatalog.Entries)
                text.Append(profile.Type).Append(" | ").Append(profile.Animations).Append(" | ").Append(profile.Attacks).Append(" | ").AppendLine(profile.Effects);
            foreach (var entry in Entries)
                text.Append(entry.Category).Append(" | ").Append(entry.NativeType).Append(" -> ").Append(entry.Adapter)
                    .Append(" | ").Append(entry.Strategy).Append(" | ").Append(entry.State).AppendLine();
            return text.ToString();
        }
    }
}
