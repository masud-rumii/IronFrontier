using System.IO;
using IronFrontier.Core;
using IronFrontier.Editor;
using IronFrontier.Input;
using IronFrontier.Presentation;
using IronFrontier.UI;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace IronFrontier.Tests.EditMode
{
    public sealed class FoundationInputAndCameraTests
    {
        [Test]
        public void InputSnapshot_NormalizesDiagonalMoveMagnitude()
        {
            var diagonal = new PlayerInputSnapshot(new Vector2(1f, 1f), Vector2.zero, 0f, false, true);
            Assert.That(diagonal.Move.magnitude, Is.EqualTo(1f).Within(0.0001f));
            Assert.That(diagonal.Move.x, Is.EqualTo(0.70710677f).Within(0.0001f));
            Assert.That(diagonal.Move.y, Is.EqualTo(0.70710677f).Within(0.0001f));

            var partial = new PlayerInputSnapshot(new Vector2(0.3f, 0.4f), Vector2.zero, 0f, false, true);
            Assert.That(partial.Move.magnitude, Is.EqualTo(0.5f).Within(0.0001f));
        }

        [Test]
        public void OrbitCamera_ClampsElevationAndDistanceBounds()
        {
            var go = new GameObject("TestCamera");
            try
            {
                go.AddComponent<Camera>();
                ThirdPersonOrbitCamera orbit = go.AddComponent<ThirdPersonOrbitCamera>();
                orbit.ResetView();

                Assert.That(orbit.Distance, Is.EqualTo(8f).Within(0.001f));
                Assert.That(orbit.ElevationDegrees, Is.EqualTo(25f).Within(0.001f));
                Assert.That(orbit.FieldOfView, Is.EqualTo(60f).Within(0.001f));

                orbit.ApplyOrbitInput(new Vector2(0f, -10000f));
                Assert.That(orbit.ElevationDegrees, Is.EqualTo(orbit.MaxElevationDegrees).Within(0.001f));

                orbit.ApplyOrbitInput(new Vector2(0f, 10000f));
                Assert.That(orbit.ElevationDegrees, Is.EqualTo(orbit.MinElevationDegrees).Within(0.001f));

                orbit.ApplyZoomInput(1000f);
                Assert.That(orbit.Distance, Is.EqualTo(orbit.MinDistance).Within(0.001f));

                orbit.ApplyZoomInput(-1000f);
                Assert.That(orbit.Distance, Is.EqualTo(orbit.MaxDistance).Within(0.001f));
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void OrbitCamera_AllowsUnrestrictedHorizontalYawWrap()
        {
            var go = new GameObject("TestYawCamera");
            try
            {
                go.AddComponent<Camera>();
                ThirdPersonOrbitCamera orbit = go.AddComponent<ThirdPersonOrbitCamera>();
                orbit.ResetView();

                // Default sensitivity is 0.15 deg/px: 3000 px = 450 deg -> wraps to 90 deg
                orbit.ApplyOrbitInput(new Vector2(3000f, 0f));
                Assert.That(orbit.YawDegrees, Is.EqualTo(90f).Within(0.01f));

                orbit.ApplyOrbitInput(new Vector2(-1200f, 0f)); // -180 deg -> 270 deg
                Assert.That(orbit.YawDegrees, Is.EqualTo(270f).Within(0.01f));
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void OrbitCamera_ValidatesInvalidConfigurationSafely()
        {
            var go = new GameObject("TestInvalidCamera");
            try
            {
                go.AddComponent<Camera>();
                ThirdPersonOrbitCamera orbit = go.AddComponent<ThirdPersonOrbitCamera>();

                var so = new SerializedObject(orbit);
                so.FindProperty("minDistance").floatValue = -5f;
                so.FindProperty("maxDistance").floatValue = 0.1f;
                so.FindProperty("defaultDistance").floatValue = 999f;
                so.FindProperty("minElevationDegrees").floatValue = 80f;
                so.FindProperty("maxElevationDegrees").floatValue = 10f;
                so.FindProperty("defaultElevationDegrees").floatValue = -99f;
                so.FindProperty("followSmoothTime").floatValue = -1f;
                so.FindProperty("mouseSensitivity").floatValue = 0f;
                so.FindProperty("zoomSensitivity").floatValue = -2f;
                so.ApplyModifiedPropertiesWithoutUndo();

                orbit.ValidateConfiguration();

                Assert.That(orbit.MinDistance, Is.GreaterThanOrEqualTo(0.5f));
                Assert.That(orbit.MaxDistance, Is.GreaterThanOrEqualTo(orbit.MinDistance));
                Assert.That(orbit.DefaultDistance, Is.InRange(orbit.MinDistance, orbit.MaxDistance));
                Assert.That(orbit.MaxElevationDegrees, Is.GreaterThanOrEqualTo(orbit.MinElevationDegrees));
                Assert.That(orbit.DefaultElevationDegrees, Is.InRange(orbit.MinElevationDegrees, orbit.MaxElevationDegrees));
                Assert.That(orbit.FollowSmoothTime, Is.GreaterThanOrEqualTo(0f));
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void BuildSettings_HasBootstrapFirstAndFoundationTestSecond()
        {
            EditorBuildSettingsScene[] scenes = EditorBuildSettings.scenes;
            Assert.That(scenes.Length, Is.GreaterThanOrEqualTo(2));
            Assert.That(scenes[0].path, Is.EqualTo(FoundationTestSetup.BootstrapScenePath));
            Assert.That(scenes[0].enabled, Is.True);
            Assert.That(scenes[1].path, Is.EqualTo(FoundationTestSetup.FoundationTestScenePath));
            Assert.That(scenes[1].enabled, Is.True);

            string projectRoot = Path.GetDirectoryName(Application.dataPath) ?? ".";
            string fullPath = Path.Combine(
                projectRoot,
                FoundationTestSetup.FoundationTestScenePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.That(File.Exists(fullPath), Is.True, $"Missing FoundationTest scene at {fullPath}");
        }

        [Test]
        public void InputActionsAsset_DefinesRequiredFoundationActions()
        {
            InputActionAsset asset = AssetDatabase.LoadAssetAtPath<InputActionAsset>(
                FoundationTestSetup.InputActionsAssetPath);
            Assert.That(asset, Is.Not.Null, "IronFrontierInput.inputactions must exist.");

            InputActionMap map = asset.FindActionMap("Foundation", false);
            Assert.That(map, Is.Not.Null, "Expected 'Foundation' action map.");
            Assert.That(map.FindAction("Move", false), Is.Not.Null);
            Assert.That(map.FindAction("Look", false), Is.Not.Null);
            Assert.That(map.FindAction("Zoom", false), Is.Not.Null);
            Assert.That(map.FindAction("Pause", false), Is.Not.Null);
        }

        [Test]
        public void FoundationTestScene_HasRequiredHierarchyAndComponents()
        {
            Scene previous = SceneManager.GetActiveScene();
            Scene opened = EditorSceneManager.OpenScene(
                FoundationTestSetup.FoundationTestScenePath,
                OpenSceneMode.Additive);
            try
            {
                Assert.That(opened.IsValid(), Is.True);
                Assert.That(CountComponents<Camera>(opened), Is.EqualTo(1));
                Assert.That(CountComponents<AudioListener>(opened), Is.EqualTo(1));
                Assert.That(CountComponents<ThirdPersonOrbitCamera>(opened), Is.EqualTo(1));
                Assert.That(CountComponents<PlayerInputReader>(opened), Is.EqualTo(1));
                Assert.That(CountComponents<PlaceholderTestTarget>(opened), Is.EqualTo(1));
                Assert.That(CountComponents<MinimalStatusHud>(opened), Is.EqualTo(1));

                GameObject tankRoot = FindRoot(opened, "PlaceholderTankRoot");
                Assert.That(tankRoot, Is.Not.Null);
                Transform visualModel = tankRoot.transform.Find("VisualModel");
                Assert.That(visualModel, Is.Not.Null);
                Assert.That(visualModel.Find("Hull"), Is.Not.Null);
                Assert.That(visualModel.Find("Turret"), Is.Not.Null);
                Assert.That(visualModel.Find("Barrel"), Is.Not.Null);
                Assert.That(visualModel.Find("LeftTrack"), Is.Not.Null);
                Assert.That(visualModel.Find("RightTrack"), Is.Not.Null);
                Assert.That(tankRoot.transform.Find("CameraTarget"), Is.Not.Null);
                Assert.That(FindRoot(opened, "GroundPlane"), Is.Not.Null);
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
        public void BootstrapScene_ContainsStandaloneTransitionComponent()
        {
            Scene previous = SceneManager.GetActiveScene();
            Scene opened = EditorSceneManager.OpenScene(
                FoundationTestSetup.BootstrapScenePath,
                OpenSceneMode.Additive);
            try
            {
                Assert.That(CountComponents<BootstrapSceneTransition>(opened), Is.EqualTo(1));
                BootstrapSceneTransition transition = FindComponent<BootstrapSceneTransition>(opened);
                Assert.That(transition.TargetSceneName, Is.EqualTo("EnvironmentTest"));
                Assert.That(transition.LoadOnlyOutsideEditor, Is.True);
            }
            finally
            {
                if (opened.IsValid() && opened != previous)
                {
                    EditorSceneManager.CloseScene(opened, true);
                }
            }
        }

        private static GameObject FindRoot(Scene scene, string name)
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
