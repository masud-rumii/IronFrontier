using System.Collections;
using System.Collections.Generic;
using IronFrontier.Simulation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace IronFrontier.Tests.PlayMode
{
    /// <summary>
    /// Controlled IF-008 PlayMode validation for three simultaneous Abrams-profile articulated tracked
    /// vehicles (4.00 x 8.00 m hull, +1.0 deg rear-deck clearance) without modifying production scenes
    /// or replacing existing prototype prefabs.
    /// </summary>
    public sealed class AbramsGeometryPlayModeTests
    {
        private sealed class FlatArenaProbe : ITrackedEnvironmentProbe
        {
            public bool TrySampleSinglePoint(Vector3 pos, bool fallback, float minY, out float gy, out Vector3 gn)
            {
                gy = 0f;
                gn = Vector3.up;
                return true;
            }

            public bool IsFootprintBlocked(Vector3 pos, float yaw, Vector3 halfExt, float h) => false;

            public bool SweepBox(Vector3 origin, Vector3 halfExt, Vector3 dir, Quaternion ori, float maxDist, float minY, out float hitDist, out Vector3 hitNormal)
            {
                hitDist = maxDist;
                hitNormal = Vector3.up;
                return false;
            }

            public bool ProbeSteepPoint(Vector3 p, float refY, float minY, out Vector3 steepN)
            {
                steepN = Vector3.up;
                return false;
            }

            public bool TrySampleWheelGround(Vector3 mountPos, Vector3 castDir, float maxDist, float minY, bool fallback,
                out float hitDist, out Vector3 hitPt, out Vector3 hitNormal, out SurfaceType surf)
            {
                float d = (0f - mountPos.y) / castDir.y;
                if (d < 0f || d > maxDist)
                {
                    hitDist = maxDist;
                    hitPt = Vector3.zero;
                    hitNormal = Vector3.up;
                    surf = SurfaceType.DryEarth;
                    return false;
                }
                hitDist = d;
                hitPt = mountPos + castDir * d;
                hitNormal = Vector3.up;
                surf = SurfaceType.DryEarth;
                return true;
            }
        }

        [UnityTest]
        public IEnumerator AbramsThreeVehicle_300SecondSoak_HasZeroOverlapAndPreservesClearance()
        {
            var probe = new FlatArenaProbe();
            var profile = TrackedVehicleProfile.CreateAbramsProfile();
            var turret = TurretAimProfile.CreateAbramsProfile();
            float dt = profile.FixedDeltaTime;

            var sims = new[]
            {
                new TrackedArticulatedVehicleSimulator(profile, turret, probe),
                new TrackedArticulatedVehicleSimulator(profile, turret, probe),
                new TrackedArticulatedVehicleSimulator(profile, turret, probe)
            };
            sims[0].ResetState(new Vector3(-10f, 0f, 0f), 90f);
            sims[1].ResetState(new Vector3(10f, 0f, 0f), 270f);
            sims[2].ResetState(new Vector3(0f, 0f, -14f), 0f);

            var footprints = new List<VehicleFootprint>(3);
            float maxOverlap = 0f;
            float minRearBarrelPitch = 999f;

            // 18,000 fixed 60 Hz ticks = 300.0 continuous seconds: convergence, head-on, reversing,
            // steering, neutral turns, and continuous 360-degree turret sweeps commanding -8 deg depression.
            const int totalTicks = 18000;
            for (int tick = 1; tick <= totalTicks; tick++)
            {
                footprints.Clear();
                for (int i = 0; i < sims.Length; i++)
                {
                    footprints.Add(sims[i].GetFootprint((ulong)(i + 1)));
                }

                float t = tick * dt;
                float phase = t % 20f;
                for (int i = 0; i < sims.Length; i++)
                {
                    float throttle;
                    float steer;
                    if (phase < 5f)
                    {
                        throttle = 0.85f;
                        steer = 0f; // Converge / head-on contact check
                    }
                    else if (phase < 10f)
                    {
                        throttle = -0.65f;
                        steer = i == 0 ? 0.5f : (i == 1 ? -0.5f : 0.25f); // Reverse + steer escape
                    }
                    else if (phase < 15f)
                    {
                        throttle = 0.7f;
                        steer = i == 2 ? -0.6f : 0.4f;
                    }
                    else
                    {
                        throttle = 0f;
                        steer = i == 1 ? -0.8f : 0.8f; // Neutral turn in place
                    }

                    float targetWorldYaw = Mathf.Repeat(tick * 0.5f + i * 120f, 360f);
                    var cmd = new TrackedAimDriveCommand((uint)tick, throttle, steer, false, true, targetWorldYaw, -8f);
                    TrackedVehicleAimStateSnapshot snap = sims[i].Step(in cmd, dt, (ulong)(i + 1), footprints);
                    footprints[i] = sims[i].GetFootprint((ulong)(i + 1));

                    Assert.IsTrue(snap.IsValid, $"Invalid state on vehicle {i} at tick {tick}");
                    Assert.IsFalse(float.IsNaN(snap.Vehicle.Position.x) || float.IsNaN(snap.Vehicle.Position.z));

                    float fromFront = Mathf.Abs(Mathf.DeltaAngle(0f, snap.Turret.TurretYawLocalDeg));
                    if (fromFront >= turret.rearDeckStartYawDeg + 0.1f)
                    {
                        if (snap.Turret.BarrelPitchLocalDeg < minRearBarrelPitch)
                            minRearBarrelPitch = snap.Turret.BarrelPitchLocalDeg;
                        Assert.GreaterOrEqual(snap.Turret.BarrelPitchLocalDeg, turret.rearDeckMinElevationDeg - 0.01f);
                    }
                }

                // Pairwise authoritative footprint overlap check after all 3 step
                for (int a = 0; a < footprints.Count; a++)
                {
                    for (int b = a + 1; b < footprints.Count; b++)
                    {
                        if (VehicleFootprintCollision.TryComputeOverlap(footprints[a], footprints[b], 0f, out float ov, out _) && ov > maxOverlap)
                        {
                            maxOverlap = ov;
                        }
                    }
                }

                if (tick % 3000 == 0) yield return null;
            }

            Debug.Log($"[AbramsGeometryPlayModeTests] 300s 3-vehicle Abrams soak complete: maxOverlap={maxOverlap:F6}m minRearBarrelPitch={minRearBarrelPitch:F3}deg");
            Assert.LessOrEqual(maxOverlap, 0.001f, $"Authoritative overlap exceeded 1 mm tolerance: {maxOverlap:F5} m");
        }
    }
}
