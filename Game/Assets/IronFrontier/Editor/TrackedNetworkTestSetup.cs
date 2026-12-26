using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using IronFrontier.Input;
using IronFrontier.Networking;
using IronFrontier.Presentation;
using IronFrontier.Simulation;
using IronFrontier.UI;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace IronFrontier.Editor
{
    /// <summary>
    /// Idempotent Editor generator for IF-007 / v0.12 TrackedNetworkTest.unity (Build Settings index 5).
    /// Preserves Bootstrap [0], FoundationTest [1], EnvironmentTest [2], legacy NetworkTest [3], and
    /// VehicleDynamicsTest [4] completely untouched. Builds TrackedNetworkPlaceholderTank.prefab and
    /// TrackedNetTerrainData.asset with a flat central collision pad plus a gentle 10 deg stabilization ridge.
    /// </summary>
    public static class TrackedNetworkTestSetup
    {
        public const string BootstrapScenePath = "Assets/IronFrontier/Scenes/Bootstrap.unity";
        public const string FoundationTestScenePath = "Assets/IronFrontier/Scenes/FoundationTest.unity";
        public const string EnvironmentTestScenePath = "Assets/IronFrontier/Scenes/EnvironmentTest.unity";
        public const string NetworkTestScenePath = "Assets/IronFrontier/Scenes/NetworkTest.unity";
        public const string VehicleDynamicsTestScenePath = "Assets/IronFrontier/Scenes/VehicleDynamicsTest.unity";
        public const string TrackedNetworkTestScenePath = "Assets/IronFrontier/Scenes/TrackedNetworkTest.unity";

        public const string PrefabPath = "Assets/IronFrontier/Prefabs/TrackedNetworkPlaceholderTank.prefab";
        public const string TerrainDataPath = "Assets/IronFrontier/Settings/Environment/TrackedNetTerrainData.asset";
        private const string TerrainMatPath = "Assets/IronFrontier/Settings/EnvironmentMaterials/EnvTerrain.mat";
        private const string ConcreteMatPath = "Assets/IronFrontier/Settings/EnvironmentMaterials/EnvConcrete.mat";
        private const string SkyboxMatPath = "Assets/IronFrontier/Settings/EnvironmentMaterials/EnvSkybox.mat";
        private const string HullMatPath = "Assets/IronFrontier/Settings/PlaceholderMaterials/PlaceholderHull.mat";
        private const string TrackMatPath = "Assets/IronFrontier/Settings/PlaceholderMaterials/PlaceholderTrack.mat";
        private const string InputActionsPath = "Assets/IronFrontier/Settings/IronFrontierInput.inputactions";

        private const int TerrainLayerIndex = 8;
        private const int EnvLayerIndex = 9;
        private const int PlayerLayerIndex = 10;

        [MenuItem("IronFrontier/Networking/Configure Tracked Network Test (IF-007)")]
        public static void ConfigureAndVerifyMenu()
        {
            ConfigureAndVerify();
        }

        public static void ConfigureAndVerify()
        {
            bool changed = false;
            changed |= EnsureTerrainData();
            GameObject prefab = EnsureTrackedTankPrefab(out bool prefabChanged);
            changed |= prefabChanged;
            changed |= EnsureScene(prefab);
            changed |= EnsureBuildSettings();

            if (changed)
            {
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
            }

            Debug.Log($"[IronFrontier.IF007] TrackedNetworkTestSetup.ConfigureAndVerify complete (changed={changed}).");
        }

        private static bool EnsureTerrainData()
        {
            if (AssetDatabase.LoadAssetAtPath<TerrainData>(TerrainDataPath) != null)
            {
                Debug.Log("[IronFrontier.IF007] TrackedNetTerrainData already valid.");
                return false;
            }

            TerrainLayer grass = AssetDatabase.LoadAssetAtPath<TerrainLayer>("Assets/IronFrontier/Settings/Environment/GrassLayer.terrainlayer");
            TerrainLayer earth = AssetDatabase.LoadAssetAtPath<TerrainLayer>("Assets/IronFrontier/Settings/Environment/EarthLayer.terrainlayer");
            TerrainLayer gravel = AssetDatabase.LoadAssetAtPath<TerrainLayer>("Assets/IronFrontier/Settings/Environment/GravelRoadLayer.terrainlayer");

            var data = new TerrainData
            {
                heightmapResolution = 129,
                alphamapResolution = 128,
                baseMapResolution = 128,
                size = new Vector3(160f, 16f, 160f)
            };
            AssetDatabase.CreateAsset(data, TerrainDataPath);

            int hmRes = data.heightmapResolution;
            var heights = new float[hmRes, hmRes];
            for (int iz = 0; iz < hmRes; iz++)
            {
                float wz = (iz / (float)(hmRes - 1)) * 160f - 80f;
                for (int ix = 0; ix < hmRes; ix++)
                {
                    float wx = (ix / (float)(hmRes - 1)) * 160f - 80f;
                    float h = 0f;
                    // Flat central pad [-30..+30] for clean spawns & 3-way collision; gentle 10 deg stabilization ridge north (z = +30..+56).
                    if (wz > 30f && wz < 56f && Mathf.Abs(wx) < 42f)
                    {
                        float sideFade = Mathf.Clamp01((42f - Mathf.Abs(wx)) / 8f);
                        float t = (wz - 30f) / 13f;
                        float ridge = t <= 1f ? t : 2f - t;
                        h = ridge * 2.25f * sideFade; // ~10 deg ramp
                    }
                    // Gentle uneven side roll mounds (east/west outer flanks)
                    if (Mathf.Abs(wx) > 36f && Mathf.Abs(wx) < 62f && wz > -40f && wz < 25f)
                    {
                        float wave = 0.22f * Mathf.Sin(wz * 0.35f) + 0.14f * Mathf.Cos(wx * 0.4f);
                        h = Mathf.Max(h, (0.28f + wave) * Mathf.Clamp01((Mathf.Abs(wx) - 36f) / 6f));
                    }
                    heights[iz, ix] = Mathf.Clamp01(h / 16f);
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
                    float wz = (iz / (float)(ah - 1)) * 160f - 80f;
                    for (int ix = 0; ix < aw; ix++)
                    {
                        float wx = (ix / (float)(aw - 1)) * 160f - 80f;
                        if (Mathf.Abs(wx) <= 28f && Mathf.Abs(wz) <= 28f) alpha[iz, ix, 2] = 1f; // central gravel
                        else if (wz >= 28f && wz <= 58f && Mathf.Abs(wx) <= 44f) alpha[iz, ix, 1] = 1f; // earth ridge
                        else alpha[iz, ix, 0] = 1f; // grass flanks
                    }
                }
                data.SetAlphamaps(0, 0, alpha);
            }

            EditorUtility.SetDirty(data);
            return true;
        }

        private static GameObject EnsureTrackedTankPrefab(out bool changed)
        {
            GameObject existing = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (existing != null &&
                existing.GetComponent<NetworkObject>() != null &&
                existing.GetComponent<TrackedNetworkVehicleAuthority>() != null)
            {
                changed = false;
                Debug.Log("[IronFrontier.IF007] TrackedNetworkPlaceholderTank prefab already valid.");
                return existing;
            }

            Material hullMat = AssetDatabase.LoadAssetAtPath<Material>(HullMatPath);
            Material trackMat = AssetDatabase.LoadAssetAtPath<Material>(TrackMatPath);
            Material concreteMat = AssetDatabase.LoadAssetAtPath<Material>(ConcreteMatPath);

            var root = new GameObject("TrackedNetworkPlaceholderTank");
            try
            {
                var tintRenderers = new List<Renderer>(4);

                var visualHull = new GameObject("VisualHull").transform;
                visualHull.SetParent(root.transform, false);

                GameObject hullMesh = CreateNoColPrimitive("HullMesh", PrimitiveType.Cube, visualHull,
                    new Vector3(0f, 0.25f, 0f), Vector3.zero, new Vector3(2.40f, 1.05f, 4.90f), hullMat, PlayerLayerIndex);
                tintRenderers.Add(hullMesh.GetComponent<Renderer>());

                // Track bands
                CreateNoColPrimitive("Track_L", PrimitiveType.Cube, visualHull,
                    new Vector3(-1.40f, -0.18f, 0f), Vector3.zero, new Vector3(0.62f, 0.68f, 5.05f), trackMat, PlayerLayerIndex);
                CreateNoColPrimitive("Track_R", PrimitiveType.Cube, visualHull,
                    new Vector3(1.40f, -0.18f, 0f), Vector3.zero, new Vector3(0.62f, 0.68f, 5.05f), trackMat, PlayerLayerIndex);

                // 12 road wheels (6 per side)
                var wheelTransforms = new Transform[TrackedVehicleProfile.TotalWheelCount];
                for (int side = 0; side < 2; side++)
                {
                    float wx = side == 0 ? -1.40f : 1.40f;
                    for (int w = 0; w < TrackedVehicleProfile.WheelsPerSideConstant; w++)
                    {
                        int idx = side * TrackedVehicleProfile.WheelsPerSideConstant + w;
                        float wz = Mathf.Lerp(2.30f, -2.30f, w / 5f);
                        var wheelPivot = new GameObject($"Wheel_{(side == 0 ? "L" : "R")}_{w}").transform;
                        wheelPivot.SetParent(visualHull, false);
                        wheelPivot.localPosition = new Vector3(wx, -0.13f, wz);
                        CreateNoColPrimitive("WheelCylinder", PrimitiveType.Cylinder, wheelPivot,
                            Vector3.zero, new Vector3(0f, 0f, 90f), new Vector3(0.66f, 0.30f, 0.66f), concreteMat, PlayerLayerIndex);
                        wheelTransforms[idx] = wheelPivot;
                    }
                }

                // Articulated TurretPivot -> BarrelPivot -> read-only MuzzlePoint
                var turretPivot = new GameObject("TurretPivot").transform;
                turretPivot.SetParent(visualHull, false);
                turretPivot.localPosition = new Vector3(0f, 1.05f, -0.10f);
                GameObject turretMesh = CreateNoColPrimitive("TurretMesh", PrimitiveType.Cube, turretPivot,
                    Vector3.zero, Vector3.zero, new Vector3(1.85f, 0.65f, 2.15f), hullMat, PlayerLayerIndex);
                tintRenderers.Add(turretMesh.GetComponent<Renderer>());

                var barrelPivot = new GameObject("BarrelPivot").transform;
                barrelPivot.SetParent(turretPivot, false);
                barrelPivot.localPosition = new Vector3(0f, 0.05f, 0.95f);
                CreateNoColPrimitive("BarrelMesh", PrimitiveType.Cylinder, barrelPivot,
                    new Vector3(0f, 0f, 1.45f), new Vector3(90f, 0f, 0f), new Vector3(0.16f, 1.45f, 0.16f), trackMat, PlayerLayerIndex);

                var muzzlePoint = new GameObject("MuzzlePoint").transform;
                muzzlePoint.SetParent(barrelPivot, false);
                muzzlePoint.localPosition = new Vector3(0f, 0f, 2.90f);
                muzzlePoint.localRotation = Quaternion.identity;

                // CameraTarget stays a child updated cleanly to interpolated root + 1.15m.
                var cameraTarget = new GameObject("CameraTarget").transform;
                cameraTarget.SetParent(root.transform, false);
                cameraTarget.localPosition = new Vector3(0f, 1.15f, 0f);

                SetLayerRecursive(root, PlayerLayerIndex);

                root.AddComponent<NetworkObject>();
                var authority = root.AddComponent<TrackedNetworkVehicleAuthority>();
                authority.ConfigurePrefabReferences(
                    visualHull,
                    turretPivot,
                    barrelPivot,
                    muzzlePoint,
                    cameraTarget,
                    wheelTransforms,
                    tintRenderers.ToArray(),
                    (1 << TerrainLayerIndex) | (1 << EnvLayerIndex),
                    1 << EnvLayerIndex);

                GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
                changed = true;
                Debug.Log($"[IronFrontier.IF007] Saved {PrefabPath}.");
                return saved;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private static bool EnsureScene(GameObject playerPrefab)
        {
            if (File.Exists(ToFullPath(TrackedNetworkTestScenePath)))
            {
                Debug.Log("[IronFrontier.IF007] TrackedNetworkTest scene already valid.");
                return false;
            }

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Material terrainMat = AssetDatabase.LoadAssetAtPath<Material>(TerrainMatPath);
            Material concreteMat = AssetDatabase.LoadAssetAtPath<Material>(ConcreteMatPath);
            Material skyboxMat = AssetDatabase.LoadAssetAtPath<Material>(SkyboxMatPath);
            TerrainData terrainData = AssetDatabase.LoadAssetAtPath<TerrainData>(TerrainDataPath);
            InputActionAsset inputAsset = AssetDatabase.LoadAssetAtPath<InputActionAsset>(InputActionsPath);

            var lightGo = new GameObject("Directional Light");
            lightGo.transform.rotation = Quaternion.Euler(46f, -32f, 0f);
            Light light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = new Color(1.0f, 0.96f, 0.90f);
            light.intensity = 1.2f;
            light.shadows = LightShadows.Soft;

            if (skyboxMat != null)
            {
                RenderSettings.skybox = skyboxMat;
                RenderSettings.ambientMode = AmbientMode.Trilight;
                RenderSettings.ambientSkyColor = new Color(0.55f, 0.62f, 0.72f);
                RenderSettings.ambientEquatorColor = new Color(0.42f, 0.44f, 0.40f);
                RenderSettings.ambientGroundColor = new Color(0.24f, 0.22f, 0.19f);
            }

            var terrainGo = Terrain.CreateTerrainGameObject(terrainData);
            terrainGo.name = "TrackedNetTerrain";
            terrainGo.layer = TerrainLayerIndex;
            terrainGo.transform.position = new Vector3(-80f, 0f, -80f);
            var terrain = terrainGo.GetComponent<Terrain>();
            if (terrainMat != null) terrain.materialTemplate = terrainMat;

            var obsRoot = new GameObject("ArenaObstacles");
            obsRoot.layer = EnvLayerIndex;
            CreateColliderBox("CoverBlock_West", obsRoot.transform, new Vector3(-24f, 1.5f, 18f), new Vector3(5f, 3f, 2.5f), concreteMat, EnvLayerIndex);
            CreateColliderBox("CoverBlock_East", obsRoot.transform, new Vector3(24f, 1.5f, -22f), new Vector3(5f, 3f, 2.5f), concreteMat, EnvLayerIndex);
            CreateColliderBox("WallWest", obsRoot.transform, new Vector3(-75f, 2f, 0f), new Vector3(2f, 4f, 152f), concreteMat, EnvLayerIndex);
            CreateColliderBox("WallEast", obsRoot.transform, new Vector3(75f, 2f, 0f), new Vector3(2f, 4f, 152f), concreteMat, EnvLayerIndex);
            CreateColliderBox("WallSouth", obsRoot.transform, new Vector3(0f, 2f, -75f), new Vector3(152f, 4f, 2f), concreteMat, EnvLayerIndex);
            CreateColliderBox("WallNorth", obsRoot.transform, new Vector3(0f, 2f, 75f), new Vector3(152f, 4f, 2f), concreteMat, EnvLayerIndex);

            var inputGo = new GameObject("InputController");
            var inputReader = inputGo.AddComponent<PlayerInputReader>();
            inputReader.ConfigureAsset(inputAsset);

            var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
            camGo.transform.position = new Vector3(0f, 14f, -28f);
            camGo.transform.rotation = Quaternion.Euler(26f, 0f, 0f);
            Camera cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.Skybox;
            cam.fieldOfView = 60f;
            cam.farClipPlane = 300f;
            camGo.AddComponent<AudioListener>();
            camGo.AddComponent<UniversalAdditionalCameraData>();

            var aimCam = camGo.AddComponent<TrackedAimCameraController>();
            aimCam.Configure(
                null,
                null,
                inputReader,
                null,
                terrain,
                (1 << TerrainLayerIndex) | (1 << EnvLayerIndex),
                (1 << TerrainLayerIndex) | (1 << EnvLayerIndex) | (1 << PlayerLayerIndex),
                new Vector2(-74f, -74f),
                new Vector2(74f, 74f),
                shouldManageCursor: true);

            var esGo = new GameObject("EventSystem");
            esGo.AddComponent<EventSystem>();
            esGo.AddComponent<InputSystemUIInputModule>();

            TrackedAimHud aimHud = CreateAimHud(aimCam);

            var netGo = new GameObject("TrackedNetworkSession");
            var transport = netGo.AddComponent<UnityTransport>();
            transport.SetConnectionData(true, TrackedNetworkSessionController.LoopbackAddress, TrackedNetworkSessionController.DefaultPort, TrackedNetworkSessionController.LoopbackAddress);

            var nm = netGo.AddComponent<NetworkManager>();
            nm.NetworkConfig = new NetworkConfig
            {
                NetworkTransport = transport,
                PlayerPrefab = playerPrefab,
                TickRate = 60,
                ConnectionApproval = true,
                ForceSamePrefabs = false
            };
            nm.NetworkConfig.Prefabs.Add(new NetworkPrefab { Prefab = playerPrefab });
            nm.RunInBackground = true;

            var session = netGo.AddComponent<TrackedNetworkSessionController>();
            session.Configure(nm, transport, aimCam, inputReader, TrackedNetworkSessionController.DefaultPort, 3);

            CreateNetworkStatusHud(session, aimHud, aimCam);

            EditorSceneManager.SaveScene(scene, TrackedNetworkTestScenePath);
            Debug.Log($"[IronFrontier.IF007] Saved {TrackedNetworkTestScenePath}.");
            return true;
        }

        internal static TrackedAimHud CreateAimHud(TrackedAimCameraController aimCam)
        {
            var canvasGo = new GameObject("TrackedAimHud");
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 50;
            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280f, 720f);
            scaler.matchWidthOrHeight = 0.5f;

            // Desired aim crosshair (centered)
            var desiredGo = new GameObject("DesiredReticle");
            desiredGo.transform.SetParent(canvasGo.transform, false);
            var desiredRect = desiredGo.AddComponent<RectTransform>();
            desiredRect.anchorMin = new Vector2(0.5f, 0.5f);
            desiredRect.anchorMax = new Vector2(0.5f, 0.5f);
            desiredRect.pivot = new Vector2(0.5f, 0.5f);
            desiredRect.sizeDelta = new Vector2(24f, 24f);
            var dH = new GameObject("H").AddComponent<Image>();
            dH.transform.SetParent(desiredGo.transform, false);
            dH.color = new Color(0.95f, 0.95f, 0.95f, 0.85f);
            dH.rectTransform.sizeDelta = new Vector2(22f, 2f);
            var dV = new GameObject("V").AddComponent<Image>();
            dV.transform.SetParent(desiredGo.transform, false);
            dV.color = new Color(0.95f, 0.95f, 0.95f, 0.85f);
            dV.rectTransform.sizeDelta = new Vector2(2f, 22f);

            // Actual barrel alignment ring
            var barrelGo = new GameObject("BarrelReticle");
            barrelGo.transform.SetParent(canvasGo.transform, false);
            var barrelRect = barrelGo.AddComponent<RectTransform>();
            barrelRect.anchorMin = new Vector2(0.5f, 0.5f);
            barrelRect.anchorMax = new Vector2(0.5f, 0.5f);
            barrelRect.pivot = new Vector2(0.5f, 0.5f);
            barrelRect.sizeDelta = new Vector2(18f, 18f);
            var barrelImg = barrelGo.AddComponent<Image>();
            barrelImg.color = new Color(0.95f, 0.95f, 0.95f, 0.85f);

            // Bottom-left telemetry panel
            var panelGo = new GameObject("AimTelemetryPanel");
            panelGo.transform.SetParent(canvasGo.transform, false);
            var panelRect = panelGo.AddComponent<RectTransform>();
            panelRect.anchorMin = new Vector2(0f, 0f);
            panelRect.anchorMax = new Vector2(0f, 0f);
            panelRect.pivot = new Vector2(0f, 0f);
            panelRect.anchoredPosition = new Vector2(14f, 14f);
            panelRect.sizeDelta = new Vector2(465f, 166f);
            var panelBg = panelGo.AddComponent<Image>();
            panelBg.color = new Color(0.06f, 0.08f, 0.10f, 0.78f);

            var textGo = new GameObject("AimStatusText");
            textGo.transform.SetParent(panelGo.transform, false);
            var textRect = textGo.AddComponent<RectTransform>();
            textRect.anchorMin = new Vector2(0f, 0.28f);
            textRect.anchorMax = new Vector2(1f, 1f);
            textRect.offsetMin = new Vector2(10f, 4f);
            textRect.offsetMax = new Vector2(-10f, -6f);
            var txt = textGo.AddComponent<Text>();
            txt.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            txt.fontSize = 12;
            txt.color = new Color(0.92f, 0.94f, 0.96f);

            var bars = new Image[TrackedVehicleProfile.TotalWheelCount];
            for (int i = 0; i < TrackedVehicleProfile.TotalWheelCount; i++)
            {
                var barGo = new GameObject($"SuspBar_{i}");
                barGo.transform.SetParent(panelGo.transform, false);
                var br = barGo.AddComponent<RectTransform>();
                br.anchorMin = Vector2.zero;
                br.anchorMax = Vector2.zero;
                br.pivot = new Vector2(0.5f, 0f);
                float gap = i >= 6 ? 18f : 0f;
                br.anchoredPosition = new Vector2(22f + i * 24f + gap, 8f);
                br.sizeDelta = new Vector2(16f, 34f);
                var img = barGo.AddComponent<Image>();
                img.color = new Color(0.3f, 0.7f, 0.35f);
                bars[i] = img;
            }

            var hud = canvasGo.AddComponent<TrackedAimHud>();
            hud.Configure(null, aimCam, desiredRect, barrelRect, barrelImg, txt, bars);
            return hud;
        }

        private static void CreateNetworkStatusHud(TrackedNetworkSessionController session, TrackedAimHud aimHud, TrackedAimCameraController aimCam)
        {
            var canvasGo = new GameObject("TrackedNetworkStatusHud");
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 100;
            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280f, 720f);
            scaler.matchWidthOrHeight = 0.5f;
            canvasGo.AddComponent<GraphicRaycaster>();

            var panelGo = new GameObject("StatusPanel");
            panelGo.transform.SetParent(canvasGo.transform, false);
            var bg = panelGo.AddComponent<Image>();
            bg.color = new Color(0.05f, 0.06f, 0.08f, 0.80f);
            var rect = panelGo.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(14f, -14f);

            var layout = panelGo.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(14, 14, 12, 12);
            layout.spacing = 8f;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;

            var fitter = panelGo.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var textGo = new GameObject("StatusText");
            textGo.transform.SetParent(panelGo.transform, false);
            var statusText = textGo.AddComponent<Text>();
            statusText.font = font;
            statusText.fontSize = 14;
            statusText.color = new Color(0.92f, 0.94f, 0.92f, 1f);
            statusText.horizontalOverflow = HorizontalWrapMode.Overflow;
            statusText.verticalOverflow = VerticalWrapMode.Overflow;
            var le = textGo.AddComponent<LayoutElement>();
            le.minWidth = 380f;

            var rowGo = new GameObject("ButtonsRow");
            rowGo.transform.SetParent(panelGo.transform, false);
            var row = rowGo.AddComponent<HorizontalLayoutGroup>();
            row.spacing = 8f;
            row.childControlWidth = true;
            row.childControlHeight = true;
            row.childForceExpandWidth = true;
            row.childForceExpandHeight = false;

            Button hostBtn = CreateButton(rowGo.transform, "HostButton", "Host", font, new Color(0.24f, 0.42f, 0.24f, 1f));
            Button clientBtn = CreateButton(rowGo.transform, "ClientButton", "Client", font, new Color(0.22f, 0.34f, 0.48f, 1f));
            Button disconnectBtn = CreateButton(rowGo.transform, "DisconnectButton", "Disconnect", font, new Color(0.48f, 0.24f, 0.22f, 1f));

            var hud = canvasGo.AddComponent<TrackedNetworkStatusHud>();
            hud.Configure(session, statusText, hostBtn, clientBtn, disconnectBtn, aimHud, aimCam);
        }

        private static Button CreateButton(Transform parent, string name, string label, Font font, Color bgColor)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            img.color = bgColor;
            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            var le = go.AddComponent<LayoutElement>();
            le.minWidth = 96f;
            le.minHeight = 32f;

            var textGo = new GameObject("Label");
            textGo.transform.SetParent(go.transform, false);
            var txt = textGo.AddComponent<Text>();
            txt.font = font;
            txt.fontSize = 14;
            txt.text = label;
            txt.color = Color.white;
            txt.alignment = TextAnchor.MiddleCenter;
            var tr = textGo.GetComponent<RectTransform>();
            tr.anchorMin = Vector2.zero;
            tr.anchorMax = Vector2.one;
            tr.offsetMin = Vector2.zero;
            tr.offsetMax = Vector2.zero;
            return btn;
        }

        private static bool EnsureBuildSettings()
        {
            EditorBuildSettingsScene[] existing = EditorBuildSettings.scenes;
            var ordered = new List<EditorBuildSettingsScene>
            {
                new EditorBuildSettingsScene(BootstrapScenePath, true),
                new EditorBuildSettingsScene(FoundationTestScenePath, true),
                new EditorBuildSettingsScene(EnvironmentTestScenePath, true),
                new EditorBuildSettingsScene(NetworkTestScenePath, true),
                new EditorBuildSettingsScene(VehicleDynamicsTestScenePath, true),
                new EditorBuildSettingsScene(TrackedNetworkTestScenePath, true)
            };

            foreach (EditorBuildSettingsScene s in existing)
            {
                if (ordered.All(o => !string.Equals(o.path, s.path, StringComparison.Ordinal)))
                {
                    ordered.Add(s);
                }
            }

            bool unchanged = existing.Length == ordered.Count &&
                             existing.Zip(ordered, (a, b) => a.path == b.path && a.enabled == b.enabled).All(x => x);
            if (!unchanged)
            {
                EditorBuildSettings.scenes = ordered.ToArray();
                Debug.Log("[IronFrontier.IF007] Updated EditorBuildSettings with TrackedNetworkTest at index 5.");
                return true;
            }
            return false;
        }

        internal static GameObject CreateNoColPrimitive(
            string name,
            PrimitiveType type,
            Transform parent,
            Vector3 localPos,
            Vector3 localEuler,
            Vector3 localScale,
            Material mat,
            int layer)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.layer = layer;
            UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localEulerAngles = localEuler;
            go.transform.localScale = localScale;
            if (mat != null) go.GetComponent<Renderer>().sharedMaterial = mat;
            return go;
        }

        private static void CreateColliderBox(string name, Transform parent, Vector3 pos, Vector3 scale, Material mat, int layer)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.layer = layer;
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            go.transform.localScale = scale;
            if (mat != null) go.GetComponent<Renderer>().sharedMaterial = mat;
        }

        private static void SetLayerRecursive(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform c in go.transform) SetLayerRecursive(c.gameObject, layer);
        }

        private static string ToFullPath(string assetRelativePath)
        {
            string projectRoot = Path.GetDirectoryName(Application.dataPath) ?? ".";
            return Path.Combine(projectRoot, assetRelativePath.Replace('/', Path.DirectorySeparatorChar));
        }
    }
}
