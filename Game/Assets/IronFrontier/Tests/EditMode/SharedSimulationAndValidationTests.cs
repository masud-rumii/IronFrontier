using System.IO;
using System.Text.RegularExpressions;
using IronFrontier.Editor;
using IronFrontier.Networking;
using IronFrontier.Simulation;
using IronFrontier.UI;
using NUnit.Framework;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace IronFrontier.Tests.EditMode
{
    public sealed class SharedSimulationAndValidationTests
    {
        private sealed class MockEnvironmentProbe : IVehicleEnvironmentProbe
        {
            public bool GroundAvailable = true;
            public float GroundY = 2.0f;
            public Vector3 GroundNormal = Vector3.up;
            public bool BlockRotation;
            public bool BlockSweep;
            public float SweepHitDistance = 0.5f;
            public Vector3 SweepHitNormal = Vector3.back;
            public bool BlockSteepSlope;
            public Vector3 SteepNormal = new Vector3(-0.82f, 0.57f, 0f);

            public bool TrySampleSinglePoint(Vector3 pos, bool allowFallback, float minNormalY, out float y, out Vector3 normal)
            {
                y = GroundY;
                normal = GroundNormal;
                return GroundAvailable;
            }

            public bool IsFootprintBlocked(Vector3 pos, float yaw, Vector3 halfExtents, float height) => BlockRotation;

            public bool SweepBox(Vector3 origin, Vector3 halfExtents, Vector3 dir, Quaternion orientation, float maxDist, float minNormalY, out float hitDist, out Vector3 hitNormal)
            {
                hitDist = SweepHitDistance;
                hitNormal = SweepHitNormal;
                return BlockSweep;
            }

            public bool ProbeSteepPoint(Vector3 probePos, float refY, float minNormalY, out Vector3 steepNormal)
            {
                steepNormal = SteepNormal;
                return BlockSteepSlope;
            }
        }

        [Test]
        public void VehicleKinematicSimulator_ForwardReverseRotateAndSimultaneousTurn()
        {
            var probe = new MockEnvironmentProbe();
            var cfg = new VehicleSimulationConfig { moveSpeed = 8f, reverseSpeed = 5.5f, rotationSpeedDegreesPerSecond = 60f, heightSmoothTime = 0f };
            var sim = new VehicleKinematicSimulator(cfg, probe);
            sim.ResetState(new Vector3(128f, 2f, 128f), 0f, snapToGround: true);

            // Forward along +Z
            for (uint i = 1; i <= 60; i++) sim.Step(new VehicleCommand(i, 1f, 0f), 1f / 60f);
            Assert.That(sim.Position.z, Is.EqualTo(136f).Within(0.05f));
            Assert.That(Mathf.Abs(sim.Position.x - 128f), Is.LessThan(0.01f));

            // Reverse along -Z
            for (uint i = 61; i <= 120; i++) sim.Step(new VehicleCommand(i, -1f, 0f), 1f / 60f);
            Assert.That(sim.Position.z, Is.EqualTo(130.5f).Within(0.05f));

            // Rotate in place (no sideways strafing)
            Vector3 beforeTurn = sim.Position;
            for (uint i = 121; i <= 180; i++) sim.Step(new VehicleCommand(i, 0f, 1f), 1f / 60f);
            Assert.That(Mathf.DeltaAngle(0f, sim.YawDegrees), Is.EqualTo(60f).Within(0.5f));
            Assert.That(Vector3.Distance(beforeTurn, sim.Position), Is.LessThan(0.001f));

            // Simultaneous turn + move curves in +X/+Z
            Vector3 beforeCurve = sim.Position;
            for (uint i = 181; i <= 240; i++) sim.Step(new VehicleCommand(i, 0.7f, 0.7f), 1f / 60f);
            Assert.That(Mathf.DeltaAngle(60f, sim.YawDegrees), Is.GreaterThan(35f));
            Assert.That(sim.Position.x, Is.GreaterThan(beforeCurve.x + 2f));
        }

        [Test]
        public void VehicleKinematicSimulator_IsRepeatableAcrossIdenticalFixedTickSequences()
        {
            var probeA = new MockEnvironmentProbe();
            var probeB = new MockEnvironmentProbe();
            var cfg = new VehicleSimulationConfig();
            var a = new VehicleKinematicSimulator(cfg, probeA);
            var b = new VehicleKinematicSimulator(cfg, probeB);
            a.ResetState(new Vector3(100f, 2f, 100f), 15f, true);
            b.ResetState(new Vector3(100f, 2f, 100f), 15f, true);

            for (uint i = 1; i <= 120; i++)
            {
                var cmd = new VehicleCommand(i, i < 80 ? 1f : -0.5f, i < 40 ? 0.4f : -0.6f);
                a.Step(cmd, 1f / 60f);
                b.Step(cmd, 1f / 60f);
            }

            Assert.That(a.CurrentState, Is.EqualTo(b.CurrentState));
        }

        [Test]
        public void VehicleKinematicSimulator_HandlesObstacleSlopeBoundaryAndGroundFailure()
        {
            var probe = new MockEnvironmentProbe();
            var cfg = new VehicleSimulationConfig { arenaMin = Vector2.zero, arenaMax = new Vector2(40f, 40f), boundaryMargin = 4f };
            var sim = new VehicleKinematicSimulator(cfg, probe);
            sim.ResetState(new Vector3(20f, 2f, 20f), 0f, true);

            // Rotation blocked
            probe.BlockRotation = true;
            sim.Step(new VehicleCommand(1, 0f, 1f), 1f / 60f);
            Assert.That(sim.YawDegrees, Is.EqualTo(0f).Within(0.01f));
            probe.BlockRotation = false;

            // Steep slope blocked
            probe.BlockSteepSlope = true;
            Vector3 pBefore = sim.Position;
            sim.Step(new VehicleCommand(2, 1f, 0f), 1f / 60f);
            Assert.That(sim.Position.z, Is.EqualTo(pBefore.z).Within(0.01f));
            probe.BlockSteepSlope = false;

            // Obstacle sweep stops movement
            probe.BlockSweep = true;
            probe.SweepHitDistance = 0f;
            sim.Step(new VehicleCommand(3, 1f, 0f), 1f / 60f);
            Assert.That(sim.Position.z, Is.EqualTo(pBefore.z).Within(0.01f));
            probe.BlockSweep = false;

            // Boundary clamp
            sim.SetPoseDirect(new Vector3(38f, 2f, 38f), 0f);
            sim.Step(new VehicleCommand(4, 1f, 0f), 1f / 60f);
            Assert.That(sim.Position.x, Is.LessThanOrEqualTo(36.01f));
            Assert.That(sim.Position.z, Is.LessThanOrEqualTo(36.01f));

            // Ground failure logs once and holds fallback height
            probe.GroundAvailable = false;
            LogAssert.Expect(LogType.Warning, new Regex(@"ground query failed"));
            sim.Step(new VehicleCommand(5, 0f, 0f), 1f / 60f);
            sim.Step(new VehicleCommand(6, 0f, 0f), 1f / 60f);
            Assert.That(sim.WarnedGroundFailure, Is.True);
            Assert.That(float.IsNaN(sim.Position.y), Is.False);
        }

        [Test]
        public void LocalVehicleAuthority_BoundedCatchUpPreventsRunawayOrDoubleStepping()
        {
            var probe = new MockEnvironmentProbe();
            var cfg = new VehicleSimulationConfig { fixedTickRate = 60, maxCatchUpSteps = 4 };
            var sim = new VehicleKinematicSimulator(cfg, probe);
            sim.ResetState(new Vector3(128f, 2f, 128f), 0f, true);
            var auth = new LocalVehicleAuthority(sim);

            auth.SubmitCommand(new VehicleCommand(1, 1f, 0f));
            int steps = auth.Advance(10.0f); // huge stall must cap at maxCatchUpSteps (4)
            Assert.That(steps, Is.EqualTo(4));
            Assert.That(sim.Tick, Is.EqualTo(4u));

            // Explicit StepFixed advances exactly 1 tick
            auth.StepFixed(new VehicleCommand(2, 0f, 1f));
            Assert.That(sim.Tick, Is.EqualTo(5u));
        }

        [Test]
        public void VehicleCommandValidator_EnforcesOwnerFiniteRangeSequenceWrapRateAndTimeout()
        {
            var v = new VehicleCommandValidator(expectedOwnerClientId: 7, maxCommandsPerSecond: 3, staleInputTimeoutSeconds: 0.25);

            Assert.That(v.ValidateAndAccept(9, new VehicleCommand(1, 0f, 0f), 1.0, out CommandRejectReason r), Is.False);
            Assert.That(r, Is.EqualTo(CommandRejectReason.UnauthorizedOwner));

            Assert.That(v.ValidateAndAccept(7, new VehicleCommand(1, float.NaN, 0f), 1.0, out r), Is.False);
            Assert.That(r, Is.EqualTo(CommandRejectReason.NonFiniteValue));

            Assert.That(v.ValidateAndAccept(7, new VehicleCommand(1, float.PositiveInfinity, 0f), 1.0, out r), Is.False);
            Assert.That(r, Is.EqualTo(CommandRejectReason.NonFiniteValue));

            Assert.That(v.ValidateAndAccept(7, new VehicleCommand(1, 1.5f, 0f), 1.0, out r), Is.False);
            Assert.That(r, Is.EqualTo(CommandRejectReason.OutOfRange));

            // Valid sequence acceptance & duplicate/stale rejection
            Assert.That(v.ValidateAndAccept(7, new VehicleCommand(uint.MaxValue - 1, 0.5f, 0f), 1.0, out r), Is.True);
            Assert.That(v.ValidateAndAccept(7, new VehicleCommand(uint.MaxValue - 1, 0.5f, 0f), 1.05, out r), Is.False);
            Assert.That(r, Is.EqualTo(CommandRejectReason.StaleOrDuplicateSequence));

            // Wraparound uint.MaxValue -> 0 -> 1 must be accepted as newer!
            Assert.That(v.ValidateAndAccept(7, new VehicleCommand(0u, 0.5f, 0f), 1.10, out r), Is.True);
            Assert.That(v.ValidateAndAccept(7, new VehicleCommand(1u, 0.5f, 0f), 1.15, out r), Is.True);

            // 4th command within same 1s window hits rate limit (max=3)
            Assert.That(v.ValidateAndAccept(7, new VehicleCommand(2u, 0.5f, 0f), 1.20, out r), Is.False);
            Assert.That(r, Is.EqualTo(CommandRejectReason.RateLimited));

            // Timeout detection
            Assert.That(v.IsTimedOut(1.30), Is.False);
            Assert.That(v.IsTimedOut(1.50), Is.True);

            // Reset clears sequence, rate, and rejection counters
            v.Reset(42);
            Assert.That(v.ExpectedOwnerClientId, Is.EqualTo(42UL));
            Assert.That(v.HasAcceptedCommand, Is.False);
            Assert.That(v.RejectedCount, Is.EqualTo(0));
        }

        [Test]
        public void SnapshotInterpolator_HandlesLateInitialStaleTicksInterpolationAndReset()
        {
            var interp = new SnapshotInterpolator();
            Assert.That(interp.Evaluate(1.0, out _, out _, out _), Is.False);

            // Initial snapshot
            Assert.That(interp.Push(new VehicleStateSnapshot(10, new Vector3(0f, 0f, 0f), 0f, Quaternion.identity, true, 1), 1.0), Is.True);
            Assert.That(interp.Evaluate(0.5, out Vector3 p0, out _, out _), Is.True);
            Assert.That(p0, Is.EqualTo(Vector3.zero));

            // Stale / duplicate tick rejected
            Assert.That(interp.Push(new VehicleStateSnapshot(10, new Vector3(99f, 0f, 0f), 0f, Quaternion.identity, true, 1), 1.1), Is.False);
            Assert.That(interp.Push(new VehicleStateSnapshot(8, new Vector3(99f, 0f, 0f), 0f, Quaternion.identity, true, 1), 1.1), Is.False);

            // Second snapshot at t=2.0 -> midpoint interpolation at t=1.5
            Assert.That(interp.Push(new VehicleStateSnapshot(20, new Vector3(10f, 0f, 0f), 90f, Quaternion.identity, true, 2), 2.0), Is.True);
            Assert.That(interp.Evaluate(1.5, out Vector3 pMid, out float yawMid, out _), Is.True);
            Assert.That(pMid.x, Is.EqualTo(5f).Within(0.01f));
            Assert.That(yawMid, Is.EqualTo(45f).Within(0.1f));

            interp.Reset();
            Assert.That(interp.HasSample, Is.False);
            Assert.That(interp.BufferedCount, Is.EqualTo(0));
        }

        [Test]
        public void SimulationAssembly_HasZeroDependenciesOnNetworkingInputCameraUiOrEditor()
        {
            string asmdefPath = Path.Combine(
                Path.GetDirectoryName(Application.dataPath) ?? ".",
                "Assets/IronFrontier/Runtime/Simulation/IronFrontier.Runtime.Simulation.asmdef");
            string json = File.ReadAllText(asmdefPath);
            Assert.That(json, Does.Not.Contain("Networking"));
            Assert.That(json, Does.Not.Contain("Netcode"));
            Assert.That(json, Does.Not.Contain("Transport"));
            Assert.That(json, Does.Not.Contain("InputSystem"));
            Assert.That(json, Does.Not.Contain("UnityEngine.UI"));
            Assert.That(json, Does.Not.Contain("Editor"));
            Assert.That(json, Does.Not.Contain("Entities"));
        }

        [Test]
        public void NetworkTestScene_BuildSettingsAndLoopbackConfig_AreValid()
        {
            EditorBuildSettingsScene[] scenes = EditorBuildSettings.scenes;
            Assert.That(scenes.Length, Is.GreaterThanOrEqualTo(4));
            Assert.That(scenes[0].path, Is.EqualTo(NetworkTestSetup.BootstrapScenePath));
            Assert.That(scenes[1].path, Is.EqualTo(NetworkTestSetup.FoundationTestScenePath));
            Assert.That(scenes[2].path, Is.EqualTo(NetworkTestSetup.EnvironmentTestScenePath));
            Assert.That(scenes[3].path, Is.EqualTo(NetworkTestSetup.NetworkTestScenePath));
            Assert.That(scenes[3].enabled, Is.True);

            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(NetworkTestSetup.NetworkTankPrefabPath);
            Assert.That(prefab, Is.Not.Null);
            Assert.That(prefab.GetComponent<NetworkObject>(), Is.Not.Null);
            Assert.That(prefab.GetComponent<NetworkVehicleAuthority>(), Is.Not.Null);

            Scene prev = SceneManager.GetActiveScene();
            Scene opened = EditorSceneManager.OpenScene(NetworkTestSetup.NetworkTestScenePath, OpenSceneMode.Additive);
            try
            {
                UnityTransport utp = FindInScene<UnityTransport>(opened);
                NetworkManager nm = FindInScene<NetworkManager>(opened);
                NetworkSessionController session = FindInScene<NetworkSessionController>(opened);
                NetworkStatusHud hud = FindInScene<NetworkStatusHud>(opened);

                Assert.That(utp, Is.Not.Null);
                Assert.That(nm, Is.Not.Null);
                Assert.That(session, Is.Not.Null);
                Assert.That(hud, Is.Not.Null);
                Assert.That(utp.ConnectionData.Address, Is.EqualTo(NetworkSessionController.LoopbackAddress));
                Assert.That(utp.ConnectionData.ServerListenAddress, Is.EqualTo(NetworkSessionController.LoopbackAddress));
                Assert.That(nm.NetworkConfig.TickRate, Is.EqualTo(60U));
                Assert.That(nm.NetworkConfig.PlayerPrefab, Is.EqualTo(prefab));

                foreach (GameObject root in opened.GetRootGameObjects())
                {
                    foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                    {
                        Assert.That(GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject), Is.EqualTo(0),
                            $"Missing script on {t.name}");
                    }

                    foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
                    {
                        Assert.That(r.sharedMaterial, Is.Not.Null);
                        Assert.That(r.sharedMaterial.shader.name, Is.Not.EqualTo("Hidden/InternalErrorShader"));
                    }
                }
            }
            finally
            {
                if (opened.IsValid() && opened != prev) EditorSceneManager.CloseScene(opened, true);
            }
        }

        [Test]
        public void VehicleFootprintCollision_PreventsForwardReverseHeadOnAndRotationOverlap()
        {
            var probe = new MockEnvironmentProbe();
            var cfg = new VehicleSimulationConfig
            {
                moveSpeed = 8f,
                reverseSpeed = 5.5f,
                rotationSpeedDegreesPerSecond = 60f,
                footprintHalfWidth = 1.75f,
                footprintHalfLength = 2.55f,
                collisionHeight = 1.2f,
                collisionBoxHalfHeight = 0.6f,
                collisionSkin = 0.08f,
                heightSmoothTime = 0f,
                arenaMin = new Vector2(-40f, -40f),
                arenaMax = new Vector2(40f, 40f)
            };

            // Forward collision into stationary target directly ahead along +Z (same ground plane y = 2.0)
            var mover = new VehicleKinematicSimulator(cfg, probe);
            mover.ResetState(new Vector3(0f, 2f, 0f), 0f, snapToGround: true);
            var stationary = new System.Collections.Generic.List<VehicleFootprint>
            {
                VehicleFootprint.FromPose(2, new Vector3(0f, 2f, 7.0f), 0f, cfg)
            };
            for (uint i = 1; i <= 120; i++)
            {
                mover.Step(new VehicleCommand(i, 1f, 0f), 1f / 60f, selfId: 1, otherVehicles: stationary);
            }

            Assert.That(
                VehicleFootprintCollision.TryComputeOverlap(
                    VehicleFootprint.FromState(1, mover.CurrentState, cfg),
                    stationary[0],
                    padding: 0f,
                    out float forwardDepth,
                    out _),
                Is.False,
                $"Forward hull overlapped stationary vehicle by {forwardDepth:F4} m.");
            Assert.That(mover.Position.z, Is.LessThan(7.0f - cfg.footprintHalfLength * 2f + 0.01f));

            // Vertical separation (e.g. overpass/different elevation) does not trigger collision
            var lowerLayer = new System.Collections.Generic.List<VehicleFootprint>
            {
                VehicleFootprint.FromPose(3, new Vector3(0f, 0f, 7.0f), 0f, cfg)
            };
            Assert.That(
                VehicleFootprintCollision.OverlapsAny(
                    VehicleFootprint.FromPose(1, new Vector3(0f, 2f, 7.0f), 0f, cfg),
                    lowerLayer,
                    ignoreId: 1,
                    padding: 0f),
                Is.False,
                "Vehicles separated vertically by 2.0 m should not collide.");

            // Reverse collision into stationary target directly behind along -Z
            mover.ResetState(new Vector3(0f, 2f, 14.0f), 0f, snapToGround: true);
            for (uint i = 1; i <= 120; i++)
            {
                mover.Step(new VehicleCommand(i, -1f, 0f), 1f / 60f, selfId: 1, otherVehicles: stationary);
            }

            Assert.That(
                VehicleFootprintCollision.OverlapsAny(VehicleFootprint.FromState(1, mover.CurrentState, cfg), stationary, ignoreId: 1, padding: 0f),
                Is.False,
                "Reverse hull overlapped stationary vehicle.");

            // Head-on simultaneous tick resolution (deterministic ascending ID order)
            var a = new VehicleKinematicSimulator(cfg, probe);
            var b = new VehicleKinematicSimulator(cfg, probe);
            a.ResetState(new Vector3(0f, 2f, -6f), 0f, snapToGround: true);
            b.ResetState(new Vector3(0f, 2f, 6f), 180f, snapToGround: true);
            var sharedList = new System.Collections.Generic.List<VehicleFootprint>(2)
            {
                VehicleFootprint.FromState(1, a.CurrentState, cfg),
                VehicleFootprint.FromState(2, b.CurrentState, cfg)
            };
            for (uint i = 1; i <= 120; i++)
            {
                a.Step(new VehicleCommand(i, 1f, 0f), 1f / 60f, selfId: 1, otherVehicles: sharedList);
                sharedList[0] = VehicleFootprint.FromState(1, a.CurrentState, cfg);
                b.Step(new VehicleCommand(i, 1f, 0f), 1f / 60f, selfId: 2, otherVehicles: sharedList);
                sharedList[1] = VehicleFootprint.FromState(2, b.CurrentState, cfg);
            }

            Assert.That(
                VehicleFootprintCollision.TryComputeOverlap(sharedList[0], sharedList[1], padding: 0f, out float headOnDepth, out _),
                Is.False,
                $"Head-on vehicles overlapped by {headOnDepth:F4} m.");
            Assert.That(a.Position.z, Is.LessThan(b.Position.z));

            // Rotation near another vehicle stops before corners intersect
            var rotator = new VehicleKinematicSimulator(cfg, probe);
            rotator.ResetState(new Vector3(-3.8f, 2f, 0f), 0f, snapToGround: true);
            var sideBlock = new System.Collections.Generic.List<VehicleFootprint>
            {
                VehicleFootprint.FromPose(2, new Vector3(0f, 2f, 0f), 0f, cfg)
            };
            for (uint i = 1; i <= 120; i++)
            {
                rotator.Step(new VehicleCommand(i, 0f, 1f), 1f / 60f, selfId: 1, otherVehicles: sideBlock);
            }

            Assert.That(
                VehicleFootprintCollision.OverlapsAny(VehicleFootprint.FromState(1, rotator.CurrentState, cfg), sideBlock, ignoreId: 1, padding: 0f),
                Is.False,
                "Rotating hull intersected adjacent vehicle.");
            Assert.That(Mathf.DeltaAngle(0f, rotator.YawDegrees), Is.LessThan(65f),
                "Rotation should halt before full broadside penetration.");

            // Initial penetration recovery allows backing out without deadlock
            var trapped = new VehicleKinematicSimulator(cfg, probe);
            trapped.ResetState(new Vector3(0f, 2f, 5.2f), 0f, snapToGround: true);
            float initialOverlap = VehicleFootprintCollision.GetMaxOverlapDepth(
                VehicleFootprint.FromState(1, trapped.CurrentState, cfg), stationary, ignoreId: 1, padding: cfg.collisionSkin, out _);
            Assert.That(initialOverlap, Is.GreaterThan(0.5f));
            for (uint i = 1; i <= 60; i++)
            {
                trapped.Step(new VehicleCommand(i, -1f, 0f), 1f / 60f, selfId: 1, otherVehicles: stationary);
            }

            float finalOverlap = VehicleFootprintCollision.GetMaxOverlapDepth(
                VehicleFootprint.FromState(1, trapped.CurrentState, cfg), stationary, ignoreId: 1, padding: 0f, out _);
            Assert.That(finalOverlap, Is.EqualTo(0f).Within(0.001f), "Vehicle must escape initial penetration without deadlock.");
        }

        [Test]
        public void VehicleFootprintCollision_AllowsRotationAndEscapeAwayFromNearContactCorners()
        {
            var probe = new MockEnvironmentProbe();
            var cfg = new VehicleSimulationConfig
            {
                moveSpeed = 8f,
                reverseSpeed = 5.5f,
                rotationSpeedDegreesPerSecond = 60f,
                footprintHalfWidth = 1.75f,
                footprintHalfLength = 2.55f,
                collisionHeight = 1.2f,
                collisionBoxHalfHeight = 0.6f,
                collisionSkin = 0.08f,
                heightSmoothTime = 0f,
                arenaMin = new Vector2(-40f, -40f),
                arenaMax = new Vector2(40f, 40f)
            };

            var anchor = new System.Collections.Generic.List<VehicleFootprint>
            {
                VehicleFootprint.FromPose(2, new Vector3(0f, 2f, 0f), 0f, cfg)
            };

            // Case A: Near-contact diagonal corner just outside the 0.08 m skin (yaw=30).
            // Turning toward anchor (-1 deg) must be blocked; turning away (+1 deg) must succeed immediately.
            var sim = new VehicleKinematicSimulator(cfg, probe);
            sim.ResetState(new Vector3(4.1835f, 2f, 4.1835f), 30f, snapToGround: true);
            Assert.That(
                VehicleFootprintCollision.OverlapsAny(VehicleFootprint.FromState(1, sim.CurrentState, cfg), anchor, 1, cfg.collisionSkin),
                Is.False);

            sim.Step(new VehicleCommand(1, 0f, -1f), 1f / 60f, selfId: 1, otherVehicles: anchor);
            Assert.That(Mathf.DeltaAngle(30f, sim.YawDegrees), Is.EqualTo(0f).Within(0.01f),
                "Rotating corner into adjacent vehicle skin should be blocked.");

            sim.Step(new VehicleCommand(2, 0f, 1f), 1f / 60f, selfId: 1, otherVehicles: anchor);
            Assert.That(Mathf.DeltaAngle(30f, sim.YawDegrees), Is.EqualTo(1f).Within(0.05f),
                "Rotating away from near-contact corner must succeed without reversing.");

            // Case B: Slightly grazed inside the 0.08 m skin near tangency (ov0 = 0.00476 m, phys = 0.0 m).
            // Rotating +1 deg reduces overlap by ~0.00031 m (< old 0.0005 m hysteresis) and must now be allowed.
            sim.ResetState(new Vector3(1.8825f, 2f, 5.1722f), 2f, snapToGround: true);
            float grazeOv0 = VehicleFootprintCollision.GetMaxOverlapDepth(
                VehicleFootprint.FromState(1, sim.CurrentState, cfg), anchor, 1, cfg.collisionSkin, out _);
            float grazePhys0 = VehicleFootprintCollision.GetMaxOverlapDepth(
                VehicleFootprint.FromState(1, sim.CurrentState, cfg), anchor, 1, 0f, out _);
            Assert.That(grazeOv0, Is.GreaterThan(0.004f));
            Assert.That(grazePhys0, Is.EqualTo(0f));

            sim.Step(new VehicleCommand(3, 0f, 1f), 1f / 60f, selfId: 1, otherVehicles: anchor);
            float grazeOv1 = VehicleFootprintCollision.GetMaxOverlapDepth(
                VehicleFootprint.FromState(1, sim.CurrentState, cfg), anchor, 1, cfg.collisionSkin, out _);
            Assert.That(Mathf.DeltaAngle(2f, sim.YawDegrees), Is.GreaterThan(0.4f),
                "Strictly separating rotation away from near-tangency corner must not be falsely rejected.");
            Assert.That(grazeOv1, Is.LessThan(grazeOv0));

            // Case C: Flush nose-to-nose contact (z = 5.18 m, yaw = 180).
            // Because rectangular corner radius (3.093 m) exceeds halfLength (2.55 m), in-place rotation
            // legitimately swings a front corner into anchor's skin until the tank reverses briefly.
            sim.ResetState(new Vector3(0f, 2f, 5.18f), 180f, snapToGround: true);
            sim.Step(new VehicleCommand(4, 0f, 1f), 1f / 60f, selfId: 1, otherVehicles: anchor);
            Assert.That(Mathf.DeltaAngle(180f, sim.YawDegrees), Is.EqualTo(0f).Within(0.01f),
                "In-place turn while flush nose-to-nose legitimately clips corner radius.");
            sim.Step(new VehicleCommand(5, 0f, -1f), 1f / 60f, selfId: 1, otherVehicles: anchor);
            Assert.That(Mathf.DeltaAngle(180f, sim.YawDegrees), Is.EqualTo(0f).Within(0.01f));

            // Reversing creates clearance for the corner arc to swing free.
            for (uint i = 6; i <= 15; i++)
            {
                sim.Step(new VehicleCommand(i, -1f, 0f), 1f / 60f, selfId: 1, otherVehicles: anchor);
            }

            sim.Step(new VehicleCommand(16, 0f, 1f), 1f / 60f, selfId: 1, otherVehicles: anchor);
            Assert.That(Mathf.DeltaAngle(180f, sim.YawDegrees), Is.EqualTo(1f).Within(0.05f),
                "Rotation must succeed cleanly once reverse clearance frees the corner arc.");
        }

        [Test]
        public void VehicleFootprintCollision_NearContactEscapesMultiVehicleSlidesAndCombinedInput()
        {
            var probe = new MockEnvironmentProbe();
            var cfg = new VehicleSimulationConfig
            {
                moveSpeed = 8f,
                reverseSpeed = 5.5f,
                rotationSpeedDegreesPerSecond = 60f,
                footprintHalfWidth = 1.75f,
                footprintHalfLength = 2.55f,
                collisionHeight = 1.2f,
                collisionBoxHalfHeight = 0.6f,
                collisionSkin = 0.08f,
                heightSmoothTime = 0f,
                arenaMin = new Vector2(-40f, -40f),
                arenaMax = new Vector2(40f, 40f)
            };

            // 1. Parallel skin graze (phys gap = 0.075 m, skin overlap = 0.005 m):
            // W and S must both move cleanly without getting trapped while maintaining 0 physical overlap.
            var anchor0 = new System.Collections.Generic.List<VehicleFootprint>
            {
                VehicleFootprint.FromPose(2, new Vector3(0f, 2f, 0f), 0f, cfg)
            };
            var sim = new VehicleKinematicSimulator(cfg, probe);
            sim.ResetState(new Vector3(3.575f, 2f, 0f), 0f, snapToGround: true);
            sim.Step(new VehicleCommand(1, 1f, 0f), 1f / 60f, selfId: 1, otherVehicles: anchor0);
            Assert.That(sim.Position.z, Is.GreaterThan(0.10f), "Forward (W) parallel to grazed skin must not be deadlocked.");
            Assert.That(VehicleFootprintCollision.OverlapsAny(VehicleFootprint.FromState(1, sim.CurrentState, cfg), anchor0, 1, 0f), Is.False);

            sim.ResetState(new Vector3(3.575f, 2f, 0f), 0f, snapToGround: true);
            sim.Step(new VehicleCommand(2, -1f, 0f), 1f / 60f, selfId: 1, otherVehicles: anchor0);
            Assert.That(sim.Position.z, Is.LessThan(-0.07f), "Reverse (S) parallel to grazed skin must not be deadlocked.");
            Assert.That(VehicleFootprintCollision.OverlapsAny(VehicleFootprint.FromState(1, sim.CurrentState, cfg), anchor0, 1, 0f), Is.False);

            // 2. Perpendicular near-contact graze (deltaYaw = 90.06 deg, skinOv = 0.0198 m, phys = 0.0 m):
            // W, S, and small-angle A rotation must all be allowed without deadlocking.
            var anchorPerp = new System.Collections.Generic.List<VehicleFootprint>
            {
                VehicleFootprint.FromPose(2, Vector3.up * 2f, 260.6989f, cfg)
            };
            sim.ResetState(new Vector3(-4.415808f, 2f, -0.021998f), 350.7564f, snapToGround: true);
            sim.Step(new VehicleCommand(3, -1f, 0f), 1f / 60f, selfId: 1, otherVehicles: anchorPerp);
            Assert.That(Vector3.Distance(sim.Position, new Vector3(-4.415808f, 2f, -0.021998f)), Is.GreaterThan(0.05f),
                "Reverse (S) in perpendicular skin graze must escape cleanly.");
            Assert.That(VehicleFootprintCollision.OverlapsAny(VehicleFootprint.FromState(1, sim.CurrentState, cfg), anchorPerp, 1, 0f), Is.False);

            sim.ResetState(new Vector3(-4.415808f, 2f, -0.021998f), 350.7564f, snapToGround: true);
            sim.Step(new VehicleCommand(4, 0f, -1f), 1f / 60f, selfId: 1, otherVehicles: anchorPerp);
            Assert.That(Mathf.Abs(Mathf.DeltaAngle(350.7564f, sim.YawDegrees)), Is.GreaterThan(0.04f),
                "Fine-angle rotation (A) away from perpendicular corner graze must succeed.");
            Assert.That(VehicleFootprintCollision.OverlapsAny(VehicleFootprint.FromState(1, sim.CurrentState, cfg), anchorPerp, 1, 0f), Is.False);

            // 3. Three-vehicle near-contact constraint (ov_b = 0.00378 m, ov_c = 0.00299 m, both phys = 0.0 m):
            // Reverse (S) clears vehicle C without worsening vehicle B and must succeed.
            var others3 = new System.Collections.Generic.List<VehicleFootprint>
            {
                VehicleFootprint.FromPose(2, Vector3.up * 2f, 75.88955f, cfg),
                VehicleFootprint.FromPose(3, new Vector3(-5.742827f, 2f, -1.325327f), 70.55205f, cfg)
            };
            Vector3 start3 = new Vector3(-1.602914f, 2f, -4.950466f);
            sim.ResetState(start3, 307.25243f, snapToGround: true);
            sim.Step(new VehicleCommand(5, -1f, 0f), 1f / 60f, selfId: 1, otherVehicles: others3);
            Assert.That(Vector3.Distance(sim.Position, start3), Is.GreaterThan(0.05f),
                "Three-vehicle reverse escape clearing neighbor C without worsening neighbor B must not be rejected.");
            Assert.That(VehicleFootprintCollision.OverlapsAny(VehicleFootprint.FromState(1, sim.CurrentState, cfg), others3, 1, 0f), Is.False);

            // 4. Small tangent slide (~3 deg off perpendicular into anchor0 -> ~0.007 m/tick slide, previously dropped by sqrMagnitude > 0.0001f).
            sim.ResetState(new Vector3(4.475f, 2f, 0f), 273f, snapToGround: true);
            sim.Step(new VehicleCommand(6, 1f, 0f), 1f / 60f, selfId: 1, otherVehicles: anchor0);
            Assert.That(sim.Position.z, Is.GreaterThan(0.004f),
                "Valid small tangent slide (0.001..0.01 m/tick) along contact face must be preserved.");
            Assert.That(VehicleFootprintCollision.OverlapsAny(VehicleFootprint.FromState(1, sim.CurrentState, cfg), anchor0, 1, 0f), Is.False);

            // 5. Combined movement + rotation (S+D) over 60 ticks from flush corner contact creates clearance and rotates cleanly.
            sim.ResetState(new Vector3(0f, 2f, 5.18f), 180f, snapToGround: true);
            for (uint i = 7; i <= 66; i++)
            {
                sim.Step(new VehicleCommand(i, -1f, 1f), 1f / 60f, selfId: 1, otherVehicles: anchor0);
                Assert.That(VehicleFootprintCollision.OverlapsAny(VehicleFootprint.FromState(1, sim.CurrentState, cfg), anchor0, 1, 0f), Is.False);
            }

            Assert.That(sim.Position.z, Is.GreaterThan(7.5f), "Combined S+D from flush nose-to-nose must back away cleanly.");
            Assert.That(Mathf.Abs(Mathf.DeltaAngle(180f, sim.YawDegrees)), Is.GreaterThan(20f), "Combined S+D must rotate once clearance opens.");

            // 6. Repeat 45-degree diagonal corner contact over 120 ticks + verify identical determinism across two instances.
            var simA = new VehicleKinematicSimulator(cfg, probe);
            var simB = new VehicleKinematicSimulator(cfg, probe);
            simA.ResetState(new Vector3(4.5f, 2f, 5.5f), 225f, snapToGround: true);
            simB.ResetState(new Vector3(4.5f, 2f, 5.5f), 225f, snapToGround: true);
            for (uint i = 1; i <= 120; i++)
            {
                var cmd = i <= 60 ? new VehicleCommand(i, 1f, i % 10 < 5 ? 0.5f : -0.5f) : new VehicleCommand(i, -1f, 1f);
                simA.Step(cmd, 1f / 60f, selfId: 1, otherVehicles: anchor0);
                simB.Step(cmd, 1f / 60f, selfId: 1, otherVehicles: anchor0);
                Assert.That(VehicleFootprintCollision.OverlapsAny(VehicleFootprint.FromState(1, simA.CurrentState, cfg), anchor0, 1, 0f), Is.False);
                Assert.That(simA.CurrentState, Is.EqualTo(simB.CurrentState));
            }
        }

        [Test]
        public void NetworkMetrics_ComputeFrameStatistics_TracksTotalFramesAndTruncation()
        {
            // Simulate 20,000 total frames across 20.0 s while only 16 samples fit in the buffer.
            float[] smallSamples = new float[16];
            for (int i = 0; i < smallSamples.Length; i++)
            {
                smallSamples[i] = i == 15 ? 0.010f : 0.001f;
            }

            float[] scratch = new float[16];
            NetworkSessionController.ComputeFrameStatistics(
                smallSamples,
                sampleCount: 16,
                totalFrameCount: 20000,
                durationSeconds: 20f,
                samplesTruncated: true,
                scratch,
                out float avgFps,
                out float avgMs,
                out float minMs,
                out float maxMs,
                out float p99Ms,
                out float onePctLowFps);

            // Average FPS must use totalFrameCount (20,000 / 20s = 1,000 FPS), never sampleCount (16 / 20s = 0.8 FPS).
            Assert.That(avgFps, Is.EqualTo(1000f).Within(0.01f));
            Assert.That(minMs, Is.EqualTo(1f).Within(0.01f));
            Assert.That(maxMs, Is.EqualTo(10f).Within(0.01f));
            Assert.That(p99Ms, Is.EqualTo(10f).Within(0.01f));
            Assert.That(avgMs, Is.GreaterThan(1f));
            Assert.That(onePctLowFps, Is.EqualTo(100f).Within(0.5f));
        }

        [Test]
        public void VehicleFootprintCollision_ThreeVehicleConvergenceAndDisconnectRemoval()
        {
            var probe = new MockEnvironmentProbe();
            var cfg = new VehicleSimulationConfig
            {
                moveSpeed = 8f,
                reverseSpeed = 5.5f,
                rotationSpeedDegreesPerSecond = 60f,
                footprintHalfWidth = 1.75f,
                footprintHalfLength = 2.55f,
                collisionHeight = 1.2f,
                collisionBoxHalfHeight = 0.6f,
                collisionSkin = 0.08f,
                heightSmoothTime = 0f,
                arenaMin = new Vector2(-40f, -40f),
                arenaMax = new Vector2(40f, 40f)
            };

            var v1 = new VehicleKinematicSimulator(cfg, probe);
            var v2 = new VehicleKinematicSimulator(cfg, probe);
            var v3 = new VehicleKinematicSimulator(cfg, probe);
            v1.ResetState(new Vector3(-8f, 2f, 0f), 90f, snapToGround: true);
            v2.ResetState(new Vector3(8f, 2f, 0f), -90f, snapToGround: true);
            v3.ResetState(new Vector3(0f, 2f, -10f), 0f, snapToGround: true);

            var footprints = new System.Collections.Generic.List<VehicleFootprint>(3)
            {
                VehicleFootprint.FromState(1, v1.CurrentState, cfg),
                VehicleFootprint.FromState(2, v2.CurrentState, cfg),
                VehicleFootprint.FromState(3, v3.CurrentState, cfg)
            };

            for (uint i = 1; i <= 180; i++)
            {
                v1.Step(new VehicleCommand(i, 1f, 0f), 1f / 60f, selfId: 1, otherVehicles: footprints);
                footprints[0] = VehicleFootprint.FromState(1, v1.CurrentState, cfg);
                v2.Step(new VehicleCommand(i, 1f, 0f), 1f / 60f, selfId: 2, otherVehicles: footprints);
                footprints[1] = VehicleFootprint.FromState(2, v2.CurrentState, cfg);
                v3.Step(new VehicleCommand(i, 1f, 0f), 1f / 60f, selfId: 3, otherVehicles: footprints);
                footprints[2] = VehicleFootprint.FromState(3, v3.CurrentState, cfg);

                for (int a = 0; a < footprints.Count; a++)
                {
                    for (int b = a + 1; b < footprints.Count; b++)
                    {
                        Assert.That(
                            VehicleFootprintCollision.TryComputeOverlap(footprints[a], footprints[b], 0f, out float depth, out _),
                            Is.False,
                            $"Tick {i}: vehicles {a + 1} and {b + 1} overlapped by {depth:F5} m.");
                    }
                }
            }

            // Simulate disconnect removal of vehicle 1 -> vehicle 2 must now advance past x=0 into vacated space.
            float v2BeforeRemovalX = v2.Position.x;
            footprints.RemoveAt(0);
            for (uint i = 181; i <= 240; i++)
            {
                v2.Step(new VehicleCommand(i, 1f, 0f), 1f / 60f, selfId: 2, otherVehicles: footprints);
                footprints[0] = VehicleFootprint.FromState(2, v2.CurrentState, cfg);
                v3.Step(new VehicleCommand(i, 0f, 0f), 1f / 60f, selfId: 3, otherVehicles: footprints);
                footprints[1] = VehicleFootprint.FromState(3, v3.CurrentState, cfg);
            }

            Assert.That(v2.Position.x, Is.LessThan(v2BeforeRemovalX - 1.0f),
                "Vehicle 2 remained blocked after disconnected vehicle 1 was removed from collision list.");
            Assert.That(
                VehicleFootprintCollision.TryComputeOverlap(footprints[0], footprints[1], 0f, out _, out _),
                Is.False);
        }

        [Test]
        public void VehicleCommandValidator_TracksRejectionCountsByReason()
        {
            var v = new VehicleCommandValidator(expectedOwnerClientId: 5, maxCommandsPerSecond: 2, staleInputTimeoutSeconds: 0.25);

            Assert.That(v.ValidateAndAccept(9, new VehicleCommand(1, 0f, 0f), 1.0, out _), Is.False);
            Assert.That(v.ValidateAndAccept(5, new VehicleCommand(2, float.NaN, 0f), 1.0, out _), Is.False);
            Assert.That(v.ValidateAndAccept(5, new VehicleCommand(3, 0f, float.NegativeInfinity), 1.0, out _), Is.False);
            Assert.That(v.ValidateAndAccept(5, new VehicleCommand(4, 2.0f, 0f), 1.0, out _), Is.False);
            Assert.That(v.ValidateAndAccept(5, new VehicleCommand(10, 0.5f, 0f), 1.0, out _), Is.True);
            Assert.That(v.ValidateAndAccept(5, new VehicleCommand(10, 0.5f, 0f), 1.01, out _), Is.False);
            Assert.That(v.ValidateAndAccept(5, new VehicleCommand(9, 0.5f, 0f), 1.02, out _), Is.False);
            Assert.That(v.ValidateAndAccept(5, new VehicleCommand(11, 0.5f, 0f), 1.03, out _), Is.True);
            Assert.That(v.ValidateAndAccept(5, new VehicleCommand(12, 0.5f, 0f), 1.04, out _), Is.False);

            Assert.That(v.UnauthorizedCount, Is.EqualTo(1));
            Assert.That(v.NonFiniteCount, Is.EqualTo(2));
            Assert.That(v.OutOfRangeCount, Is.EqualTo(1));
            Assert.That(v.StaleSequenceCount, Is.EqualTo(2));
            Assert.That(v.RateLimitedCount, Is.EqualTo(1));
            Assert.That(v.RejectedCount, Is.EqualTo(7));
        }

        [Test]
        public void NetworkSession_BarrierReadinessAndSoakEvaluation_RejectsConnectingAndIncompleteRuns()
        {
            Assert.That(NetworkSessionController.EvaluateBarrierReadiness(NetworkSessionRole.Connecting, 3, 3, 3, true), Is.False);
            Assert.That(NetworkSessionController.EvaluateBarrierReadiness(NetworkSessionRole.Disconnected, 3, 3, 3, true), Is.False);
            Assert.That(NetworkSessionController.EvaluateBarrierReadiness(NetworkSessionRole.Client, 2, 2, 3, true), Is.False);
            Assert.That(NetworkSessionController.EvaluateBarrierReadiness(NetworkSessionRole.Client, 3, 2, 3, true), Is.False);
            Assert.That(NetworkSessionController.EvaluateBarrierReadiness(NetworkSessionRole.Client, 3, 3, 3, false), Is.False);
            Assert.That(NetworkSessionController.EvaluateBarrierReadiness(NetworkSessionRole.Host, 3, 3, 3, true), Is.True);
            Assert.That(NetworkSessionController.EvaluateBarrierReadiness(NetworkSessionRole.Client, 3, 3, 3, true), Is.True);

            Assert.That(NetworkSessionController.EvaluateSoakPass(false, 18000, 300f, 300f, false, 0, 0f, 0.001f, out _), Is.False);
            Assert.That(NetworkSessionController.EvaluateSoakPass(true, 0, 300f, 300f, false, 0, 0f, 0.001f, out _), Is.False);
            Assert.That(NetworkSessionController.EvaluateSoakPass(true, 1000, 290f, 300f, false, 0, 0f, 0.001f, out _), Is.False);
            Assert.That(NetworkSessionController.EvaluateSoakPass(true, 18000, 300f, 300f, true, 0, 0f, 0.001f, out _), Is.False);
            Assert.That(NetworkSessionController.EvaluateSoakPass(true, 18000, 300f, 300f, false, 1, 0f, 0.001f, out _), Is.False);
            Assert.That(NetworkSessionController.EvaluateSoakPass(true, 18000, 300f, 300f, false, 0, 0.02f, 0.001f, out _), Is.False);
            Assert.That(NetworkSessionController.EvaluateSoakPass(true, 18000, 300.01f, 300f, false, 0, 0.0f, 0.001f, out string reason), Is.True);
            Assert.That(reason, Is.Empty);
        }

        [Test]
        public void NetworkSession_ShouldWaitForAllPeersBeforeShutdown_OnlyExemptsHostInHostShutdown()
        {
            Assert.That(NetworkSessionController.ShouldWaitForAllPeersBeforeShutdown("host-shutdown", NetworkSessionRole.Host), Is.False);
            Assert.That(NetworkSessionController.ShouldWaitForAllPeersBeforeShutdown("HOST-SHUTDOWN", NetworkSessionRole.Host), Is.False);
            Assert.That(NetworkSessionController.ShouldWaitForAllPeersBeforeShutdown("host-shutdown", NetworkSessionRole.Client), Is.True);
            Assert.That(NetworkSessionController.ShouldWaitForAllPeersBeforeShutdown("soak", NetworkSessionRole.Host), Is.True);
            Assert.That(NetworkSessionController.ShouldWaitForAllPeersBeforeShutdown("soak", NetworkSessionRole.Client), Is.True);
            Assert.That(NetworkSessionController.ShouldWaitForAllPeersBeforeShutdown("collision-3way", NetworkSessionRole.Host), Is.True);
            Assert.That(NetworkSessionController.ShouldWaitForAllPeersBeforeShutdown("none", NetworkSessionRole.Client), Is.True);
            Assert.That(NetworkSessionController.ShouldWaitForAllPeersBeforeShutdown(null, NetworkSessionRole.Host), Is.True);
        }

        [Test]
        public void NetworkTestScene_ThreePlayerConfigAndDistinctSpawns_AreValid()
        {
            Scene prev = SceneManager.GetActiveScene();
            Scene opened = EditorSceneManager.OpenScene(NetworkTestSetup.NetworkTestScenePath, OpenSceneMode.Additive);
            try
            {
                NetworkSessionController session = FindInScene<NetworkSessionController>(opened);
                Assert.That(session, Is.Not.Null);
                Assert.That(session.MaxPlayers, Is.EqualTo(3));

                var so = new SerializedObject(session);
                SerializedProperty spawnsProp = so.FindProperty("spawnPositions");
                Assert.That(spawnsProp.arraySize, Is.EqualTo(3));
                var cfg = new VehicleSimulationConfig
                {
                    footprintHalfWidth = 1.75f,
                    footprintHalfLength = 2.55f,
                    collisionHeight = 1.2f,
                    collisionBoxHalfHeight = 0.6f,
                    collisionSkin = 0.08f
                };

                var fps = new VehicleFootprint[3];
                for (int i = 0; i < 3; i++)
                {
                    fps[i] = VehicleFootprint.FromPose((ulong)(i + 1), spawnsProp.GetArrayElementAtIndex(i).vector3Value, 0f, cfg);
                }

                Assert.That(spawnsProp.GetArrayElementAtIndex(2).vector3Value, Is.EqualTo(new Vector3(0f, 0f, -10f)));
                for (int a = 0; a < 3; a++)
                {
                    for (int b = a + 1; b < 3; b++)
                    {
                        Assert.That(
                            VehicleFootprintCollision.TryComputeOverlap(fps[a], fps[b], padding: 0.35f, out _, out _),
                            Is.False,
                            $"Configured spawn {a} and spawn {b} overlap or violate padding.");
                    }
                }
            }
            finally
            {
                if (opened.IsValid() && opened != prev) EditorSceneManager.CloseScene(opened, true);
            }
        }

        private static T FindInScene<T>(Scene scene) where T : Component
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                T found = root.GetComponentInChildren<T>(true);
                if (found != null) return found;
            }

            return null;
        }
    }
}
