using System.Collections;
using System.Text.RegularExpressions;
using IronFrontier.Core;
using IronFrontier.Input;
using IronFrontier.Presentation;
using IronFrontier.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace IronFrontier.Tests.PlayMode
{
    public sealed class EnvironmentTestPlayModeTests : InputTestFixture
    {
        private Keyboard _keyboard;

        public override void Setup()
        {
            base.Setup();
            _keyboard = InputSystem.AddDevice<Keyboard>();
        }

        [UnityTest]
        public IEnumerator BootstrapScene_DefaultTransitionLoadsEnvironmentTestWithSingleCameraAndListener()
        {
            yield return SceneManager.LoadSceneAsync("Bootstrap", LoadSceneMode.Single);
            yield return null;

            BootstrapSceneTransition transition = Object.FindAnyObjectByType<BootstrapSceneTransition>();
            Assert.That(transition, Is.Not.Null);
            Assert.That(transition.TargetSceneName, Is.EqualTo("EnvironmentTest"));
            Assert.That(transition.LoadTargetScene(), Is.True);
            yield return null;
            yield return null;

            Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo("EnvironmentTest"));
            Assert.That(Object.FindObjectsByType<Camera>().Length, Is.EqualTo(1));
            Assert.That(Object.FindObjectsByType<AudioListener>().Length, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator EnvironmentTest_TerrainFollowingOnFlatSlopesAndUnevenGround()
        {
            yield return SceneManager.LoadSceneAsync("EnvironmentTest", LoadSceneMode.Single);
            yield return null;
            yield return new WaitForFixedUpdate();

            TerrainPlaceholderTarget target = Object.FindAnyObjectByType<TerrainPlaceholderTarget>();
            Assert.That(target, Is.Not.Null);
            target.SetExternalControl(true);

            // Flat pad
            target.transform.position = new Vector3(128f, 2f, 128f);
            target.SnapToGroundImmediate();
            Assert.That(target.transform.position.y, Is.EqualTo(2.0f).Within(0.1f));

            // Uphill on 20° ramp (z=128, climbing +X from 176 to 196)
            target.transform.position = new Vector3(174f, 2f, 128f);
            target.SetHeadingDirect(90f); // face +X up ramp
            target.SnapToGroundImmediate();
            float startY = target.transform.position.y;
            for (int i = 0; i < 60; i++)
            {
                target.SimulateStep(Vector2.up, 0.05f);
            }

            float topY = target.transform.position.y;
            Assert.That(topY, Is.GreaterThan(startY + 4.0f), $"Target must climb 20° slope (start={startY:F2}, top={topY:F2}).");
            Assert.That(Mathf.DeltaAngle(target.HeadingDegrees, 90f), Is.EqualTo(0f).Within(0.1f), "Heading must stay steady without steering input.");

            // Reverse downhill back toward base
            for (int i = 0; i < 80; i++)
            {
                target.SimulateStep(Vector2.down, 0.05f);
            }

            Assert.That(target.transform.position.y, Is.LessThan(topY - 3.0f), "Target must reverse down slope cleanly.");

            // Uneven ground traversal (south quadrant)
            target.transform.position = new Vector3(120f, 2f, 74f);
            target.SetHeadingDirect(90f);
            target.SnapToGroundImmediate();
            float minY = float.MaxValue;
            float maxY = float.MinValue;
            for (int i = 0; i < 40; i++)
            {
                target.SimulateStep(Vector2.up, 0.04f);
                if (target.transform.position.y < minY) minY = target.transform.position.y;
                if (target.transform.position.y > maxY) maxY = target.transform.position.y;
            }

            Assert.That(maxY - minY, Is.GreaterThan(0.25f), "Target must follow uneven terrain bumps.");
            target.SetExternalControl(false);
        }

        [UnityTest]
        public IEnumerator EnvironmentTest_ObstacleAndDiagonalCornerCollision_BlocksWithoutTunneling()
        {
            yield return SceneManager.LoadSceneAsync("EnvironmentTest", LoadSceneMode.Single);
            yield return null;
            yield return new WaitForFixedUpdate();

            TerrainPlaceholderTarget target = Object.FindAnyObjectByType<TerrainPlaceholderTarget>();
            Assert.That(target, Is.Not.Null);
            target.SetExternalControl(true);

            // NarrowPassage south wall sits centered at (128, y, 170.4), thickness 1.2 (south face z=169.8).
            target.transform.position = new Vector3(128f, 2f, 165f);
            target.SetHeadingDirect(0f);
            target.SnapToGroundImmediate();
            for (int i = 0; i < 50; i++)
            {
                target.SimulateStep(Vector2.up, 0.04f);
            }

            Assert.That(target.transform.position.z, Is.LessThan(169.8f - target.FootprintHalfLength + 0.25f),
                $"Target must not tunnel through PassageWallSouth (z={target.transform.position.z:F2}).");

            // Diagonal approach into BlockLarge corner (110, y, 174, size 5x3x2.4 -> faces x=[107.5,112.5], z=[172.8,175.2]).
            target.transform.position = new Vector3(103f, 2f, 168f);
            target.SetHeadingDirect(45f);
            target.SnapToGroundImmediate();
            for (int i = 0; i < 60; i++)
            {
                target.SimulateStep(Vector2.up, 0.04f);
            }

            // Must not end up inside the BlockLarge AABB.
            Vector3 p = target.transform.position;
            bool insideBlock = p.x > 107.5f && p.x < 112.5f && p.z > 172.8f && p.z < 175.2f;
            Assert.That(insideBlock, Is.False, $"Target tunneled into BlockLarge at {p}.");
            target.SetExternalControl(false);
        }

        [UnityTest]
        public IEnumerator EnvironmentTest_ArenaBoundary_KeepsFullFootprintInsideTerrain()
        {
            yield return SceneManager.LoadSceneAsync("EnvironmentTest", LoadSceneMode.Single);
            yield return null;
            yield return new WaitForFixedUpdate();

            TerrainPlaceholderTarget target = Object.FindAnyObjectByType<TerrainPlaceholderTarget>();
            Assert.That(target, Is.Not.Null);
            target.SetExternalControl(true);

            target.transform.position = new Vector3(246f, 2f, 128f);
            target.SetHeadingDirect(90f);
            target.SnapToGroundImmediate();
            for (int i = 0; i < 60; i++)
            {
                target.SimulateStep(Vector2.up, 0.05f);
            }

            float maxAllowed = 256f - target.BoundaryMargin;
            Assert.That(target.transform.position.x, Is.LessThanOrEqualTo(maxAllowed + 0.01f));
            Assert.That(target.transform.position.x, Is.GreaterThanOrEqualTo(target.BoundaryMargin - 0.01f));

            target.transform.position = new Vector3(128f, 2f, 10f);
            target.SetHeadingDirect(0f);
            target.SnapToGroundImmediate();
            for (int i = 0; i < 60; i++)
            {
                target.SimulateStep(Vector2.down, 0.05f);
            }

            Assert.That(target.transform.position.z, Is.GreaterThanOrEqualTo(target.BoundaryMargin - 0.01f));
            target.SetExternalControl(false);
        }

        [UnityTest]
        public IEnumerator EnvironmentTest_GroundQueryFailure_LogsOnceAndHoldsFallbackHeight()
        {
            yield return SceneManager.LoadSceneAsync("EnvironmentTest", LoadSceneMode.Single);
            yield return null;

            var go = new GameObject("IsolatedGroundFailTarget");
            try
            {
                go.transform.position = new Vector3(128f, 5f, 128f);
                TerrainPlaceholderTarget target = go.AddComponent<TerrainPlaceholderTarget>();
                // Configure empty ground mask (0) so raycasts always fail safely.
                target.Configure(null, null, groundLayerMask: 0, obstacleLayerMask: 0,
                    Vector2.zero, new Vector2(256f, 256f), margin: 4f, speed: 8f);

                LogAssert.Expect(LogType.Warning, new Regex(@"ground query failed"));
                target.SimulateStep(Vector2.right, 0.02f);
                target.SimulateStep(Vector2.right, 0.02f); // must NOT spam second warning

                Assert.That(target.WarnedGroundFailure, Is.True);
                Assert.That(float.IsNaN(target.transform.position.y), Is.False);
                Assert.That(target.transform.position.y, Is.EqualTo(2.0f).Within(0.01f));
            }
            finally
            {
                Object.Destroy(go);
            }
        }

        [UnityTest]
        public IEnumerator EnvironmentTest_CameraCollision_RetractsRecoversOverheadAndTightClearance()
        {
            yield return SceneManager.LoadSceneAsync("EnvironmentTest", LoadSceneMode.Single);
            yield return null;
            yield return new WaitForFixedUpdate();

            TerrainPlaceholderTarget target = Object.FindAnyObjectByType<TerrainPlaceholderTarget>();
            ThirdPersonOrbitCamera cam = Object.FindAnyObjectByType<ThirdPersonOrbitCamera>();
            Assert.That(target, Is.Not.Null);
            Assert.That(cam, Is.Not.Null);

            target.SetExternalControl(true);
            cam.SetExternalControl(true);
            target.transform.position = new Vector3(128f, 2f, 128f);
            target.SnapToGroundImmediate();
            cam.ResetView();
            cam.SetPoseDirect(yawDegrees: 0f, elevationDegrees: 15f, distance: 12f);
            yield return null;

            float requestedDistance = cam.Distance;
            Vector3 pivot = target.transform.position + new Vector3(0f, 1.4f, 0f);
            int envLayer = LayerMask.NameToLayer("Environment");

            GameObject wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            wall.layer = envLayer;
            // Place wall 4 m behind pivot (along -Z for yaw=0).
            wall.transform.position = pivot + new Vector3(0f, 0f, -4f);
            wall.transform.localScale = new Vector3(8f, 8f, 1f);
            Physics.SyncTransforms();

            try
            {
                yield return null;
                yield return null;
                Assert.That(cam.IsCollisionObstructed, Is.True, "Camera must detect blocking wall.");
                Assert.That(cam.EffectiveDistance, Is.LessThan(4.0f), "Camera must retract promptly in front of wall.");
                Assert.That(cam.Distance, Is.EqualTo(requestedDistance).Within(0.01f),
                    "Requested zoom distance must be preserved while temporarily obstructed.");

                // Tight clearance < preferredMinCollisionDistance (1.5 m): wall face at 1.0 m behind pivot.
                wall.transform.position = pivot + new Vector3(0f, 0f, -1.5f); // front face at -1.0 m
                Physics.SyncTransforms();
                yield return null;
                Assert.That(cam.EffectiveDistance, Is.LessThan(1.0f),
                    "Physical clearance must override preferredMinCollisionDistance (1.5 m) to avoid clipping.");

                // Overhead structure test: look steeply upward beneath a ceiling at pivot.y + 3.0 m.
                wall.transform.position = pivot + new Vector3(0f, 3.0f, -1.0f);
                wall.transform.localScale = new Vector3(10f, 1f, 10f);
                cam.SetPoseDirect(yawDegrees: 0f, elevationDegrees: 70f, distance: 12f);
                Physics.SyncTransforms();
                yield return null;
                Assert.That(cam.EffectiveDistance, Is.LessThan(4.5f), "Camera must retract beneath overhead structure.");

                // Remove obstruction -> smooth recovery toward requestedDistance.
                Object.Destroy(wall);
                wall = null;
                yield return null;
                Physics.SyncTransforms();
                cam.SetPoseDirect(yawDegrees: 0f, elevationDegrees: 15f, distance: requestedDistance);
                float elapsed = 0f;
                while (elapsed < 1.0f)
                {
                    elapsed += Time.deltaTime;
                    yield return null;
                }

                Assert.That(cam.IsCollisionObstructed, Is.False);
                Assert.That(cam.EffectiveDistance, Is.GreaterThan(requestedDistance - 0.5f),
                    "Camera must recover smoothly to requested distance when clear.");
            }
            finally
            {
                if (wall != null) Object.Destroy(wall);
                target.SetExternalControl(false);
                cam.SetExternalControl(false);
            }
        }

        [UnityTest]
        public IEnumerator EnvironmentTest_Benchmark_StartsCancelsAndRestoresPlayerControl()
        {
            yield return SceneManager.LoadSceneAsync("EnvironmentTest", LoadSceneMode.Single);
            yield return null;

            EnvironmentBenchmarkRunner runner = Object.FindAnyObjectByType<EnvironmentBenchmarkRunner>();
            TerrainPlaceholderTarget target = Object.FindAnyObjectByType<TerrainPlaceholderTarget>();
            PlayerInputReader reader = Object.FindAnyObjectByType<PlayerInputReader>();
            Assert.That(runner, Is.Not.Null);
            Assert.That(target, Is.Not.Null);

            Vector3 savedPos = target.transform.position;
            runner.SetFileOutputEnabled(false, false);

            // Start & verify cancellation restores control and saved pose.
            runner.StartBenchmark();
            Assert.That(runner.State, Is.EqualTo(BenchmarkState.Warmup));
            Assert.That(target.ExternalControlActive, Is.True);
            yield return null;
            yield return null;

            runner.CancelBenchmark();
            Assert.That(runner.State, Is.EqualTo(BenchmarkState.Cancelled));
            Assert.That(target.ExternalControlActive, Is.False);
            Assert.That(Vector3.Distance(target.transform.position, savedPos), Is.LessThan(0.05f));

            // Short completion smoke test (0.1s warmup, 0.2s measured, no file I/O).
            ThirdPersonOrbitCamera cam = Object.FindAnyObjectByType<ThirdPersonOrbitCamera>();
            runner.Configure(target, cam, reader, runner.RouteWaypoints, runner.TerrainSeed, "test_route", 0.1f, 0.2f, 8f);
            runner.StartBenchmark();
            float waited = 0f;
            while (runner.IsRunning && waited < 3f)
            {
                waited += Time.unscaledDeltaTime;
                yield return null;
            }

            Assert.That(runner.State, Is.EqualTo(BenchmarkState.Completed));
            Assert.That(target.ExternalControlActive, Is.False);
            Assert.That(runner.LastReport, Is.Not.Null);
            Assert.That(runner.LastReport.sampleCount, Is.GreaterThan(0));
            Assert.That(runner.LastReport.averageFps, Is.GreaterThan(0f));
            Assert.That(runner.LastReport.onePercentLowFps, Is.GreaterThan(0f));
        }

        [UnityTest]
        public IEnumerator EnvironmentTest_HudAndInputRegressions_RemainValid()
        {
            yield return SceneManager.LoadSceneAsync("EnvironmentTest", LoadSceneMode.Single);
            yield return null;

            PlayerInputReader reader = Object.FindAnyObjectByType<PlayerInputReader>();
            TerrainPlaceholderTarget target = Object.FindAnyObjectByType<TerrainPlaceholderTarget>();
            MinimalStatusHud hud = Object.FindAnyObjectByType<MinimalStatusHud>();
            Assert.That(reader, Is.Not.Null);
            Assert.That(target, Is.Not.Null);
            Assert.That(hud, Is.Not.Null);

            // HUD containment with diagnostics lines enabled.
            RectTransform panelRect = hud.transform.Find("StatusPanel").GetComponent<RectTransform>();
            VerticalLayoutGroup layoutGroup = panelRect.GetComponent<VerticalLayoutGroup>();
            Text statusText = panelRect.Find("StatusText").GetComponent<Text>();
            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate(panelRect);

            Assert.That(statusText.text, Does.Contain("IronFrontier v0.05"));
            Assert.That(statusText.text, Does.Contain("Environment Test"));
            Assert.That(statusText.text, Does.Contain("F9: Start | F10: Cancel"));
            Assert.That(panelRect.rect.width, Is.GreaterThanOrEqualTo(statusText.preferredWidth + layoutGroup.padding.horizontal - 0.5f));
            Assert.That(panelRect.rect.height, Is.GreaterThanOrEqualTo(statusText.preferredHeight + layoutGroup.padding.vertical - 0.5f));

            // Pause & focus-loss regression on EnvironmentTest.
            Press(_keyboard.wKey);
            yield return null;
            Assert.That(reader.Move.y, Is.GreaterThan(0.5f));

            Press(_keyboard.escapeKey);
            yield return null;
            Assert.That(reader.IsPaused, Is.True);
            Assert.That(reader.Move, Is.EqualTo(Vector2.zero));
            Release(_keyboard.escapeKey);
            yield return null;

            Press(_keyboard.escapeKey);
            yield return null;
            Release(_keyboard.escapeKey);
            Assert.That(reader.IsPaused, Is.False);

            reader.SendMessage("OnApplicationFocus", false);
            yield return null;
            Assert.That(reader.Move, Is.EqualTo(Vector2.zero));
            reader.SendMessage("OnApplicationFocus", true);
            yield return null;
            Assert.That(reader.Move, Is.EqualTo(Vector2.zero), "Held key must stay suppressed until released.");
            Release(_keyboard.wKey);
            yield return null;
        }

        [UnityTest]
        public IEnumerator EnvironmentTest_CameraTerrainClearance_NeverEntersOrGoesBelowTerrainOnSteepSlopes()
        {
            yield return SceneManager.LoadSceneAsync("EnvironmentTest", LoadSceneMode.Single);
            yield return null;
            yield return new WaitForFixedUpdate();

            Terrain terrain = Object.FindAnyObjectByType<Terrain>();
            TerrainPlaceholderTarget target = Object.FindAnyObjectByType<TerrainPlaceholderTarget>();
            ThirdPersonOrbitCamera cam = Object.FindAnyObjectByType<ThirdPersonOrbitCamera>();
            Assert.That(terrain, Is.Not.Null);
            Assert.That(target, Is.Not.Null);
            Assert.That(cam, Is.Not.Null);
            Assert.That(cam.TerrainForClearance, Is.EqualTo(terrain));

            target.SetExternalControl(true);
            cam.SetExternalControl(true);

            Vector2[] testSites =
            {
                new Vector2(44f, 186f), // west ridge flank
                new Vector2(56f, 180f), // west road shoulder beside hills
                new Vector2(182f, 88f), // 30-degree ramp mid-slope
                new Vector2(192f, 88f)  // 30-degree ramp plateau edge
            };

            try
            {
                foreach (Vector2 site in testSites)
                {
                    float ty = terrain.SampleHeight(new Vector3(site.x, 0f, site.y)) + terrain.transform.position.y;
                    target.transform.position = new Vector3(site.x, ty, site.y);
                    target.SnapToGroundImmediate();
                    cam.ResetView();

                    for (int yawStep = 0; yawStep < 8; yawStep++)
                    {
                        float yaw = yawStep * 45f;
                        cam.SetPoseDirect(yawDegrees: yaw, elevationDegrees: 10f, distance: 16f);
                        yield return null;
                        yield return null;

                        Vector3 camPos = cam.transform.position;
                        float terrainY = terrain.SampleHeight(new Vector3(
                            Mathf.Clamp(camPos.x, 0f, 256f),
                            0f,
                            Mathf.Clamp(camPos.z, 0f, 256f))) + terrain.transform.position.y;

                        Assert.That(camPos.y, Is.GreaterThanOrEqualTo(terrainY + cam.MinTerrainClearance - 0.05f),
                            $"Camera dropped below clearance at site={site}, yaw={yaw}: camY={camPos.y:F2}, terrainY={terrainY:F2}.");
                    }
                }
            }
            finally
            {
                target.SetExternalControl(false);
                cam.SetExternalControl(false);
            }
        }

        [UnityTest]
        public IEnumerator EnvironmentTest_CameraInitialOverlap_RetractsSafelyWithoutClipping()
        {
            yield return SceneManager.LoadSceneAsync("EnvironmentTest", LoadSceneMode.Single);
            yield return null;
            yield return new WaitForFixedUpdate();

            TerrainPlaceholderTarget target = Object.FindAnyObjectByType<TerrainPlaceholderTarget>();
            ThirdPersonOrbitCamera cam = Object.FindAnyObjectByType<ThirdPersonOrbitCamera>();
            Assert.That(target, Is.Not.Null);
            Assert.That(cam, Is.Not.Null);

            target.SetExternalControl(true);
            cam.SetExternalControl(true);
            target.transform.position = new Vector3(128f, 2f, 128f);
            target.SnapToGroundImmediate();
            cam.ResetView();
            yield return null;

            Vector3 pivot = target.transform.position + new Vector3(0f, 1.4f, 0f);
            GameObject enclosure = GameObject.CreatePrimitive(PrimitiveType.Cube);
            enclosure.layer = LayerMask.NameToLayer("Environment");
            enclosure.transform.position = pivot;
            enclosure.transform.localScale = new Vector3(4f, 4f, 4f);
            Physics.SyncTransforms();

            try
            {
                cam.SetPoseDirect(yawDegrees: 0f, elevationDegrees: 20f, distance: 10f);
                yield return null;
                yield return null;

                Assert.That(cam.IsCollisionObstructed, Is.True, "Pivot overlap inside collider must flag obstruction.");
                Assert.That(cam.EffectiveDistance, Is.LessThanOrEqualTo(0.25f),
                    $"Camera must retract to safety floor on initial overlap, got {cam.EffectiveDistance:F2}m.");
            }
            finally
            {
                Object.Destroy(enclosure);
                target.SetExternalControl(false);
                cam.SetExternalControl(false);
            }
        }

        [UnityTest]
        public IEnumerator EnvironmentTest_CameraNearTerrainBoundary_StaysInsideBoundsAndAboveTerrain()
        {
            yield return SceneManager.LoadSceneAsync("EnvironmentTest", LoadSceneMode.Single);
            yield return null;
            yield return new WaitForFixedUpdate();

            Terrain terrain = Object.FindAnyObjectByType<Terrain>();
            TerrainPlaceholderTarget target = Object.FindAnyObjectByType<TerrainPlaceholderTarget>();
            ThirdPersonOrbitCamera cam = Object.FindAnyObjectByType<ThirdPersonOrbitCamera>();
            Assert.That(terrain, Is.Not.Null);
            Assert.That(target, Is.Not.Null);
            Assert.That(cam, Is.Not.Null);

            target.SetExternalControl(true);
            cam.SetExternalControl(true);

            try
            {
                // Near west boundary pushing camera toward -X (yaw=90 puts camera west of tank).
                target.transform.position = new Vector3(6f, 2f, 160f);
                target.SnapToGroundImmediate();
                cam.ResetView();
                cam.SetPoseDirect(yawDegrees: 90f, elevationDegrees: 16f, distance: 16f);
                yield return null;
                yield return null;

                Vector3 pW = cam.transform.position;
                Assert.That(pW.x, Is.GreaterThanOrEqualTo(cam.ArenaBoundaryPadding - 0.05f),
                    $"Camera escaped west arena boundary: {pW}");
                Assert.That(pW.y, Is.GreaterThanOrEqualTo(terrain.SampleHeight(pW) + 0.5f));

                // Near north boundary pushing camera toward +Z (yaw=180 puts camera north of tank).
                target.transform.position = new Vector3(128f, 2f, 250f);
                target.SnapToGroundImmediate();
                cam.ResetView();
                cam.SetPoseDirect(yawDegrees: 180f, elevationDegrees: 16f, distance: 16f);
                yield return null;
                yield return null;

                Vector3 pN = cam.transform.position;
                Assert.That(pN.z, Is.LessThanOrEqualTo(256f - cam.ArenaBoundaryPadding + 0.05f),
                    $"Camera escaped north arena boundary: {pN}");
                Assert.That(pN.y, Is.GreaterThanOrEqualTo(terrain.SampleHeight(pN) + 0.5f));
            }
            finally
            {
                target.SetExternalControl(false);
                cam.SetExternalControl(false);
            }
        }

        [UnityTest]
        public IEnumerator EnvironmentTest_CameraFinalPositionAfterSmoothing_EnforcesGroundClearance()
        {
            yield return SceneManager.LoadSceneAsync("EnvironmentTest", LoadSceneMode.Single);
            yield return null;
            yield return new WaitForFixedUpdate();

            Terrain terrain = Object.FindAnyObjectByType<Terrain>();
            TerrainPlaceholderTarget target = Object.FindAnyObjectByType<TerrainPlaceholderTarget>();
            ThirdPersonOrbitCamera cam = Object.FindAnyObjectByType<ThirdPersonOrbitCamera>();
            Assert.That(terrain, Is.Not.Null);
            Assert.That(target, Is.Not.Null);
            Assert.That(cam, Is.Not.Null);

            target.SetExternalControl(true);
            cam.SetExternalControl(true);

            try
            {
                // Start at low flat spot, then rapidly move up the west hill flank so SmoothDamp lags behind rising terrain.
                target.transform.position = new Vector3(128f, 2f, 128f);
                target.SnapToGroundImmediate();
                cam.ResetView();
                cam.SetPoseDirect(yawDegrees: 90f, elevationDegrees: 10f, distance: 16f);
                yield return null;

                target.transform.position = new Vector3(44f, 14f, 186f);
                target.SnapToGroundImmediate();

                for (int i = 0; i < 12; i++)
                {
                    yield return null;
                    Vector3 cp = cam.transform.position;
                    float ty = terrain.SampleHeight(new Vector3(Mathf.Clamp(cp.x, 0f, 256f), 0f, Mathf.Clamp(cp.z, 0f, 256f)))
                               + terrain.transform.position.y;
                    Assert.That(cp.y, Is.GreaterThanOrEqualTo(ty + 0.5f),
                        $"Smoothed camera dipped beneath terrain on frame {i}: camY={cp.y:F2}, terrainY={ty:F2}.");
                }
            }
            finally
            {
                target.SetExternalControl(false);
                cam.SetExternalControl(false);
            }
        }

        [UnityTest]
        public IEnumerator EnvironmentTest_PlaceholderGroundContact_TracksSlopesWithoutExcessiveFloatingOrSinking()
        {
            yield return SceneManager.LoadSceneAsync("EnvironmentTest", LoadSceneMode.Single);
            yield return null;
            yield return new WaitForFixedUpdate();

            Terrain terrain = Object.FindAnyObjectByType<Terrain>();
            TerrainPlaceholderTarget target = Object.FindAnyObjectByType<TerrainPlaceholderTarget>();
            Assert.That(terrain, Is.Not.Null);
            Assert.That(target, Is.Not.Null);
            target.SetExternalControl(true);

            try
            {
                (float x, float z, float expectedDeg)[] ramps =
                {
                    (187f, 166f, 10f),
                    (185f, 128f, 20f),
                    (182f, 88f, 30f)
                };

                foreach (var r in ramps)
                {
                    float surfaceY = terrain.SampleHeight(new Vector3(r.x, 0f, r.z)) + terrain.transform.position.y;
                    target.transform.position = new Vector3(r.x, surfaceY, r.z);
                    target.SnapToGroundImmediate();

                    Assert.That(target.transform.position.y, Is.EqualTo(surfaceY).Within(0.15f),
                        $"Tank height drifted on {r.expectedDeg}° ramp (rootY={target.transform.position.y:F2}, terrainY={surfaceY:F2}).");

                    float tiltDeg = Quaternion.Angle(Quaternion.identity, target.VisualModel.localRotation);
                    Assert.That(tiltDeg, Is.EqualTo(r.expectedDeg).Within(4.0f),
                        $"Visual tilt ({tiltDeg:F1}°) should match {r.expectedDeg}° ramp (no old 18° cap).");
                }
            }
            finally
            {
                target.SetExternalControl(false);
            }
        }

        [UnityTest]
        public IEnumerator EnvironmentTest_PlaceholderTarget_RejectsNonTraversableSteepSlope()
        {
            yield return SceneManager.LoadSceneAsync("EnvironmentTest", LoadSceneMode.Single);
            yield return null;
            yield return new WaitForFixedUpdate();

            TerrainPlaceholderTarget target = Object.FindAnyObjectByType<TerrainPlaceholderTarget>();
            Assert.That(target, Is.Not.Null);
            target.SetExternalControl(true);

            // Build a 55° synthetic ramp wedge in front of the tank on the Environment layer.
            GameObject steepWedge = GameObject.CreatePrimitive(PrimitiveType.Cube);
            steepWedge.layer = LayerMask.NameToLayer("Environment");
            steepWedge.transform.position = new Vector3(136f, 3.0f, 128f);
            steepWedge.transform.rotation = Quaternion.Euler(0f, 0f, 55f);
            steepWedge.transform.localScale = new Vector3(10f, 1.0f, 8f);
            Physics.SyncTransforms();

            try
            {
                target.transform.position = new Vector3(128f, 2f, 128f);
                target.SetHeadingDirect(90f); // face +X toward 55° wedge
                target.SnapToGroundImmediate();

                for (int i = 0; i < 60; i++)
                {
                    target.SimulateStep(Vector2.up, 0.04f);
                }

                // Tank must stop cleanly before climbing the 55° wedge (wedge sits centered at x=136).
                Assert.That(target.transform.position.y, Is.LessThan(2.6f),
                    $"Tank climbed non-traversable 55° wedge to y={target.transform.position.y:F2} at x={target.transform.position.x:F2}.");
                Assert.That(target.transform.position.x, Is.LessThan(136f),
                    $"Tank penetrated/crossed non-traversable 55° wedge to x={target.transform.position.x:F2}.");
            }
            finally
            {
                Object.Destroy(steepWedge);
                target.SetExternalControl(false);
            }
        }

        [UnityTest]
        public IEnumerator EnvironmentTest_LeftRightInput_RotatesHullInPlaceWithoutSidewaysStrafing()
        {
            yield return SceneManager.LoadSceneAsync("EnvironmentTest", LoadSceneMode.Single);
            yield return null;
            yield return new WaitForFixedUpdate();

            TerrainPlaceholderTarget target = Object.FindAnyObjectByType<TerrainPlaceholderTarget>();
            Assert.That(target, Is.Not.Null);
            target.SetExternalControl(true);

            try
            {
                target.transform.position = new Vector3(128f, 2f, 128f);
                target.SetHeadingDirect(0f);
                target.SnapToGroundImmediate();
                Vector3 startPos = target.transform.position;

                // Right steer (D / RightArrow): rotates clockwise (+Y), zero sideways translation.
                for (int i = 0; i < 10; i++) target.SimulateStep(Vector2.right, 0.05f);
                Assert.That(Mathf.DeltaAngle(0f, target.HeadingDegrees), Is.GreaterThan(25f));
                Assert.That(Mathf.Abs(target.transform.position.x - startPos.x), Is.LessThan(0.01f));
                Assert.That(Mathf.Abs(target.transform.position.z - startPos.z), Is.LessThan(0.01f));

                // Left steer (A / LeftArrow): rotates counter-clockwise back toward 0°, zero sideways translation.
                float midYaw = target.HeadingDegrees;
                for (int i = 0; i < 20; i++) target.SimulateStep(Vector2.left, 0.05f);
                Assert.That(Mathf.DeltaAngle(midYaw, target.HeadingDegrees), Is.LessThan(-50f));
                Assert.That(Mathf.Abs(target.transform.position.x - startPos.x), Is.LessThan(0.01f));
                Assert.That(Mathf.Abs(target.transform.position.z - startPos.z), Is.LessThan(0.01f));
            }
            finally
            {
                target.SetExternalControl(false);
            }
        }

        [UnityTest]
        public IEnumerator EnvironmentTest_ForwardAndReverse_FollowCurrentHullHeading()
        {
            yield return SceneManager.LoadSceneAsync("EnvironmentTest", LoadSceneMode.Single);
            yield return null;
            yield return new WaitForFixedUpdate();

            TerrainPlaceholderTarget target = Object.FindAnyObjectByType<TerrainPlaceholderTarget>();
            Assert.That(target, Is.Not.Null);
            target.SetExternalControl(true);

            try
            {
                target.transform.position = new Vector3(128f, 2f, 128f);
                target.SetHeadingDirect(90f); // facing +X
                target.SnapToGroundImmediate();
                Vector3 start = target.transform.position;

                target.SimulateStep(Vector2.up, 0.5f);
                Vector3 afterFwd = target.transform.position;
                Assert.That(afterFwd.x - start.x, Is.EqualTo(target.MoveSpeed * 0.5f).Within(0.05f));
                Assert.That(Mathf.Abs(afterFwd.z - start.z), Is.LessThan(0.02f));

                target.SimulateStep(Vector2.down, 0.5f);
                Vector3 afterRev = target.transform.position;
                Assert.That(afterFwd.x - afterRev.x, Is.EqualTo(target.ReverseSpeed * 0.5f).Within(0.05f));
                Assert.That(Mathf.Abs(afterRev.z - start.z), Is.LessThan(0.02f));

                // Verify diagonal heading (35°)
                target.SetHeadingDirect(35f);
                Vector3 startDiag = target.transform.position;
                Vector3 expectedDir = Quaternion.Euler(0f, 35f, 0f) * Vector3.forward;
                target.SimulateStep(Vector2.up, 0.5f);
                Vector3 delta = target.transform.position - startDiag;
                delta.y = 0f;
                Assert.That(Vector3.Angle(delta.normalized, expectedDir), Is.LessThan(1.0f));
            }
            finally
            {
                target.SetExternalControl(false);
            }
        }

        [UnityTest]
        public IEnumerator EnvironmentTest_SimultaneousTurnAndMove_CurvesAlongHeading()
        {
            yield return SceneManager.LoadSceneAsync("EnvironmentTest", LoadSceneMode.Single);
            yield return null;
            yield return new WaitForFixedUpdate();

            TerrainPlaceholderTarget target = Object.FindAnyObjectByType<TerrainPlaceholderTarget>();
            Assert.That(target, Is.Not.Null);
            target.SetExternalControl(true);

            try
            {
                target.transform.position = new Vector3(128f, 2f, 128f);
                target.SetHeadingDirect(0f);
                target.SnapToGroundImmediate();
                Vector3 start = target.transform.position;

                Vector2 diagInput = PlayerInputSnapshot.NormalizeClamped(new Vector2(1f, 1f));
                for (int i = 0; i < 20; i++)
                {
                    target.SimulateStep(diagInput, 0.05f);
                }

                float turned = Mathf.DeltaAngle(0f, target.HeadingDegrees);
                Assert.That(turned, Is.GreaterThan(35f), "Simultaneous W+D must turn the hull right.");
                Assert.That(target.transform.position.z, Is.GreaterThan(start.z + 2.0f), "Simultaneous W+D must move forward.");
                Assert.That(target.transform.position.x, Is.GreaterThan(start.x + 1.0f), "Turning right while moving must curve toward +X.");
            }
            finally
            {
                target.SetExternalControl(false);
            }
        }

        [UnityTest]
        public IEnumerator EnvironmentTest_RotationNearObstacle_BlocksTurningIntoWall()
        {
            yield return SceneManager.LoadSceneAsync("EnvironmentTest", LoadSceneMode.Single);
            yield return null;
            yield return new WaitForFixedUpdate();

            TerrainPlaceholderTarget target = Object.FindAnyObjectByType<TerrainPlaceholderTarget>();
            Assert.That(target, Is.Not.Null);
            target.SetExternalControl(true);

            // Place a wall flush against the tank's right side (1.55 halfWidth + 0.25 gap + 0.5 wall half = +2.30 m).
            // Turning right (towards 90°) extends halfLength (2.25 m) into x=130.25, which must be blocked!
            GameObject sideWall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            sideWall.layer = LayerMask.NameToLayer("Environment");
            sideWall.transform.position = new Vector3(130.30f, 3.0f, 128f);
            sideWall.transform.localScale = new Vector3(1.0f, 4.0f, 8.0f);
            Physics.SyncTransforms();

            try
            {
                target.transform.position = new Vector3(128f, 2f, 128f);
                target.SetHeadingDirect(0f);
                target.SnapToGroundImmediate();

                for (int i = 0; i < 40; i++)
                {
                    target.SimulateStep(Vector2.right, 0.05f);
                }

                float turned = Mathf.DeltaAngle(0f, target.HeadingDegrees);
                Assert.That(turned, Is.LessThan(45f),
                    $"Hull rotated into adjacent side wall (yaw={target.HeadingDegrees:F1}°).");
            }
            finally
            {
                Object.Destroy(sideWall);
                target.SetExternalControl(false);
            }
        }

        [UnityTest]
        public IEnumerator EnvironmentTest_MovementAndRotationOnSlopes_PreservesSurfaceAlignment()
        {
            yield return SceneManager.LoadSceneAsync("EnvironmentTest", LoadSceneMode.Single);
            yield return null;
            yield return new WaitForFixedUpdate();

            Terrain terrain = Object.FindAnyObjectByType<Terrain>();
            TerrainPlaceholderTarget target = Object.FindAnyObjectByType<TerrainPlaceholderTarget>();
            Assert.That(terrain, Is.Not.Null);
            Assert.That(target, Is.Not.Null);
            target.SetExternalControl(true);

            try
            {
                float ty = terrain.SampleHeight(new Vector3(182f, 0f, 88f)) + terrain.transform.position.y;
                target.transform.position = new Vector3(182f, ty, 88f);
                target.SetHeadingDirect(90f); // facing uphill (+X)
                target.SnapToGroundImmediate();

                // Verify uphill tilt aligns world up with terrain normal
                Vector3 expectedNormal = terrain.terrainData.GetInterpolatedNormal(182f / 256f, 88f / 256f);
                Assert.That(Vector3.Angle(target.VisualModel.up, expectedNormal), Is.LessThan(5f));

                // Rotate 90° in place while on the 30° ramp (pitch -> roll seamlessly in world space)
                for (int i = 0; i < 30; i++)
                {
                    target.SimulateStep(Vector2.right, 0.05f);
                }

                Assert.That(Mathf.DeltaAngle(90f, target.HeadingDegrees), Is.GreaterThan(75f));
                Vector3 normalAfter = terrain.terrainData.GetInterpolatedNormal(
                    target.transform.position.x / 256f,
                    target.transform.position.z / 256f);
                Assert.That(Vector3.Angle(target.VisualModel.up, normalAfter), Is.LessThan(6f),
                    "Visual hull up vector must remain aligned with slope normal after rotating on ramp.");
            }
            finally
            {
                target.SetExternalControl(false);
            }
        }

        [UnityTest]
        public IEnumerator EnvironmentTest_CameraOrbit_RemainsIndependentOfHullRotation()
        {
            yield return SceneManager.LoadSceneAsync("EnvironmentTest", LoadSceneMode.Single);
            yield return null;
            yield return new WaitForFixedUpdate();

            TerrainPlaceholderTarget target = Object.FindAnyObjectByType<TerrainPlaceholderTarget>();
            ThirdPersonOrbitCamera cam = Object.FindAnyObjectByType<ThirdPersonOrbitCamera>();
            Assert.That(target, Is.Not.Null);
            Assert.That(cam, Is.Not.Null);

            target.SetExternalControl(true);
            cam.SetExternalControl(true);
            target.transform.position = new Vector3(128f, 2f, 128f);
            target.SetHeadingDirect(0f);
            target.SnapToGroundImmediate();
            cam.ResetView();
            cam.SetPoseDirect(yawDegrees: 35f, elevationDegrees: 22f, distance: 10f);
            // Allow camera zoom SmoothDamp to settle completely (independent of headless FPS).
            float settleElapsed = 0f;
            while (settleElapsed < 0.8f)
            {
                settleElapsed += Time.deltaTime;
                yield return null;
            }

            float camYawBefore = cam.YawDegrees;
            float camElevBefore = cam.ElevationDegrees;
            float camDistBefore = cam.Distance;
            Vector3 camPosBefore = cam.transform.position;

            try
            {
                for (int i = 0; i < 30; i++)
                {
                    target.SimulateStep(Vector2.right, 0.05f);
                    yield return null;
                }

                Assert.That(Mathf.DeltaAngle(0f, target.HeadingDegrees), Is.GreaterThan(45f));
                Assert.That(cam.YawDegrees, Is.EqualTo(camYawBefore).Within(0.01f));
                Assert.That(cam.ElevationDegrees, Is.EqualTo(camElevBefore).Within(0.01f));
                Assert.That(cam.Distance, Is.EqualTo(camDistBefore).Within(0.01f));
                Assert.That(Vector3.Distance(cam.transform.position, camPosBefore), Is.LessThan(0.05f));
            }
            finally
            {
                target.SetExternalControl(false);
                cam.SetExternalControl(false);
            }
        }

        [UnityTest]
        public IEnumerator EnvironmentTest_PauseAndFocusLoss_BlockRotationAndMovement()
        {
            yield return SceneManager.LoadSceneAsync("EnvironmentTest", LoadSceneMode.Single);
            yield return null;
            yield return new WaitForFixedUpdate();

            PlayerInputReader reader = Object.FindAnyObjectByType<PlayerInputReader>();
            TerrainPlaceholderTarget target = Object.FindAnyObjectByType<TerrainPlaceholderTarget>();
            Assert.That(reader, Is.Not.Null);
            Assert.That(target, Is.Not.Null);

            // Pause blocks both movement and hull rotation.
            Press(_keyboard.wKey);
            Press(_keyboard.dKey);
            yield return null;
            Press(_keyboard.escapeKey);
            yield return null;
            Release(_keyboard.escapeKey);

            Vector3 pausedPos = target.transform.position;
            float pausedYaw = target.HeadingDegrees;
            for (int i = 0; i < 5; i++) yield return null;

            Assert.That(Vector3.Distance(target.transform.position, pausedPos), Is.LessThan(0.001f));
            Assert.That(Mathf.Abs(Mathf.DeltaAngle(pausedYaw, target.HeadingDegrees)), Is.LessThan(0.01f));

            // Resume & focus loss keeps both frozen until released.
            Press(_keyboard.escapeKey);
            yield return null;
            Release(_keyboard.escapeKey);
            reader.SendMessage("OnApplicationFocus", false);
            yield return null;
            Vector3 unfocusedPos = target.transform.position;
            float unfocusedYaw = target.HeadingDegrees;
            reader.SendMessage("OnApplicationFocus", true);
            for (int i = 0; i < 5; i++) yield return null;

            Assert.That(Vector3.Distance(target.transform.position, unfocusedPos), Is.LessThan(0.001f));
            Assert.That(Mathf.Abs(Mathf.DeltaAngle(unfocusedYaw, target.HeadingDegrees)), Is.LessThan(0.01f));

            Release(_keyboard.wKey);
            Release(_keyboard.dKey);
            yield return null;
        }

        [UnityTest]
        public IEnumerator EnvironmentTest_Benchmark_ReportsActualTraversalMetricsAndResetsBetweenRuns()
        {
            yield return SceneManager.LoadSceneAsync("EnvironmentTest", LoadSceneMode.Single);
            yield return null;

            EnvironmentBenchmarkRunner runner = Object.FindAnyObjectByType<EnvironmentBenchmarkRunner>();
            TerrainPlaceholderTarget target = Object.FindAnyObjectByType<TerrainPlaceholderTarget>();
            ThirdPersonOrbitCamera cam = Object.FindAnyObjectByType<ThirdPersonOrbitCamera>();
            PlayerInputReader reader = Object.FindAnyObjectByType<PlayerInputReader>();
            Assert.That(runner, Is.Not.Null);
            Assert.That(target, Is.Not.Null);

            Vector3[] miniLoop =
            {
                new Vector3(120f, 2f, 128f),
                new Vector3(128f, 2f, 128f),
                new Vector3(120f, 2f, 128f)
            };

            runner.SetFileOutputEnabled(false, false);
            runner.Configure(target, cam, reader, miniLoop, runner.TerrainSeed, "mini_loop", 0.05f, 1.5f, 8f);
            runner.StartBenchmark();
            float waited = 0f;
            while ((runner.IsRunning || runner.IsFinalizing) && waited < 4f)
            {
                waited += Time.unscaledDeltaTime;
                yield return null;
            }

            Assert.That(runner.State, Is.EqualTo(BenchmarkState.Completed));
            Assert.That(runner.IsFinalizing, Is.False);
            Assert.That(target.ExternalControlActive, Is.False);
            Assert.That(runner.LastReport.actualHorizontalDistanceMeters, Is.GreaterThan(2.0f),
                "Benchmark must record real horizontal displacement during measurement.");
            Assert.That(runner.LastReport.waypointsReached, Is.GreaterThanOrEqualTo(1),
                "Benchmark must track reached waypoints on the mini loop.");
            Assert.That(runner.LastReport.meaningfulRouteTraversal, Is.True);

            // Second run must reset traversal counters cleanly (e.g., speed=0 yields 0 actual distance).
            float savedSpeed = target.MoveSpeed;
            target.ConfigureDrive(0f, 0f, 0f);
            try
            {
                runner.Configure(target, cam, reader, miniLoop, runner.TerrainSeed, "stationary_check", 0.05f, 0.3f, 8f);
                runner.StartBenchmark();
                waited = 0f;
                while ((runner.IsRunning || runner.IsFinalizing) && waited < 3f)
                {
                    waited += Time.unscaledDeltaTime;
                    yield return null;
                }

                Assert.That(runner.LastReport.actualHorizontalDistanceMeters, Is.EqualTo(0f).Within(0.01f),
                    "Actual displacement must be 0 when target cannot move (not commanded speed * dt).");
                Assert.That(runner.LastReport.waypointsReached, Is.EqualTo(0));
                Assert.That(runner.LastReport.completedRouteLaps, Is.EqualTo(0));
                Assert.That(runner.LastReport.meaningfulRouteTraversal, Is.False);
            }
            finally
            {
                target.ConfigureDrive(savedSpeed, 5.5f, 60f);
            }
        }

        [UnityTest]
        public IEnumerator EnvironmentTest_Benchmark_RestoresControlOnDisableAndOutputFailure()
        {
            yield return SceneManager.LoadSceneAsync("EnvironmentTest", LoadSceneMode.Single);
            yield return null;

            EnvironmentBenchmarkRunner runner = Object.FindAnyObjectByType<EnvironmentBenchmarkRunner>();
            TerrainPlaceholderTarget target = Object.FindAnyObjectByType<TerrainPlaceholderTarget>();
            ThirdPersonOrbitCamera cam = Object.FindAnyObjectByType<ThirdPersonOrbitCamera>();
            PlayerInputReader reader = Object.FindAnyObjectByType<PlayerInputReader>();
            Assert.That(runner, Is.Not.Null);
            Assert.That(target, Is.Not.Null);

            Vector3 savedPos = target.transform.position;
            Quaternion savedRot = target.transform.rotation;

            // 1. Disabling runner mid-benchmark must restore player control and saved pose/rotation.
            runner.SetFileOutputEnabled(false, false);
            runner.StartBenchmark();
            Assert.That(target.ExternalControlActive, Is.True);
            yield return null;

            // Attempting to restart while running must be ignored safely.
            BenchmarkState stateBefore = runner.State;
            runner.StartBenchmark();
            Assert.That(runner.State, Is.EqualTo(stateBefore));

            runner.enabled = false;
            yield return null;
            Assert.That(runner.IsRunning, Is.False);
            Assert.That(runner.IsFinalizing, Is.False);
            Assert.That(runner.State, Is.EqualTo(BenchmarkState.Cancelled));
            Assert.That(target.ExternalControlActive, Is.False);
            Assert.That(Vector3.Distance(target.transform.position, savedPos), Is.LessThan(0.05f));
            Assert.That(Quaternion.Angle(target.transform.rotation, savedRot), Is.LessThan(0.5f));
            runner.enabled = true;

            // 2. Output failure (pointing output directory at an existing regular file path) must still restore control.
            string blockingFile = System.IO.Path.GetTempFileName();
            try
            {
                runner.SetFileOutputEnabled(true, false);
                runner.SetOutputDirectoryOverride(blockingFile);
                runner.Configure(target, cam, reader, runner.RouteWaypoints, runner.TerrainSeed, "fail_io", 0.05f, 0.1f, 8f);
                LogAssert.Expect(LogType.Error, new Regex(@"Failed to write benchmark output files"));
                runner.StartBenchmark();

                float waited = 0f;
                while ((runner.IsRunning || runner.IsFinalizing) && waited < 3f)
                {
                    waited += Time.unscaledDeltaTime;
                    yield return null;
                }

                Assert.That(runner.IsFinalizing, Is.False);
                Assert.That(target.ExternalControlActive, Is.False, "Output failure must not leave player controls locked.");
                Assert.That(Vector3.Distance(target.transform.position, savedPos), Is.LessThan(0.05f));
            }
            finally
            {
                runner.SetOutputDirectoryOverride(null);
                runner.SetFileOutputEnabled(false, false);
                if (System.IO.File.Exists(blockingFile))
                {
                    System.IO.File.Delete(blockingFile);
                }
            }
        }
    }
}
