using System;

namespace ULTRAKILL.Bloodlink.Levels
{
    public static class LevelSceneReadinessPolicy
    {
        public static bool IsMainMenu(string sceneName) =>
            string.Equals(sceneName, "Main Menu", StringComparison.OrdinalIgnoreCase);

        public static bool CanPresentOverlay(bool requested, bool gameLoading, bool targetLoaded,
            bool campaignLevel, bool playerAvailable) =>
            requested && !gameLoading && targetLoaded && (!campaignLevel || playerAvailable);

        public static bool MatchesTransition(uint expectedId, string expectedScene, uint receivedId, string receivedScene) =>
            expectedId != 0 && expectedId == receivedId && !string.IsNullOrWhiteSpace(expectedScene) &&
            string.Equals(expectedScene, receivedScene, StringComparison.Ordinal);

        public static bool MatchesCurrentScene(string identity, string logicalScene, string unityScene)
        {
            return !string.IsNullOrWhiteSpace(identity) &&
                (string.Equals(identity, logicalScene, StringComparison.Ordinal) ||
                 string.Equals(identity, unityScene, StringComparison.Ordinal));
        }

        public static bool IsFullyLoaded(string target, string current, string pending,
            bool activeSceneValid, bool activeSceneLoaded)
        {
            // SceneHelper uses Addressables keys ("Level 0-1"); Unity's Scene.name
            // can be an asset GUID. They are different identifiers for the same map.
            // PendingScene is cleared by SceneHelper after Addressables completes.
            return !string.IsNullOrWhiteSpace(target) && string.IsNullOrEmpty(pending) &&
                string.Equals(target, current, StringComparison.Ordinal) && activeSceneValid && activeSceneLoaded;
        }
    }
}
