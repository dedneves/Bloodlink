using System;
namespace ULTRAKILL.Bloodlink.Voice
{
    // One bounded ring per speaker, no allocations or Unity calls in Read.
    internal sealed class VoicePcmBuffer
    {
        private const int Rate = 24000, StartSamples = 960, MaxBacklog = 12000;
        private readonly object gate = new object();
        private readonly float[] samples = new float[Rate * 2];
        private int read, count, waiting;
        private bool primed;
        private float last, envelope, gain = 1f;
        internal volatile float Gain = 2f;
        internal void Clear()
        {
            lock (gate) { read = count = waiting = 0; primed = false; }
            // Keep last output: the audio callback fades out instead of stepping
            // instantly from a nonzero sample to silence when a speaker idles.
        }
        private void Append(float value)
        {
            samples[(read + count) % samples.Length] = value; count++;
        }
        internal void Write(byte[] pcm, int length, int missingSamples = 0)
        {
            if (pcm == null || length <= 0 || length > pcm.Length || (length & 1) != 0) return;
            lock (gate)
            {
                int incoming = length / 2;
                missingSamples = Math.Min(1440, Math.Max(0, missingSamples));
                if (incoming + missingSamples > samples.Length) return;
                if (count + incoming + missingSamples > MaxBacklog)
                {
                    int keep = Math.Max(0, StartSamples - incoming - missingSamples);
                    int drop = Math.Max(0, count - keep);
                    read = (read + drop) % samples.Length; count -= drop;
                    primed = false; envelope = 0; waiting = 0; // restart through the fade, not a hard splice
                }
                float tail = count > 0 ? samples[(read + count - 1) % samples.Length] : 0;
                for (int i = 0; i < missingSamples; i++) Append(tail * Math.Max(0f, 1f - (i + 1) / 64f));
                for (int i = 0; i < incoming; i++)
                {
                    float value = (short)(pcm[i * 2] | pcm[i * 2 + 1] << 8) / 32768f;
                    if (missingSamples > 0 && i < 64) value *= (i + 1) / 64f;
                    Append(value);
                }
            }
        }
        internal void Read(float[] output)
        {
            lock (gate)
            {
                int startup = Math.Min(MaxBacklog, Math.Max(StartSamples, output.Length + 480));
                float target = Gain;
                if (float.IsNaN(target) || float.IsInfinity(target)) target = 1f;
                target = Math.Max(0, Math.Min(6, target));
                for (int i = 0; i < output.Length; i++)
                {
                    gain += (target - gain) * .002f;
                    if (!primed && count > 0)
                    {
                        waiting++;
                        // Also play short PTT utterances that never fill the
                        // 40 ms startup window.
                        if (count >= startup || waiting >= StartSamples) { primed = true; waiting = 0; }
                    }
                    if (!primed || count == 0)
                    {
                        primed = false; envelope = 0;
                        last *= .97f;
                        if (Math.Abs(last) < .00001f) last = 0;
                        output[i] = last;
                        continue;
                    }
                    envelope = Math.Min(1f, envelope + 1f / 128f);
                    float value = samples[read] * gain * envelope;
                    read = (read + 1) % samples.Length; count--;
                    // Preserve normal speech linearly. Only overloads enter a
                    // wide soft knee that asymptotes to 1.0: with the reduced
                    // default gain this is a safety net, not a constant clamp.
                    float magnitude = Math.Abs(value);
                    if (magnitude > .9f)
                        value = Math.Sign(value) * (.9f + .1f * (1f - 1f / (1f + (magnitude - .9f) / .3f)));
                    last = value; output[i] = value;
                }
            }
        }
    }
}
