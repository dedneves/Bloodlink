using System;
using System.Linq;
using ULTRAKILL.Bloodlink.UI;
internal static partial class Program
{
    private static void NextLevelPredictionChecks()
    {
        Assert(NextLevelPrediction.Select("Level 0-2", new[] { "Level 0-S", "Level 0-3" }) == "Level 0-3", "normal exit outranks a secret exit before a route is selected");
        Assert(NextLevelPrediction.Select("Level 6-2", new[] { "Level P-2", "Intermission2" }) == "Intermission2", "intermission outranks prime entrance");
        Assert(NextLevelPrediction.Select("Level 1-S", new[] { "Level 1-1" }) == "Level 1-1", "secret return need not be the following mission number");
        Assert(NextLevelPrediction.Select("Level 0-1", new[] { "Level 0-1", "", null, "bad\nscene" }) == null, "empty, self and invalid routes are ignored");
        Assert(NextLevelPrediction.Select("Level 8-4", NextLevelPrediction.AuthoredTargets("Level 8-4")) == "EarlyAccessEnd", "last installed level ends at early access screen, not nonexistent 9-1");
        Assert(NextLevelPrediction.Select("Level 8-3", NextLevelPrediction.AuthoredTargets("Level 8-3")) == "Level 8-4", "Fraud normal route wins over secret branch");
        Assert(NextLevelPrediction.Select("Level P-2", NextLevelPrediction.AuthoredTargets("Level P-2")) == "Level 6-2", "Prime authored return is preserved");
        Assert(NextLevelPrediction.Select("Level 1-E", NextLevelPrediction.AuthoredTargets("Level 1-E")) == "Main Menu", "encore terminal exit is explicit");
        Assert(NextLevelPrediction.Select("custom", NextLevelPrediction.AuthoredTargets("custom")) == null, "unknown scenes do not invent a destination");
        var choices = new[] { "Level 1-S", "Level 1-2", "Main Menu" };
        Assert(NextLevelPrediction.Select("Level 1-1", choices) == NextLevelPrediction.Select("Level 1-1", choices.Reverse()), "hierarchy enumeration order does not change prediction");
        foreach (var layer in Enumerable.Range(0, 9))
            foreach (var stage in Enumerable.Range(1, 5))
            {
                var scene = "Level " + layer + "-" + stage;
                var targets = NextLevelPrediction.AuthoredTargets(scene).ToArray();
                if (targets.Length > 0) Assert(targets.Contains(NextLevelPrediction.Select(scene, targets)), "prediction belongs to authored exits: " + scene);
            }
    }
}
