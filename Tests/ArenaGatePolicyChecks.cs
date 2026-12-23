using System;
using ULTRAKILL.Bloodlink.Levels;
using ULTRAKILL.Bloodlink.UI;

internal static partial class Program
{
    private static void ArenaGatePolicyChecks()
    {
        Assert(ArenaGatePolicy.AwaitNativeOutro(true, 3f), "combat watchdog does not truncate a Prime outro after three seconds");
        Assert(ArenaGatePolicy.AwaitNativeOutro(true, 20f), "long native outro retains completion authority");
        Assert(!ArenaGatePolicy.AwaitNativeOutro(false, 1f), "completed outro releases watchdog immediately");
        Assert(!ArenaGatePolicy.AwaitNativeOutro(true, 30f), "broken native outro cannot block watchdog forever");
        Assert(!ArenaGatePolicy.SkullLockPending(0, 0), "no locks means no pending skull puzzle");
        Assert(!ArenaGatePolicy.SkullLockPending(3, 3), "a fully solved skull puzzle is not pending");
        Assert(ArenaGatePolicy.SkullLockPending(3, 2), "one unspent skull still blocks the combat-end rule");
        Assert(ArenaGatePolicy.SkullLockPending(1, 0), "an untouched skull door is never released by combat completion");
        Assert(ArenaGatePolicy.CombatEndReleases(0, 0), "combat doors without skull locks are released on completion");
        Assert(!ArenaGatePolicy.CombatEndReleases(3, 1), "combat completion does not release a skull door");
    }

    private static void NativeHudGeometryChecks()
    {
        foreach (var ratio in new[] { 4f / 3f, 16f / 9f, 21f / 9f, 32f / 9f })
        {
            float boxW = ratio * .247f, boxH = .108f * .68f;
            float fit = NativeHudGeometry.FitPanel(200f, 46f, .004f, .004f, boxW, boxH);
            Assert(fit > 0f && 200f * .004f * fit <= boxW + .00001f && 46f * .004f * fit <= boxH + .00001f, "native StatsPanel fits teammate region without stretching: " + ratio);
            Assert(Math.Abs((200f * .004f * fit) / (46f * .004f * fit) - 200f / 46f) < .0001f, "native health panel aspect is preserved");
        }
        Assert(NativeHudGeometry.FitPanel(0f, 46f, 1f, 1f, 1f, 1f) == 0f, "invalid template dimensions are rejected");
        Assert(NativeHudGeometry.FitPanel(200f, 46f, float.NaN, 1f, 1f, 1f) == 0f, "invalid inherited scale cannot create a giant panel");
        foreach (var screen in new[] { new[] { 1920, 1080 }, new[] { 2560, 1440 }, new[] { 1366, 768 }, new[] { 1280, 1024 }, new[] { 3440, 1440 }, new[] { 1280, 720 } })
            foreach (int count in new[] { 1, 3, 7, 16 })
                for (int slot = 0; slot < count; slot++)
                {
                    NativeHudGeometry.TeammateBox(screen[0], screen[1], slot, count, out var x, out var y, out var w, out var h);
                    Assert(x >= 0 && y >= 0 && x + w <= screen[0] && y + h <= screen[1], "teammate region remains inside actual screen: " + screen[0] + "x" + screen[1] + "/" + slot);
                    if (slot > 0)
                    { NativeHudGeometry.TeammateBox(screen[0], screen[1], slot - 1, count, out _, out var previousY, out _, out _); Assert(y + h < previousY, "stacked teammate regions do not overlap"); }
                }
        NativeHudGeometry.TeammateBox(1920, 1080, 0, 3, out var px, out var py, out var pw, out var ph);
        Assert(px == 18f && Math.Abs(py - 974f) < .001f && pw == 340f && ph == 88f, "1080p teammate card uses measured 18px margin and 340x88px region");
        float width, height;
        NativeHudGeometry.WorldSize(90f, 16f / 9f, 1f, 6f, out width, out height);
        Assert(Math.Abs(height - 12f) < .001f && Math.Abs(width - 12f * 16f / 9f) < .001f,
            "90-degree FOV at 6 m spans exactly 12 m of height");
        NativeHudGeometry.WorldSize(90f, 4f, 1f, 6f, out width, out height);
        Assert(Math.Abs(width - height * 4f) < .001f, "ultrawide aspect widens the visible world rectangle");
        NativeHudGeometry.WorldSize(60f, 16f / 9f, 1f, 6f, out width, out height);
        Assert(height < 12f, "zoomed FOV shrinks the visible world rectangle");
        NativeHudGeometry.WorldSize(90f, 16f / 9f, .5f, 6f, out width, out height);
        Assert(Math.Abs(width - 12f * 16f / 9f * .5f) < .001f, "HUD camera X scale compensates aspect linearly");
        NativeHudGeometry.WorldSize(float.NaN, 0f, float.PositiveInfinity, -4f, out width, out height);
        Assert(width > 0f && height > 0f && !float.IsNaN(width) && !float.IsNaN(height), "degenerate camera parameters fall back safely");
    }
}
