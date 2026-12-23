using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Configuration;
using Steamworks;
using ULTRAKILL.Bloodlink.Networking;
using ULTRAKILL.Bloodlink.Voice;
using UnityEngine;
using UnityEngine.InputSystem;
namespace ULTRAKILL.Bloodlink.Core
{
    public sealed partial class BloodlinkPlugin
    {
        private const int VoiceSampleRate = 24000;
        private enum VoiceBackend { None, Windows, Steam }
        private ConfigEntry<bool> voiceEnabled, voiceProximity, voiceOpenMicrophone;
        private ConfigEntry<float> voiceVolume;
        private ConfigEntry<KeyCode> voiceKey;
        private ConfigEntry<string> voiceMicrophone;
        private ConfigEntry<string> voiceOutputDevice, voiceOutputName;
        private readonly VoiceMicrophoneCapture microphoneCapture = new VoiceMicrophoneCapture();
        private readonly VoiceMicrophoneCapture microphoneMonitor = new VoiceMicrophoneCapture();
        private string voiceFaultMessage = "";
        private string voiceFaultLogged = "";
        private string voiceMonitorError = "";
        private bool voiceRecording, voiceOwnsRate, voiceFault, voiceRebinding;
        private bool voiceSpeaking, voiceMonitorActive, voiceOutputChanged;
        private VoiceBackend voiceBackend;
        private string voiceActiveDevice = "";
        private uint voiceSequence, previousVoiceRate;
        private float nextVoiceEnvironment, voiceFaultRetryAt, voiceSpeakStartedAt, voiceLastReceiveLogAt, voiceMonitorUntil;
        private int voiceSentFrames, voiceReceivedFrames;
        private readonly MemoryStream voiceCapture = new MemoryStream(16384);
        private readonly MemoryStream voiceDecoded = new MemoryStream(96000);
        private readonly Dictionary<uint, VoiceSpeaker> voiceSpeakers = new Dictionary<uint, VoiceSpeaker>();
        private readonly Dictionary<uint, float> voicePlayerVolumes = new Dictionary<uint, float>();
        private sealed class VoiceAssembly
        {
            internal uint Sequence, LastPlayed;
            internal byte Flags, Parts;
            internal byte[] Data;
            internal uint Seen;
            internal float Started;
        }
        private readonly Dictionary<uint, VoiceAssembly> voiceAssembly = new Dictionary<uint, VoiceAssembly>();
        private readonly DamageRequestRateLimiter voiceRate = new DamageRequestRateLimiter(256, 256);
        private void InitializeVoice()
        {
            voiceEnabled = Config.Bind("Voice", "Enabled", true, "Enable voice chat playback and transmission. Turn off to stop open-microphone capture as well.");
            voiceOpenMicrophone = Config.Bind("Voice", "OpenMicrophone", false, "Transmit without holding a key while connected, voice enabled and the game focused. Includes menus and chat. False uses PushToTalkKey.");
            voiceMicrophone = Config.Bind("Voice", "Microphone", "@default", "@default: Windows default, @steam: Steam-selected input, or an exact microphone device name.");
            voiceKey = Config.Bind("Voice", "PushToTalkKey", KeyCode.V, "Hold to speak. The key is read through both the legacy Input API and the Input System.");
            voiceOutputDevice = Config.Bind("Voice", "OutputDevice", "@default",
                "Windows playback endpoint used for incoming voice. Selecting a named endpoint changes the Windows default output and therefore all game audio.");
            voiceOutputName = Config.Bind("Voice", "OutputDeviceName", "WINDOWS DEFAULT",
                "Friendly name shown for the selected incoming-voice playback endpoint.");
            voiceVolume = Config.Bind("Voice", "Volume", 1f, new ConfigDescription("Incoming voice volume from 0 to 2.", new AcceptableValueRange<float>(0, 2)));
            voiceProximity = Config.Bind("Voice", "Proximity", true, "Spatial voices with distance attenuation and environmental effects.");
        }
        private bool LocalVoiceUnderwater()
        {
            if (localPlayer == null) return false;
            foreach (var water in localPlayer.touchingWaters)
                if (water != null && water.isActiveAndEnabled && water.isPlayerUnderWater) return true;
            return false;
        }
        private static bool LegacyInputWorks = true;
        private static bool LegacyKeyHeld(KeyCode key)
        {
            if (!LegacyInputWorks || key == KeyCode.None) return false;
            try { return Input.GetKey(key); }
            catch { LegacyInputWorks = false; return false; }
        }
        private static bool LegacyKeyDown(KeyCode key)
        {
            if (!LegacyInputWorks || key == KeyCode.None) return false;
            try { return Input.GetKeyDown(key); }
            catch { LegacyInputWorks = false; return false; }
        }
        private static bool LegacyAnyKeyDown()
        {
            if (!LegacyInputWorks) return false;
            try { return Input.anyKeyDown; }
            catch { LegacyInputWorks = false; return false; }
        }
        private static bool TryInputSystemKey(KeyCode code, out Key key)
        {
            key = Key.None;
            try
            {
                if (Enum.TryParse(code.ToString(), out key) && key != Key.None) return true;
                if (code >= KeyCode.Alpha0 && code <= KeyCode.Alpha9) { key = (Key)((int)Key.Digit0 + ((int)code - (int)KeyCode.Alpha0)); return true; }
                if (code >= KeyCode.Keypad0 && code <= KeyCode.Keypad9) { key = (Key)((int)Key.Numpad0 + ((int)code - (int)KeyCode.Keypad0)); return true; }
                switch (code)
                {
                    case KeyCode.Return: key = Key.Enter; return true;
                    case KeyCode.LeftControl: key = Key.LeftCtrl; return true;
                    case KeyCode.RightControl: key = Key.RightCtrl; return true;
                    case KeyCode.LeftShift: key = Key.LeftShift; return true;
                    case KeyCode.RightShift: key = Key.RightShift; return true;
                    case KeyCode.LeftAlt: key = Key.LeftAlt; return true;
                    case KeyCode.RightAlt: key = Key.RightAlt; return true;
                    case KeyCode.UpArrow: key = Key.UpArrow; return true;
                    case KeyCode.DownArrow: key = Key.DownArrow; return true;
                    case KeyCode.LeftArrow: key = Key.LeftArrow; return true;
                    case KeyCode.RightArrow: key = Key.RightArrow; return true;
                }
            }
            catch { }
            return false;
        }
        private static bool VoiceKeyHeld(KeyCode code)
        {
            if (LegacyKeyHeld(code)) return true;
            try
            {
                Key key;
                var keyboard = Keyboard.current;
                if (keyboard != null && TryInputSystemKey(code, out key))
                {
                    var control = keyboard[key];
                    return control != null && control.isPressed;
                }
            }
            catch { }
            return false;
        }
        private static bool VoiceKeyDown(KeyCode code)
        {
            if (LegacyKeyDown(code)) return true;
            try
            {
                Key key;
                var keyboard = Keyboard.current;
                if (keyboard != null && TryInputSystemKey(code, out key))
                {
                    var control = keyboard[key];
                    return control != null && control.wasPressedThisFrame;
                }
            }
            catch { }
            return false;
        }
        private static bool VoiceAnyKeyDown()
        {
            if (LegacyAnyKeyDown()) return true;
            try { return Keyboard.current != null && Keyboard.current.anyKey.wasPressedThisFrame; }
            catch { return false; }
        }
        private float VoiceInputLevel => voiceSpeaking ? microphoneCapture.Level : voiceMonitorActive ? microphoneMonitor.Level : microphoneCapture.Level;
        internal float GetVoicePlayerVolume(uint playerId)
        {
            float volume;
            return voicePlayerVolumes.TryGetValue(playerId, out volume) ? volume : 1f;
        }
        internal void SetVoicePlayerVolume(uint playerId, float volume)
        {
            if (playerId == 0) return;
            voicePlayerVolumes[playerId] = Mathf.Clamp(float.IsNaN(volume) || float.IsInfinity(volume) ? 1f : volume, 0f, 2f);
            // Muting must also hold for a sentence that starts before the next mix.
            if (voiceSpeakers.TryGetValue(playerId, out var speaker) && speaker != null) speaker.SetMixVolume(VoiceMixVolume(playerId));
        }
        internal bool IsVoicePlayerSpeaking(uint playerId)
        {
            VoiceSpeaker speaker;
            return voiceSpeakers.TryGetValue(playerId, out speaker) && speaker != null && speaker.LastAudio > 0f &&
                Time.unscaledTime - speaker.LastAudio < 0.6f;
        }
        internal bool IsLocalVoiceSpeaking => voiceSpeaking;
        internal bool IsLocalVoiceEnabled => voiceEnabled != null && voiceEnabled.Value;
        private void StopVoiceMonitor()
        {
            microphoneMonitor.Dispose();
            voiceMonitorActive = false;
            voiceMonitorUntil = 0f;
        }
        private void StartVoiceMonitor()
        {
            StopVoiceMonitor();
            if (voiceSpeaking)
            {
                voiceSpeaking = false;
                try { StopVoiceCaptureForRelease(); } catch (Exception error) { Logger.LogWarning("Voice: menu capture stop failed: " + error.Message); }
            }
            voiceMonitorUntil = Time.unscaledTime + 8f;
            voiceMonitorError = "";
        }
        private void UpdateVoiceMonitor()
        {
            // PTT owns the device while held. The menu monitor must never keep a
            // second Microphone clip open and make the real capture look silent.
            if (voiceSpeaking)
            {
                if (voiceMonitorActive) StopVoiceMonitor();
                return;
            }
            if (!showPanel || Time.unscaledTime >= voiceMonitorUntil)
            {
                if (voiceMonitorActive) StopVoiceMonitor();
                return;
            }
            var selected = voiceMicrophone.Value;
            if (selected == "@steam")
            {
                if (voiceMonitorActive) StopVoiceMonitor();
                return;
            }
            if (!voiceMonitorActive)
            {
                try { microphoneMonitor.Start(selected); voiceMonitorActive = true; voiceMonitorError = ""; }
                catch (Exception error) { voiceMonitorError = error.Message; StopVoiceMonitor(); return; }
            }
            try { microphoneMonitor.Poll(null); }
            catch (Exception error) { voiceMonitorError = error.Message; StopVoiceMonitor(); }
        }
        private void EnsureSteamVoiceRate()
        {
            if (!SteamClient.IsValid) return;
            var current = SteamUser.SampleRate;
            if (!voiceOwnsRate)
            {
                previousVoiceRate = current >= 11025 && current <= 48000 ? current : 48000;
                SteamUser.SampleRate = VoiceSampleRate;
                voiceOwnsRate = true;
            }
            else if (current != VoiceSampleRate) SteamUser.SampleRate = VoiceSampleRate;
        }
        private string lastValidatedVoiceMicrophone;
        private void UpdateVoice()
        {
            if (voiceRebinding && VoiceAnyKeyDown())
            {
                foreach (KeyCode key in Enum.GetValues(typeof(KeyCode)))
                    if (key >= KeyCode.Backspace && key < KeyCode.Mouse0 && VoiceKeyDown(key))
                    { if (key != KeyCode.Escape && key != KeyCode.Return) voiceKey.Value = key; voiceRebinding = false; break; }
            }
            UpdateVoiceMonitor();
            try
            {
                if (!network.IsConnected || !voiceEnabled.Value)
                { ResetVoice(network.IsConnected || voiceSessionOpen); voiceSessionOpen = network.IsConnected; return; }
                voiceSessionOpen = true;
                if (!SteamClient.IsValid)
                {
                    if (voiceFaultLogged != "steam")
                    {
                        voiceFaultLogged = "steam";
                        Logger.LogWarning("Voice chat is unavailable because Steam is not initialized; network voice cannot start.");
                    }
                    ResetVoice(); return;
                }
                if (voiceFault)
                {
                    if (Time.unscaledTime < voiceFaultRetryAt) { UpdateVoicePlayback(); return; }
                    voiceFault = false;
                }
                // USB/audio driver enumeration can block the Unity thread. A
                // selected device is validated once, not on every gameplay frame.
                // Native capture errors still handle removal during recording.
                if (network.IsHost && network.Players.Count <= 1)
                {
                    if (voiceRecording || voiceSpeaking || voiceBackend != VoiceBackend.None) StopVoiceCapture();
                    return;
                }
                var selectedMicrophone = voiceMicrophone.Value;
                if (selectedMicrophone == "@default" || selectedMicrophone == "@steam") lastValidatedVoiceMicrophone = null;
                else if (lastValidatedVoiceMicrophone != selectedMicrophone)
                {
                    var devices = Microphone.devices;
                    lastValidatedVoiceMicrophone = selectedMicrophone;
                    if (Array.IndexOf(devices, selectedMicrophone) < 0)
                    {
                        Logger.LogWarning("Voice microphone '" + selectedMicrophone + "' is unavailable; using the Windows default. Available: " +
                            (devices.Length == 0 ? "(none)" : string.Join(", ", devices)));
                        voiceMicrophone.Value = "@default";
                        selectedMicrophone = "@default";
                    }
                }
                // Push-to-talk remains available in the BLOODLINK menu so the
                // same V key can be used to verify the live input meter. Chat
                // typing and modal loading overlays still own the keyboard.
                bool speak = !voiceRebinding && !chatRebinding && Application.isFocused &&
                    (voiceOpenMicrophone.Value || (!chatTyping && !loadingOverlayInputActive && VoiceKeyHeld(voiceKey.Value)));
                if (speak && !voiceSpeaking)
                {
                    voiceSpeaking = true;
                    voiceSpeakStartedAt = Time.unscaledTime;
                    voiceActiveDevice = "";
                    Logger.LogInfo("Voice: capture started (selected=" + selectedMicrophone + ").");
                }
                if (speak)
                {
                    if (voiceBackend == VoiceBackend.None) StartVoiceBackend(selectedMicrophone);
                    if (voiceBackend == VoiceBackend.Windows)
                    {
                        if (!microphoneCapture.Active) StartVoiceBackend(selectedMicrophone);
                        else
                        {
                            try { microphoneCapture.Poll(voicePcmSender ?? (voicePcmSender = SendVoicePcm)); }
                            catch (Exception captureError)
                            {
                                FallbackVoice(captureError.Message);
                                UpdateVoicePlayback();
                                return;
                            }
                            // Captured, not sent: silence is not transmitted.
                            float silentSince = Mathf.Max(voiceSpeakStartedAt, microphoneCapture.LastDataAt);
                            if (Time.unscaledTime - silentSince > 2.5f)
                                FallbackVoice("the Windows microphone stopped producing samples");
                        }
                    }
                    else if (voiceBackend == VoiceBackend.Steam) DrainSteamVoice();
                }
                if (!speak && voiceSpeaking)
                {
                    voiceSpeaking = false;
                    StopVoiceCaptureForRelease();
                    Logger.LogInfo("Voice: capture stopped after " + Mathf.Max(0f, Time.unscaledTime - voiceSpeakStartedAt).ToString("0.0") +
                        " s; sent=" + voiceSentFrames + ", received=" + voiceReceivedFrames + ".");
                }
                UpdateVoicePlayback();
            }
            catch (Exception error)
            {
                FailVoice(error.Message);
            }
        }
        private void StartVoiceBackend(string selected)
        {
            StopVoiceMonitor();
            StopVoiceBackend();
            if (selected == "@steam")
            {
                try { StartSteamVoice(); }
                catch (Exception error)
                {
                    Logger.LogWarning("Voice: Steam voice failed (" + error.Message + "); trying the Windows default input.");
                    StartWindowsWithFallback("@default", error.Message);
                }
                return;
            }
            StartWindowsWithFallback(selected == "@default" ? "@default" : selected, "the selected microphone could not start");
        }
        private void StartWindowsVoice(string device)
        {
            microphoneCapture.Start(device);
            voiceBackend = VoiceBackend.Windows;
            voiceActiveDevice = device;
            Logger.LogInfo("Voice: Windows capture started with '" + (microphoneCapture.Device ?? "(default)") + "' at " +
                microphoneCapture.Frequency + " Hz, " + microphoneCapture.Channels + " channel(s).");
        }
        private void StartSteamVoice()
        {
            EnsureSteamVoiceRate();
            if (!voiceRecording) { SteamUser.VoiceRecord = true; voiceRecording = true; }
            voiceBackend = VoiceBackend.Steam;
            voiceActiveDevice = "@steam";
            Logger.LogInfo("Voice: Steam capture started (Steam-selected input).");
        }
        private bool StartWindowsWithFallback(string device, string reason)
        {
            try
            {
                StartWindowsVoice(device);
                if (device != "@default") Logger.LogWarning("Voice: using the Windows default input after " + reason + ".");
                return true;
            }
            catch (Exception firstError)
            {
                Logger.LogWarning("Voice: Windows capture failed for '" + device + "': " + firstError.Message);
                if (device != "@default")
                {
                    try
                    {
                        StartWindowsVoice("@default");
                        Logger.LogWarning("Voice: switched to the Windows default input after " + firstError.Message + ".");
                        return true;
                    }
                    catch (Exception defaultError)
                    {
                        Logger.LogWarning("Voice: Windows default capture also failed: " + defaultError.Message);
                    }
                }
            }
            try
            {
                StartSteamVoice();
                Logger.LogWarning("Voice: switched to Steam voice input after " + reason + ".");
                return true;
            }
            catch (Exception steamError)
            {
                FailVoice(steamError.Message);
                return false;
            }
        }
        private void FallbackVoice(string reason)
        {
            var previous = voiceBackend;
            var previousDevice = voiceActiveDevice;
            StopVoiceBackend();
            if (previous == VoiceBackend.Windows)
            {
                if (previousDevice != "@default")
                {
                    try
                    {
                        StartWindowsVoice("@default");
                        Logger.LogWarning("Voice: switched to the Windows default input after " + reason + ".");
                        return;
                    }
                    catch (Exception error) { reason = error.Message; }
                }
                try
                {
                    StartSteamVoice();
                    Logger.LogWarning("Voice: switched to Steam voice input after " + reason + ".");
                    return;
                }
                catch (Exception error) { reason = error.Message; }
            }
            FailVoice(reason);
        }
        private void FailVoice(string message)
        {
            voiceFault = true; voiceFaultMessage = message;
            voiceFaultRetryAt = Time.unscaledTime + 5f;
            try { StopVoiceCapture(); } catch (Exception stopError) { Logger.LogWarning("Voice capture cleanup: " + stopError.Message); }
            if (voiceFaultMessage != voiceFaultLogged)
            {
                voiceFaultLogged = voiceFaultMessage;
                Logger.LogError("Voice input failed: " + message + " Retrying in 5 seconds.");
                AddSystemChat("voice-input-error", "Microphone error: " + message + " Select an input in OPTIONS > MICROPHONE.",
                    "Erro no microfone: " + message + " Selecione uma entrada em OPTIONS > MICROPHONE.", 8f);
            }
        }
        private float VoiceMixVolume(uint player) => GetVoicePlayerVolume(player) *
            (float.IsNaN(voiceVolume.Value) || float.IsInfinity(voiceVolume.Value) ? 1f : Mathf.Clamp(voiceVolume.Value, 0f, 2f));
        private void UpdateVoicePlayback()
        {
            foreach (var speaker in voiceSpeakers.Values) speaker.TickEffects(Time.unscaledDeltaTime);
            if (Time.unscaledTime < nextVoiceEnvironment) return;
            nextVoiceEnvironment = Time.unscaledTime + .2f;
            var listener = localPlayer == null || localPlayer.cc == null ? Vector3.zero : Players.PlatformerSync.Active ? Players.PlatformerSync.Position : localPlayer.cc.transform.position;
            bool wet = LocalVoiceUnderwater();
            foreach (var pair in voiceSpeakers)
            {
                var volume = VoiceMixVolume(pair.Key);
                pair.Value.SetMixVolume(volume);
                if (Time.unscaledTime - pair.Value.LastAudio > .6f) { pair.Value.Clear(); continue; }
                PlayerSnapshot player;
                if (!network.SceneSnapshotSyncReady || !network.Players.TryGetValue(pair.Key, out player))
                {
                    // Voice must remain audible while snapshots are being rebuilt.
                    pair.Value.Fallback(volume, wet);
                    continue;
                }
                pair.Value.Environment(player.Position + Vector3.up, listener, wet, volume, voiceProximity.Value);
            }
        }
        private Action<byte[], int> voicePcmSender;
        private void SendVoicePcm(byte[] bytes, int count) => SendVoice(bytes, count, false, true);
        private void SendVoice(byte[] bytes, int count, bool adpcm = false, bool pcm = false)
        {
            if (bytes == null || count <= 0 || count > VoiceCodec.MaxCompressed) return;
            unchecked { if (++voiceSequence == 0) voiceSequence = 1; }
            int parts = (count + VoiceCodec.Chunk - 1) / VoiceCodec.Chunk;
            byte flags = (byte)((LocalVoiceUnderwater() ? 1 : 0) | (pcm ? 4 : adpcm ? 2 : 0));
            for (int i = 0; i < parts; i++)
            {
                var data = new byte[Math.Min(VoiceCodec.Chunk, count - i * VoiceCodec.Chunk)];
                Buffer.BlockCopy(bytes, i * VoiceCodec.Chunk, data, 0, data.Length);
                var payload = VoiceCodec.Encode(new VoiceFragment { Player = network.LocalPlayerId, Sequence = voiceSequence, Flags = flags, Part = (byte)i, Parts = (byte)parts, Total = (ushort)count, Data = data });
                if (network.IsHost) network.BroadcastUnreliable(MessageType.Voice, payload);
                else network.SendUnreliableToHost(MessageType.Voice, payload);
            }
            voiceSentFrames++;
            if (voiceSentFrames == 1)
                Logger.LogInfo("Voice: first outgoing frame sent (adpcm=" + adpcm + ", bytes=" + count + ", parts=" + parts + ").");
        }
        private void DrainSteamVoice()
        {
            for (int guard = 0; guard < 8 && SteamUser.HasVoiceData; guard++)
            {
                voiceCapture.Position = 0; voiceCapture.SetLength(0);
                int count = SteamUser.ReadVoiceData(voiceCapture);
                if (count <= 0) break;
                if (count > VoiceCodec.MaxCompressed)
                {
                    Logger.LogWarning("Voice: Steam voice chunk exceeded the protocol limit (" + count + " bytes); drained and discarded.");
                    continue;
                }
                SendVoice(voiceCapture.GetBuffer(), count);
            }
        }
        private void ReceiveVoice(uint sender, byte[] payload)
        {
            if (!network.IsConnected || payload == null || payload.Length > VoiceCodec.Chunk + 13 ||
                !voiceRate.TryAccept(sender, Time.unscaledTime)) return;
            VoiceFragment f;
            try { f = VoiceCodec.Decode(payload); }
            catch (Exception error) { Logger.LogDebug("Voice: discarded invalid fragment: " + error.Message); return; }
            if (network.IsHost)
            {
                if (!network.Players.ContainsKey(sender) || f.Player != sender) return;
                network.BroadcastUnreliable(MessageType.Voice, payload);
            }
            else if (sender != 1 || !network.Players.ContainsKey(f.Player)) return;
            if (!voiceEnabled.Value || f.Player == network.LocalPlayerId) return;
            if ((f.Flags & 4) != 0)
            {
                // Fixed PCM frames are independently complete; reorder before
                // playout instead of rejecting a late frame as already played.
                if (f.Parts != 1 || f.Total != 960 || f.Data.Length != 960) return;
                if (!voiceSpeakers.TryGetValue(f.Player, out var rawSpeaker))
                {
                    if (voiceSpeakers.Count >= 16) return;
                    voiceSpeakers.Add(f.Player, rawSpeaker = new VoiceSpeaker(f.Player, VoiceMixVolume(f.Player)));
                }
                rawSpeaker.Underwater = (f.Flags & 1) != 0;
                rawSpeaker.QueuePcm(f.Sequence, f.Data); voiceReceivedFrames++;
                return;
            }
            VoiceAssembly a;
            if (!voiceAssembly.TryGetValue(f.Player, out a))
            { if (voiceAssembly.Count >= 16) return; voiceAssembly.Add(f.Player, a = new VoiceAssembly()); }
            if (a.LastPlayed != 0 && unchecked((int)(f.Sequence - a.LastPlayed)) <= 0) return;
            if (a.Sequence != f.Sequence)
            {
                if (a.Sequence != 0 && unchecked((int)(f.Sequence - a.Sequence)) < 0) return;
                a.Sequence = f.Sequence; a.Parts = f.Parts; a.Flags = f.Flags; a.Data = new byte[f.Total]; a.Seen = 0; a.Started = Time.unscaledTime;
            }
            if (a.Data.Length != f.Total || a.Parts != f.Parts || a.Flags != f.Flags || Time.unscaledTime - a.Started > .35f) return;
            uint mask = 1u << f.Part; if ((a.Seen & mask) != 0) return;
            Buffer.BlockCopy(f.Data, 0, a.Data, f.Part * VoiceCodec.Chunk, f.Data.Length); a.Seen |= mask;
            if (a.Seen != (1u << a.Parts) - 1) return;
            uint previousPlayed = a.LastPlayed;
            a.LastPlayed = a.Sequence;
            try
            {
                if ((a.Flags & 6) == 0)
                {
                    if (!SteamClient.IsValid) return;
                    EnsureSteamVoiceRate();
                }
                voiceDecoded.Position = 0; voiceDecoded.SetLength(0);
                bool rawPcm = (a.Flags & 4) != 0;
                if (rawPcm && a.Data.Length != VoiceMicrophoneCapture.OutputSamples * 2) return;
                int decoded;
                if (rawPcm) { voiceDecoded.Write(a.Data, 0, a.Data.Length); decoded = a.Data.Length; }
                else decoded = (a.Flags & 2) != 0 ? VoiceAdpcm.Decode(a.Data, voiceDecoded) : SteamUser.DecompressVoice(a.Data, voiceDecoded);
                if (decoded <= 0 || decoded > 48000 || decoded > voiceDecoded.Length || decoded % 2 != 0) return;
                VoiceSpeaker speaker;
                if (!voiceSpeakers.TryGetValue(f.Player, out speaker)) voiceSpeakers.Add(f.Player, speaker = new VoiceSpeaker(f.Player, VoiceMixVolume(f.Player)));
                speaker.Underwater = (a.Flags & 1) != 0; int missing = 0;
                uint gap = unchecked(a.Sequence - previousPlayed);
                if (rawPcm && previousPlayed != 0 && gap > 1 && gap <= 4)
                    missing = (int)(gap - 1) * VoiceMicrophoneCapture.OutputSamples;
                speaker.Push(voiceDecoded.GetBuffer(), decoded, missing);
                voiceReceivedFrames++;
                if (Time.unscaledTime - voiceLastReceiveLogAt > 5f)
                {
                    voiceLastReceiveLogAt = Time.unscaledTime;
                    Logger.LogInfo("Voice: receiving player " + f.Player + " (adpcm=" + ((a.Flags & 2) != 0) + ", decoded=" + decoded + " bytes).");
                }
            }
            catch (Exception error) { Logger.LogWarning("Discarded invalid voice frame: " + error.Message); }
        }
        private void ForgetVoice(uint id)
        { VoiceSpeaker speaker; if (voiceSpeakers.TryGetValue(id, out speaker)) { speaker.Dispose(); voiceSpeakers.Remove(id); } voiceAssembly.Remove(id); voiceRate.Remove(id); voicePlayerVolumes.Remove(id); }
        private void StopVoiceBackend()
        {
            try { microphoneCapture.Dispose(); }
            catch (Exception error) { Logger.LogWarning("Voice: Windows capture cleanup failed: " + error.Message); }
            try
            {
                if (voiceRecording && SteamClient.IsValid) SteamUser.VoiceRecord = false;
            }
            catch (Exception error) { Logger.LogWarning("Voice: Steam capture cleanup failed: " + error.Message); }
            finally { voiceRecording = false; }
            try
            {
                if (voiceOwnsRate && SteamClient.IsValid && previousVoiceRate >= 11025 && previousVoiceRate <= 48000)
                    SteamUser.SampleRate = previousVoiceRate;
            }
            catch (Exception error) { Logger.LogWarning("Voice: sample-rate restore failed: " + error.Message); }
            finally { voiceOwnsRate = false; }
            voiceBackend = VoiceBackend.None;
        }
        private void StopVoiceCaptureForRelease()
        {
            var releasedBackend = voiceBackend;
            var releasedDevice = voiceActiveDevice;
            if (releasedBackend == VoiceBackend.Windows && microphoneCapture.Active)
            {
                try { microphoneCapture.Flush(SendVoicePcm); }
                catch (Exception error) { Logger.LogWarning("Voice: final microphone read failed: " + error.Message); }
            }
            StopVoiceBackend();
            if (releasedBackend == VoiceBackend.Steam || releasedDevice == "@steam")
            {
                // Drain any compressed tail that Steam produced immediately
                // before VoiceRecord was disabled.
                try { DrainSteamVoice(); } catch (Exception error) { Logger.LogWarning("Voice: final Steam read failed: " + error.Message); }
            }
            // After a PTT test inside OPTIONS, restore the live input meter.
            if (showPanel) voiceMonitorUntil = Time.unscaledTime + 8f;
        }
        private void StopVoiceCapture() { voiceSpeaking = false; StopVoiceBackend(); }
        // Offline this runs every frame; the listening device picked in OPTIONS goes
        // back to the Windows default only when a session really ends.
        private bool voiceSessionOpen;
        private void ResetVoice(bool restoreOutput = true)
        {
            if (voiceRecording || voiceOwnsRate || microphoneCapture.Active || voiceBackend != VoiceBackend.None)
                try { StopVoiceBackend(); } catch (Exception error) { Logger.LogWarning("Voice cleanup: " + error.Message); }
            voiceSpeaking = false;
            foreach (var speaker in voiceSpeakers.Values) speaker.Dispose();
            voiceSpeakers.Clear(); voiceAssembly.Clear(); voiceRate.Clear();
            if (!network.IsConnected) voicePlayerVolumes.Clear();
            if (!network.IsConnected)
            {
                voiceFault = false; voiceFaultMessage = ""; voiceFaultLogged = ""; voiceFaultRetryAt = 0f;
                voiceSequence = 0; voiceSentFrames = 0; voiceReceivedFrames = 0;
                voiceActiveDevice = ""; voiceLastReceiveLogAt = 0f;
                // Leaving a session must not leave the user's Windows output
                // endpoint pointing at the listening device they picked here.
                if (voiceOutputChanged && restoreOutput)
                {
                    voiceOutputChanged = false;
                    string restoreError;
                    if (!VoiceOutputDevice.TryRestoreOriginalDefault(out restoreError))
                        Logger.LogWarning("Voice output restore failed: " + restoreError);
                    voiceOutputDevice.Value = "@default";
                    voiceOutputName.Value = "WINDOWS DEFAULT";
                }
            }
        }
    }
}

