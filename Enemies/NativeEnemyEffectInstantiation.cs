using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using ULTRAKILL.Bloodlink.Combat;
using ULTRAKILL.Bloodlink.Core;

namespace ULTRAKILL.Bloodlink.Enemies
{
    internal sealed class NativeAttackSource : MonoBehaviour { internal MonoBehaviour Actor; }

    internal static class NativeEnemyEffectInstantiation
    {
        private static float nextWarning, nextNailFlash;
        private static void Track(UnityEngine.Object original, UnityEngine.Object created, MonoBehaviour actor)
        {
            var plugin = BloodlinkPlugin.Instance;
            plugin?.TrackReplaySpawn(created is GameObject recorded ? recorded.transform : created as Component); // replay: every mode, not only the host
            if (plugin == null || !plugin.IsConnected || !plugin.IsHost || actor == null || created == null) return;
            try
            {
                var source = actor.GetComponent<NativeAttackSource>();
                if (source != null && source.Actor != null) actor = source.Actor;
                var prefab = original is GameObject go ? go : original is Component component ? component.gameObject : null;
                var instance = created is GameObject clone ? clone : created is Component part ? part.gameObject : null;
                if (prefab == null || instance == null) return;
                // Standard projectiles and native explosion/shockwave roots have
                // their own replication. Nested lightning/black-hole factories
                // retain the exact actor without creating a second root visual.
                if (instance.GetComponent<LightningStrikeExplosive>() != null || instance.GetComponent<BlackHoleProjectile>() != null || instance.GetComponent<GabrielCombinedSwordsThrown>() != null)
                { var context = instance.AddComponent<NativeAttackSource>(); context.Actor = actor; }
                if (actor is EnemyNailgun nailgun && instance.GetComponent<Nail>() != null) { EnemyNailSync.Launched(nailgun, prefab, instance); return; }
                byte kind = NativeEnemyEffectResources.Identify(actor, prefab);
                if (kind == 0) { if (!plugin.ClientsReplayThisSound) SpawnedSoundSync.Relay(instance); return; }
                // One flash per nail would be a hundred network objects a second.
                if (kind == (byte)Networking.NativeEnemyEffectKind.NailgunMuzzleFlash)
                { if (Time.time < nextNailFlash && Time.time > nextNailFlash - .1f) return; nextNailFlash = Time.time + .08f; }
                if (instance.GetComponent<Projectile>() != null || instance.GetComponent<Explosion>() != null ||
                    instance.GetComponent<PhysicalShockwave>() != null || instance.GetComponent<EnemyIdentifier>() != null ||
                    instance.GetComponent<LightningStrikeExplosive>() != null) return;
                FraudAttackSync.RegisterNativeEffect(actor, instance, prefab, kind);
                NativeHostAttackContact.Register(instance);
                plugin.TrackReplaySpawn(instance.transform);
            }
            catch (Exception error)
            {
                if (Time.unscaledTime < nextWarning) return; nextWarning = Time.unscaledTime + 5f;
                plugin.LogPresentationWarning("Native attack presentation deferred: " + error.Message);
            }
        }
        internal static T At<T>(T prefab, Vector3 position, Quaternion rotation, MonoBehaviour actor) where T : UnityEngine.Object
        { var result = UnityEngine.Object.Instantiate(prefab, position, rotation); Track(prefab, result, actor); return result; }
        internal static T AtParent<T>(T prefab, Vector3 position, Quaternion rotation, Transform parent, MonoBehaviour actor) where T : UnityEngine.Object
        { var result = UnityEngine.Object.Instantiate(prefab, position, rotation, parent); Track(prefab, result, actor); return result; }
        internal static T Parent<T>(T prefab, Transform parent, MonoBehaviour actor) where T : UnityEngine.Object
        { var result = UnityEngine.Object.Instantiate(prefab, parent); Track(prefab, result, actor); return result; }
        internal static T ParentSpace<T>(T prefab, Transform parent, bool world, MonoBehaviour actor) where T : UnityEngine.Object
        { var result = UnityEngine.Object.Instantiate(prefab, parent, world); Track(prefab, result, actor); return result; }
        internal static T Alone<T>(T prefab, MonoBehaviour actor) where T : UnityEngine.Object
        { var result = UnityEngine.Object.Instantiate(prefab); Track(prefab, result, actor); return result; }
    }

    [HarmonyPatch]
    internal static class NativeEnemyEffectFactoryPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            var seen = new HashSet<MethodBase>();
            var types = new List<Type>(NativeEnemyEffectResources.SourceTypes) { typeof(LightningStrikeExplosive), typeof(BlackHoleProjectile), typeof(GabrielCombinedSwordsThrown) };
            foreach (var root in types)
            foreach (var type in FactoryTypes(root))
            {
                if (!typeof(MonoBehaviour).IsAssignableFrom(type) && OwnerPath(type) == null) continue;
                foreach (var method in type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (method.IsStatic || method.IsAbstract || method.GetMethodBody() == null) continue;
                    if (Instantiates(method) && seen.Add(method)) yield return method;
                }
            }
        }
        private static IEnumerable<Type> FactoryTypes(Type type)
        {
            yield return type;
            foreach (var nested in type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
                foreach (var child in FactoryTypes(nested)) yield return child;
        }
        private static FieldInfo[] OwnerPath(Type type)
        {
            var root = type.DeclaringType;
            while (root != null && !typeof(MonoBehaviour).IsAssignableFrom(root)) root = root.DeclaringType;
            return root == null ? null : FindOwnerPath(type, root, 0);
        }
        private static FieldInfo[] FindOwnerPath(Type type, Type root, int depth)
        {
            if (depth > 3) return null;
            var fields = type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            foreach (var field in fields)
                if (field.FieldType == root && (field.Name == "<>4__this" || field.Name == "$this")) return new[] { field };
            foreach (var field in fields)
            {
                // Compiler closure links only. Never infer an actor from a
                // captured enemy target or another unrelated MonoBehaviour.
                if (field.FieldType.IsValueType || field.FieldType.DeclaringType != root || !field.Name.StartsWith("<", StringComparison.Ordinal)) continue;
                var tail = FindOwnerPath(field.FieldType, root, depth + 1); if (tail == null) continue;
                var path = new FieldInfo[tail.Length + 1]; path[0] = field; Array.Copy(tail, 0, path, 1, tail.Length); return path;
            }
            return null;
        }
        private static bool Instantiates(MethodBase method)
        {
            foreach (var call in NativeInstantiationTargets.Calls(method, typeof(UnityEngine.Object))) return true;
            return false;
        }
        // Run after the specialized Fraud/Prime factories. Calls they already
        // replaced stay untouched; the new adapter must never steal their hooks.
        [HarmonyPriority(Priority.Last)]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            bool direct = typeof(MonoBehaviour).IsAssignableFrom(__originalMethod.DeclaringType);
            var owner = direct ? null : OwnerPath(__originalMethod.DeclaringType);
            foreach (var instruction in instructions)
            {
                if (!(instruction.operand is MethodInfo method) || method.DeclaringType != typeof(UnityEngine.Object) || method.Name != "Instantiate" || !method.IsGenericMethod)
                { yield return instruction; continue; }
                var parameters = method.GetParameters(); string factory = null;
                if (parameters.Length == 1) factory = "Alone";
                else if (parameters.Length == 2 && parameters[1].ParameterType == typeof(Transform)) factory = "Parent";
                else if (parameters.Length == 3 && parameters[1].ParameterType == typeof(Vector3) && parameters[2].ParameterType == typeof(Quaternion)) factory = "At";
                else if (parameters.Length == 3 && parameters[1].ParameterType == typeof(Transform) && parameters[2].ParameterType == typeof(bool)) factory = "ParentSpace";
                else if (parameters.Length == 4 && parameters[1].ParameterType == typeof(Vector3) && parameters[2].ParameterType == typeof(Quaternion) && parameters[3].ParameterType == typeof(Transform)) factory = "AtParent";
                if (factory == null || !direct && owner == null)
                { yield return instruction; continue; }
                var first = new CodeInstruction(instruction) { opcode = OpCodes.Ldarg_0, operand = null, blocks = new List<ExceptionBlock>() };
                var last = new CodeInstruction(OpCodes.Call, typeof(NativeEnemyEffectInstantiation).GetMethod(factory, BindingFlags.Static | BindingFlags.NonPublic).MakeGenericMethod(method.GetGenericArguments()));
                foreach (var block in instruction.blocks)
                    (block.blockType == ExceptionBlockType.EndExceptionBlock ? last.blocks : first.blocks).Add(block);
                yield return first;
                if (owner != null) foreach (var field in owner) yield return new CodeInstruction(OpCodes.Ldfld, field);
                yield return last;
            }
        }
    }
}
