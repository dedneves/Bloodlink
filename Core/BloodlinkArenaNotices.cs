using System;
using System.IO;
using System.Text;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine.SceneManagement;

namespace ULTRAKILL.Bloodlink.Core
{
    public sealed partial class BloodlinkPlugin
    {
        internal void NotifyArenaReleased(int doors)
        {
            byte[] scene = Encoding.UTF8.GetBytes(SceneManager.GetActiveScene().name);
            if (scene.Length == 0 || scene.Length > 64) return;
            var payload = new byte[scene.Length + 3]; payload[0] = (byte)scene.Length;
            Buffer.BlockCopy(scene, 0, payload, 1, scene.Length);
            int count = Math.Min(1024, Math.Max(0, doors));
            payload[payload.Length - 2] = (byte)count; payload[payload.Length - 1] = (byte)(count >> 8);
            network.BroadcastReliable(MessageType.ArenaReleased, payload);
            ReceiveArenaReleased(payload);
        }
        private void ReceiveArenaReleased(byte[] payload)
        {
            if (payload == null || payload.Length < 4 || payload[0] == 0 || payload[0] > 64 || payload.Length != payload[0] + 3) throw new InvalidDataException("Invalid arena notice.");
            string scene = new UTF8Encoding(false, true).GetString(payload, 1, payload[0]);
            int count = payload[payload.Length - 2] | payload[payload.Length - 1] << 8;
            if (count > 1024) throw new InvalidDataException("Invalid gate count.");
            if (!string.Equals(scene, SceneManager.GetActiveScene().name, StringComparison.Ordinal)) return;
            AddSystemChat("arena-repaired", "COMBAT COMPLETE. RELEASING ROOM DOORS: " + count,
                "COMBATE CONCLUIDO. LIBERANDO AS PORTAS DA SALA: " + count, 0);
        }
    }
}
