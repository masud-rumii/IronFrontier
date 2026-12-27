using System.Collections.Generic;
using IronFrontier.Editor;
using IronFrontier.Presentation;
using IronFrontier.Simulation;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace IronFrontier.Tests.EditMode
{
    public sealed class TrackedVehicleVisualRigTests
    {
        private readonly List<Object> _toDestroy = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            for (int i = _toDestroy.Count - 1; i >= 0; i--)
            {
                if (_toDestroy[i] != null) Object.DestroyImmediate(_toDestroy[i]);
            }
            _toDestroy.Clear();
        }

        private (GameObject root, TrackedVehicleVisualRig rig, TrackedVehicleVisualProfile profile, Material trackMat, Material stripeMat) CreateSyntheticRig(PeerTintStrategy strategy)
        {
            var profile = ScriptableObject.CreateInstance<TrackedVehicleVisualProfile>();
            profile.peerTintStrategy = strategy;
            profile.trackTileLengthM = 0.6739f;
            profile.roadWheelRadiusM = 0.427f;
            profile.idlerRadiusM = 0.3631f;
            profile.sprocketRadiusM = 0.4439f;
            profile.returnRollerRadiusM = 0.0978f;
            profile.staticSagTargetM = 0.12f;
            profile.maxSuspensionOffsetM = 0.25f;
            _toDestroy.Add(profile);

            Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var trackMat = new Material(shader) { name = "SynthTrack" };
            var stripeMat = new Material(shader) { name = "SynthStripe" };
            _toDestroy.Add(trackMat);
            _toDestroy.Add(stripeMat);

            var root = new GameObject("SynthTank");
            _toDestroy.Add(root);
            var hull = new GameObject("VisualHull").transform;
            hull.SetParent(root.transform, false);
            var turret = new GameObject("TurretPivot").transform;
            turret.SetParent(hull, false);
            var barrel = new GameObject("BarrelPivot").transform;
            barrel.SetParent(turret, false);
            var muzzle = new GameObject("MuzzlePoint").transform;
            muzzle.SetParent(barrel, false);
            muzzle.localPosition = new Vector3(0f, 0f, 4f);

            var wheels = new Transform[12];
            for (int i = 0; i < 12; i++)
            {
                var w = new GameObject($"W_{i}").transform;
                w.SetParent(hull, false);
                w.localPosition = new Vector3(i < 6 ? -1.5f : 1.5f, 0.5f, 0f);
                wheels[i] = w;
            }
            var idlerL = new GameObject("IdlerL").transform; idlerL.SetParent(hull, false);
            var idlerR = new GameObject("IdlerR").transform; idlerR.SetParent(hull, false);
            var spL = new GameObject("SpL").transform; spL.SetParent(hull, false);
            var spR = new GameObject("SpR").transform; spR.SetParent(hull, false);
            var retL = new[] { new GameObject("RL0").transform }; retL[0].SetParent(hull, false);
            var retR = new[] { new GameObject("RR0").transform }; retR[0].SetParent(hull, false);

            var tl = GameObject.CreatePrimitive(PrimitiveType.Quad); tl.name = "TL"; tl.transform.SetParent(hull, false);
            tl.GetComponent<Renderer>().sharedMaterial = trackMat;
            var tr = GameObject.CreatePrimitive(PrimitiveType.Quad); tr.name = "TR"; tr.transform.SetParent(hull, false);
            tr.GetComponent<Renderer>().sharedMaterial = trackMat;
            var st = GameObject.CreatePrimitive(PrimitiveType.Cube); st.name = "Stripe"; st.transform.SetParent(turret, false);
            st.GetComponent<Renderer>().sharedMaterial = stripeMat;

            var lod = root.AddComponent<LODGroup>();
            var rig = root.AddComponent<TrackedVehicleVisualRig>();
            rig.ConfigureReferences(
                profile, hull, turret, barrel, muzzle, lod, wheels,
                idlerL, idlerR, spL, spR, retL, retR,
                new[] { tl.GetComponent<Renderer>() },
                new[] { tr.GetComponent<Renderer>() },
                new[] { st.GetComponent<Renderer>() });
            rig.Initialize();
            return (root, rig, profile, trackMat, stripeMat);
        }

        private static TrackedVehicleAimStateSnapshot MakeSnap(
            float leftSpeed, float rightSpeed, float turretYaw = 0f, float barrelPitch = 0f,
            float hullPitch = 0f, float hullRoll = 0f, float wheelCompAll = 0.12f, bool recovered = false)
        {
            TrackedWheelTelemetry12 wheels = default;
            for (int i = 0; i < 12; i++)
            {
                wheels.SetCompression(i, wheelCompAll);
                wheels.SetGrounded(i, true);
            }
            var vs = new TrackedVehicleStateSnapshot(
                1, 1, Vector3.zero, 0f, hullPitch, hullRoll, Vector3.zero,
                (leftSpeed + rightSpeed) * 0.5f, 0f, 0f, leftSpeed, rightSpeed,
                0.5f, 0f, SurfaceType.ConcreteRoad, TrackedDriveMode.Forward, 12,
                false, recovered, false, 450000f, 10000f, in wheels, true);
            var ts = new TurretAimState(turretYaw, barrelPitch, turretYaw, barrelPitch, 0f, true, false, false, true);
            return new TrackedVehicleAimStateSnapshot(in vs, in ts);
        }

        [Test]
        public void VisualRig_InitializesAndArticulatesHullTurretBarrelAndWheels()
        {
            var (_, rig, _, _, _) = CreateSyntheticRig(PeerTintStrategy.ClonedMaterial);
            var snap = MakeSnap(5f, 5f, turretYaw: 45f, barrelPitch: 15f, hullPitch: -4f, hullRoll: 3f, wheelCompAll: 0.20f);
            rig.ApplyState(in snap, 0.1f, immediate: false);

            Assert.That(Mathf.DeltaAngle(rig.TurretPivot.localEulerAngles.y, 45f), Is.EqualTo(0f).Within(0.05f));
            Assert.That(Mathf.DeltaAngle(rig.BarrelPivot.localEulerAngles.x, -15f), Is.EqualTo(0f).Within(0.05f));
            Assert.That(Mathf.DeltaAngle(rig.VisualHull.localEulerAngles.x, -4f), Is.EqualTo(0f).Within(0.05f));
            Assert.That(Mathf.DeltaAngle(rig.VisualHull.localEulerAngles.z, 3f), Is.EqualTo(0f).Within(0.05f));
            // Compression 0.20 - staticSag 0.12 = +0.08m upward wheel offset from 0.50 base
            Assert.That(rig.RoadWheels[0].localPosition.y, Is.EqualTo(0.58f).Within(0.001f));
        }

        [Test]
        public void VisualRig_TrackUvAndWheels_HandleForwardReverseNeutralTurnAndStopped()
        {
            var (_, rig, profile, _, _) = CreateSyntheticRig(PeerTintStrategy.ClonedMaterial);

            // Forward 1.0s at 0.6739 m/s (1 tile/sec) -> wraps near 0; test 0.5s -> 0.5 tile
            var fwd = MakeSnap(profile.trackTileLengthM, profile.trackTileLengthM);
            rig.ApplyState(in fwd, 0.5f, false);
            Assert.That(rig.LeftTrackUvOffset, Is.EqualTo(0.5f).Within(0.001f));
            Assert.That(rig.RightTrackUvOffset, Is.EqualTo(0.5f).Within(0.001f));
            Assert.Greater(rig.GetRoadWheelSpinDeg(0), 10f);

            // Reverse moves UV offset back toward 0 and reverses wheel spin
            float spinBefore = rig.GetRoadWheelSpinDeg(0);
            var rev = MakeSnap(-profile.trackTileLengthM, -profile.trackTileLengthM);
            rig.ApplyState(in rev, 0.25f, false);
            Assert.That(rig.LeftTrackUvOffset, Is.EqualTo(0.25f).Within(0.001f));
            Assert.Less(rig.GetRoadWheelSpinDeg(0), spinBefore);

            // Stopped causes zero drift
            float lStop = rig.LeftTrackUvOffset;
            float rStop = rig.RightTrackUvOffset;
            float wStop = rig.GetRoadWheelSpinDeg(0);
            var idle = MakeSnap(0f, 0f);
            rig.ApplyState(in idle, 1.0f, false);
            Assert.That(rig.LeftTrackUvOffset, Is.EqualTo(lStop).Within(0.0001f));
            Assert.That(rig.RightTrackUvOffset, Is.EqualTo(rStop).Within(0.0001f));
            Assert.That(rig.GetRoadWheelSpinDeg(0), Is.EqualTo(wStop).Within(0.0001f));

            // Neutral turn drives opposing left/right tracks & wheels
            rig.ResetAnimationState();
            var neutral = MakeSnap(2.0f, -2.0f);
            rig.ApplyState(in neutral, 0.1f, false);
            Assert.AreNotEqual(rig.LeftTrackUvOffset, rig.RightTrackUvOffset);
            Assert.That(Mathf.DeltaAngle(rig.GetRoadWheelSpinDeg(0), -rig.GetRoadWheelSpinDeg(6)), Is.EqualTo(0f).Within(0.01f));
        }

        [Test]
        public void VisualProfile_RejectsEquilibriumHeightMismatch_PreventingFloatingTracks()
        {
            var abramsSim = TrackedVehicleProfile.CreateAbramsProfile();
            var vp = ScriptableObject.CreateInstance<TrackedVehicleVisualProfile>();
            try
            {
                vp.expectedFootprintHalfWidthM = 2.00f;
                vp.expectedFootprintHalfLengthM = 4.00f;
                vp.expectedTrackSpacingM = 3.13f;
                vp.expectedTrackLengthM = 4.53f;
                vp.expectedWheelsPerSide = 6;
                vp.hullEquilibriumHeightM = abramsSim.RestRayLengthM - abramsSim.staticSagTargetM;
                Assert.IsTrue(vp.IsCompatibleWith(abramsSim, out string okErr), okErr);

                vp.hullEquilibriumHeightM = 0.0f; // would float tracks by 0.557m!
                Assert.IsFalse(vp.IsCompatibleWith(abramsSim, out string failErr));
                StringAssert.Contains("Equilibrium height mismatch", failErr);
            }
            finally
            {
                Object.DestroyImmediate(vp);
            }
        }

        [Test]
        public void VisualRig_IsFrameRateIndependent_30HzVs120Hz()
        {
            var (_, rig30, _, _, _) = CreateSyntheticRig(PeerTintStrategy.ClonedMaterial);
            var (_, rig120, _, _, _) = CreateSyntheticRig(PeerTintStrategy.ClonedMaterial);
            var snap = MakeSnap(4.5f, 2.25f);

            for (int i = 0; i < 30; i++) rig30.ApplyState(in snap, 1f / 30f, false);
            for (int i = 0; i < 120; i++) rig120.ApplyState(in snap, 1f / 120f, false);

            Assert.That(rig30.LeftTrackUvOffset, Is.EqualTo(rig120.LeftTrackUvOffset).Within(0.001f));
            Assert.That(rig30.RightTrackUvOffset, Is.EqualTo(rig120.RightTrackUvOffset).Within(0.001f));
            Assert.That(Mathf.DeltaAngle(rig30.GetRoadWheelSpinDeg(0), rig120.GetRoadWheelSpinDeg(0)), Is.EqualTo(0f).Within(0.05f));
            Assert.That(Mathf.DeltaAngle(rig30.GetIdlerSpinDeg(true), rig120.GetIdlerSpinDeg(true)), Is.EqualTo(0f).Within(0.05f));
            Assert.That(Mathf.DeltaAngle(rig30.GetSprocketSpinDeg(false), rig120.GetSprocketSpinDeg(false)), Is.EqualTo(0f).Within(0.05f));
        }

        [Test]
        public void VisualRig_ClonedMaterialAndMpbStrategies_IsolatePerVehicleStateAndCleanup()
        {
            // ClonedMaterial isolation
            var (_, rigA, _, _, _) = CreateSyntheticRig(PeerTintStrategy.ClonedMaterial);
            var (_, rigB, _, _, _) = CreateSyntheticRig(PeerTintStrategy.ClonedMaterial);
            rigA.SetPeerAccentColor(Color.green);
            rigB.SetPeerAccentColor(Color.blue);
            var snapA = MakeSnap(3f, 3f);
            rigA.ApplyState(in snapA, 0.1f, false);
            Assert.Greater(rigA.RuntimeMaterialInstanceCount, 0);
            Assert.AreNotEqual(rigA.LeftTrackRenderers[0].sharedMaterial, rigB.LeftTrackRenderers[0].sharedMaterial);
            Assert.That(rigB.LeftTrackUvOffset, Is.EqualTo(0f).Within(0.0001f));
            Assert.AreNotEqual(rigA.PeerAccentRenderers[0].sharedMaterial.GetColor("_BaseColor"),
                               rigB.PeerAccentRenderers[0].sharedMaterial.GetColor("_BaseColor"));

            // Cleanup destroys runtime cloned materials cleanly (EditMode does not invoke Awake/OnDestroy
            // on newly instantiated GameObjects, so invoke CleanupRuntimeMaterials explicitly here; PlayMode
            // test verifies automatic OnDestroy cleanup during Destroy()).
            Material clonedRef = rigA.LeftTrackRenderers[0].sharedMaterial;
            rigA.CleanupRuntimeMaterials();
            Assert.IsTrue(clonedRef == null);
            Object.DestroyImmediate(rigA.gameObject);

            // MaterialPropertyBlock isolation
            var (_, mpbA, _, sharedTrack, _) = CreateSyntheticRig(PeerTintStrategy.MaterialPropertyBlock);
            var (_, mpbB, _, _, _) = CreateSyntheticRig(PeerTintStrategy.MaterialPropertyBlock);
            mpbA.SetPeerAccentColor(Color.red);
            mpbB.SetPeerAccentColor(Color.yellow);
            mpbA.ApplyState(in snapA, 0.1f, false);
            Assert.AreEqual(0, mpbA.RuntimeMaterialInstanceCount);
            var blockA = new MaterialPropertyBlock();
            var blockB = new MaterialPropertyBlock();
            mpbA.LeftTrackRenderers[0].GetPropertyBlock(blockA);
            mpbB.LeftTrackRenderers[0].GetPropertyBlock(blockB);
            Assert.AreNotEqual(blockA.GetVector("_BaseMap_ST").w, blockB.GetVector("_BaseMap_ST").w);
        }

        [Test]
        public void VisualRig_ImmediateRespawnReset_ClearsPersistentOffsets()
        {
            var (_, rig, _, _, _) = CreateSyntheticRig(PeerTintStrategy.ClonedMaterial);
            var moving = MakeSnap(6f, -3f);
            for (int i = 0; i < 20; i++) rig.ApplyState(in moving, 0.05f, false);
            Assert.Greater(rig.LeftTrackUvOffset, 0.01f);

            var respawned = MakeSnap(0f, 0f, recovered: true);
            rig.ApplyState(in respawned, 0f, immediate: true);
            Assert.That(rig.LeftTrackUvOffset, Is.EqualTo(0f).Within(0.0001f));
            Assert.That(rig.RightTrackUvOffset, Is.EqualTo(0f).Within(0.0001f));
            Assert.That(rig.GetRoadWheelSpinDeg(0), Is.EqualTo(0f).Within(0.0001f));
        }

        [Test]
        public void AbramsPrefabs_PassValidator_HaveSharedLodPivotsAndPreserveFallback()
        {
            var visPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(AbramsPrefabBuilder.VisualPrefabPath);
            var netPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(AbramsPrefabBuilder.NetworkPrefabPath);
            var fallbackPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(TrackedNetworkTestSetup.PrefabPath);
            Assert.IsNotNull(visPrefab);
            Assert.IsNotNull(netPrefab);
            Assert.IsNotNull(fallbackPrefab);
            Assert.AreNotEqual(netPrefab, fallbackPrefab);
            Assert.IsNull(fallbackPrefab.GetComponentInChildren<TrackedVehicleVisualRig>(true), "Primitive fallback prefab must remain intact.");

            var simAbrams = TrackedVehicleProfile.CreateAbramsProfile();
            var visRes = TrackedVehicleModelValidator.ValidatePrefab(visPrefab, simAbrams, requireNetworkObject: false);
            Assert.IsTrue(visRes.Passed, visRes.ToSummaryString("AbramsTankVisual"));
            Assert.LessOrEqual(visRes.Lod0Triangles, 20000);
            Assert.LessOrEqual(visRes.MaterialSlotCount, 4);
            Assert.LessOrEqual(visRes.MaxTextureResolution, 2048);

            var netRes = TrackedVehicleModelValidator.ValidatePrefab(netPrefab, simAbrams, requireNetworkObject: true);
            Assert.IsTrue(netRes.Passed, netRes.ToSummaryString("AbramsTrackedNetworkTank"));

            // Verify incompatible prototype profile is rejected cleanly
            var rig = visPrefab.GetComponent<TrackedVehicleVisualRig>();
            Assert.IsFalse(rig.VisualProfile.IsCompatibleWith(new TrackedVehicleProfile(), out _));

            // Verify rear-deck +1.0 deg clearance survives across ALL 3 LOD meshes!
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(visPrefab);
            _toDestroy.Add(inst);
            var instRig = inst.GetComponent<TrackedVehicleVisualRig>();
            Transform meshParent = instRig.ModelOffset != null ? instRig.ModelOffset : instRig.VisualHull;
            var hullLod0 = meshParent.Find("Hull_LOD0").GetComponent<MeshFilter>();
            float rearDeckY = float.NegativeInfinity;
            foreach (var v in hullLod0.sharedMesh.vertices)
            {
                Vector3 wp = hullLod0.transform.TransformPoint(v);
                if (wp.z < -1.2f && wp.y > rearDeckY) rearDeckY = wp.y;
            }
            instRig.TurretPivot.localRotation = Quaternion.Euler(0f, 180f, 0f);
            instRig.BarrelPivot.localRotation = Quaternion.Euler(-1.0f, 0f, 0f); // +1.0 deg elev
            foreach (string suffix in new[] { "LOD0", "LOD1", "LOD2" })
            {
                var barrelMf = instRig.BarrelPivot.Find($"Barrel_{suffix}").GetComponent<MeshFilter>();
                float minTubeY = 999f;
                int count = 0;
                foreach (var v in barrelMf.sharedMesh.vertices)
                {
                    Vector3 localBp = instRig.BarrelPivot.InverseTransformPoint(barrelMf.transform.TransformPoint(v));
                    if (localBp.z <= 0.25f) continue;
                    Vector3 wp = barrelMf.transform.TransformPoint(v);
                    if (wp.z >= -4.0f && wp.z <= 4.0f && Mathf.Abs(wp.x) <= 2.0f)
                    {
                        count++;
                        if (wp.y < minTubeY) minTubeY = wp.y;
                    }
                }
                Assert.Greater(count, 0, $"Expected barrel tube vertices over deck on {suffix}.");
                Assert.Greater(minTubeY - rearDeckY, 0.005f, $"Rear-deck clearance failed on {suffix}: minTubeY={minTubeY:F4}, deck={rearDeckY:F4}.");
            }
        }

        [Test]
        public void ModelValidator_CatchesMissingBindingsAndUnintendedCollider()
        {
            var bad = new GameObject("BadTank");
            _toDestroy.Add(bad);
            bad.AddComponent<BoxCollider>();
            bad.AddComponent<TrackedVehicleVisualRig>();
            var res = TrackedVehicleModelValidator.ValidatePrefab(bad, TrackedVehicleProfile.CreateAbramsProfile());
            Assert.IsFalse(res.Passed);
            Assert.GreaterOrEqual(res.Errors.Count, 2);
        }
    }
}
