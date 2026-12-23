using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Networking
{
    internal struct EnemyAnimationLayer
    {
        internal int Hash;
        internal float Time, Weight;
        internal bool Loop;
        internal bool InTransition, FixedDuration, NextLoop;
        internal int NextHash;
        internal float NextTime, NextLength, TransitionTime, TransitionDuration;
    }
    internal sealed class EnemyAnimatorState
    {
        internal ulong Key;
        internal bool Enabled;
        internal float Speed = 1f;
        internal EnemyAnimationLayer[] Layers = Array.Empty<EnemyAnimationLayer>();
        internal EnemyAnimatorParameter[] Parameters = Array.Empty<EnemyAnimatorParameter>();
    }
    internal struct EnemyBossPose { internal byte Role; internal Quaternion Rotation; internal bool HasTransform; internal Vector3 Position, Scale; }
    internal struct EnemyMeshState { internal ulong Key; internal byte Flags,LayerToken; }
    internal struct EnemyEffectState { internal ulong Key; internal byte Flags,LayerToken; }
    internal sealed class EnemyVisualState
    {
        internal string Scene;
        internal uint NetworkId, StableKey, Revision;
        internal EnemyType Type;
        internal byte StatusFlags, Look;
        internal ushort SpecialFlags;
        internal int Blessings;
        internal EnemyMeshState[] Meshes;
        internal EnemyEffectState[] Effects;
    }

    // Animation key 1 is the legacy primary fallback. Modern tracks address
    // every owned Animator by a stable relative component identity.
    internal static class EnemyPresentationCodec
    {
        internal const int MaximumAnimators = 8, MaximumLayers = 8, MaximumMeshes = 128, MaximumEffects = 64;
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        internal static void WriteAnimation(BinaryWriter writer, EnemyAnimatorState[] states)
        {
            int count = states == null ? 0 : states.Length;
            if (count > MaximumAnimators) throw new InvalidDataException("Too many enemy animators.");
            writer.Write((byte)count);
            for (int i = 0; i < count; i++)
            {
                var state = states[i];
                Validate(state);
                for (int j = 0; j < i; j++) if (states[j].Key == state.Key) throw new InvalidDataException("Duplicate enemy animator key.");
                writer.Write(state.Key); writer.Write(state.Enabled); writer.Write(state.Speed);
                writer.Write((byte)state.Layers.Length);
                foreach (var layer in state.Layers)
                {
                    writer.Write(layer.Hash); writer.Write(layer.Time); writer.Write(layer.Weight); writer.Write(layer.Loop);
                    writer.Write(layer.InTransition);
                    if (layer.InTransition)
                    {
                        writer.Write(layer.NextHash); writer.Write(layer.NextTime); writer.Write(layer.NextLength); writer.Write(layer.NextLoop);
                        writer.Write(layer.TransitionTime); writer.Write(layer.TransitionDuration); writer.Write(layer.FixedDuration);
                    }
                }
                EnemyAnimatorParameterCodec.Write(writer, state.Parameters);
            }
        }

        internal static EnemyAnimatorState[] ReadAnimation(BinaryReader reader)
        {
            int count = reader.ReadByte();
            if (count > MaximumAnimators) throw new InvalidDataException("Too many enemy animators.");
            var result = new EnemyAnimatorState[count];
            for (int i = 0; i < count; i++)
            {
                var state = new EnemyAnimatorState { Key = reader.ReadUInt64(), Enabled = reader.ReadBoolean(), Speed = reader.ReadSingle() };
                int layers = reader.ReadByte();
                if (layers > MaximumLayers) throw new InvalidDataException("Too many enemy animation layers.");
                state.Layers = new EnemyAnimationLayer[layers];
                for (int layer = 0; layer < layers; layer++)
                {
                    var snapshot = new EnemyAnimationLayer { Hash = reader.ReadInt32(), Time = reader.ReadSingle(), Weight = reader.ReadSingle(), Loop = reader.ReadBoolean(), InTransition = reader.ReadBoolean() };
                    if (snapshot.InTransition)
                    {
                        snapshot.NextHash = reader.ReadInt32(); snapshot.NextTime = reader.ReadSingle(); snapshot.NextLength = reader.ReadSingle(); snapshot.NextLoop = reader.ReadBoolean();
                        snapshot.TransitionTime = reader.ReadSingle(); snapshot.TransitionDuration = reader.ReadSingle(); snapshot.FixedDuration = reader.ReadBoolean();
                    }
                    state.Layers[layer] = snapshot;
                }
                state.Parameters = EnemyAnimatorParameterCodec.Read(reader);
                Validate(state);
                for (int j = 0; j < i; j++) if (result[j].Key == state.Key) throw new InvalidDataException("Duplicate enemy animator key.");
                result[i] = state;
            }
            return result;
        }

        private static void Validate(EnemyAnimatorState state)
        {
            if (state == null || state.Key == 0 || !Finite(state.Speed) || state.Speed < 0 || state.Speed > 16 ||
                state.Layers == null || state.Layers.Length > MaximumLayers)
                throw new InvalidDataException("Invalid enemy animator state.");
            foreach (var layer in state.Layers)
                if (!Finite(layer.Time) || layer.Time < 0 || layer.Time > 1 || !Finite(layer.Weight) || layer.Weight < 0 || layer.Weight > 1 ||
                    layer.InTransition && (layer.NextHash == 0 || !Finite(layer.NextTime) || layer.NextTime < 0 || layer.NextTime > 1 ||
                    !Finite(layer.NextLength) || layer.NextLength <= 0 || layer.NextLength > 3600 || !Finite(layer.TransitionTime) || layer.TransitionTime < 0 || layer.TransitionTime > 1 ||
                    !Finite(layer.TransitionDuration) || layer.TransitionDuration <= 0 || layer.TransitionDuration > 60))
                    throw new InvalidDataException("Invalid enemy animation layer.");
        }

        internal static byte[] Encode(EnemyVisualState state)
        {
            Validate(state);
            byte[] scene = Utf8.GetBytes(state.Scene);
            if (scene.Length == 0 || scene.Length > 128) throw new InvalidDataException("Enemy visual scene limit.");
            using (var stream = new MemoryStream()) using (var writer = new BinaryWriter(stream))
            {
                writer.Write((byte)scene.Length); writer.Write(scene);
                writer.Write(state.NetworkId); writer.Write(state.StableKey); writer.Write((int)state.Type); writer.Write(state.Revision); writer.Write(state.StatusFlags); writer.Write(state.Blessings); writer.Write(state.SpecialFlags); writer.Write(state.Look);
                writer.Write((byte)state.Meshes.Length);
                foreach (var mesh in state.Meshes) { writer.Write(mesh.Key); writer.Write(mesh.Flags); writer.Write(mesh.LayerToken); }
                var effects = state.Effects ?? Array.Empty<EnemyEffectState>();
                writer.Write((byte)effects.Length);
                foreach (var effect in effects) { writer.Write(effect.Key); writer.Write(effect.Flags); writer.Write(effect.LayerToken); }
                return stream.ToArray();
            }
        }

        internal static EnemyVisualState Decode(byte[] payload)
        {
            if (payload == null || payload.Length < 28 || payload.Length > 2400) throw new InvalidDataException("Invalid enemy visual payload size.");
            using (var stream = new MemoryStream(payload, false)) using (var reader = new BinaryReader(stream))
            {
                int length = reader.ReadByte();
                if (length < 1 || length > 128 || length > stream.Length - stream.Position - 26) throw new InvalidDataException("Invalid enemy visual scene.");
                var state = new EnemyVisualState
                {
                    Scene = Utf8.GetString(reader.ReadBytes(length)),
                    NetworkId = reader.ReadUInt32(),
                    StableKey = reader.ReadUInt32(),
                    Type = (EnemyType)reader.ReadInt32(),
                    Revision = reader.ReadUInt32(),
                    StatusFlags = reader.ReadByte(),
                    Blessings = reader.ReadInt32(),
                    SpecialFlags = reader.ReadUInt16(),
                    Look = reader.ReadByte()
                };
                int count = reader.ReadByte();
                if (count > MaximumMeshes) throw new InvalidDataException("Invalid enemy visual component count.");
                state.Meshes = new EnemyMeshState[count];
                for (int i = 0; i < count; i++) state.Meshes[i] = new EnemyMeshState { Key = reader.ReadUInt64(), Flags = reader.ReadByte(), LayerToken=reader.ReadByte() };
                int effectCount = reader.ReadByte();
                if (effectCount > MaximumEffects || stream.Length - stream.Position != effectCount * 10) throw new InvalidDataException("Invalid enemy visual effect count.");
                state.Effects = new EnemyEffectState[effectCount];
                for (int i = 0; i < effectCount; i++) state.Effects[i] = new EnemyEffectState { Key = reader.ReadUInt64(), Flags = reader.ReadByte(), LayerToken=reader.ReadByte() };
                Validate(state);
                return state;
            }
        }

        private static void Validate(EnemyVisualState state)
        {
            if (state == null || string.IsNullOrWhiteSpace(state.Scene) || state.NetworkId == 0 || state.Revision == 0 ||
                !Enum.IsDefined(typeof(EnemyType), state.Type) || state.StatusFlags > 31 || state.Look > 7 || state.SpecialFlags > 16383 || ((state.SpecialFlags & 4096) != 0 && (state.SpecialFlags & 2048) == 0) || state.Blessings < 0 || state.Blessings > 10000 || state.Meshes == null || state.Meshes.Length > MaximumMeshes ||
                (state.Effects != null && state.Effects.Length > MaximumEffects))
                throw new InvalidDataException("Invalid enemy visual identity.");
            foreach (char c in state.Scene) if (char.IsControl(c)) throw new InvalidDataException("Invalid enemy visual scene.");
            for (int i = 0; i < state.Meshes.Length; i++)
            {
                if (state.Meshes[i].LayerToken>32 || state.Meshes[i].Key == 0 || state.Meshes[i].Flags > 7) throw new InvalidDataException("Invalid enemy mesh state.");
                for (int j = 0; j < i; j++) if (state.Meshes[j].Key == state.Meshes[i].Key) throw new InvalidDataException("Duplicate enemy mesh key.");
            }
            if (state.Effects == null) return;
            for (int i = 0; i < state.Effects.Length; i++)
            {
                if (state.Effects[i].LayerToken>32 || state.Effects[i].Key == 0 || state.Effects[i].Flags > 31 || state.Effects[i].Flags > 7 && (state.Effects[i].Flags & 16) == 0)
                    throw new InvalidDataException("Invalid enemy effect state.");
                for (int j = 0; j < i; j++) if (state.Effects[j].Key == state.Effects[i].Key) throw new InvalidDataException("Duplicate enemy effect key.");
            }
        }
        internal static void WriteBossPoses(BinaryWriter writer, EnemyBossPose[] poses)
        {
            int count = poses == null ? 0 : poses.Length;
            if (count > 127) throw new InvalidDataException("Too many boss pose roles.");
            writer.Write((byte)count);
            for (int i = 0; i < count; i++)
            {
                var p = poses[i];
                if (!ValidPose(p)) throw new InvalidDataException("Invalid boss pose.");
                for (int j = 0; j < i; j++) if (poses[j].Role == p.Role) throw new InvalidDataException("Duplicate boss pose role.");
                writer.Write((byte)(p.Role | (p.HasTransform ? 128 : 0))); writer.Write(p.Rotation.x); writer.Write(p.Rotation.y); writer.Write(p.Rotation.z); writer.Write(p.Rotation.w);
                if (p.HasTransform) { writer.Write(p.Position.x); writer.Write(p.Position.y); writer.Write(p.Position.z); writer.Write(p.Scale.x); writer.Write(p.Scale.y); writer.Write(p.Scale.z); }
            }
        }
        internal static EnemyBossPose[] ReadBossPoses(BinaryReader reader)
        {
            int count = reader.ReadByte();
            if (count > 127) throw new InvalidDataException("Too many boss pose roles.");
            var poses = new EnemyBossPose[count];
            for (int i = 0; i < count; i++)
            {
                byte tag = reader.ReadByte();
                var p = new EnemyBossPose { Role = (byte)(tag & 127), HasTransform = (tag & 128) != 0, Rotation = new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()) };
                if (p.HasTransform) { p.Position = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()); p.Scale = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()); }
                if (!ValidPose(p)) throw new InvalidDataException("Invalid boss pose.");
                for (int j = 0; j < i; j++) if (poses[j].Role == p.Role) throw new InvalidDataException("Duplicate boss pose role.");
                poses[i] = p;
            }
            return poses;
        }
        internal static bool ValidPose(EnemyBossPose pose) => pose.Role >= 1 && pose.Role <= 127 && ValidPoseRotation(pose.Rotation) &&
            (!pose.HasTransform || ValidPoseVector(pose.Position) && ValidPoseVector(pose.Scale));
        private static bool ValidPoseVector(Vector3 value) => Finite(value.x) && Finite(value.y) && Finite(value.z) && Math.Abs(value.x) <= 100000 && Math.Abs(value.y) <= 100000 && Math.Abs(value.z) <= 100000;
        internal static bool ValidPoseRotation(Quaternion rotation)
        {
            float norm = rotation.x * rotation.x + rotation.y * rotation.y + rotation.z * rotation.z + rotation.w * rotation.w;
            return Finite(norm) && norm >= .5f && norm <= 1.5f;
        }
        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
