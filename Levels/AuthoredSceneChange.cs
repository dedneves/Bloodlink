using System.Reflection;
using HarmonyLib;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;
using UnityEngine.Events;

namespace ULTRAKILL.Bloodlink.Levels
{
    // The host only follows a guest through a door that the level itself has: every
    // native level changer is wired to a shop button (Cyber Grind, sandbox, return),
    // so the request must match the event of a button close to the guest.
    internal static class AuthoredSceneChange
    {
        internal const float Reach = 60f;
        private static readonly FieldInfo calls = AccessTools.Field(typeof(UnityEventBase), "m_PersistentCalls");
        private static MethodInfo listener;
        private static FieldInfo arguments;
        private static PropertyInfo text, number;

        internal static string MethodOf(byte kind) => kind == SceneChangeAuthority.KindAbrupt ? nameof(AbruptLevelChanger.AbruptChangeLevel) :
            kind == SceneChangeAuthority.KindNormal ? nameof(AbruptLevelChanger.NormalChangeLevel) :
            kind == SceneChangeAuthority.KindPosition ? nameof(AbruptLevelChanger.PositionChangeLevel) :
            kind == SceneChangeAuthority.KindMission ? nameof(AbruptLevelChanger.GoToLevel) :
            kind == SceneChangeAuthority.KindSaved ? nameof(AbruptLevelChanger.GoToSavedLevel) : null;

        // Pure comparison of one wired call with what the guest asked for.
        internal static bool Matches(byte kind, string scene, int mission, string method, string textArgument, int numberArgument)
        {
            if (method == null || method != MethodOf(kind)) return false;
            if (kind == SceneChangeAuthority.KindSaved) return true;
            if (kind == SceneChangeAuthority.KindMission) return numberArgument == mission;
            return !string.IsNullOrEmpty(scene) && string.Equals(textArgument, scene, System.StringComparison.Ordinal);
        }

        internal static bool Allows(byte kind, string scene, int mission, Vector3 player)
        {
            // The pause menu's own "next level" button of levels without a checkpoint.
            var map = StockMapInfo.Instance;
            if (kind == SceneChangeAuthority.KindNormal && map != null && !string.IsNullOrEmpty(map.nextSceneName) && map.nextSceneName == scene) return true;
            foreach (var button in Object.FindObjectsOfType<ControllerPointer>(true))
            {
                if (button == null || button.OnPressed == null || (button.transform.position - player).sqrMagnitude > Reach * Reach) continue;
                var pressed = button.OnPressed;
                for (int i = 0; i < pressed.GetPersistentEventCount(); i++)
                    if (pressed.GetPersistentTarget(i) is AbruptLevelChanger && Read(pressed, i, out var textArgument, out var numberArgument) &&
                        Matches(kind, scene, mission, pressed.GetPersistentMethodName(i), textArgument, numberArgument)) return true;
            }
            return false;
        }

        private static bool Read(UnityEventBase wired, int index, out string textArgument, out int numberArgument)
        {
            textArgument = null; numberArgument = 0;
            var group = calls?.GetValue(wired); if (group == null) return false;
            if (listener == null) listener = AccessTools.Method(group.GetType(), "GetListener", new[] { typeof(int) });
            var call = listener?.Invoke(group, new object[] { index }); if (call == null) return false;
            if (arguments == null) arguments = AccessTools.Field(call.GetType(), "m_Arguments");
            var values = arguments?.GetValue(call); if (values == null) return false;
            if (text == null) { text = AccessTools.Property(values.GetType(), "stringArgument"); number = AccessTools.Property(values.GetType(), "intArgument"); }
            if (text == null || number == null) return false;
            textArgument = text.GetValue(values) as string; numberArgument = (int)number.GetValue(values);
            return true;
        }
    }
}
