using System;

namespace ULTRAKILL.Bloodlink.Replays
{
    // Which native weapon animation a recorded shot belongs to. The names are
    // the triggers (Set*) and states (Play) the game's own weapon scripts use.
    internal static class ReplayViewmodelMotion
    {
        internal const byte RevolverCharged = 1, ShotgunCore = 3, ShotgunSaw = 4, RocketNapalm = 9;
        private static readonly string[] revolver = { "Shoot" }, revolverCharged = { "ChargeShoot", "Shoot" },
            shotgun = { "Fire", "PumpFire" }, shotgunPump = { "PumpFire", "Fire" }, shotgunCore = { "Secondary Fire", "Fire" }, shotgunSaw = { "FireNoReload", "Fire" },
            hammer = { "Fire" }, hammerCore = { "NadeSpawn", "Fire" }, hammerSaw = { "SawingShot", "Fire" }, hammerStrong = { "FireStrong", "Fire" }, hammerStrongest = { "FireStrongest", "Fire" },
            simple = { "Shoot", "Fire" }, rocket = { "Fire", "Shoot" }, napalm = { "Spray", "Fire" };

        internal static string[] Names(byte slot, byte variation, bool alternate, byte kind, byte detail)
        {
            switch (slot)
            {
                case 1: return kind == RevolverCharged ? revolverCharged : revolver;
                case 2:
                    if (kind == ShotgunCore) return alternate ? hammerCore : shotgunCore;
                    if (kind == ShotgunSaw) return alternate ? hammerSaw : shotgunSaw;
                    if (!alternate) return variation == 1 ? shotgunPump : shotgun;
                    int tier = detail & 3;
                    return tier == 2 ? hammerStrongest : tier == 1 ? hammerStrong : hammer;
                case 3: case 4: return simple;
                case 5: return kind == RocketNapalm ? napalm : rocket;
                default: return Array.Empty<string>();
            }
        }
    }
}
