using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Replays
{
    // Moments of the recording player's screen that no poll would catch.
    [HarmonyPatch(typeof(TimeController), nameof(TimeController.ParryFlash))]
    internal static class ReplayParryFlashPatch
    {
        // Only when this player really saw it: the flash can be turned off.
        private static void Postfix(TimeController __instance)
        { try { if (__instance.parryFlashEnabled && __instance.parryFlash != null) Core.BloodlinkPlugin.Instance?.RecordReplayParry(true); } catch (Exception) { } }
    }

    // It stays for as long as the hit stops time, and a moment more.
    [HarmonyPatch(typeof(TimeController), "HideFlash")]
    internal static class ReplayParryFlashEndPatch
    { private static void Postfix() { try { Core.BloodlinkPlugin.Instance?.RecordReplayParry(false); } catch (Exception) { } } }

    [HarmonyPatch(typeof(HudMessageReceiver), "ShowHudMessage")]
    internal static class ReplayScreenMessagePatch
    { private static void Postfix(HudMessageReceiver __instance) { try { Core.BloodlinkPlugin.Instance?.RecordReplayMessage(__instance.fullMessage); } catch (Exception) { } } }

    [HarmonyPatch(typeof(HudMessageReceiver), "Done")]
    internal static class ReplayScreenMessageClosedPatch
    { private static void Postfix() { try { Core.BloodlinkPlugin.Instance?.RecordReplayMessageClosed(); } catch (Exception) { } } }

    [HarmonyPatch(typeof(SubtitleController), nameof(SubtitleController.DisplaySubtitle), new[] { typeof(string), typeof(AudioSource), typeof(bool) })]
    internal static class ReplaySubtitlePatch
    {
        // The game's own condition for showing the line at all.
        private static void Prefix(SubtitleController __instance, string __0, bool __2)
        { try { if (__2 ? !ULTRAKILL.Cheats.HideUI.Active : __instance.SubtitlesEnabled) Core.BloodlinkPlugin.Instance?.RecordReplaySubtitle(__0, __2); } catch (Exception) { } }
    }

    [HarmonyPatch(typeof(EndlessGrid), nameof(EndlessGrid.LoadPattern))]
    internal static class ReplayCyberGrindPatternPatch
    { private static void Postfix(EndlessGrid __instance) { try { Core.BloodlinkPlugin.Instance?.MarkReplaySubtreeChanged(__instance.transform); } catch (Exception) { } } }

    // Sand, blessing, radiance, puppets and electricity on enemies are loose
    // objects without a script the recorder knows.
    [HarmonyPatch]
    internal static class ReplayEnemyEffectPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            foreach (var method in typeof(EnemyIdentifier).GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                if (Names.Contains(method.Name) && !method.IsAbstract && method.GetMethodBody() != null) yield return method;
        }
        private static readonly HashSet<string> Names = new HashSet<string> { "Sandify", "Bless", "UpdateBuffs", "PuppetSpawn", "Zap" };
        internal static T Tracked<T>(T prefab, Vector3 position, Quaternion rotation) where T : UnityEngine.Object
        {
            var created = UnityEngine.Object.Instantiate(prefab, position, rotation);
            try
            {
                var transform = created is GameObject item ? item.transform : created is Component part ? part.transform : null;
                if (transform != null) Core.BloodlinkPlugin.Instance?.TrackReplaySpawn(transform);
            }
            catch (Exception) { }
            return created;
        }
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var helper = AccessTools.Method(typeof(ReplayEnemyEffectPatch), nameof(Tracked));
            foreach (var instruction in instructions)
            {
                if (instruction.operand is MethodInfo method && method.DeclaringType == typeof(UnityEngine.Object) && method.Name == "Instantiate" && method.IsGenericMethod)
                {
                    var parameters = method.GetParameters();
                    if (parameters.Length == 3 && parameters[1].ParameterType == typeof(Vector3) && parameters[2].ParameterType == typeof(Quaternion))
                    { instruction.opcode = OpCodes.Call; instruction.operand = helper.MakeGenericMethod(method.GetGenericArguments()); }
                }
                yield return instruction;
            }
        }
    }
}
