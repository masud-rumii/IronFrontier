using System;
using System.IO;
using System.Linq;
using IronFrontier.Input;
using IronFrontier.Networking;
using IronFrontier.Presentation;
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
    /// Idempotent, non-destructive setup utility for IF-004 NetworkTest.
    /// Preserves Bootstrap (0), FoundationTest (1), and EnvironmentTest (2) untouched.
    /// Registers NetworkTest.unity at Build Settings index 3 and builds NetworkPlaceholderTank.prefab.
    /// </summary>
    public static class NetworkTestSetup
    {
        public const string BootstrapScenePath = "Assets/IronFrontier/Scenes/Bootstrap.unity";
        public const string FoundationTestScenePath = "Assets/IronFrontier/Scenes/FoundationTest.unity";
        public const string EnvironmentTestScenePath = "Assets/IronFrontier/Scenes/EnvironmentTest.unity";
        public const string NetworkTestScenePath = "Assets/IronFrontier/Scenes/NetworkTest.unity";

        public const string PrefabsFolder = "Assets/IronFrontier/Prefabs";
        public const string NetworkTankPrefabPath = PrefabsFolder + "/NetworkPlaceholderTank.prefab";
        public const string InputActionsAssetPath = "Assets/IronFrontier/Settings/IronFrontierInput.inputactions";

        private const string ConcreteMatPath = "Assets/IronFrontier/Settings/EnvironmentMaterials/EnvConcrete.mat";
        private const string SkyboxMatPath = "Assets/IronFrontier/Settings/EnvironmentMaterials/EnvSkybox.mat";
        private const string PlaceholderHullMatPath = "Assets/IronFrontier/Settings/PlaceholderMaterials/PlaceholderHull.mat";
        private const string PlaceholderTrackMatPath = "Assets/IronFrontier/Settings/PlaceholderMaterials/PlaceholderTrack.mat";
        private const string NetworkGroundMatPath = "Assets/IronFrontier/Settings/EnvironmentMaterials/EnvNetworkGround.mat";

        [MenuItem("IronFrontier/Networking/Configure Network Test (IF-004)")]
        public static void ConfigureAndVerify()
        {
            EnvironmentTestSetup.ConfigureAndVerify();
            EnsureFolder(PrefabsFolder);

            Material hullMat = AssetDatabase.LoadAssetAtPath<Material>(PlaceholderHullMatPath);
            Material trackMat = AssetDatabase.LoadAssetAtPath<Material>(PlaceholderTrackMatPath);
            Material concreteMat = AssetDatabase.LoadAssetAtPath<Material>(ConcreteMatPath);
            Material skyboxMat = AssetDatabase.LoadAssetAtPath<Material>(SkyboxMatPath);
            Material groundMat = EnsureGroundMaterial();

            InputActionAsset inputAsset = AssetDatabase.LoadAssetAtPath<InputActionAsset>(InputActionsAssetPath);
            if (inputAsset == null)
            {
                throw new FileNotFoundException($"Missing InputActionAsset at {InputActionsAssetPath}.");
            }

            GameObject playerPrefab = EnsureNetworkTankPrefab(hullMat, trackMat);
            EnsureNetworkTestScene(groundMat, concreteMat, skyboxMat, playerPrefab, inputAsset);
            EnsureBuildSettings();

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[IronFrontier.Editor] IF-004 NetworkTest configuration and verification completed.");
        }

        private static GameObject EnsureNetworkTankPrefab(Material hullMat, Material trackMat)
        {
            GameObject existing = AssetDatabase.LoadAssetAtPath<GameObject>(NetworkTankPrefabPath);
            if (existing != null &&
                existing.GetComponent<NetworkObject>() != null &&
                existing.GetComponent<NetworkVehicleAuthority>() != null)
            {
                NetworkVehicleAuthority existingAuth = existing.GetComponent<NetworkVehicleAuthority>();
                var so = new SerializedObject(existingAuth);
                SerializedProperty halfW = so.FindProperty("simulationConfig.footprintHalfWidth");
                SerializedProperty halfL = so.FindProperty("simulationConfig.footprintHalfLength");
                bool updated = false;
                if (halfW != null && !Mathf.Approximately(halfW.floatValue, 1.75f))
                {
                    halfW.floatValue = 1.75f;
                    updated = true;
                }

                if (halfL != null && !Mathf.Approximately(halfL.floatValue, 2.55f))
                {
                    halfL.floatValue = 2.55f;
                    updated = true;
                }

                if (updated)
                {
                    so.ApplyModifiedPropertiesWithoutUndo();
                    EditorUtility.SetDirty(existingAuth);
                    PrefabUtility.SavePrefabAsset(existing);
                    Debug.Log("[IronFrontier.Editor] Updated NetworkPlaceholderTank footprint to match visual tracks (1.75 x 2.55 m).");
                }
                else
                {
                    Debug.Log("[IronFrontier.Editor] NetworkPlaceholderTank prefab already valid (no changes).");
                }

                return existing;
            }

            var root = new GameObject("NetworkPlaceholderTank");
            try
            {
                root.layer = EnvironmentTestSetup.PlayerPlaceholderLayerIndex;

                var visualModel = new GameObject("VisualModel");
                visualModel.transform.SetParent(root.transform, false);

                CreatePrimitivePart("Hull", PrimitiveType.Cube, visualModel.transform,
                    new Vector3(0f, 0.75f, 0f), Vector3.zero, new Vector3(2.4f, 0.9f, 4.8f), hullMat, false);
                CreatePrimitivePart("Turret", PrimitiveType.Cube, visualModel.transform,
                    new Vector3(0f, 1.45f, -0.2f), Vector3.zero, new Vector3(1.7f, 0.65f, 2.0f), hullMat, false);
                CreatePrimitivePart("Barrel", PrimitiveType.Cylinder, visualModel.transform,
                    new Vector3(0f, 1.45f, 1.9f), new Vector3(90f, 0f, 0f), new Vector3(0.22f, 1.6f, 0.22f), trackMat, false);
                CreatePrimitivePart("LeftTrack", PrimitiveType.Cube, visualModel.transform,
                    new Vector3(-1.45f, 0.45f, 0f), Vector3.zero, new Vector3(0.55f, 0.9f, 5.1f), trackMat, false);
                CreatePrimitivePart("RightTrack", PrimitiveType.Cube, visualModel.transform,
                    new Vector3(1.45f, 0.45f, 0f), Vector3.zero, new Vector3(0.55f, 0.9f, 5.1f), trackMat, false);

                var cameraTargetGo = new GameObject("CameraTarget");
                cameraTargetGo.transform.SetParent(root.transform, false);
                cameraTargetGo.transform.localPosition = new Vector3(0f, 1.4f, 0f);

                SetLayerRecursive(root, EnvironmentTestSetup.PlayerPlaceholderLayerIndex);

                root.AddComponent<NetworkObject>();
                NetworkVehicleAuthority authority = root.AddComponent<NetworkVehicleAuthority>();
                int groundMask = (1 << EnvironmentTestSetup.TerrainLayerIndex) | (1 << EnvironmentTestSetup.EnvironmentLayerIndex);
                int obstacleMask = 1 << EnvironmentTestSetup.EnvironmentLayerIndex;
                authority.ConfigurePrefabsAndLayers(visualModel.transform, cameraTargetGo.transform, groundMask, obstacleMask);

                GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, NetworkTankPrefabPath);
                Debug.Log($"[IronFrontier.Editor] Saved NetworkPlaceholderTank prefab at {NetworkTankPrefabPath}.");
                return saved;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private static void EnsureNetworkTestScene(
            Material groundMat,
            Material concreteMat,
            Material skyboxMat,
            GameObject playerPrefab,
            InputActionAsset inputAsset)
        {
            bool sceneExists = File.Exists(ToFullPath(NetworkTestScenePath));
            Scene scene = sceneExists
                ? EditorSceneManager.OpenScene(NetworkTestScenePath, OpenSceneMode.Single)
                : EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            bool dirty = !sceneExists;

            if (FindDirectionalLight(scene) == null)
            {
                var lightGo = new GameObject("Directional Light");
                lightGo.transform.rotation = Quaternion.Euler(45f, -30f, 0f);
                Light light = lightGo.AddComponent<Light>();
                light.type = LightType.Directional;
                light.color = new Color(1.0f, 0.96f, 0.90f);
                light.intensity = 1.2f;
                light.shadows = LightShadows.Soft;
                dirty = true;
            }

            if (skyboxMat != null && RenderSettings.skybox != skyboxMat)
            {
                RenderSettings.skybox = skyboxMat;
                RenderSettings.ambientMode = AmbientMode.Trilight;
                RenderSettings.ambientSkyColor = new Color(0.55f, 0.62f, 0.72f);
                RenderSettings.ambientEquatorColor = new Color(0.42f, 0.44f, 0.40f);
                RenderSettings.ambientGroundColor = new Color(0.24f, 0.22f, 0.19f);
                dirty = true;
            }

            if (FindRootByName(scene, "NetworkArenaGround") == null)
            {
                var arenaGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
                arenaGo.name = "NetworkArenaGround";
                arenaGo.layer = EnvironmentTestSetup.TerrainLayerIndex;
                arenaGo.transform.position = new Vector3(0f, -0.5f, 0f);
                arenaGo.transform.localScale = new Vector3(80f, 1f, 80f);
                arenaGo.GetComponent<Renderer>().sharedMaterial = groundMat;
                dirty = true;
            }

            if (FindRootByName(scene, "NetworkObstacles") == null)
            {
                var obstacles = new GameObject("NetworkObstacles");
                obstacles.layer = EnvironmentTestSetup.EnvironmentLayerIndex;
                CreatePrimitivePart("CenterBlock", PrimitiveType.Cube, obstacles.transform,
                    new Vector3(0f, 1.5f, 10f), Vector3.zero, new Vector3(6f, 3f, 3f), concreteMat, true, EnvironmentTestSetup.EnvironmentLayerIndex);
                CreatePrimitivePart("SideWallEast", PrimitiveType.Cube, obstacles.transform,
                    new Vector3(18f, 1.5f, 0f), Vector3.zero, new Vector3(2f, 3f, 12f), concreteMat, true, EnvironmentTestSetup.EnvironmentLayerIndex);
                CreatePrimitivePart("WallWest", PrimitiveType.Cube, obstacles.transform,
                    new Vector3(-40f, 2f, 0f), Vector3.zero, new Vector3(2f, 4f, 82f), concreteMat, true, EnvironmentTestSetup.EnvironmentLayerIndex);
                CreatePrimitivePart("WallEast", PrimitiveType.Cube, obstacles.transform,
                    new Vector3(40f, 2f, 0f), Vector3.zero, new Vector3(2f, 4f, 82f), concreteMat, true, EnvironmentTestSetup.EnvironmentLayerIndex);
                CreatePrimitivePart("WallSouth", PrimitiveType.Cube, obstacles.transform,
                    new Vector3(0f, 2f, -40f), Vector3.zero, new Vector3(82f, 4f, 2f), concreteMat, true, EnvironmentTestSetup.EnvironmentLayerIndex);
                CreatePrimitivePart("WallNorth", PrimitiveType.Cube, obstacles.transform,
                    new Vector3(0f, 2f, 40f), Vector3.zero, new Vector3(82f, 4f, 2f), concreteMat, true, EnvironmentTestSetup.EnvironmentLayerIndex);
                dirty = true;
            }

            PlayerInputReader inputReader = FindComponentInScene<PlayerInputReader>(scene);
            if (inputReader == null)
            {
                var inputGo = new GameObject("InputController");
                inputReader = inputGo.AddComponent<PlayerInputReader>();
                inputReader.ConfigureAsset(inputAsset);
                EditorUtility.SetDirty(inputReader);
                dirty = true;
            }

            Camera mainCamera = FindComponentInScene<Camera>(scene);
            ThirdPersonOrbitCamera orbitCamera;
            if (mainCamera == null)
            {
                var cameraGo = new GameObject("Main Camera") { tag = "MainCamera" };
                cameraGo.transform.position = new Vector3(0f, 14f, -24f);
                cameraGo.transform.rotation = Quaternion.Euler(28f, 0f, 0f);
                mainCamera = cameraGo.AddComponent<Camera>();
                mainCamera.clearFlags = CameraClearFlags.Skybox;
                mainCamera.fieldOfView = 60f;
                mainCamera.farClipPlane = 250f;
                cameraGo.AddComponent<AudioListener>();
                cameraGo.AddComponent<UniversalAdditionalCameraData>();

                orbitCamera = cameraGo.AddComponent<ThirdPersonOrbitCamera>();
                orbitCamera.Configure(null, inputReader, shouldManageCursor: false);
                int collisionMask = (1 << EnvironmentTestSetup.TerrainLayerIndex) | (1 << EnvironmentTestSetup.EnvironmentLayerIndex);
                orbitCamera.ConfigureCollisionAvoidance(true, collisionMask, null, 0.35f, 0.25f, 1.5f, 0.12f);
                dirty = true;
            }
            else
            {
                orbitCamera = mainCamera.GetComponent<ThirdPersonOrbitCamera>();
                if (orbitCamera != null && mainCamera.transform.position.y < 1f)
                {
                    mainCamera.transform.position = new Vector3(0f, 14f, -24f);
                    mainCamera.transform.rotation = Quaternion.Euler(28f, 0f, 0f);
                    EditorUtility.SetDirty(mainCamera.transform);
                    dirty = true;
                    Debug.Log("[IronFrontier.Editor] Restored NetworkTest overview camera pose (0, 14, -24).");
                }
            }

            if (FindComponentInScene<EventSystem>(scene) == null)
            {
                var esGo = new GameObject("EventSystem");
                esGo.AddComponent<EventSystem>();
                esGo.AddComponent<InputSystemUIInputModule>();
                dirty = true;
            }

            NetworkManager nm = FindComponentInScene<NetworkManager>(scene);
            UnityTransport transport;
            NetworkSessionController session;
            if (nm == null)
            {
                var netGo = new GameObject("NetworkSession");
                transport = netGo.AddComponent<UnityTransport>();
                transport.SetConnectionData(true, NetworkSessionController.LoopbackAddress, NetworkSessionController.DefaultPort, NetworkSessionController.LoopbackAddress);

                nm = netGo.AddComponent<NetworkManager>();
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

                session = netGo.AddComponent<NetworkSessionController>();
                session.Configure(nm, transport, inputReader, orbitCamera, NetworkSessionController.DefaultPort, maxPlayerCount: NetworkSessionController.DefaultMaxPlayers);
                EditorUtility.SetDirty(nm);
                EditorUtility.SetDirty(transport);
                EditorUtility.SetDirty(session);
                dirty = true;
            }
            else
            {
                session = nm.GetComponent<NetworkSessionController>();
                if (session != null && EnsureThreePlayerSessionConfig(session))
                {
                    dirty = true;
                }
            }

            if (FindComponentInScene<NetworkStatusHud>(scene) == null)
            {
                CreateNetworkHud(session, inputReader);
                dirty = true;
            }
            else
            {
                NetworkStatusHud existingHud = FindComponentInScene<NetworkStatusHud>(scene);
                if (existingHud != null && existingHud.StatusText != null && existingHud.StatusText.text.Contains("IronFrontier v0.04"))
                {
                    existingHud.RefreshDisplay();
                    EditorUtility.SetDirty(existingHud.StatusText);
                    dirty = true;
                }
            }

            if (dirty)
            {
                if (!EditorSceneManager.SaveScene(scene, NetworkTestScenePath))
                {
                    throw new IOException($"Failed to save scene at {NetworkTestScenePath}.");
                }

                Debug.Log($"[IronFrontier.Editor] Saved NetworkTest scene at {NetworkTestScenePath}.");
            }
            else
            {
                Debug.Log($"[IronFrontier.Editor] NetworkTest scene already valid at {NetworkTestScenePath} (no changes).");
            }
        }

        private static bool EnsureThreePlayerSessionConfig(NetworkSessionController session)
        {
            bool changed = false;
            var so = new SerializedObject(session);

            SerializedProperty maxPlayersProp = so.FindProperty("maxPlayers");
            if (maxPlayersProp != null && maxPlayersProp.intValue != NetworkSessionController.DefaultMaxPlayers)
            {
                maxPlayersProp.intValue = NetworkSessionController.DefaultMaxPlayers;
                changed = true;
            }

            Vector3[] expectedSpawns =
            {
                new Vector3(-8f, 0f, 0f),
                new Vector3(8f, 0f, 0f),
                new Vector3(0f, 0f, -10f)
            };
            float[] expectedYaws = { 0f, 0f, 0f };

            SerializedProperty spawnsProp = so.FindProperty("spawnPositions");
            if (spawnsProp != null)
            {
                bool matches = spawnsProp.arraySize == expectedSpawns.Length;
                if (matches)
                {
                    for (int i = 0; i < expectedSpawns.Length; i++)
                    {
                        if ((spawnsProp.GetArrayElementAtIndex(i).vector3Value - expectedSpawns[i]).sqrMagnitude > 0.0001f)
                        {
                            matches = false;
                            break;
                        }
                    }
                }

                if (!matches)
                {
                    spawnsProp.arraySize = expectedSpawns.Length;
                    for (int i = 0; i < expectedSpawns.Length; i++)
                    {
                        spawnsProp.GetArrayElementAtIndex(i).vector3Value = expectedSpawns[i];
                    }

                    changed = true;
                }
            }

            SerializedProperty yawsProp = so.FindProperty("spawnYaws");
            if (yawsProp != null)
            {
                bool matches = yawsProp.arraySize == expectedYaws.Length;
                if (matches)
                {
                    for (int i = 0; i < expectedYaws.Length; i++)
                    {
                        if (!Mathf.Approximately(yawsProp.GetArrayElementAtIndex(i).floatValue, expectedYaws[i]))
                        {
                            matches = false;
                            break;
                        }
                    }
                }

                if (!matches)
                {
                    yawsProp.arraySize = expectedYaws.Length;
                    for (int i = 0; i < expectedYaws.Length; i++)
                    {
                        yawsProp.GetArrayElementAtIndex(i).floatValue = expectedYaws[i];
                    }

                    changed = true;
                }
            }

            if (changed)
            {
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(session);
                Debug.Log("[IronFrontier.Editor] Updated NetworkTest session config to 3 players with spawns (-8,0,0), (8,0,0), (0,0,-10).");
            }

            return changed;
        }

        private static void CreateNetworkHud(NetworkSessionController session, PlayerInputReader inputReader)
        {
            var canvasGo = new GameObject("NetworkStatusHud");
            Canvas canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 100;

            CanvasScaler scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            canvasGo.AddComponent<GraphicRaycaster>();

            var panelGo = new GameObject("StatusPanel");
            panelGo.transform.SetParent(canvasGo.transform, false);
            Image panelImage = panelGo.AddComponent<Image>();
            panelImage.color = new Color(0.05f, 0.06f, 0.07f, 0.78f);

            RectTransform panelRect = panelGo.GetComponent<RectTransform>();
            panelRect.anchorMin = new Vector2(0f, 1f);
            panelRect.anchorMax = new Vector2(0f, 1f);
            panelRect.pivot = new Vector2(0f, 1f);
            panelRect.anchoredPosition = new Vector2(24f, -24f);

            VerticalLayoutGroup layout = panelGo.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(20, 20, 18, 18);
            layout.spacing = 10f;
            layout.childAlignment = TextAnchor.UpperLeft;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;

            ContentSizeFitter fitter = panelGo.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var textGo = new GameObject("StatusText");
            textGo.transform.SetParent(panelGo.transform, false);
            Text statusText = textGo.AddComponent<Text>();
            statusText.font = font;
            statusText.fontSize = 20;
            statusText.lineSpacing = 1.15f;
            statusText.color = new Color(0.92f, 0.94f, 0.92f, 1f);
            statusText.alignment = TextAnchor.UpperLeft;
            statusText.horizontalOverflow = HorizontalWrapMode.Overflow;
            statusText.verticalOverflow = VerticalWrapMode.Overflow;
            LayoutElement textLe = textGo.AddComponent<LayoutElement>();
            textLe.minWidth = 360f;

            var rowGo = new GameObject("ButtonsRow");
            rowGo.transform.SetParent(panelGo.transform, false);
            HorizontalLayoutGroup row = rowGo.AddComponent<HorizontalLayoutGroup>();
            row.spacing = 10f;
            row.childControlWidth = true;
            row.childControlHeight = true;
            row.childForceExpandWidth = true;
            row.childForceExpandHeight = false;

            Button hostBtn = CreateButton(rowGo.transform, "HostButton", "Host", font, new Color(0.24f, 0.42f, 0.24f, 1f));
            Button clientBtn = CreateButton(rowGo.transform, "ClientButton", "Client", font, new Color(0.22f, 0.34f, 0.48f, 1f));
            Button disconnectBtn = CreateButton(rowGo.transform, "DisconnectButton", "Disconnect", font, new Color(0.48f, 0.24f, 0.22f, 1f));

            NetworkStatusHud hud = canvasGo.AddComponent<NetworkStatusHud>();
            hud.Configure(session, inputReader, statusText, hostBtn, clientBtn, disconnectBtn);
            LayoutRebuilder.ForceRebuildLayoutImmediate(panelRect);
        }

        private static Button CreateButton(Transform parent, string name, string label, Font font, Color bgColor)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            Image img = go.AddComponent<Image>();
            img.color = bgColor;
            Button btn = go.AddComponent<Button>();
            btn.targetGraphic = img;

            LayoutElement le = go.AddComponent<LayoutElement>();
            le.minWidth = 110f;
            le.minHeight = 38f;

            var textGo = new GameObject("Label");
            textGo.transform.SetParent(go.transform, false);
            Text txt = textGo.AddComponent<Text>();
            txt.font = font;
            txt.fontSize = 18;
            txt.text = label;
            txt.color = Color.white;
            txt.alignment = TextAnchor.MiddleCenter;

            RectTransform tr = textGo.GetComponent<RectTransform>();
            tr.anchorMin = Vector2.zero;
            tr.anchorMax = Vector2.one;
            tr.offsetMin = Vector2.zero;
            tr.offsetMax = Vector2.zero;

            return btn;
        }

        private static Material EnsureGroundMaterial()
        {
            Material existing = AssetDatabase.LoadAssetAtPath<Material>(NetworkGroundMatPath);
            if (existing != null)
            {
                return existing;
            }

            Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var mat = new Material(shader);
            Color c = new Color(0.28f, 0.33f, 0.25f, 1f);
            mat.color = c;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", c);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.1f);
            AssetDatabase.CreateAsset(mat, NetworkGroundMatPath);
            return mat;
        }

        private static void EnsureBuildSettings()
        {
            EditorBuildSettingsScene[] existing = EditorBuildSettings.scenes;
            var desired = existing
                .Where(s => !string.Equals(s.path, BootstrapScenePath, StringComparison.Ordinal) &&
                            !string.Equals(s.path, FoundationTestScenePath, StringComparison.Ordinal) &&
                            !string.Equals(s.path, EnvironmentTestScenePath, StringComparison.Ordinal) &&
                            !string.Equals(s.path, NetworkTestScenePath, StringComparison.Ordinal) &&
                            !string.Equals(s.path, "Assets/Scenes/SampleScene.unity", StringComparison.Ordinal))
                .ToList();

            desired.Insert(0, new EditorBuildSettingsScene(BootstrapScenePath, true));
            desired.Insert(1, new EditorBuildSettingsScene(FoundationTestScenePath, true));
            desired.Insert(2, new EditorBuildSettingsScene(EnvironmentTestScenePath, true));
            desired.Insert(3, new EditorBuildSettingsScene(NetworkTestScenePath, true));

            bool unchanged = existing.Length == desired.Count &&
                             existing.Zip(desired, (a, b) => a.path == b.path && a.enabled == b.enabled).All(x => x);

            if (!unchanged)
            {
                EditorBuildSettings.scenes = desired.ToArray();
                Debug.Log("[IronFrontier.Editor] Updated EditorBuildSettings: [0] Bootstrap, [1] FoundationTest, [2] EnvironmentTest, [3] NetworkTest.");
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
            bool withCollider,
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
                if (col != null) UnityEngine.Object.DestroyImmediate(col);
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
            if (AssetDatabase.IsValidFolder(assetFolderPath)) return;
            string[] parts = assetFolderPath.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(current, parts[i]);
                current = next;
            }
        }

        private static GameObject FindRootByName(Scene scene, string name)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
                if (root.name == name) return root;
            return null;
        }

        private static Light FindDirectionalLight(Scene scene)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
                foreach (Light l in root.GetComponentsInChildren<Light>(true))
                    if (l.type == LightType.Directional) return l;
            return null;
        }

        private static T FindComponentInScene<T>(Scene scene) where T : Component
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                T found = root.GetComponentInChildren<T>(true);
                if (found != null) return found;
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
