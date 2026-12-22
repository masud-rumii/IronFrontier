using System;
using System.IO;
using System.Linq;
using IronFrontier.Core;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace IronFrontier.Editor
{
    /// <summary>
    /// Idempotent, non-destructive setup and verification utility for the IF-001 foundation.
    /// </summary>
    public static class FoundationSetup
    {
        public const string BootstrapScenePath = "Assets/IronFrontier/Scenes/Bootstrap.unity";
        private const string ScenesFolderPath = "Assets/IronFrontier/Scenes";
        private const string SampleScenePath = "Assets/Scenes/SampleScene.unity";

        [MenuItem("IronFrontier/Foundation/Configure and Verify")]
        public static void ConfigureAndVerify()
        {
            EnsureFolder(ScenesFolderPath);
            EnsureSerializationSettings();
            VerifyActiveRenderPipeline();
            EnsureBootstrapScene();
            EnsureBuildSettings();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Debug.Log("[IronFrontier.Editor] IF-001 foundation configuration and verification completed.");
        }

        public static bool HasVisibleMetaFiles()
        {
            string projectRoot = Path.GetDirectoryName(Application.dataPath);
            if (string.IsNullOrEmpty(projectRoot))
            {
                return false;
            }

            string settingsPath = Path.Combine(projectRoot, "ProjectSettings", "VersionControlSettings.asset");
            if (!File.Exists(settingsPath))
            {
                return false;
            }

            string content = File.ReadAllText(settingsPath);
            return content.Contains("m_Mode: Visible Meta Files", StringComparison.Ordinal);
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

        private static void EnsureSerializationSettings()
        {
            if (EditorSettings.serializationMode != SerializationMode.ForceText)
            {
                EditorSettings.serializationMode = SerializationMode.ForceText;
            }

            if (!HasVisibleMetaFiles())
            {
                throw new InvalidOperationException(
                    "ProjectSettings/VersionControlSettings.asset is not set to 'Visible Meta Files'.");
            }
        }

        private static void VerifyActiveRenderPipeline()
        {
            RenderPipelineAsset activePipeline = GraphicsSettings.currentRenderPipeline;
            if (activePipeline is not UniversalRenderPipelineAsset urpAsset)
            {
                string actual = activePipeline != null ? activePipeline.GetType().FullName : "null";
                throw new InvalidOperationException(
                    $"Expected an active UniversalRenderPipelineAsset, but found {actual}.");
            }

            Debug.Log($"[IronFrontier.Editor] Active URP asset verified: {urpAsset.name}");
        }

        private static void EnsureBootstrapScene()
        {
            Scene scene;
            bool sceneExists = File.Exists(ToFullPath(BootstrapScenePath));
            bool dirty = false;

            if (sceneExists)
            {
                scene = EditorSceneManager.OpenScene(BootstrapScenePath, OpenSceneMode.Single);
            }
            else
            {
                scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                dirty = true;
            }

            if (FindCamera(scene) == null)
            {
                var cameraGo = new GameObject("Main Camera") { tag = "MainCamera" };
                cameraGo.transform.position = new Vector3(0f, 3f, -6f);
                cameraGo.transform.rotation = Quaternion.Euler(20f, 0f, 0f);
                var camera = cameraGo.AddComponent<Camera>();
                camera.clearFlags = CameraClearFlags.Skybox;
                cameraGo.AddComponent<AudioListener>();
                cameraGo.AddComponent<UniversalAdditionalCameraData>();
                dirty = true;
            }

            if (FindDirectionalLight(scene) == null)
            {
                var lightGo = new GameObject("Directional Light");
                lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
                var light = lightGo.AddComponent<Light>();
                light.type = LightType.Directional;
                light.intensity = 1f;
                dirty = true;
            }

            if (FindBootstrap(scene) == null)
            {
                var bootstrapGo = new GameObject("IronFrontierBootstrap");
                bootstrapGo.AddComponent<IronFrontierBootstrap>();
                dirty = true;
            }

            if (dirty || !sceneExists)
            {
                bool saved = EditorSceneManager.SaveScene(scene, BootstrapScenePath);
                if (!saved)
                {
                    throw new IOException($"Failed to save scene at {BootstrapScenePath}.");
                }

                Debug.Log($"[IronFrontier.Editor] Saved Bootstrap scene at {BootstrapScenePath}.");
            }
            else
            {
                Debug.Log($"[IronFrontier.Editor] Bootstrap scene already valid at {BootstrapScenePath} (no changes).");
            }
        }

        private static void EnsureBuildSettings()
        {
            EditorBuildSettingsScene[] existing = EditorBuildSettings.scenes;
            var desired = existing
                .Where(s => !string.Equals(s.path, SampleScenePath, StringComparison.Ordinal) &&
                            !string.Equals(s.path, BootstrapScenePath, StringComparison.Ordinal))
                .ToList();

            desired.Insert(0, new EditorBuildSettingsScene(BootstrapScenePath, true));

            bool unchanged = existing.Length == desired.Count &&
                             existing.Zip(desired, (a, b) => a.path == b.path && a.enabled == b.enabled).All(x => x);

            if (!unchanged)
            {
                EditorBuildSettings.scenes = desired.ToArray();
                Debug.Log("[IronFrontier.Editor] Updated EditorBuildSettings with Bootstrap.unity at index 0.");
            }
        }

        private static Camera FindCamera(Scene scene) => FindComponentInScene<Camera>(scene);

        private static Light FindDirectionalLight(Scene scene)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                Light[] lights = root.GetComponentsInChildren<Light>(true);
                foreach (Light light in lights)
                {
                    if (light.type == LightType.Directional)
                    {
                        return light;
                    }
                }
            }

            return null;
        }

        private static IronFrontierBootstrap FindBootstrap(Scene scene) =>
            FindComponentInScene<IronFrontierBootstrap>(scene);

        private static T FindComponentInScene<T>(Scene scene) where T : Component
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                T component = root.GetComponentInChildren<T>(true);
                if (component != null)
                {
                    return component;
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
