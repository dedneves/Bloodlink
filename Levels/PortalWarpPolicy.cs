using System;

namespace ULTRAKILL.Bloodlink.Levels
{
    // Inputs are in the unscaled authored entrance frame after unfolding the
    // destination through the native portal matrix. V1 snapshots store its root,
    // while native traversal uses the camera; capsule margins cover that offset.
    internal static class PortalWarpPolicy
    {
        internal static bool CrossesWithFlips(float ax,float ay,float az,float bx,float by,float bz,float width,float height,float budget,bool entryFlips,bool exitFlips)
        {
            for(int a=0;a<=(entryFlips?1:0);a++)for(int b=0;b<=(exitFlips?1:0);b++)
            {
                float sa=a==0?1:-1,sb=b==0?1:-1;
                if(Crosses(ax*sa,ay,az*sa,bx*sb,by,bz*sb,width,height,budget))return true;
            }
            return false;
        }
        internal static bool Crosses(float ax, float ay, float az, float bx, float by, float bz,
            float width, float height, float movementBudget)
        {
            if (!Finite(ax) || !Finite(ay) || !Finite(az) || !Finite(bx) || !Finite(by) || !Finite(bz) ||
                !Finite(width) || !Finite(height) || !Finite(movementBudget) || width <= 0 || height <= 0 || movementBudget <= 0) return false;
            double dx = bx - ax, dy = by - ay, dz = bz - az;
            double budget = Math.Min(66d, movementBudget) + 2d;
            if (dx * dx + dy * dy + dz * dz > budget * budget || dz <= .0001d || az > 2d || bz < -2d) return false;
            double t = Math.Max(0d, Math.Min(1d, -az / dz));
            double x = ax + dx * t, y = ay + dy * t;
            return Math.Abs(x) <= width * .5d + .75d && Math.Abs(y) <= height * .5d + 2d;
        }
        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
