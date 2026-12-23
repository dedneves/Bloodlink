using System;
using System.Collections.Generic;
using ULTRAKILL.Bloodlink.Replays;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Core
{
    // The glow of a charged railcannon, hot nailgun barrels, the revolver's
    // screen, the jackhammer's meter, a spinning chainsaw and the player's own
    // weapon colours: recorded from the weapon in hand, shown on its copy.
    public sealed partial class BloodlinkPlugin
    {
        // Apart from the plugin: asking the engine for these must wait until a
        // replay needs them.
        private static class ReplayLookIds
        {
            internal static readonly int Intensity = Shader.PropertyToID("_EmissiveIntensity"), Emissive = Shader.PropertyToID("_EmissiveColor"), Color = Shader.PropertyToID("_Color"),
                Heat = Shader.PropertyToID("_TintColor"), Custom1 = Shader.PropertyToID("_CustomColor1"), Custom2 = Shader.PropertyToID("_CustomColor2"), Custom3 = Shader.PropertyToID("_CustomColor3"),
                Texture = Shader.PropertyToID("_MainTex"), EmissiveTexture = Shader.PropertyToID("_EmissiveTex"), TextureArea = Shader.PropertyToID("_MainTex_ST");
        }
        private MaterialPropertyBlock replayLookBlock;
        private readonly List<Material> replayLookSlots = new List<Material>();
        // Reading a name copies it: once per texture or material is enough.
        private readonly Dictionary<int, string> replayLookNames = new Dictionary<int, string>();
        private string ReplayLookName(UnityEngine.Object asset)
        {
            if (asset == null) return null;
            int id = asset.GetInstanceID();
            if (!replayLookNames.TryGetValue(id, out var name)) replayLookNames[id] = name = ReplayLook.BaseName(asset.name);
            return name;
        }
        private static uint PackLook(Color color) => ReplayLook.Pack(color.r, color.g, color.b, color.a);
        private static Color UnpackLook(uint color) => new Color(ReplayLook.Channel(color, 0), ReplayLook.Channel(color, 1), ReplayLook.Channel(color, 2), ReplayLook.Channel(color, 3));

        // ------------------------------------------------------------ recording

        // Parts the game changes in a way of its own.
        private static void DescribeReplayRigLooks(ReplayRig rig)
        {
            Renderer meter = null, sink = null, body = null, blade = null;
            if (rig.Root.TryGetComponent<Shotgun>(out var shotgun))
            { sink = shotgun.heatSinkSMR; body = shotgun.chainsawRenderer; blade = shotgun.chainsawBladeScroll != null ? shotgun.chainsawBladeScroll.GetComponent<MeshRenderer>() : null; }
            else if (rig.Root.TryGetComponent<ShotgunHammer>(out var hammer))
            { meter = hammer.meter; body = hammer.chainsawRenderer; blade = hammer.chainsawBladeScroll != null ? hammer.chainsawBladeScroll.GetComponent<MeshRenderer>() : null; }
            foreach (var node in rig.Nodes)
            {
                if (node.Renderer == null) continue;
                node.LookSlot = node.Renderer == meter ? 1 : node.Renderer == sink ? 3 : -1;
                node.Heats = node.Renderer == sink; node.Swaps = node.Renderer == body || node.Renderer == blade;
            }
        }
        private void CaptureReplayRigLook(ReplayRigNode node)
        {
            var renderer = node.Renderer;
            if (renderer == null || !renderer.enabled || !node.G.activeInHierarchy) return;
            var look = ReplayLook.Empty; look.Slot = node.LookSlot;
            if (node.Heats)
            {
                renderer.GetSharedMaterials(replayLookSlots);
                if (replayLookSlots.Count > node.LookSlot && replayLookSlots[node.LookSlot] is Material heated && heated != null && heated.HasProperty(ReplayLookIds.Heat))
                { look.Set |= ReplayLook.Heat; look.HeatValue = PackLook(heated.GetColor(ReplayLookIds.Heat)); }
                replayLookSlots.Clear();
            }
            else if (renderer.HasPropertyBlock())
            {
                var block = replayLookBlock ??= new MaterialPropertyBlock();
                if (node.LookSlot >= 0) renderer.GetPropertyBlock(block, node.LookSlot); else renderer.GetPropertyBlock(block);
                if (block.HasFloat(ReplayLookIds.Intensity)) { look.Set |= ReplayLook.Intensity; look.IntensityValue = ReplayLook.Step(block.GetFloat(ReplayLookIds.Intensity)); }
                if (block.HasColor(ReplayLookIds.Emissive)) { look.Set |= ReplayLook.Emissive; look.EmissiveValue = PackLook(block.GetColor(ReplayLookIds.Emissive)); }
                if (block.HasColor(ReplayLookIds.Color)) { look.Set |= ReplayLook.Tint; look.TintValue = PackLook(block.GetColor(ReplayLookIds.Color)); }
                if (block.HasColor(ReplayLookIds.Custom1)) { look.Set |= ReplayLook.Custom1; look.Custom1Value = PackLook(block.GetColor(ReplayLookIds.Custom1)); }
                if (block.HasColor(ReplayLookIds.Custom2)) { look.Set |= ReplayLook.Custom2; look.Custom2Value = PackLook(block.GetColor(ReplayLookIds.Custom2)); }
                if (block.HasColor(ReplayLookIds.Custom3)) { look.Set |= ReplayLook.Custom3; look.Custom3Value = PackLook(block.GetColor(ReplayLookIds.Custom3)); }
                if (block.HasTexture(ReplayLookIds.Texture)) look.Texture = ReplayLookName(block.GetTexture(ReplayLookIds.Texture));
                if (block.HasTexture(ReplayLookIds.EmissiveTexture)) look.EmissiveTexture = ReplayLookName(block.GetTexture(ReplayLookIds.EmissiveTexture));
            }
            if (node.Swaps) look.Material = ReplayLookName(renderer.sharedMaterial);
            if (look.IsEmpty || look.Equals(node.Look)) return;
            if (RecordReplayState(node.LookState, look.Write())) node.Look = look;
        }

        // ------------------------------------------------------------ playback

        // What a weapon may put on itself, by name, taken from the weapon the
        // copy was made of.
        private readonly Dictionary<string, UnityEngine.Object> replayLookAssets = new Dictionary<string, UnityEngine.Object>(StringComparer.Ordinal);
        private void AddReplayLookAsset(char kind, UnityEngine.Object asset)
        { if (asset != null) replayLookAssets[kind + ReplayLook.BaseName(asset.name)] = asset; }
        private void CollectReplayLookAssets(GameObject source)
        {
            foreach (var revolver in source.GetComponentsInChildren<Revolver>(true))
            {
                AddReplayLookAsset('t', revolver.batteryFull); AddReplayLookAsset('t', revolver.batteryMid); AddReplayLookAsset('t', revolver.batteryLow);
                foreach (var texture in revolver.batteryCharges ?? Array.Empty<Texture2D>()) AddReplayLookAsset('t', texture);
            }
            foreach (var hammer in source.GetComponentsInChildren<ShotgunHammer>(true))
            {
                foreach (var texture in hammer.meterEmissives ?? Array.Empty<Texture>()) AddReplayLookAsset('t', texture);
                CollectReplayChainsaw(hammer.chainsawRenderer, hammer.chainsawBladeScroll, hammer.chainsawMaterial, hammer.chainsawBrokenMaterial, hammer.chainsawBladeMaterial, hammer.chainsawBladeMotionMaterial);
            }
            foreach (var shotgun in source.GetComponentsInChildren<Shotgun>(true))
                CollectReplayChainsaw(shotgun.chainsawRenderer, shotgun.chainsawBladeScroll, shotgun.chainsawMaterial, shotgun.chainsawBrokenMaterial, shotgun.chainsawBladeMaterial, shotgun.chainsawBladeMotionMaterial);
        }
        private void CollectReplayChainsaw(Renderer body, Component blade, params Material[] materials)
        {
            if (body != null) AddReplayLookAsset('m', body.sharedMaterial);
            if (blade != null && blade.TryGetComponent<MeshRenderer>(out var disc)) AddReplayLookAsset('m', disc.sharedMaterial);
            foreach (var material in materials) AddReplayLookAsset('m', material);
        }
        private void ApplyReplayPovLook(ReplayPovNode node)
        {
            if (node.Look == null || node.Renderer == null) return;
            int index = node.Look.IndexAt(replayClock);
            if (index == node.LookIndex) return;
            node.LookIndex = index;
            if (index < 0) return;
            var look = ReplayLook.Read(node.Look.Values[index]);
            if (look.Material != null && replayLookAssets.TryGetValue('m' + look.Material, out var swapped) && swapped is Material material && material != null && node.Renderer.sharedMaterial != material)
                node.Renderer.sharedMaterial = material;
            if (look.Set == 0 && look.Texture == null && look.EmissiveTexture == null) return;
            if (look.Slot >= 0)
            {
                node.Renderer.GetSharedMaterials(replayLookSlots); int count = replayLookSlots.Count; replayLookSlots.Clear();
                if (look.Slot >= count) return;
            }
            var block = replayLookBlock ??= new MaterialPropertyBlock();
            if (look.Slot >= 0) node.Renderer.GetPropertyBlock(block, look.Slot); else node.Renderer.GetPropertyBlock(block);
            if ((look.Set & ReplayLook.Intensity) != 0) block.SetFloat(ReplayLookIds.Intensity, look.IntensityValue / ReplayLook.IntensitySteps);
            if ((look.Set & ReplayLook.Emissive) != 0) block.SetColor(ReplayLookIds.Emissive, UnpackLook(look.EmissiveValue));
            if ((look.Set & ReplayLook.Tint) != 0) block.SetColor(ReplayLookIds.Color, UnpackLook(look.TintValue));
            if ((look.Set & ReplayLook.Heat) != 0) block.SetColor(ReplayLookIds.Heat, UnpackLook(look.HeatValue));
            if ((look.Set & ReplayLook.Custom1) != 0) block.SetColor(ReplayLookIds.Custom1, UnpackLook(look.Custom1Value));
            if ((look.Set & ReplayLook.Custom2) != 0) block.SetColor(ReplayLookIds.Custom2, UnpackLook(look.Custom2Value));
            if ((look.Set & ReplayLook.Custom3) != 0) block.SetColor(ReplayLookIds.Custom3, UnpackLook(look.Custom3Value));
            if (look.Texture != null && replayLookAssets.TryGetValue('t' + look.Texture, out var screen) && screen is Texture texture && texture != null) block.SetTexture(ReplayLookIds.Texture, texture);
            if (look.EmissiveTexture != null && replayLookAssets.TryGetValue('t' + look.EmissiveTexture, out var lit) && lit is Texture glow && glow != null) block.SetTexture(ReplayLookIds.EmissiveTexture, glow);
            if (look.Slot >= 0) node.Renderer.SetPropertyBlock(block, look.Slot); else node.Renderer.SetPropertyBlock(block);
        }
        // Colours live on the renderer and are not part of a copied object.
        private void CopyReplayLooks(Renderer[] from, GameObject copy)
        {
            var to = copy.GetComponentsInChildren<Renderer>(true);
            if (to.Length != from.Length) return;
            var block = replayLookBlock ??= new MaterialPropertyBlock();
            for (int i = 0; i < from.Length; i++)
            {
                if (from[i] == null || !from[i].HasPropertyBlock()) continue;
                from[i].GetPropertyBlock(block);
                if (!block.isEmpty) to[i].SetPropertyBlock(block);
            }
        }
    }
}
