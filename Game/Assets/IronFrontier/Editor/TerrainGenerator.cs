using UnityEngine;

namespace IronFrontier.Editor
{
    /// <summary>
    /// Deterministic procedural 256 x 256 m terrain generator for IF-003 EnvironmentTest.
    /// Produces identical heightmaps, splatmaps, and road route geometry for a given seed.
    /// 1 Unity unit = 1 metre.
    /// </summary>
    public static class TerrainGenerator
    {
        public const int DefaultSeed = 20260301;
        public const float TerrainSizeMeters = 256f;
        public const float TerrainVerticalRangeMeters = 40f;
        public const int HeightmapResolution = 257;
        public const int AlphamapResolution = 256;
        public const float BaseFlatHeightMeters = 2.0f;

        // Zone A: Flat training area
        public static readonly Vector2 FlatCenter = new Vector2(128f, 128f);
        public const float FlatRadiusMeters = 32f;

        // Zone B: Nominal 10°, 20°, 30° ramps (east side, climbing along +X)
        // Wide Z spacing keeps side embankments <= ~18° so diagonal ramp corners never form steep walls.
        public const float RampStartX = 176f;
        public const float Ramp10CenterZ = 166f;
        public const float Ramp10Run = 22f;
        public const float Ramp10HalfWidth = 5.5f;
        public const float Ramp20CenterZ = 128f;
        public const float Ramp20Run = 18f;
        public const float Ramp20HalfWidth = 5.5f;
        public const float Ramp30CenterZ = 88f;
        public const float Ramp30Run = 12f;
        public const float Ramp30HalfWidth = 5.5f;
        public const float RampPlateauLength = 10f;

        // Zone D: Uneven ground (south quadrant, between south road and flat pad)
        public const float UnevenMinX = 100f;
        public const float UnevenMaxX = 146f;
        public const float UnevenMinZ = 62f;
        public const float UnevenMaxZ = 90f;

        // Zone E: Connected ~458 m gravel road loop (also benchmark route)
        public const float RoadHalfWidthMeters = 3.5f;
        public const float RoadShoulderMeters = 22.0f;

        public static readonly Vector3[] BenchmarkRouteWaypoints =
        {
            new Vector3(128f, BaseFlatHeightMeters, 48f),
            new Vector3(168f, BaseFlatHeightMeters, 86f),
            new Vector3(168f, BaseFlatHeightMeters, 172f),
            new Vector3(144f, BaseFlatHeightMeters, 212f),
            new Vector3(98f, BaseFlatHeightMeters, 212f),
            new Vector3(56f, BaseFlatHeightMeters, 184f),
            new Vector3(52f, BaseFlatHeightMeters, 124f),
            new Vector3(74f, BaseFlatHeightMeters, 76f),
            new Vector3(128f, BaseFlatHeightMeters, 48f)
        };

        public static float[,] GenerateHeightsNormalized(int seed = DefaultSeed)
        {
            var heights = new float[HeightmapResolution, HeightmapResolution];
            float invRes = TerrainSizeMeters / (HeightmapResolution - 1);

            for (int iz = 0; iz < HeightmapResolution; iz++)
            {
                float z = iz * invRes;
                for (int ix = 0; ix < HeightmapResolution; ix++)
                {
                    float x = ix * invRes;
                    float y = SampleHeightMeters(x, z, seed);
                    heights[iz, ix] = Mathf.Clamp01(y / TerrainVerticalRangeMeters);
                }
            }

            return heights;
        }

        public static float[,,] GenerateAlphamaps(float[,] heightsNormalized)
        {
            var alphas = new float[AlphamapResolution, AlphamapResolution, 3];
            float invRes = TerrainSizeMeters / AlphamapResolution;

            for (int iz = 0; iz < AlphamapResolution; iz++)
            {
                float z = (iz + 0.5f) * invRes;
                for (int ix = 0; ix < AlphamapResolution; ix++)
                {
                    float x = (ix + 0.5f) * invRes;
                    float h = heightsNormalized[Mathf.Min(iz, HeightmapResolution - 1), Mathf.Min(ix, HeightmapResolution - 1)]
                              * TerrainVerticalRangeMeters;

                    float roadDist = DistanceToRoad(x, z);
                    float roadWeight = 1f - SmoothStep(RoadHalfWidthMeters - 0.8f, RoadHalfWidthMeters + 1.2f, roadDist);

                    // Compute approximate slope from neighbors for earth/rock blending on steep slopes.
                    int ixL = Mathf.Max(0, ix - 1);
                    int ixR = Mathf.Min(HeightmapResolution - 1, ix + 1);
                    int izD = Mathf.Max(0, iz - 1);
                    int izU = Mathf.Min(HeightmapResolution - 1, iz + 1);
                    float dhdx = (heightsNormalized[iz, ixR] - heightsNormalized[iz, ixL]) * TerrainVerticalRangeMeters * 0.5f;
                    float dhdz = (heightsNormalized[izU, ix] - heightsNormalized[izD, ix]) * TerrainVerticalRangeMeters * 0.5f;
                    float slopeDeg = Mathf.Atan(Mathf.Sqrt(dhdx * dhdx + dhdz * dhdz)) * Mathf.Rad2Deg;

                    float earthWeight = Mathf.Clamp01(SmoothStep(11f, 24f, slopeDeg));
                    // Subtle earth tint on uneven washboard and higher ridges.
                    if (x >= UnevenMinX && x <= UnevenMaxX && z >= UnevenMinZ && z <= UnevenMaxZ)
                    {
                        earthWeight = Mathf.Max(earthWeight, 0.45f);
                    }
                    else if (h > 14f)
                    {
                        earthWeight = Mathf.Max(earthWeight, SmoothStep(14f, 20f, h) * 0.65f);
                    }

                    // Layer 0: Grass, Layer 1: Earth, Layer 2: Gravel Road
                    float wRoad = roadWeight;
                    float wEarth = earthWeight * (1f - wRoad);
                    float wGrass = Mathf.Max(0f, 1f - wRoad - wEarth);

                    float total = wGrass + wEarth + wRoad;
                    if (total <= 0.0001f)
                    {
                        wGrass = 1f;
                        total = 1f;
                    }

                    alphas[iz, ix, 0] = wGrass / total;
                    alphas[iz, ix, 1] = wEarth / total;
                    alphas[iz, ix, 2] = wRoad / total;
                }
            }

            return alphas;
        }

        public static float SampleHeightMeters(float x, float z, int seed = DefaultSeed)
        {
            // Zone C: Smooth seeded hills & ridges (west / northwest, ~8-22 m).
            float y = SampleHillsHeight(x, z, seed);

            // Zone D: Uneven controlled washboard bumps (0.3-0.8 m amplitude).
            float unevenWeight = BoxMask(x, z, UnevenMinX, UnevenMaxX, UnevenMinZ, UnevenMaxZ, 5f);
            if (unevenWeight > 0.001f)
            {
                float wave = 0.55f * Mathf.Sin((x - UnevenMinX) * 0.42f) * Mathf.Cos((z - UnevenMinZ) * 0.36f)
                             + 0.18f * Mathf.Sin((x + z) * 0.58f);
                y = Mathf.Lerp(y, BaseFlatHeightMeters + wave, unevenWeight);
            }

            // Zone E: Road grading follows the natural rolling hill envelope with wide shoulders
            // so the route never carves deep canyons or near-vertical retaining walls.
            float roadDist = DistanceToRoad(x, z);
            if (roadDist < RoadHalfWidthMeters + RoadShoulderMeters)
            {
                float roadBlend = 1f - SmoothStep(RoadHalfWidthMeters, RoadHalfWidthMeters + RoadShoulderMeters, roadDist);
                float roadTargetY = SampleRoadTargetHeight(x, z, seed);
                y = Mathf.Lerp(y, roadTargetY, roadBlend);
            }

            // Zone B: Nominal 10°, 20°, 30° ramps (east side, clean linear slopes).
            // Combine embankment deltas by max rather than sequential lerp so adjacent skirts never form creases.
            float rampAdd = 0f;
            float rampMaskMax = 0f;
            EvaluateRamp(x, z, Ramp10CenterZ, Ramp10HalfWidth, Ramp10Run, 10f, ref rampAdd, ref rampMaskMax);
            EvaluateRamp(x, z, Ramp20CenterZ, Ramp20HalfWidth, Ramp20Run, 20f, ref rampAdd, ref rampMaskMax);
            EvaluateRamp(x, z, Ramp30CenterZ, Ramp30HalfWidth, Ramp30Run, 30f, ref rampAdd, ref rampMaskMax);
            if (rampMaskMax > 0f)
            {
                y = Mathf.Lerp(y, BaseFlatHeightMeters, rampMaskMax) + rampAdd;
            }

            // Zone A: Flat training area (radius 32 m at exact BaseFlatHeightMeters).
            float flatDist = Vector2.Distance(new Vector2(x, z), FlatCenter);
            if (flatDist < FlatRadiusMeters + 10f)
            {
                float flatWeight = 1f - SmoothStep(FlatRadiusMeters, FlatRadiusMeters + 10f, flatDist);
                y = Mathf.Lerp(y, BaseFlatHeightMeters, flatWeight);
            }

            // Structures apron (flat pad north of training area around x=[106,150], z=[162,190]),
            // feathered generously so it blends smoothly with the west hills.
            float structPadWeight = BoxMask(x, z, 106f, 150f, 162f, 190f, 18f);
            if (structPadWeight > 0.001f)
            {
                y = Mathf.Lerp(y, BaseFlatHeightMeters, structPadWeight);
            }

            return Mathf.Clamp(y, 0.25f, TerrainVerticalRangeMeters - 2f);
        }

        public static float SampleRoadTargetHeight(float x, float z, int seed = DefaultSeed)
        {
            // Road climbs gently over the natural hill flanks instead of slicing down to flat height.
            float natural = SampleHillsHeight(x, z, seed);
            float saddle = BaseFlatHeightMeters
                           + Gaussian2D(x, z, 48f, 182f, 54f, 54f) * 6.5f
                           + Gaussian2D(x, z, 48f, 124f, 44f, 46f) * 3.0f;
            return Mathf.Lerp(saddle, natural, 0.72f);
        }

        private static float SampleHillsHeight(float x, float z, int seed)
        {
            float hillMask = SmoothStep(118f, 68f, x) * SmoothStep(54f, 118f, z);
            if (hillMask <= 0.001f)
            {
                return BaseFlatHeightMeters;
            }

            float ridgeNw = Gaussian2D(x, z, 28f, 214f, 38f, 40f) * 14.5f;
            float ridgeW = Gaussian2D(x, z, 18f, 140f, 32f, 38f) * 10.0f;
            float ridgeN = Gaussian2D(x, z, 72f, 236f, 34f, 30f) * 7.5f;
            float ridgeIn = Gaussian2D(x, z, 82f, 148f, 24f, 26f) * 3.5f;
            float fbm = SeededFbm(x * 0.020f, z * 0.020f, seed) * 3.2f;
            return BaseFlatHeightMeters + hillMask * (ridgeNw + ridgeW + ridgeN + ridgeIn + fbm);
        }

        public static float DistanceToRoad(float x, float z)
        {
            Vector2 p = new Vector2(x, z);
            float best = float.MaxValue;
            for (int i = 0; i < BenchmarkRouteWaypoints.Length - 1; i++)
            {
                Vector2 a = new Vector2(BenchmarkRouteWaypoints[i].x, BenchmarkRouteWaypoints[i].z);
                Vector2 b = new Vector2(BenchmarkRouteWaypoints[i + 1].x, BenchmarkRouteWaypoints[i + 1].z);
                float d = DistancePointToSegment(p, a, b);
                if (d < best)
                {
                    best = d;
                }
            }

            return best;
        }

        public static float ComputeRouteLengthMeters()
        {
            float total = 0f;
            for (int i = 0; i < BenchmarkRouteWaypoints.Length - 1; i++)
            {
                total += Vector3.Distance(BenchmarkRouteWaypoints[i], BenchmarkRouteWaypoints[i + 1]);
            }

            return total;
        }

        private static void EvaluateRamp(
            float x,
            float z,
            float centerZ,
            float halfWidth,
            float runMeters,
            float nominalAngleDeg,
            ref float maxRampAdd,
            ref float maxMask)
        {
            float rampRise = Mathf.Tan(nominalAngleDeg * Mathf.Deg2Rad) * runMeters;
            float sideSkirt = Mathf.Max(12f, rampRise * 3.1f);
            float zDist = Mathf.Abs(z - centerZ);
            if (zDist > halfWidth + sideSkirt)
            {
                return;
            }

            float plateauStart = RampStartX + runMeters;
            float plateauEnd = plateauStart + RampPlateauLength;
            float descentEnd = plateauEnd + runMeters;
            if (x < RampStartX || x > descentEnd)
            {
                return;
            }

            float zT = 1f - Mathf.Clamp01((zDist - halfWidth) / sideSkirt);
            float zMask = LinearEased(zT, 0.22f);

            float addY;
            if (x <= plateauStart)
            {
                addY = rampRise * ((x - RampStartX) / runMeters);
            }
            else if (x <= plateauEnd)
            {
                addY = rampRise;
            }
            else
            {
                addY = rampRise * (1f - (x - plateauEnd) / runMeters);
            }

            float weightedAdd = addY * zMask;
            if (weightedAdd > maxRampAdd)
            {
                maxRampAdd = weightedAdd;
            }

            if (zMask > maxMask)
            {
                maxMask = zMask;
            }
        }

        private static float LinearEased(float t, float edge)
        {
            t = Mathf.Clamp01(t);
            if (t < edge)
            {
                float u = t / edge;
                return 0.5f * u * u * edge / (1f - edge);
            }

            if (t > 1f - edge)
            {
                float u = (1f - t) / edge;
                return 1f - 0.5f * u * u * edge / (1f - edge);
            }

            return (t - 0.5f * edge) / (1f - edge);
        }

        private static float DistancePointToSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float lenSq = ab.sqrMagnitude;
            if (lenSq <= 0.0001f)
            {
                return Vector2.Distance(p, a);
            }

            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / lenSq);
            return Vector2.Distance(p, a + ab * t);
        }

        private static float BoxMask(float x, float z, float minX, float maxX, float minZ, float maxZ, float feather)
        {
            float mx = SmoothStep(minX - feather, minX, x) * (1f - SmoothStep(maxX, maxX + feather, x));
            float mz = SmoothStep(minZ - feather, minZ, z) * (1f - SmoothStep(maxZ, maxZ + feather, z));
            return mx * mz;
        }

        private static float Gaussian2D(float x, float z, float cx, float cz, float sx, float sz)
        {
            float dx = (x - cx) / sx;
            float dz = (z - cz) / sz;
            return Mathf.Exp(-0.5f * (dx * dx + dz * dz));
        }

        private static float SmoothStep(float edge0, float edge1, float x)
        {
            if (Mathf.Approximately(edge0, edge1))
            {
                return x >= edge0 ? 1f : 0f;
            }

            float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        private static float SeededFbm(float x, float z, int seed)
        {
            float value = 0f;
            float amplitude = 0.65f;
            float freq = 1f;
            for (int o = 0; o < 2; o++)
            {
                value += ValueNoise2D(x * freq, z * freq, seed + o * 7919) * amplitude;
                freq *= 2.05f;
                amplitude *= 0.35f;
            }

            return value;
        }

        private static float ValueNoise2D(float x, float z, int seed)
        {
            int ix = Mathf.FloorToInt(x);
            int iz = Mathf.FloorToInt(z);
            float fx = x - ix;
            float fz = z - iz;
            fx = fx * fx * (3f - 2f * fx);
            fz = fz * fz * (3f - 2f * fz);

            float v00 = Hash2D(ix, iz, seed);
            float v10 = Hash2D(ix + 1, iz, seed);
            float v01 = Hash2D(ix, iz + 1, seed);
            float v11 = Hash2D(ix + 1, iz + 1, seed);

            float vx0 = Mathf.Lerp(v00, v10, fx);
            float vx1 = Mathf.Lerp(v01, v11, fx);
            return Mathf.Lerp(vx0, vx1, fz);
        }

        private static float Hash2D(int x, int z, int seed)
        {
            unchecked
            {
                uint h = (uint)seed;
                h = h * 374761393u + (uint)x * 668265263u + (uint)z * 2246822519u;
                h = (h ^ (h >> 13)) * 1274126177u;
                h = h ^ (h >> 16);
                return (h & 0x7FFFFFFFu) / (float)0x7FFFFFFFu;
            }
        }
    }
}
