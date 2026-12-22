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
    /// Idempotent, non-destructive setup utility for the IF-002 FoundationTest scene,
    /// placeholder tank hierarchy, minimal status HUD, and standalone bootstrap transition.
    /// Existing objects and intentional Inspector tuning are preserved on re-runs.
    /// </summary>
    public static class FoundationTestSetup
    {
        public const string BootstrapScenePath = "Assets/IronFrontier/Scenes/Bootstrap.unity";
        public const string FoundationTestScenePath = "Assets/IronFrontier/Scenes/FoundationTest.unity";
        public const string InputActionsAssetPath = "Assets/IronFrontier/Settings/IronFrontierInput.inputactions";
        private const string MaterialsFolderPath = "Assets/IronFrontier/Settings/PlaceholderMaterials";

        private const string GroundMatPath = MaterialsFolderPath + "/PlaceholderGround.mat";
        private const string HullMatPath = MaterialsFolderPath + "/PlaceholderHull.mat";
        private const string TrackMatPath = MaterialsFolderPath + "/PlaceholderTrack.mat";
        private const string MarkerMatPath = MaterialsFolderPath + "/PlaceholderMarker.mat";

        [MenuItem("IronFrontier/Foundation/Configure Foundation Test (IF-002)")]
        public static void ConfigureAndVerify()
        {
            // Ensure IF-001 foundation invariants remain intact first.
            FoundationSetup.ConfigureAndVerify();

            EnsureFolder("Assets/IronFrontier/Scenes");
            EnsureFolder(MaterialsFolderPath);

            InputActionAsset inputAsset = AssetDatabase.LoadAssetAtPath<InputActionAsset>(InputActionsAssetPath);
            if (inputAsset == null)
            {
                throw new FileNotFoundException($"Missing InputActionAsset at {InputActionsAssetPath}.");
            }

            Material groundMat = EnsureMaterial(GroundMatPath, new Color(0.30f, 0.32f, 0.29f, 1f), 0.1f, 0f);
            Material hullMat = EnsureMaterial(HullMatPath, new Color(0.31f, 0.36f, 0.25f, 1f), 0.25f, 0.1f);
            Material trackMat = EnsureMaterial(TrackMatPath, new Color(0.18f, 0.19f, 0.19f, 1f), 0.15f, 0.2f);
            Material markerMat = EnsureMaterial(MarkerMatPath, new Color(0.45f, 0.45f, 0.42f, 1f), 0.2f, 0f);

            EnsureBootstrapTransition();
            EnsureFoundationTestScene(inputAsset, groundMat, hullMat, trackMat, markerMat);
            EnsureBuildSettings();

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Debug.Log("[IronFrontier.Editor] IF-002 FoundationTest configuration and verification completed.");
        }

        private static void EnsureBootstrapTransition()
        {
            Scene bootstrapScene = EditorSceneManager.OpenScene(BootstrapScenePath, OpenSceneMode.Single);
            IronFrontierBootstrap bootstrap = FindComponentInScene<IronFrontierBootstrap>(bootstrapScene);
            if (bootstrap == null)
            {
                throw new InvalidOperationException($"Bootstrap.unity is missing {nameof(IronFrontierBootstrap)}.");
            }

            if (bootstrap.GetComponent<BootstrapSceneTransition>() == null)
            {
                bootstrap.gameObject.AddComponent<BootstrapSceneTransition>();
                EditorSceneManager.SaveScene(bootstrapScene, BootstrapScenePath);
                Debug.Log("[IronFrontier.Editor] Added BootstrapSceneTransition to Bootstrap.unity.");
            }
            else
            {
                Debug.Log("[IronFrontier.Editor] BootstrapSceneTransition already present in Bootstrap.unity (no changes).");
            }
        }

        private static void EnsureFoundationTestScene(
            InputActionAsset inputAsset,
            Material groundMat,
            Material hullMat,
            Material trackMat,
            Material markerMat)
        {
            bool sceneExists = File.Exists(ToFullPath(FoundationTestScenePath));
            Scene scene = sceneExists
                ? EditorSceneManager.OpenScene(FoundationTestScenePath, OpenSceneMode.Single)
                : EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            bool dirty = !sceneExists;

            // Directional Light
            if (FindDirectionalLight(scene) == null)
            {
                var lightGo = new GameObject("Directional Light");
                lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
                Light light = lightGo.AddComponent<Light>();
                light.type = LightType.Directional;
                light.intensity = 1.1f;
                light.shadows = LightShadows.Soft;
                dirty = true;
            }

            // Ground Plane + subtle corner reference pillars so camera orbit/movement is readable
            if (FindRootByName(scene, "GroundPlane") == null)
            {
                GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
                ground.name = "GroundPlane";
                ground.transform.position = Vector3.zero;
                ground.transform.localScale = new Vector3(10f, 1f, 10f); // 100m x 100m
                ground.GetComponent<Renderer>().sharedMaterial = groundMat;
                dirty = true;
            }

            if (FindRootByName(scene, "ReferenceMarkers") == null)
            {
                var markersRoot = new GameObject("ReferenceMarkers");
                Vector3[] positions =
                {
                    new Vector3(-12f, 1f, -12f),
                    new Vector3(12f, 1f, -12f),
                    new Vector3(-12f, 1f, 12f),
                    new Vector3(12f, 1f, 12f),
                    new Vector3(0f, 1f, 20f)
                };

                for (int i = 0; i < positions.Length; i++)
                {
                    GameObject pillar = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    pillar.name = $"Marker_{i + 1}";
                    pillar.transform.SetParent(markersRoot.transform, false);
                    pillar.transform.position = positions[i];
                    pillar.transform.localScale = new Vector3(1.2f, 2f, 1.2f);
                    pillar.GetComponent<Renderer>().sharedMaterial = markerMat;
                }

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

            // Placeholder Tank Root (explicitly labeled placeholder primitives)
            GameObject tankRoot = FindRootByName(scene, "PlaceholderTankRoot");
            Transform cameraTarget;
            if (tankRoot == null)
            {
                tankRoot = new GameObject("PlaceholderTankRoot");
                tankRoot.transform.position = Vector3.zero;
                PlaceholderTestTarget targetMover = tankRoot.AddComponent<PlaceholderTestTarget>();
                targetMover.Configure(inputReader, speed: 6f, halfExtent: 40f);

                var visualModel = new GameObject("VisualModel");
                visualModel.transform.SetParent(tankRoot.transform, false);

                CreatePrimitivePart("Hull", PrimitiveType.Cube, visualModel.transform,
                    new Vector3(0f, 0.75f, 0f), Vector3.zero, new Vector3(2.4f, 0.9f, 4.8f), hullMat);
                CreatePrimitivePart("Turret", PrimitiveType.Cube, visualModel.transform,
                    new Vector3(0f, 1.45f, -0.2f), Vector3.zero, new Vector3(1.7f, 0.65f, 2.0f), hullMat);
                CreatePrimitivePart("Barrel", PrimitiveType.Cylinder, visualModel.transform,
                    new Vector3(0f, 1.45f, 1.9f), new Vector3(90f, 0f, 0f), new Vector3(0.22f, 1.6f, 0.22f), trackMat);
                CreatePrimitivePart("LeftTrack", PrimitiveType.Cube, visualModel.transform,
                    new Vector3(-1.45f, 0.45f, 0f), Vector3.zero, new Vector3(0.55f, 0.9f, 5.1f), trackMat);
                CreatePrimitivePart("RightTrack", PrimitiveType.Cube, visualModel.transform,
                    new Vector3(1.45f, 0.45f, 0f), Vector3.zero, new Vector3(0.55f, 0.9f, 5.1f), trackMat);

                var cameraTargetGo = new GameObject("CameraTarget");
                cameraTargetGo.transform.SetParent(tankRoot.transform, false);
                cameraTargetGo.transform.localPosition = new Vector3(0f, 1.4f, 0f);
                cameraTarget = cameraTargetGo.transform;

                dirty = true;
            }
            else
            {
                cameraTarget = tankRoot.transform.Find("CameraTarget");
                if (cameraTarget == null)
                {
                    var cameraTargetGo = new GameObject("CameraTarget");
                    cameraTargetGo.transform.SetParent(tankRoot.transform, false);
                    cameraTargetGo.transform.localPosition = new Vector3(0f, 1.4f, 0f);
                    cameraTarget = cameraTargetGo.transform;
                    dirty = true;
                }
            }

            // Main Camera + ThirdPersonOrbitCamera
            Camera mainCamera = FindComponentInScene<Camera>(scene);
            if (mainCamera == null)
            {
                var cameraGo = new GameObject("Main Camera") { tag = "MainCamera" };
                mainCamera = cameraGo.AddComponent<Camera>();
                mainCamera.clearFlags = CameraClearFlags.Skybox;
                mainCamera.fieldOfView = 60f;
                cameraGo.AddComponent<AudioListener>();
                cameraGo.AddComponent<UniversalAdditionalCameraData>();
                ThirdPersonOrbitCamera orbitCamera = cameraGo.AddComponent<ThirdPersonOrbitCamera>();
                orbitCamera.Configure(cameraTarget, inputReader, shouldManageCursor: true);
                dirty = true;
            }
            else if (mainCamera.GetComponent<ThirdPersonOrbitCamera>() == null)
            {
                ThirdPersonOrbitCamera orbitCamera = mainCamera.gameObject.AddComponent<ThirdPersonOrbitCamera>();
                orbitCamera.Configure(cameraTarget, inputReader, shouldManageCursor: true);
                dirty = true;
            }

            // Minimal Status HUD (uGUI)
            MinimalStatusHud hud = FindComponentInScene<MinimalStatusHud>(scene);
            if (hud == null)
            {
                CreateMinimalHud(inputReader);
                dirty = true;
            }
            else if (EnsureMinimalHudLayout(hud))
            {
                dirty = true;
            }

            if (dirty)
            {
                if (!EditorSceneManager.SaveScene(scene, FoundationTestScenePath))
                {
                    throw new IOException($"Failed to save scene at {FoundationTestScenePath}.");
                }

                Debug.Log($"[IronFrontier.Editor] Saved FoundationTest scene at {FoundationTestScenePath}.");
            }
            else
            {
                Debug.Log($"[IronFrontier.Editor] FoundationTest scene already valid at {FoundationTestScenePath} (no changes).");
            }
        }

        private static void CreateMinimalHud(PlayerInputReader inputReader)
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
            panelRect.sizeDelta = new Vector2(320f, 220f);

            var textGo = new GameObject("StatusText");
            textGo.transform.SetParent(panelGo.transform, false);
            Text statusText = textGo.AddComponent<Text>();
            statusText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            statusText.fontSize = 22;
            statusText.lineSpacing = 1.15f;
            statusText.color = new Color(0.92f, 0.94f, 0.92f, 1f);
            statusText.alignment = TextAnchor.UpperLeft;
            statusText.horizontalOverflow = HorizontalWrapMode.Wrap;
            statusText.verticalOverflow = VerticalWrapMode.Overflow;

            RectTransform textRect = textGo.GetComponent<RectTransform>();
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = new Vector2(18f, 16f);
            textRect.offsetMax = new Vector2(-18f, -16f);

            MinimalStatusHud hud = canvasGo.AddComponent<MinimalStatusHud>();
            hud.Configure(inputReader, statusText);
            EnsureMinimalHudLayout(hud);
        }

        private static bool EnsureMinimalHudLayout(MinimalStatusHud hud)
        {
            if (hud == null)
            {
                return false;
            }

            Transform panelTransform = hud.transform.Find("StatusPanel");
            if (panelTransform == null)
            {
                return false;
            }

            Transform textTransform = panelTransform.Find("StatusText");
            if (textTransform == null)
            {
                return false;
            }

            bool changed = false;

            VerticalLayoutGroup layoutGroup = panelTransform.GetComponent<VerticalLayoutGroup>();
            if (layoutGroup == null)
            {
                layoutGroup = panelTransform.gameObject.AddComponent<VerticalLayoutGroup>();
                changed = true;
            }

            if (layoutGroup.padding.left != 20 ||
                layoutGroup.padding.right != 20 ||
                layoutGroup.padding.top != 18 ||
                layoutGroup.padding.bottom != 18)
            {
                layoutGroup.padding = new RectOffset(20, 20, 18, 18);
                changed = true;
            }

            if (layoutGroup.childAlignment != TextAnchor.UpperLeft)
            {
                layoutGroup.childAlignment = TextAnchor.UpperLeft;
                changed = true;
            }

            if (!layoutGroup.childControlWidth ||
                !layoutGroup.childControlHeight ||
                !layoutGroup.childForceExpandWidth ||
                layoutGroup.childForceExpandHeight)
            {
                layoutGroup.childControlWidth = true;
                layoutGroup.childControlHeight = true;
                layoutGroup.childForceExpandWidth = true;
                layoutGroup.childForceExpandHeight = false;
                changed = true;
            }

            ContentSizeFitter sizeFitter = panelTransform.GetComponent<ContentSizeFitter>();
            if (sizeFitter == null)
            {
                sizeFitter = panelTransform.gameObject.AddComponent<ContentSizeFitter>();
                changed = true;
            }

            if (sizeFitter.horizontalFit != ContentSizeFitter.FitMode.PreferredSize ||
                sizeFitter.verticalFit != ContentSizeFitter.FitMode.PreferredSize)
            {
                sizeFitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
                sizeFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
                changed = true;
            }

            Text statusText = textTransform.GetComponent<Text>();
            if (statusText != null)
            {
                if (statusText.horizontalOverflow != HorizontalWrapMode.Overflow)
                {
                    statusText.horizontalOverflow = HorizontalWrapMode.Overflow;
                    changed = true;
                }

                if (statusText.verticalOverflow != VerticalWrapMode.Overflow)
                {
                    statusText.verticalOverflow = VerticalWrapMode.Overflow;
                    changed = true;
                }
            }

            LayoutElement layoutElement = textTransform.GetComponent<LayoutElement>();
            if (layoutElement == null)
            {
                layoutElement = textTransform.gameObject.AddComponent<LayoutElement>();
                changed = true;
            }

            if (!Mathf.Approximately(layoutElement.minWidth, 280f))
            {
                layoutElement.minWidth = 280f;
                changed = true;
            }

            if (changed)
            {
                RectTransform panelRect = panelTransform.GetComponent<RectTransform>();
                LayoutRebuilder.ForceRebuildLayoutImmediate(panelRect);
                EditorUtility.SetDirty(layoutGroup);
                EditorUtility.SetDirty(sizeFitter);
                EditorUtility.SetDirty(layoutElement);
                if (statusText != null)
                {
                    EditorUtility.SetDirty(statusText);
                }

                Debug.Log("[IronFrontier.Editor] Updated MinimalStatusHud layout to auto-fit all text lines.");
            }

            return changed;
        }

        private static void CreatePrimitivePart(
            string name,
            PrimitiveType type,
            Transform parent,
            Vector3 localPosition,
            Vector3 localEulerAngles,
            Vector3 localScale,
            Material material)
        {
            GameObject part = GameObject.CreatePrimitive(type);
            part.name = name;
            part.transform.SetParent(parent, false);
            part.transform.localPosition = localPosition;
            part.transform.localEulerAngles = localEulerAngles;
            part.transform.localScale = localScale;
            part.GetComponent<Renderer>().sharedMaterial = material;
        }

        private static Material EnsureMaterial(string assetPath, Color baseColor, float smoothness, float metallic)
        {
            Material existing = AssetDatabase.LoadAssetAtPath<Material>(assetPath);
            if (existing != null)
            {
                return existing;
            }

            Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var material = new Material(shader) { color = baseColor };
            if (material.HasProperty("_BaseColor"))
            {
                material.SetColor("_BaseColor", baseColor);
            }

            if (material.HasProperty("_Smoothness"))
            {
                material.SetFloat("_Smoothness", smoothness);
            }

            if (material.HasProperty("_Metallic"))
            {
                material.SetFloat("_Metallic", metallic);
            }

            AssetDatabase.CreateAsset(material, assetPath);
            return material;
        }

        private static void EnsureBuildSettings()
        {
            EditorBuildSettingsScene[] existing = EditorBuildSettings.scenes;
            var desired = existing
                .Where(s => !string.Equals(s.path, BootstrapScenePath, StringComparison.Ordinal) &&
                            !string.Equals(s.path, FoundationTestScenePath, StringComparison.Ordinal) &&
                            !string.Equals(s.path, "Assets/Scenes/SampleScene.unity", StringComparison.Ordinal))
                .ToList();

            desired.Insert(0, new EditorBuildSettingsScene(BootstrapScenePath, true));
            desired.Insert(1, new EditorBuildSettingsScene(FoundationTestScenePath, true));

            bool unchanged = existing.Length == desired.Count &&
                             existing.Zip(desired, (a, b) => a.path == b.path && a.enabled == b.enabled).All(x => x);

            if (!unchanged)
            {
                EditorBuildSettings.scenes = desired.ToArray();
                Debug.Log("[IronFrontier.Editor] Updated EditorBuildSettings: [0] Bootstrap.unity, [1] FoundationTest.unity.");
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

        private static GameObject FindRootByName(Scene scene, string targetName)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (string.Equals(root.name, targetName, StringComparison.Ordinal))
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
