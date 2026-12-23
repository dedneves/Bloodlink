using System;
using System.IO;
using ULTRAKILL.Bloodlink.Networking;
using ULTRAKILL.Bloodlink.Voice;

internal static partial class Program
{
    private static void VoiceChecks()
    {
        var samples = new float[960];
        for (var i = 0; i < samples.Length; i++) samples[i] = (float)Math.Sin(i * 0.071) * 0.35f;
        var encoded = VoiceAdpcm.Encode(samples);
        Assert(encoded.Length == 6 + samples.Length / 2, "ADPCM frame carries one header and one nibble per sample");
        using (var decoded = new MemoryStream())
        {
            var bytes = VoiceAdpcm.Decode(encoded, decoded);
            Assert(bytes == samples.Length * 2 && decoded.Length == bytes, "ADPCM decode returns the expected PCM16 size");
            decoded.Position = 0;
            var maxError = 0;
            using (var reader = new BinaryReader(decoded))
                for (var i = 0; i < samples.Length; i++)
                    maxError = Math.Max(maxError, Math.Abs((short)(reader.ReadInt16()) - (int)(samples[i] * 32767)));
            Assert(maxError < 5000, "ADPCM round-trip stays within the expected voice error bound (max=" + maxError + ")");
        }

        var fragment = new VoiceFragment
        {
            Player = 2, Sequence = 77, Flags = 2, Part = 0, Parts = 1, Total = (ushort)encoded.Length, Data = encoded
        };
        var roundTrip = VoiceCodec.Decode(VoiceCodec.Encode(fragment));
        Assert(roundTrip.Player == 2 && roundTrip.Sequence == 77 && (roundTrip.Flags & 2) != 0 &&
            roundTrip.Total == encoded.Length && roundTrip.Data.Length == encoded.Length,
            "voice fragment preserves sender, sequence, ADPCM flag and payload");

        // The Windows microphone path sends raw PCM16 frames with flags bit 2
        // (value 4, or 5 while underwater). These must round-trip: rejecting
        // them silently forced every Windows capture into the Steam fallback.
        var pcm = new byte[960];
        for (var i = 0; i < pcm.Length; i++) pcm[i] = (byte)(i * 3);
        foreach (var pcmFlags in new byte[] { 4, 5 })
        {
            var pcmRoundTrip = VoiceCodec.Decode(VoiceCodec.Encode(new VoiceFragment { Player = 3, Sequence = 81, Flags = pcmFlags, Part = 0, Parts = 1, Total = 960, Data = pcm }));
            Assert(pcmRoundTrip.Player == 3 && pcmRoundTrip.Sequence == 81 && pcmRoundTrip.Flags == pcmFlags &&
                pcmRoundTrip.Total == 960 && pcmRoundTrip.Data.Length == 960,
                "raw PCM16 voice fragment with flags " + pcmFlags + " round-trips");
        }
        // Multi-part PCM fragments survive the same assembly the receiver uses.
        var twoPart = new byte[1440];
        for (var i = 0; i < twoPart.Length; i++) twoPart[i] = (byte)(i * 7);
        var part0 = VoiceCodec.Decode(VoiceCodec.Encode(new VoiceFragment { Player = 4, Sequence = 82, Flags = 4, Part = 0, Parts = 2, Total = 1440, Data = new byte[960] }));
        var part1 = VoiceCodec.Decode(VoiceCodec.Encode(new VoiceFragment { Player = 4, Sequence = 82, Flags = 4, Part = 1, Parts = 2, Total = 1440, Data = new byte[480] }));
        Assert(part0.Part == 0 && part1.Part == 1 && part0.Total == 1440 && part1.Total == 1440 &&
            part0.Data.Length == 960 && part1.Data.Length == 480, "multi-part PCM voice fragments round-trip");

        foreach (var invalid in new[]
        {
            new VoiceFragment { Player = 0, Sequence = 1, Flags = 2, Part = 0, Parts = 1, Total = 1, Data = new byte[1] },
            new VoiceFragment { Player = 2, Sequence = 1, Flags = 8, Part = 0, Parts = 1, Total = 1, Data = new byte[1] },
            new VoiceFragment { Player = 2, Sequence = 1, Flags = 2, Part = 1, Parts = 1, Total = 1, Data = new byte[1] },
            new VoiceFragment { Player = 2, Sequence = 1, Flags = 2, Part = 0, Parts = 2, Total = 1, Data = new byte[1] }
        })
        {
            var rejected = false;
            try { VoiceCodec.Encode(invalid); } catch (InvalidDataException) { rejected = true; }
            Assert(rejected, "invalid voice fragment is rejected");
        }
    }
}
