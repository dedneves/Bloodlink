using System;
using ULTRAKILL.Bloodlink.Combat;
using ULTRAKILL.Bloodlink.Enemies;
using ULTRAKILL.Bloodlink.Levels;
using ULTRAKILL.Bloodlink.Networking;
using ULTRAKILL.Bloodlink.Players;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Core
{
    // Health of every player. The host owns the number; the machine that owns the
    // player keeps every native consequence of it (hard damage, style, flashes).
    public sealed partial class BloodlinkPlugin
    {
        // The native call a guest reported, reused when the host confirms it.
        private struct ReportedHurt
        {
            internal bool Invincible, Explosion;
            internal float ScoreLoss, HardDamage, At;
        }
        private const float VitalsFlushInterval = .1f;
        private const int FullHealRequest = 999;
        private readonly PlayerRewardLedger playerRewards = new PlayerRewardLedger();
        private ReportedHurt reportedHurt;
        private float hurtRequestImmuneUntil, nextVitalsFlush, reviveHoldUntil;
        private int pendingHeal, pendingReduction;
        // The body a Hideous Mass spear of the host's is slowing down.
        private NewMovement spearedBody;

        private bool OwnsGuestVitals(NewMovement movement) =>
            movement == localPlayer && network.IsConnected && !network.IsHost && !applyingAuthoritativeVitals;

        public bool InterceptLocalPlayerDamage(NewMovement movement, int damage, bool invincible, float scoreLoss, bool explosion,
            float hardDamage, bool ignoreInvincibility)
        {
            if (movement == localPlayer && HasSlashGod(network.LocalPlayerId)) return true;
            if (!OwnsGuestVitals(movement)) return false;
            if (movement.dead || movement.levelOver || damage <= 0 || (invincible && movement.gameObject.layer == 15 && !ignoreInvincibility)) return false;
            // Until the host answers, the body is not on the invincible layer yet:
            // a second contact of the same hit must not be charged again.
            if (invincible && !ignoreInvincibility && Time.unscaledTime < hurtRequestImmuneUntil) return true;
            FlushLocalVitals(true);
            if (!SendLocalVitalsRequest(PlayerVitalsAction.Damage, Math.Min(200, damage), invincible && !ignoreInvincibility)) return false;
            if (invincible) hurtRequestImmuneUntil = Time.unscaledTime + PlayerHurtWindow.Duration(damage);
            reportedHurt = new ReportedHurt { Invincible = invincible, Explosion = explosion, ScoreLoss = scoreLoss, HardDamage = hardDamage, At = Time.unscaledTime };
            return true;
        }

        public bool InterceptLocalPlayerHeal(NewMovement movement, int health, bool silent, bool fromExplosion)
        {
            if (!OwnsGuestVitals(movement)) return false;
            if (movement.dead || (movement.exploded && fromExplosion)) return false;
            int cap = GetLocalPlayerHealthCap();
            // Above the ordinary limit, or with no room left by hard damage: no
            // commit follows, so the health bar flashes now.
            bool full = movement.hp >= PlayerVitalsPolicy.Ceiling(cap, movement.antiHp);
            PresentHeal(movement, health, silent, cap, full);
            if (full) return true;
            if (health >= FullHealRequest) return SendLocalVitalsRequest(PlayerVitalsAction.Heal, FullHealRequest, false);
            // One shotgun kill calls this once per drop of blood.
            pendingHeal = Math.Min(200, pendingHeal + Math.Max(1, health));
            return true;
        }

        // The native feedback of GetHealth, at the moment the blood touches the player.
        private static void PresentHeal(NewMovement movement, int health, bool silent, int cap, bool flash)
        {
            if (movement.hp <= cap)
            {
                if (flash) movement.hpFlash.Flash(1f);
                if (!silent && health > 5)
                {
                    if (movement.greenHpAud == null) movement.greenHpAud = movement.hpFlash.GetComponent<AudioSource>();
                    if (movement.greenHpAud != null) movement.greenHpAud.Play(tracked: true);
                }
            }
            if (!silent && health > 5 && MonoSingleton<PrefsManager>.Instance.GetBoolLocal("bloodEnabled"))
                UnityEngine.Object.Instantiate(movement.scrnBlood, movement.fullHud.transform);
        }

        public bool InterceptLocalPlayerSuperCharge(NewMovement movement)
        {
            if (!OwnsGuestVitals(movement) || movement.dead) return false;
            return SendLocalVitalsRequest(PlayerVitalsAction.SuperCharge, 1, false);
        }

        internal void OnLocalHealthPressedDown(NewMovement movement)
        {
            if (OwnsGuestVitals(movement)) { if (!movement.dead) pendingReduction = Mathf.Max(1, movement.hp); }
            else OnLocalPlayerVitalsChanged(movement);
        }

        private void FlushLocalVitals(bool now)
        {
            if ((pendingHeal == 0 && pendingReduction == 0) || (!now && Time.unscaledTime < nextVitalsFlush)) return;
            nextVitalsFlush = Time.unscaledTime + VitalsFlushInterval;
            int heal = pendingHeal, reduction = pendingReduction;
            pendingHeal = pendingReduction = 0;
            if (!network.IsConnected || network.IsHost || localPlayer == null || localPlayer.dead) return;
            if (reduction > 0) SendLocalVitalsRequest(PlayerVitalsAction.Reduce, reduction, false);
            if (heal > 0) SendLocalVitalsRequest(PlayerVitalsAction.Heal, heal, false);
        }

        private bool SendLocalVitalsRequest(PlayerVitalsAction action, int amount, bool grantsImmunity)
        {
            unchecked { nextPlayerVitalsRequestSequence++; }
            if (nextPlayerVitalsRequestSequence == 0) nextPlayerVitalsRequestSequence = 1;
            int ceiling = localPlayer != null ? PlayerVitalsPolicy.Ceiling(GetLocalPlayerHealthCap(), localPlayer.antiHp) : PlayerVitalsPolicy.MaximumHealth;
            byte[] payload;
            try { payload = PlayerVitalsRequestCodec.Encode(nextPlayerVitalsRequestSequence, network.LocalSnapshotTick, action, amount, ceiling, grantsImmunity); }
            catch (ArgumentOutOfRangeException) { return false; }
            return network.SendToHost(MessageType.PlayerVitalsRequest, payload);
        }

        private void HandlePlayerVitalsRequest(uint senderId, byte[] payload)
        {
            if (senderId == 0 || !network.HasFreshPlayerSnapshot(senderId, 0.5f)) return;
            PlayerSnapshot player;
            if (!network.Players.TryGetValue(senderId, out player) || player == null) return;
            var request = PlayerVitalsRequestCodec.Decode(payload);
            PlayerSnapshot requestSnapshot;
            if (!network.TryGetPlayerSnapshotAtTick(senderId, request.SnapshotTick, 15, out requestSnapshot) || requestSnapshot == null) return;
            var playerIsDead = (player.MovementFlags & PlayerMovementFlags.Dead) != 0;
            var snapshotIsDead = (requestSnapshot.MovementFlags & PlayerMovementFlags.Dead) != 0;
            if (request.Action == PlayerVitalsAction.Respawn)
            {
                if (!CoopDeathPolicy.AllowsManualRespawn(SelectedGameMode) || partyRestartInProgress || partyReloadFromStart) return;
                if (!playerIsDead || !snapshotIsDead || !AcceptVitalsRequest(senderId, request)) return;
                network.SetAuthoritativePlayerVitals(senderId, network.MaximumPlayerHealth, false);
                Logger.LogInfo("Authorized spectator respawn for player " + senderId + ".");
                return;
            }
            if (playerIsDead || snapshotIsDead || !AcceptVitalsRequest(senderId, request)) return;
            int ceiling = Math.Min(request.Ceiling, network.MaximumPlayerHealth);
            switch (request.Action)
            {
                case PlayerVitalsAction.Damage:
                    var damage = PlayerVitalsRequestAuthority.GetAuthorizedDamage(network, requestSnapshot, request.Amount);
                    if (damage <= 0 || (request.GrantsImmunity && !GuestCombat.Immunity.TryHit(senderId, Time.unscaledTime, damage))) return;
                    var health = Math.Max(0, player.Health - damage);
                    network.SetAuthoritativePlayerVitals(senderId, (ushort)health, health == 0, PlayerVitalsCause.Reported);
                    return;
                case PlayerVitalsAction.Reduce:
                    if (request.Amount < player.Health) network.SetAuthoritativePlayerVitals(senderId, request.Amount, false);
                    return;
                case PlayerVitalsAction.SuperCharge:
                    if (PlayerVitalsRequestAuthority.TryClaimSuperCharge(requestSnapshot))
                        network.SetAuthoritativePlayerVitals(senderId, PlayerVitalsPolicy.MaximumHealth, false, PlayerVitalsCause.Sync, true);
                    return;
                case PlayerVitalsAction.Heal:
                    var amount = request.Amount >= FullHealRequest
                        ? PlayerVitalsRequestAuthority.HasFullHealSource(requestSnapshot) || playerRewards.Redeem(senderId, Time.unscaledTime, ceiling) ? request.Amount : 0
                        : PlayerVitalsRequestAuthority.GetAuthorizedHeal(requestSnapshot, request.Amount);
                    HealGuest(player, ceiling, amount);
                    return;
            }
        }

        private bool AcceptVitalsRequest(uint senderId, PlayerVitalsRequest request) =>
            playerVitalsRateLimiter.TryAccept(senderId, Time.unscaledTime) && playerVitalsRequestSequences.TryAccept(senderId, request.Sequence);

        private void HealGuest(PlayerSnapshot player, int ceiling, int amount)
        {
            int health = PlayerVitalsPolicy.Heal(player.Health, ceiling, amount);
            if (health != player.Health) network.SetAuthoritativePlayerVitals(player.PlayerId, (ushort)health, false);
        }

        // ---- Rewards decided by the host's native combat -------------------------

        private void CreditFullHeal(uint playerId)
        {
            if (!playerRewards.Grant(playerId, Time.unscaledTime, out int ceiling)) return;
            if (network.Players.TryGetValue(playerId, out var player) && player != null && player.Health > 0) HealGuest(player, ceiling, FullHealRequest);
        }

        internal void GrantParry(uint playerId, bool blessed, string text, bool withFist)
        {
            if (!network.IsConnected || !network.IsHost || playerId == network.LocalPlayerId) return;
            CreditFullHeal(playerId);
            SendPlayerStatus(new PlayerStatusEvent { PlayerId = playerId, Kind = PlayerStatusKind.Parry, Blessed = blessed, WithFist = withFist, Text = text });
        }

        // The guest already ran its own native Punch.Parry for this one.
        internal void ConfirmPredictedParry(uint playerId)
        {
            if (network.IsConnected && network.IsHost) CreditFullHeal(playerId);
        }

        internal void GrantTeam(PlayerStatusKind kind)
        {
            if (!network.IsConnected || !network.IsHost || !network.SceneSnapshotSyncReady) return;
            foreach (var player in network.Players.Values)
            {
                if (player == null || player.PlayerId == network.LocalPlayerId) continue;
                if (player.Health > 0) CreditFullHeal(player.PlayerId);
                SendPlayerStatus(new PlayerStatusEvent { PlayerId = player.PlayerId, Kind = kind });
            }
        }

        internal void SendPlayerStatus(PlayerStatusEvent status)
        {
            if (network.IsHost && status.PlayerId != network.LocalPlayerId)
                network.SendToPlayer(status.PlayerId, MessageType.PlayerStatus, PlayerStatusCodec.Encode(status));
        }

        private void ReceivePlayerStatus(byte[] payload)
        {
            var status = PlayerStatusCodec.Decode(payload);
            var player = localPlayer;
            if (status.PlayerId != network.LocalPlayerId || player == null) return;
            if (status.Kind == PlayerStatusKind.SpearReleased) { ReleaseSpearedBody(); return; }
            if (status.Kind == PlayerStatusKind.WaveRefresh)
            {
                var charges = MonoSingleton<WeaponCharges>.Instance;
                if (charges != null) charges.MaxCharges();
            }
            if (player.dead) return;
            switch (status.Kind)
            {
                case PlayerStatusKind.HardDamage: player.ForceAntiHP(99f); break;
                case PlayerStatusKind.SpearLatched: spearedBody = player; player.slowMode = true; break;
                case PlayerStatusKind.PlatformerHit: Players.PlatformerSync.TakeHit(); break;
                case PlayerStatusKind.PlatformerBurned: Players.PlatformerSync.TakeHit(burned: true); break;
                case PlayerStatusKind.FullHeal:
                    player.ResetHardDamage();
                    player.GetHealth(FullHealRequest, silent: true);
                    break;
                case PlayerStatusKind.WaveRefresh:
                    player.ResetHardDamage();
                    player.exploded = false;
                    player.GetHealth(FullHealRequest, silent: true);
                    player.FullStamina();
                    break;
                case PlayerStatusKind.Parry: PresentParry(player, status); break;
            }
        }

        // The host's release cannot reach a player who lost the connection.
        private void ReleaseSpearedBody()
        {
            // Crouching under a low ceiling keeps its own slow.
            if (spearedBody != null) spearedBody.slowMode = spearedBody.crouching;
            spearedBody = null;
        }

        private static void PresentParry(NewMovement player, PlayerStatusEvent status)
        {
            if (status.Blessed)
            {
                // NewMovement.Parry minus the style a blessed enemy never gives.
                MonoSingleton<TimeController>.Instance.ParryFlash();
                player.exploded = false;
                player.GetHealth(FullHealRequest, silent: false);
                player.FullStamina();
                return;
            }
            var fists = MonoSingleton<FistControl>.Instance;
            if (status.WithFist && fists != null && fists.currentPunch != null && fists.currentPunch.isActiveAndEnabled)
                fists.currentPunch.Parry(false, null, status.Text);
            else player.Parry(null, status.Text);
        }

        // ---- Commits ------------------------------------------------------------

        private ushort GetLocalPlayerHealthCap()
        {
            if (localPlayer == null) return 100;
            var difficulty = localPlayer.difficulty;
            var restarts = localPlayer.sameCheckpointRestarts;
            return (ushort)(difficulty == 0 || (difficulty == 1 && restarts > 2) ? 200 : 100);
        }

        public void OnLocalPlayerVitalsChanged(NewMovement movement)
        {
            if (movement == localPlayer && network.IsConnected && IsNormalCoop && movement.dead && movement.deathSequence != null)
                movement.deathSequence.gameObject.SetActive(false);
            if (movement != localPlayer || !network.IsHost || applyingAuthoritativeVitals) return;
            var health = (ushort)Mathf.Clamp(movement.hp, 0, 200);
            network.SetAuthoritativePlayerVitals(network.LocalPlayerId, health, movement.dead || health == 0, PlayerVitalsCause.Sync, true);
        }

        private void OnPlayerLifecycleChanged(PlayerLifecycleUpdate update)
        {
            if (network.IsHost || update == null || update.PlayerId != network.LocalPlayerId) return;
            if (localPlayer == null)
            {
                pendingLocalVitals = update;
                return;
            }
            // A later commit replaces one that was waiting for a checkpoint.
            pendingLocalVitals = null;
            ApplyAuthoritativePlayerVitals(update);
        }

        private void ApplyAuthoritativePlayerVitals(PlayerLifecycleUpdate update)
        {
            if (update == null || localPlayer == null) return;
            if (partyRestartInProgress || partyReloadFromStart || CoopDeathPolicy.MustWaitForCheckpoint(
                SelectedGameMode, localPlayer.dead, update.IsDead, CheckpointCoordinator.HasPendingCommit))
            { pendingLocalVitals = update; return; }
            // Back in the room after a lost connection: the checkpoint the party
            // reached meanwhile arrives with the resync, right after this.
            if (localPlayer.dead && !update.IsDead && Time.unscaledTime < reviveHoldUntil)
            { pendingLocalVitals = update; return; }
            // Decided by the host just before it learned about the change of body.
            // The first-person health behind it takes no part in that.
            if (Players.PlatformerSync.Active && !localPlayer.dead)
            {
                if (update.Cause != PlayerVitalsCause.Sync && (update.IsDead || update.Health < localPlayer.hp))
                    Players.PlatformerSync.TakeHit(update.Cause == PlayerVitalsCause.EnemyBlast);
                else if (!update.IsDead) localPlayer.hp = update.Health;
                return;
            }
            if (localPlayer.hp == update.Health && localPlayer.dead == update.IsDead) return;
            applyingAuthoritativeVitals = true;
            try
            {
                var currentHealth = Mathf.Clamp(localPlayer.hp, 0, 200);
                if (update.IsDead && !localPlayer.dead)
                {
                    // Native code throws the body first and hurts it afterwards.
                    if (update.Cause == PlayerVitalsCause.EnemyBlast) enemyExplosionSync.LaunchForHit(update.Blast);
                    localPlayer.GetHurt(Math.Max(1, currentHealth), false, 1f, false, true, 0f, true);
                }
                else if (!update.IsDead && localPlayer.dead)
                {
                    localPlayer.Respawn();
                    if (localPlayer.rb != null) localPlayer.rb.velocity = Vector3.zero;
                }
                else if (update.Health < currentHealth) HurtLocalPlayer(currentHealth - update.Health, update);
                else if (update.Health > currentHealth)
                    localPlayer.GetHealth(update.Health - currentHealth, true, false, false);
                localPlayer.hp = update.Health;
            }
            finally
            {
                applyingAuthoritativeVitals = false;
            }
        }

        private void HurtLocalPlayer(int damage, PlayerLifecycleUpdate update)
        {
            switch (update.Cause)
            {
                case PlayerVitalsCause.EnemyBlast:
                    enemyExplosionSync.LaunchForHit(update.Blast);
                    localPlayer.GetHurt(damage, true, 1f, true, false, .35f, true);
                    return;
                case PlayerVitalsCause.EnemyHit:
                    localPlayer.GetHurt(damage, true, 1f, false, false, .35f, true);
                    return;
                case PlayerVitalsCause.Reported:
                    var hurt = Time.unscaledTime - reportedHurt.At <= 2f ? reportedHurt : new ReportedHurt { Invincible = true, ScoreLoss = 1f, HardDamage = .35f };
                    localPlayer.GetHurt(damage, hurt.Invincible, hurt.ScoreLoss, hurt.Explosion, false, hurt.HardDamage, true);
                    return;
                default:
                    localPlayer.GetHurt(damage, false, 0f, false, false, 0f, true);
                    return;
            }
        }

        private void ResetVitalsSession()
        {
            playerRewards.Clear();
            GuestCombat.Immunity.Clear();
            PlayerVitalsRequestAuthority.Reset();
            pendingHeal = pendingReduction = 0;
            hurtRequestImmuneUntil = nextVitalsFlush = reviveHoldUntil = 0f;
            reportedHurt = default(ReportedHurt);
        }
    }
}
