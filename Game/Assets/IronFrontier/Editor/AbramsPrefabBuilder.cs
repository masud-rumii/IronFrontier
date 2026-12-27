using System;
using System.Collections.Generic;
using System.IO;
using IronFrontier.Networking;
using IronFrontier.Presentation;
using IronFrontier.Simulation;
using Unity.Netcode;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace IronFrontier.Editor
{
    /// <summary>
    /// Idempotent Editor builder for IF-008 Abrams visual asset import, PBR URP Lit materials,
    /// TrackedVehicleVisualProfile, AbramsTankVisual.prefab (shared articulated pivots across LOD0-2),
    /// AbramsTrackedNetworkTank.prefab, and scene bindings in TrackedAimTest + TrackedNetworkTest.
    ///
    /// Preserves TrackedNetworkPlaceholderTank.prefab and all legacy scenes (Bootstrap, FoundationTest,
    /// EnvironmentTest, NetworkTest, VehicleDynamicsTest) completely untouched.
    /// </summary>
    public static class AbramsPrefabBuilder
    {
        public const string BaseDir = "Assets/IronFrontier/Vehicles/Abrams";
        public const string ModelsDir = BaseDir + "/Models";
        public const string TexturesDir = BaseDir + "/Textures";
        public const string MaterialsDir = BaseDir + "/Materials";
        public const string PrefabsDir = "Assets/IronFrontier/Prefabs";

        public const string Lod0FbxPath = ModelsDir + "/Abrams_LOD0.fbx";
        public const string Lod1FbxPath = ModelsDir + "/Abrams_LOD1.fbx";
        public const string Lod2FbxPath = ModelsDir + "/Abrams_LOD2.fbx";

        public const string BodyMatPath = MaterialsDir + "/Mat_Abrams_Body.mat";
        public const string TrackMatPath = MaterialsDir + "/Mat_Abrams_Track.mat";
        public const string PeerStripeMatPath = MaterialsDir + "/Mat_Abrams_PeerStripe.mat";
        public const string VisualProfilePath = BaseDir + "/AbramsVisualProfile.asset";
        public const string VisualPrefabPath = PrefabsDir + "/AbramsTankVisual.prefab";
        public const string NetworkPrefabPath = PrefabsDir + "/AbramsTrackedNetworkTank.prefab";

        private const int TerrainLayerIndex = 8;
        private const int EnvLayerIndex = 9;
        private const int PlayerLayerIndex = 10;

        [MenuItem("IronFrontier/Vehicles/Build and Validate Abrams Prefabs (IF-008)")]
        public static void BuildAndVerifyMenu() => BuildAndVerify();

        public static void BuildAndVerify()
        {
            ConfigureTexturesAndModels();
            Material bodyMat = EnsureUrpLitMaterial(BodyMatPath, TexturesDir + "/Abrams_Body_", isTrack: false);
            Material trackMat = EnsureUrpLitMaterial(TrackMatPath, TexturesDir + "/Abrams_Track_", isTrack: true);
            Material stripeMat = EnsurePeerStripeMaterial(PeerStripeMatPath);
            TrackedVehicleVisualProfile visualProfile = EnsureVisualProfile();

            GameObject visualPrefab = BuildOrUpdateVisualPrefab(bodyMat, trackMat, stripeMat, visualProfile);
            GameObject networkPrefab = BuildOrUpdateNetworkPrefab(visualPrefab, visualProfile);

            TrackedVehicleValidationResult visRes = TrackedVehicleModelValidator.ValidatePrefab(
                visualPrefab, TrackedVehicleProfile.CreateAbramsProfile(), requireNetworkObject: false);
            Debug.Log(visRes.ToSummaryString(VisualPrefabPath));

            TrackedVehicleValidationResult netRes = TrackedVehicleModelValidator.ValidatePrefab(
                networkPrefab, TrackedVehicleProfile.CreateAbramsProfile(), requireNetworkObject: true);
            Debug.Log(netRes.ToSummaryString(NetworkPrefabPath));

            if (!visRes.Passed || !netRes.Passed)
            {
                throw new InvalidOperationException("Abrams prefab validation failed — see errors above.");
            }

            BindIntoTrackedAimTestScene(visualPrefab, visualProfile);
            BindIntoTrackedNetworkTestScene(networkPrefab, visualProfile);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[IronFrontier.IF008] AbramsPrefabBuilder.BuildAndVerify complete.");
        }

        private static void ConfigureTexturesAndModels()
        {
            var texSpecs = new[]
            {
                (TexturesDir + "/Abrams_Body_BaseColor.png", TextureImporterType.Default, true, 2048, false, TextureWrapMode.Clamp),
                (TexturesDir + "/Abrams_Body_Normal.png", TextureImporterType.NormalMap, false, 2048, false, TextureWrapMode.Clamp),
                (TexturesDir + "/Abrams_Body_MetallicSmoothness.png", TextureImporterType.Default, false, 2048, true, TextureWrapMode.Clamp),
                (TexturesDir + "/Abrams_Track_BaseColor.png", TextureImporterType.Default, true, 512, false, TextureWrapMode.Repeat),
                (TexturesDir + "/Abrams_Track_Normal.png", TextureImporterType.NormalMap, false, 512, false, TextureWrapMode.Repeat),
                (TexturesDir + "/Abrams_Track_MetallicSmoothness.png", TextureImporterType.Default, false, 512, true, TextureWrapMode.Repeat),
            };

            foreach (var (path, type, srgb, maxSize, hasAlpha, wrap) in texSpecs)
            {
                var ti = AssetImporter.GetAtPath(path) as TextureImporter;
                if (ti == null) throw new FileNotFoundException($"Missing texture importer at {path}");
                var expectedAlpha = hasAlpha ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None;
                bool dirty = ti.textureType != type ||
                             ti.sRGBTexture != srgb ||
                             !ti.mipmapEnabled ||
                             ti.maxTextureSize != maxSize ||
                             ti.alphaSource != expectedAlpha ||
                             ti.isReadable ||
                             ti.wrapMode != wrap ||
                             ti.textureCompression != TextureImporterCompression.CompressedHQ;
                if (dirty)
                {
                    ti.textureType = type;
                    ti.sRGBTexture = srgb;
                    ti.mipmapEnabled = true;
                    ti.maxTextureSize = maxSize;
                    ti.alphaSource = expectedAlpha;
                    ti.isReadable = false;
                    ti.wrapMode = wrap;
                    ti.textureCompression = TextureImporterCompression.CompressedHQ;
                    ti.SaveAndReimport();
                }
            }

            foreach (string path in new[] { Lod0FbxPath, Lod1FbxPath, Lod2FbxPath })
            {
                var mi = AssetImporter.GetAtPath(path) as ModelImporter;
                if (mi == null) throw new FileNotFoundException($"Missing model importer at {path}");
                bool dirty = Mathf.Abs(mi.globalScale - 1.0f) > 0.0001f ||
                             !mi.useFileScale ||
                             mi.isReadable ||
                             mi.importAnimation ||
                             mi.animationType != ModelImporterAnimationType.None ||
                             mi.importNormals != ModelImporterNormals.Import ||
                             mi.importTangents != ModelImporterTangents.CalculateMikk;
                if (dirty)
                {
                    mi.globalScale = 1.0f;
                    mi.useFileScale = true;
                    mi.isReadable = false;
                    mi.importAnimation = false;
                    mi.animationType = ModelImporterAnimationType.None;
                    mi.importNormals = ModelImporterNormals.Import;
                    mi.importTangents = ModelImporterTangents.CalculateMikk;
                    mi.SaveAndReimport();
                }
            }
        }

        private static Material EnsureUrpLitMaterial(string matPath, string texPrefix, bool isTrack)
        {
            Directory.CreateDirectory(MaterialsDir);
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) throw new InvalidOperationException("URP/Lit shader not found.");

            var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            bool created = mat == null;
            if (created) mat = new Material(shader);
            else if (mat.shader != shader) mat.shader = shader;

            mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(texPrefix + "BaseColor.png"));
            mat.SetColor("_BaseColor", Color.white);
            mat.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(texPrefix + "Normal.png"));
            mat.SetFloat("_BumpScale", 1.0f);
            mat.EnableKeyword("_NORMALMAP");
            mat.SetTexture("_MetallicGlossMap", AssetDatabase.LoadAssetAtPath<Texture2D>(texPrefix + "MetallicSmoothness.png"));
            mat.SetFloat("_Metallic", 1.0f);
            mat.SetFloat("_Smoothness", 1.0f);
            mat.SetFloat("_SmoothnessTextureChannel", 0f);
            mat.EnableKeyword("_METALLICSPECGLOSSMAP");
            mat.enableInstancing = true;
            if (isTrack)
            {
                mat.mainTextureScale = Vector2.one;
                mat.mainTextureOffset = Vector2.zero;
            }

            if (created) AssetDatabase.CreateAsset(mat, matPath);
            else EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material EnsurePeerStripeMaterial(string matPath)
        {
            Directory.CreateDirectory(MaterialsDir);
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            bool created = mat == null;
            if (created) mat = new Material(shader);
            mat.SetColor("_BaseColor", new Color(0.32f, 0.44f, 0.26f, 1f));
            mat.SetFloat("_Metallic", 0.05f);
            mat.SetFloat("_Smoothness", 0.25f);
            mat.enableInstancing = true;
            if (created) AssetDatabase.CreateAsset(mat, matPath);
            else EditorUtility.SetDirty(mat);
            return mat;
        }

        private static TrackedVehicleVisualProfile EnsureVisualProfile()
        {
            var profile = AssetDatabase.LoadAssetAtPath<TrackedVehicleVisualProfile>(VisualProfilePath);
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<TrackedVehicleVisualProfile>();
                AssetDatabase.CreateAsset(profile, VisualProfilePath);
            }
            profile.vehicleId = "IF-ASSET-001-Abrams";
            profile.expectedFootprintHalfWidthM = 2.00f;
            profile.expectedFootprintHalfLengthM = 4.00f;
            profile.expectedTrackSpacingM = 3.13f;
            profile.expectedTrackLengthM = 4.53f;
            profile.expectedWheelsPerSide = 6;
            profile.roadWheelRadiusM = 0.427f;
            profile.idlerRadiusM = 0.3631f;
            profile.sprocketRadiusM = 0.4439f;
            profile.returnRollerRadiusM = 0.0978f;
            profile.wheelLocalSpinSign = 1f;
            profile.staticSagTargetM = 0.12f;
            profile.maxSuspensionOffsetM = 0.25f;
            profile.modelGroundBaseLocalY = 0f;
            profile.hullEquilibriumHeightM = 0.25f + 0.427f - 0.12f; // 0.557m = RestRayLengthM - staticSagTargetM
            profile.trackTileLengthM = 0.6739f;
            profile.trackUvScrollSign = 1f;
            profile.cameraTargetHeightM = 1.05f;
            profile.thirdPersonPivotHeightM = 1.79f;
            profile.thirdPersonDefaultDistanceM = 12.5f;
            profile.gunnerLocalHeightM = 1.18f;
            profile.gunnerLocalForwardM = 1.65f;
            profile.lod0ScreenHeight = 0.30f;
            profile.lod1ScreenHeight = 0.12f;
            profile.lod2ScreenHeight = 0.018f;
            profile.lodCullHeight = 0.002f;
            profile.peerTintStrategy = PeerTintStrategy.ClonedMaterial;
            profile.maxLod0Triangles = 20000;
            profile.maxLod1Triangles = 10000;
            profile.maxLod2Triangles = 5000;
            profile.maxMaterialSlots = 4;
            profile.maxTextureResolution = 2048;
            EditorUtility.SetDirty(profile);
            return profile;
        }

        private static GameObject BuildOrUpdateVisualPrefab(
            Material bodyMat,
            Material trackMat,
            Material stripeMat,
            TrackedVehicleVisualProfile visualProfile)
        {
            Directory.CreateDirectory(PrefabsDir);
            var fbx0 = AssetDatabase.LoadAssetAtPath<GameObject>(Lod0FbxPath);
            var fbx1 = AssetDatabase.LoadAssetAtPath<GameObject>(Lod1FbxPath);
            var fbx2 = AssetDatabase.LoadAssetAtPath<GameObject>(Lod2FbxPath);
            if (fbx0 == null || fbx1 == null || fbx2 == null)
                throw new FileNotFoundException("Missing Abrams LOD0/1/2 FBX assets.");

            var src0 = (GameObject)PrefabUtility.InstantiatePrefab(fbx0);
            var src1 = (GameObject)PrefabUtility.InstantiatePrefab(fbx1);
            var src2 = (GameObject)PrefabUtility.InstantiatePrefab(fbx2);

            var root = new GameObject("AbramsTankVisual");
            try
            {
                // Single shared articulated pivot hierarchy so ALL 3 LODs move identically with 0.000 m jump!
                // VisualHull stays at (0,0,0) so pitch/roll rotate around the authoritative TankRoot hub;
                // ModelOffset shifts the ground-origin FBX down by -hullEquilibriumHeightM (-0.557 m) so tracks sit flush on terrain.
                var visualHull = new GameObject("VisualHull").transform;
                visualHull.SetParent(root.transform, false);

                var modelOffset = new GameObject("ModelOffset").transform;
                modelOffset.SetParent(visualHull, false);
                modelOffset.localPosition = new Vector3(0f, visualProfile.VisualModelOffsetY, 0f);

                var lod0List = new List<Renderer>(32);
                var lod1List = new List<Renderer>(32);
                var lod2List = new List<Renderer>(32);
                var leftTracks = new List<Renderer>(3);
                var rightTracks = new List<Renderer>(3);
                var accentStrips = new List<Renderer>(6);

                AttachLodMeshes(modelOffset, "Hull", src0, src1, src2, bodyMat, lod0List, lod1List, lod2List);
                AttachLodMeshes(modelOffset, "Track_L", src0, src1, src2, trackMat, lod0List, lod1List, lod2List, leftTracks);
                AttachLodMeshes(modelOffset, "Track_R", src0, src1, src2, trackMat, lod0List, lod1List, lod2List, rightTracks);

                // TurretPivot -> Turret + BarrelPivot -> Barrel + MuzzlePoint
                Transform srcTurretPiv = FindChildRecursive(src0.transform, "TurretPivot");
                Transform srcBarrelPiv = FindChildRecursive(src0.transform, "BarrelPivot");
                Transform srcMuzzle = FindChildRecursive(src0.transform, "MuzzlePoint");

                var turretPivot = new GameObject("TurretPivot").transform;
                turretPivot.SetParent(modelOffset, false);
                turretPivot.localPosition = srcTurretPiv.localPosition;
                AttachLodMeshes(turretPivot, "Turret", src0, src1, src2, bodyMat, lod0List, lod1List, lod2List);

                // Subtle peer identification tactical panels mounted outside the rear bustle rack (preserves desert-tan hull!)
                // Measured LOD0 Turret bounds relative to TurretPivot: X=[-1.669..1.655], Z=[-3.564..-1.807], bustle Y=[0.414..0.805].
                // Shared across all LODs so peer distinction stays consistent from every distance.
                CreatePeerStripe(turretPivot, "PeerStripe_L", new Vector3(-1.675f, 0.61f, -2.65f), new Vector3(0.045f, 0.24f, 0.95f), stripeMat, accentStrips, lod0List, lod1List, lod2List);
                CreatePeerStripe(turretPivot, "PeerStripe_R", new Vector3(1.675f, 0.61f, -2.65f), new Vector3(0.045f, 0.24f, 0.95f), stripeMat, accentStrips, lod0List, lod1List, lod2List);
                CreatePeerStripe(turretPivot, "PeerStripe_Rear", new Vector3(0f, 0.62f, -3.595f), new Vector3(1.55f, 0.22f, 0.045f), stripeMat, accentStrips, lod0List, lod1List, lod2List);

                var barrelPivot = new GameObject("BarrelPivot").transform;
                barrelPivot.SetParent(turretPivot, false);
                barrelPivot.localPosition = srcBarrelPiv.localPosition;
                AttachLodMeshes(barrelPivot, "Barrel", src0, src1, src2, bodyMat, lod0List, lod1List, lod2List);

                var muzzlePoint = new GameObject("MuzzlePoint").transform;
                muzzlePoint.SetParent(barrelPivot, false);
                muzzlePoint.localPosition = srcMuzzle.localPosition;

                // Wheels_L / Wheels_R (12 road wheels + 2 idlers + 2 sprockets + 6 return rollers)
                var wheelsL = new GameObject("Wheels_L").transform;
                var wheelsR = new GameObject("Wheels_R").transform;
                wheelsL.SetParent(modelOffset, false);
                wheelsR.SetParent(modelOffset, false);

                var roadWheels = new Transform[TrackedVehicleProfile.TotalWheelCount];
                for (int i = 0; i < 6; i++)
                {
                    roadWheels[i] = BuildWheelPivot(wheelsL, $"RoadWheel_L_{i + 1:00}", src0, src1, src2, bodyMat, lod0List, lod1List, lod2List);
                    roadWheels[6 + i] = BuildWheelPivot(wheelsR, $"RoadWheel_R_{i + 1:00}", src0, src1, src2, bodyMat, lod0List, lod1List, lod2List);
                }

                Transform idlerL = BuildWheelPivot(wheelsL, "Idler_L", src0, src1, src2, bodyMat, lod0List, lod1List, lod2List);
                Transform idlerR = BuildWheelPivot(wheelsR, "Idler_R", src0, src1, src2, bodyMat, lod0List, lod1List, lod2List);
                Transform sprocketL = BuildWheelPivot(wheelsL, "Sprocket_L", src0, src1, src2, bodyMat, lod0List, lod1List, lod2List);
                Transform sprocketR = BuildWheelPivot(wheelsR, "Sprocket_R", src0, src1, src2, bodyMat, lod0List, lod1List, lod2List);

                var returnsL = new Transform[3];
                var returnsR = new Transform[3];
                for (int r = 0; r < 3; r++)
                {
                    returnsL[r] = BuildWheelPivot(wheelsL, $"ReturnRoller_L_{r + 1:00}", src0, src1, src2, bodyMat, lod0List, lod1List, lod2List, includeLod2: false);
                    returnsR[r] = BuildWheelPivot(wheelsR, $"ReturnRoller_R_{r + 1:00}", src0, src1, src2, bodyMat, lod0List, lod1List, lod2List, includeLod2: false);
                }

                // Configure LODGroup with conservative bounds covering full 360-deg barrel & whip antennas
                var lodGroup = root.AddComponent<LODGroup>();
                lodGroup.fadeMode = LODFadeMode.None;
                lodGroup.SetLODs(new[]
                {
                    new LOD(visualProfile.lod0ScreenHeight, lod0List.ToArray()),
                    new LOD(visualProfile.lod1ScreenHeight, lod1List.ToArray()),
                    new LOD(visualProfile.lod2ScreenHeight, lod2List.ToArray()),
                });
                lodGroup.localReferencePoint = new Vector3(0f, 1.8f + visualProfile.VisualModelOffsetY, 0.5f);
                lodGroup.size = 11.5f; // covers barrel sweep + 4.48m antennas to prevent premature culling

                var rig = root.AddComponent<TrackedVehicleVisualRig>();
                rig.ConfigureReferences(
                    visualProfile,
                    visualHull,
                    turretPivot,
                    barrelPivot,
                    muzzlePoint,
                    lodGroup,
                    roadWheels,
                    idlerL,
                    idlerR,
                    sprocketL,
                    sprocketR,
                    returnsL,
                    returnsR,
                    leftTracks.ToArray(),
                    rightTracks.ToArray(),
                    accentStrips.ToArray(),
                    modelOffset);

                SetLayerRecursive(root, PlayerLayerIndex);
                GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, VisualPrefabPath);
                Debug.Log($"[IronFrontier.IF008] Saved {VisualPrefabPath}.");
                return saved;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(src0);
                UnityEngine.Object.DestroyImmediate(src1);
                UnityEngine.Object.DestroyImmediate(src2);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private static Transform BuildWheelPivot(
            Transform parent,
            string wheelName,
            GameObject src0,
            GameObject src1,
            GameObject src2,
            Material mat,
            List<Renderer> lod0List,
            List<Renderer> lod1List,
            List<Renderer> lod2List,
            bool includeLod2 = true)
        {
            Transform srcW = FindChildRecursive(src0.transform, wheelName);
            if (srcW == null) throw new InvalidOperationException($"Missing wheel '{wheelName}' in LOD0 FBX.");
            var pivot = new GameObject(wheelName).transform;
            pivot.SetParent(parent, false);
            pivot.localPosition = srcW.localPosition;
            AttachLodMeshes(pivot, wheelName, src0, src1, src2, mat, lod0List, lod1List, lod2List, includeLod2: includeLod2);
            return pivot;
        }

        private static void AttachLodMeshes(
            Transform pivot,
            string meshNodeName,
            GameObject src0,
            GameObject src1,
            GameObject src2,
            Material mat,
            List<Renderer> lod0List,
            List<Renderer> lod1List,
            List<Renderer> lod2List,
            List<Renderer> trackBucket = null,
            bool includeLod2 = true)
        {
            AddSingleLodMesh(pivot, src0, meshNodeName, $"{meshNodeName}_LOD0", mat, lod0List, trackBucket);
            AddSingleLodMesh(pivot, src1, meshNodeName, $"{meshNodeName}_LOD1", mat, lod1List, trackBucket);
            if (includeLod2)
            {
                AddSingleLodMesh(pivot, src2, meshNodeName, $"{meshNodeName}_LOD2", mat, lod2List, trackBucket);
            }
        }

        private static void AddSingleLodMesh(
            Transform pivot,
            GameObject srcRoot,
            string nodeName,
            string childName,
            Material mat,
            List<Renderer> lodList,
            List<Renderer> trackBucket)
        {
            Transform srcNode = FindChildRecursive(srcRoot.transform, nodeName);
            if (srcNode == null) throw new InvalidOperationException($"Missing '{nodeName}' in '{srcRoot.name}'.");
            var mfSrc = srcNode.GetComponent<MeshFilter>();
            if (mfSrc == null || mfSrc.sharedMesh == null) throw new InvalidOperationException($"Missing mesh on '{nodeName}' in '{srcRoot.name}'.");

            var go = new GameObject(childName);
            go.transform.SetParent(pivot, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;

            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mfSrc.sharedMesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.On;
            mr.receiveShadows = true;

            lodList.Add(mr);
            if (trackBucket != null) trackBucket.Add(mr);
        }

        private static void CreatePeerStripe(
            Transform parent,
            string name,
            Vector3 localPos,
            Vector3 localScale,
            Material mat,
            List<Renderer> accentBucket,
            List<Renderer> lod0List,
            List<Renderer> lod1List,
            List<Renderer> lod2List)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            var col = go.GetComponent<Collider>();
            if (col != null) UnityEngine.Object.DestroyImmediate(col);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = localScale;
            var mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = true;

            accentBucket.Add(mr);
            lod0List.Add(mr);
            lod1List.Add(mr);
            lod2List.Add(mr);
        }

        private static GameObject BuildOrUpdateNetworkPrefab(GameObject visualPrefab, TrackedVehicleVisualProfile visualProfile)
        {
            var root = new GameObject("AbramsTrackedNetworkTank");
            try
            {
                var visualInstance = (GameObject)PrefabUtility.InstantiatePrefab(visualPrefab, root.transform);
                visualInstance.name = "AbramsVisual";
                visualInstance.transform.localPosition = Vector3.zero;
                visualInstance.transform.localRotation = Quaternion.identity;
                visualInstance.transform.localScale = Vector3.one;

                var rig = visualInstance.GetComponent<TrackedVehicleVisualRig>();
                var cameraTarget = new GameObject("CameraTarget").transform;
                cameraTarget.SetParent(root.transform, false);
                cameraTarget.localPosition = new Vector3(0f, visualProfile.cameraTargetHeightM, 0f);

                SetLayerRecursive(root, PlayerLayerIndex);
                root.AddComponent<NetworkObject>();
                var authority = root.AddComponent<TrackedNetworkVehicleAuthority>();
                authority.ConfigureAbramsPrefab(
                    rig,
                    cameraTarget,
                    TrackedVehicleProfile.CreateAbramsProfile(),
                    TurretAimProfile.CreateAbramsProfile(),
                    (1 << TerrainLayerIndex) | (1 << EnvLayerIndex),
                    1 << EnvLayerIndex);

                GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, NetworkPrefabPath);
                Debug.Log($"[IronFrontier.IF008] Saved {NetworkPrefabPath}.");
                return saved;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private static void BindIntoTrackedAimTestScene(GameObject visualPrefab, TrackedVehicleVisualProfile visualProfile)
        {
            string scenePath = TrackedAimTestSetup.ScenePath;
            Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            var adapter = UnityEngine.Object.FindAnyObjectByType<TrackedArticulatedVehicleAdapter>();
            if (adapter == null) throw new InvalidOperationException("TrackedAimTest missing TrackedArticulatedVehicleAdapter.");

            // Idempotent: remove previous AbramsVisual child if re-running builder
            Transform existingVisual = adapter.transform.Find("AbramsVisual");
            if (existingVisual != null) UnityEngine.Object.DestroyImmediate(existingVisual.gameObject);

            // Disable old primitive VisualHull (preserve hidden as fallback check or remove old primitive)
            Transform oldHull = adapter.transform.Find("VisualHull");
            if (oldHull != null) oldHull.gameObject.SetActive(false);

            var visualGo = (GameObject)PrefabUtility.InstantiatePrefab(visualPrefab, adapter.transform);
            visualGo.name = "AbramsVisual";
            visualGo.transform.localPosition = Vector3.zero;
            visualGo.transform.localRotation = Quaternion.identity;
            visualGo.transform.localScale = Vector3.one;
            var rig = visualGo.GetComponent<TrackedVehicleVisualRig>();

            adapter.BindVisualRigAndProfiles(rig, TrackedVehicleProfile.CreateAbramsProfile(), TurretAimProfile.CreateAbramsProfile());

            var aimCam = UnityEngine.Object.FindAnyObjectByType<TrackedAimCameraController>();
            if (aimCam != null)
            {
                aimCam.ApplyFramingOffsets(
                    visualProfile.thirdPersonPivotHeightM,
                    visualProfile.thirdPersonDefaultDistanceM,
                    6.0f,
                    22.0f,
                    visualProfile.gunnerLocalHeightM,
                    visualProfile.gunnerLocalForwardM);
                var camSo = new SerializedObject(aimCam);
                camSo.FindProperty("turretPivot").objectReferenceValue = rig.TurretPivot;
                camSo.ApplyModifiedPropertiesWithoutUndo();
            }

            TuneSceneDirectionalLightShadow();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, scenePath);
            Debug.Log($"[IronFrontier.IF008] Bound Abrams visual & profile into {scenePath}.");
        }

        private static void BindIntoTrackedNetworkTestScene(GameObject networkPrefab, TrackedVehicleVisualProfile visualProfile)
        {
            string scenePath = TrackedNetworkTestSetup.TrackedNetworkTestScenePath;
            Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            var nm = UnityEngine.Object.FindAnyObjectByType<NetworkManager>();
            if (nm == null) throw new InvalidOperationException("TrackedNetworkTest missing NetworkManager.");

            nm.NetworkConfig.PlayerPrefab = networkPrefab;
            if (!nm.NetworkConfig.Prefabs.Contains(networkPrefab))
            {
                nm.NetworkConfig.Prefabs.Add(new NetworkPrefab { Prefab = networkPrefab });
            }
            EditorUtility.SetDirty(nm);

            var aimCam = UnityEngine.Object.FindAnyObjectByType<TrackedAimCameraController>();
            if (aimCam != null)
            {
                aimCam.ApplyFramingOffsets(
                    visualProfile.thirdPersonPivotHeightM,
                    visualProfile.thirdPersonDefaultDistanceM,
                    6.0f,
                    22.0f,
                    visualProfile.gunnerLocalHeightM,
                    visualProfile.gunnerLocalForwardM);
            }

            TuneSceneDirectionalLightShadow();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, scenePath);
            Debug.Log($"[IronFrontier.IF008] Bound {NetworkPrefabPath} into {scenePath}.");
        }

        private static void TuneSceneDirectionalLightShadow()
        {
            foreach (Light l in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude))
            {
                if (l.type != LightType.Directional) continue;
                // Mitigates low-poly wheel dish / bustle shadow acne without flattening broad environment shadows.
                l.shadowBias = 0.08f;
                l.shadowNormalBias = 0.45f;
            }
        }

        private static Transform FindChildRecursive(Transform root, string targetName)
        {
            if (root.name == targetName) return root;
            foreach (Transform c in root)
            {
                Transform hit = FindChildRecursive(c, targetName);
                if (hit != null) return hit;
            }
            return null;
        }

        private static void SetLayerRecursive(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform c in go.transform)
            {
                SetLayerRecursive(c.gameObject, layer);
            }
        }
    }
}
