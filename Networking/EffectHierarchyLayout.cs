using System;
using System.Collections.Generic;

namespace ULTRAKILL.Bloodlink.Networking
{
    // Defines a native effect by its authored hierarchy, excluding runtime
    // children such as LineRendererPortalHelper's generated portal segments.
    internal sealed class EffectHierarchyLayout
    {
        private readonly string[] names;
        private readonly int[] parents, ordinals;
        internal int Count => names.Length;

        internal EffectHierarchyLayout(string[] names, int[] parents)
        {
            Validate(names, parents);
            this.names = (string[])names.Clone(); this.parents = (int[])parents.Clone();
            ordinals = Occurrences(names, parents);
        }

        private static void Validate(string[] names, int[] parents)
        {
            if (names == null || parents == null || names.Length == 0 || names.Length != parents.Length || parents[0] != -1)
                throw new ArgumentException("Invalid effect hierarchy.");
            for (int i = 0; i < names.Length; i++)
                if (names[i] == null || (i > 0 && (parents[i] < 0 || parents[i] >= i)))
                    throw new ArgumentException("Effect hierarchy must be parent-first.");
        }

        private static int[] Occurrences(string[] names, int[] parents)
        {
            var result = new int[names.Length];
            var counts = new Dictionary<(int, string), int>();
            for (int i = 1; i < names.Length; i++)
            {
                var key = (parents[i], names[i]); counts.TryGetValue(key, out var count);
                result[i] = count; counts[key] = count + 1;
            }
            return result;
        }

        internal int[] Resolve(string[] liveNames, int[] liveParents)
        {
            Validate(liveNames, liveParents);
            var occurrences = Occurrences(liveNames, liveParents);
            var children = new Dictionary<(int, string, int), int>();
            for (int i = 1; i < liveNames.Length; i++) children[(liveParents[i], liveNames[i], occurrences[i])] = i;
            var result = new int[Count]; result[0] = 0; // Clone suffix/root rename is irrelevant.
            for (int i = 1; i < Count; i++)
            {
                int parent = result[parents[i]];
                result[i] = parent >= 0 && children.TryGetValue((parent, names[i], ordinals[i]), out var child) ? child : -1;
            }
            return result;
        }
    }

    internal static class EffectInterpolation
    {
        internal static float Interval(float elapsed)
            => float.IsNaN(elapsed) || float.IsInfinity(elapsed) ? .05f : Math.Max(.025f, Math.Min(.2f, elapsed));
        internal static float Fraction(float now, float received, float interval)
        {
            float elapsed = now - received;
            if (float.IsNaN(elapsed) || float.IsInfinity(elapsed)) return 1;
            return Math.Max(0, Math.Min(1, elapsed / Interval(interval)));
        }
        internal static float Component(float previous, float current, float fraction) => previous + (current - previous) * fraction;
        internal static void Rotation(float ax,float ay,float az,float aw,float bx,float by,float bz,float bw,float fraction,
            out float x,out float y,out float z,out float w)
        {
            // q and -q describe the same rotation. Interpolating them without
            // choosing a hemisphere passes through a zero quaternion.
            if(ax*bx+ay*by+az*bz+aw*bw<0){bx=-bx;by=-by;bz=-bz;bw=-bw;}
            x=Component(ax,bx,fraction);y=Component(ay,by,fraction);z=Component(az,bz,fraction);w=Component(aw,bw,fraction);
            double length=Math.Sqrt((double)x*x+(double)y*y+(double)z*z+(double)w*w);
            if(length<.000001||double.IsNaN(length)||double.IsInfinity(length)){x=y=z=0;w=1;return;}
            x=(float)(x/length);y=(float)(y/length);z=(float)(z/length);w=(float)(w/length);
        }
    }
}
