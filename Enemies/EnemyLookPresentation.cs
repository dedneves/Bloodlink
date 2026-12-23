using UnityEngine;

namespace ULTRAKILL.Bloodlink.Enemies
{
    // Warnings the native controllers draw by swapping a colour or a material:
    // the sentry's aiming light, the Stalker's lamp, the Swordsmachine's hot blade,
    // Gabriel's wings, the Cerberus' orb and the Mindflayer's tentacles.
    internal sealed partial class EnemyVisualBinding
    {
        private byte lastLook, remoteLook;
        private int appliedLook = -1;
        private bool lookKnown;
        private Turret turret; private Stalker stalker; private SwordsMachine swords; private Idol idol;
        private GabrielBase gabriel; private StatueBoss statue; private Mindflayer mindflayer;
        private Light lamp; private Material plainSword;
        private SkinnedMeshRenderer gabrielSkin; private Material[] plainGabriel;
        private float fullOrbRange;
        private readonly System.Collections.Generic.List<TrailRenderer> tentacles = new System.Collections.Generic.List<TrailRenderer>();
        private Gradient plainTentacle;
        private static readonly Color KickLight = new Color(.35f, .55f, 1f), DeadLight = new Color(.05f, .05f, .05f, 1f);

        private void DiscoverLook()
        {
            if (lookKnown || owner == null) return;
            lookKnown = true;
            turret = owner.GetComponent<Turret>(); stalker = owner.GetComponent<Stalker>(); swords = owner.GetComponent<SwordsMachine>(); idol = owner.GetComponent<Idol>();
            if (turret != null || stalker != null) lamp = owner.GetComponentInChildren<Light>(true);
            if (swords != null && swords.swordMR != null) plainSword = swords.swordMR.sharedMaterial;
            gabriel = owner.GetComponent<GabrielBase>(); statue = owner.GetComponent<StatueBoss>(); mindflayer = owner.GetComponent<Mindflayer>();
            if (gabriel != null)
            {
                gabrielSkin = owner.GetComponentInChildren<SkinnedMeshRenderer>(true);
                plainGabriel = gabrielSkin != null ? gabrielSkin.sharedMaterials : null;
                if (plainGabriel != null && plainGabriel.Length < 2) plainGabriel = null;
            }
            if (statue != null) { lamp = owner.GetComponentInChildren<Light>(true); if (lamp != null) fullOrbRange = lamp.range; }
            if (mindflayer != null && mindflayer.tentacles != null)
                foreach (var tentacle in mindflayer.tentacles)
                    if (tentacle != null && tentacle.TryGetComponent<TrailRenderer>(out var trail)) { tentacles.Add(trail); if (plainTentacle == null) plainTentacle = trail.colorGradient; }
        }
        private static bool Same(Color a, Color b) => Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b) < .02f;

        internal byte CaptureLook()
        {
            DiscoverLook();
            if (turret != null)
            {
                var light = turret.antennaLight; if (light == null) return 0;
                return Same(light.color, turret.attackingLightsColor) ? (byte)1 : Same(light.color, KickLight) ? (byte)2 : Same(light.color, DeadLight) ? (byte)3 : (byte)0;
            }
            if (stalker != null && stalker.lightColors != null)
            {
                int index = System.Array.IndexOf(stalker.lightColors, stalker.currentColor);
                return (byte)(Mathf.Clamp(index, 0, 3) | (stalker.blinking ? 4 : 0));
            }
            if (swords != null && swords.swordMR != null)
            {
                var material = swords.swordMR.sharedMaterial;
                return material == null ? (byte)0 : material == swords.heatMat ? (byte)1 : material == swords.enragedSword ? (byte)2 : (byte)0;
            }
            if (gabriel != null) return (byte)((gabriel.enraged ? 1 : 0) | (gabriel.juggled ? 2 : 0));
            if (statue != null) return statue.orbLight == null ? (byte)0 :
                (byte)((statue.orbLight.range < statue.originalLightRange && !statue.orbGrowing ? 1 : 0) | (statue.enraged ? 2 : 0));
            if (mindflayer != null) return mindflayer.enraged ? (byte)1 : (byte)0;
            return 0;
        }

        private void ApplyLook()
        {
            DiscoverLook(); ApplyBuffs();
            if (stalker != null && lamp != null && stalker.lightColors != null)
            {
                int index = Mathf.Min(remoteLook & 3, stalker.lightColors.Length - 1); if (index < 0) return;
                // The lamp dims with the Stalker's health and blinks ten times a second.
                var body = stalker.mach != null ? stalker.mach : owner.GetComponent<global::Enemy>();
                float full = body != null && body.originalHealth > 0f ? body.originalHealth : 1f;
                var colour = stalker.lightColors[index] * (body != null ? Mathf.Clamp01((body.health + .2f) / (full + .2f)) : 1f);
                if ((remoteLook & 4) != 0 && Mathf.Repeat(Time.time, .2f) < .1f) colour = Color.black;
                if (lamp.color == colour) return;
                lamp.color = colour;
                if (stalker.canRenderer != null) stalker.canRenderer.material.SetColor("_EmissiveColor", colour);
                return;
            }
            if (statue != null && lamp != null)
            {
                // The orb goes dark when thrown and swells back in the fist.
                float full = (remoteLook & 2) != 0 ? fullOrbRange * 2f : fullOrbRange;
                lamp.range = (remoteLook & 1) != 0 ? 0f : lamp.range > full ? full : Mathf.MoveTowards(lamp.range, full, Time.deltaTime * 20f);
                return;
            }
            if (appliedLook == remoteLook) return;
            appliedLook = remoteLook;
            if (turret != null)
            {
                if (turret.smr == null) turret.smr = owner.GetComponentInChildren<SkinnedMeshRenderer>(true);
                if (turret.antennaLight == null) turret.antennaLight = lamp;
                turret.ChangeLightsColor(remoteLook == 1 ? turret.attackingLightsColor : remoteLook == 2 ? KickLight : remoteLook == 3 ? DeadLight : turret.defaultLightsColor);
            }
            else if (swords != null && swords.swordMR != null)
                swords.swordMR.sharedMaterial = remoteLook == 1 && swords.heatMat != null ? swords.heatMat :
                    remoteLook == 2 && swords.enragedSword != null ? swords.enragedSword : plainSword;
            else if (gabriel != null) ShowGabriel((remoteLook & 1) != 0, (remoteLook & 2) != 0);
            else if (mindflayer != null) ShowTentacles(remoteLook != 0);
        }

        // GabrielBase.EnrageNow / JuggleStart: other skin, wings gone while he is knocked about.
        private void ShowGabriel(bool enraged, bool wingless)
        {
            if (gabrielSkin == null || plainGabriel == null) return;
            var materials = gabrielSkin.sharedMaterials; if (materials.Length < 2) return;
            materials[0] = enraged && gabriel.enrageBody != null ? gabriel.enrageBody : plainGabriel[0];
            materials[1] = enraged && gabriel.enrageWing != null ? gabriel.enrageWing : plainGabriel[1];
            gabrielSkin.sharedMaterials = materials;
            if (plainGabriel[1] != null) plainGabriel[1].SetFloat("_OpacScale", wingless ? 0f : 1f);
        }
        private void ShowTentacles(bool enraged)
        {
            if (tentacles.Count == 0) return;
            var gradient = plainTentacle;
            if (enraged)
            {
                gradient = new Gradient();
                gradient.SetKeys(new[] { new GradientColorKey(Color.red, 0f), new GradientColorKey(Color.red, 1f) },
                    new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
            }
            foreach (var trail in tentacles) if (trail != null) trail.colorGradient = gradient;
        }

        // Radiance can be granted in the middle of a fight by an event that only the host runs.
        private byte BuffFlags() => (byte)((owner.speedBuff ? 4 : 0) | (owner.damageBuff ? 8 : 0) | (owner.healthBuff ? 16 : 0));
        private void ApplyBuffs()
        {
            int wanted = remoteStatus & 28;
            if (wanted == BuffFlags()) return;
            owner.speedBuffRequests = (wanted & 4) != 0 ? 1 : 0; owner.damageBuffRequests = (wanted & 8) != 0 ? 1 : 0; owner.healthBuffRequests = (wanted & 16) != 0 ? 1 : 0;
            owner.UpdateBuffs(visualsOnly: true, particle: wanted != 0);
            if (idol == null || idol.beam == null || idol.halo == null) return;
            if (idol.unradiantBeam == null) idol.unradiantBeam = idol.beam.sharedMaterial;
            if (idol.unradiantHalo == null) { idol.unradiantHalo = idol.halo.sprite; idol.haloColor = idol.halo.color; }
            if (idol.eid == null) idol.eid = owner;
            idol.UpdateBuff();
        }
        private void RestoreLook()
        {
            if (appliedLook > 0 && owner != null && !owner.dead)
            {
                if (turret != null) turret.ChangeLightsColor(turret.defaultLightsColor);
                if (swords != null && swords.swordMR != null && plainSword != null) swords.swordMR.sharedMaterial = plainSword;
                if (gabriel != null) ShowGabriel(false, false);
                if (mindflayer != null) ShowTentacles(false);
            }
            appliedLook = -1;
        }
    }
}
