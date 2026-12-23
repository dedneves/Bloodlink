using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.AI;

namespace ULTRAKILL.Bloodlink.Enemies
{
    // A replica's controller is disabled before Unity calls its Start, so the
    // component references each native controller caches there stay null. Its hurt,
    // shield-break and death methods still run when the host kills the enemy; the
    // playtest log shows Gutterman.Death aborting on a null reference halfway through.
    // Fill only those self-references. No native method runs.
    internal static class NativeReplicaReferences
    {
        private static readonly Dictionary<Type, FieldInfo[]> fields = new Dictionary<Type, FieldInfo[]>();

        internal static bool IsSelfReference(Type type) => type == typeof(EnemyIdentifier) || type == typeof(global::Enemy) ||
            type == typeof(NavMeshAgent) || type == typeof(Animator) || type == typeof(Rigidbody) || type == typeof(EnemySimplifier[]);

        // Working state (currentTarget, thrownBody...) is null on purpose.
        internal static bool IsCachedName(string name) =>
            name == "eid" || name == "mach" || name == "nma" || name == "rb" || name == "anim" || name == "stat" || name == "zmb" || name == "ensims" || name == "enemy";

        private static FieldInfo[] FieldsOf(Type type)
        {
            if (fields.TryGetValue(type, out var known)) return known;
            var found = new List<FieldInfo>();
            for (var current = type; current != null && current != typeof(MonoBehaviour); current = current.BaseType)
                foreach (var field in current.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    if (!field.IsInitOnly && IsSelfReference(field.FieldType) && IsCachedName(field.Name)) found.Add(field);
            return fields[type] = found.ToArray();
        }

        internal static void Fill(EnemyIdentifier owner)
        {
            if (owner == null) return;
            foreach (var script in owner.GetComponents<MonoBehaviour>())
            {
                if (script == null || script.enabled || script.GetType().Assembly != typeof(EnemyIdentifier).Assembly) continue;
                foreach (var field in FieldsOf(script.GetType()))
                {
                    var value = field.GetValue(script);
                    if (value is UnityEngine.Object reference ? reference != null : value != null) continue;
                    object found = field.FieldType == typeof(EnemySimplifier[])
                        ? (object)owner.GetComponentsInChildren<EnemySimplifier>(true)
                        : script.GetComponent(field.FieldType) ?? (field.FieldType == typeof(Animator) ? script.GetComponentInChildren<Animator>(true) : null);
                    if (found is UnityEngine.Object component ? component != null : found != null) field.SetValue(script, found);
                }
            }
        }
    }
}
