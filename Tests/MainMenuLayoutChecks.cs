using System;
using ULTRAKILL.Bloodlink.UI;

internal static partial class Program
{
    private static void MainMenuLayoutChecks()
    {
        // Geometry read from the shipped main-menu scene: Credits (MUSEUM)
        // starts at (-50,-320), is 420x70 and uses the top-left pivot (0,1).
        var native = new MainMenuButtonRow(420f, 70f, -50f, -320f, 0f, 1f);
        Assert(native.Left == -50f, "MUSEUM keeps the native menu's left edge instead of moving outside the column");
        Assert(native.Top == -320f, "both button tops remain on the MUSEUM row, below OPTIONS");
        Assert(Math.Abs(native.MuseumWidth - 180.4f) < 0.001f, "MUSEUM is actually narrowed in local pixels");
        Assert(Math.Abs(native.BloodlinkWidth - 229.6f) < 0.001f, "BLOODLINK receives the remaining row width");
        Assert(native.Height == 70f, "buttons retain the native button height");
        foreach (var width in new[] { 210f, 420f, 840f })
        {
            foreach (var pivotX in new[] { 0f, 0.5f, 1f })
            {
                foreach (var pivotY in new[] { 0f, 0.5f, 1f })
                {
                    var row = new MainMenuButtonRow(width, 70f, 30f, -200f, pivotX, pivotY);
                    Assert(row.MuseumWidth > 0f && row.BloodlinkWidth > 0f, "both menu buttons have positive visible width");
                    Assert(Math.Abs(row.BloodlinkLeft - row.Left - row.MuseumWidth - MainMenuButtonRow.Gap) < 0.001f,
                        "native menu button hit rectangles do not overlap");
                    Assert(Math.Abs(row.BloodlinkLeft + row.BloodlinkWidth - (30f + (1f - pivotX) * width)) < 0.001f,
                        "BLOODLINK right edge stays inside the original menu column");
                    Assert(Math.Abs(row.Top - (-200f + (1f - pivotY) * 70f)) < 0.001f,
                        "top-edge placement is preserved for alternate native pivots");
                }
            }
        }
    }
}
