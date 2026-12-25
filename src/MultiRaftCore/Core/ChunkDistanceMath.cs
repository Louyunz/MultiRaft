using System;
using System.Collections.Generic;

namespace MultiRaftCore.Core
{
    /// <summary>
    /// Pure C# helper for multi-ship XZ distance calculations used by ChunkManagerPatches.
    /// </summary>
    public static class ChunkDistanceMath
    {
        public struct PointXZ
        {
            public float X;
            public float Z;

            public PointXZ(float x, float z)
            {
                X = x;
                Z = z;
            }
        }

        public static float DistanceXZ(float ax, float az, float bx, float bz)
        {
            float dx = ax - bx;
            float dz = az - bz;
            return (float)Math.Sqrt(dx * dx + dz * dz);
        }

        public static float GetMinDistanceXZ(float targetX, float targetZ, float hostX, float hostZ, IList<PointXZ> extraShipPositions)
        {
            float best = DistanceXZ(targetX, targetZ, hostX, hostZ);
            if (extraShipPositions == null || extraShipPositions.Count == 0)
            {
                return best;
            }

            for (int i = 0; i < extraShipPositions.Count; i++)
            {
                PointXZ p = extraShipPositions[i];
                float d = DistanceXZ(targetX, targetZ, p.X, p.Z);
                if (d < best)
                {
                    best = d;
                }
            }
            return best;
        }
    }
}
