using System;

namespace ULTRAKILL.Bloodlink.UI
{
    internal readonly struct MainMenuButtonRow
    {
        internal const float Gap = 10f;
        internal const float MuseumShare = 0.44f;

        internal readonly float Left;
        internal readonly float Top;
        internal readonly float MuseumWidth;
        internal readonly float BloodlinkWidth;
        internal readonly float Height;
        internal float BloodlinkLeft => Left + MuseumWidth + Gap;

        internal MainMenuButtonRow(float width, float height, float x, float y, float pivotX, float pivotY)
        {
            if (float.IsNaN(width) || float.IsInfinity(width) || width <= Gap ||
                float.IsNaN(height) || float.IsInfinity(height) || height <= 0f)
                throw new ArgumentOutOfRangeException(nameof(width), "The native menu button must have a valid size.");

            // Convert the original pivot position into a top-left position once.
            // Both new buttons then share the original top edge and total width.
            Left = x - pivotX * width;
            Top = y + (1f - pivotY) * height;
            MuseumWidth = (width - Gap) * MuseumShare;
            BloodlinkWidth = width - Gap - MuseumWidth;
            Height = height;
        }
    }
}
