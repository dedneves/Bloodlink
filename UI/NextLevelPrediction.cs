using System;
using System.Collections.Generic;
using System.Linq;
namespace ULTRAKILL.Bloodlink.UI
{
    internal static class NextLevelPrediction
    {
        private static readonly Dictionary<string, string[]> authored = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            { "Intermission1", new[] { "Level 4-1" } },
            { "Intermission2", new[] { "Level 7-1" } },
            { "Level 0-1", new[] { "Level 0-2" } },
            { "Level 0-2", new[] { "Level 0-3", "Level 0-S" } },
            { "Level 0-3", new[] { "Level 0-4" } },
            { "Level 0-4", new[] { "Level 0-5" } },
            { "Level 0-5", new[] { "Level 1-1" } },
            { "Level 0-E", new[] { "Level 1-E" } },
            { "Level 0-S", new[] { "Level 0-3" } },
            { "Level 1-1", new[] { "Level 1-2", "Level 1-S" } },
            { "Level 1-2", new[] { "Level 1-3" } },
            { "Level 1-3", new[] { "Level 1-4" } },
            { "Level 1-4", new[] { "Level 2-1" } },
            { "Level 1-E", new[] { "Main Menu" } },
            { "Level 1-S", new[] { "Level 1-1" } },
            { "Level 2-1", new[] { "Level 2-2" } },
            { "Level 2-2", new[] { "Level 2-3" } },
            { "Level 2-3", new[] { "Level 2-4", "Level 2-S" } },
            { "Level 2-4", new[] { "Level 3-1" } },
            { "Level 2-S", new[] { "Level 2-4" } },
            { "Level 3-1", new[] { "Level 3-2", "Level P-1" } },
            { "Level 3-2", new[] { "Intermission1" } },
            { "Level 4-1", new[] { "Level 4-2" } },
            { "Level 4-2", new[] { "Level 4-3", "Level 4-S" } },
            { "Level 4-3", new[] { "Level 4-4" } },
            { "Level 4-4", new[] { "Level 5-1" } },
            { "Level 4-S", new[] { "Level 4-3" } },
            { "Level 5-1", new[] { "Level 5-2", "Level 5-S" } },
            { "Level 5-2", new[] { "Level 5-3" } },
            { "Level 5-3", new[] { "Level 5-4" } },
            { "Level 5-4", new[] { "Level 6-1" } },
            { "Level 5-S", new[] { "Level 5-2" } },
            { "Level 6-1", new[] { "Level 6-2" } },
            { "Level 6-2", new[] { "Intermission2", "Level P-2" } },
            { "Level 7-1", new[] { "Level 7-2" } },
            { "Level 7-2", new[] { "Level 7-3" } },
            { "Level 7-3", new[] { "Level 7-4", "Level 7-S" } },
            { "Level 7-4", new[] { "Level 8-1" } },
            { "Level 7-S", new[] { "Level 7-4" } },
            { "Level 8-1", new[] { "Level 8-2" } },
            { "Level 8-2", new[] { "Level 8-3" } },
            { "Level 8-3", new[] { "Level 1-S", "Level 8-4" } },
            { "Level 8-4", new[] { "EarlyAccessEnd" } },
            { "Level P-1", new[] { "Level 3-2" } },
            { "Level P-2", new[] { "Level 6-2" } },
        };
        internal static IEnumerable<string> AuthoredTargets(string current) => current != null && authored.TryGetValue(current, out var targets) ? targets : Array.Empty<string>();
        internal static string Select(string current, IEnumerable<string> targets)
        {
            return (targets ?? Array.Empty<string>()).Where(t => !string.IsNullOrWhiteSpace(t) && !string.Equals(t, current, StringComparison.OrdinalIgnoreCase))
                .Select(t => t.Trim()).Where(t => t.Length <= 128 && !t.Any(char.IsControl))
                .OrderBy(Rank).ThenBy(t => t, StringComparer.Ordinal).FirstOrDefault();
        }
        private static int Rank(string scene)
        {
            if (scene.StartsWith("Level ", StringComparison.OrdinalIgnoreCase))
            {
                var label = scene.Substring(6);
                if (label.EndsWith("-S", StringComparison.OrdinalIgnoreCase) || label.StartsWith("P-", StringComparison.OrdinalIgnoreCase)) return 2;
                return 0;
            }
            if (scene == "Intermission1" || scene == "Intermission2" || scene == "EarlyAccessEnd") return 0;
            return scene == "Main Menu" ? 3 : 1;
        }
    }
}
