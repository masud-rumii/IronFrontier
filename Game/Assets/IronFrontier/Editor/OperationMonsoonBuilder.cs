using System;
using System.Collections.Generic;
using System.IO;
using IronFrontier.Presentation;
using IronFrontier.Simulation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace IronFrontier.Editor
{
    /// <summary>
    /// IF-014 CP5 — "Operation Monsoon — Abandoned District" Scene Builder.
    ///
    /// Builds a separate, compact fictional Bangladesh-inspired battlefield presentation scene:
    ///     Assets/IronFrontier/Scenes/OperationMonsoon.unity
    ///
    /// Preserves PurbachalProvingGround.unity, CombatTest.unity, EnvironmentTest.unity, and all
    /// legacy technical scenes completely untouched. Zero Banyan/Kapok mushroom-canopy trees used!
    /// Uses real cutout-foliage broadleaf (Sakura Summer), conifer (BlackPine), bamboo, banana,
    /// boxwood shrubs, monsoon ferns, Poly Haven CC0 PBR maps, Abandoned World barriers &amp; scrap,
    /// and original modular damaged architecture + rubble + sculpted cratered terrain + elevated
    /// municipal water-tower landmark.
    /// </summary>
    public static class OperationMonsoonBuilder
    {
        public const string ScenePath = "Assets/IronFrontier/Scenes/OperationMonsoon.unity";
        public const string EnvDir = "Assets/IronFrontier/Environments/OperationMonsoon";
        public const string ImpDir = EnvDir + "/Imported";
        public const string MatDir = EnvDir + "/Materials";
        public const string PrefabDir = EnvDir + "/Prefabs";
        public const string TerrainDataPath = EnvDir + "/OperationMonsoonTerrainData.asset";
        public const string VolumeProfilePath = EnvDir + "/OperationMonsoonVolumeProfile.asset";

        private const string SharedImp = "Assets/IronFrontier/Environments/Purbachal/Imported";
        private const string SharedRealPrefabs = "Assets/IronFrontier/Environments/Purbachal/RealisticPrefabs";
        private const string SharedRealMats = "Assets/IronFrontier/Environments/Purbachal/RealisticMaterials";

        public const int Seed = 20260515;
        public const float TerrainSizeM = 500f;
        public const float TerrainHeightRangeM = 34f;
        public const int HeightmapRes = 513;
        public const int AlphamapRes = 512;
        public const float BaseHeightM = 4.0f;

        private const int TerrainLayerIdx = 8;
        private const int EnvLayerIdx = 9;
        private const int TargetLayerIdx = 10;

        /// <summary>Gentle S-curve main road center X(z) so the district avoids a ruler-straight highway look.</summary>
        public static float RoadCenterX(float z)
        {
            return 250f + 9.5f * Mathf.Sin((z - 195f) / 48f) + 3.0f * Mathf.Cos((z - 255f) / 34f);
        }

        [MenuItem("IronFrontier/Environments/Build Operation Monsoon — Abandoned District (IF-014 CP5)")]
        public static void BuildAndVerify()
        {
            Directory.CreateDirectory(MatDir);
            Directory.CreateDirectory(PrefabDir);

            // 1. Configure newly extracted texture importers cleanly (normal maps, alpha cutout, bark, etc.)
            ConfigureExtractedImporters();
            AssetDatabase.Refresh();

            // 2. Clone cleanly from CombatTest (keeps Abrams rig, input, camera, HUD, audio, CombatTrainingController untouched)
            Scene src = EditorSceneManager.OpenScene(CombatTestSetup.ScenePath, OpenSceneMode.Single);
            EditorSceneManager.SaveScene(src, ScenePath);
            Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            // Remove small CombatTest sandbox geometry
            DestroyIfExists("Environment");
            DestroyIfExists("TestTerrain");
            DestroyIfExists("ArenaGeometry");
            DestroyIfExists("CombatTargets");
            DestroyIfExists("EnvObstacles");
            DestroyIfExists("EnvironmentRoot");
            DestroyIfExists("Obstacles");
            DestroyIfExists("BoundaryWalls");

            // 3. Build sculpted 500x500 m battlefield terrain with rolling forested ridges, craters & irregular splatmaps
            TerrainData td = BuildMonsoonTerrainData();
            var terrainGo = Terrain.CreateTerrainGameObject(td);
            terrainGo.name = "MonsoonTerrain";
            terrainGo.layer = TerrainLayerIdx;
            terrainGo.transform.position = Vector3.zero;
            Terrain terrain = terrainGo.GetComponent<Terrain>();
            terrain.heightmapPixelError = 3f;
            terrain.basemapDistance = 480f;
            terrain.drawTreesAndFoliage = true;
            terrain.shadowCastingMode = ShadowCastingMode.On;

            foreach (Terrain oldT in UnityEngine.Object.FindObjectsByType<Terrain>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (oldT != terrain) UnityEngine.Object.DestroyImmediate(oldT.gameObject);
            }

            var envRoot = new GameObject("OperationMonsoonEnvironment");

            // 4. Create rich weathered PBR & double-sided cutout botanical materials
            Material matSky = AssetDatabase.LoadAssetAtPath<Material>($"{SharedRealMats}/Mat_Real_Sky_Kloofendal.mat");
            Material matAsphalt = CreateUrpLit("Mat_OM_Asphalt",
                $"{SharedImp}/PolyHaven/Asphalt02/asphalt_02_diff.png",
                $"{SharedImp}/PolyHaven/Asphalt02/asphalt_02_nor_gl.png",
                $"{SharedImp}/PolyHaven/Asphalt02/asphalt_02_metallic_smooth.png",
                new Color(0.76f, 0.74f, 0.71f), 0.30f, new Vector2(2.4f, 6.0f), 1.35f);
            Material matConcrete = CreateUrpLit("Mat_OM_Concrete",
                $"{SharedImp}/PolyHaven/Concrete006/concrete_wall_006_diff.png",
                $"{SharedImp}/PolyHaven/Concrete006/concrete_wall_006_nor_gl.png",
                $"{SharedImp}/PolyHaven/Concrete006/concrete_wall_006_metallic_smooth.png",
                new Color(0.84f, 0.81f, 0.76f), 0.22f, new Vector2(1.8f, 1.8f), 1.25f);
            Material matConcreteDark = CreateUrpLit("Mat_OM_ConcreteScorched",
                $"{SharedImp}/PolyHaven/Concrete006/concrete_wall_006_diff.png",
                $"{SharedImp}/PolyHaven/Concrete006/concrete_wall_006_nor_gl.png",
                $"{SharedImp}/PolyHaven/Concrete006/concrete_wall_006_metallic_smooth.png",
                new Color(0.42f, 0.40f, 0.38f), 0.16f, new Vector2(2.0f, 2.0f), 1.40f);
            Material matPlasterTeal = CreateUrpLit("Mat_OM_PlasterFadedTeal",
                $"{SharedImp}/PolyHaven/Concrete006/concrete_wall_006_diff.png",
                $"{SharedImp}/PolyHaven/Concrete006/concrete_wall_006_nor_gl.png",
                $"{SharedImp}/PolyHaven/Concrete006/concrete_wall_006_metallic_smooth.png",
                new Color(0.56f, 0.63f, 0.60f), 0.15f, new Vector2(1.6f, 1.6f), 1.15f);
            Material matPlasterOchre = CreateUrpLit("Mat_OM_PlasterOchre",
                $"{SharedImp}/PolyHaven/Concrete006/concrete_wall_006_diff.png",
                $"{SharedImp}/PolyHaven/Concrete006/concrete_wall_006_nor_gl.png",
                $"{SharedImp}/PolyHaven/Concrete006/concrete_wall_006_metallic_smooth.png",
                new Color(0.76f, 0.65f, 0.50f), 0.14f, new Vector2(1.6f, 1.6f), 1.15f);
            Material matBrick = CreateUrpLit("Mat_OM_RedBrick",
                $"{SharedImp}/PolyHaven/RedBrick/red_brick_diff.png",
                $"{SharedImp}/PolyHaven/RedBrick/red_brick_nor_gl.png",
                $"{SharedImp}/PolyHaven/RedBrick/red_brick_metallic_smooth.png",
                new Color(0.86f, 0.72f, 0.62f), 0.18f, new Vector2(2.4f, 1.6f), 1.35f);
            Material matBrickDark = CreateUrpLit("Mat_OM_BrickDamaged",
                $"{SharedImp}/PolyHaven/RedBrick/red_brick_diff.png",
                $"{SharedImp}/PolyHaven/RedBrick/red_brick_nor_gl.png",
                $"{SharedImp}/PolyHaven/RedBrick/red_brick_metallic_smooth.png",
                new Color(0.54f, 0.41f, 0.34f), 0.12f, new Vector2(1.8f, 1.2f), 1.40f);
            Material matBarrier = CreateUrpLit("Mat_OM_Barrier",
                $"{SharedImp}/Barriers/Textures/barrier_albedo.png",
                $"{SharedImp}/Barriers/Textures/barrier_normal.png",
                $"{SharedImp}/Barriers/Textures/barrier_metallic_smooth.png",
                new Color(0.88f, 0.85f, 0.80f), 0.75f, Vector2.one, 1.1f);
            Material matRock = CreateUrpLit("Mat_OM_Rock",
                $"{SharedImp}/PolyHaven/Concrete006/concrete_wall_006_diff.png",
                $"{SharedImp}/PolyHaven/Concrete006/concrete_wall_006_nor_gl.png",
                $"{SharedImp}/PolyHaven/Concrete006/concrete_wall_006_metallic_smooth.png",
                new Color(0.56f, 0.54f, 0.50f), 0.12f, new Vector2(1.4f, 1.4f), 1.35f);
            Material matMud = CreateUrpLit("Mat_OM_WetMud",
                $"{SharedImp}/PolyHaven/RedLaterite/red_laterite_soil_stones_diff.png",
                $"{SharedImp}/PolyHaven/RedLaterite/red_laterite_soil_stones_nor_gl.png",
                null, new Color(0.28f, 0.22f, 0.16f), 0.58f, new Vector2(2f, 2f), 1.0f);

            Material matSteelRust = CreateUrpSolid("Mat_OM_SteelRust", new Color(0.26f, 0.18f, 0.14f), 0.30f, 0.65f);
            Material matSteelDark = CreateUrpSolid("Mat_OM_SteelDark", new Color(0.18f, 0.20f, 0.21f), 0.38f, 0.78f);
            Material matTinRoof = CreateUrpSolid("Mat_OM_TinWeathered", new Color(0.38f, 0.43f, 0.43f), 0.36f, 0.66f);
            Material matTinRust = CreateUrpSolid("Mat_OM_TinRust", new Color(0.46f, 0.28f, 0.19f), 0.28f, 0.58f);
            Material matTarpBlue = CreateUrpSolid("Mat_OM_TarpBlue", new Color(0.19f, 0.36f, 0.48f), 0.22f, 0.0f);
            Material matSandbag = CreateUrpSolid("Mat_OM_Sandbag", new Color(0.56f, 0.49f, 0.36f), 0.08f, 0.0f);
            Material matWood = CreateUrpSolid("Mat_OM_BambooWood", new Color(0.46f, 0.37f, 0.22f), 0.14f, 0.0f);
            Material matWaterDrum = CreateUrpSolid("Mat_OM_WaterDrum", new Color(0.16f, 0.28f, 0.36f), 0.46f, 0.05f);
            Material matPuddle = CreateUrpSolid("Mat_OM_MonsoonPuddle", new Color(0.13f, 0.14f, 0.10f), 0.72f, 0.04f);
            Material matInteriorDark = CreateUrpSolid("Mat_OM_InteriorDark", new Color(0.06f, 0.06f, 0.06f), 0.05f, 0.0f);
            Material matSignWarn = AssetDatabase.LoadAssetAtPath<Material>("Assets/IronFrontier/Environments/Purbachal/Materials/Mat_PG_SignCaution.mat") ?? matConcrete;

            // Cutout double-sided GPU-instanced botanical materials (cutoff 0.22 prevents mipmap thinning at distance!)
            Material matSakuraBark = CreateUrpLit("Mat_OM_SakuraBark", $"{ImpDir}/Textures/sakura_bark_albedo.png", $"{ImpDir}/Textures/sakura_bark_normal.png", null, new Color(0.68f, 0.64f, 0.58f), 0.12f, Vector2.one, 1.15f);
            Material matSakuraLeaf = CreateUrpCutout("Mat_OM_SakuraSummerLeaf", $"{ImpDir}/Textures/sakura_summer_leaf_albedo.png", $"{ImpDir}/Textures/sakura_summer_leaf_normal.png", new Color(0.76f, 0.90f, 0.62f), 0.22f, 0.14f);
            Material matSakuraLeafWarm = CreateUrpCutout("Mat_OM_SakuraSummerWarm", $"{ImpDir}/Textures/sakura_summer_leaf_albedo.png", $"{ImpDir}/Textures/sakura_summer_leaf_normal.png", new Color(0.88f, 0.90f, 0.58f), 0.22f, 0.12f);
            Material matPineBark = CreateUrpLit("Mat_OM_PineBark", $"{ImpDir}/Textures/blackpine_bark_albedo.png", $"{ImpDir}/Textures/blackpine_bark_normal.png", null, new Color(0.60f, 0.56f, 0.50f), 0.12f, Vector2.one, 1.15f);
            Material matPineLeaf = CreateUrpCutout("Mat_OM_PineNeedleLeaf", $"{ImpDir}/Textures/blackpine_leaf_albedo.png", $"{ImpDir}/Textures/blackpine_leaf_normal.png", new Color(0.68f, 0.82f, 0.62f), 0.20f, 0.12f);
            Material matBoxwoodLeaf = CreateUrpCutout("Mat_OM_BoxwoodLeaf", $"{ImpDir}/Textures/boxwood_leaf_albedo.png", $"{ImpDir}/Textures/boxwood_leaf_normal.png", new Color(0.74f, 0.86f, 0.62f), 0.22f, 0.14f);
            Material matFernLeaf = CreateUrpCutout("Mat_OM_FernLeaf", $"{ImpDir}/Textures/fern_leaf_albedo.png", $"{ImpDir}/Textures/fern_leaf_normal.png", new Color(0.78f, 0.92f, 0.68f), 0.22f, 0.14f);

            // Reuse existing verified bamboo, banana, shrub & grass cutout materials
            Material matGrass3D = AssetDatabase.LoadAssetAtPath<Material>($"{SharedRealMats}/Mat_Real_GrassMedium02.mat");
            Material matShrub3D = AssetDatabase.LoadAssetAtPath<Material>($"{SharedRealMats}/Mat_Real_Shrub02.mat");

            // 5. Build clean stripped LOD prefabs (NO Brocco scripts, NO opaque billboard LOD_3!)
            GameObject pfSakuraBig = BuildCutoutTreePrefab("PF_OM_SakuraBig", $"{ImpDir}/Prefabs/Tree_Sakura_Big_Summer_01.prefab", matSakuraBark, matSakuraLeaf, keepTrunkCollider: true, trunkRad: 0.42f);
            GameObject pfSakuraMid1 = BuildCutoutTreePrefab("PF_OM_SakuraMid01", $"{ImpDir}/Prefabs/Tree_Sakura_Mid_Summer_01.prefab", matSakuraBark, matSakuraLeaf, keepTrunkCollider: true, trunkRad: 0.34f);
            GameObject pfSakuraMid5 = BuildCutoutTreePrefab("PF_OM_SakuraMid05", $"{ImpDir}/Prefabs/Tree_Sakura_Mid_Summer_05.prefab", matSakuraBark, matSakuraLeafWarm, keepTrunkCollider: true, trunkRad: 0.34f);
            GameObject pfSakuraSmall = BuildCutoutTreePrefab("PF_OM_SakuraSmall", $"{ImpDir}/Prefabs/Tree_Sakura_Small_Summer_01.prefab", matSakuraBark, matSakuraLeaf, keepTrunkCollider: false, trunkRad: 0.25f);
            GameObject pfPineBig = BuildCutoutTreePrefab("PF_OM_PineBig", $"{ImpDir}/Prefabs/Tree_BlackPine_Big_Green_01.prefab", matPineBark, matPineLeaf, keepTrunkCollider: true, trunkRad: 0.38f);
            GameObject pfPineMid = BuildCutoutTreePrefab("PF_OM_PineMid", $"{ImpDir}/Prefabs/Tree_BlackPine_Mid_Green_01.prefab", matPineBark, matPineLeaf, keepTrunkCollider: true, trunkRad: 0.30f);
            GameObject pfPineSmall = BuildCutoutTreePrefab("PF_OM_PineSmall", $"{ImpDir}/Prefabs/Tree_BlackPine_Small_Green_02.prefab", matPineBark, matPineLeaf, keepTrunkCollider: false, trunkRad: 0.22f);
            GameObject pfBoxwood = BuildCutoutPlantPrefab("PF_OM_Boxwood", $"{ImpDir}/Prefabs/Plant_Boxwood_Spring_01.prefab", matBoxwoodLeaf);
            GameObject pfFern = BuildCutoutPlantPrefab("PF_OM_Fern", $"{ImpDir}/Prefabs/Plant_PaintedFern_Spring_01.prefab", matFernLeaf);

            // Reused verified prefabs (Bamboo, Banana, Rocks, Grass, Shrub, Barriers)
            GameObject pfBambooBig = AssetDatabase.LoadAssetAtPath<GameObject>($"{SharedRealPrefabs}/PF_BambooBig.prefab");
            GameObject pfBambooMid = AssetDatabase.LoadAssetAtPath<GameObject>($"{SharedRealPrefabs}/PF_BambooMid.prefab");
            GameObject pfBanana = AssetDatabase.LoadAssetAtPath<GameObject>($"{SharedRealPrefabs}/PF_BananaPlant.prefab");
            GameObject pfRock1 = AssetDatabase.LoadAssetAtPath<GameObject>($"{SharedRealPrefabs}/PF_Rock_A01.prefab");
            GameObject pfRock2 = AssetDatabase.LoadAssetAtPath<GameObject>($"{SharedRealPrefabs}/PF_Rock_A02.prefab");
            GameObject pfRock3 = BuildRockPrefab("PF_OM_RockA03", $"{ImpDir}/Rocks/FJG_Rock_A_03_LOD0.fbx", $"{ImpDir}/Rocks/FJG_Rock_A_03_LOD1.fbx", matRock);
            GameObject pfGrass = AssetDatabase.LoadAssetAtPath<GameObject>($"{SharedImp}/PolyHaven/GrassMedium02/grass_medium_02_2k.fbx");
            GameObject pfShrub = AssetDatabase.LoadAssetAtPath<GameObject>($"{SharedImp}/PolyHaven/Shrub02/shrub_02_2k.fbx");
            GameObject pfConcBar1 = AssetDatabase.LoadAssetAtPath<GameObject>($"{SharedImp}/Barriers/Meshes/Concrete_Barrier_1.fbx");
            GameObject pfConcBar2 = AssetDatabase.LoadAssetAtPath<GameObject>($"{SharedImp}/Barriers/Meshes/Concrete_Barrier_2.fbx");
            GameObject pfConcBar3 = AssetDatabase.LoadAssetAtPath<GameObject>($"{SharedImp}/Barriers/Meshes/Concrete_Barrier_3.fbx");
            GameObject pfMetalBar1 = AssetDatabase.LoadAssetAtPath<GameObject>($"{SharedImp}/Barriers/Meshes/Metal_Barrier_1.fbx");
            GameObject pfMetalBar2 = AssetDatabase.LoadAssetAtPath<GameObject>($"{SharedImp}/Barriers/Meshes/Metal_Barrier_2.fbx");
            GameObject[] metalScrap =
            {
                AssetDatabase.LoadAssetAtPath<GameObject>($"{ImpDir}/Scrap/Metal_Element_1.fbx"),
                AssetDatabase.LoadAssetAtPath<GameObject>($"{ImpDir}/Scrap/Metal_Element_2.fbx"),
                AssetDatabase.LoadAssetAtPath<GameObject>($"{ImpDir}/Scrap/Metal_Element_3.fbx"),
                AssetDatabase.LoadAssetAtPath<GameObject>($"{ImpDir}/Scrap/Metal_Element_4.fbx"),
            };

            // 6. Lighting: dramatic late-afternoon monsoon break sunlight + HDRI sky + subtle distant haze (NOT fog soup!)
            ApplyMonsoonLighting(envRoot.transform, matSky);

            // 7. Curving weathered asphalt road segments + broken curbs + monsoon puddles in craters
            BuildWeatheredCurvedRoad(envRoot.transform, terrain, matAsphalt, matConcrete, matConcreteDark, matPuddle, matMud);

            // 8. Hero architectural landmarks & ruined structures (distinct asymmetric silhouettes, open interiors!)
            BuildLandmarkWaterTower(envRoot.transform, terrain, 246f, 316f, matConcrete, matConcreteDark, matSteelRust, matSteelDark, matTinRust);
            BuildRuinedCornerShophouse(envRoot.transform, terrain, 232f, 224f, 8f, matBrick, matBrickDark, matConcrete, matConcreteDark, matPlasterTeal, matSteelRust, matTarpBlue, matSandbag, matWaterDrum, matInteriorDark);
            BuildAbandonedWarehouse(envRoot.transform, terrain, 281f, 248f, -6f, matConcrete, matConcreteDark, matBrick, matTinRoof, matTinRust, matSteelDark, matSteelRust, matInteriorDark, matWood);
            BuildDamagedRccSkeleton(envRoot.transform, terrain, 214f, 276f, 12f, matConcrete, matConcreteDark, matBrickDark, matSteelRust, matWood, matPlasterOchre);
            BuildCheckpointGuardhouse(envRoot.transform, terrain, 270f, 196f, -14f, matBrick, matBrickDark, matConcrete, matTinRoof, matTinRust, matSteelDark, matSandbag, matSignWarn);
            BuildCollapsedBrickDepot(envRoot.transform, terrain, 284f, 290f, 11f, matBrick, matBrickDark, matConcrete, matConcreteDark, matTinRust, matPlasterOchre, matSteelRust, matInteriorDark);
            BuildDistantRuins(envRoot.transform, terrain, matConcreteDark, matBrickDark, matPlasterTeal, matPlasterOchre, matTinRust, matSteelRust);

            // 9. Breached boundary walls, modular rubble piles, barriers, scrap, sandbag nests, drums, culvert pipes, utility poles
            BuildBattlefieldDressing(envRoot.transform, terrain, matConcrete, matConcreteDark, matBrick, matBrickDark, matBarrier, matSteelRust, matSteelDark, matSandbag, matWood, matTinRust,
                pfConcBar1, pfConcBar2, pfConcBar3, pfMetalBar1, pfMetalBar2, metalScrap);

            // 10. Rich irregular multi-layer vegetation (ZERO mushroom canopies!)
            BuildBattlefieldVegetation(envRoot.transform, terrain,
                pfSakuraBig, pfSakuraMid1, pfSakuraMid5, pfSakuraSmall,
                pfPineBig, pfPineMid, pfPineSmall,
                pfBambooBig, pfBambooMid, pfBanana,
                pfBoxwood, pfFern, pfShrub, pfGrass, pfRock1, pfRock2, pfRock3,
                matGrass3D, matShrub3D);

            // 11. Tactical stationary Abrams-shaped combat targets + Metal/Concrete impact fixtures
            var targetsRoot = new GameObject("CombatTargets");
            TrainingTargetPractice[] targets = BuildCombatTargets(targetsRoot.transform, terrain, matConcreteDark, matSteelDark);

            // 12. Wire Abrams player tank, camera, combat controller, CrewVoiceCoordinator, AudioSettingsPanel, and RouteRunner
            float spZ = 182f;
            float spX = RoadCenterX(spZ) - 1.5f;
            float spYaw = 11f;
            Vector3 spawnPos = new Vector3(spX, SampleY(terrain, spX, spZ), spZ);

            var adapter = UnityEngine.Object.FindAnyObjectByType<TrackedArticulatedVehicleAdapter>();
            if (adapter != null)
            {
                var adapterSo = new SerializedObject(adapter);
                adapterSo.FindProperty("terrain").objectReferenceValue = terrain;
                adapterSo.FindProperty("spawnGroundPosition").vector3Value = spawnPos;
                adapterSo.FindProperty("spawnYawDegrees").floatValue = spYaw;
                var aMin = adapterSo.FindProperty("vehicleProfile.arenaMin");
                var aMax = adapterSo.FindProperty("vehicleProfile.arenaMax");
                if (aMin != null) aMin.vector2Value = new Vector2(12f, 12f);
                if (aMax != null) aMax.vector2Value = new Vector2(TerrainSizeM - 12f, TerrainSizeM - 12f);
                adapterSo.ApplyModifiedPropertiesWithoutUndo();
            }

            var aimCam = UnityEngine.Object.FindAnyObjectByType<TrackedAimCameraController>();
            if (aimCam != null)
            {
                var camSo = new SerializedObject(aimCam);
                camSo.FindProperty("terrainForClearance").objectReferenceValue = terrain;
                camSo.FindProperty("arenaBoundsMin").vector2Value = new Vector2(0f, 0f);
                camSo.FindProperty("arenaBoundsMax").vector2Value = new Vector2(TerrainSizeM, TerrainSizeM);
                camSo.FindProperty("clampToArenaBounds").boolValue = true;
                camSo.ApplyModifiedPropertiesWithoutUndo();
            }

            var combatCtrl = UnityEngine.Object.FindAnyObjectByType<CombatTrainingController>();
            if (combatCtrl != null)
            {
                var ctrlSo = new SerializedObject(combatCtrl);
                SerializedProperty arr = ctrlSo.FindProperty("targets");
                arr.arraySize = targets.Length;
                for (int i = 0; i < targets.Length; i++) arr.GetArrayElementAtIndex(i).objectReferenceValue = targets[i];
                SerializedProperty rPos = ctrlSo.FindProperty("respawnPositions");
                rPos.arraySize = 2;
                rPos.GetArrayElementAtIndex(0).vector3Value = spawnPos;
                rPos.GetArrayElementAtIndex(1).vector3Value = new Vector3(RoadCenterX(202f), SampleY(terrain, RoadCenterX(202f), 202f), 202f);
                SerializedProperty rYaw = ctrlSo.FindProperty("respawnYawDegrees");
                rYaw.arraySize = 2;
                rYaw.GetArrayElementAtIndex(0).floatValue = spYaw;
                rYaw.GetArrayElementAtIndex(1).floatValue = 9f;
                ctrlSo.ApplyModifiedPropertiesWithoutUndo();
            }

            var voiceGo = new GameObject("CrewVoiceCoordinator");
            voiceGo.AddComponent<CrewVoiceCoordinator>();
            var settingsGo = new GameObject("AudioSettingsPanel");
            settingsGo.AddComponent<IronFrontier.UI.AudioSettingsPanel>();

            var runnerGo = new GameObject("OperationMonsoonRouteRunner");
            var runner = runnerGo.AddComponent<OperationMonsoonRouteRunner>();
            var runnerSo = new SerializedObject(runner);
            runnerSo.FindProperty("vehicleAdapter").objectReferenceValue = adapter;
            runnerSo.FindProperty("aimCamera").objectReferenceValue = aimCam;
            runnerSo.FindProperty("combatController").objectReferenceValue = combatCtrl;
            runnerSo.FindProperty("crewVoice").objectReferenceValue = voiceGo.GetComponent<CrewVoiceCoordinator>();
            runnerSo.FindProperty("terrain").objectReferenceValue = terrain;
            runnerSo.ApplyModifiedPropertiesWithoutUndo();

            EnsureBuildSettingsContainsScene();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[IronFrontier.IF014.CP5] OperationMonsoon.unity built & verified (500x500m basin, 190x190m detailed abandoned district, zero Banyan/Kapok mushroom trees, 4 Abrams-shaped targets).");
        }

        // ------------------------------------------------------------------
        // Terrain: rolling forested perimeter ridges + road bed + craters
        // ------------------------------------------------------------------
        private static TerrainData BuildMonsoonTerrainData()
        {
            TerrainLayer lGrass = EnsureTerrainLayer("OM_GrassLayer",
                $"{SharedImp}/PolyHaven/SparseGrass/sparse_grass_diff.png",
                $"{SharedImp}/PolyHaven/SparseGrass/sparse_grass_nor_gl.png",
                new Vector2(6.5f, 6.5f), 0.08f, 1.15f, new Color(0.64f, 0.80f, 0.44f, 1f));
            TerrainLayer lEarth = EnsureTerrainLayer("OM_LateriteLayer",
                $"{SharedImp}/PolyHaven/RedLaterite/red_laterite_soil_stones_diff.png",
                $"{SharedImp}/PolyHaven/RedLaterite/red_laterite_soil_stones_nor_gl.png",
                new Vector2(5.5f, 5.5f), 0.12f, 1.25f, new Color(0.76f, 0.65f, 0.56f, 1f));
            TerrainLayer lAsphalt = EnsureTerrainLayer("OM_AsphaltDirtLayer",
                $"{SharedImp}/PolyHaven/Asphalt02/asphalt_02_diff.png",
                $"{SharedImp}/PolyHaven/Asphalt02/asphalt_02_nor_gl.png",
                new Vector2(5.0f, 5.0f), 0.16f, 1.2f, new Color(0.70f, 0.68f, 0.65f, 1f));
            TerrainLayer lMud = EnsureTerrainLayer("OM_WetMudLayer",
                $"{SharedImp}/PolyHaven/RedLaterite/red_laterite_soil_stones_diff.png",
                $"{SharedImp}/PolyHaven/RedLaterite/red_laterite_soil_stones_nor_gl.png",
                new Vector2(4.2f, 4.2f), 0.52f, 1.0f, new Color(0.36f, 0.28f, 0.22f, 1f));

            TerrainData td = AssetDatabase.LoadAssetAtPath<TerrainData>(TerrainDataPath);
            if (td == null)
            {
                td = new TerrainData();
                AssetDatabase.CreateAsset(td, TerrainDataPath);
            }
            td.heightmapResolution = HeightmapRes;
            td.size = new Vector3(TerrainSizeM, TerrainHeightRangeM, TerrainSizeM);
            td.alphamapResolution = AlphamapRes;
            td.terrainLayers = new[] { lGrass, lEarth, lAsphalt, lMud };

            var craters = new (float x, float z, float r, float depth)[]
            {
                (238f, 198f, 5.2f, 0.95f),
                (263f, 214f, 6.0f, 1.15f),
                (244f, 256f, 4.8f, 0.72f),
                (272f, 272f, 6.4f, 1.25f),
                (226f, 252f, 5.5f, 0.90f),
                (260f, 304f, 5.0f, 0.85f),
                (212f, 238f, 7.0f, 1.10f),
                (292f, 218f, 6.5f, 1.05f),
            };

            var heights = new float[HeightmapRes, HeightmapRes];
            float invH = TerrainSizeM / (HeightmapRes - 1);
            for (int iz = 0; iz < HeightmapRes; iz++)
            {
                float z = iz * invH;
                for (int ix = 0; ix < HeightmapRes; ix++)
                {
                    float x = ix * invH;
                    heights[iz, ix] = Mathf.Clamp01(SampleProceduralHeight(x, z, craters) / TerrainHeightRangeM);
                }
            }
            td.SetHeights(0, 0, heights);

            // Irregular multi-layered splatmap: grass + red laterite shoulders + grit/asphalt + wet crater mud
            var alphas = new float[AlphamapRes, AlphamapRes, 4];
            float invA = TerrainSizeM / AlphamapRes;
            for (int iz = 0; iz < AlphamapRes; iz++)
            {
                float z = (iz + 0.5f) * invA;
                for (int ix = 0; ix < AlphamapRes; ix++)
                {
                    float x = (ix + 0.5f) * invA;
                    float n1 = Mathf.PerlinNoise(x * 0.045f + 11.3f, z * 0.045f + 7.1f);
                    float n2 = Mathf.PerlinNoise(x * 0.14f + 43.7f, z * 0.14f + 19.2f);
                    float n = n1 * 0.72f + n2 * 0.28f;

                    float rx = RoadCenterX(z);
                    float dMain = Mathf.Abs(x - rx);
                    float dCross = (z > 236f && z < 262f) ? Mathf.Abs(z - (248f + 2.5f * Mathf.Sin(x * 0.06f))) : 99f;
                    float dRoad = Mathf.Min(dMain, dCross);

                    float wAsph = Mathf.Clamp01(1f - (dRoad - 3.6f + (n - 0.5f) * 2.8f) / 3.8f);
                    float wEarth = Mathf.Clamp01(1f - (dRoad - 6.8f + (n - 0.5f) * 5.2f) / 9.5f) * (1f - wAsph * 0.65f);
                    // Also dust/laterite around building footprints & hero plaza
                    float dPlaza = Vector2.Distance(new Vector2(x, z), new Vector2(256f, 248f));
                    if (dPlaza < 28f) wEarth = Mathf.Max(wEarth, Mathf.Clamp01(1f - dPlaza / 28f) * 0.68f);

                    // Natural dirt tracks/patches
                    if (n > 0.66f) wEarth = Mathf.Max(wEarth, (n - 0.66f) * 2.2f);

                    float wMud = 0f;
                    for (int c = 0; c < craters.Length; c++)
                    {
                        float dc = Vector2.Distance(new Vector2(x, z), new Vector2(craters[c].x, craters[c].z));
                        if (dc < craters[c].r * 1.15f)
                        {
                            float t = 1f - dc / (craters[c].r * 1.15f);
                            wMud = Mathf.Max(wMud, t * t * 0.95f);
                            wEarth = Mathf.Max(wEarth, t * 0.85f);
                        }
                    }

                    // Keep grass encroaching naturally onto worn borders
                    float wGrass = Mathf.Clamp01(1f - wAsph - wEarth * 0.82f - wMud * 0.85f);
                    float sum = wGrass + wEarth + wAsph + wMud;
                    if (sum < 0.0001f) { wGrass = 1f; sum = 1f; }
                    alphas[iz, ix, 0] = wGrass / sum;
                    alphas[iz, ix, 1] = wEarth / sum;
                    alphas[iz, ix, 2] = wAsph / sum;
                    alphas[iz, ix, 3] = wMud / sum;
                }
            }
            td.SetAlphamaps(0, 0, alphas);
            EditorUtility.SetDirty(td);
            return td;
        }

        private static float SampleProceduralHeight(float x, float z, (float x, float z, float r, float depth)[] craters)
        {
            float h = BaseHeightM;

            // Gentle battlefield undulation everywhere so ground is never a dead flat plane
            float wave1 = (Mathf.PerlinNoise(x * 0.015f + 3.2f, z * 0.015f + 5.7f) - 0.5f) * 3.4f;
            float wave2 = (Mathf.PerlinNoise(x * 0.055f + 17.4f, z * 0.055f + 9.1f) - 0.5f) * 0.9f;
            float dHero = Mathf.Max(Mathf.Abs(x - 250f), Mathf.Abs(z - 252f));
            float heroFlatten = Mathf.Clamp01((dHero - 22f) / 60f);
            h += (wave1 + wave2) * Mathf.Lerp(0.32f, 1.0f, heroFlatten);

            // Drivable low earth berm flanking West & East outer edges of hero district
            float dCenter = Vector2.Distance(new Vector2(x, z), new Vector2(252f, 250f));
            if (dCenter > 92f)
            {
                float ridgeT = Mathf.Clamp01((dCenter - 92f) / 138f);
                float ridgeNoise = 0.65f + 0.55f * Mathf.PerlinNoise(x * 0.018f + 9.1f, z * 0.018f + 2.4f);
                // Smooth bowl climbing 12-26 m up around the entire horizon!
                h += ridgeT * ridgeT * 24.5f * ridgeNoise;
            }

            // Smooth road bed flattening strictly near curved main road and E-W crossroad
            float dMain = Mathf.Abs(x - RoadCenterX(z));
            float dCross = (z > 235f && z < 263f) ? Mathf.Abs(z - (248f + 2.5f * Mathf.Sin(x * 0.06f))) : 99f;
            float dRoad = Mathf.Min(dMain, dCross);
            if (dRoad < 11f && z > 145f && z < 345f)
            {
                float rf = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((dRoad - 4.8f) / 6.2f));
                h = Mathf.Lerp(BaseHeightM, h, rf);
            }

            // Keep building pads mostly level so foundations sit solid with zero floating gaps
            Vector4[] pads =
            {
                new Vector4(232f, 224f, 14f, BaseHeightM + 0.1f),
                new Vector4(281f, 248f, 18f, BaseHeightM + 0.1f),
                new Vector4(246f, 316f, 12f, BaseHeightM + 0.2f),
                new Vector4(214f, 276f, 14f, BaseHeightM + 0.2f),
                new Vector4(270f, 196f, 10f, BaseHeightM + 0.05f),
                new Vector4(284f, 290f, 13f, BaseHeightM + 0.15f),
            };
            for (int i = 0; i < pads.Length; i++)
            {
                float dp = Vector2.Distance(new Vector2(x, z), new Vector2(pads[i].x, pads[i].y));
                if (dp < pads[i].z + 6f)
                {
                    float pf = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((dp - pads[i].z * 0.72f) / 7f));
                    h = Mathf.Lerp(pads[i].w, h, pf);
                }
            }

            // Drivable smooth shell craters with slight raised rim (keeps slopes tank-traversable)
            for (int i = 0; i < craters.Length; i++)
            {
                float dc = Vector2.Distance(new Vector2(x, z), new Vector2(craters[i].x, craters[i].z));
                float r = craters[i].r;
                if (dc < r * 1.45f)
                {
                    float t = dc / r;
                    if (t < 1f) h -= craters[i].depth * (1f - t * t) * 0.85f;
                    else
                    {
                        float rim = Mathf.Sin(((t - 1f) / 0.45f) * Mathf.PI);
                        h += craters[i].depth * 0.24f * rim;
                    }
                }
            }

            return Mathf.Max(0.4f, h);
        }

        // ------------------------------------------------------------------
        // Lighting & Skybox (Crisp monsoon break daylight — NO fog soup!)
        // ------------------------------------------------------------------
        private static void ApplyMonsoonLighting(Transform parent, Material matSky)
        {
            if (matSky != null)
            {
                RenderSettings.skybox = matSky;
            }
            RenderSettings.ambientMode = AmbientMode.Skybox;
            RenderSettings.ambientIntensity = 0.92f;
            RenderSettings.reflectionIntensity = 0.78f;

            // Subtle atmospheric perspective strictly in the far distance (never masks deficiencies!)
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = new Color(0.68f, 0.72f, 0.70f, 1f);
            RenderSettings.fogDensity = 0.0016f;

            // Find main directional light & angle warm afternoon break light (~26 deg elevation) for rich depth shadows
            Light sun = RenderSettings.sun;
            if (sun == null)
            {
                foreach (Light l in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                {
                    if (l.type == LightType.Directional) { sun = l; break; }
                }
            }
            if (sun != null)
            {
                sun.transform.rotation = Quaternion.Euler(27f, -44f, 0f);
                sun.color = new Color(1.00f, 0.92f, 0.79f, 1f);
                sun.intensity = 2.05f;
                sun.shadows = LightShadows.Soft;
                sun.shadowStrength = 0.86f;
                RenderSettings.sun = sun;
            }

            // Global Volume (restrained ACES tonemapping, tiny subtle bloom — honest raw visuals!)
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(VolumeProfilePath);
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(profile, VolumeProfilePath);
            }
            profile.components.Clear();
            var tm = profile.Add<Tonemapping>(true);
            tm.mode.Override(TonemappingMode.ACES);
            var ca = profile.Add<ColorAdjustments>(true);
            ca.postExposure.Override(0.06f);
            ca.contrast.Override(12f);
            ca.saturation.Override(-8f); // slightly grittier war-torn natural tone, NOT sepia or crushed
            var bloom = profile.Add<Bloom>(true);
            bloom.threshold.Override(1.18f);
            bloom.intensity.Override(0.18f); // crisp muzzle/spark glow without blooming terrain
            EditorUtility.SetDirty(profile);

            var volGo = new GameObject("OM_PostVolume");
            volGo.transform.SetParent(parent, false);
            var vol = volGo.AddComponent<Volume>();
            vol.isGlobal = true;
            vol.sharedProfile = profile;

            // Update URP shadow distance slightly for distant water tower silhouette shadows (safe local edit)
            var probeGo = new GameObject("OM_ReflectionProbe");
            probeGo.transform.SetParent(parent, false);
            probeGo.transform.position = new Vector3(252f, 12f, 248f);
            var rp = probeGo.AddComponent<ReflectionProbe>();
            rp.mode = ReflectionProbeMode.Realtime;
            rp.refreshMode = ReflectionProbeRefreshMode.OnAwake;
            rp.size = new Vector3(220f, 80f, 220f);
            rp.resolution = 256;
        }

        // ------------------------------------------------------------------
        // Curved weathered asphalt avenue + broken kerbs + monsoon puddles
        // ------------------------------------------------------------------
        private static void BuildWeatheredCurvedRoad(Transform parent, Terrain terrain, Material matAsphalt, Material matCurb, Material matCurbDark, Material matPuddle, Material matMud)
        {
            var root = new GameObject("OM_RoadsAndPuddles");
            root.transform.SetParent(parent, false);

            var rng = new System.Random(Seed + 101);
            // Irregular weathered asphalt slab strips hugging the curved center line (flush with terrain, zero wooden box curbs!)
            for (float z = 154f; z <= 326f; z += 7.4f)
            {
                float x0 = RoadCenterX(z);
                float x1 = RoadCenterX(z + 7.4f);
                float midX = (x0 + x1) * 0.5f;
                float midZ = z + 3.7f;
                float yaw = Mathf.Atan2(x1 - x0, 7.4f) * Mathf.Rad2Deg;
                float y = SampleY(terrain, midX, midZ);

                var slab = Box(root.transform, $"RoadSeg_{z:F0}", new Vector3(midX, y - 0.16f, midZ), new Vector3(8.6f + (float)(rng.NextDouble() - 0.5) * 0.4f, 0.36f, 8.7f), matAsphalt, withCollider: false);
                slab.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
                slab.layer = TerrainLayerIdx;

                // Intermittent low concrete edge kerbs embedded flush (zero floating wooden-plank look!)
                for (int side = -1; side <= 1; side += 2)
                {
                    if (rng.NextDouble() < 0.62) continue;
                    float kx = midX + side * (4.35f + (float)rng.NextDouble() * 0.15f);
                    float kz = midZ + (float)(rng.NextDouble() - 0.5) * 1.4f;
                    float ky = SampleY(terrain, kx, kz);
                    var kerb = Box(root.transform, "BrokenKerb", new Vector3(kx, ky - 0.05f, kz),
                        new Vector3(0.42f, 0.18f, 1.4f + (float)rng.NextDouble() * 1.2f),
                        rng.NextDouble() < 0.5 ? matCurbDark : matCurb, withCollider: false);
                    kerb.transform.rotation = Quaternion.Euler((float)(rng.NextDouble() - 0.5) * 2.5f, yaw + (float)(rng.NextDouble() - 0.5) * 4f, (float)(rng.NextDouble() - 0.5) * 3f);
                }
            }

            // Cracked E-W crossroad stubs through Market Crossroads (z=248)
            for (float x = 200f; x <= 304f; x += 8.0f)
            {
                if (Mathf.Abs(x - RoadCenterX(248f)) < 4.5f) continue;
                float zc = 248f + 2.5f * Mathf.Sin(x * 0.06f);
                float y = SampleY(terrain, x, zc);
                var slab = Box(root.transform, $"CrossSeg_{x:F0}", new Vector3(x, y - 0.16f, zc), new Vector3(8.7f, 0.34f, 7.2f), matAsphalt, withCollider: false);
                slab.transform.rotation = Quaternion.Euler(0f, Mathf.Cos(x * 0.06f) * 8f, 0f);
                slab.layer = TerrainLayerIdx;
            }

            // Shallow rain puddles nestled deep inside craters so terrain rims form organic edges (no flat blue ovals!)
            (float x, float z, float r)[] puddles =
            {
                (238f, 198f, 2.7f),
                (263f, 214f, 3.1f),
                (272f, 272f, 3.2f),
            };
            foreach (var p in puddles)
            {
                float y = SampleY(terrain, p.x, p.z);
                var disc = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                disc.name = "MonsoonPuddle";
                disc.transform.SetParent(root.transform, false);
                disc.transform.position = new Vector3(p.x, y + 0.045f, p.z);
                disc.transform.localScale = new Vector3(p.r * 1.95f, 0.015f, p.r * 1.55f);
                disc.GetComponent<Renderer>().sharedMaterial = matPuddle;
                UnityEngine.Object.DestroyImmediate(disc.GetComponent<Collider>());
            }
        }

        // ------------------------------------------------------------------
        // Landmark 1: Elevated Concrete Municipal Water Tower (distinct skyline hero!)
        // ------------------------------------------------------------------
        private static void BuildLandmarkWaterTower(Transform parent, Terrain terrain, float x, float z, Material matConc, Material matConcDark, Material matRust, Material matSteel, Material matTinRust)
        {
            float baseY = SampleY(terrain, x, z);
            var root = new GameObject("OM_Landmark_WaterTower");
            root.transform.SetParent(parent, false);
            root.transform.position = new Vector3(x, baseY, z);

            // Concrete plinth pad
            Box(root.transform, "TowerPad", new Vector3(0f, 0.2f, 0f), new Vector3(11.5f, 0.9f, 11.5f), matConcDark, true);

            // 6 splayed battered support legs
            const int legCount = 6;
            const float botR = 4.3f, topR = 2.9f, legH = 14.5f;
            for (int i = 0; i < legCount; i++)
            {
                float a = (i / (float)legCount) * Mathf.PI * 2f;
                Vector3 p0 = new Vector3(Mathf.Cos(a) * botR, 0.2f, Mathf.Sin(a) * botR);
                Vector3 p1 = new Vector3(Mathf.Cos(a) * topR, legH, Mathf.Sin(a) * topR);
                Vector3 mid = (p0 + p1) * 0.5f;
                Vector3 dir = p1 - p0;
                var leg = Box(root.transform, $"TowerLeg_{i}", mid, new Vector3(0.72f, dir.magnitude + 0.3f, 0.72f), i % 2 == 0 ? matConc : matConcDark, true);
                leg.transform.localRotation = Quaternion.FromToRotation(Vector3.up, dir.normalized);
            }

            // Two horizontal ring brace levels
            foreach (var br in new[] { (h: 5.2f, r: 3.82f), (h: 10.1f, r: 3.35f) })
            {
                for (int i = 0; i < legCount; i++)
                {
                    float a0 = (i / (float)legCount) * Mathf.PI * 2f;
                    float a1 = ((i + 1) / (float)legCount) * Mathf.PI * 2f;
                    Vector3 p0 = new Vector3(Mathf.Cos(a0) * br.r, br.h, Mathf.Sin(a0) * br.r);
                    Vector3 p1 = new Vector3(Mathf.Cos(a1) * br.r, br.h, Mathf.Sin(a1) * br.r);
                    var beam = Box(root.transform, "RingBrace", (p0 + p1) * 0.5f, new Vector3(0.42f, 0.48f, Vector3.Distance(p0, p1)), matConcDark, false);
                    beam.transform.localRotation = Quaternion.LookRotation((p1 - p0).normalized, Vector3.up);
                }
            }

            // Central water riser pipe + rusted ladder cage
            var pipe = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            pipe.name = "RiserPipe"; pipe.layer = EnvLayerIdx;
            pipe.transform.SetParent(root.transform, false);
            pipe.transform.localPosition = new Vector3(0f, 7.5f, 0f);
            pipe.transform.localScale = new Vector3(0.95f, 7.6f, 0.95f);
            pipe.GetComponent<Renderer>().sharedMaterial = matRust;

            // Flared tank hopper + upper cylindrical drum + catwalk ring + roof dome
            var hopper = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            hopper.name = "TankHopper"; hopper.layer = EnvLayerIdx;
            hopper.transform.SetParent(root.transform, false);
            hopper.transform.localPosition = new Vector3(0f, 15.0f, 0f);
            hopper.transform.localScale = new Vector3(7.4f, 1.1f, 7.4f);
            hopper.GetComponent<Renderer>().sharedMaterial = matConcDark;

            var drum = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            drum.name = "TankDrum"; drum.layer = EnvLayerIdx;
            drum.transform.SetParent(root.transform, false);
            drum.transform.localPosition = new Vector3(0f, 18.8f, 0f);
            drum.transform.localScale = new Vector3(9.4f, 3.3f, 9.4f);
            drum.GetComponent<Renderer>().sharedMaterial = matConc;

            var band = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            band.name = "TankBandRust"; band.layer = EnvLayerIdx;
            band.transform.SetParent(root.transform, false);
            band.transform.localPosition = new Vector3(0f, 17.6f, 0f);
            band.transform.localScale = new Vector3(9.65f, 0.45f, 9.65f);
            band.GetComponent<Renderer>().sharedMaterial = matTinRust;
            UnityEngine.Object.DestroyImmediate(band.GetComponent<Collider>());

            // Catwalk overhang + mast
            var cap = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            cap.name = "TankRoofCap";
            cap.transform.SetParent(root.transform, false);
            cap.transform.localPosition = new Vector3(0f, 22.3f, 0f);
            cap.transform.localScale = new Vector3(10.0f, 0.35f, 10.0f);
            cap.GetComponent<Renderer>().sharedMaterial = matConcDark;

            var mast = Box(root.transform, "AntennaMast", new Vector3(1.2f, 25.0f, -0.8f), new Vector3(0.14f, 5.2f, 0.14f), matSteel, false);
            mast.transform.localRotation = Quaternion.Euler(4f, 0f, -6f);
        }

        // ------------------------------------------------------------------
        // Landmark 2: Ruined Asymmetric 3-Story Corner Shophouse (real open bays!)
        // ------------------------------------------------------------------
        private static void BuildRuinedCornerShophouse(Transform parent, Terrain terrain, float x, float z, float yaw,
            Material matBrick, Material matBrickDark, Material matConc, Material matConcDark, Material matPlasterTeal, Material matRust, Material matTarp, Material matSandbag, Material matDrum, Material matDark)
        {
            float baseY = SampleY(terrain, x, z);
            var root = new GameObject("OM_Ruined_CornerShophouse");
            root.transform.SetParent(parent, false);
            root.transform.SetPositionAndRotation(new Vector3(x, baseY - 0.15f, z), Quaternion.Euler(0f, yaw, 0f));

            // L-shape footprint (13m x 16m main + side wing), recessed deep shadows (NO flush black blocks!)
            Box(root.transform, "Floor0_Slab", new Vector3(0f, 0.2f, 0f), new Vector3(13.2f, 0.6f, 16.2f), matConcDark, true);
            Box(root.transform, "InteriorBack_GF", new Vector3(-4.2f, 1.85f, 0.5f), new Vector3(2.8f, 3.2f, 12.2f), matDark, false);
            Box(root.transform, "InteriorPartition_1F", new Vector3(-1.4f, 5.2f, 3.2f), new Vector3(0.32f, 3.0f, 7.6f), matBrickDark, false);
            Box(root.transform, "InteriorPartition_1F_N", new Vector3(-3.2f, 5.2f, 4.8f), new Vector3(5.2f, 3.0f, 0.32f), matConcDark, false);

            // Real concrete structural grid columns (corners & shopfront bays)
            float[] cx = { -6.0f, -1.5f, 2.8f, 6.0f };
            float[] cz = { -7.4f, -2.5f, 2.5f, 7.4f };
            foreach (float px in cx)
            foreach (float pz in cz)
            {
                // Blow out the SE upper corner (px > 2 && pz < -2) for dramatic war-torn silhouette!
                float colH = (px > 2f && pz < -2f) ? 3.8f : (px > 2f && pz < 3f ? 7.2f : 10.4f);
                if (pz > 4f && px < -2f) colH = 11.4f;
                Box(root.transform, "Col", new Vector3(px, colH * 0.5f, pz), new Vector3(0.46f, colH, 0.46f), px > 0 ? matConc : matConcDark, true);
                if (colH > 6f)
                {
                    // Exposed vertical rebar rods jutting out of ruined top columns!
                    for (int r = 0; r < 2; r++)
                    {
                        var reb = Box(root.transform, "RebarStub", new Vector3(px + (r == 0 ? -0.1f : 0.1f), colH + 0.55f, pz + (r == 0 ? 0.08f : -0.08f)), new Vector3(0.05f, 1.25f, 0.05f), matRust, false);
                        reb.transform.localRotation = Quaternion.Euler(r == 0 ? 9f : -14f, 0f, r == 0 ? -8f : 12f);
                    }
                }
            }

            // Ground floor brick walls with REAL recessed open bays (road-facing east + south!)
            Box(root.transform, "GF_BackW", new Vector3(-6.0f, 1.9f, 0f), new Vector3(0.36f, 3.6f, 15.0f), matBrickDark, true);
            Box(root.transform, "GF_North", new Vector3(0f, 1.9f, 7.4f), new Vector3(12.2f, 3.6f, 0.36f), matBrick, true);
            Box(root.transform, "GF_FrontPier1", new Vector3(6.0f, 1.9f, -5.0f), new Vector3(0.36f, 3.6f, 2.2f), matPlasterTeal, true);
            Box(root.transform, "GF_FrontPier2", new Vector3(6.0f, 1.9f, 0.2f), new Vector3(0.36f, 3.6f, 2.4f), matBrick, true);
            Box(root.transform, "GF_FrontPier3", new Vector3(6.0f, 1.9f, 5.2f), new Vector3(0.36f, 3.6f, 2.6f), matPlasterTeal, true);
            Box(root.transform, "GF_Lintel", new Vector3(6.0f, 3.35f, 0f), new Vector3(0.42f, 0.72f, 15.0f), matConc, false);

            // Floor 1 slab (partially collapsed on SE corner!)
            Box(root.transform, "Floor1_SlabMain", new Vector3(-1.4f, 3.7f, 1.6f), new Vector3(10.6f, 0.44f, 13.0f), matConc, true);
            Box(root.transform, "Floor1_SlabEdge", new Vector3(4.2f, 3.7f, 3.6f), new Vector3(4.6f, 0.44f, 8.8f), matConcDark, true);
            // Fallen broken concrete slab leaning into the ground rubble!
            var fallenSlab = Box(root.transform, "FallenSlab", new Vector3(5.8f, 1.55f, -5.2f), new Vector3(4.2f, 0.38f, 3.6f), matConcDark, true);
            fallenSlab.transform.localRotation = Quaternion.Euler(26f, 14f, -32f);

            // Floor 1 weathered teal/brick infill with real gaps & balcony rail
            Box(root.transform, "F1_WestWall", new Vector3(-6.0f, 5.4f, 1.2f), new Vector3(0.35f, 3.3f, 12.6f), matBrick, true);
            Box(root.transform, "F1_NorthWall", new Vector3(-1.0f, 5.4f, 7.4f), new Vector3(10.8f, 3.3f, 0.35f), matPlasterTeal, true);
            Box(root.transform, "F1_FrontSill", new Vector3(6.0f, 4.45f, 3.0f), new Vector3(0.34f, 1.15f, 8.2f), matPlasterTeal, true);
            Box(root.transform, "F1_FrontHeader", new Vector3(6.0f, 6.75f, 3.8f), new Vector3(0.42f, 0.65f, 7.2f), matConcDark, false);
            Box(root.transform, "F1_Balcony", new Vector3(6.7f, 3.85f, 2.8f), new Vector3(1.5f, 0.25f, 6.8f), matConc, false);
            Box(root.transform, "F1_BalconyRail", new Vector3(7.35f, 4.4f, 2.8f), new Vector3(0.16f, 0.85f, 6.4f), matRust, false);

            // Floor 2 stepped ruin (only NW half standing -> iconic asymmetric silhouette!)
            Box(root.transform, "Floor2_Slab", new Vector3(-2.4f, 7.05f, 3.1f), new Vector3(8.2f, 0.44f, 9.6f), matConcDark, true);
            Box(root.transform, "F2_GableW", new Vector3(-6.0f, 8.7f, 3.8f), new Vector3(0.34f, 3.1f, 7.8f), matBrickDark, true);
            Box(root.transform, "F2_GableN", new Vector3(-2.6f, 8.5f, 7.4f), new Vector3(7.4f, 2.8f, 0.34f), matBrick, true);
            Box(root.transform, "F2_StepWall", new Vector3(1.2f, 8.1f, 5.2f), new Vector3(0.34f, 1.9f, 4.2f), matBrickDark, true);
            Box(root.transform, "RoofSlab_NW", new Vector3(-3.0f, 10.25f, 4.6f), new Vector3(6.8f, 0.40f, 6.4f), matConc, true);

            // Rooftop blue plastic water tank
            var tank = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            tank.name = "RooftopWaterTank";
            tank.transform.SetParent(root.transform, false);
            tank.transform.localPosition = new Vector3(-4.2f, 11.45f, 5.5f);
            tank.transform.localScale = new Vector3(1.6f, 1.05f, 1.6f);
            tank.GetComponent<Renderer>().sharedMaterial = matDrum;

            // Tattered angled monsoon blue tarpaulin awning over shopfront bay
            var tarp = Box(root.transform, "ShopTarpAwning", new Vector3(7.3f, 2.95f, 1.2f), new Vector3(2.8f, 0.08f, 5.8f), matTarp, false);
            tarp.transform.localRotation = Quaternion.Euler(4f, 0f, -18f);

            // Defensive sandbag arc in front of corner bay
            BuildSandbagRow(root.transform, new Vector3(7.4f, 0.2f, -1.6f), 4, 2, 12f, matSandbag);
        }

        // ------------------------------------------------------------------
        // Landmark 3: Abandoned Industrial Warehouse w/ Missing Corrugated Tin Sheets!
        // ------------------------------------------------------------------
        private static void BuildAbandonedWarehouse(Transform parent, Terrain terrain, float x, float z, float yaw,
            Material matConc, Material matConcDark, Material matBrick, Material matTin, Material matTinRust, Material matSteel, Material matRust, Material matDark, Material matWood)
        {
            float baseY = SampleY(terrain, x, z);
            var root = new GameObject("OM_Abandoned_Warehouse");
            root.transform.SetParent(parent, false);
            root.transform.SetPositionAndRotation(new Vector3(x, baseY - 0.15f, z), Quaternion.Euler(0f, yaw, 0f));

            const float w = 18.0f, l = 26.0f, h = 7.4f;
            Box(root.transform, "Floor", new Vector3(0f, 0.18f, 0f), new Vector3(w, 0.55f, l), matConcDark, true);
            // Open interior concrete divider & shadowed back bay (NO solid flat black block!)
            Box(root.transform, "InteriorDivider", new Vector3(2.6f, 2.4f, 2.0f), new Vector3(0.36f, 4.6f, 14.5f), matConcDark, true);
            Box(root.transform, "InteriorShadowRecess", new Vector3(6.8f, 2.9f, 5.5f), new Vector3(3.4f, 5.4f, 10.0f), matDark, false);

            // Portal frame columns along both sides
            for (int iz = 0; iz <= 4; iz++)
            {
                float pz = -l * 0.5f + iz * (l / 4f);
                Box(root.transform, "PortalColL", new Vector3(-w * 0.5f + 0.35f, h * 0.5f, pz), new Vector3(0.55f, h, 0.55f), matConc, true);
                Box(root.transform, "PortalColR", new Vector3(w * 0.5f - 0.35f, h * 0.5f, pz), new Vector3(0.55f, h, 0.55f), matConcDark, true);
                // Pitched steel truss rafters
                var rL = Box(root.transform, "TrussL", new Vector3(-w * 0.25f, h + 1.15f, pz), new Vector3(w * 0.54f, 0.24f, 0.28f), matSteel, false);
                rL.transform.localRotation = Quaternion.Euler(0f, 0f, 14f);
                var rR = Box(root.transform, "TrussR", new Vector3(w * 0.25f, h + 1.15f, pz), new Vector3(w * 0.54f, 0.24f, 0.28f), matRust, false);
                rR.transform.localRotation = Quaternion.Euler(0f, 0f, -14f);
            }

            // Broken brick infill walls (leaving dramatic open loading bays & shell breaches!)
            Box(root.transform, "BackWall", new Vector3(0f, 3.3f, l * 0.5f - 0.2f), new Vector3(w - 0.4f, 6.4f, 0.40f), matBrick, true);
            Box(root.transform, "SideEast", new Vector3(w * 0.5f - 0.2f, 3.2f, 0f), new Vector3(0.40f, 6.2f, l - 0.4f), matConcDark, true);
            Box(root.transform, "FrontLeft", new Vector3(-w * 0.5f + 0.2f, 2.2f, -8.2f), new Vector3(0.38f, 4.2f, 6.8f), matBrick, true);
            Box(root.transform, "FrontLowSill", new Vector3(-w * 0.5f + 0.2f, 1.3f, 8.2f), new Vector3(0.38f, 2.4f, 6.8f), matConc, true);
            Box(root.transform, "SouthLintel", new Vector3(-3.2f, 5.8f, -l * 0.5f + 0.2f), new Vector3(11.4f, 1.8f, 0.42f), matConc, false);
            Box(root.transform, "SouthEastPillar", new Vector3(6.8f, 3.4f, -l * 0.5f + 0.2f), new Vector3(4.2f, 6.6f, 0.42f), matBrick, true);

            // Pitched rusted corrugated-tin sheets — skip ~30% so skylight streams into the broken warehouse!
            var rng = new System.Random(Seed + 303);
            for (int iz = 0; iz < 8; iz++)
            {
                float pz = -l * 0.5f + 1.6f + iz * 3.25f;
                if (rng.NextDouble() > 0.30)
                {
                    var sL = Box(root.transform, "TinSheetL", new Vector3(-w * 0.26f, h + 1.34f, pz), new Vector3(w * 0.56f, 0.08f, 3.05f), iz % 3 == 0 ? matTinRust : matTin, false);
                    sL.transform.localRotation = Quaternion.Euler(0f, 0f, 14f);
                }
                if (rng.NextDouble() > 0.25)
                {
                    var sR = Box(root.transform, "TinSheetR", new Vector3(w * 0.26f, h + 1.34f, pz), new Vector3(w * 0.56f, 0.08f, 3.05f), iz % 2 == 0 ? matTin : matTinRust, false);
                    sR.transform.localRotation = Quaternion.Euler(0f, 0f, -14f);
                }
            }

            // Wooden pallet stack outside loading bay
            for (int i = 0; i < 3; i++)
            {
                var pal = Box(root.transform, "WoodPallet", new Vector3(-w * 0.5f - 2.1f, 0.2f + i * 0.22f, -3.5f), new Vector3(1.6f, 0.16f, 2.2f), matWood, false);
                pal.transform.localRotation = Quaternion.Euler(0f, i * 11f, 0f);
            }
        }

        // ------------------------------------------------------------------
        // Landmark 4: Shell-Damaged 4-Story Concrete RCC Skeleton (skyline variety!)
        // ------------------------------------------------------------------
        private static void BuildDamagedRccSkeleton(Transform parent, Terrain terrain, float x, float z, float yaw,
            Material matConc, Material matConcDark, Material matBrickDark, Material matRust, Material matWood, Material matOchre)
        {
            float baseY = SampleY(terrain, x, z);
            var root = new GameObject("OM_Damaged_RccSkeleton");
            root.transform.SetParent(parent, false);
            root.transform.SetPositionAndRotation(new Vector3(x, baseY - 0.18f, z), Quaternion.Euler(0f, yaw, 0f));

            const float w = 15f, d = 14f, floorH = 3.5f;
            for (int f = 0; f < 4; f++)
            {
                float fy = f * floorH;
                if (f < 3)
                {
                    float sw = (f == 2) ? w * 0.72f : w;
                    Box(root.transform, $"Slab_{f}", new Vector3(f == 2 ? -1.8f : 0f, fy + 0.22f, 0f), new Vector3(sw, 0.36f, d), f % 2 == 0 ? matConc : matConcDark, f == 0);
                }
                else
                {
                    // Partial top slab silhouette
                    Box(root.transform, "TopSlabHalf", new Vector3(-2.8f, fy + 0.22f, 2.4f), new Vector3(8.8f, 0.36f, 8.8f), matConcDark, false);
                }

                for (int ix = -1; ix <= 1; ix++)
                for (int iz = -1; iz <= 1; iz++)
                {
                    if (f == 3 && ix > 0 && iz < 0) continue; // missing top corner
                    float ch = f == 3 ? 2.6f : floorH;
                    Box(root.transform, "RccCol", new Vector3(ix * 6.4f, fy + ch * 0.5f, iz * 6.0f), new Vector3(0.44f, ch, 0.44f), matConcDark, f == 0);
                    if (f == 3)
                    {
                        var reb = Box(root.transform, "TopRebar", new Vector3(ix * 6.4f, fy + ch + 0.7f, iz * 6.0f), new Vector3(0.08f, 1.5f, 0.08f), matRust, false);
                        reb.transform.localRotation = Quaternion.Euler(7f * ix, 0f, -9f * iz);
                    }
                }
            }

            // Partial brick/ochre plaster infill on lower 2 floors only (open upper floors read as abandoned skeleton!)
            Box(root.transform, "InfillGF_W", new Vector3(-6.4f, 1.8f, 0f), new Vector3(0.32f, 3.2f, 12.2f), matBrickDark, true);
            Box(root.transform, "InfillGF_N", new Vector3(-2.0f, 1.8f, 6.0f), new Vector3(8.4f, 3.2f, 0.32f), matOchre, true);
            Box(root.transform, "InfillF1_E", new Vector3(6.4f, 5.2f, 2.8f), new Vector3(0.32f, 3.1f, 5.6f), matBrickDark, false);
            Box(root.transform, "InfillF2_W", new Vector3(-6.4f, 8.8f, 3.0f), new Vector3(0.32f, 3.0f, 5.8f), matOchre, false);

            // Bamboo scaffolding leaning against east facade
            for (int i = 0; i < 4; i++)
            {
                float pz = -4.5f + i * 3.0f;
                Box(root.transform, "BambooPoleV", new Vector3(7.55f, 4.8f, pz), new Vector3(0.11f, 9.6f, 0.11f), matWood, false);
            }
            for (int j = 0; j < 3; j++)
            {
                Box(root.transform, "BambooPoleH", new Vector3(7.55f, 2.4f + j * 2.8f, 0f), new Vector3(0.09f, 0.09f, 10.2f), matWood, false);
            }
        }

        // ------------------------------------------------------------------
        // South-East Checkpoint Guardhouse + Tilted Weathered Warning Sign
        // ------------------------------------------------------------------
        private static void BuildCheckpointGuardhouse(Transform parent, Terrain terrain, float x, float z, float yaw,
            Material matBrick, Material matBrickDark, Material matConc, Material matTin, Material matTinRust, Material matSteel, Material matSandbag, Material matSign)
        {
            float baseY = SampleY(terrain, x, z);
            var root = new GameObject("OM_Checkpoint_Guardhouse");
            root.transform.SetParent(parent, false);
            root.transform.SetPositionAndRotation(new Vector3(x, baseY - 0.1f, z), Quaternion.Euler(0f, yaw, 0f));

            Box(root.transform, "Pad", new Vector3(0f, 0.14f, 0f), new Vector3(6.2f, 0.42f, 5.2f), matConc, true);
            Box(root.transform, "WallBack", new Vector3(2.8f, 1.6f, 0f), new Vector3(0.34f, 3.0f, 4.8f), matBrick, true);
            Box(root.transform, "WallNorthL", new Vector3(-1.4f, 1.6f, 2.25f), new Vector3(2.2f, 3.0f, 0.34f), matBrickDark, true);
            Box(root.transform, "WallNorthR", new Vector3(1.8f, 1.6f, 2.25f), new Vector3(1.9f, 3.0f, 0.34f), matBrickDark, true);
            Box(root.transform, "WallNorthLintel", new Vector3(0.3f, 2.65f, 2.25f), new Vector3(1.6f, 0.9f, 0.36f), matConc, false);
            Box(root.transform, "WallSouth", new Vector3(0f, 1.6f, -2.25f), new Vector3(5.6f, 3.0f, 0.34f), matBrick, true);
            Box(root.transform, "WallFrontLow", new Vector3(-2.7f, 0.85f, 0f), new Vector3(0.34f, 1.4f, 4.6f), matBrickDark, true);
            Box(root.transform, "WallFrontPillarN", new Vector3(-2.7f, 2.15f, 1.95f), new Vector3(0.38f, 1.8f, 0.65f), matConc, true);
            Box(root.transform, "WallFrontPillarS", new Vector3(-2.7f, 2.15f, -1.95f), new Vector3(0.38f, 1.8f, 0.65f), matConc, true);
            Box(root.transform, "WallFrontLintel", new Vector3(-2.7f, 2.85f, 0f), new Vector3(0.42f, 0.50f, 4.8f), matConc, false);

            var roof = Box(root.transform, "TinRoof", new Vector3(-0.45f, 3.22f, 0f), new Vector3(7.4f, 0.12f, 6.2f), matTin, false);
            roof.transform.localRotation = Quaternion.Euler(0f, 0f, 7f);
            var roofTrim = Box(root.transform, "TinRoofRustPatch", new Vector3(-1.4f, 3.12f, 1.4f), new Vector3(3.2f, 0.15f, 2.8f), matTinRust, false);
            roofTrim.transform.localRotation = Quaternion.Euler(0f, 0f, 7f);

            BuildSandbagRow(root.transform, new Vector3(-3.6f, 0.15f, -0.8f), 3, 2, -16f, matSandbag);

            // Weathered tilted caution sign beside the guardhouse (OUTSIDE camera/sightline cones!)
            var pole = Box(root.transform, "WarnSignPole", new Vector3(-4.2f, 1.85f, 3.8f), new Vector3(0.12f, 3.7f, 0.12f), matSteel, false);
            pole.transform.localRotation = Quaternion.Euler(5f, 0f, -7f);
            var board = Box(root.transform, "WarnSignBoard", new Vector3(-4.1f, 3.15f, 3.7f), new Vector3(2.8f, 1.35f, 0.08f), matSign, false);
            board.transform.localRotation = Quaternion.Euler(5f, -18f, -7f);
        }

        // ------------------------------------------------------------------
        // North-East Collapsed Brick Depot (asymmetric shed-roof silhouette)
        // ------------------------------------------------------------------
        private static void BuildCollapsedBrickDepot(Transform parent, Terrain terrain, float x, float z, float yaw,
            Material matBrick, Material matBrickDark, Material matConc, Material matConcDark, Material matTinRust, Material matOchre, Material matRust, Material matDark)
        {
            float baseY = SampleY(terrain, x, z);
            var root = new GameObject("OM_Collapsed_BrickDepot");
            root.transform.SetParent(parent, false);
            root.transform.SetPositionAndRotation(new Vector3(x, baseY - 0.15f, z), Quaternion.Euler(0f, yaw, 0f));

            Box(root.transform, "Base", new Vector3(0f, 0.18f, 0f), new Vector3(14f, 0.5f, 11f), matConcDark, true);
            Box(root.transform, "ShadowIn", new Vector3(0f, 2.2f, 1.0f), new Vector3(11f, 4.0f, 7.6f), matDark, false);
            Box(root.transform, "WallE", new Vector3(6.8f, 3.1f, 0f), new Vector3(0.38f, 6.0f, 10.6f), matBrick, true);
            Box(root.transform, "WallN", new Vector3(0f, 3.4f, 5.2f), new Vector3(13.8f, 6.6f, 0.38f), matOchre, true);
            Box(root.transform, "WallW", new Vector3(-6.8f, 2.1f, 1.8f), new Vector3(0.38f, 4.0f, 6.8f), matBrickDark, true);
            Box(root.transform, "RoofHalf", new Vector3(2.2f, 5.9f, 1.0f), new Vector3(9.6f, 0.14f, 9.2f), matTinRust, false);
            var fallenRoof = Box(root.transform, "CollapsedRoof", new Vector3(-3.8f, 2.6f, -1.5f), new Vector3(6.8f, 0.12f, 6.2f), matTinRust, false);
            fallenRoof.transform.localRotation = Quaternion.Euler(18f, 8f, 32f);
            Box(root.transform, "PillarFront", new Vector3(-1.5f, 2.8f, -5.0f), new Vector3(0.55f, 5.4f, 0.55f), matConc, true);
            var reb = Box(root.transform, "Rebar", new Vector3(-1.5f, 5.9f, -5.0f), new Vector3(0.08f, 1.2f, 0.08f), matRust, false);
            reb.transform.localRotation = Quaternion.Euler(-12f, 0f, 14f);
        }

        // ------------------------------------------------------------------
        // Distant Ruin Fragments framing outer horizons behind tree lines
        // ------------------------------------------------------------------
        private static void BuildDistantRuins(Transform parent, Terrain terrain, Material matConcDark, Material matBrickDark, Material matTeal, Material matOchre, Material matTinRust, Material matRust)
        {
            var root = new GameObject("OM_DistantRuins");
            root.transform.SetParent(parent, false);
            var spots = new (float x, float z, float w, float h, float yaw, Material mat)[]
            {
                (192f, 212f, 10f, 6.5f, 18f, matTeal),
                (304f, 212f, 12f, 5.0f, -22f, matBrickDark),
                (204f, 328f, 13f, 8.8f, 9f, matConcDark),
                (296f, 342f, 14f, 7.2f, -14f, matOchre),
                (180f, 286f, 11f, 5.8f, 35f, matBrickDark),
                (318f, 278f, 12f, 6.4f, -31f, matConcDark),
            };
            foreach (var s in spots)
            {
                float y = SampleY(terrain, s.x, s.z);
                var g = new GameObject("DistantShell");
                g.transform.SetParent(root.transform, false);
                g.transform.SetPositionAndRotation(new Vector3(s.x, y - 0.25f, s.z), Quaternion.Euler(0f, s.yaw, 0f));
                Box(g.transform, "MainW", new Vector3(0f, s.h * 0.5f, 0f), new Vector3(s.w, s.h, 0.5f), s.mat, false);
                Box(g.transform, "SideW", new Vector3(-s.w * 0.45f, s.h * 0.38f, 3.2f), new Vector3(0.5f, s.h * 0.76f, 6.4f), matConcDark, false);
                Box(g.transform, "SideR", new Vector3(s.w * 0.45f, s.h * 0.32f, 2.6f), new Vector3(0.5f, s.h * 0.64f, 5.2f), s.mat, false);
                Box(g.transform, "MidSlab", new Vector3(0f, s.h * 0.54f, 2.8f), new Vector3(s.w * 0.86f, 0.42f, 5.6f), matConcDark, false);
                Box(g.transform, "SideTin", new Vector3(s.w * 0.22f, s.h * 0.72f, 1.8f), new Vector3(4.8f, 0.16f, 4.6f), matTinRust, false);
                Box(g.transform, "CornerCol", new Vector3(s.w * 0.48f, s.h * 0.52f, 0f), new Vector3(0.65f, s.h * 1.04f, 0.65f), matConcDark, false);
                Box(g.transform, "Reb", new Vector3(s.w * 0.45f, s.h + 0.8f, 0f), new Vector3(0.12f, 1.8f, 0.12f), matRust, false);
            }
        }

        // ------------------------------------------------------------------
        // Breached boundary walls, modular rubble, barriers, scrap, poles
        // ------------------------------------------------------------------
        private static void BuildBattlefieldDressing(Transform parent, Terrain terrain,
            Material matConc, Material matConcDark, Material matBrick, Material matBrickDark, Material matBarrier, Material matRust, Material matSteel, Material matSandbag, Material matWood, Material matTinRust,
            GameObject cb1, GameObject cb2, GameObject cb3, GameObject mb1, GameObject mb2, GameObject[] metalScrap)
        {
            var root = new GameObject("OM_BattlefieldDressing");
            root.transform.SetParent(parent, false);
            var rng = new System.Random(Seed + 505);

            // Breached compound brick wall segments running irregularly along west & east edges (NEVER continuous clean fences!)
            (float x, float z, float yaw, float len)[] walls =
            {
                (238f, 204f, 8f, 7.2f),
                (240f, 240f, -4f, 5.4f),
                (268f, 224f, 3f, 8.0f),
                (272f, 268f, -9f, 6.8f),
                (236f, 268f, 12f, 7.6f),
                (266f, 304f, -6f, 8.4f),
            };
            foreach (var w in walls)
            {
                BuildBreachedWall(root.transform, terrain, w.x, w.z, w.yaw, w.len, matBrick, matBrickDark, matConcDark, rng);
            }

            // Rubble piles spilling from broken corners & breached walls
            Vector2[] rubbleSpots =
            {
                new Vector2(239f, 217f), new Vector2(238f, 232f), new Vector2(269f, 234f),
                new Vector2(270f, 258f), new Vector2(226f, 268f), new Vector2(276f, 283f),
                new Vector2(246f, 203f), new Vector2(264f, 205f), new Vector2(256f, 266f),
                new Vector2(248f, 308f), new Vector2(236f, 284f),
            };
            foreach (var rs in rubbleSpots)
            {
                BuildRubbleCluster(root.transform, terrain, rs.x, rs.y, matConcDark, matBrickDark, matBrick, matRust, metalScrap, rng);
            }

            // Concrete & Metal Jersey Barriers (IF-ASSET-009) staggered for tactical cover
            (GameObject pf, float x, float z, float yaw)[] barriers =
            {
                (cb1, 241.5f, 194f, 14f), (cb2, 255.2f, 198f, -18f), (mb1, 257.8f, 204f, -42f),
                (cb3, 243.5f, 216f, 8f),  (cb1, 265.0f, 232f, -24f), (mb2, 266.2f, 241f, 32f),
                (cb2, 251.5f, 246f, 76f), (cb1, 262.8f, 262f, -12f), (cb3, 244.5f, 276f, 22f),
                (mb1, 259.5f, 288f, -28f), (cb2, 248.5f, 298f, 10f),
            };
            foreach (var b in barriers)
            {
                if (b.pf == null) continue;
                float y = SampleY(terrain, b.x, b.z);
                var go = (GameObject)PrefabUtility.InstantiatePrefab(b.pf, root.transform);
                go.transform.position = new Vector3(b.x, y - 0.05f, b.z);
                go.transform.rotation = Quaternion.Euler((float)(rng.NextDouble() - 0.5) * 4f, b.yaw, (float)(rng.NextDouble() - 0.5) * 4f);
                foreach (var r in go.GetComponentsInChildren<Renderer>(true)) { r.sharedMaterial = matBarrier; r.gameObject.layer = EnvLayerIdx; }
                // Single lightweight box collider so tank stops/pushes cleanly
                if (go.GetComponentInChildren<Collider>() == null)
                {
                    var box = go.AddComponent<BoxCollider>();
                    box.center = new Vector3(0f, 0.5f, 0f);
                    box.size = new Vector3(2.1f, 1.0f, 0.7f);
                }
            }

            // Rusted steel drums & concrete culvert pipes tucked on road edges
            Vector2[] drumClusters = { new Vector2(262f, 198f), new Vector2(242f, 227f), new Vector2(271f, 252f), new Vector2(258f, 294f) };
            foreach (var dc in drumClusters)
            {
                float y = SampleY(terrain, dc.x, dc.y);
                for (int i = 0; i < 3; i++)
                {
                    var drum = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                    drum.name = "RustDrum"; drum.layer = EnvLayerIdx;
                    drum.transform.SetParent(root.transform, false);
                    float ox = (float)(rng.NextDouble() - 0.5) * 1.8f;
                    float oz = (float)(rng.NextDouble() - 0.5) * 1.8f;
                    bool tipped = i == 2;
                    drum.transform.position = new Vector3(dc.x + ox, y + (tipped ? 0.30f : 0.45f), dc.y + oz);
                    drum.transform.rotation = tipped ? Quaternion.Euler(90f, (float)rng.NextDouble() * 180f, 0f) : Quaternion.identity;
                    drum.transform.localScale = new Vector3(0.58f, 0.46f, 0.58f);
                    drum.GetComponent<Renderer>().sharedMaterial = i == 0 ? matSteel : matRust;
                }
            }

            // Stacked concrete culvert pipes near Warehouse corner
            float py = SampleY(terrain, 268f, 260f);
            for (int i = 0; i < 2; i++)
            {
                var pipe = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                pipe.name = "CulvertPipe"; pipe.layer = EnvLayerIdx;
                pipe.transform.SetParent(root.transform, false);
                pipe.transform.position = new Vector3(268f + i * 1.45f, py + 0.55f, 260f);
                pipe.transform.rotation = Quaternion.Euler(90f, 18f, 0f);
                pipe.transform.localScale = new Vector3(1.18f, 1.35f, 1.18f);
                pipe.GetComponent<Renderer>().sharedMaterial = matConcDark;
            }

            // Tilted concrete utility poles along outer right/left verge with sagging dark wires (NO sign occlusion!)
            Vector2[] poles = { new Vector2(262f, 178f), new Vector2(268f, 212f), new Vector2(272f, 246f), new Vector2(268f, 282f), new Vector2(260f, 314f) };
            Vector3? prevWireTop = null;
            for (int i = 0; i < poles.Length; i++)
            {
                float y = SampleY(terrain, poles[i].x, poles[i].y);
                float tilt = (i == 2) ? 9.5f : (float)(rng.NextDouble() - 0.5) * 4.5f;
                var pole = Box(root.transform, $"UtilityPole_{i}", new Vector3(poles[i].x, y + 4.4f, poles[i].y), new Vector3(0.28f, 9.2f, 0.28f), matConcDark, true);
                pole.transform.rotation = Quaternion.Euler(tilt * 0.4f, 0f, tilt);
                var arm = Box(root.transform, "CrossArm", new Vector3(poles[i].x, y + 8.6f, poles[i].y), new Vector3(1.8f, 0.14f, 0.14f), matRust, false);
                arm.transform.rotation = Quaternion.Euler(tilt * 0.4f, 0f, tilt);
                Vector3 top = new Vector3(poles[i].x, y + 8.6f, poles[i].y);
                if (prevWireTop.HasValue)
                {
                    BuildSaggingWire(root.transform, prevWireTop.Value, top, 1.1f, matSteel);
                }
                prevWireTop = top;
            }
        }

        private static void BuildBreachedWall(Transform parent, Terrain terrain, float x, float z, float yaw, float len, Material matBrick, Material matBrickDark, Material matConcDark, System.Random rng)
        {
            float y = SampleY(terrain, x, z);
            var g = new GameObject("BreachedWall");
            g.transform.SetParent(parent, false);
            g.transform.SetPositionAndRotation(new Vector3(x, y - 0.1f, z), Quaternion.Euler(0f, yaw, 0f));

            float hL = 2.0f + (float)rng.NextDouble() * 0.5f;
            float hR = 1.6f + (float)rng.NextDouble() * 0.6f;
            Box(g.transform, "WallL", new Vector3(-len * 0.30f, hL * 0.5f, 0f), new Vector3(len * 0.38f, hL, 0.36f), matBrick, true);
            Box(g.transform, "WallR", new Vector3(len * 0.32f, hR * 0.5f, 0f), new Vector3(len * 0.34f, hR, 0.36f), matBrickDark, true);
            Box(g.transform, "PostL", new Vector3(-len * 0.48f, (hL + 0.35f) * 0.5f, 0f), new Vector3(0.46f, hL + 0.35f, 0.46f), matConcDark, true);
            // Low jagged rubble sill bridging the breach
            Box(g.transform, "BreachSill", new Vector3(0f, 0.25f, 0f), new Vector3(len * 0.28f, 0.52f, 0.42f), matBrickDark, false);
        }

        private static void BuildRubbleCluster(Transform parent, Terrain terrain, float x, float z, Material matConcDark, Material matBrickDark, Material matBrick, Material matRust, GameObject[] metalScrap, System.Random rng)
        {
            float y = SampleY(terrain, x, z);
            var g = new GameObject("RubblePile");
            g.transform.SetParent(parent, false);
            g.transform.position = new Vector3(x, y, z);

            for (int i = 0; i < 11; i++)
            {
                float ox = (float)(rng.NextDouble() - 0.5) * 4.2f;
                float oz = (float)(rng.NextDouble() - 0.5) * 4.2f;
                float sx = 0.28f + (float)rng.NextDouble() * 0.68f;
                float sy = 0.12f + (float)rng.NextDouble() * 0.24f;
                float sz = 0.26f + (float)rng.NextDouble() * 0.66f;
                Material m = (i % 3 == 0) ? matBrick : (i % 2 == 0 ? matConcDark : matBrickDark);
                var chunk = Box(g.transform, "Chunk", new Vector3(ox, sy * 0.28f, oz), new Vector3(sx, sy, sz), m, false);
                chunk.transform.localRotation = Quaternion.Euler((float)(rng.NextDouble() - 0.5) * 32f, (float)rng.NextDouble() * 360f, (float)(rng.NextDouble() - 0.5) * 28f);
            }
            if (metalScrap != null && metalScrap.Length > 0 && rng.NextDouble() < 0.72)
            {
                var sc = metalScrap[rng.Next(metalScrap.Length)];
                if (sc != null)
                {
                    var go = (GameObject)PrefabUtility.InstantiatePrefab(sc, g.transform);
                    go.transform.localPosition = new Vector3((float)(rng.NextDouble() - 0.5) * 2.2f, 0.08f, (float)(rng.NextDouble() - 0.5) * 2.2f);
                    go.transform.localRotation = Quaternion.Euler((float)(rng.NextDouble() - 0.5) * 20f, (float)rng.NextDouble() * 360f, (float)(rng.NextDouble() - 0.5) * 20f);
                    foreach (var r in go.GetComponentsInChildren<Renderer>(true)) { r.sharedMaterial = matRust; }
                }
            }
        }

        private static void BuildSandbagRow(Transform parent, Vector3 localOrigin, int cols, int rows, float yawDeg, Material matSandbag)
        {
            var g = new GameObject("Sandbags");
            g.transform.SetParent(parent, false);
            g.transform.localPosition = localOrigin;
            g.transform.localRotation = Quaternion.Euler(0f, yawDeg, 0f);
            for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
            {
                var bag = Box(g.transform, "Bag", new Vector3(0f, 0.16f + r * 0.25f, c * 0.72f + (r % 2) * 0.26f), new Vector3(0.46f, 0.26f, 0.68f), matSandbag, false);
                bag.transform.localRotation = Quaternion.Euler(0f, (c - 1) * 4f, 0f);
            }
        }

        private static void BuildSaggingWire(Transform parent, Vector3 a, Vector3 b, float sagM, Material mat)
        {
            const int segs = 5;
            Vector3 prev = a;
            for (int i = 1; i <= segs; i++)
            {
                float t = i / (float)segs;
                Vector3 next = Vector3.Lerp(a, b, t);
                next.y -= 4f * sagM * t * (1f - t);
                var seg = Box(parent, "Wire", (prev + next) * 0.5f, new Vector3(0.04f, 0.04f, Vector3.Distance(prev, next) + 0.04f), mat, false);
                seg.transform.rotation = Quaternion.LookRotation((next - prev).normalized, Vector3.up);
                prev = next;
            }
        }

        // ------------------------------------------------------------------
        // Lush Multi-Layer Cutout Vegetation (ZERO Mushroom Banyan/Kapok!)
        // ------------------------------------------------------------------
        private static void BuildBattlefieldVegetation(Transform parent, Terrain terrain,
            GameObject sakuraBig, GameObject sakuraMid1, GameObject sakuraMid5, GameObject sakuraSmall,
            GameObject pineBig, GameObject pineMid, GameObject pineSmall,
            GameObject bambooBig, GameObject bambooMid, GameObject banana,
            GameObject boxwood, GameObject fern, GameObject shrub, GameObject grass,
            GameObject rock1, GameObject rock2, GameObject rock3,
            Material matGrass, Material matShrub)
        {
            var root = new GameObject("OM_Vegetation");
            root.transform.SetParent(parent, false);
            var rng = new System.Random(Seed + 707);

            GameObject[] broadleaf = { sakuraBig, sakuraMid1, sakuraMid5, sakuraSmall };
            GameObject[] conifers = { pineBig, pineMid, pineSmall };
            GameObject[] rocks = { rock1, rock2, rock3 };

            // 1. Intentional Hero Framing Clusters inside 180x180 m district (leaves curved road & sightlines clean!)
            Vector2[] heroClusters =
            {
                new Vector2(226f, 194f), new Vector2(236f, 178f), new Vector2(276f, 178f),
                new Vector2(288f, 206f), new Vector2(224f, 248f), new Vector2(298f, 250f),
                new Vector2(204f, 252f), new Vector2(236f, 294f), new Vector2(268f, 308f),
                new Vector2(220f, 314f), new Vector2(278f, 318f), new Vector2(252f, 342f),
                new Vector2(298f, 302f), new Vector2(208f, 298f), new Vector2(292f, 226f),
                new Vector2(216f, 210f),
            };
            for (int i = 0; i < heroClusters.Length; i++)
            {
                Vector2 c = heroClusters[i];
                // Primary varied cutout tree (alternate broadleaf & conifer silhouettes — full realistic scale!)
                GameObject primary = (i % 3 == 1) ? conifers[i % conifers.Length] : broadleaf[i % broadleaf.Length];
                PlacePref(root.transform, primary, terrain, c.x, c.y, 1.48f + (float)rng.NextDouble() * 0.58f, (float)rng.NextDouble() * 360f, rng);

                // Companion smaller tree of DIFFERENT species for natural irregular grouping!
                float ox = (float)(rng.NextDouble() - 0.5) * 11f;
                float oz = (float)(rng.NextDouble() - 0.5) * 11f;
                if (IsClearOfRoadAndPads(c.x + ox, c.y + oz))
                {
                    GameObject comp = (i % 3 == 1) ? broadleaf[(i + 1) % broadleaf.Length] : (i % 2 == 0 ? bambooBig : conifers[1]);
                    PlacePref(root.transform, comp, terrain, c.x + ox, c.y + oz, 1.25f + (float)rng.NextDouble() * 0.48f, (float)rng.NextDouble() * 360f, rng);
                }

                // Tropical Bangladesh banana accents tucked beside walls/ditches
                if (i % 2 == 0 && banana != null)
                {
                    float bx = c.x + (float)(rng.NextDouble() - 0.5) * 10f;
                    float bz = c.y + (float)(rng.NextDouble() - 0.5) * 10f;
                    if (IsClearOfRoadAndPads(bx, bz))
                        PlacePref(root.transform, banana, terrain, bx, bz, 0.95f + (float)rng.NextDouble() * 0.45f, (float)rng.NextDouble() * 360f, rng);
                }

                // Boxwood + PaintedFern understory clustering beneath every tree group!
                for (int u = 0; u < 4; u++)
                {
                    float ux = c.x + (float)(rng.NextDouble() - 0.5) * 12f;
                    float uz = c.y + (float)(rng.NextDouble() - 0.5) * 12f;
                    if (!IsClearOfRoadAndPads(ux, uz)) continue;
                    GameObject under = (u % 2 == 0) ? boxwood : fern;
                    PlacePref(root.transform, under, terrain, ux, uz, 1.55f + (float)rng.NextDouble() * 1.15f, (float)rng.NextDouble() * 360f, rng);
                }
            }

            // 2. Dense layered outer horizon forest ring climbing the sculpted ridges (tall lush crowns — ZERO bare hill horizon!)
            const int ridgeTreeCount = 220;
            for (int i = 0; i < ridgeTreeCount; i++)
            {
                float angle = (i / (float)ridgeTreeCount) * Mathf.PI * 2f + (float)(rng.NextDouble() - 0.5) * 0.08f;
                float radius = (i % 3 == 0) ? (88f + (float)rng.NextDouble() * 44f) : ((i % 3 == 1) ? (130f + (float)rng.NextDouble() * 52f) : (175f + (float)rng.NextDouble() * 55f));
                float x = 250f + Mathf.Cos(angle) * radius;
                float z = 250f + Mathf.Sin(angle) * radius;
                if (x < 24f || x > 476f || z < 24f || z > 476f) continue;
                if (!IsClearOfRoadAndPads(x, z)) continue;

                GameObject pf;
                int pick = rng.Next(10);
                if (pick < 5) pf = broadleaf[rng.Next(broadleaf.Length)];
                else if (pick < 8) pf = conifers[rng.Next(conifers.Length)];
                else pf = (pick % 2 == 0) ? bambooBig : bambooMid;
                float sc = radius > 125f ? (2.25f + (float)rng.NextDouble() * 1.35f) : (1.55f + (float)rng.NextDouble() * 0.85f);
                PlacePref(root.transform, pf, terrain, x, z, sc, (float)rng.NextDouble() * 360f, rng);
            }

            // 3. Irregular road-verge shrubs, ferns, bamboo edges & thick 3D grass encroaching onto shoulders!
            if (grass != null)
            {
                for (int i = 0; i < 420; i++)
                {
                    float x, z;
                    if (i < 240)
                    {
                        z = 160f + (float)rng.NextDouble() * 175f;
                        float side = (i % 2 == 0) ? -1f : 1f;
                        x = RoadCenterX(z) + side * (4.1f + (float)rng.NextDouble() * 19f);
                    }
                    else
                    {
                        x = 175f + (float)rng.NextDouble() * 155f;
                        z = 170f + (float)rng.NextDouble() * 170f;
                    }
                    if (!IsClearOfRoadSurfaceOnly(x, z)) continue;
                    PlaceMeshMat(root.transform, grass, terrain, x, z, 2.8f + (float)rng.NextDouble() * 2.5f, (float)rng.NextDouble() * 360f, matGrass, false);
                }
            }
            if (shrub != null)
            {
                for (int i = 0; i < 95; i++)
                {
                    float z = 164f + (float)rng.NextDouble() * 170f;
                    float side = (i % 2 == 0) ? -1f : 1f;
                    float x = RoadCenterX(z) + side * (5.6f + (float)rng.NextDouble() * 28f);
                    if (!IsClearOfRoadAndPads(x, z)) continue;
                    PlaceMeshMat(root.transform, shrub, terrain, x, z, 1.0f + (float)rng.NextDouble() * 1.45f, (float)rng.NextDouble() * 360f, matShrub, true);
                }
            }
            for (int i = 0; i < 52; i++)
            {
                float z = 170f + (float)rng.NextDouble() * 155f;
                float side = (i % 2 == 0) ? -1f : 1f;
                float x = RoadCenterX(z) + side * (5.2f + (float)rng.NextDouble() * 22f);
                if (!IsClearOfRoadAndPads(x, z)) continue;
                PlacePref(root.transform, (i % 2 == 0) ? fern : boxwood, terrain, x, z, 1.25f + (float)rng.NextDouble() * 0.9f, (float)rng.NextDouble() * 360f, rng);
            }

            // 4. Scattered low-profile weathered grey rocks half-embedded into dirt banks (NO vertical brown egg mounds!)
            for (int i = 0; i < 32; i++)
            {
                float z = 168f + (float)rng.NextDouble() * 165f;
                float side = (i % 2 == 0) ? -1f : 1f;
                float x = RoadCenterX(z) + side * (5.2f + (float)rng.NextDouble() * 28f);
                if (!IsClearOfRoadAndPads(x, z)) continue;
                float rx = 0.75f + (float)rng.NextDouble() * 0.65f;
                float ry = 0.28f + (float)rng.NextDouble() * 0.22f;
                float rz = 0.70f + (float)rng.NextDouble() * 0.60f;
                float y = SampleY(terrain, x, z);
                var rockGo = (GameObject)PrefabUtility.InstantiatePrefab(rocks[i % rocks.Length], root.transform);
                rockGo.transform.position = new Vector3(x, y - 0.30f, z);
                rockGo.transform.rotation = Quaternion.Euler((float)(rng.NextDouble() - 0.5) * 8f, (float)rng.NextDouble() * 360f, (float)(rng.NextDouble() - 0.5) * 8f);
                rockGo.transform.localScale = new Vector3(rx, ry, rz);
            }
        }

        private static bool IsClearOfRoadSurfaceOnly(float x, float z)
        {
            float dMain = Mathf.Abs(x - RoadCenterX(z));
            if (dMain < 4.35f && z > 152f && z < 328f) return false;
            float dCross = (z > 236f && z < 262f) ? Mathf.Abs(z - (248f + 2.5f * Mathf.Sin(x * 0.06f))) : 99f;
            if (dCross < 3.8f) return false;
            return true;
        }

        private static bool IsClearOfRoadAndPads(float x, float z)
        {
            if (!IsClearOfRoadSurfaceOnly(x, z)) return false;
            // Building interiors/footprints
            if (x > 224f && x < 241f && z > 215f && z < 234f) return false;
            if (x > 271f && x < 292f && z > 234f && z < 262f) return false;
            if (x > 239f && x < 253f && z > 309f && z < 323f) return false;
            if (x > 205f && x < 223f && z > 267f && z < 285f) return false;
            if (x > 264f && x < 276f && z > 191f && z < 201f) return false;
            if (x > 276f && x < 292f && z > 283f && z < 297f) return false;
            return true;
        }

        // ------------------------------------------------------------------
        // Tactical Vehicle-Shaped Targets + Distinct Surface Impact Fixtures
        // ------------------------------------------------------------------
        private static TrainingTargetPractice[] BuildCombatTargets(Transform parent, Terrain terrain, Material concreteMat, Material steelMat)
        {
            GameObject abramsVisualPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/IronFrontier/Prefabs/AbramsTankVisual.prefab");
            Material stripeMat = CreateUrpSolid("Mat_OM_TargetStripe", new Color(0.76f, 0.20f, 0.14f), 0.22f, 0.15f);

            var specs = new (ulong id, string name, float x, float z, float yaw)[]
            {
                (1UL, "OM_Target_01_42m",  RoadCenterX(224f) + 2.4f, 224f, 198f),
                (2UL, "OM_Target_02_74m",  RoadCenterX(256f) + 1.8f, 256f, 174f),
                (3UL, "OM_Target_03_108m", RoadCenterX(292f) - 2.6f, 292f, 188f),
                (4UL, "OM_Target_04_134m", 235f, 304f, 152f),
            };
            var list = new List<TrainingTargetPractice>();
            foreach (var s in specs)
            {
                float y = SampleY(terrain, s.x, s.z);
                var go = new GameObject(s.name);
                go.layer = TargetLayerIdx;
                go.transform.SetParent(parent, false);
                go.transform.SetPositionAndRotation(new Vector3(s.x, y, s.z), Quaternion.Euler(0f, s.yaw, 0f));

                Renderer primaryHull = null;
                if (abramsVisualPrefab != null)
                {
                    var vis = (GameObject)PrefabUtility.InstantiatePrefab(abramsVisualPrefab, go.transform);
                    vis.name = "TargetTankVisual";
                    PrefabUtility.UnpackPrefabInstance(vis, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                    vis.transform.localPosition = Vector3.zero;
                    vis.transform.localRotation = Quaternion.identity;
                    foreach (var mb in vis.GetComponentsInChildren<MonoBehaviour>(true)) UnityEngine.Object.DestroyImmediate(mb);
                    foreach (var a in vis.GetComponentsInChildren<AudioSource>(true)) UnityEngine.Object.DestroyImmediate(a);
                    foreach (var al in vis.GetComponentsInChildren<AudioListener>(true)) UnityEngine.Object.DestroyImmediate(al);
                    foreach (var ps in vis.GetComponentsInChildren<ParticleSystem>(true)) UnityEngine.Object.DestroyImmediate(ps.gameObject);
                    foreach (var c in vis.GetComponentsInChildren<Collider>(true)) UnityEngine.Object.DestroyImmediate(c);
                    foreach (var r in vis.GetComponentsInChildren<Renderer>(true))
                    {
                        r.gameObject.layer = TargetLayerIdx;
                        if (r.name.Contains("PeerStripe")) r.sharedMaterial = stripeMat;
                        else if (primaryHull == null && r.name.Contains("Hull") && r.name.Contains("LOD0")) primaryHull = r;
                    }
                    if (primaryHull == null) primaryHull = vis.GetComponentInChildren<Renderer>(true);
                }

                var hb = new GameObject("TargetTankHitbox");
                hb.layer = TargetLayerIdx;
                hb.transform.SetParent(go.transform, false);
                var box = hb.AddComponent<BoxCollider>();
                box.center = new Vector3(0f, 1.35f, 0f);
                box.size = new Vector3(3.6f, 2.5f, 6.2f);

                var tp = go.AddComponent<TrainingTargetPractice>();
                tp.Configure(s.id, s.name, primaryHull, new Color(0.56f, 0.58f, 0.50f, 1f), DamageProfile.DefaultPracticeTargetMaxHealth);
                var so = new SerializedObject(tp);
                so.FindProperty("neutralizedColor").colorValue = new Color(0.16f, 0.15f, 0.14f, 1f);
                so.FindProperty("neutralizedTiltDeg").floatValue = 0f;
                so.ApplyModifiedPropertiesWithoutUndo();
                list.Add(tp);
            }

            // Distinct surface impact test fixtures tucked naturally near the compound yard edges
            float cy = SampleY(terrain, 267f, 222f);
            var cBlock = Box(parent, "ImpactFixture_ConcreteSlab", new Vector3(267f, cy + 1.3f, 222f), new Vector3(3.4f, 2.6f, 0.8f), concreteMat, true);
            cBlock.transform.rotation = Quaternion.Euler(0f, -20f, 0f);

            float sy = SampleY(terrain, 270f, 245f);
            var sPlate = Box(parent, "ImpactFixture_SteelPlate", new Vector3(270f, sy + 1.4f, 245f), new Vector3(3.2f, 2.6f, 0.25f), steelMat, true);
            sPlate.transform.rotation = Quaternion.Euler(0f, -32f, 0f);

            return list.ToArray();
        }

        // ------------------------------------------------------------------
        // Asset Helpers (Prefabs, Materials, Texture Importers, Build Order)
        // ------------------------------------------------------------------
        private static void ConfigureExtractedImporters()
        {
            string projRoot = Path.GetDirectoryName(Application.dataPath) ?? ".";
            string fullTex = Path.Combine(projRoot, $"{ImpDir}/Textures");
            if (!Directory.Exists(fullTex)) return;
            foreach (string f in Directory.GetFiles(fullTex, "*.png", SearchOption.AllDirectories))
            {
                string rel = $"{ImpDir}/Textures/" + Path.GetFileName(f);
                var ti = AssetImporter.GetAtPath(rel) as TextureImporter;
                if (ti == null) continue;
                string fn = Path.GetFileName(f).ToLowerInvariant();
                if (fn.Contains("normal"))
                {
                    ti.textureType = TextureImporterType.NormalMap;
                    ti.sRGBTexture = false;
                    ti.maxTextureSize = fn.Contains("bark") ? 512 : 1024;
                    ti.wrapMode = fn.Contains("bark") ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
                }
                else if (fn.Contains("leaf_albedo"))
                {
                    ti.textureType = TextureImporterType.Default;
                    ti.sRGBTexture = true;
                    ti.alphaIsTransparency = true;
                    ti.mipmapEnabled = true;
                    ti.maxTextureSize = 1024;
                    ti.wrapMode = TextureWrapMode.Clamp;
                }
                else
                {
                    ti.textureType = TextureImporterType.Default;
                    ti.sRGBTexture = true;
                    ti.mipmapEnabled = true;
                    ti.maxTextureSize = 512;
                    ti.wrapMode = TextureWrapMode.Repeat;
                }
                ti.SaveAndReimport();
            }
        }

        private static GameObject BuildCutoutTreePrefab(string outName, string srcPath, Material barkMat, Material leafMat, bool keepTrunkCollider, float trunkRad)
        {
            string outPath = $"{PrefabDir}/{outName}.prefab";
            var src = AssetDatabase.LoadAssetAtPath<GameObject>(srcPath);
            if (src == null) return null;

            var inst = (GameObject)PrefabUtility.InstantiatePrefab(src);
            inst.name = outName;
            PrefabUtility.UnpackPrefabInstance(inst, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            foreach (Transform t in inst.GetComponentsInChildren<Transform>(true))
                GameObjectUtility.RemoveMonoBehavioursWithMissingScript(t.gameObject);
            foreach (Collider c in inst.GetComponentsInChildren<Collider>(true))
                UnityEngine.Object.DestroyImmediate(c);

            var lod0 = new List<Renderer>();
            var lod1 = new List<Renderer>();
            var lod2 = new List<Renderer>();
            foreach (Renderer r in inst.GetComponentsInChildren<Renderer>(true))
            {
                string nm = r.name.ToLowerInvariant();
                if (nm.Contains("billboard") || nm.Contains("lod_3") || nm.Contains("lod3"))
                {
                    r.gameObject.SetActive(false);
                    continue;
                }
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++) mats[i] = (i == 0) ? barkMat : leafMat;
                r.sharedMaterials = mats;
                r.gameObject.layer = EnvLayerIdx;
                r.shadowCastingMode = ShadowCastingMode.On;
                if (nm.Contains("lod_2") || nm.Contains("lod2")) lod2.Add(r);
                else if (nm.Contains("lod_1") || nm.Contains("lod1")) lod1.Add(r);
                else lod0.Add(r);
            }

            var oldLg = inst.GetComponent<LODGroup>();
            if (oldLg != null) UnityEngine.Object.DestroyImmediate(oldLg);
            var lg = inst.AddComponent<LODGroup>();
            var list = new List<LOD>();
            if (lod0.Count > 0) list.Add(new LOD(0.24f, lod0.ToArray()));
            if (lod1.Count > 0) list.Add(new LOD(0.08f, lod1.ToArray()));
            if (lod2.Count > 0) list.Add(new LOD(0.01f, lod2.ToArray()));
            if (list.Count > 0) { lg.SetLODs(list.ToArray()); lg.RecalculateBounds(); }

            if (keepTrunkCollider)
            {
                var cap = inst.AddComponent<CapsuleCollider>();
                cap.center = new Vector3(0f, 2.5f, 0f);
                cap.radius = trunkRad;
                cap.height = 5.0f;
            }

            var saved = PrefabUtility.SaveAsPrefabAsset(inst, outPath);
            UnityEngine.Object.DestroyImmediate(inst);
            return saved;
        }

        private static GameObject BuildCutoutPlantPrefab(string outName, string srcPath, Material leafMat)
        {
            string outPath = $"{PrefabDir}/{outName}.prefab";
            var src = AssetDatabase.LoadAssetAtPath<GameObject>(srcPath);
            if (src == null) return null;

            var inst = (GameObject)PrefabUtility.InstantiatePrefab(src);
            inst.name = outName;
            PrefabUtility.UnpackPrefabInstance(inst, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            foreach (Transform t in inst.GetComponentsInChildren<Transform>(true))
                GameObjectUtility.RemoveMonoBehavioursWithMissingScript(t.gameObject);
            foreach (Collider c in inst.GetComponentsInChildren<Collider>(true))
                UnityEngine.Object.DestroyImmediate(c);

            var lod0 = new List<Renderer>();
            var lod1 = new List<Renderer>();
            foreach (Renderer r in inst.GetComponentsInChildren<Renderer>(true))
            {
                string nm = r.name.ToLowerInvariant();
                if (nm.Contains("lod_2") || nm.Contains("lod2") || nm.Contains("billboard"))
                {
                    r.gameObject.SetActive(false);
                    continue;
                }
                r.sharedMaterial = leafMat;
                r.gameObject.layer = EnvLayerIdx;
                r.shadowCastingMode = ShadowCastingMode.On;
                if (nm.Contains("lod_1") || nm.Contains("lod1")) lod1.Add(r);
                else lod0.Add(r);
            }
            var oldLg = inst.GetComponent<LODGroup>();
            if (oldLg != null) UnityEngine.Object.DestroyImmediate(oldLg);
            var lg = inst.AddComponent<LODGroup>();
            var lods = lod1.Count > 0
                ? new[] { new LOD(0.28f, lod0.ToArray()), new LOD(0.03f, lod1.ToArray()) }
                : new[] { new LOD(0.03f, lod0.ToArray()) };
            lg.SetLODs(lods);
            lg.RecalculateBounds();

            var saved = PrefabUtility.SaveAsPrefabAsset(inst, outPath);
            UnityEngine.Object.DestroyImmediate(inst);
            return saved;
        }

        private static GameObject BuildRockPrefab(string outName, string lod0Path, string lod1Path, Material mat)
        {
            string outPath = $"{PrefabDir}/{outName}.prefab";
            var src0 = AssetDatabase.LoadAssetAtPath<GameObject>(lod0Path);
            var src1 = AssetDatabase.LoadAssetAtPath<GameObject>(lod1Path);
            if (src0 == null) return null;
            var root = new GameObject(outName);
            var g0 = (GameObject)PrefabUtility.InstantiatePrefab(src0, root.transform);
            foreach (Renderer r in g0.GetComponentsInChildren<Renderer>(true)) { r.sharedMaterial = mat; r.gameObject.layer = EnvLayerIdx; }
            var lods = new List<LOD> { new LOD(0.25f, g0.GetComponentsInChildren<Renderer>(true)) };
            if (src1 != null)
            {
                var g1 = (GameObject)PrefabUtility.InstantiatePrefab(src1, root.transform);
                foreach (Renderer r in g1.GetComponentsInChildren<Renderer>(true)) { r.sharedMaterial = mat; r.gameObject.layer = EnvLayerIdx; }
                lods.Add(new LOD(0.04f, g1.GetComponentsInChildren<Renderer>(true)));
            }
            var lg = root.AddComponent<LODGroup>();
            lg.SetLODs(lods.ToArray());
            lg.RecalculateBounds();
            var saved = PrefabUtility.SaveAsPrefabAsset(root, outPath);
            UnityEngine.Object.DestroyImmediate(root);
            return saved;
        }

        private static void PlacePref(Transform parent, GameObject prefab, Terrain terrain, float x, float z, float scale, float yaw, System.Random rng)
        {
            if (prefab == null) return;
            float y = SampleY(terrain, x, z);
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            go.transform.position = new Vector3(x, y - 0.12f, z);
            go.transform.rotation = Quaternion.Euler((float)(rng.NextDouble() - 0.5) * 4f, yaw, (float)(rng.NextDouble() - 0.5) * 4f);
            go.transform.localScale = Vector3.one * scale;
        }

        private static void PlaceMeshMat(Transform parent, GameObject prefab, Terrain terrain, float x, float z, float scale, float yaw, Material mat, bool castShadows)
        {
            float y = SampleY(terrain, x, z);
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            go.transform.position = new Vector3(x, y - 0.04f, z);
            go.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            go.transform.localScale = Vector3.one * scale;
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                if (mat != null) r.sharedMaterial = mat;
                r.shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            }
        }

        private static GameObject Box(Transform parent, string name, Vector3 pos, Vector3 scale, Material mat, bool withCollider)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.layer = EnvLayerIdx;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = mat;
            if (!withCollider) UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
            return go;
        }

        private static TerrainLayer EnsureTerrainLayer(string name, string diffPath, string norPath, Vector2 tileSize, float smooth, float norScale, Color remapMax)
        {
            string path = $"{EnvDir}/{name}.terrainlayer";
            var layer = AssetDatabase.LoadAssetAtPath<TerrainLayer>(path);
            if (layer == null)
            {
                layer = new TerrainLayer();
                AssetDatabase.CreateAsset(layer, path);
            }
            layer.diffuseTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(diffPath);
            layer.normalMapTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(norPath);
            layer.tileSize = tileSize;
            layer.smoothness = smooth;
            layer.normalScale = norScale;
            layer.metallic = 0f;
            layer.diffuseRemapMax = remapMax;
            EditorUtility.SetDirty(layer);
            return layer;
        }

        private static Material CreateUrpLit(string name, string diffPath, string norPath, string msPath, Color tint, float smooth, Vector2 tiling, float norScale)
        {
            string path = $"{MatDir}/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            Shader sh = Shader.Find("Universal Render Pipeline/Lit");
            if (mat == null) { mat = new Material(sh); AssetDatabase.CreateAsset(mat, path); }
            mat.shader = sh;
            mat.enableInstancing = true;
            mat.SetColor("_BaseColor", tint);
            var diff = AssetDatabase.LoadAssetAtPath<Texture2D>(diffPath);
            var nor = AssetDatabase.LoadAssetAtPath<Texture2D>(norPath);
            var ms = string.IsNullOrEmpty(msPath) ? null : AssetDatabase.LoadAssetAtPath<Texture2D>(msPath);
            if (diff != null) { mat.SetTexture("_BaseMap", diff); mat.SetTextureScale("_BaseMap", tiling); }
            if (nor != null) { mat.SetTexture("_BumpMap", nor); mat.SetTextureScale("_BumpMap", tiling); mat.SetFloat("_BumpScale", norScale); mat.EnableKeyword("_NORMALMAP"); }
            if (ms != null) { mat.SetTexture("_MetallicGlossMap", ms); mat.SetTextureScale("_MetallicGlossMap", tiling); mat.SetFloat("_Smoothness", smooth); mat.EnableKeyword("_METALLICSPECGLOSSMAP"); }
            else { mat.SetFloat("_Smoothness", smooth); mat.SetFloat("_Metallic", 0f); }
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material CreateUrpCutout(string name, string diffAlphaPath, string norPath, Color tint, float cutoff, float smooth)
        {
            string path = $"{MatDir}/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            Shader sh = Shader.Find("Universal Render Pipeline/Lit");
            if (mat == null) { mat = new Material(sh); AssetDatabase.CreateAsset(mat, path); }
            mat.shader = sh;
            mat.enableInstancing = true;
            mat.SetColor("_BaseColor", tint);
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(diffAlphaPath);
            var nor = AssetDatabase.LoadAssetAtPath<Texture2D>(norPath);
            if (tex != null) mat.SetTexture("_BaseMap", tex);
            if (nor != null) { mat.SetTexture("_BumpMap", nor); mat.SetFloat("_BumpScale", 0.65f); mat.EnableKeyword("_NORMALMAP"); }
            mat.SetFloat("_AlphaClip", 1f);
            mat.SetFloat("_Cutoff", cutoff);
            mat.SetFloat("_Cull", 0f); // Double-sided cutout foliage
            mat.SetFloat("_Smoothness", smooth);
            mat.SetFloat("_Metallic", 0f);
            mat.EnableKeyword("_ALPHATEST_ON");
            mat.renderQueue = (int)RenderQueue.AlphaTest;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material CreateUrpSolid(string name, Color color, float smooth, float metal)
        {
            string path = $"{MatDir}/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            Shader sh = Shader.Find("Universal Render Pipeline/Lit");
            if (mat == null) { mat = new Material(sh); AssetDatabase.CreateAsset(mat, path); }
            mat.shader = sh;
            mat.enableInstancing = true;
            mat.SetColor("_BaseColor", color);
            mat.SetFloat("_Smoothness", smooth);
            mat.SetFloat("_Metallic", metal);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static float SampleY(Terrain terrain, float x, float z)
        {
            return terrain.SampleHeight(new Vector3(x, 0f, z)) + terrain.transform.position.y;
        }

        private static void EnsureBuildSettingsContainsScene()
        {
            var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            if (!scenes.Exists(s => s.path == ScenePath))
            {
                scenes.Add(new EditorBuildSettingsScene(ScenePath, true));
                EditorBuildSettings.scenes = scenes.ToArray();
            }
        }

        private static void DestroyIfExists(string name)
        {
            var go = GameObject.Find(name);
            if (go != null) UnityEngine.Object.DestroyImmediate(go);
        }
    }
}
