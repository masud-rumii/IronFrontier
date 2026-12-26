using System.Collections.Generic;
using IronFrontier.Input;
using IronFrontier.Presentation;
using IronFrontier.Simulation;
using IronFrontier.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace IronFrontier.Editor
{
    /// <summary>
    /// Idempotent Editor generator for IF-006 / v0.10 VehicleDynamicsTest.unity (Build Settings index 4).
    /// Creates a 512x512 m procedural Terrain with Grass/Earth/Gravel alphamap zones, smooth 10/20/30 deg
    /// dry-gravel ramps, uneven sine field, discrete speed bumps, turning circles, distance markers,
    /// static obstacles, primitive 12-wheel tracked tank rig, smoothed orbit camera, 10 Hz telemetry HUD,
    /// and opt-in TrackedVehicleBenchmarkRunner. Preserves all Phase 1 scenes untouched.
    /// </summary>
    public static class VehicleDynamicsTestSetup
    {
        public const string ScenePath = "Assets/IronFrontier/Scenes/VehicleDynamicsTest.unity";
        public const string TerrainDataPath = "Assets/IronFrontier/Settings/Environment/VehicleDynamicsTerrainData.asset";
        public const string GroundMatPath = "Assets/IronFrontier/Settings/EnvironmentMaterials/EnvTerrain.mat";
        public const string ConcreteMatPath = "Assets/IronFrontier/Settings/EnvironmentMaterials/EnvConcrete.mat";
        public const string HullMatPath = "Assets/IronFrontier/Settings/PlaceholderMaterials/PlaceholderHull.mat";
        public const string TrackMatPath = "Assets/IronFrontier/Settings/PlaceholderMaterials/PlaceholderTrack.mat";
        public const string MarkerMatPath = "Assets/IronFrontier/Settings/PlaceholderMaterials/PlaceholderMarker.mat";
        public const string InputActionsPath = "Assets/IronFrontier/Settings/IronFrontierInput.inputactions";

        private const int TerrainLayerIndex = 8;
        private const int EnvLayerIndex = 9;
        private const int PlayerLayerIndex = 10;

        [MenuItem("IronFrontier/Vehicles/Configure Vehicle Dynamics Test (IF-006)")]
        public static void ConfigureAndVerifyMenu()
        {
            ConfigureAndVerify();
        }

        public static void ConfigureAndVerify()
        {
            bool changed = false;
            changed |= EnsureTerrainData();
            changed |= EnsureScene();
            changed |= EnsureBuildSettings();

            if (changed)
            {
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
            }

            Debug.Log($"[IronFrontier.IF006] VehicleDynamicsTestSetup.ConfigureAndVerify complete (changed={changed}).");
        }

        private static bool EnsureTerrainData()
        {
            bool exists = AssetDatabase.LoadAssetAtPath<TerrainData>(TerrainDataPath) != null;
            if (exists)
            {
                Debug.Log("[IronFrontier.IF006] VehicleDynamicsTerrainData already valid.");
                return false;
            }

            TerrainLayer grass = AssetDatabase.LoadAssetAtPath<TerrainLayer>("Assets/IronFrontier/Settings/Environment/GrassLayer.terrainlayer");
            TerrainLayer earth = AssetDatabase.LoadAssetAtPath<TerrainLayer>("Assets/IronFrontier/Settings/Environment/EarthLayer.terrainlayer");
            TerrainLayer gravel = AssetDatabase.LoadAssetAtPath<TerrainLayer>("Assets/IronFrontier/Settings/Environment/GravelRoadLayer.terrainlayer");

            var data = new TerrainData
            {
                heightmapResolution = 257,
                alphamapResolution = 256,
                baseMapResolution = 256,
                size = new Vector3(512f, 40f, 512f)
            };
            AssetDatabase.CreateAsset(data, TerrainDataPath);

            // Heightmap: flat baseline y = 0, smooth 10/20/30 deg ramps along +Z, uneven sine strip.
            int hmRes = data.heightmapResolution;
            var heights = new float[hmRes, hmRes];
            for (int iz = 0; iz < hmRes; iz++)
            {
                float worldZ = (iz / (float)(hmRes - 1)) * 512f - 256f;
                for (int ix = 0; ix < hmRes; ix++)
                {
                    float worldX = (ix / (float)(hmRes - 1)) * 512f - 256f;
                    float h = 0f;

                    // Three dry-gravel ramps: x=20 (10 deg), x=34 (20 deg), x=48 (30 deg).
                    h = Mathf.Max(h, EvalRampHeight(worldX, worldZ, 20f, 10f, 24f));
                    h = Mathf.Max(h, EvalRampHeight(worldX, worldZ, 34f, 20f, 18f));
                    h = Mathf.Max(h, EvalRampHeight(worldX, worldZ, 48f, 30f, 14f));

                    // Uneven ground strip (x in [-115, -85], z in [-60, +40]).
                    if (worldX >= -115f && worldX <= -85f && worldZ >= -60f && worldZ <= 40f)
                    {
                        float fadeX = Mathf.Sin(Mathf.InverseLerp(-115f, -85f, worldX) * Mathf.PI);
                        float fadeZ = Mathf.Sin(Mathf.InverseLerp(-60f, 40f, worldZ) * Mathf.PI);
                        float wave = 0.28f * Mathf.Sin(worldZ * 0.45f) + 0.16f * Mathf.Cos(worldX * 0.55f);
                        h = Mathf.Max(h, (0.35f + wave) * fadeX * fadeZ);
                    }

                    heights[iz, ix] = Mathf.Clamp01(h / 40f);
                }
            }
            data.SetHeights(0, 0, heights);

            if (grass != null && earth != null && gravel != null)
            {
                data.terrainLayers = new[] { grass, earth, gravel };
                int aw = data.alphamapWidth;
                int ah = data.alphamapHeight;
                var alpha = new float[ah, aw, 3];
                for (int iz = 0; iz < ah; iz++)
                {
                    float wz = (iz / (float)(ah - 1)) * 512f - 256f;
                    for (int ix = 0; ix < aw; ix++)
                    {
                        float wx = (ix / (float)(aw - 1)) * 512f - 256f;
                        // Default = Grass (layer 0 -> SurfaceType.GrassSoft)
                        // Gravel lane + ramps + turn pad = layer 2 -> SurfaceType.ConcreteRoad
                        // Earth strip (x in [-125, -80]) = layer 1 -> SurfaceType.DryEarth
                        bool isGravel =
                            (Mathf.Abs(wx) <= 12f && Mathf.Abs(wz) <= 220f) ||
                            (wx >= 12f && wx <= 58f && wz >= -55f && wz <= 55f) ||
                            (wx >= -22f && wx <= 22f && wz >= -65f && wz <= -15f);
                        bool isEarth = !isGravel && wx >= -125f && wx <= -80f && wz >= -200f && wz <= 200f;

                        if (isGravel) alpha[iz, ix, 2] = 1f;
                        else if (isEarth) alpha[iz, ix, 1] = 1f;
                        else alpha[iz, ix, 0] = 1f;
                    }
                }
                data.SetAlphamaps(0, 0, alpha);
            }

            EditorUtility.SetDirty(data);
            return true;
        }

        private static float EvalRampHeight(float wx, float wz, float centerX, float angleDeg, float runLength)
        {
            float halfW = 4.2f;
            float dx = Mathf.Abs(wx - centerX);
            if (dx > halfW + 2.8f) return 0f;
            float sideFade = dx <= halfW ? 1f : Mathf.SmoothStep(1f, 0f, (dx - halfW) / 2.8f);

            float rise = Mathf.Tan(angleDeg * Mathf.Deg2Rad) * runLength;
            float zStart = -25f;
            float zTopA = zStart + runLength;
            float zTopB = zTopA + 14f;
            float zEnd = zTopB + runLength;

            float h = 0f;
            if (wz > zStart && wz < zTopA)
            {
                float t = (wz - zStart) / runLength;
                // Gentle ease at bottom/top transitions (5%) while keeping middle true angleDeg.
                h = rise * t;
            }
            else if (wz >= zTopA && wz <= zTopB)
            {
                h = rise;
            }
            else if (wz > zTopB && wz < zEnd)
            {
                float t = 1f - (wz - zTopB) / runLength;
                h = rise * t;
            }

            return h * sideFade;
        }

        private static bool EnsureScene()
        {
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) != null)
            {
                Debug.Log("[IronFrontier.IF006] VehicleDynamicsTest scene already valid.");
                return false;
            }

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Material terrainMat = AssetDatabase.LoadAssetAtPath<Material>(GroundMatPath);
            Material concreteMat = AssetDatabase.LoadAssetAtPath<Material>(ConcreteMatPath);
            Material hullMat = AssetDatabase.LoadAssetAtPath<Material>(HullMatPath);
            Material trackMat = AssetDatabase.LoadAssetAtPath<Material>(TrackMatPath);
            Material markerMat = AssetDatabase.LoadAssetAtPath<Material>(MarkerMatPath);
            TerrainData terrainData = AssetDatabase.LoadAssetAtPath<TerrainData>(TerrainDataPath);
            InputActionAsset inputAsset = AssetDatabase.LoadAssetAtPath<InputActionAsset>(InputActionsPath);

            // Lighting
            var lightGo = new GameObject("Directional Light");
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.15f;
            light.shadows = LightShadows.Soft;
            lightGo.transform.rotation = Quaternion.Euler(48f, -32f, 0f);

            // Terrain centered at (-256, 0, -256) => covers [-256, +256]
            var terrainGo = Terrain.CreateTerrainGameObject(terrainData);
            terrainGo.name = "VehicleTestTerrain";
            terrainGo.layer = TerrainLayerIndex;
            terrainGo.transform.position = new Vector3(-256f, 0f, -256f);
            var terrain = terrainGo.GetComponent<Terrain>();
            if (terrainMat != null) terrain.materialTemplate = terrainMat;

            // Distance markers along 420 m acceleration/coasting lane (z = -200..+200)
            var markersRoot = new GameObject("ArenaMarkers");
            for (int z = -200; z <= 200; z += 25)
            {
                CreateMarkerPost($"LaneMarker_{z}", new Vector3(-13f, 0f, z), new Vector3(0.5f, 2.5f, 0.5f), markerMat, markersRoot.transform, EnvLayerIndex);
                CreateMarkerPost($"LaneMarkerR_{z}", new Vector3(13f, 0f, z), new Vector3(0.5f, 2.5f, 0.5f), markerMat, markersRoot.transform, EnvLayerIndex);
            }

            // Braking-distance markers at z = 0..30 m
            for (int b = 0; b <= 30; b += 5)
            {
                CreateMarkerPost($"BrakeMarker_{b}m", new Vector3(-11.2f, 0f, b), new Vector3(0.35f, 1.4f, 0.35f), concreteMat, markersRoot.transform, EnvLayerIndex);
            }

            // Turning radius marker rings (5 m, 10 m, 15 m) around (0, 0, -40)
            CreateRingMarkers("TurnRing_5m", new Vector3(0f, 0.05f, -40f), 5f, 16, markerMat, markersRoot.transform);
            CreateRingMarkers("TurnRing_10m", new Vector3(0f, 0.05f, -40f), 10f, 24, markerMat, markersRoot.transform);
            CreateRingMarkers("TurnRing_15m", new Vector3(0f, 0.05f, -40f), 15f, 32, markerMat, markersRoot.transform);

            // Discrete small speed bumps (x = -30, z = -150..-80, height 0.12-0.20 m) tagged ConcreteRoad
            var bumpsRoot = new GameObject("SpeedBumps");
            for (int i = 0; i < 6; i++)
            {
                float h = 0.12f + (i % 3) * 0.04f;
                var bump = GameObject.CreatePrimitive(PrimitiveType.Cube);
                bump.name = $"Bump_{i}";
                bump.layer = TerrainLayerIndex;
                bump.transform.SetParent(bumpsRoot.transform, false);
                bump.transform.position = new Vector3(-30f, h * 0.5f - 0.02f, -145f + i * 11f);
                bump.transform.localScale = new Vector3(7f, h, 3.0f);
                if (concreteMat != null) bump.GetComponent<Renderer>().sharedMaterial = concreteMat;
                bump.AddComponent<TrackedSurfaceTag>().SetSurfaceType(SurfaceType.ConcreteRoad);
            }

            // Static obstacles (layer 9 Environment) well clear of main test lane
            var obsRoot = new GameObject("StaticObstacles");
            CreateObstacleBlock("CoverBlock_A", new Vector3(-28f, 1.2f, 20f), new Vector3(5f, 2.4f, 2.2f), concreteMat, obsRoot.transform);
            CreateObstacleBlock("CoverBlock_B", new Vector3(26f, 1.2f, -65f), new Vector3(6f, 2.4f, 2.5f), concreteMat, obsRoot.transform);
            CreateObstacleBlock("WallTarget", new Vector3(-50f, 1.5f, 60f), new Vector3(12f, 3f, 2f), concreteMat, obsRoot.transform);

            // Input Controller
            var inputGo = new GameObject("InputController");
            var inputReader = inputGo.AddComponent<PlayerInputReader>();
            inputReader.ConfigureAsset(inputAsset);

            // Primitive 12-wheel tracked tank rig
            var tankRoot = new GameObject("TrackedTankRoot");
            tankRoot.layer = PlayerLayerIndex;
            var visualHull = new GameObject("VisualHull").transform;
            visualHull.SetParent(tankRoot.transform, false);

            var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
            body.name = "HullMesh";
            body.layer = PlayerLayerIndex;
            Object.DestroyImmediate(body.GetComponent<Collider>());
            body.transform.SetParent(visualHull, false);
            body.transform.localPosition = new Vector3(0f, 0.25f, 0f);
            body.transform.localScale = new Vector3(2.40f, 1.05f, 4.90f);
            if (hullMat != null) body.GetComponent<Renderer>().sharedMaterial = hullMat;

            var turret = GameObject.CreatePrimitive(PrimitiveType.Cube);
            turret.name = "PlaceholderTurret_Fixed";
            turret.layer = PlayerLayerIndex;
            Object.DestroyImmediate(turret.GetComponent<Collider>());
            turret.transform.SetParent(visualHull, false);
            turret.transform.localPosition = new Vector3(0f, 1.05f, -0.1f);
            turret.transform.localScale = new Vector3(1.85f, 0.65f, 2.15f);
            if (hullMat != null) turret.GetComponent<Renderer>().sharedMaterial = hullMat;

            var barrel = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            barrel.name = "PlaceholderBarrel_Fixed";
            barrel.layer = PlayerLayerIndex;
            Object.DestroyImmediate(barrel.GetComponent<Collider>());
            barrel.transform.SetParent(turret.transform, false);
            barrel.transform.localPosition = new Vector3(0f, 0.05f, 1.15f);
            barrel.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            barrel.transform.localScale = new Vector3(0.14f, 0.95f, 0.14f);
            if (trackMat != null) barrel.GetComponent<Renderer>().sharedMaterial = trackMat;

            // Left & right track bands
            for (int side = 0; side < 2; side++)
            {
                float sx = side == 0 ? -1.40f : 1.40f;
                var track = GameObject.CreatePrimitive(PrimitiveType.Cube);
                track.name = side == 0 ? "Track_L" : "Track_R";
                track.layer = PlayerLayerIndex;
                Object.DestroyImmediate(track.GetComponent<Collider>());
                track.transform.SetParent(visualHull, false);
                track.transform.localPosition = new Vector3(sx, -0.18f, 0f);
                track.transform.localScale = new Vector3(0.62f, 0.68f, 5.05f);
                if (trackMat != null) track.GetComponent<Renderer>().sharedMaterial = trackMat;
            }

            // 12 animated road wheels (6 per side)
            var wheelTransforms = new Transform[TrackedVehicleProfile.TotalWheelCount];
            for (int side = 0; side < 2; side++)
            {
                float wx = side == 0 ? -1.40f : 1.40f;
                for (int w = 0; w < TrackedVehicleProfile.WheelsPerSideConstant; w++)
                {
                    int idx = side * TrackedVehicleProfile.WheelsPerSideConstant + w;
                    float wz = Mathf.Lerp(2.30f, -2.30f, w / 5f);
                    var wheelPivot = new GameObject($"Wheel_{(side == 0 ? "L" : "R")}_{w}").transform;
                    // Parent wheels to visualHull so they stay aligned inside the tracks on pitches/rolls.
                    wheelPivot.SetParent(visualHull, false);
                    wheelPivot.localPosition = new Vector3(wx, -0.13f, wz);

                    var wheelMesh = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                    wheelMesh.name = "WheelCylinder";
                    wheelMesh.layer = PlayerLayerIndex;
                    Object.DestroyImmediate(wheelMesh.GetComponent<Collider>());
                    wheelMesh.transform.SetParent(wheelPivot, false);
                    wheelMesh.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                    wheelMesh.transform.localScale = new Vector3(0.66f, 0.30f, 0.66f);
                    if (concreteMat != null) wheelMesh.GetComponent<Renderer>().sharedMaterial = concreteMat;

                    wheelTransforms[idx] = wheelPivot;
                }
            }

            var camTarget = new GameObject("CameraTarget").transform;
            camTarget.SetParent(null, false);

            var adapter = tankRoot.AddComponent<TrackedVehicleAdapter>();
            adapter.Configure(
                inputReader,
                terrain,
                visualHull,
                camTarget,
                wheelTransforms,
                (1 << TerrainLayerIndex) | (1 << EnvLayerIndex),
                1 << EnvLayerIndex,
                new Vector3(0f, 0f, -180f),
                0f,
                enableInput: true,
                vehicleId: 1);

            // Camera (single AudioListener)
            var camGo = new GameObject("Main Camera");
            camGo.tag = "MainCamera";
            camGo.AddComponent<Camera>();
            camGo.AddComponent<AudioListener>();
            var orbit = camGo.AddComponent<ThirdPersonOrbitCamera>();
            orbit.Configure(camTarget, inputReader, shouldManageCursor: true);
            // Single lightweight follow filter over the tick-interpolated CameraTarget (eliminates stacked double-SmoothDamp lag).
            orbit.SetFollowSmoothTime(0.025f);
            orbit.ConfigureCollisionAvoidance(true, (1 << TerrainLayerIndex) | (1 << EnvLayerIndex), tankRoot.transform, 0.35f, 0.25f, 1.5f, 0.12f);
            orbit.ConfigureTerrainAndBounds(terrain, clampBounds: true, new Vector2(-250f, -250f), new Vector2(250f, 250f), 1.0f, 0.6f, 0.5f);

            // Minimal telemetry HUD + 12 suspension bars
            var hudCanvasGo = new GameObject("TelemetryCanvas");
            var canvas = hudCanvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            hudCanvasGo.AddComponent<CanvasScaler>();
            var panelGo = new GameObject("TelemetryPanel");
            panelGo.transform.SetParent(hudCanvasGo.transform, false);
            var panelRect = panelGo.AddComponent<RectTransform>();
            panelRect.anchorMin = new Vector2(0f, 1f);
            panelRect.anchorMax = new Vector2(0f, 1f);
            panelRect.pivot = new Vector2(0f, 1f);
            panelRect.anchoredPosition = new Vector2(14f, -14f);
            panelRect.sizeDelta = new Vector2(440f, 228f);
            var panelBg = panelGo.AddComponent<Image>();
            panelBg.color = new Color(0.08f, 0.10f, 0.12f, 0.78f);

            var textGo = new GameObject("TelemetryText");
            textGo.transform.SetParent(panelGo.transform, false);
            var textRect = textGo.AddComponent<RectTransform>();
            textRect.anchorMin = new Vector2(0f, 0.30f);
            textRect.anchorMax = new Vector2(1f, 1f);
            textRect.offsetMin = new Vector2(12f, 6f);
            textRect.offsetMax = new Vector2(-12f, -10f);
            var txt = textGo.AddComponent<Text>();
            txt.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            txt.fontSize = 13;
            txt.color = new Color(0.92f, 0.94f, 0.96f);

            var bars = new Image[TrackedVehicleProfile.TotalWheelCount];
            for (int i = 0; i < TrackedVehicleProfile.TotalWheelCount; i++)
            {
                var barGo = new GameObject($"SuspBar_{i}");
                barGo.transform.SetParent(panelGo.transform, false);
                var br = barGo.AddComponent<RectTransform>();
                br.anchorMin = new Vector2(0f, 0f);
                br.anchorMax = new Vector2(0f, 0f);
                br.pivot = new Vector2(0.5f, 0f);
                float gap = i >= 6 ? 18f : 0f;
                br.anchoredPosition = new Vector2(24f + i * 26f + gap, 10f);
                br.sizeDelta = new Vector2(18f, 46f);
                var img = barGo.AddComponent<Image>();
                img.color = new Color(0.3f, 0.7f, 0.35f);
                bars[i] = img;
            }

            var hud = hudCanvasGo.AddComponent<TrackedTelemetryHud>();
            hud.Configure(adapter, txt, bars);

            // Opt-in benchmark runner
            var benchGo = new GameObject("TrackedBenchmarkRunner");
            var bench = benchGo.AddComponent<TrackedVehicleBenchmarkRunner>();
            bench.Configure(adapter);

            EditorSceneManager.SaveScene(scene, ScenePath);
            Debug.Log($"[IronFrontier.IF006] Saved scene: {ScenePath}");
            return true;
        }

        private static bool EnsureBuildSettings()
        {
            var list = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].path == ScenePath)
                {
                    if (!list[i].enabled)
                    {
                        list[i].enabled = true;
                        EditorBuildSettings.scenes = list.ToArray();
                        return true;
                    }
                    return false;
                }
            }

            list.Add(new EditorBuildSettingsScene(ScenePath, true));
            EditorBuildSettings.scenes = list.ToArray();
            Debug.Log($"[IronFrontier.IF006] Added {ScenePath} at Build Settings index {list.Count - 1}.");
            return true;
        }

        private static void CreateMarkerPost(string name, Vector3 pos, Vector3 scale, Material mat, Transform parent, int layer)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.layer = layer;
            // Upright roadside lane/braking posts are solid static obstacles on Environment layer (9).
            var col = go.GetComponent<BoxCollider>();
            if (col != null) col.isTrigger = false;
            go.transform.SetParent(parent, false);
            go.transform.position = pos + Vector3.up * (scale.y * 0.5f);
            go.transform.localScale = scale;
            if (mat != null) go.GetComponent<Renderer>().sharedMaterial = mat;
        }

        private static void CreateRingMarkers(string name, Vector3 center, float radius, int count, Material mat, Transform parent)
        {
            // Flat ground-painted turning-radius reference rings are intentionally decorative (no collider).
            var root = new GameObject(name).transform;
            root.SetParent(parent, false);
            for (int i = 0; i < count; i++)
            {
                float a = (i / (float)count) * Mathf.PI * 2f;
                Vector3 p = center + new Vector3(Mathf.Cos(a) * radius, 0f, Mathf.Sin(a) * radius);
                var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Object.DestroyImmediate(go.GetComponent<Collider>());
                go.transform.SetParent(root, false);
                go.transform.position = p;
                go.transform.localScale = new Vector3(0.45f, 0.12f, 0.45f);
                if (mat != null) go.GetComponent<Renderer>().sharedMaterial = mat;
            }
        }

        private static void CreateObstacleBlock(string name, Vector3 pos, Vector3 scale, Material mat, Transform parent)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.layer = EnvLayerIndex;
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            go.transform.localScale = scale;
            if (mat != null) go.GetComponent<Renderer>().sharedMaterial = mat;
        }
    }
}
