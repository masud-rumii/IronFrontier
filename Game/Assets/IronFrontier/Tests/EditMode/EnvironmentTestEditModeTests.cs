using System.IO;
using IronFrontier.Editor;
using IronFrontier.Input;
using IronFrontier.Presentation;
using IronFrontier.UI;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace IronFrontier.Tests.EditMode
{
    public sealed class EnvironmentTestEditModeTests
    {
        [Test]
        public void TerrainData_HasApprovedDimensionsAndHeightmapResolution()
        {
            TerrainData td = AssetDatabase.LoadAssetAtPath<TerrainData>(EnvironmentTestSetup.TerrainDataPath);
            Assert.That(td, Is.Not.Null, $"Missing TerrainData at {EnvironmentTestSetup.TerrainDataPath}");
            Assert.That(td.size.x, Is.EqualTo(256f).Within(0.01f));
            Assert.That(td.size.z, Is.EqualTo(256f).Within(0.01f));
            Assert.That(td.size.y, Is.EqualTo(40f).Within(0.01f));
            Assert.That(td.heightmapResolution, Is.EqualTo(257));
            Assert.That(td.terrainLayers.Length, Is.EqualTo(3));
        }

        [Test]
        public void TerrainGenerator_IsDeterministicForFixedSeed()
        {
            float[,] a = TerrainGenerator.GenerateHeightsNormalized(TerrainGenerator.DefaultSeed);
            float[,] b = TerrainGenerator.GenerateHeightsNormalized(TerrainGenerator.DefaultSeed);

            Assert.That(a.GetLength(0), Is.EqualTo(b.GetLength(0)));
            Assert.That(a.GetLength(1), Is.EqualTo(b.GetLength(1)));

            for (int z = 0; z < a.GetLength(0); z += 4)
            {
                for (int x = 0; x < a.GetLength(1); x += 4)
                {
                    Assert.That(a[z, x], Is.EqualTo(b[z, x]).Within(0.000001f));
                }
            }
        }

        [Test]
        public void TerrainGenerator_FlatPadIsConsistentAtBaseHeight()
        {
            TerrainData td = AssetDatabase.LoadAssetAtPath<TerrainData>(EnvironmentTestSetup.TerrainDataPath);
            Assert.That(td, Is.Not.Null);

            Vector2 center = TerrainGenerator.FlatCenter;
            for (int dz = -24; dz <= 24; dz += 8)
            {
                for (int dx = -24; dx <= 24; dx += 8)
                {
                    if (dx * dx + dz * dz > 28f * 28f)
                    {
                        continue;
                    }

                    float h = td.GetInterpolatedHeight((center.x + dx) / 256f, (center.y + dz) / 256f);
                    Assert.That(h, Is.EqualTo(TerrainGenerator.BaseFlatHeightMeters).Within(0.05f),
                        $"Flat pad height mismatch at ({center.x + dx}, {center.y + dz})");
                }
            }
        }

        [Test]
        public void TerrainGenerator_SlopesMatchNominal10_20_30Degrees()
        {
            TerrainData td = AssetDatabase.LoadAssetAtPath<TerrainData>(EnvironmentTestSetup.TerrainDataPath);
            Assert.That(td, Is.Not.Null);

            AssertRampSlope(td, TerrainGenerator.Ramp10CenterZ, TerrainGenerator.Ramp10Run, 10f);
            AssertRampSlope(td, TerrainGenerator.Ramp20CenterZ, TerrainGenerator.Ramp20Run, 20f);
            AssertRampSlope(td, TerrainGenerator.Ramp30CenterZ, TerrainGenerator.Ramp30Run, 30f);
        }

        [Test]
        public void TerrainGenerator_HillsAndUnevenGroundMatchRanges()
        {
            TerrainData td = AssetDatabase.LoadAssetAtPath<TerrainData>(EnvironmentTestSetup.TerrainDataPath);
            Assert.That(td, Is.Not.Null);

            float maxHillHeight = 0f;
            for (int z = 112; z <= 236; z += 4)
            {
                for (int x = 16; x <= 96; x += 4)
                {
                    float h = td.GetInterpolatedHeight(x / 256f, z / 256f);
                    if (h > maxHillHeight) maxHillHeight = h;
                }
            }

            Assert.That(maxHillHeight, Is.InRange(8f, 26f), $"Expected seeded hills peak in 8-26m, got {maxHillHeight:F2}m");

            float minUneven = float.MaxValue;
            float maxUneven = float.MinValue;
            for (int z = 64; z <= 84; z += 2)
            {
                for (int x = 106; x <= 150; x += 2)
                {
                    float h = td.GetInterpolatedHeight(x / 256f, z / 256f);
                    if (h < minUneven) minUneven = h;
                    if (h > maxUneven) maxUneven = h;
                }
            }

            float halfSpan = (maxUneven - minUneven) * 0.5f;
            Assert.That(halfSpan, Is.InRange(0.28f, 0.90f),
                $"Expected uneven bump amplitude ~0.3-0.8m, got half-span {halfSpan:F2}m (min={minUneven:F2}, max={maxUneven:F2}).");
        }

        [Test]
        public void TerrainGenerator_RoadLoopMatchesBenchmarkLength()
        {
            float len = TerrainGenerator.ComputeRouteLengthMeters();
            Assert.That(len, Is.InRange(450f, 500f), $"Expected benchmark route ~450-500m, got {len:F1}m.");
        }

        [Test]
        public void BuildSettings_HasBootstrapFoundationAndEnvironmentInOrder()
        {
            EditorBuildSettingsScene[] scenes = EditorBuildSettings.scenes;
            Assert.That(scenes.Length, Is.GreaterThanOrEqualTo(3));
            Assert.That(scenes[0].path, Is.EqualTo(EnvironmentTestSetup.BootstrapScenePath));
            Assert.That(scenes[0].enabled, Is.True);
            Assert.That(scenes[1].path, Is.EqualTo(EnvironmentTestSetup.FoundationTestScenePath));
            Assert.That(scenes[1].enabled, Is.True);
            Assert.That(scenes[2].path, Is.EqualTo(EnvironmentTestSetup.EnvironmentTestScenePath));
            Assert.That(scenes[2].enabled, Is.True);

            string projectRoot = Path.GetDirectoryName(Application.dataPath) ?? ".";
            string fullPath = Path.Combine(
                projectRoot,
                EnvironmentTestSetup.EnvironmentTestScenePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.That(File.Exists(fullPath), Is.True);
        }

        [Test]
        public void EnvironmentTestScene_HasValidWiringTerrainCollidersAndNoMissingOrErrorMaterials()
        {
            Scene previous = SceneManager.GetActiveScene();
            Scene opened = EditorSceneManager.OpenScene(
                EnvironmentTestSetup.EnvironmentTestScenePath,
                OpenSceneMode.Additive);
            try
            {
                Assert.That(opened.IsValid(), Is.True);
                Assert.That(CountComponents<Camera>(opened), Is.EqualTo(1));
                Assert.That(CountComponents<AudioListener>(opened), Is.EqualTo(1));
                Assert.That(CountComponents<ThirdPersonOrbitCamera>(opened), Is.EqualTo(1));
                Assert.That(CountComponents<PlayerInputReader>(opened), Is.EqualTo(1));
                Assert.That(CountComponents<TerrainPlaceholderTarget>(opened), Is.EqualTo(1));
                Assert.That(CountComponents<EnvironmentBenchmarkRunner>(opened), Is.EqualTo(1));
                Assert.That(CountComponents<MinimalStatusHud>(opened), Is.EqualTo(1));

                Terrain terrain = FindComponent<Terrain>(opened);
                TerrainCollider terrainCollider = FindComponent<TerrainCollider>(opened);
                Assert.That(terrain, Is.Not.Null);
                Assert.That(terrainCollider, Is.Not.Null);
                Assert.That(terrain.terrainData, Is.Not.Null);
                Assert.That(terrainCollider.terrainData, Is.EqualTo(terrain.terrainData));
                Assert.That(terrain.gameObject.layer, Is.EqualTo(EnvironmentTestSetup.TerrainLayerIndex));
                Assert.That(terrain.materialTemplate, Is.Not.Null);
                Assert.That(terrain.materialTemplate.shader.name, Is.EqualTo("Universal Render Pipeline/Terrain/Lit"));

                ThirdPersonOrbitCamera orbit = FindComponent<ThirdPersonOrbitCamera>(opened);
                Assert.That(orbit.EnableCollisionAvoidance, Is.True);

                MinimalStatusHud hud = FindComponent<MinimalStatusHud>(opened);
                Assert.That(hud.ShowDiagnostics, Is.True);
                Assert.That(hud.VersionLabel, Is.EqualTo("IronFrontier v0.03"));
                Assert.That(hud.SceneLabel, Is.EqualTo("Environment Test"));

                GameObject structures = FindRoot(opened, "EnvironmentStructures");
                GameObject boundaries = FindRoot(opened, "PerimeterBoundaries");
                Assert.That(structures, Is.Not.Null);
                Assert.That(boundaries, Is.Not.Null);
                Assert.That(structures.GetComponentsInChildren<Collider>(true).Length, Is.GreaterThanOrEqualTo(8));
                Assert.That(boundaries.GetComponentsInChildren<Collider>(true).Length, Is.GreaterThanOrEqualTo(4));

                // Verify zero missing scripts and zero null/pink materials across all scene objects.
                foreach (GameObject root in opened.GetRootGameObjects())
                {
                    foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                    {
                        Assert.That(GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject), Is.EqualTo(0),
                            $"Missing script on {t.name}");
                    }

                    foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
                    {
                        Assert.That(r.sharedMaterial, Is.Not.Null, $"Null material on {r.name}");
                        Assert.That(r.sharedMaterial.shader, Is.Not.Null, $"Null shader on {r.name}");
                        Assert.That(r.sharedMaterial.shader.name, Is.Not.EqualTo("Hidden/InternalErrorShader"),
                            $"Pink error shader on {r.name}");
                    }
                }
            }
            finally
            {
                if (opened.IsValid() && opened != previous)
                {
                    EditorSceneManager.CloseScene(opened, true);
                }
            }
        }

        [Test]
        public void TerrainGenerator_TransitionGradients_HaveNoWallsOrTrenches()
        {
            TerrainData td = AssetDatabase.LoadAssetAtPath<TerrainData>(EnvironmentTestSetup.TerrainDataPath);
            Assert.That(td, Is.Not.Null);

            int res = td.heightmapResolution;
            float[,] heights = td.GetHeights(0, 0, res, res);
            float scaleY = td.size.y;
            float cellMeters = td.size.x / (res - 1);

            float maxSlopeDeg = 0f;
            int maxX = 0;
            int maxZ = 0;
            int over35 = 0;
            int over40 = 0;

            for (int z = 0; z < res - 1; z++)
            {
                for (int x = 0; x < res - 1; x++)
                {
                    float dx = (heights[z, x + 1] - heights[z, x]) * scaleY / cellMeters;
                    float dz = (heights[z + 1, x] - heights[z, x]) * scaleY / cellMeters;
                    float slopeDeg = Mathf.Atan(Mathf.Sqrt(dx * dx + dz * dz)) * Mathf.Rad2Deg;
                    if (slopeDeg > maxSlopeDeg)
                    {
                        maxSlopeDeg = slopeDeg;
                        maxX = x;
                        maxZ = z;
                    }

                    if (slopeDeg > 35f) over35++;
                    if (slopeDeg > 40f) over40++;
                }
            }

            Assert.That(over40, Is.EqualTo(0),
                $"Terrain contains {over40} wall-like cells >40° (steepest {maxSlopeDeg:F2}° at ({maxX}, {maxZ})).");
            Assert.That(over35, Is.EqualTo(0),
                $"Terrain contains {over35} cells >35° (steepest {maxSlopeDeg:F2}° at ({maxX}, {maxZ})).");
            Assert.That(maxSlopeDeg, Is.LessThanOrEqualTo(35f),
                $"Terrain max slope {maxSlopeDeg:F2}° at ({maxX}, {maxZ}) exceeds 35° limit.");
        }

        [Test]
        public void TerrainGenerator_RoadToTerrainBlending_IsSmooth()
        {
            TerrainData td = AssetDatabase.LoadAssetAtPath<TerrainData>(EnvironmentTestSetup.TerrainDataPath);
            Assert.That(td, Is.Not.Null);

            Vector3[] wp = TerrainGenerator.BenchmarkRouteWaypoints;
            float maxAlongDeg = 0f;
            float maxCrossDeg = 0f;
            string worstCrossInfo = "";

            for (int i = 0; i < wp.Length - 1; i++)
            {
                Vector2 a = new Vector2(wp[i].x, wp[i].z);
                Vector2 b = new Vector2(wp[i + 1].x, wp[i + 1].z);
                float segLen = Vector2.Distance(a, b);
                int steps = Mathf.Max(1, Mathf.FloorToInt(segLen));
                Vector2 dir = (b - a) / segLen;
                Vector2 perp = new Vector2(-dir.y, dir.x);

                for (int k = 0; k < steps; k++)
                {
                    Vector2 p0 = Vector2.Lerp(a, b, k / (float)steps);
                    Vector2 p1 = Vector2.Lerp(a, b, (k + 1) / (float)steps);
                    float h0 = td.GetInterpolatedHeight(p0.x / 256f, p0.y / 256f);
                    float h1 = td.GetInterpolatedHeight(p1.x / 256f, p1.y / 256f);
                    float alongDeg = Mathf.Atan2(Mathf.Abs(h1 - h0), Vector2.Distance(p0, p1)) * Mathf.Rad2Deg;
                    if (alongDeg > maxAlongDeg) maxAlongDeg = alongDeg;

                    for (int offset = -8; offset < 8; offset++)
                    {
                        Vector2 c0 = p0 + perp * offset;
                        Vector2 c1 = p0 + perp * (offset + 1);
                        float ch0 = td.GetInterpolatedHeight(Mathf.Clamp01(c0.x / 256f), Mathf.Clamp01(c0.y / 256f));
                        float ch1 = td.GetInterpolatedHeight(Mathf.Clamp01(c1.x / 256f), Mathf.Clamp01(c1.y / 256f));
                        float crossDeg = Mathf.Atan(Mathf.Abs(ch1 - ch0)) * Mathf.Rad2Deg;
                        if (crossDeg > maxCrossDeg)
                        {
                            maxCrossDeg = crossDeg;
                            worstCrossInfo = $"seg={i} pos=({c0.x:F1},{c0.y:F1})";
                        }
                    }
                }
            }

            Assert.That(maxAlongDeg, Is.LessThanOrEqualTo(18f),
                $"Road along-track slope {maxAlongDeg:F2}° exceeds 18° smoothness threshold.");
            Assert.That(maxCrossDeg, Is.LessThanOrEqualTo(28f),
                $"Road cross-shoulder slope {maxCrossDeg:F2}° ({worstCrossInfo}) exceeds 28° trench-free threshold.");
        }

        [Test]
        public void EnvironmentTestScene_AllStructuresPostsAndMarkers_AreGroundedWithoutFloating()
        {
            Scene previous = SceneManager.GetActiveScene();
            Scene opened = EditorSceneManager.OpenScene(
                EnvironmentTestSetup.EnvironmentTestScenePath,
                OpenSceneMode.Additive);
            try
            {
                Terrain terrain = FindComponent<Terrain>(opened);
                Assert.That(terrain, Is.Not.Null);
                TerrainData td = terrain.terrainData;
                Vector3 tPos = terrain.transform.position;

                string[] rootNames = { "EnvironmentStructures", "PerimeterBoundaries", "FlatPadMarkers" };
                int checkedCount = 0;

                foreach (string rootName in rootNames)
                {
                    GameObject root = FindRoot(opened, rootName);
                    Assert.That(root, Is.Not.Null, $"Missing root '{rootName}'.");

                    foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
                    {
                        // Skip overhead horizontal deck which rests on top of pillars.
                        if (r.name == "ArchDeck")
                        {
                            continue;
                        }

                        Bounds b = r.bounds;
                        float minTerrainY = float.MaxValue;
                        float[] xs = { b.min.x, b.max.x };
                        float[] zs = { b.min.z, b.max.z };
                        foreach (float x in xs)
                        {
                            foreach (float z in zs)
                            {
                                float nx = Mathf.Clamp01((x - tPos.x) / td.size.x);
                                float nz = Mathf.Clamp01((z - tPos.z) / td.size.z);
                                float hy = td.GetInterpolatedHeight(nx, nz) + tPos.y;
                                if (hy < minTerrainY) minTerrainY = hy;
                            }
                        }

                        Assert.That(b.min.y, Is.LessThanOrEqualTo(minTerrainY + 0.05f),
                            $"Object '{r.name}' floats above terrain (bottom={b.min.y:F3}m, minCornerTerrain={minTerrainY:F3}m).");
                        checkedCount++;
                    }
                }

                Assert.That(checkedCount, Is.GreaterThanOrEqualTo(35),
                    $"Expected >=35 grounded props/posts/markers checked, got {checkedCount}.");

                ThirdPersonOrbitCamera orbit = FindComponent<ThirdPersonOrbitCamera>(opened);
                Assert.That(orbit.TerrainForClearance, Is.EqualTo(terrain), "Orbit camera must reference scene Terrain for clearance.");
                Assert.That(orbit.ClampToArenaBounds, Is.True, "Orbit camera must clamp to arena bounds in EnvironmentTest.");

                TerrainPlaceholderTarget mover = FindComponent<TerrainPlaceholderTarget>(opened);
                Assert.That(mover.MaxTraversableSlopeDegrees, Is.InRange(32f, 40f));
                Assert.That(mover.MaxVisualTiltDegrees, Is.GreaterThanOrEqualTo(32f));
            }
            finally
            {
                if (opened.IsValid() && opened != previous)
                {
                    EditorSceneManager.CloseScene(opened, true);
                }
            }
        }

        private static void AssertRampSlope(TerrainData td, float centerZ, float run, float expectedDeg)
        {
            float xA = TerrainGenerator.RampStartX + run * 0.25f;
            float xB = TerrainGenerator.RampStartX + run * 0.75f;
            float yA = td.GetInterpolatedHeight(xA / 256f, centerZ / 256f);
            float yB = td.GetInterpolatedHeight(xB / 256f, centerZ / 256f);
            float actualDeg = Mathf.Atan2(yB - yA, xB - xA) * Mathf.Rad2Deg;
            Assert.That(actualDeg, Is.EqualTo(expectedDeg).Within(1.5f),
                $"Ramp at z={centerZ} expected ~{expectedDeg}°, got {actualDeg:F2}°.");
        }

        private static GameObject FindRoot(Scene scene, string name)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (root.name == name) return root;
            }
            return null;
        }

        private static T FindComponent<T>(Scene scene) where T : Component
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                T found = root.GetComponentInChildren<T>(true);
                if (found != null) return found;
            }
            return null;
        }

        private static int CountComponents<T>(Scene scene) where T : Component
        {
            int count = 0;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                count += root.GetComponentsInChildren<T>(true).Length;
            }
            return count;
        }
    }
}
