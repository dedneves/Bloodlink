using System;
using ULTRAKILL.Bloodlink.Voice;

internal static partial class Program
{
    private static void VoicePcmBufferChecks()
    {
        var loud = new byte[960];
        for (var i = 0; i < 480; i++) { var s = (short)(Math.Sin(i * .12) * 30000); loud[i * 2] = (byte)s; loud[i * 2 + 1] = (byte)(s >> 8); }
        var tone = new byte[960];
        for (var i = 0; i < 480; i++) { var s = (short)(Math.Cos(i * .1) * 13000); tone[i * 2] = (byte)s; tone[i * 2 + 1] = (byte)(s >> 8); }
        var output = new float[480];

        // A loud frame under the default gain must stay inside [-1, 1]: the
        // wide soft knee asymptotes to 1.0 instead of wrapping or hard-clipping.
        var buffer = new VoicePcmBuffer();
        buffer.Write(loud, loud.Length); buffer.Write(loud, loud.Length);
        buffer.Read(output);
        foreach (var value in output) Assert(value >= -1f && value <= 1f, "voice output stays inside [-1, 1] under the soft knee");

        // Extreme gain requests are clamped inside the buffer, never multiplied
        // up to 24x like the previous default curve.
        buffer.Gain = 100f; buffer.Clear();
        buffer.Write(loud, loud.Length); buffer.Write(loud, loud.Length);
        buffer.Read(output);
        float peak = 0f;
        foreach (var value in output) peak = Math.Max(peak, Math.Abs(value));
        Assert(peak <= 1f, "gain clamp keeps extreme volume requests bounded (peak=" + peak + ")");

        // The attack envelope ramps the start of an utterance instead of
        // stepping to full amplitude and clicking. A fresh buffer starts at
        // unity gain and zero envelope (Clear deliberately keeps both so a
        // resumed speaker fades instead of clicking).
        var fresh = new VoicePcmBuffer();
        fresh.Write(tone, tone.Length); fresh.Write(tone, tone.Length);
        var head = new float[64];
        fresh.Read(head);
        var headPeak = 0f; for (var i = 0; i < 16; i++) headPeak = Math.Max(headPeak, Math.Abs(head[i]));
        var tailPeak = 0f; for (var i = 32; i < 64; i++) tailPeak = Math.Max(tailPeak, Math.Abs(head[i]));
        Assert(headPeak <= tailPeak, "voice envelope ramps up instead of clicking");

        // Concealed missing frames fade out the previous tail; the ring never
        // produces NaN or out-of-range samples even under backlog pressure.
        buffer.Gain = 2f; buffer.Clear();
        for (var i = 0; i < 40; i++) buffer.Write(tone, tone.Length);
        for (var i = 0; i < 8; i++)
        {
            buffer.Read(output);
            foreach (var value in output) Assert(!float.IsNaN(value) && !float.IsInfinity(value) && value >= -1f && value <= 1f,
                "voice buffer stays bounded under backlog pressure");
        }
    }
}
