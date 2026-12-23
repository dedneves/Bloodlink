using System;
namespace ULTRAKILL.Bloodlink.Core
{
    // Secret levels and standalone activities have Addressable scene keys
    // outside GetMissionName's campaign catalog. SessionRules carries their IDs.
    internal static class SecretMissionCatalog
    {
        internal const int FirstMission = 36;
        internal const int LastMission = 41;
        internal const int Sandbox = 200;
        internal const int CyberGrind = 201;
        internal const string SandboxScene = "uk_construct";
        internal const string CyberGrindScene = "Endless";
        internal static readonly int[] Missions = { 36, 37, 38, 39, 40, 41 };
        private static readonly string[] Scenes = { "Level 0-S", "Level 1-S", "Level 2-S", "Level 4-S", "Level 5-S", "Level 7-S" };
        private static readonly string[] Numbers = { "0-S", "1-S", "2-S", "4-S", "5-S", "7-S" };
        private static readonly string[] Names = { "SECRET MISSION", "SECRET MISSION", "SECRET MISSION", "SECRET MISSION", "SECRET MISSION", "SECRET MISSION" };
        private static readonly int[] Layers = { 0, 1, 2, 4, 5, 7 };
        internal static bool IsSecretMission(int mission) => mission >= FirstMission && mission <= LastMission;
        internal static bool IsActivity(int mission) => mission == Sandbox || mission == CyberGrind;
        internal static bool IsValid(int mission) => IsSecretMission(mission) || IsActivity(mission) || mission >= 1 && mission <= 35 ||
            mission >= 100 && mission <= 109 || mission >= 666 && mission <= 668;
        private static int Index(int mission) => mission - FirstMission;
        internal static string SceneName(int mission) => mission == Sandbox ? SandboxScene : mission == CyberGrind ? CyberGrindScene :
            IsSecretMission(mission) ? Scenes[Index(mission)] : GetMissionName.GetSceneName(mission);
        internal static string NumberLabel(int mission) => mission == Sandbox ? "SANDBOX" : mission == CyberGrind ? "CYBER GRIND" :
            IsSecretMission(mission) ? Numbers[Index(mission)] : GetMissionName.GetMissionNumberOnly(mission);
        internal static string NameLabel(int mission) => mission == Sandbox ? "UK_CONSTRUCT" : mission == CyberGrind ? "ENDLESS WAVES" :
            IsSecretMission(mission) ? Names[Index(mission)] : GetMissionName.GetMissionNameOnly(mission);
        internal static int LayerNumber(int mission) => IsSecretMission(mission) ? Layers[Index(mission)] : -1;
        internal static int MissionForLayer(int layer)
        {
            var index = Array.IndexOf(Layers, layer);
            return index < 0 ? -1 : Missions[index];
        }
    }
}
