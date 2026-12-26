using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using IronFrontier.Input;
using IronFrontier.Presentation;
using IronFrontier.Simulation;
using IronFrontier.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace IronFrontier.Editor
{
    /// <summary>
    /// Idempotent Editor generator for IF-007 / v0.12 standalone offline TrackedAimTest.unity
    /// (Build Settings index 6). Reuses VehicleDynamicsTerrainData.asset and arena layout while
    /// preserving VehicleDynamicsTest.unity [4] untouched as the v0.10 regression reference.
    /// </summary>
    public static class TrackedAimTestSetup
    {
        public const string ScenePath = "Assets/IronFrontier/Scenes/TrackedAimTest.unity";
        private const string TerrainDataPath = VehicleDynamicsTestSetup.TerrainDataPath;
        private const string TerrainMatPath = VehicleDynamicsTestSetup.GroundMatPath;
        private const string ConcreteMatPath = VehicleDynamicsTestSetup.ConcreteMatPath;
        private const string HullMatPath = VehicleDynamicsTestSetup.HullMatPath;
        private const string TrackMatPath = VehicleDynamicsTestSetup.TrackMatPath;
        private const string MarkerMatPath = VehicleDynamicsTestSetup.MarkerMatPath;
        private const string SkyboxMatPath = "Assets/IronFrontier/Settings/EnvironmentMaterials/EnvSkybox.mat";
        private const string InputActionsPath = VehicleDynamicsTestSetup.InputActionsPath;

        private const int TerrainLayerIndex = 8;
        private const int EnvLayerIndex = 9;
        private const int PlayerLayerIndex = 10;

        [MenuItem("IronFrontier/Vehicles/Configure Tracked Aim Test (IF-007)")]
        public static void ConfigureAndVerifyMenu()
        {
            ConfigureAndVerify();
        }

        public static void ConfigureAndVerify()
        {
            bool changed = false;
            changed |= EnsureScene();
            changed |= EnsureBuildSettings();

            if (changed)
            {
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
            }

            Debug.Log($"[IronFrontier.IF007] TrackedAimTestSetup.ConfigureAndVerify complete (changed={changed}).");
        }

        private static bool EnsureScene()
        {
            if (File.Exists(ToFullPath(ScenePath)))
            {
                Debug.Log("[IronFrontier.IF007] TrackedAimTest scene already valid.");
                return false;
            }

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            TerrainData terrainData = AssetDatabase.LoadAssetAtPath<TerrainData>(TerrainDataPath);
            Material terrainMat = AssetDatabase.LoadAssetAtPath<Material>(TerrainMatPath);
            Material concreteMat = AssetDatabase.LoadAssetAtPath<Material>(ConcreteMatPath);
            Material hullMat = AssetDatabase.LoadAssetAtPath<Material>(HullMatPath);
            Material trackMat = AssetDatabase.LoadAssetAtPath<Material>(TrackMatPath);
            Material markerMat = AssetDatabase.LoadAssetAtPath<Material>(MarkerMatPath);
            Material skyboxMat = AssetDatabase.LoadAssetAtPath<Material>(SkyboxMatPath);
            InputActionAsset inputAsset = AssetDatabase.LoadAssetAtPath<InputActionAsset>(InputActionsPath);

            var lightGo = new GameObject("Directional Light");
            lightGo.transform.rotation = Quaternion.Euler(48f, -32f, 0f);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.15f;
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
            terrainGo.name = "VehicleTestTerrain";
            terrainGo.layer = TerrainLayerIndex;
            terrainGo.transform.position = new Vector3(-256f, 0f, -256f);
            var terrain = terrainGo.GetComponent<Terrain>();
            if (terrainMat != null) terrain.materialTemplate = terrainMat;

            var markersRoot = new GameObject("ArenaMarkers");
            for (int z = -200; z <= 200; z += 25)
            {
                CreateSolidPost($"LaneMarker_{z}", new Vector3(-13f, 0f, z), new Vector3(0.5f, 2.5f, 0.5f), markerMat, markersRoot.transform);
                CreateSolidPost($"LaneMarkerR_{z}", new Vector3(13f, 0f, z), new Vector3(0.5f, 2.5f, 0.5f), markerMat, markersRoot.transform);
            }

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

            var obsRoot = new GameObject("StaticObstacles");
            CreateObstacleBlock("CoverBlock_A", new Vector3(-28f, 1.2f, 20f), new Vector3(5f, 2.4f, 2.2f), concreteMat, obsRoot.transform);
            CreateObstacleBlock("CoverBlock_B", new Vector3(26f, 1.2f, -65f), new Vector3(6f, 2.4f, 2.5f), concreteMat, obsRoot.transform);
            CreateObstacleBlock("WallTarget", new Vector3(-50f, 1.5f, 60f), new Vector3(12f, 3f, 2f), concreteMat, obsRoot.transform);
            CreateObstacleBlock("AimReferenceBlock_Close", new Vector3(8f, 2.0f, -162f), new Vector3(3.5f, 4.0f, 2.0f), concreteMat, obsRoot.transform);

            var inputGo = new GameObject("InputController");
            var inputReader = inputGo.AddComponent<PlayerInputReader>();
            inputReader.ConfigureAsset(inputAsset);

            // Articulated primitive tracked vehicle rig
            var tankRoot = new GameObject("TrackedTankRoot");
            tankRoot.layer = PlayerLayerIndex;

            var visualHull = new GameObject("VisualHull").transform;
            visualHull.SetParent(tankRoot.transform, false);

            TrackedNetworkTestSetup.CreateNoColPrimitive("HullMesh", PrimitiveType.Cube, visualHull,
                new Vector3(0f, 0.25f, 0f), Vector3.zero, new Vector3(2.40f, 1.05f, 4.90f), hullMat, PlayerLayerIndex);
            TrackedNetworkTestSetup.CreateNoColPrimitive("Track_L", PrimitiveType.Cube, visualHull,
                new Vector3(-1.40f, -0.18f, 0f), Vector3.zero, new Vector3(0.62f, 0.68f, 5.05f), trackMat, PlayerLayerIndex);
            TrackedNetworkTestSetup.CreateNoColPrimitive("Track_R", PrimitiveType.Cube, visualHull,
                new Vector3(1.40f, -0.18f, 0f), Vector3.zero, new Vector3(0.62f, 0.68f, 5.05f), trackMat, PlayerLayerIndex);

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
                    TrackedNetworkTestSetup.CreateNoColPrimitive("WheelCylinder", PrimitiveType.Cylinder, wheelPivot,
                        Vector3.zero, new Vector3(0f, 0f, 90f), new Vector3(0.66f, 0.30f, 0.66f), concreteMat, PlayerLayerIndex);
                    wheelTransforms[idx] = wheelPivot;
                }
            }

            var turretPivot = new GameObject("TurretPivot").transform;
            turretPivot.SetParent(visualHull, false);
            turretPivot.localPosition = new Vector3(0f, 1.05f, -0.10f);
            TrackedNetworkTestSetup.CreateNoColPrimitive("TurretMesh", PrimitiveType.Cube, turretPivot,
                Vector3.zero, Vector3.zero, new Vector3(1.85f, 0.65f, 2.15f), hullMat, PlayerLayerIndex);

            var barrelPivot = new GameObject("BarrelPivot").transform;
            barrelPivot.SetParent(turretPivot, false);
            barrelPivot.localPosition = new Vector3(0f, 0.05f, 0.95f);
            TrackedNetworkTestSetup.CreateNoColPrimitive("BarrelMesh", PrimitiveType.Cylinder, barrelPivot,
                new Vector3(0f, 0f, 1.45f), new Vector3(90f, 0f, 0f), new Vector3(0.16f, 1.45f, 0.16f), trackMat, PlayerLayerIndex);

            var muzzlePoint = new GameObject("MuzzlePoint").transform;
            muzzlePoint.SetParent(barrelPivot, false);
            muzzlePoint.localPosition = new Vector3(0f, 0f, 2.90f);

            var camTarget = new GameObject("CameraTarget").transform;
            camTarget.SetParent(null, false);

            var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.Skybox;
            cam.fieldOfView = 60f;
            cam.farClipPlane = 450f;
            camGo.AddComponent<AudioListener>();
            camGo.AddComponent<UniversalAdditionalCameraData>();
            var aimCam = camGo.AddComponent<TrackedAimCameraController>();

            var adapter = tankRoot.AddComponent<TrackedArticulatedVehicleAdapter>();
            adapter.Configure(
                inputReader,
                aimCam,
                terrain,
                visualHull,
                turretPivot,
                barrelPivot,
                muzzlePoint,
                camTarget,
                wheelTransforms,
                (1 << TerrainLayerIndex) | (1 << EnvLayerIndex),
                1 << EnvLayerIndex,
                new Vector3(0f, 0f, -180f),
                0f,
                enableInput: true);

            aimCam.Configure(
                camTarget,
                turretPivot,
                inputReader,
                tankRoot.transform,
                terrain,
                (1 << TerrainLayerIndex) | (1 << EnvLayerIndex),
                (1 << TerrainLayerIndex) | (1 << EnvLayerIndex) | (1 << PlayerLayerIndex),
                new Vector2(-250f, -250f),
                new Vector2(250f, 250f),
                shouldManageCursor: true);

            TrackedAimHud hud = TrackedNetworkTestSetup.CreateAimHud(aimCam);
            var hudSo = new SerializedObject(hud);
            hudSo.FindProperty("offlineVehicle").objectReferenceValue = adapter;
            hudSo.ApplyModifiedPropertiesWithoutUndo();

            EditorSceneManager.SaveScene(scene, ScenePath);
            Debug.Log($"[IronFrontier.IF007] Saved {ScenePath}.");
            return true;
        }

        private static bool EnsureBuildSettings()
        {
            var list = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            if (list.Any(s => string.Equals(s.path, ScenePath, StringComparison.Ordinal)))
            {
                return false;
            }
            list.Add(new EditorBuildSettingsScene(ScenePath, true));
            EditorBuildSettings.scenes = list.ToArray();
            Debug.Log($"[IronFrontier.IF007] Added {ScenePath} at Build Settings index {list.Count - 1}.");
            return true;
        }

        private static void CreateSolidPost(string name, Vector3 pos, Vector3 scale, Material mat, Transform parent)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.layer = EnvLayerIndex;
            go.transform.SetParent(parent, false);
            go.transform.position = pos + Vector3.up * (scale.y * 0.5f);
            go.transform.localScale = scale;
            if (mat != null) go.GetComponent<Renderer>().sharedMaterial = mat;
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

        private static string ToFullPath(string assetRelativePath)
        {
            string projectRoot = Path.GetDirectoryName(Application.dataPath) ?? ".";
            return Path.Combine(projectRoot, assetRelativePath.Replace('/', Path.DirectorySeparatorChar));
        }
    }
}
