namespace ULTRAKILL.Bloodlink.Networking
{
    // FNV-1a over the UTF-8 bytes of scene + "/" + path + "#" + index, exactly
    // as Encoding.UTF8.GetBytes(string) would produce them (lone surrogates
    // become U+FFFD), without building the concatenated string or byte array.
    // Enemy snapshots, identity indexing and damage resolution hash every
    // candidate several times per second; the old form allocated two objects
    // proportional to the hierarchy path for each call.
    public static class StableIdentityHash
    {
        private const uint Offset = 2166136261, Prime = 16777619;

        public static uint Compute(string scene, string path, byte index)
        {
            if (string.IsNullOrEmpty(scene) || string.IsNullOrEmpty(path)) return 0;
            uint hash = Offset;
            hash = Append(hash, scene);
            hash = Byte(hash, (byte)'/');
            hash = Append(hash, path);
            hash = Byte(hash, (byte)'#');
            // byte.ToString() is invariant digits for every culture.
            if (index >= 100) hash = Byte(hash, (byte)('0' + index / 100));
            if (index >= 10) hash = Byte(hash, (byte)('0' + index / 10 % 10));
            hash = Byte(hash, (byte)('0' + index % 10));
            return hash == 0 ? 1u : hash;
        }

        private static uint Byte(uint hash, byte value) { unchecked { hash ^= value; hash *= Prime; } return hash; }

        private static uint Append(uint hash, string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                int c = text[i];
                if (c < 0x80) { hash = Byte(hash, (byte)c); continue; }
                if (c < 0x800)
                {
                    hash = Byte(hash, (byte)(0xC0 | (c >> 6)));
                    hash = Byte(hash, (byte)(0x80 | (c & 0x3F)));
                    continue;
                }
                if (c >= 0xD800 && c <= 0xDBFF && i + 1 < text.Length && text[i + 1] >= 0xDC00 && text[i + 1] <= 0xDFFF)
                {
                    int code = 0x10000 + ((c - 0xD800) << 10) + (text[i + 1] - 0xDC00);
                    i++;
                    hash = Byte(hash, (byte)(0xF0 | (code >> 18)));
                    hash = Byte(hash, (byte)(0x80 | ((code >> 12) & 0x3F)));
                    hash = Byte(hash, (byte)(0x80 | ((code >> 6) & 0x3F)));
                    hash = Byte(hash, (byte)(0x80 | (code & 0x3F)));
                    continue;
                }
                // Lone surrogate: the encoder's replacement fallback emits U+FFFD.
                if (c >= 0xD800 && c <= 0xDFFF) c = 0xFFFD;
                hash = Byte(hash, (byte)(0xE0 | (c >> 12)));
                hash = Byte(hash, (byte)(0x80 | ((c >> 6) & 0x3F)));
                hash = Byte(hash, (byte)(0x80 | (c & 0x3F)));
            }
            return hash;
        }
    }
}
