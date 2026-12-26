using System;
using System.Collections.Generic;

namespace MultiRaftCore.CrossWorld
{
    /// <summary>
    /// Pure C# XZ footprint and safe open-water spawn position solver for cross-world ships.
    /// Zero Unity dependencies so it can be unit-tested standalone.
    /// </summary>
    public static class ShipSpawnPlacement
    {
        public struct FootprintXZ
        {
            public float MinX;
            public float MaxX;
            public float MinZ;
            public float MaxZ;
            public float CenterX;
            public float CenterZ;
            public float HalfWidth;
            public float HalfLength;
            public float Radius;
        }

        public struct ExistingShipFootprint
        {
            public float PosX;
            public float PosZ;
            public float Radius;

            public ExistingShipFootprint(float posX, float posZ, float radius)
            {
                PosX = posX;
                PosZ = posZ;
                Radius = radius;
            }
        }

        private static readonly float[] DirWeightsR = new float[]
        {
            1f, -1f, 0f, 0.70710678f, -0.70710678f, 0.70710678f, -0.70710678f, 0f
        };

        private static readonly float[] DirWeightsF = new float[]
        {
            0f, 0f, -1f, -0.70710678f, -0.70710678f, 0.70710678f, 0.70710678f, 1f
        };

        public static FootprintXZ ComputeBlueprintFootprint(IList<float> xs, IList<float> zs, float blockHalfSize = 0.75f)
        {
            int count = xs != null && zs != null ? Math.Min(xs.Count, zs.Count) : 0;
            if (count <= 0)
            {
                return new FootprintXZ
                {
                    MinX = -3f,
                    MaxX = 3f,
                    MinZ = -3f,
                    MaxZ = 3f,
                    CenterX = 0f,
                    CenterZ = 0f,
                    HalfWidth = 3f,
                    HalfLength = 3f,
                    Radius = 4.25f
                };
            }

            float minX = xs[0];
            float maxX = xs[0];
            float minZ = zs[0];
            float maxZ = zs[0];
            for (int i = 1; i < count; i++)
            {
                float x = xs[i];
                float z = zs[i];
                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                if (z < minZ) minZ = z;
                if (z > maxZ) maxZ = z;
            }

            minX -= blockHalfSize;
            maxX += blockHalfSize;
            minZ -= blockHalfSize;
            maxZ += blockHalfSize;

            float halfW = (maxX - minX) * 0.5f;
            float halfL = (maxZ - minZ) * 0.5f;
            float radius = (float)Math.Sqrt(halfW * halfW + halfL * halfL);

            return new FootprintXZ
            {
                MinX = minX,
                MaxX = maxX,
                MinZ = minZ,
                MaxZ = maxZ,
                CenterX = (minX + maxX) * 0.5f,
                CenterZ = (minZ + maxZ) * 0.5f,
                HalfWidth = halfW,
                HalfLength = halfL,
                Radius = radius
            };
        }

        public static bool TryChooseSpawnPosition(
            float hostX,
            float hostZ,
            float rightX,
            float rightZ,
            float fwdX,
            float fwdZ,
            float hostRadius,
            float incomingRadius,
            IList<ExistingShipFootprint> existingShips,
            float minGapMeters,
            float baseStepOffset,
            Func<float, float, float, bool> isWaterClear,
            out float outX,
            out float outZ)
        {
            float rLen = (float)Math.Sqrt(rightX * rightX + rightZ * rightZ);
            if (rLen > 0.0001f)
            {
                rightX /= rLen;
                rightZ /= rLen;
            }
            else
            {
                rightX = 1f;
                rightZ = 0f;
            }

            float fLen = (float)Math.Sqrt(fwdX * fwdX + fwdZ * fwdZ);
            if (fLen > 0.0001f)
            {
                fwdX /= fLen;
                fwdZ /= fLen;
            }
            else
            {
                fwdX = 0f;
                fwdZ = 1f;
            }

            float safeHostR = Math.Max(0f, hostRadius);
            float safeInR = Math.Max(0f, incomingRadius);
            float safeGap = Math.Max(0f, minGapMeters);
            float safeBase = Math.Max(0f, baseStepOffset);

            float baseDist = Math.Max(safeBase, safeHostR + safeInR + safeGap);
            float ringStep = Math.Max(safeBase, safeInR * 2f + safeGap);

            bool hasFallback = false;
            float fallbackX = hostX + rightX * baseDist;
            float fallbackZ = hostZ + rightZ * baseDist;

            for (int ring = 0; ring <= 5; ring++)
            {
                float dist = baseDist + ring * ringStep;
                for (int d = 0; d < DirWeightsR.Length; d++)
                {
                    float dx = rightX * DirWeightsR[d] + fwdX * DirWeightsF[d];
                    float dz = rightZ * DirWeightsR[d] + fwdZ * DirWeightsF[d];
                    float cx = hostX + dx * dist;
                    float cz = hostZ + dz * dist;

                    if (!IsClearOfExistingShips(cx, cz, safeInR, existingShips, safeGap))
                    {
                        continue;
                    }

                    if (!hasFallback)
                    {
                        hasFallback = true;
                        fallbackX = cx;
                        fallbackZ = cz;
                    }

                    if (isWaterClear == null || isWaterClear(cx, cz, safeInR + 2f))
                    {
                        outX = cx;
                        outZ = cz;
                        return true;
                    }
                }
            }

            outX = fallbackX;
            outZ = fallbackZ;
            return hasFallback;
        }

        private static bool IsClearOfExistingShips(
            float cx,
            float cz,
            float incomingRadius,
            IList<ExistingShipFootprint> existingShips,
            float minGapMeters)
        {
            if (existingShips == null)
            {
                return true;
            }
            for (int i = 0; i < existingShips.Count; i++)
            {
                ExistingShipFootprint e = existingShips[i];
                float minDist = Math.Max(0f, e.Radius) + incomingRadius + minGapMeters;
                float dx = cx - e.PosX;
                float dz = cz - e.PosZ;
                if (dx * dx + dz * dz < minDist * minDist)
                {
                    return false;
                }
            }
            return true;
        }
    }
}
