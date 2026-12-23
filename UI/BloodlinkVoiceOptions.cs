using System;
using System.Collections.Generic;
using ULTRAKILL.Bloodlink.Voice;
using UnityEngine;
namespace ULTRAKILL.Bloodlink.Core
{
    public sealed partial class BloodlinkPlugin
    {
        private string VoiceMicrophoneLabel => voiceMicrophone.Value == "@default" ? "WINDOWS DEFAULT" : voiceMicrophone.Value == "@steam" ? "STEAM DEFAULT" : voiceMicrophone.Value;
        private string VoiceOutputLabel => voiceOutputDevice == null || voiceOutputDevice.Value == "@default"
            ? "WINDOWS DEFAULT" : voiceOutputName == null || string.IsNullOrEmpty(voiceOutputName.Value)
                ? voiceOutputDevice.Value : voiceOutputName.Value;
        private void ShowVoiceOutputDevices(int page)
        {
            string error;
            var devices = VoiceOutputDevice.Enumerate(out error);
            int pages = Math.Max(1, (devices.Count + 5) / 6);
            page = Mathf.Clamp(page, 0, pages - 1);
            var modal = OpenTerminalModal("VOICE OUTPUT", 470);
            TerminalLabel(modal, "LISTENING DEVICE // CHANGES WINDOWS OUTPUT", 24, 58, 472, 28, 15);
            if (!string.IsNullOrEmpty(error)) TerminalLabel(modal, "DEVICE ERROR: " + error, 24, 82, 472, 42, 14);
            for (int i = page * 6, row = 0; i < Math.Min(devices.Count, page * 6 + 6); i++, row++)
            {
                var device = devices[i];
                var selected = device.Id == voiceOutputDevice.Value;
                TerminalButton(modal, (selected ? "> " : "") + device.Name, 24, 98 + row * 44, 472, 38, () =>
                {
                    StopVoiceCapture(); StopVoiceMonitor();
                    string setError;
                    if (!VoiceOutputDevice.TrySetDefault(device.Id, out setError))
                    { TerminalModalError("OUTPUT ERROR: " + setError); return; }
                    voiceOutputChanged = true;
                    voiceOutputDevice.Value = device.Id;
                    voiceOutputName.Value = device.Name;
                    if (!string.IsNullOrEmpty(setError)) TerminalModalError(setError);
                    CloseTerminalModal();
                });
            }
            if (devices.Count == 0 && string.IsNullOrEmpty(error))
                TerminalLabel(modal, "NO ACTIVE WINDOWS OUTPUT DEVICES FOUND", 24, 104, 472, 40, 16);
            if (page > 0) TerminalButton(modal, "<", 24, 376, 100, 36, () => ShowVoiceOutputDevices(page - 1));
            if (page + 1 < pages) TerminalButton(modal, ">", 396, 376, 100, 36, () => ShowVoiceOutputDevices(page + 1));
            TerminalButton(modal, "WINDOWS DEFAULT", 150, 420, 220, 34, () =>
            {
                StopVoiceCapture(); StopVoiceMonitor();
                string restoreError;
                if (!VoiceOutputDevice.TryRestoreOriginalDefault(out restoreError))
                { TerminalModalError("OUTPUT ERROR: " + restoreError); return; }
                voiceOutputChanged = false;
                voiceOutputDevice.Value = "@default";
                voiceOutputName.Value = "WINDOWS DEFAULT";
                CloseTerminalModal();
            });
        }
        private void ShowVoiceMicrophones(int page)
        {
            StartVoiceMonitor();
            var devices = new List<string> { "@default", "@steam" };
            try { devices.AddRange(Microphone.devices); }
            catch (Exception error) { Logger.LogWarning("Microphone enumeration: " + error.Message); }
            int pages = Math.Max(1, (devices.Count + 5) / 6); page = Mathf.Clamp(page, 0, pages - 1);
            var modal = OpenTerminalModal("MICROPHONE", 470);
            TerminalLabel(modal, "SELECT INPUT // " + (page + 1) + "/" + pages, 24, 58, 472, 28, 16);
            for (int i = page * 6, row = 0; i < Math.Min(devices.Count, page * 6 + 6); i++, row++)
            {
                string device = devices[i]; string label = device == "@default" ? "WINDOWS DEFAULT" : device == "@steam" ? "STEAM DEFAULT" : device;
                if (device == voiceMicrophone.Value) label = "> " + label;
                TerminalButton(modal, label, 24, 98 + row * 44, 472, 38, () =>
                {
                    StopVoiceCapture(); StopVoiceMonitor();
                    voiceFault = false; voiceFaultMessage = ""; voiceFaultLogged = ""; voiceFaultRetryAt = 0f; voiceMicrophone.Value = device;
                    CloseTerminalModal();
                    if (showPanel) StartVoiceMonitor();
                });
            }
            if (page > 0) TerminalButton(modal, "<", 24, 376, 100, 36, () => ShowVoiceMicrophones(page - 1));
            if (page + 1 < pages) TerminalButton(modal, ">", 396, 376, 100, 36, () => ShowVoiceMicrophones(page + 1));
            TerminalButton(modal, "CANCEL", 150, 420, 220, 34, CloseTerminalModal);
        }
    }
}
