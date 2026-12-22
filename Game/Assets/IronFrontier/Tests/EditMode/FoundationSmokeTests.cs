using System.IO;
using System.Text.RegularExpressions;
using IronFrontier.Core;
using IronFrontier.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace IronFrontier.Tests.EditMode
{
    public sealed class FoundationSmokeTests
    {
        [Test]
        public void EditorSerialization_IsForceText()
        {
            Assert.That(EditorSettings.serializationMode, Is.EqualTo(SerializationMode.ForceText));
        }

        [Test]
        public void VersionControl_UsesVisibleMetaFiles()
        {
            Assert.That(FoundationSetup.HasVisibleMetaFiles(), Is.True,
                "Expected ProjectSettings/VersionControlSettings.asset to use Visible Meta Files.");
        }

        [Test]
        public void RenderPipeline_IsActiveUniversalRenderPipeline()
        {
            RenderPipelineAsset activePipeline = GraphicsSettings.currentRenderPipeline;
            Assert.That(activePipeline, Is.Not.Null, "Active render pipeline must not be null.");
            Assert.That(activePipeline, Is.InstanceOf<UniversalRenderPipelineAsset>());
        }

        [Test]
        public void BuildSettings_IncludesEnabledBootstrapSceneAtIndexZero()
        {
            EditorBuildSettingsScene[] scenes = EditorBuildSettings.scenes;
            Assert.That(scenes, Is.Not.Empty, "EditorBuildSettings.scenes must not be empty.");
            Assert.That(scenes[0].path, Is.EqualTo(FoundationSetup.BootstrapScenePath));
            Assert.That(scenes[0].enabled, Is.True);

            string projectRoot = Path.GetDirectoryName(Application.dataPath);
            Assert.That(projectRoot, Is.Not.Null.And.Not.Empty);
            string fullScenePath = Path.Combine(
                projectRoot,
                FoundationSetup.BootstrapScenePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.That(File.Exists(fullScenePath), Is.True, $"Missing scene file: {fullScenePath}");
        }

        [Test]
        public void BootstrapComponent_InitializesIdempotently()
        {
            var go = new GameObject("TestBootstrap");
            try
            {
                var bootstrap = go.AddComponent<IronFrontierBootstrap>();
                Assert.That(bootstrap.ProjectLabel, Is.EqualTo("IronFrontier"));
                Assert.That(bootstrap.MilestoneVersion, Is.EqualTo("0.01"));
                Assert.That(bootstrap.IsInitialized, Is.False);

                LogAssert.Expect(LogType.Log, new Regex(@"^\[IronFrontier\] Bootstrap initialized \(v0\.01\)"));
                bootstrap.Initialize();
                Assert.That(bootstrap.IsInitialized, Is.True);

                // Calling Initialize again must be a no-op (no second log).
                bootstrap.Initialize();
                Assert.That(bootstrap.IsInitialized, Is.True);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void BootstrapScene_ContainsCameraDirectionalLightAndBootstrap()
        {
            Scene previous = SceneManager.GetActiveScene();
            Scene opened = EditorSceneManager.OpenScene(
                FoundationSetup.BootstrapScenePath,
                OpenSceneMode.Additive);
            try
            {
                Assert.That(opened.IsValid(), Is.True);
                Assert.That(FindComponent<Camera>(opened), Is.Not.Null, "Bootstrap scene must have a Camera.");
                Assert.That(FindComponent<UniversalAdditionalCameraData>(opened), Is.Not.Null,
                    "Main Camera should include UniversalAdditionalCameraData.");
                Assert.That(FindDirectionalLight(opened), Is.Not.Null,
                    "Bootstrap scene must have a Directional Light.");
                Assert.That(FindComponent<IronFrontierBootstrap>(opened), Is.Not.Null,
                    "Bootstrap scene must contain IronFrontierBootstrap.");
            }
            finally
            {
                if (opened.IsValid() && opened != previous)
                {
                    EditorSceneManager.CloseScene(opened, true);
                }
            }
        }

        private static T FindComponent<T>(Scene scene) where T : Component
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
    }
}
