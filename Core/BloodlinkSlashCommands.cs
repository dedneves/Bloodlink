using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using ULTRAKILL.Bloodlink.Levels;
using ULTRAKILL.Bloodlink.Networking;
using ULTRAKILL.Cheats;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ULTRAKILL.Bloodlink.Core
{
    public sealed partial class BloodlinkPlugin
    {
        private enum SlashCheat : byte { Doors = 1, God, Noclip, Fly, Heal, Kill }
        private readonly HashSet<uint> cheatGod = new HashSet<uint>(), cheatNoclip = new HashSet<uint>(), cheatFly = new HashSet<uint>();
        private readonly DamageRequestRateLimiter cheatRate = new DamageRequestRateLimiter(4, 2);
        private bool allowClientCheats, localGodCheat, localNoclipCheat, localFlyCheat;
        internal bool HasSlashGod(uint id) => cheatGod.Contains(id);
        internal bool HasSlashTraversal(uint id) => cheatNoclip.Contains(id) || cheatFly.Contains(id);
        private void CheatReply(string english, string portuguese = null) => AddSystemChat("slash-" + english, english, portuguese ?? english, 0);
        private bool TrySlashCommand(string text)
        {
            if (!text.StartsWith("/", StringComparison.Ordinal)) return false;
            var args = text.Substring(1).Trim().ToLowerInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (args.Length == 0) return true;
            string key = args[0];
            if (key == "help" || key == "ajuda")
            { CheatReply("/open doors | /godmode [on/off] | /noclip [on/off] | /fly [on/off] | /heal | /killall | /cheats on/off (HOST)", "/abrir portas | /god [on/off] | /noclip [on/off] | /voar [on/off] | /curar | /matartodos | /cheats on/off (HOST)"); return true; }
            if (key == "cheats")
            {
                if (!network.IsHost) { CheatReply("Only the host can change cheat permissions.", "Somente o host pode liberar cheats."); return true; }
                if (args.Length != 2 || (args[1] != "on" && args[1] != "off")) { CheatReply("/cheats on | /cheats off"); return true; }
                allowClientCheats = args[1] == "on";
                if (!allowClientCheats)
                    foreach (var id in cheatGod.Concat(cheatNoclip).Concat(cheatFly).Distinct().Where(id => id != network.LocalPlayerId).ToArray())
                        foreach (var kind in new[] { SlashCheat.God, SlashCheat.Noclip, SlashCheat.Fly }) GrantSlash(id, kind, false);
                CheatReply("Client cheats: " + (allowClientCheats ? "ON" : "OFF"), "Cheats dos clientes: " + (allowClientCheats ? "LIGADOS" : "DESLIGADOS")); return true;
            }
            SlashCheat command;
            if ((key == "abrir" && args.Length == 2 && args[1] == "portas") || (key == "open" && args.Length == 2 && args[1] == "doors") || key == "opendoors") command = SlashCheat.Doors;
            else if (key == "god" || key == "godmode") command = SlashCheat.God;
            else if (key == "noclip") command = SlashCheat.Noclip;
            else if (key == "fly" || key == "voar") command = SlashCheat.Fly;
            else if (key == "heal" || key == "curar") command = SlashCheat.Heal;
            else if (key == "killall" || key == "matartodos") command = SlashCheat.Kill;
            else { CheatReply("Unknown command. Type /help", "Comando desconhecido. Digite /ajuda"); return true; }
            byte mode = 2;
            if (command == SlashCheat.God || command == SlashCheat.Noclip || command == SlashCheat.Fly)
            {
                if (args.Length > 2 || (args.Length == 2 && args[1] != "on" && args[1] != "off")) { CheatReply("Use on/off, or no argument to toggle.", "Use on/off, ou nada para alternar."); return true; }
                if (args.Length == 2) mode = args[1] == "on" ? (byte)1 : (byte)0;
            }
            if (network.IsHost) ExecuteSlash(network.LocalPlayerId, command, mode);
            else if (!network.SendToHost(MessageType.CheatRequest, new[] { (byte)command, mode })) CheatReply("Command could not be sent.", "Não foi possível enviar o comando.");
            return true;
        }
        private void ReceiveSlash(uint sender, byte[] data, bool reply)
        {
            if (reply)
            {
                if (network.IsHost || sender != 1 || data == null || data.Length != 3 || data[0] < 1 || data[0] > 6 || data[1] > 1 || data[2] > 2) return;
                var kind = (SlashCheat)data[0];
                if (data[2] == 0) { CheatReply("Cheat denied or unavailable. The host can allow it with /cheats on.", "Cheat negado ou indisponível. O host libera com /cheats on."); return; }
                if (data[2] == 2) { MarkSlashCheated(); CheatReply("Command completed.", "Comando executado."); return; }
                try { ApplySlashLocal(kind, data[1] != 0); }
                catch (Exception error)
                {
                    Logger.LogWarning("Cheat application failed: " + error.Message); CheatReply("Native cheat unavailable.", "Cheat do jogo indisponível.");
                    if (data[1] == 1) network.SendToHost(MessageType.CheatRequest, new[] { (byte)kind, (byte)0 });
                }
                return;
            }
            if (!network.IsHost || data == null || data.Length != 2 || data[0] < 1 || data[0] > 6 || data[1] > 2 || !cheatRate.TryAccept(sender, Time.unscaledTime)) return;
            ExecuteSlash(sender, (SlashCheat)data[0], data[1]);
        }
        private void ExecuteSlash(uint actor, SlashCheat kind, byte mode)
        {
            // Turning a mode off must remain available after death, while a
            // map changes, or after permissions were revoked.
            if (kind == SlashCheat.God || kind == SlashCheat.Noclip || kind == SlashCheat.Fly)
            {
                var active = kind == SlashCheat.God ? cheatGod : kind == SlashCheat.Noclip ? cheatNoclip : cheatFly;
                if (mode == 0 || (mode == 2 && active.Contains(actor)))
                {
                    try { GrantSlash(actor, kind, false); }
                    catch (Exception error) { Logger.LogWarning("Cheat disable failed: " + error.Message); ReplySlash(actor, kind, false, 0); }
                    return;
                }
            }
            if (!network.SceneSnapshotSyncReady || SceneLoadPatch.BlocksSharedWorldSimulation || !string.IsNullOrEmpty(SceneHelper.PendingScene) ||
                !network.Players.TryGetValue(actor, out var player) || player.Health == 0 ||
                (actor != network.LocalPlayerId && (!allowClientCheats || !network.HasFreshPlayerSnapshot(actor, 1f))))
            { ReplySlash(actor, kind, false, 0); return; }
            try
            {
                if (kind == SlashCheat.God || kind == SlashCheat.Noclip || kind == SlashCheat.Fly)
                {
                    var set = kind == SlashCheat.God ? cheatGod : kind == SlashCheat.Noclip ? cheatNoclip : cheatFly;
                    bool enabled = mode == 2 ? !set.Contains(actor) : mode == 1;
                    if (enabled && kind == SlashCheat.Noclip && cheatFly.Contains(actor)) GrantSlash(actor, SlashCheat.Fly, false);
                    if (enabled && kind == SlashCheat.Fly && cheatNoclip.Contains(actor)) GrantSlash(actor, SlashCheat.Noclip, false);
                    GrantSlash(actor, kind, enabled); return;
                }
                MarkSlashCheated();
                if (kind == SlashCheat.Heal) network.SetAuthoritativePlayerVitals(actor, network.MaximumPlayerHealth, false);
                else if (kind == SlashCheat.Doors) OpenSlashDoors(actor, actor == network.LocalPlayerId && localPlayer != null ? localPlayer.transform.position : player.Position);
                else if (kind == SlashCheat.Kill)
                    foreach (var enemy in UnityEngine.Object.FindObjectsOfType<EnemyIdentifier>())
                        if (enemy != null && !enemy.dead && !enemy.isBoss && enemy.GetComponentInChildren<BossIdentifier>(true) == null && (enemy.transform.position - player.Position).sqrMagnitude < 80f * 80f) enemy.InstaKill();
                ReplySlash(actor, kind, true, 2);
            }
            catch (Exception error) { Logger.LogWarning("Slash command failed: " + error); ReplySlash(actor, kind, false, 0); }
        }
        private void ReplySlash(uint actor, SlashCheat kind, bool enabled, byte status)
        {
            if (actor == network.LocalPlayerId)
            { if (status == 1) ApplySlashLocal(kind, enabled); else { if (status == 0) CheatReply("Cheat unavailable.", "Cheat indisponível."); else CheatReply("Command completed.", "Comando executado."); } }
            else network.SendToPlayer(actor, MessageType.CheatReply, new[] { (byte)kind, enabled ? (byte)1 : (byte)0, status });
        }
        private void GrantSlash(uint actor, SlashCheat kind, bool enabled)
        {
            var set = kind == SlashCheat.God ? cheatGod : kind == SlashCheat.Noclip ? cheatNoclip : cheatFly;
            if (enabled) { set.Add(actor); MarkSlashCheated(); } else set.Remove(actor);
            try { ReplySlash(actor, kind, enabled, 1); } catch { set.Remove(actor); throw; }
        }
        private void MarkSlashCheated()
        {
            if (MonoSingleton<AssistController>.TryGetInstance(out var assist)) assist.cheatsEnabled = true;
        }
        private void ApplySlashLocal(SlashCheat kind, bool enabled)
        {
            var manager = MonoSingleton<CheatsManager>.Instance;
            if (manager == null) throw new InvalidOperationException("CheatsManager unavailable.");
            ICheat cheat = kind == SlashCheat.God ? (ICheat)manager.GetCheatInstance<Invincibility>() : kind == SlashCheat.Noclip ? (ICheat)manager.GetCheatInstance<Noclip>() : manager.GetCheatInstance<Flight>();
            if (cheat == null) throw new InvalidOperationException("Native cheat unavailable.");
            manager.SetCheatActive(cheat, enabled, false);
            if (kind == SlashCheat.God) localGodCheat = enabled;
            else if (kind == SlashCheat.Noclip) localNoclipCheat = enabled;
            else localFlyCheat = enabled;
            var set = kind == SlashCheat.God ? cheatGod : kind == SlashCheat.Noclip ? cheatNoclip : cheatFly;
            if (enabled) { set.Add(network.LocalPlayerId); MarkSlashCheated(); } else set.Remove(network.LocalPlayerId);
            CheatReply(kind + ": " + (enabled ? "ON" : "OFF"));
        }
        private void OpenSlashDoors(uint actor, Vector3 position)
        {
            GoreZone zone = null;
            if (Physics.Raycast(position, Vector3.down, out var floor, 12f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) zone = floor.collider.GetComponentInParent<GoreZone>();
            Bounds bounds = default; bool hasBounds = false;
            if (zone != null)
                foreach (var collider in zone.GetComponentsInChildren<Collider>())
                    if (collider != null && !collider.isTrigger && collider.GetComponentInParent<GoreZone>() == zone && collider.GetComponentInParent<EnemyIdentifier>() == null && collider.GetComponentInParent<NewMovement>() == null)
                    { if (!hasBounds) { bounds = collider.bounds; hasBounds = true; } else bounds.Encapsulate(collider.bounds); }
            if (hasBounds) bounds.Expand(6f);
            int count = 0;
            foreach (var door in UnityEngine.Object.FindObjectsOfType<Door>())
            {
                var at = door.transform.position;
                if (door.gameObject.scene != SceneManager.GetActiveScene() || (at - position).sqrMagnitude > 80f * 80f ||
                    (hasBounds ? !bounds.Contains(at) : Mathf.Abs(at.y - position.y) > 12f || (at - position).sqrMagnitude > 35f * 35f)) continue;
                door.Unlock(); if (door.noPass != null) door.noPass.SetActive(false); door.openLocks = door.locks.Count;
                door.requests = Mathf.Max(1, door.requests); door.ForceStartOpen(true);
                RoomStreaming.OpenForPlayer(door, actor, true, true);
                BroadcastDoorMutation(door, DoorMutation.Open, true, true); count++;
            }
            CheatReply("Opened room doors: " + count, "Portas da sala abertas: " + count);
        }
        private void UpdateSlashCheats()
        {
            if (!network.IsConnected)
            {
                if (localGodCheat || localNoclipCheat || localFlyCheat || cheatGod.Count != 0 || cheatNoclip.Count != 0 || cheatFly.Count != 0) ResetSlashCheats();
                return;
            }
            if (network.IsHost) { foreach (var id in cheatNoclip) network.AllowPlayerReposition(id); foreach (var id in cheatFly) network.AllowPlayerReposition(id); }
        }
        private void ResetSlashCheats()
        {
            foreach (var kind in new[] { SlashCheat.Noclip, SlashCheat.Fly, SlashCheat.God })
                if (kind == SlashCheat.God ? localGodCheat : kind == SlashCheat.Noclip ? localNoclipCheat : localFlyCheat)
                    try { ApplySlashLocal(kind, false); } catch (Exception error) { Logger.LogWarning("Cheat cleanup: " + error.Message); }
            cheatGod.Clear(); cheatNoclip.Clear(); cheatFly.Clear(); cheatRate.Clear(); allowClientCheats = false;
            localGodCheat = localNoclipCheat = localFlyCheat = false;
        }
        [HarmonyPatch(typeof(Flight), "Update")]
        private static class SlashFlightUiPatch
        {
            private static bool Prefix()
            {
                if (Instance == null || !Instance.IsUiInputLocked) return true;
                var player = MonoSingleton<NewMovement>.Instance;
                if (player != null && player.rb != null) player.rb.velocity = Vector3.zero;
                return false;
            }
        }
        [HarmonyPatch(typeof(Noclip), "UpdateTick")]
        private static class SlashNoclipUiPatch
        {
            private static bool Prefix(ref Vector3 __result)
            { if (Instance == null || !Instance.IsUiInputLocked) return true; __result = Vector3.zero; return false; }
        }
    }
}
