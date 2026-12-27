using System;
using System.Collections.Generic;
using System.Text;
using IronFrontier.Presentation;
using IronFrontier.Simulation;
using UnityEditor;
using UnityEngine;

namespace IronFrontier.Editor
{
    public sealed class TrackedVehicleValidationResult
    {
        public readonly List<string> Errors = new List<string>();
        public readonly List<string> Warnings = new List<string>();
        public int Lod0Triangles;
        public int Lod1Triangles;
        public int Lod2Triangles;
        public int MaterialSlotCount;
        public int MaxTextureResolution;
        public bool Passed => Errors.Count == 0;

        public string ToSummaryString(string targetName)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"[TrackedVehicleModelValidator] {targetName}: {(Passed ? "PASS" : "FAIL")} " +
                          $"(LOD0={Lod0Triangles}, LOD1={Lod1Triangles}, LOD2={Lod2Triangles}, mats={MaterialSlotCount}, maxTex={MaxTextureResolution}, " +
                          $"errors={Errors.Count}, warnings={Warnings.Count})");
            foreach (string e in Errors) sb.AppendLine($"  ERROR: {e}");
            foreach (string w in Warnings) sb.AppendLine($"  WARN:  {w}");
            return sb.ToString();
        }
    }

    /// <summary>
    /// Automated Editor validator for realistic tracked-vehicle visual prefabs (IF-008).
    /// Checks hierarchy, pivots, orientation/scale, LOD0/1/2 triangle budgets, material slot budget,
    /// texture resolution budget, missing scripts/materials, error shaders, LOD mappings,
    /// independent track bindings, visual-to-simulation compatibility, and unintended colliders/rigidbodies.
    /// </summary>
    public static class TrackedVehicleModelValidator
    {
        public static TrackedVehicleValidationResult ValidatePrefab(
            GameObject prefab,
            TrackedVehicleProfile simProfile = null,
            bool requireNetworkObject = false)
        {
            var res = new TrackedVehicleValidationResult();
            if (prefab == null)
            {
                res.Errors.Add("Prefab is null.");
                return res;
            }

            // 1. Root orientation & scale
            if (Vector3.Distance(prefab.transform.localScale, Vector3.one) > 0.0001f)
            {
                res.Errors.Add($"Root localScale must be (1,1,1), got {prefab.transform.localScale}.");
            }
            if (Quaternion.Angle(prefab.transform.localRotation, Quaternion.identity) > 0.1f)
            {
                res.Errors.Add($"Root localRotation must be identity, got {prefab.transform.localEulerAngles}.");
            }

            // 2. Missing scripts anywhere in prefab
            foreach (Transform t in prefab.GetComponentsInChildren<Transform>(true))
            {
                int missing = GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject);
                if (missing > 0)
                {
                    res.Errors.Add($"Missing script(s) ({missing}) on '{t.name}'.");
                }
            }

            // 3. Unintended colliders or rigidbodies on visual hierarchy
            var cols = prefab.GetComponentsInChildren<Collider>(true);
            if (cols.Length > 0)
            {
                res.Errors.Add($"Found {cols.Length} unintended Collider(s) on visual prefab (first: '{cols[0].name}').");
            }
            var rbs = prefab.GetComponentsInChildren<Rigidbody>(true);
            if (rbs.Length > 0)
            {
                res.Errors.Add($"Found {rbs.Length} unintended Rigidbody(s) on visual prefab (first: '{rbs[0].name}').");
            }

            // 4. Visual rig & required bindings
            var rig = prefab.GetComponentInChildren<TrackedVehicleVisualRig>(true);
            if (rig == null)
            {
                res.Errors.Add("Missing TrackedVehicleVisualRig component.");
                return res;
            }

            TrackedVehicleVisualProfile vp = rig.VisualProfile;
            if (vp == null)
            {
                res.Errors.Add("TrackedVehicleVisualRig.visualProfile is null.");
                return res;
            }

            if (simProfile != null && !vp.IsCompatibleWith(simProfile, out string compatErr))
            {
                res.Errors.Add($"Profile incompatibility: {compatErr}");
            }

            if (rig.VisualHull == null) res.Errors.Add("Missing VisualHull reference.");
            if (rig.TurretPivot == null) res.Errors.Add("Missing TurretPivot reference.");
            if (rig.BarrelPivot == null) res.Errors.Add("Missing BarrelPivot reference.");
            if (rig.MuzzlePoint == null) res.Errors.Add("Missing MuzzlePoint reference.");
            if (rig.LodGroup == null) res.Errors.Add("Missing LODGroup reference.");

            if (rig.RoadWheels == null || rig.RoadWheels.Length != TrackedVehicleProfile.TotalWheelCount)
            {
                res.Errors.Add($"RoadWheels array must have {TrackedVehicleProfile.TotalWheelCount} entries.");
            }
            else
            {
                for (int i = 0; i < rig.RoadWheels.Length; i++)
                {
                    if (rig.RoadWheels[i] == null) res.Errors.Add($"RoadWheels[{i}] is null.");
                }
            }

            if (rig.LeftTrackRenderers == null || rig.LeftTrackRenderers.Length == 0)
                res.Errors.Add("LeftTrackRenderers is empty.");
            if (rig.RightTrackRenderers == null || rig.RightTrackRenderers.Length == 0)
                res.Errors.Add("RightTrackRenderers is empty.");

            // Check no renderer is bound to BOTH left and right track arrays
            if (rig.LeftTrackRenderers != null && rig.RightTrackRenderers != null)
            {
                var leftSet = new HashSet<Renderer>(rig.LeftTrackRenderers);
                foreach (Renderer rr in rig.RightTrackRenderers)
                {
                    if (rr != null && leftSet.Contains(rr))
                        res.Errors.Add($"Renderer '{rr.name}' is shared between left and right track bindings.");
                }
            }

            // 5. Orientation check: MuzzlePoint ahead of TurretPivot (+Z forward)
            if (rig.TurretPivot != null && rig.BarrelPivot != null && rig.MuzzlePoint != null)
            {
                Vector3 localTurret = prefab.transform.InverseTransformPoint(rig.TurretPivot.position);
                Vector3 localMuzzle = prefab.transform.InverseTransformPoint(rig.MuzzlePoint.position);
                if (localMuzzle.z <= localTurret.z + 1.0f)
                {
                    res.Errors.Add($"MuzzlePoint Z ({localMuzzle.z:F2}) must be well ahead of TurretPivot Z ({localTurret.z:F2}) for +Z forward.");
                }
            }

            // 5b. Ground-contact alignment check (prevents floating track meshes when RestRayLengthM - staticSag != 0)
            if (vp.hullEquilibriumHeightM > 0.01f)
            {
                if (rig.ModelOffset == null)
                {
                    res.Errors.Add("Missing ModelOffset reference required for non-zero hullEquilibriumHeightM ground alignment.");
                }
                else
                {
                    float offsetErr = Mathf.Abs(rig.ModelOffset.localPosition.y - vp.VisualModelOffsetY);
                    if (offsetErr > 0.005f)
                    {
                        res.Errors.Add($"ModelOffset localY ({rig.ModelOffset.localPosition.y:F4}) does not match expected VisualModelOffsetY ({vp.VisualModelOffsetY:F4}).");
                    }
                }

                float expectedTrackMinY = -vp.hullEquilibriumHeightM;
                ValidateTrackBottomY(prefab.transform, rig.LeftTrackRenderers, "LeftTrack", expectedTrackMinY, res);
                ValidateTrackBottomY(prefab.transform, rig.RightTrackRenderers, "RightTrack", expectedTrackMinY, res);
            }

            // 6. LOD budgets & valid renderer mappings
            if (rig.LodGroup != null)
            {
                LOD[] lods = rig.LodGroup.GetLODs();
                if (lods.Length < 3)
                {
                    res.Errors.Add($"LODGroup requires at least 3 LOD levels, found {lods.Length}.");
                }
                else
                {
                    res.Lod0Triangles = CountLodTriangles(lods[0], res, "LOD0");
                    res.Lod1Triangles = CountLodTriangles(lods[1], res, "LOD1");
                    res.Lod2Triangles = CountLodTriangles(lods[2], res, "LOD2");

                    if (res.Lod0Triangles > vp.maxLod0Triangles)
                        res.Errors.Add($"LOD0 triangle count {res.Lod0Triangles} exceeds budget {vp.maxLod0Triangles}.");
                    if (res.Lod1Triangles > vp.maxLod1Triangles)
                        res.Errors.Add($"LOD1 triangle count {res.Lod1Triangles} exceeds budget {vp.maxLod1Triangles}.");
                    if (res.Lod2Triangles > vp.maxLod2Triangles)
                        res.Errors.Add($"LOD2 triangle count {res.Lod2Triangles} exceeds budget {vp.maxLod2Triangles}.");
                    if (res.Lod0Triangles <= 0 || res.Lod1Triangles <= 0 || res.Lod2Triangles <= 0)
                        res.Errors.Add("All LOD levels must contain non-zero triangles.");
                }
            }

            // 7. Materials, error shaders, material slot count & texture resolution budget
            var uniqueMats = new HashSet<Material>();
            var uniqueTextures = new HashSet<Texture>();
            foreach (Renderer r in prefab.GetComponentsInChildren<Renderer>(true))
            {
                if (r.sharedMaterials == null || r.sharedMaterials.Length == 0)
                {
                    res.Errors.Add($"Renderer '{r.name}' has no materials assigned.");
                    continue;
                }
                foreach (Material m in r.sharedMaterials)
                {
                    if (m == null)
                    {
                        res.Errors.Add($"Renderer '{r.name}' has a null material slot.");
                        continue;
                    }
                    uniqueMats.Add(m);
                    if (m.shader == null || m.shader.name.Contains("Error") || ShaderUtil.ShaderHasError(m.shader))
                    {
                        res.Errors.Add($"Material '{m.name}' on '{r.name}' uses missing/error shader.");
                    }

                    foreach (string propName in m.GetTexturePropertyNames())
                    {
                        Texture tex = m.GetTexture(propName);
                        if (tex != null) uniqueTextures.Add(tex);
                    }
                }
            }

            res.MaterialSlotCount = uniqueMats.Count;
            if (uniqueMats.Count > vp.maxMaterialSlots)
            {
                res.Errors.Add($"Unique material count {uniqueMats.Count} exceeds budget {vp.maxMaterialSlots}.");
            }

            int maxTex = 0;
            foreach (Texture tex in uniqueTextures)
            {
                int dim = Mathf.Max(tex.width, tex.height);
                if (dim > maxTex) maxTex = dim;
                if (dim > vp.maxTextureResolution)
                {
                    res.Errors.Add($"Texture '{tex.name}' ({tex.width}x{tex.height}) exceeds max resolution {vp.maxTextureResolution}.");
                }
            }
            res.MaxTextureResolution = maxTex;

            if (requireNetworkObject && prefab.GetComponent<Unity.Netcode.NetworkObject>() == null)
            {
                res.Errors.Add("Network prefab is missing NetworkObject component.");
            }

            return res;
        }

        private static int CountLodTriangles(LOD lod, TrackedVehicleValidationResult res, string label)
        {
            if (lod.renderers == null || lod.renderers.Length == 0)
            {
                res.Errors.Add($"{label} has no mapped renderers.");
                return 0;
            }
            int tris = 0;
            foreach (Renderer r in lod.renderers)
            {
                if (r == null)
                {
                    res.Errors.Add($"{label} contains a null renderer reference.");
                    continue;
                }
                var mf = r.GetComponent<MeshFilter>();
                if (mf != null && mf.sharedMesh != null)
                {
                    tris += mf.sharedMesh.triangles.Length / 3;
                }
            }
            return tris;
        }

        private static void ValidateTrackBottomY(
            Transform prefabRoot,
            Renderer[] renderers,
            string label,
            float expectedMinY,
            TrackedVehicleValidationResult res)
        {
            if (renderers == null) return;
            foreach (Renderer r in renderers)
            {
                if (r == null) continue;
                var mf = r.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;
                Bounds lb = mf.sharedMesh.bounds;
                Vector3 c = lb.center;
                Vector3 e = lb.extents;
                float minY = float.MaxValue;
                for (int sx = -1; sx <= 1; sx += 2)
                for (int sy = -1; sy <= 1; sy += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                {
                    Vector3 cornerWorld = r.transform.TransformPoint(new Vector3(c.x + sx * e.x, c.y + sy * e.y, c.z + sz * e.z));
                    Vector3 cornerPrefab = prefabRoot.InverseTransformPoint(cornerWorld);
                    if (cornerPrefab.y < minY) minY = cornerPrefab.y;
                }
                if (Mathf.Abs(minY - expectedMinY) > 0.02f)
                {
                    res.Errors.Add($"{label} renderer '{r.name}' bottom Y ({minY:F4}) deviates from expected grounded equilibrium Y ({expectedMinY:F4}) by >0.02m.");
                }
            }
        }
    }
}
