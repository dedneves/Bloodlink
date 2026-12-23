using System;

namespace ULTRAKILL.Bloodlink.Networking
{
    // EnemyType describes AI/damage, not a unique visual prefab.
    public static class EnemyArchetypeKey
    {
        public static uint ForName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return 0;
            int start = 0, end = name.Length;
            while (start < end && char.IsWhiteSpace(name[start])) start++;
            while (end > start && char.IsWhiteSpace(name[end - 1])) end--;
            end = WithoutSuffix(name, start, end, " (Bloodlink replica)");
            end = WithoutSuffix(name, start, end, "(Clone)");
            unchecked
            {
                uint hash = 2166136261;
                for (int i = start; i < end; i++) { hash ^= name[i]; hash *= 16777619; }
                return hash == 0 ? 1u : hash;
            }
        }

        private static int WithoutSuffix(string name, int start, int end, string suffix)
        {
            if (end - start < suffix.Length || string.CompareOrdinal(name, end - suffix.Length, suffix, 0, suffix.Length) != 0) return end;
            end -= suffix.Length;
            while (end > start && char.IsWhiteSpace(name[end - 1])) end--;
            return end;
        }

        public static bool CanUse(uint requested, uint candidate, int variantsOfType) =>
            requested != 0 ? requested == candidate : variantsOfType == 1;
    }
}
