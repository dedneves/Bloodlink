using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceProviders;

namespace ULTRAKILL.Bloodlink.Replays
{
    // Loading-screen percentage from the real work of each stage (stage
    // numbers are BloodlinkPlugin.ReplayLoadStage):
    //   1 PreparingData          decoding the recording on the prefetch thread
    //   2 WaitingForPreviousLoad a native load still running
    //   3 LoadingScene           Addressables scene load (PercentComplete)
    //   4 WaitingForCamera       scene bound, waiting for the player camera
    //   5 LoadingResources       recorded enemy prefabs (Addressables)
    //   6 Playing
    internal static class ReplayLoadProgress
    {
        internal const float DataShare = .50f, SceneShare = .38f, CameraShare = .02f, ResourceShare = .09f;

        internal static float Weighted(int stage, float data, float scene, float resources)
        {
            data = Clamp(data); scene = Clamp(scene); resources = Clamp(resources);
            switch (stage)
            {
                case 1: return DataShare * data;
                case 2: return DataShare;
                case 3: return DataShare + SceneShare * scene;
                case 4: return DataShare + SceneShare;
                case 5: return DataShare + SceneShare + CameraShare + ResourceShare * resources;
                case 6: return 1f;
                default: return 0f;
            }
        }

        internal static string StageLabel(int stage, bool portuguese)
        {
            if (!portuguese) return StageLabel(stage);
            switch (stage)
            {
                case 1: return "LENDO A GRAVAÇÃO";
                case 2: return "ESPERANDO O JOGO";
                case 3: return "CARREGANDO A FASE";
                case 4: return "PREPARANDO A CÂMERA";
                case 5: return "CARREGANDO INIMIGOS";
                case 6: return "INICIANDO O REPLAY";
                default: return "PREPARANDO";
            }
        }

        internal static string StageLabel(int stage)
        {
            switch (stage)
            {
                case 1: return "DECODING RECORDING";
                case 2: return "WAITING FOR THE GAME";
                case 3: return "LOADING LEVEL";
                case 4: return "PREPARING CAMERA";
                case 5: return "LOADING ENEMIES";
                case 6: return "STARTING PLAYBACK";
                default: return "PREPARING";
            }
        }

        private static float Clamp(float value) => float.IsNaN(value) || float.IsInfinity(value) ? 0f : Math.Max(0f, Math.Min(1f, value));
    }

    // Captures the Addressables scene-load handle that SceneHelper starts, only
    // while a replay load armed it, so the loading screen reads its real
    // PercentComplete. Observational postfix; never changes the result.
    [HarmonyPatch]
    internal static class ReplaySceneLoadProgressPatch
    {
        internal static bool Armed;
        private static AsyncOperationHandle<SceneInstance> handle;
        private static bool hasHandle;

        private static IEnumerable<MethodBase> TargetMethods()
        {
            foreach (var method in typeof(Addressables).GetMethods(BindingFlags.Public | BindingFlags.Static))
                if (method.Name == "LoadSceneAsync" && !method.IsGenericMethodDefinition && method.ReturnType == typeof(AsyncOperationHandle<SceneInstance>)) yield return method;
        }
        // No matching overload in a future Addressables: skip, never fail PatchAll.
        private static bool Prepare() { foreach (var _ in TargetMethods()) return true; return false; }
        private static void Postfix(AsyncOperationHandle<SceneInstance> __result)
        {
            try { if (Armed) { handle = __result; hasHandle = true; } } catch (Exception) { }
        }

        internal static float Progress
        {
            get
            {
                try { return hasHandle && handle.IsValid() ? (handle.IsDone ? 1f : handle.PercentComplete) : 0f; }
                catch (Exception) { return 0f; }
            }
        }

        internal static void Arm() { Armed = true; hasHandle = false; handle = default; }
        internal static void Disarm() { Armed = false; hasHandle = false; handle = default; }
    }
}
