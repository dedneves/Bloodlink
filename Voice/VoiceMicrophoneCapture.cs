using System;
using UnityEngine;
namespace ULTRAKILL.Bloodlink.Voice
{
    internal sealed class VoiceMicrophoneCapture : IDisposable
    {
        // 20 ms of PCM16 at 24 kHz: one 960-byte payload, no codec
        // quantization noise and no multi-fragment assembly for Windows input.
        internal const int OutputSamples = 480;
        internal const int OutputRate = 24000;
        private AudioClip clip;
        private string device;
        private int readFrame, captureFrames, channels;
        private float[] input;
        private readonly float[] output = new float[OutputSamples];
        private float autoGain = 1f;
        private int silentFrames;
        // Reused: the receiver of the callback copies what it keeps.
        private readonly byte[] encoded = new byte[OutputSamples * 2];
        internal float Level { get; private set; }
        internal bool Active => clip != null;
        internal string Device => device;
        internal int CapturedFrames { get; private set; }
        internal float LastDataAt { get; private set; }
        internal int Frequency { get; private set; }
        internal int Channels { get; private set; }
        internal void Start(string selected)
        {
            Dispose();
            device = selected == "@default" ? null : selected;
            if (device != null && Array.IndexOf(Microphone.devices, device) < 0)
            {
                // A device can disappear between enumeration and PTT. Falling
                // back to the Windows default is safer than failing the whole
                // voice session when a headset is reconnected.
                Debug.LogWarning("Bloodlink voice: microphone '" + device + "' is unavailable; using Windows default.");
                device = null;
            }
            int min, max;
            Microphone.GetDeviceCaps(device, out min, out max);
            if (min < 0) min = 0;
            if (max < min) max = min;
            int rate = max > 0 ? Mathf.Clamp(OutputRate, Mathf.Max(8000, min), Mathf.Max(8000, max)) : OutputRate;
            clip = Microphone.Start(device, true, 2, rate);
            if (clip == null) throw new InvalidOperationException("Microphone could not start. Check Windows microphone permissions and the selected input.");
            channels = clip.channels;
            Frequency = clip.frequency;
            Channels = channels;
            if (channels < 1 || channels > 8 || Frequency < 8000 || Frequency > 192000 || clip.samples < 1)
            {
                Dispose();
                throw new InvalidOperationException("Unsupported microphone format (" + Frequency + " Hz, " + channels + " channels).");
            }
            // Resample whatever the device provides to the fixed network rate.
            captureFrames = Mathf.Max(1, Mathf.RoundToInt(OutputSamples * (float)Frequency / OutputRate));
            input = new float[captureFrames * channels];
            readFrame = 0; CapturedFrames = 0; LastDataAt = 0f; autoGain = 1f; silentFrames = 0;
        }
        internal bool Poll(Action<byte[], int> send)
        {
            if (clip == null) return false;
            int position = Microphone.GetPosition(device);
            if (position < 0) return false;
            if (!Microphone.IsRecording(device)) throw new InvalidOperationException("Microphone stopped unexpectedly.");
            int available = (position - readFrame + clip.samples) % clip.samples;
            // Discard old capture after a stalled frame instead of bursting
            // seconds of audio in a single update.
            if (available > captureFrames * 8)
            {
                readFrame = (position - captureFrames + clip.samples) % clip.samples;
                available = captureFrames;
            }
            bool sent = false;
            for (int frames = 0; frames < 8 && available >= captureFrames; frames++)
            {
                if (!clip.GetData(input, readFrame)) throw new InvalidOperationException("Cannot read the selected microphone.");
                SendFrame(send);
                readFrame = (readFrame + captureFrames) % clip.samples;
                available -= captureFrames;
                sent = true;
            }
            return sent;
        }
        // Read the final partial frame when PTT is released. The unused tail is
        // zero padded so the last syllable is not cut off by disposal.
        internal void Flush(Action<byte[], int> send)
        {
            if (clip == null || input == null) return;
            int position = Microphone.GetPosition(device);
            if (position < 0) return;
            int available = (position - readFrame + clip.samples) % clip.samples;
            if (available <= 0) return;
            if (available > captureFrames) available = captureFrames;
            if (!clip.GetData(input, readFrame)) return;
            for (int index = available * channels; index < input.Length; index++) input[index] = 0f;
            SendFrame(send);
            readFrame = (readFrame + available) % clip.samples;
        }
        private void SendFrame(Action<byte[], int> send)
        {
            float peak = 0f;
            for (int i = 0; i < output.Length; i++)
            {
                float source = i * (captureFrames - 1f) / (output.Length - 1f);
                int left = (int)source;
                int right = Math.Min(left + 1, captureFrames - 1);
                float fraction = source - left;
                float a = 0f, b = 0f;
                for (int channel = 0; channel < channels; channel++)
                {
                    a += input[left * channels + channel];
                    b += input[right * channels + channel];
                }
                output[i] = Mathf.Lerp(a, b, fraction) / channels;
                peak = Mathf.Max(peak, Mathf.Abs(output[i]));
            }
            Level = Mathf.Lerp(Level, peak, 0.5f);
            CapturedFrames++;
            LastDataAt = Time.unscaledTime;
            if (send == null) return;
            // Slow-attack automatic gain only lifts quiet capture (up to ~3.5x);
            // loud speech passes through unmodified and the final clamp stays.
            if (peak > .0001f)
            {
                float wanted = Mathf.Min(3.5f, .65f / peak);
                autoGain = autoGain > wanted ? wanted : Mathf.Lerp(autoGain, wanted, .05f);
            }
            // Below the gate the payload is silence: quiet rooms stop costing
            // 50 packets per second per open microphone without hard-gating
            // syllables (the threshold is about -48 dBFS).
            bool gated = peak * autoGain < .004f;
            silentFrames = gated ? silentFrames + 1 : 0;
            // A quarter second of silence closes the utterance; after it an open
            // microphone in a quiet room sends nothing until someone speaks.
            if (silentFrames > 12) return;
            for (int i = 0; i < output.Length; i++)
            {
                float value = output[i];
                if (float.IsNaN(value) || float.IsInfinity(value)) value = 0;
                if (!gated) value *= autoGain;
                else value = 0f;
                short sample = (short)Mathf.RoundToInt(Mathf.Clamp(value, -1f, 1f) * 32767f);
                encoded[i * 2] = (byte)sample; encoded[i * 2 + 1] = (byte)(sample >> 8);
            }
            send(encoded, encoded.Length);
        }
        public void Dispose()
        {
            var previous = clip;
            var previousDevice = device;
            clip = null; input = null; device = null; Level = 0f;
            if (previous != null)
            {
                try { Microphone.End(previousDevice); }
                catch (Exception error) { Debug.LogWarning("Bloodlink voice: microphone stop failed: " + error.Message); }
                finally { UnityEngine.Object.Destroy(previous); }
            }
        }
    }
}
