using System;
using System.IO;
using System.Linq;
using IronFrontier.Core;
using IronFrontier.Input;
using IronFrontier.Presentation;
using IronFrontier.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace IronFrontier.Editor
{
    /// <summary>
    /// Idempotent, non-destructive setup utility for IF-003 EnvironmentTest.
    /// Generates deterministic 256 x 256 m terrain, procedural 256x256 textures, URP materials,
    /// collision layers, primitive structures, boundaries, lighting, benchmark runner, and HUD.
    /// Preserves Bootstrap.unity (index 0) and FoundationTest.unity (index 1).
    /// </summary>
    public static class EnvironmentTestSetup
    {
        public const string BootstrapScenePath = "Assets/IronFrontier/Scenes/Bootstrap.unity";
        public const string FoundationTestScenePath = "Assets/IronFrontier/Scenes/FoundationTest.unity";
        public const string EnvironmentTestScenePath = "Assets/IronFrontier/Scenes/EnvironmentTest.unity";
        public const string InputActionsAssetPath = "Assets/IronFrontier/Settings/IronFrontierInput.inputactions";

        public const string EnvSettingsFolder = "Assets/IronFrontier/Settings/Environment";
        public const string EnvTexturesFolder = "Assets/IronFrontier/Settings/EnvironmentTextures";
        public const string EnvMaterialsFolder = "Assets/IronFrontier/Settings/EnvironmentMaterials";
        public const string TerrainDataPath = EnvSettingsFolder + "/TestTerrainData.asset";

        public const string TerrainLayerName = "Terrain";
        public const string EnvironmentLayerName = "Environment";
        public const string PlayerPlaceholderLayerName = "PlayerPlaceholder";
        public const int TerrainLayerIndex = 8;
        public const int EnvironmentLayerIndex = 9;
        public const int PlayerPlaceholderLayerIndex = 10;

        private const string GrassTexPath = EnvTexturesFolder + "/ProceduralGrass.png";
        private const string EarthTexPath = EnvTexturesFolder + "/ProceduralEarth.png";
        private const string GravelTexPath = EnvTexturesFolder + "/ProceduralGravelRoad.png";
        private const string ConcreteTexPath = EnvTexturesFolder + "/ProceduralConcrete.png";
        private const string MetalTexPath = EnvTexturesFolder + "/ProceduralMetal.png";
        private const string WoodTexPath = EnvTexturesFolder + "/ProceduralWood.png";

        private const string GrassLayerPath = EnvSettingsFolder + "/GrassLayer.terrainlayer";
        private const string EarthLayerPath = EnvSettingsFolder + "/EarthLayer.terrainlayer";
        private const string GravelLayerPath = EnvSettingsFolder + "/GravelRoadLayer.terrainlayer";

        private const string TerrainMatPath = EnvMaterialsFolder + "/EnvTerrain.mat";
        private const string ConcreteMatPath = EnvMaterialsFolder + "/EnvConcrete.mat";
        private const string MetalMatPath = EnvMaterialsFolder + "/EnvMetal.mat";
        private const string WoodMatPath = EnvMaterialsFolder + "/EnvWood.mat";
        private const string BoundaryMatPath = EnvMaterialsFolder + "/EnvBoundary.mat";
        private const string SkyboxMatPath = EnvMaterialsFolder + "/EnvSkybox.mat";

        private const string PlaceholderHullMatPath = "Assets/IronFrontier/Settings/PlaceholderMaterials/PlaceholderHull.mat";
        private const string PlaceholderTrackMatPath = "Assets/IronFrontier/Settings/PlaceholderMaterials/PlaceholderTrack.mat";

        [MenuItem("IronFrontier/Environment/Configure Environment Test (IF-003)")]
        public static void ConfigureAndVerify()
        {
            // Keep IF-001 and IF-002 foundations valid first.
            FoundationSetup.ConfigureAndVerify();
            EnsureFolder(EnvSettingsFolder);
            EnsureFolder(EnvTexturesFolder);
            EnsureFolder(EnvMaterialsFolder);

            bool layersChanged = EnsureProjectLayers();
            EnsureUrpShadowDistance();

            Texture2D grassTex = EnsureProceduralTexture(GrassTexPath, new Color(0.28f, 0.34f, 0.22f), new Color(0.22f, 0.27f, 0.17f), 101, pattern: 0);
            Texture2D earthTex = EnsureProceduralTexture(EarthTexPath, new Color(0.36f, 0.29f, 0.22f), new Color(0.27f, 0.21f, 0.16f), 202, pattern: 0);
            Texture2D gravelTex = EnsureProceduralTexture(GravelTexPath, new Color(0.45f, 0.43f, 0.39f), new Color(0.31f, 0.30f, 0.27f), 303, pattern: 1);
            Texture2D concreteTex = EnsureProceduralTexture(ConcreteTexPath, new Color(0.50f, 0.51f, 0.50f), new Color(0.40f, 0.41f, 0.40f), 404, pattern: 2);
            Texture2D metalTex = EnsureProceduralTexture(MetalTexPath, new Color(0.28f, 0.30f, 0.32f), new Color(0.20f, 0.22f, 0.24f), 505, pattern: 3);
            Texture2D woodTex = EnsureProceduralTexture(WoodTexPath, new Color(0.42f, 0.31f, 0.20f), new Color(0.30f, 0.22f, 0.14f), 606, pattern: 3);

            TerrainLayer grassLayer = EnsureTerrainLayer(GrassLayerPath, grassTex, new Vector2(12f, 12f));
            TerrainLayer earthLayer = EnsureTerrainLayer(EarthLayerPath, earthTex, new Vector2(10f, 10f));
            TerrainLayer gravelLayer = EnsureTerrainLayer(GravelLayerPath, gravelTex, new Vector2(6f, 6f));

            TerrainData terrainData = EnsureTerrainData(new[] { grassLayer, earthLayer, gravelLayer });

            Material terrainMat = EnsureTerrainMaterial(TerrainMatPath);
            Material concreteMat = EnsureLitMaterial(ConcreteMatPath, concreteTex, Color.white, 0.18f, 0.0f);
            Material metalMat = EnsureLitMaterial(MetalMatPath, metalTex, Color.white, 0.45f, 0.7f);
            Material woodMat = EnsureLitMaterial(WoodMatPath, woodTex, Color.white, 0.22f, 0.0f);
            Material boundaryMat = EnsureLitMaterial(BoundaryMatPath, concreteTex, new Color(0.85f, 0.75f, 0.55f), 0.15f, 0.0f);
            Material skyboxMat = EnsureSkyboxMaterial(SkyboxMatPath);

            EnsureBootstrapTargetsEnvironmentTest();

            InputActionAsset inputAsset = AssetDatabase.LoadAssetAtPath<InputActionAsset>(InputActionsAssetPath);
            if (inputAsset == null)
            {
                throw new FileNotFoundException($"Missing InputActionAsset at {InputActionsAssetPath}.");
            }

            Material hullMat = AssetDatabase.LoadAssetAtPath<Material>(PlaceholderHullMatPath);
            Material trackMat = AssetDatabase.LoadAssetAtPath<Material>(PlaceholderTrackMatPath);
            if (hullMat == null || trackMat == null)
            {
                FoundationTestSetup.ConfigureAndVerify();
                hullMat = AssetDatabase.LoadAssetAtPath<Material>(PlaceholderHullMatPath);
                trackMat = AssetDatabase.LoadAssetAtPath<Material>(PlaceholderTrackMatPath);
            }

            EnsureEnvironmentTestScene(
                terrainData,
                terrainMat,
                concreteMat,
                metalMat,
                woodMat,
                boundaryMat,
                skyboxMat,
                hullMat,
                trackMat,
                inputAsset);

            EnsureBuildSettings();

            if (layersChanged)
            {
                AssetDatabase.SaveAssets();
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Debug.Log("[IronFrontier.Editor] IF-003 EnvironmentTest configuration and verification completed.");
        }

        private static bool EnsureProjectLayers()
        {
            UnityEngine.Object tagManagerAsset = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset").FirstOrDefault();
            if (tagManagerAsset == null)
            {
                throw new InvalidOperationException("Unable to load ProjectSettings/TagManager.asset.");
            }

            var serialized = new SerializedObject(tagManagerAsset);
            SerializedProperty layersProp = serialized.FindProperty("layers");
            bool changed = false;

            changed |= EnsureLayerSlot(layersProp, TerrainLayerIndex, TerrainLayerName);
            changed |= EnsureLayerSlot(layersProp, EnvironmentLayerIndex, EnvironmentLayerName);
            changed |= EnsureLayerSlot(layersProp, PlayerPlaceholderLayerIndex, PlayerPlaceholderLayerName);

            if (changed)
            {
                serialized.ApplyModifiedPropertiesWithoutUndo();
                Debug.Log("[IronFrontier.Editor] Registered Terrain, Environment, and PlayerPlaceholder layers.");
            }

            return changed;
        }

        private static bool EnsureLayerSlot(SerializedProperty layersProp, int index, string layerName)
        {
            SerializedProperty slot = layersProp.GetArrayElementAtIndex(index);
            if (slot.stringValue == layerName)
            {
                return false;
            }

            if (!string.IsNullOrEmpty(slot.stringValue))
            {
                throw new InvalidOperationException(
                    $"Layer slot {index} is already occupied by '{slot.stringValue}' (expected '{layerName}').");
            }

            slot.stringValue = layerName;
            return true;
        }

        private static void EnsureUrpShadowDistance()
        {
            RenderPipelineAsset pipeline = GraphicsSettings.currentRenderPipeline;
            if (pipeline is UniversalRenderPipelineAsset urpAsset && urpAsset.shadowDistance < 80f)
            {
                var so = new SerializedObject(urpAsset);
                SerializedProperty prop = so.FindProperty("m_ShadowDistance");
                if (prop != null)
                {
                    prop.floatValue = 100f;
                    so.ApplyModifiedPropertiesWithoutUndo();
                    EditorUtility.SetDirty(urpAsset);
                    Debug.Log("[IronFrontier.Editor] Updated PC_RPAsset shadow distance from <80m to 100m.");
                }
            }
        }

        private static void EnsureBootstrapTargetsEnvironmentTest()
        {
            Scene bootstrapScene = EditorSceneManager.OpenScene(BootstrapScenePath, OpenSceneMode.Single);
            IronFrontierBootstrap bootstrap = FindComponentInScene<IronFrontierBootstrap>(bootstrapScene);
            if (bootstrap == null)
            {
                throw new InvalidOperationException($"Bootstrap.unity is missing {nameof(IronFrontierBootstrap)}.");
            }

            BootstrapSceneTransition transition = bootstrap.GetComponent<BootstrapSceneTransition>();
            bool changed = false;
            if (transition == null)
            {
                transition = bootstrap.gameObject.AddComponent<BootstrapSceneTransition>();
                changed = true;
            }

            if (!string.Equals(transition.TargetSceneName, "EnvironmentTest", StringComparison.Ordinal) ||
                !transition.LoadOnlyOutsideEditor)
            {
                transition.SetTargetScene("EnvironmentTest", onlyOutsideEditor: true);
                EditorUtility.SetDirty(transition);
                changed = true;
            }

            if (changed)
            {
                EditorSceneManager.SaveScene(bootstrapScene, BootstrapScenePath);
                Debug.Log("[IronFrontier.Editor] Configured BootstrapSceneTransition target -> EnvironmentTest.");
            }
            else
            {
                Debug.Log("[IronFrontier.Editor] BootstrapSceneTransition already targets EnvironmentTest (no changes).");
            }
        }

        private static void EnsureEnvironmentTestScene(
            TerrainData terrainData,
            Material terrainMat,
            Material concreteMat,
            Material metalMat,
            Material woodMat,
            Material boundaryMat,
            Material skyboxMat,
            Material hullMat,
            Material trackMat,
            InputActionAsset inputAsset)
        {
            bool sceneExists = File.Exists(ToFullPath(EnvironmentTestScenePath));
            Scene scene = sceneExists
                ? EditorSceneManager.OpenScene(EnvironmentTestScenePath, OpenSceneMode.Single)
                : EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            bool dirty = !sceneExists;

            // Lighting & atmosphere
            if (FindDirectionalLight(scene) == null)
            {
                var lightGo = new GameObject("Directional Light");
                lightGo.transform.rotation = Quaternion.Euler(42f, -35f, 0f);
                Light light = lightGo.AddComponent<Light>();
                light.type = LightType.Directional;
                light.color = new Color(1.0f, 0.96f, 0.89f);
                light.intensity = 1.2f;
                light.shadows = LightShadows.Soft;
                light.shadowStrength = 0.8f;
                dirty = true;
            }

            if (RenderSettings.skybox != skyboxMat)
            {
                RenderSettings.skybox = skyboxMat;
                RenderSettings.ambientMode = AmbientMode.Trilight;
                RenderSettings.ambientSkyColor = new Color(0.55f, 0.62f, 0.72f);
                RenderSettings.ambientEquatorColor = new Color(0.42f, 0.44f, 0.40f);
                RenderSettings.ambientGroundColor = new Color(0.24f, 0.22f, 0.19f);
                RenderSettings.fog = true;
                RenderSettings.fogMode = FogMode.Linear;
                RenderSettings.fogColor = new Color(0.68f, 0.73f, 0.78f);
                RenderSettings.fogStartDistance = 120f;
                RenderSettings.fogEndDistance = 340f;
                dirty = true;
            }

            // Terrain
            GameObject terrainGo = FindRootByName(scene, "TestTerrain");
            Terrain terrain;
            if (terrainGo == null)
            {
                terrainGo = Terrain.CreateTerrainGameObject(terrainData);
                terrainGo.name = "TestTerrain";
                terrainGo.layer = TerrainLayerIndex;
                terrainGo.transform.position = Vector3.zero;
                terrain = terrainGo.GetComponent<Terrain>();
                terrain.materialTemplate = terrainMat;
                terrain.heightmapPixelError = 5f;
                terrain.drawInstanced = false;
                dirty = true;
            }
            else
            {
                terrain = terrainGo.GetComponent<Terrain>();
                if (terrain.terrainData != terrainData)
                {
                    terrain.terrainData = terrainData;
                    EditorUtility.SetDirty(terrain);
                    dirty = true;
                }

                TerrainCollider terrainCollider = terrainGo.GetComponent<TerrainCollider>();
                if (terrainCollider != null && terrainCollider.terrainData != terrainData)
                {
                    terrainCollider.terrainData = terrainData;
                    EditorUtility.SetDirty(terrainCollider);
                    dirty = true;
                }
            }

            // Primitive structures (Zone F)
            GameObject structuresRoot = FindRootByName(scene, "EnvironmentStructures");
            if (structuresRoot == null)
            {
                BuildStructures(concreteMat, metalMat, woodMat);
                dirty = true;
            }
            else
            {
                dirty |= ReconcileArchHeight(structuresRoot.transform);
            }

            // Perimeter boundaries & flat-pad reference markers (Zones A & G)
            GameObject boundariesRoot = FindRootByName(scene, "PerimeterBoundaries");
            if (boundariesRoot == null)
            {
                BuildBoundaries(boundaryMat);
                dirty = true;
            }
            else
            {
                dirty |= ReconcileBoundaryPostHeights(boundariesRoot.transform);
            }

            if (FindRootByName(scene, "FlatPadMarkers") == null)
            {
                BuildFlatPadMarkers(boundaryMat);
                dirty = true;
            }

            // Input Reader
            PlayerInputReader inputReader = FindComponentInScene<PlayerInputReader>(scene);
            if (inputReader == null)
            {
                var inputGo = new GameObject("InputController");
                inputReader = inputGo.AddComponent<PlayerInputReader>();
                inputReader.ConfigureAsset(inputAsset);
                EditorUtility.SetDirty(inputReader);
                dirty = true;
            }

            // TerrainPlaceholderTarget (Zone A spawn at flat center)
            GameObject tankRoot = FindRootByName(scene, "PlaceholderTankRoot");
            Transform cameraTarget;
            TerrainPlaceholderTarget targetMover;
            int groundMask = (1 << TerrainLayerIndex) | (1 << EnvironmentLayerIndex);
            int obstacleMask = (1 << TerrainLayerIndex) | (1 << EnvironmentLayerIndex);

            if (tankRoot == null)
            {
                tankRoot = new GameObject("PlaceholderTankRoot");
                tankRoot.transform.position = new Vector3(
                    TerrainGenerator.FlatCenter.x,
                    TerrainGenerator.BaseFlatHeightMeters,
                    TerrainGenerator.FlatCenter.y);

                var visualModel = new GameObject("VisualModel");
                visualModel.transform.SetParent(tankRoot.transform, false);

                CreatePrimitivePart("Hull", PrimitiveType.Cube, visualModel.transform,
                    new Vector3(0f, 0.75f, 0f), Vector3.zero, new Vector3(2.4f, 0.9f, 4.8f), hullMat, withCollider: false);
                CreatePrimitivePart("Turret", PrimitiveType.Cube, visualModel.transform,
                    new Vector3(0f, 1.45f, -0.2f), Vector3.zero, new Vector3(1.7f, 0.65f, 2.0f), hullMat, withCollider: false);
                CreatePrimitivePart("Barrel", PrimitiveType.Cylinder, visualModel.transform,
                    new Vector3(0f, 1.45f, 1.9f), new Vector3(90f, 0f, 0f), new Vector3(0.22f, 1.6f, 0.22f), trackMat, withCollider: false);
                CreatePrimitivePart("LeftTrack", PrimitiveType.Cube, visualModel.transform,
                    new Vector3(-1.45f, 0.45f, 0f), Vector3.zero, new Vector3(0.55f, 0.9f, 5.1f), trackMat, withCollider: false);
                CreatePrimitivePart("RightTrack", PrimitiveType.Cube, visualModel.transform,
                    new Vector3(1.45f, 0.45f, 0f), Vector3.zero, new Vector3(0.55f, 0.9f, 5.1f), trackMat, withCollider: false);

                var cameraTargetGo = new GameObject("CameraTarget");
                cameraTargetGo.transform.SetParent(tankRoot.transform, false);
                cameraTargetGo.transform.localPosition = new Vector3(0f, 1.4f, 0f);
                cameraTarget = cameraTargetGo.transform;

                SetLayerRecursive(tankRoot, PlayerPlaceholderLayerIndex);

                targetMover = tankRoot.AddComponent<TerrainPlaceholderTarget>();
                targetMover.Configure(
                    inputReader,
                    visualModel.transform,
                    groundMask,
                    obstacleMask,
                    Vector2.zero,
                    new Vector2(TerrainGenerator.TerrainSizeMeters, TerrainGenerator.TerrainSizeMeters),
                    margin: 4f,
                    speed: 8f);
                targetMover.ConfigureTraversability(
                    maxSlopeDegrees: 36f,
                    maxTiltDegrees: 34f,
                    smoothTime: 0.03f,
                    halfWidth: 1.55f,
                    halfLength: 2.25f);
                dirty = true;
            }
            else
            {
                targetMover = tankRoot.GetComponent<TerrainPlaceholderTarget>();
                cameraTarget = tankRoot.transform.Find("CameraTarget");
                dirty |= ReconcileTargetSettings(targetMover, obstacleMask);
            }

            // Main Camera + ThirdPersonOrbitCamera with collision avoidance & terrain clearance ENABLED
            Camera mainCamera = FindComponentInScene<Camera>(scene);
            ThirdPersonOrbitCamera orbitCamera;
            if (mainCamera == null)
            {
                var cameraGo = new GameObject("Main Camera") { tag = "MainCamera" };
                mainCamera = cameraGo.AddComponent<Camera>();
                mainCamera.clearFlags = CameraClearFlags.Skybox;
                mainCamera.fieldOfView = 60f;
                mainCamera.farClipPlane = 500f;
                cameraGo.AddComponent<AudioListener>();
                cameraGo.AddComponent<UniversalAdditionalCameraData>();

                orbitCamera = cameraGo.AddComponent<ThirdPersonOrbitCamera>();
                orbitCamera.Configure(cameraTarget, inputReader, shouldManageCursor: true);
                orbitCamera.ConfigureCollisionAvoidance(
                    enabledState: true,
                    mask: groundMask,
                    ignoreRoot: tankRoot.transform,
                    radius: 0.35f,
                    padding: 0.25f,
                    preferredMinDist: 1.5f,
                    recoverySmoothTime: 0.12f);
                orbitCamera.ConfigureTerrainAndBounds(
                    terrain,
                    clampBounds: true,
                    boundsMin: Vector2.zero,
                    boundsMax: new Vector2(TerrainGenerator.TerrainSizeMeters, TerrainGenerator.TerrainSizeMeters),
                    boundaryPadding: 1.0f,
                    terrainClearance: 0.6f,
                    pivotClearance: 0.5f);
                dirty = true;
            }
            else
            {
                orbitCamera = mainCamera.GetComponent<ThirdPersonOrbitCamera>();
                dirty |= ReconcileCameraTerrainSettings(orbitCamera, terrain);
            }

            // Opt-in Benchmark Runner
            EnvironmentBenchmarkRunner benchmarkRunner = FindComponentInScene<EnvironmentBenchmarkRunner>(scene);
            if (benchmarkRunner == null)
            {
                var benchGo = new GameObject("BenchmarkRunner");
                benchmarkRunner = benchGo.AddComponent<EnvironmentBenchmarkRunner>();
                benchmarkRunner.Configure(
                    targetMover,
                    orbitCamera,
                    inputReader,
                    TerrainGenerator.BenchmarkRouteWaypoints,
                    TerrainGenerator.DefaultSeed,
                    "env_road_loop_v1",
                    warmupSeconds: 10f,
                    measureSeconds: 60f,
                    speedMetersPerSecond: 8f);
                dirty = true;
            }

            // Minimal Status HUD with optional fixed-interval diagnostics
            if (FindComponentInScene<MinimalStatusHud>(scene) == null)
            {
                CreateEnvironmentHud(inputReader, benchmarkRunner);
                dirty = true;
            }
            else
            {
                MinimalStatusHud existingHud = FindComponentInScene<MinimalStatusHud>(scene);
                if (existingHud != null && existingHud.VersionLabel != "IronFrontier v0.04")
                {
                    var hudSo = new SerializedObject(existingHud);
                    SerializedProperty versionProp = hudSo.FindProperty("versionLabel");
                    if (versionProp != null)
                    {
                        versionProp.stringValue = "IronFrontier v0.04";
                        hudSo.ApplyModifiedPropertiesWithoutUndo();
                        EditorUtility.SetDirty(existingHud);
                        dirty = true;
                    }
                }
            }

            if (dirty)
            {
                if (!EditorSceneManager.SaveScene(scene, EnvironmentTestScenePath))
                {
                    throw new IOException($"Failed to save scene at {EnvironmentTestScenePath}.");
                }

                Debug.Log($"[IronFrontier.Editor] Saved EnvironmentTest scene at {EnvironmentTestScenePath}.");
            }
            else
            {
                Debug.Log($"[IronFrontier.Editor] EnvironmentTest scene already valid at {EnvironmentTestScenePath} (no changes).");
            }
        }

        private static void BuildStructures(Material concreteMat, Material metalMat, Material woodMat)
        {
            var root = new GameObject("EnvironmentStructures");
            root.layer = EnvironmentLayerIndex;

            // 1. Overhead Arch spanning the north gravel road at (121, 212) (clear gap 8.2m N-S, height 5.5m)
            float archY = ComputeMinFootprintHeight(121f, 212f, 1.1f, 5.7f) - 0.05f;
            var arch = new GameObject("OverheadArch");
            arch.transform.SetParent(root.transform, false);
            arch.transform.position = new Vector3(121f, archY, 212f);
            CreatePrimitivePart("ArchPillarNorth", PrimitiveType.Cube, arch.transform,
                new Vector3(0f, 2.75f, 4.9f), Vector3.zero, new Vector3(2.2f, 6.0f, 1.6f), concreteMat, true, EnvironmentLayerIndex);
            CreatePrimitivePart("ArchPillarSouth", PrimitiveType.Cube, arch.transform,
                new Vector3(0f, 2.75f, -4.9f), Vector3.zero, new Vector3(2.2f, 6.0f, 1.6f), concreteMat, true, EnvironmentLayerIndex);
            CreatePrimitivePart("ArchDeck", PrimitiveType.Cube, arch.transform,
                new Vector3(0f, 6.1f, 0f), Vector3.zero, new Vector3(2.6f, 1.2f, 11.4f), metalMat, true, EnvironmentLayerIndex);

            // 2. Narrow Passage Walls (exact 6.0 m clear gap between inner faces at z=171 and z=177)
            float padY = TerrainGenerator.BaseFlatHeightMeters;
            var passage = new GameObject("NarrowPassage");
            passage.transform.SetParent(root.transform, false);
            passage.transform.position = new Vector3(128f, padY, 174f);
            CreatePrimitivePart("PassageWallNorth", PrimitiveType.Cube, passage.transform,
                new Vector3(0f, 2.1f, 3.6f), Vector3.zero, new Vector3(14f, 4.2f, 1.2f), concreteMat, true, EnvironmentLayerIndex);
            CreatePrimitivePart("PassageWallSouth", PrimitiveType.Cube, passage.transform,
                new Vector3(0f, 2.1f, -3.6f), Vector3.zero, new Vector3(14f, 4.2f, 1.2f), concreteMat, true, EnvironmentLayerIndex);

            // 3. Cover Block Cluster
            var blocks = new GameObject("CoverBlocks");
            blocks.transform.SetParent(root.transform, false);
            blocks.transform.position = new Vector3(110f, padY, 174f);
            CreatePrimitivePart("BlockLarge", PrimitiveType.Cube, blocks.transform,
                new Vector3(0f, 1.5f, 0f), Vector3.zero, new Vector3(5f, 3f, 2.4f), concreteMat, true, EnvironmentLayerIndex);
            CreatePrimitivePart("BlockWoodCrate", PrimitiveType.Cube, blocks.transform,
                new Vector3(-3.8f, 1.0f, 3.2f), new Vector3(0f, 20f, 0f), new Vector3(2.4f, 2f, 2.4f), woodMat, true, EnvironmentLayerIndex);
            CreatePrimitivePart("BlockMetalBarrier", PrimitiveType.Cube, blocks.transform,
                new Vector3(3.4f, 0.9f, -3.0f), new Vector3(0f, -15f, 0f), new Vector3(3.8f, 1.8f, 1.2f), metalMat, true, EnvironmentLayerIndex);

            // 4. Pillar Arcade
            var arcade = new GameObject("PillarArcade");
            arcade.transform.SetParent(root.transform, false);
            arcade.transform.position = new Vector3(146f, padY, 174f);
            for (int i = 0; i < 4; i++)
            {
                float xOff = (i % 2 == 0 ? -2.5f : 2.5f);
                float zOff = (i < 2 ? -2.5f : 2.5f);
                CreatePrimitivePart($"Pillar_{i + 1}", PrimitiveType.Cube, arcade.transform,
                    new Vector3(xOff, 2.5f, zOff), Vector3.zero, new Vector3(1.5f, 5f, 1.5f), concreteMat, true, EnvironmentLayerIndex);
            }
        }

        private static void BuildBoundaries(Material boundaryMat)
        {
            var root = new GameObject("PerimeterBoundaries");
            root.layer = EnvironmentLayerIndex;
            float size = TerrainGenerator.TerrainSizeMeters;
            float half = size * 0.5f;

            // Invisible continuous boundary BoxColliders (inner faces at 2m and 254m).
            CreateBoundaryCollider(root.transform, "WallWest", new Vector3(1f, 8f, half), new Vector3(2f, 24f, size));
            CreateBoundaryCollider(root.transform, "WallEast", new Vector3(size - 1f, 8f, half), new Vector3(2f, 24f, size));
            CreateBoundaryCollider(root.transform, "WallSouth", new Vector3(half, 8f, 1f), new Vector3(size, 24f, 2f));
            CreateBoundaryCollider(root.transform, "WallNorth", new Vector3(half, 8f, size - 1f), new Vector3(size, 24f, 2f));

            // Visible perimeter posts every 32 m.
            for (int i = 0; i <= 8; i++)
            {
                float p = Mathf.Clamp(i * 32f, 2f, size - 2f);
                PlacePost(root.transform, $"PostS_{i}", p, 2f, boundaryMat);
                PlacePost(root.transform, $"PostN_{i}", p, size - 2f, boundaryMat);
                if (i > 0 && i < 8)
                {
                    PlacePost(root.transform, $"PostW_{i}", 2f, p, boundaryMat);
                    PlacePost(root.transform, $"PostE_{i}", size - 2f, p, boundaryMat);
                }
            }
        }

        private static void PlacePost(Transform parent, string name, float x, float z, Material mat)
        {
            float minY = ComputeMinFootprintHeight(x, z, 0.5f, 0.5f);
            CreatePrimitivePart(name, PrimitiveType.Cube, parent,
                new Vector3(x, minY + 1.35f, z), Vector3.zero, new Vector3(1.0f, 3.0f, 1.0f), mat, true, EnvironmentLayerIndex);
        }

        private static float ComputeMinFootprintHeight(float cx, float cz, float halfX, float halfZ)
        {
            float h = TerrainGenerator.SampleHeightMeters(cx, cz);
            h = Mathf.Min(h, TerrainGenerator.SampleHeightMeters(cx - halfX, cz - halfZ));
            h = Mathf.Min(h, TerrainGenerator.SampleHeightMeters(cx + halfX, cz - halfZ));
            h = Mathf.Min(h, TerrainGenerator.SampleHeightMeters(cx - halfX, cz + halfZ));
            h = Mathf.Min(h, TerrainGenerator.SampleHeightMeters(cx + halfX, cz + halfZ));
            return h;
        }

        private static bool ReconcileArchHeight(Transform structuresRoot)
        {
            Transform arch = structuresRoot.Find("OverheadArch");
            if (arch == null)
            {
                return false;
            }

            float targetY = ComputeMinFootprintHeight(121f, 212f, 1.1f, 5.7f) - 0.05f;
            Vector3 p = arch.position;
            if (Mathf.Abs(p.y - targetY) > 0.005f)
            {
                p.y = targetY;
                arch.position = p;
                EditorUtility.SetDirty(arch);
                Debug.Log($"[IronFrontier.Editor] Grounded OverheadArch to y={targetY:F3}m.");
                return true;
            }

            return false;
        }

        private static bool ReconcileBoundaryPostHeights(Transform boundariesRoot)
        {
            bool changed = false;
            foreach (Transform child in boundariesRoot)
            {
                if (!child.name.StartsWith("Post", StringComparison.Ordinal))
                {
                    continue;
                }

                Vector3 p = child.position;
                float targetY = ComputeMinFootprintHeight(p.x, p.z, 0.5f, 0.5f) + 1.35f;
                if (Mathf.Abs(p.y - targetY) > 0.005f)
                {
                    p.y = targetY;
                    child.position = p;
                    EditorUtility.SetDirty(child);
                    changed = true;
                }
            }

            if (changed)
            {
                Debug.Log("[IronFrontier.Editor] Re-grounded perimeter boundary posts to updated terrain heights.");
            }

            return changed;
        }

        private static bool ReconcileTargetSettings(TerrainPlaceholderTarget targetMover, int expectedObstacleMask)
        {
            if (targetMover == null)
            {
                return false;
            }

            var so = new SerializedObject(targetMover);
            bool changed = false;

            SerializedProperty obstacleProp = so.FindProperty("obstacleMask");
            if (obstacleProp != null && obstacleProp.intValue != expectedObstacleMask)
            {
                obstacleProp.intValue = expectedObstacleMask;
                changed = true;
            }

            SerializedProperty maxSlopeProp = so.FindProperty("maxTraversableSlopeDegrees");
            if (maxSlopeProp != null && !Mathf.Approximately(maxSlopeProp.floatValue, 36f))
            {
                maxSlopeProp.floatValue = 36f;
                changed = true;
            }

            SerializedProperty walkableProp = so.FindProperty("walkableNormalMinY");
            float expectedCos = Mathf.Cos(36f * Mathf.Deg2Rad);
            if (walkableProp != null && Mathf.Abs(walkableProp.floatValue - expectedCos) > 0.001f)
            {
                walkableProp.floatValue = expectedCos;
                changed = true;
            }

            SerializedProperty tiltProp = so.FindProperty("maxVisualTiltDegrees");
            if (tiltProp != null && !Mathf.Approximately(tiltProp.floatValue, 34f))
            {
                tiltProp.floatValue = 34f;
                changed = true;
            }

            SerializedProperty smoothProp = so.FindProperty("heightSmoothTime");
            if (smoothProp != null && !Mathf.Approximately(smoothProp.floatValue, 0.03f))
            {
                smoothProp.floatValue = 0.03f;
                changed = true;
            }

            if (changed)
            {
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(targetMover);
                Debug.Log("[IronFrontier.Editor] Updated TerrainPlaceholderTarget traversability and obstacleMask.");
            }

            return changed;
        }

        private static bool ReconcileCameraTerrainSettings(ThirdPersonOrbitCamera orbitCamera, Terrain terrain)
        {
            if (orbitCamera == null)
            {
                return false;
            }

            var so = new SerializedObject(orbitCamera);
            bool changed = false;

            SerializedProperty terrainProp = so.FindProperty("terrainForClearance");
            if (terrainProp != null && terrainProp.objectReferenceValue != terrain)
            {
                terrainProp.objectReferenceValue = terrain;
                changed = true;
            }

            SerializedProperty clampProp = so.FindProperty("clampToArenaBounds");
            if (clampProp != null && !clampProp.boolValue)
            {
                clampProp.boolValue = true;
                changed = true;
            }

            SerializedProperty minClearProp = so.FindProperty("minTerrainClearance");
            if (minClearProp != null && !Mathf.Approximately(minClearProp.floatValue, 0.6f))
            {
                minClearProp.floatValue = 0.6f;
                changed = true;
            }

            SerializedProperty minPivotProp = so.FindProperty("minPivotTerrainClearance");
            if (minPivotProp != null && !Mathf.Approximately(minPivotProp.floatValue, 0.5f))
            {
                minPivotProp.floatValue = 0.5f;
                changed = true;
            }

            SerializedProperty padProp = so.FindProperty("arenaBoundaryPadding");
            if (padProp != null && !Mathf.Approximately(padProp.floatValue, 1.0f))
            {
                padProp.floatValue = 1.0f;
                changed = true;
            }

            if (changed)
            {
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(orbitCamera);
                Debug.Log("[IronFrontier.Editor] Wired ThirdPersonOrbitCamera terrain clearance and arena bounds.");
            }

            return changed;
        }

        private static void CreateBoundaryCollider(Transform parent, string name, Vector3 pos, Vector3 size)
        {
            var go = new GameObject(name);
            go.layer = EnvironmentLayerIndex;
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            BoxCollider col = go.AddComponent<BoxCollider>();
            col.size = size;
        }

        private static void BuildFlatPadMarkers(Material mat)
        {
            var root = new GameObject("FlatPadMarkers");
            float y = TerrainGenerator.BaseFlatHeightMeters;
            float r = TerrainGenerator.FlatRadiusMeters;
            Vector2 c = TerrainGenerator.FlatCenter;

            for (int i = 0; i < 8; i++)
            {
                float angle = i * Mathf.PI * 0.25f;
                float x = c.x + Mathf.Cos(angle) * r;
                float z = c.y + Mathf.Sin(angle) * r;
                CreatePrimitivePart($"PadMarker_{i + 1}", PrimitiveType.Cube, root.transform,
                    new Vector3(x, y + 0.5f, z), Vector3.zero, new Vector3(0.8f, 1.0f, 0.8f), mat, withCollider: false);
            }
        }

        private static void CreateEnvironmentHud(PlayerInputReader inputReader, EnvironmentBenchmarkRunner benchmarkRunner)
        {
            var canvasGo = new GameObject("MinimalStatusHud");
            Canvas canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 100;

            CanvasScaler scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            var panelGo = new GameObject("StatusPanel");
            panelGo.transform.SetParent(canvasGo.transform, false);
            Image panelImage = panelGo.AddComponent<Image>();
            panelImage.color = new Color(0.05f, 0.06f, 0.07f, 0.72f);

            RectTransform panelRect = panelGo.GetComponent<RectTransform>();
            panelRect.anchorMin = new Vector2(0f, 1f);
            panelRect.anchorMax = new Vector2(0f, 1f);
            panelRect.pivot = new Vector2(0f, 1f);
            panelRect.anchoredPosition = new Vector2(24f, -24f);

            VerticalLayoutGroup layoutGroup = panelGo.AddComponent<VerticalLayoutGroup>();
            layoutGroup.padding = new RectOffset(20, 20, 18, 18);
            layoutGroup.childAlignment = TextAnchor.UpperLeft;
            layoutGroup.childControlWidth = true;
            layoutGroup.childControlHeight = true;
            layoutGroup.childForceExpandWidth = true;
            layoutGroup.childForceExpandHeight = false;

            ContentSizeFitter fitter = panelGo.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var textGo = new GameObject("StatusText");
            textGo.transform.SetParent(panelGo.transform, false);
            Text statusText = textGo.AddComponent<Text>();
            statusText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            statusText.fontSize = 22;
            statusText.lineSpacing = 1.15f;
            statusText.color = new Color(0.92f, 0.94f, 0.92f, 1f);
            statusText.alignment = TextAnchor.UpperLeft;
            statusText.horizontalOverflow = HorizontalWrapMode.Overflow;
            statusText.verticalOverflow = VerticalWrapMode.Overflow;

            LayoutElement le = textGo.AddComponent<LayoutElement>();
            le.minWidth = 300f;

            MinimalStatusHud hud = canvasGo.AddComponent<MinimalStatusHud>();
            hud.ConfigureEnvironmentMode(
                inputReader,
                statusText,
                benchmarkRunner,
                version: "IronFrontier v0.04",
                scene: "Environment Test",
                enableDiagnostics: true,
                refreshInterval: 0.5f);

            LayoutRebuilder.ForceRebuildLayoutImmediate(panelRect);
        }

        private static TerrainData EnsureTerrainData(TerrainLayer[] layers)
        {
            float[,] expectedHeights = TerrainGenerator.GenerateHeightsNormalized(TerrainGenerator.DefaultSeed);
            float[,,] expectedAlphas = TerrainGenerator.GenerateAlphamaps(expectedHeights);

            TerrainData existing = AssetDatabase.LoadAssetAtPath<TerrainData>(TerrainDataPath);
            if (existing == null)
            {
                var td = new TerrainData
                {
                    heightmapResolution = TerrainGenerator.HeightmapResolution,
                    alphamapResolution = TerrainGenerator.AlphamapResolution,
                    baseMapResolution = 256,
                    size = new Vector3(
                        TerrainGenerator.TerrainSizeMeters,
                        TerrainGenerator.TerrainVerticalRangeMeters,
                        TerrainGenerator.TerrainSizeMeters)
                };

                // Create asset before assigning TerrainLayers/alphamaps so SplatAlpha sub-assets serialize cleanly.
                AssetDatabase.CreateAsset(td, TerrainDataPath);
                td.terrainLayers = layers;
                td.SetHeights(0, 0, expectedHeights);
                td.SetAlphamaps(0, 0, expectedAlphas);
                EditorUtility.SetDirty(td);
                Debug.Log($"[IronFrontier.Editor] Generated deterministic TerrainData (routeLen={TerrainGenerator.ComputeRouteLengthMeters():F1}m).");
                return td;
            }

            bool changed = false;
            Vector3 expectedSize = new Vector3(
                TerrainGenerator.TerrainSizeMeters,
                TerrainGenerator.TerrainVerticalRangeMeters,
                TerrainGenerator.TerrainSizeMeters);

            if (existing.heightmapResolution != TerrainGenerator.HeightmapResolution)
            {
                existing.heightmapResolution = TerrainGenerator.HeightmapResolution;
                changed = true;
            }

            if (existing.alphamapResolution != TerrainGenerator.AlphamapResolution)
            {
                existing.alphamapResolution = TerrainGenerator.AlphamapResolution;
                changed = true;
            }

            if (Vector3.Distance(existing.size, expectedSize) > 0.001f)
            {
                existing.size = expectedSize;
                changed = true;
            }

            if (existing.terrainLayers == null || existing.terrainLayers.Length != layers.Length ||
                !existing.terrainLayers.SequenceEqual(layers))
            {
                existing.terrainLayers = layers;
                changed = true;
            }

            float[,] currentHeights = existing.GetHeights(0, 0, existing.heightmapResolution, existing.heightmapResolution);
            if (!HeightsMatch(currentHeights, expectedHeights))
            {
                existing.SetHeights(0, 0, expectedHeights);
                changed = true;
            }

            int alphaRes = existing.alphamapResolution;
            float[,,] currentAlphas = existing.GetAlphamaps(0, 0, alphaRes, alphaRes);
            if (!AlphasMatch(currentAlphas, expectedAlphas))
            {
                existing.SetAlphamaps(0, 0, expectedAlphas);
                changed = true;
            }

            float[,,] roadProbe = existing.GetAlphamaps(55, 162, 1, 1);
            Debug.Log(
                $"[IronFrontier.Editor] TerrainData splat check: textures={existing.alphamapTextures.Length}, " +
                $"layers={existing.terrainLayers.Length}, roadProbe(55,162)=({roadProbe[0,0,0]:F2},{roadProbe[0,0,1]:F2},{roadProbe[0,0,2]:F2}), " +
                $"changed={changed}.");

            if (changed)
            {
                EditorUtility.SetDirty(existing);
                Debug.Log("[IronFrontier.Editor] Updated existing TestTerrainData in-place (preserving GUID).");
            }

            return existing;
        }

        private static bool HeightsMatch(float[,] a, float[,] b)
        {
            if (a.GetLength(0) != b.GetLength(0) || a.GetLength(1) != b.GetLength(1))
            {
                return false;
            }

            int rows = a.GetLength(0);
            int cols = a.GetLength(1);
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < cols; c++)
                {
                    if (Mathf.Abs(a[r, c] - b[r, c]) > 0.00005f)
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        private static bool AlphasMatch(float[,,] a, float[,,] b)
        {
            if (a.GetLength(0) != b.GetLength(0) || a.GetLength(1) != b.GetLength(1) || a.GetLength(2) != b.GetLength(2))
            {
                return false;
            }

            int rows = a.GetLength(0);
            int cols = a.GetLength(1);
            int layers = a.GetLength(2);
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < cols; c++)
                {
                    for (int l = 0; l < layers; l++)
                    {
                        if (Mathf.Abs(a[r, c, l] - b[r, c, l]) > 0.01f)
                        {
                            return false;
                        }
                    }
                }
            }

            return true;
        }

        private static TerrainLayer EnsureTerrainLayer(string path, Texture2D diffuse, Vector2 tileSize)
        {
            TerrainLayer existing = AssetDatabase.LoadAssetAtPath<TerrainLayer>(path);
            if (existing != null)
            {
                return existing;
            }

            var layer = new TerrainLayer
            {
                diffuseTexture = diffuse,
                tileSize = tileSize,
                smoothness = 0.08f,
                metallic = 0f
            };
            AssetDatabase.CreateAsset(layer, path);
            return layer;
        }

        private static Texture2D EnsureProceduralTexture(string assetPath, Color colorA, Color colorB, int seed, int pattern)
        {
            Texture2D existing = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
            if (existing != null)
            {
                return existing;
            }

            const int size = 256;
            var tex = new Texture2D(size, size, TextureFormat.RGB24, mipChain: true);
            var pixels = new Color32[size * size];

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float n = PixelNoise(x, y, seed);
                    float t;
                    if (pattern == 1) // gravel speckle
                    {
                        float fine = PixelNoise(x * 3, y * 3, seed + 17);
                        t = Mathf.Clamp01(n * 0.45f + fine * 0.55f);
                    }
                    else if (pattern == 2) // concrete panels
                    {
                        bool seam = (x % 64 == 0) || (y % 64 == 0);
                        t = seam ? 0.1f : Mathf.Clamp01(0.35f + n * 0.5f);
                    }
                    else if (pattern == 3) // directional grain (metal/wood)
                    {
                        float streak = PixelNoise(x / 8, y, seed + 31);
                        t = Mathf.Clamp01(streak * 0.7f + n * 0.3f);
                    }
                    else // grass/earth organic speckle
                    {
                        float coarse = PixelNoise(x / 4, y / 4, seed + 53);
                        t = Mathf.Clamp01(coarse * 0.6f + n * 0.4f);
                    }

                    Color c = Color.Lerp(colorB, colorA, t);
                    pixels[y * size + x] = c;
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply();

            string fullPath = ToFullPath(assetPath);
            EnsureParentDir(fullPath);
            File.WriteAllBytes(fullPath, tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);

            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer != null)
            {
                importer.textureType = TextureImporterType.Default;
                importer.sRGBTexture = true;
                importer.mipmapEnabled = true;
                importer.wrapMode = TextureWrapMode.Repeat;
                importer.filterMode = FilterMode.Trilinear;
                importer.anisoLevel = 4;
                importer.maxTextureSize = 256;
                importer.SaveAndReimport();
            }

            return AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
        }

        private static float PixelNoise(int x, int y, int seed)
        {
            unchecked
            {
                uint h = (uint)seed;
                h = h * 374761393u + (uint)(x & 255) * 668265263u + (uint)(y & 255) * 2246822519u;
                h = (h ^ (h >> 13)) * 1274126177u;
                h = h ^ (h >> 16);
                return (h & 0xFFFFu) / 65535f;
            }
        }

        private static Material EnsureTerrainMaterial(string path)
        {
            Material existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null)
            {
                return existing;
            }

            Shader shader = Shader.Find("Universal Render Pipeline/Terrain/Lit");
            if (shader == null)
            {
                throw new InvalidOperationException("Missing shader 'Universal Render Pipeline/Terrain/Lit'.");
            }

            var mat = new Material(shader);
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        private static Material EnsureLitMaterial(string path, Texture2D albedo, Color tint, float smoothness, float metallic)
        {
            Material existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null)
            {
                return existing;
            }

            Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var mat = new Material(shader) { color = tint };
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", tint);
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", albedo);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        private static Material EnsureSkyboxMaterial(string path)
        {
            Material existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null)
            {
                return existing;
            }

            Shader shader = Shader.Find("Skybox/Procedural");
            if (shader == null)
            {
                throw new InvalidOperationException("Missing built-in shader 'Skybox/Procedural'.");
            }

            var mat = new Material(shader);
            if (mat.HasProperty("_AtmosphereThickness")) mat.SetFloat("_AtmosphereThickness", 0.9f);
            if (mat.HasProperty("_Exposure")) mat.SetFloat("_Exposure", 1.1f);
            if (mat.HasProperty("_SkyTint")) mat.SetColor("_SkyTint", new Color(0.55f, 0.65f, 0.78f));
            if (mat.HasProperty("_GroundColor")) mat.SetColor("_GroundColor", new Color(0.32f, 0.30f, 0.27f));
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        private static void EnsureBuildSettings()
        {
            EditorBuildSettingsScene[] existing = EditorBuildSettings.scenes;
            var desired = existing
                .Where(s => !string.Equals(s.path, BootstrapScenePath, StringComparison.Ordinal) &&
                            !string.Equals(s.path, FoundationTestScenePath, StringComparison.Ordinal) &&
                            !string.Equals(s.path, EnvironmentTestScenePath, StringComparison.Ordinal) &&
                            !string.Equals(s.path, "Assets/Scenes/SampleScene.unity", StringComparison.Ordinal))
                .ToList();

            desired.Insert(0, new EditorBuildSettingsScene(BootstrapScenePath, true));
            desired.Insert(1, new EditorBuildSettingsScene(FoundationTestScenePath, true));
            desired.Insert(2, new EditorBuildSettingsScene(EnvironmentTestScenePath, true));

            bool unchanged = existing.Length == desired.Count &&
                             existing.Zip(desired, (a, b) => a.path == b.path && a.enabled == b.enabled).All(x => x);

            if (!unchanged)
            {
                EditorBuildSettings.scenes = desired.ToArray();
                Debug.Log("[IronFrontier.Editor] Updated EditorBuildSettings: [0] Bootstrap, [1] FoundationTest, [2] EnvironmentTest.");
            }
        }

        private static void CreatePrimitivePart(
            string name,
            PrimitiveType type,
            Transform parent,
            Vector3 localPosition,
            Vector3 localEulerAngles,
            Vector3 localScale,
            Material material,
            bool withCollider = true,
            int layer = 0)
        {
            GameObject part = GameObject.CreatePrimitive(type);
            part.name = name;
            part.layer = layer;
            part.transform.SetParent(parent, false);
            part.transform.localPosition = localPosition;
            part.transform.localEulerAngles = localEulerAngles;
            part.transform.localScale = localScale;
            part.GetComponent<Renderer>().sharedMaterial = material;

            if (!withCollider)
            {
                Collider col = part.GetComponent<Collider>();
                if (col != null)
                {
                    UnityEngine.Object.DestroyImmediate(col);
                }
            }
        }

        private static void SetLayerRecursive(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform child in go.transform)
            {
                SetLayerRecursive(child.gameObject, layer);
            }
        }

        private static void EnsureFolder(string assetFolderPath)
        {
            if (AssetDatabase.IsValidFolder(assetFolderPath))
            {
                return;
            }

            string[] parts = assetFolderPath.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(current, parts[i]);
                }

                current = next;
            }
        }

        private static void EnsureParentDir(string fullPath)
        {
            string dir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
        }

        private static GameObject FindRootByName(Scene scene, string name)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (root.name == name)
                {
                    return root;
                }
            }

            return null;
        }

        private static Light FindDirectionalLight(Scene scene)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (Light light in root.GetComponentsInChildren<Light>(true))
                {
                    if (light.type == LightType.Directional)
                    {
                        return light;
                    }
                }
            }

            return null;
        }

        private static T FindComponentInScene<T>(Scene scene) where T : Component
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                T found = root.GetComponentInChildren<T>(true);
                if (found != null)
                {
                    return found;
                }
            }

            return null;
        }

        private static string ToFullPath(string assetRelativePath)
        {
            string projectRoot = Path.GetDirectoryName(Application.dataPath) ?? ".";
            return Path.Combine(projectRoot, assetRelativePath.Replace('/', Path.DirectorySeparatorChar));
        }
    }
}
