using UnityEngine;
using UnityEngine.UI;

namespace ULTRAKILL.Bloodlink.Core
{
    internal sealed class VoiceMicIndicator
    {
        internal Image Body;
        internal Image[] Cradle;
        internal Image Stem;
        internal Image Stand;
        internal Image Slash;

        internal void Apply(bool speaking, bool muted)
        {
            var color = muted ? new Color(0.95f, 0.35f, 0.35f, 1f) :
                speaking ? new Color(0.3f, 1f, 0.45f, 1f) : new Color(0.62f, 0.68f, 0.72f, 1f);
            if (Body != null) Body.color = color;
            if (Cradle != null) foreach (var image in Cradle) if (image != null) image.color = color;
            if (Stem != null) Stem.color = color;
            if (Stand != null) Stand.color = color;
            if (Slash != null) Slash.enabled = muted;
        }
    }
}
