using System;
using HarmonyLib;
using ULTRAKILL.Bloodlink.Core;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Combat
{
    [HarmonyPatch(typeof(AudioSource), nameof(AudioSource.PlayOneShot), new[] { typeof(AudioClip) })]
    internal static class AudioSourcePlayOneShotDefaultVolumeSyncPatch
    {
        private static void Postfix(AudioSource __instance, AudioClip clip)
        {
            BloodlinkPlugin.Instance?.NotifyLocalWorldAudio(__instance, clip, 1f, true);
        }
    }

    [HarmonyPatch(typeof(AudioSource), nameof(AudioSource.PlayOneShot), new[] { typeof(AudioClip), typeof(float) })]
    internal static class AudioSourcePlayOneShotSyncPatch
    {
        private static void Postfix(AudioSource __instance, AudioClip clip, float volumeScale)
        {
            BloodlinkPlugin.Instance?.NotifyLocalWorldAudio(__instance, clip, volumeScale, true);
        }
    }

    // Footsteps start a moment after they are asked for.
    [HarmonyPatch(typeof(AudioSourceExtensions), nameof(AudioSourceExtensions.PlayDelayed), new[] { typeof(AudioSource), typeof(float), typeof(bool) })]
    internal static class AudioSourcePlayDelayedRecordingPatch
    {
        private static void Postfix(AudioSource __0, float __1)
        { if (__0 != null) BloodlinkPlugin.Instance?.RecordReplayAudio(__0, __0.clip, 1f, int.MaxValue, false, __1); }
    }

    [HarmonyPatch(typeof(AudioSource), nameof(AudioSource.Play), new Type[0])]
    internal static class AudioSourcePlaySyncPatch
    {
        private static void Postfix(AudioSource __instance)
        {
            if (__instance != null && !__instance.loop)
                BloodlinkPlugin.Instance?.NotifyLocalWorldAudio(__instance, __instance.clip, 1f);
        }
    }
}
