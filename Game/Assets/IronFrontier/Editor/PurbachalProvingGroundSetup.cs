using System;
using System.IO;
using System.Linq;
using IronFrontier.Presentation;
using IronFrontier.Simulation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace IronFrontier.Editor
{
    /// <summary>
    /// Idempotent Editor builder for IF-014 / v0.26 PurbachalProvingGround.unity (500 x 500 m).
    /// Separate fictionalized Bangladesh-inspired presentation sandbox alongside the unchanged
    /// EnvironmentTest and CombatTest arenas. Does NOT alter default no-argument launch (CombatTest).
    ///
    /// Zones:
    ///   PG-A (x=210..290, z=80..225): Asphalt boulevard + 4-way intersection + kerbs + lane marks + street lamps
    ///   PG-B (x=70..190,  z=145..345): Gentle 6-14 deg slopes, rolling undulations, washboard mounds
    ///   PG-C (x=310..445, z=110..345): Red-clay laterite track, tropical grass, coconut/palm &amp; rain trees
    ///   PG-D (x=140..248, z=270..385): Unfinished RCC column/slab buildings, red-brick infill, compound wall, props
    ///   PG-E (x=265..405, z=250..415): Open practice range with existing fictional TrainingTargetPractice fixtures
    ///   PG-F (x=210..290, z=185..245): Bilingual Bangla/English signage gantry, warm subtropical daylight &amp; haze
    /// </summary>
    public static class PurbachalProvingGroundSetup
    {
        public const string ScenePath = "Assets/IronFrontier/Scenes/PurbachalProvingGround.unity";
        public const string EnvDir = "Assets/IronFrontier/Environments/Purbachal";
        public const string TexDir = EnvDir + "/Textures";
        public const string MatDir = EnvDir + "/Materials";
        public const string TerrainDataPath = EnvDir + "/PurbachalTerrainData.asset";

        public const int Seed = 20260414;
        public const float TerrainSizeM = 500f;
        public const float TerrainHeightRangeM = 28f;
        public const int HeightmapRes = 513;
        public const int AlphamapRes = 512;
        public const float BaseHeightM = 2.0f;

        private const int TerrainLayerIdx = 8;
        private const int EnvironmentLayerIdx = 9;

        [MenuItem("IronFrontier/Environments/Build Purbachal Proving Ground (IF-014)")]
        public static void BuildAndVerifyMenu() => BuildAndVerify();

        public static void BuildAndVerify()
        {
            Directory.CreateDirectory(MatDir);
            ConfigureTextureImporters();

            // Load original procedural textures
            Texture2D texAsphalt = LoadTex("pg_asphalt_road.png");
            Texture2D texGrass = LoadTex("pg_tropical_grass.png");
            Texture2D texEarth = LoadTex("pg_laterite_earth.png");
            Texture2D texConcrete = LoadTex("pg_unfinished_concrete.png");
            Texture2D texBrick = LoadTex("pg_exposed_brick.png");
            Texture2D texSignEnt = LoadTex("pg_sign_entrance.png");
            Texture2D texSignCaution = LoadTex("pg_sign_caution.png");
            Texture2D texSignZones = LoadTex("pg_sign_zones.png");

            // Create/reuse URP Lit materials
            Material matAsphalt = EnsureLitMat("Mat_PG_Asphalt", texAsphalt, new Color(0.92f, 0.92f, 0.92f), 0.14f, 0f, new Vector2(12f, 40f));
            Material matAsphaltTile = EnsureLitMat("Mat_PG_AsphaltRoad", texAsphalt, new Color(0.88f, 0.88f, 0.90f), 0.12f, 0f, new Vector2(2f, 18f));
            Material matLaneMark = EnsureLitMat("Mat_PG_LaneMark", null, new Color(0.90f, 0.84f, 0.62f), 0.10f, 0f, Vector2.one);
            Material matKerb = EnsureLitMat("Mat_PG_Kerb", texConcrete, new Color(0.88f, 0.86f, 0.82f), 0.15f, 0f, new Vector2(2f, 1f));
            Material matConcrete = EnsureLitMat("Mat_PG_Concrete", texConcrete, Color.white, 0.16f, 0f, new Vector2(2f, 2f));
            Material matBrick = EnsureLitMat("Mat_PG_Brick", texBrick, Color.white, 0.10f, 0f, new Vector2(2f, 1.5f));
            Material matSteel = EnsureLitMat("Mat_PG_SteelDark", null, new Color(0.22f, 0.24f, 0.25f), 0.42f, 0.72f, Vector2.one);
            Material matRebar = EnsureLitMat("Mat_PG_RebarRust", null, new Color(0.36f, 0.21f, 0.15f), 0.25f, 0.55f, Vector2.one);
            Material matWood = EnsureLitMat("Mat_PG_BambooTimber", null, new Color(0.49f, 0.37f, 0.21f), 0.12f, 0f, Vector2.one);
            Material matTinRoof = EnsureLitMat("Mat_PG_CorrugatedTin", null, new Color(0.48f, 0.52f, 0.54f), 0.38f, 0.68f, Vector2.one);
            Material matTrunk = EnsureLitMat("Mat_PG_PalmTrunk", null, new Color(0.36f, 0.29f, 0.22f), 0.08f, 0f, Vector2.one);
            Material matFoliageDeep = EnsureLitMat("Mat_PG_FoliageDeep", null, new Color(0.16f, 0.33f, 0.14f), 0.12f, 0f, Vector2.one);
            Material matFoliageWarm = EnsureLitMat("Mat_PG_FoliageWarm", null, new Color(0.23f, 0.42f, 0.16f), 0.14f, 0f, Vector2.one);
            Material matSignEnt = EnsureSignMat("Mat_PG_SignEntrance", texSignEnt);
            Material matSignCaution = EnsureSignMat("Mat_PG_SignCaution", texSignCaution);
            Material matSignZones = EnsureSignMat("Mat_PG_SignZones", texSignZones);

            // Always clone fresh from CombatTest so CombatTest remains untouched and Abrams/HUD/audio/combat wire cleanly.
            Scene src = EditorSceneManager.OpenScene(CombatTestSetup.ScenePath, OpenSceneMode.Single);
            EditorSceneManager.SaveScene(src, ScenePath);
            Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            // Remove old small CombatTest arena geometry/terrain while preserving vehicle, camera, HUD, audio, combat controller
            DestroyIfExists("Environment");
            DestroyIfExists("TestTerrain");
            DestroyIfExists("ArenaGeometry");
            DestroyIfExists("CombatTargets");
            DestroyIfExists("EnvObstacles");
            DestroyIfExists("EnvironmentRoot");
            DestroyIfExists("Obstacles");
            DestroyIfExists("BoundaryWalls");

            // Build deterministic 500x500 m terrain with 3 TerrainLayers (Grass, Laterite Earth, Asphalt)
            TerrainLayer lGrass = EnsureTerrainLayer("PG_GrassLayer", texGrass, new Vector2(12f, 12f));
            TerrainLayer lEarth = EnsureTerrainLayer("PG_EarthLayer", texEarth, new Vector2(10f, 10f));
            TerrainLayer lAsphalt = EnsureTerrainLayer("PG_AsphaltLayer", texAsphalt, new Vector2(8f, 8f));
            TerrainData td = BuildOrUpdateTerrainData(lGrass, lEarth, lAsphalt);

            var terrainGo = Terrain.CreateTerrainGameObject(td);
            terrainGo.name = "PurbachalTerrain";
            terrainGo.layer = TerrainLayerIdx;
            terrainGo.transform.position = Vector3.zero;
            Terrain terrain = terrainGo.GetComponent<Terrain>();
            terrain.heightmapPixelError = 4f;
            terrain.basemapDistance = 400f;
            terrain.drawTreesAndFoliage = true;
            terrain.shadowCastingMode = ShadowCastingMode.On;

            // Remove any leftover legacy Terrain objects from cloned CombatTest
            foreach (Terrain oldT in UnityEngine.Object.FindObjectsByType<Terrain>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (oldT != terrain) UnityEngine.Object.DestroyImmediate(oldT.gameObject);
            }

            // Root container for all Purbachal zones
            var envRoot = new GameObject("PurbachalEnvironment");

            // PG-A: Asphalt road boulevard & 4-way intersection + kerbs + markings + street lamps
            BuildZoneA_Roads(envRoot.transform, terrain, matAsphaltTile, matAsphalt, matLaneMark, matKerb, matSteel);

            // PG-C: Tropical vegetation (coconut palms, rain trees, roadside shrubs)
            BuildZoneC_Vegetation(envRoot.transform, terrain, matTrunk, matFoliageDeep, matFoliageWarm);

            // PG-D: Unfinished RCC concrete buildings, red-brick infill, compound wall, construction props
            BuildZoneD_Buildings(envRoot.transform, terrain, matConcrete, matBrick, matRebar, matWood, matTinRoof, matSteel);

            // PG-F: Bilingual Bangla/English signage & warm subtropical daylight + atmosphere
            BuildZoneF_SignageAndAtmosphere(envRoot.transform, terrain, matSteel, matConcrete, matSignEnt, matSignCaution, matSignZones);

            // Perimeter safety berms/walls (low earthen-concrete boundary at 500x500 m edges)
            BuildPerimeter(envRoot.transform, matConcrete);

            // PG-E: Practice targets using existing TrainingTargetPractice & CombatTrainingController
            var targetsRoot = new GameObject("CombatTargets");
            Material standMat = AssetDatabase.LoadAssetAtPath<Material>(CombatTestSetup.TargetStandMatPath);
            Material panelMat = AssetDatabase.LoadAssetAtPath<Material>(CombatTestSetup.TargetPanelMatPath);
            TrainingTargetPractice[] targets = BuildZoneE_Targets(targetsRoot.transform, terrain, standMat, panelMat, matSteel, matConcrete);

            // Rewire player vehicle, camera, terrain probes, and combat controller to new 500x500 m terrain & spawn
            Vector3 spawnPos = new Vector3(250f, SampleY(terrain, 250f, 195f), 195f);
            var adapter = UnityEngine.Object.FindAnyObjectByType<TrackedArticulatedVehicleAdapter>();
            if (adapter != null)
            {
                var adapterSo = new SerializedObject(adapter);
                adapterSo.FindProperty("terrain").objectReferenceValue = terrain;
                adapterSo.FindProperty("spawnGroundPosition").vector3Value = spawnPos;
                adapterSo.FindProperty("spawnYawDegrees").floatValue = 0f;
                // Expand scene-local arena bounds to cover the full 500x500 m Purbachal proving ground
                // (without modifying shared TrackedVehicleProfile defaults used by EnvironmentTest/CombatTest).
                var aMin = adapterSo.FindProperty("vehicleProfile.arenaMin");
                var aMax = adapterSo.FindProperty("vehicleProfile.arenaMax");
                if (aMin != null) aMin.vector2Value = new Vector2(4f, 4f);
                if (aMax != null) aMax.vector2Value = new Vector2(TerrainSizeM - 4f, TerrainSizeM - 4f);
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
                rPos.GetArrayElementAtIndex(1).vector3Value = new Vector3(250f, SampleY(terrain, 250f, 145f), 145f);
                SerializedProperty rYaw = ctrlSo.FindProperty("respawnYawDegrees");
                rYaw.arraySize = 2;
                rYaw.GetArrayElementAtIndex(0).floatValue = 0f;
                rYaw.GetArrayElementAtIndex(1).floatValue = 0f;
                ctrlSo.ApplyModifiedPropertiesWithoutUndo();
            }

            // Attach dev-only deterministic route runner (disabled unless -ironfrontier-pg-route is passed)
            var runnerGo = new GameObject("PurbachalRouteRunner");
            var runner = runnerGo.AddComponent<PurbachalRouteRunner>();
            var runnerSo = new SerializedObject(runner);
            runnerSo.FindProperty("vehicleAdapter").objectReferenceValue = adapter;
            runnerSo.FindProperty("aimCamera").objectReferenceValue = aimCam;
            runnerSo.FindProperty("combatController").objectReferenceValue = combatCtrl;
            runnerSo.FindProperty("terrain").objectReferenceValue = terrain;
            runnerSo.ApplyModifiedPropertiesWithoutUndo();

            // Attach IF-014 Checkpoint 2 independent CrewVoiceCoordinator, AudioSettingsPanel [O], and PurbachalTrainingSequence
            var voiceGo = new GameObject("CrewVoiceCoordinator");
            voiceGo.AddComponent<CrewVoiceCoordinator>();
            var settingsGo = new GameObject("AudioSettingsPanel");
            settingsGo.AddComponent<IronFrontier.UI.AudioSettingsPanel>();
            var trainGo = new GameObject("PurbachalTrainingSequence");
            trainGo.AddComponent<PurbachalTrainingSequence>();

            // Verify exactly ONE AudioListener exists
            var listeners = UnityEngine.Object.FindObjectsByType<AudioListener>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            if (listeners.Length != 1)
            {
                Debug.LogWarning($"[PurbachalProvingGroundSetup] Expected 1 AudioListener, found {listeners.Length}");
            }

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);
            EnsureBuildSettingsContainsScene();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[IronFrontier.IF014] PurbachalProvingGround.unity built & verified (500x500 m, PG-A..PG-F, single AudioListener).");
        }

        private static TerrainData BuildOrUpdateTerrainData(TerrainLayer grass, TerrainLayer earth, TerrainLayer asphalt)
        {
            TerrainData td = AssetDatabase.LoadAssetAtPath<TerrainData>(TerrainDataPath);
            bool created = td == null;
            if (created)
            {
                td = new TerrainData();
                AssetDatabase.CreateAsset(td, TerrainDataPath);
            }

            td.heightmapResolution = HeightmapRes;
            td.size = new Vector3(TerrainSizeM, TerrainHeightRangeM, TerrainSizeM);
            td.alphamapResolution = AlphamapRes;
            td.terrainLayers = new[] { grass, earth, asphalt };

            var heights = new float[HeightmapRes, HeightmapRes];
            float invH = TerrainSizeM / (HeightmapRes - 1);
            for (int iz = 0; iz < HeightmapRes; iz++)
            {
                float z = iz * invH;
                for (int ix = 0; ix < HeightmapRes; ix++)
                {
                    float x = ix * invH;
                    heights[iz, ix] = Mathf.Clamp01(SampleProceduralHeight(x, z) / TerrainHeightRangeM);
                }
            }
            td.SetHeights(0, 0, heights);

            var alphas = new float[AlphamapRes, AlphamapRes, 3];
            float invA = TerrainSizeM / AlphamapRes;
            for (int iz = 0; iz < AlphamapRes; iz++)
            {
                float z = (iz + 0.5f) * invA;
                for (int ix = 0; ix < AlphamapRes; ix++)
                {
                    float x = (ix + 0.5f) * invA;
                    float h = SampleProceduralHeight(x, z);

                    // Asphalt road corridor along X=250 (N-S) and Z=165 (E-W intersection)
                    float dNS = Mathf.Abs(x - 250f);
                    float dEW = (z >= 150f && z <= 180f && x >= 170f && x <= 345f) ? Mathf.Abs(z - 165f) : 999f;
                    float wRoad = 0f;
                    if (z >= 60f && z <= 250f && dNS < 10.5f) wRoad = Mathf.Max(wRoad, 1f - SmoothStep(7.5f, 10.5f, dNS));
                    if (dEW < 9.5f) wRoad = Mathf.Max(wRoad, 1f - SmoothStep(6.5f, 9.5f, dEW));

                    // Laterite dirt track looping through PG-C (east side) & PG-B approach & PG-D construction pad
                    float wEarth = 0f;
                    float dTrack = Mathf.Abs(x - (365f + Mathf.Sin(z * 0.025f) * 14f));
                    if (z >= 115f && z <= 325f && dTrack < 11f) wEarth = Mathf.Max(wEarth, 1f - SmoothStep(5f, 11f, dTrack));
                    // Smoothly feathered construction pad dirt under PG-D (no hard square boundary!)
                    float dPadX = Mathf.Max(0f, Mathf.Abs(x - 190f) - 42f);
                    float dPadZ = Mathf.Max(0f, Mathf.Abs(z - 332f) - 42f);
                    float dPad = Mathf.Sqrt(dPadX * dPadX + dPadZ * dPadZ);
                    if (dPad < 22f) wEarth = Mathf.Max(wEarth, (1f - SmoothStep(0f, 22f, dPad)) * 0.65f);
                    // Exposed clay gently on hilltops in PG-B
                    if (h > 4.0f) wEarth = Mathf.Max(wEarth, Mathf.Clamp01((h - 4.0f) * 0.18f));
                    // Smoothly feathered range lane earth variation in PG-E
                    float dRngX = Mathf.Max(0f, Mathf.Abs(x - 320f) - 24f);
                    float dRngZ = Mathf.Max(0f, Mathf.Abs(z - 315f) - 42f);
                    float dRng = Mathf.Sqrt(dRngX * dRngX + dRngZ * dRngZ);
                    if (dRng < 20f) wEarth = Mathf.Max(wEarth, (1f - SmoothStep(0f, 20f, dRng)) * 0.25f);

                    wEarth *= (1f - wRoad);
                    float wGrass = Mathf.Max(0f, 1f - wRoad - wEarth);
                    float sum = wGrass + wEarth + wRoad;
                    alphas[iz, ix, 0] = wGrass / sum;
                    alphas[iz, ix, 1] = wEarth / sum;
                    alphas[iz, ix, 2] = wRoad / sum;
                }
            }
            td.SetAlphamaps(0, 0, alphas);
            EditorUtility.SetDirty(td);
            return td;
        }

        private static float SampleProceduralHeight(float x, float z)
        {
            float y = BaseHeightM;

            // Keep central PG-A road, PG-F plaza, PG-D building pad, and PG-E firing range flat & predictable
            bool flatCore = (x >= 188f && x <= 355f && z >= 75f && z <= 250f);
            bool flatBuilding = (x >= 132f && x <= 248f && z >= 268f && z <= 388f);
            bool flatRange = (x >= 265f && x <= 405f && z >= 248f && z <= 425f);
            if (!flatCore && !flatBuilding && !flatRange)
            {
                // PG-B (west side): gentle testable 6-14 deg slopes & undulations
                if (x >= 55f && x <= 185f && z >= 120f && z <= 360f)
                {
                    float mx = Mathf.Sin(Mathf.Clamp01((x - 55f) / 130f) * Mathf.PI);
                    float mz = Mathf.Sin(Mathf.Clamp01((z - 120f) / 240f) * Mathf.PI);
                    float env = mx * mz;
                    float hill1 = Mathf.Exp(-((x - 105f) * (x - 105f) + (z - 240f) * (z - 240f)) / 1400f) * 6.8f;
                    float hill2 = Mathf.Exp(-((x - 145f) * (x - 145f) + (z - 190f) * (z - 190f)) / 900f) * 3.8f;
                    float undul = (Mathf.Sin(x * 0.14f) * Mathf.Cos(z * 0.11f) + 0.5f * Mathf.Sin(z * 0.23f)) * 0.85f * env;
                    y += hill1 + hill2 + Mathf.Max(-0.3f, undul);
                }

                // Distant outer horizon rim (soft Bangladesh floodplain embankment)
                float edge = Mathf.Max(
                    Mathf.Max(0f, 38f - x) / 38f,
                    Mathf.Max(0f, x - 462f) / 38f,
                    Mathf.Max(0f, 38f - z) / 38f,
                    Mathf.Max(0f, z - 462f) / 38f);
                if (edge > 0f) y += edge * edge * 7.5f;
            }
            return y;
        }

        private static void BuildZoneA_Roads(Transform parent, Terrain terrain, Material asphaltRoad, Material asphalt, Material laneMark, Material kerb, Material steel)
        {
            var root = new GameObject("Zone_PG_A_Roads");
            root.transform.SetParent(parent, false);
            float baseY = BaseHeightM + 0.04f;

            // Main N-S asphalt boulevard (14 m wide x 175 m long)
            PlaceStaticBox(root.transform, "MainBoulevard_NS", new Vector3(250f, baseY - 0.05f, 155f), new Vector3(14f, 0.12f, 175f), asphaltRoad, false);
            // Cross E-W asphalt road at Z=165 (intersection)
            PlaceStaticBox(root.transform, "CrossRoad_EW", new Vector3(250f, baseY - 0.055f, 165f), new Vector3(165f, 0.11f, 12f), asphalt, false);

            // White/yellow center dashed lane markings
            for (float z = 78f; z <= 232f; z += 9f)
            {
                if (z > 155f && z < 175f) continue;
                PlaceStaticBox(root.transform, "DashNS", new Vector3(250f, baseY + 0.018f, z), new Vector3(0.24f, 0.01f, 4.2f), laneMark, false);
            }
            for (float x = 175f; x <= 325f; x += 9f)
            {
                if (x > 240f && x < 260f) continue;
                PlaceStaticBox(root.transform, "DashEW", new Vector3(x, baseY + 0.018f, 165f), new Vector3(4.2f, 0.01f, 0.24f), laneMark, false);
            }

            // Road kerbs + concrete street lamp poles
            for (float z = 82f; z <= 236f; z += 18f)
            {
                if (z > 154f && z < 176f) continue;
                PlaceStaticBox(root.transform, "KerbW", new Vector3(242.7f, baseY + 0.12f, z), new Vector3(0.45f, 0.28f, 16f), kerb, true);
                PlaceStaticBox(root.transform, "KerbE", new Vector3(257.3f, baseY + 0.12f, z), new Vector3(0.45f, 0.28f, 16f), kerb, true);
                if (((int)z) % 36 == 10)
                {
                    PlaceLampPost(root.transform, new Vector3(241.5f, baseY, z), 1f, steel);
                    PlaceLampPost(root.transform, new Vector3(258.5f, baseY, z), -1f, steel);
                }
            }
        }

        private static void PlaceLampPost(Transform parent, Vector3 pos, float armDirX, Material steel)
        {
            var g = new GameObject("StreetLamp");
            g.transform.SetParent(parent, false);
            g.transform.position = pos;
            PlaceStaticBox(g.transform, "Pole", new Vector3(0f, 3.6f, 0f), new Vector3(0.16f, 7.2f, 0.16f), steel, true);
            PlaceStaticBox(g.transform, "Arm", new Vector3(armDirX * 1.1f, 7.1f, 0f), new Vector3(2.3f, 0.12f, 0.12f), steel, false);
        }

        private static void BuildZoneC_Vegetation(Transform parent, Terrain terrain, Material trunk, Material leafDeep, Material leafWarm)
        {
            var root = new GameObject("Zone_PG_C_Vegetation");
            root.transform.SetParent(parent, false);
            var rng = new System.Random(Seed + 3);

            // Tropical coconut palms & rain trees lining PG-C and road edges (no overlap with road/buildings/range)
            for (int i = 0; i < 42; i++)
            {
                float x = 320f + (float)rng.NextDouble() * 125f;
                float z = 85f + (float)rng.NextDouble() * 320f;
                if (x < 358f && z > 248f && z < 385f) continue; // Keep PG-E firing lane clear
                if (Mathf.Abs(z - 165f) < 15f && x < 345f) continue; // Keep E-W road clear
                float trackCenterX = 365f + Mathf.Sin(z * 0.025f) * 14f;
                if (Mathf.Abs(x - trackCenterX) < 11f) continue; // Keep PG-C laterite dirt track clear
                float y = SampleY(terrain, x, z);
                if (i % 3 == 0) BuildRainTree(root.transform, new Vector3(x, y, z), (float)(0.85 + rng.NextDouble() * 0.45), trunk, leafDeep, leafWarm);
                else BuildPalmTree(root.transform, new Vector3(x, y, z), (float)(7.5 + rng.NextDouble() * 4.5), (float)rng.NextDouble() * 360f, trunk, leafDeep, leafWarm);
            }

            // Road-edge & PG-B scattered framing palms/rain trees for authentic Dhaka outskirts horizon
            Vector2[] frameTrees =
            {
                new Vector2(226f, 128f), new Vector2(274f, 128f), new Vector2(224f, 206f), new Vector2(276f, 208f),
                new Vector2(180f, 120f), new Vector2(165f, 255f), new Vector2(105f, 310f), new Vector2(142f, 398f),
                new Vector2(252f, 405f), new Vector2(310f, 425f), new Vector2(375f, 428f), new Vector2(415f, 370f),
                new Vector2(78f, 165f), new Vector2(88f, 210f), new Vector2(96f, 275f), new Vector2(192f, 88f),
                new Vector2(308f, 88f), new Vector2(292f, 224f), new Vector2(215f, 232f)
            };
            for (int i = 0; i < frameTrees.Length; i++)
            {
                float x = frameTrees[i].x;
                float z = frameTrees[i].y;
                float y = SampleY(terrain, x, z);
                if (i % 2 == 0) BuildPalmTree(root.transform, new Vector3(x, y, z), 9.5f + (i % 3) * 1.4f, i * 47f, trunk, leafDeep, leafWarm);
                else BuildRainTree(root.transform, new Vector3(x, y, z), 1.05f + (i % 3) * 0.15f, trunk, leafDeep, leafWarm);
            }
        }

        private static void BuildPalmTree(Transform parent, Vector3 basePos, float height, float yawDeg, Material trunkMat, Material leafA, Material leafB)
        {
            var g = new GameObject("TropicalPalm");
            g.transform.SetParent(parent, false);
            g.transform.position = basePos;
            g.transform.rotation = Quaternion.Euler(0f, yawDeg, 0f);

            // Segmented gently leaning trunk
            int segs = 4;
            float segH = height / segs;
            float leanX = 0f;
            for (int s = 0; s < segs; s++)
            {
                float r = Mathf.Lerp(0.28f, 0.15f, s / (float)segs);
                leanX += 0.14f * s;
                var seg = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                seg.name = "TrunkSeg";
                seg.transform.SetParent(g.transform, false);
                seg.transform.localPosition = new Vector3(leanX, segH * (s + 0.5f), 0f);
                seg.transform.localRotation = Quaternion.Euler(0f, 0f, -s * 3.5f);
                seg.transform.localScale = new Vector3(r * 2f, segH * 0.54f, r * 2f);
                seg.GetComponent<Renderer>().sharedMaterial = trunkMat;
                if (s > 0) UnityEngine.Object.DestroyImmediate(seg.GetComponent<Collider>());
                else seg.layer = EnvironmentLayerIdx;
            }

            // Crown of 7 drooping flattened fronds
            Vector3 top = new Vector3(leanX + 0.18f, height, 0f);
            for (int f = 0; f < 7; f++)
            {
                float a = f * (360f / 7f);
                var frond = GameObject.CreatePrimitive(PrimitiveType.Cube);
                frond.name = "Frond";
                frond.transform.SetParent(g.transform, false);
                Quaternion rot = Quaternion.Euler(22f + (f % 2) * 10f, a, 0f);
                frond.transform.localPosition = top + rot * new Vector3(0f, -0.25f, 1.85f);
                frond.transform.localRotation = rot;
                frond.transform.localScale = new Vector3(0.75f, 0.09f, 3.6f);
                frond.GetComponent<Renderer>().sharedMaterial = (f % 2 == 0) ? leafA : leafB;
                UnityEngine.Object.DestroyImmediate(frond.GetComponent<Collider>());
            }
        }

        private static void BuildRainTree(Transform parent, Vector3 basePos, float scale, Material trunkMat, Material leafA, Material leafB)
        {
            var g = new GameObject("TropicalRainTree");
            g.transform.SetParent(parent, false);
            g.transform.position = basePos;

            var trunk = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            trunk.name = "Trunk";
            trunk.layer = EnvironmentLayerIdx;
            trunk.transform.SetParent(g.transform, false);
            trunk.transform.localPosition = new Vector3(0f, 2.2f * scale, 0f);
            trunk.transform.localScale = new Vector3(0.68f * scale, 2.2f * scale, 0.68f * scale);
            trunk.GetComponent<Renderer>().sharedMaterial = trunkMat;

            // Layered wide flattened canopy pads characteristic of Bangladeshi rain/krishnachura trees
            Vector3[] offsets =
            {
                new Vector3(0f, 4.9f, 0f),
                new Vector3(1.8f, 4.4f, 0.8f),
                new Vector3(-1.7f, 4.5f, -0.9f),
                new Vector3(-0.7f, 4.6f, 1.8f),
                new Vector3(1.1f, 5.4f, -1.2f)
            };
            Vector3[] sizes =
            {
                new Vector3(5.6f, 1.8f, 5.2f),
                new Vector3(4.0f, 1.4f, 3.6f),
                new Vector3(4.2f, 1.5f, 3.9f),
                new Vector3(3.6f, 1.4f, 3.4f),
                new Vector3(3.8f, 1.3f, 3.5f)
            };
            for (int i = 0; i < offsets.Length; i++)
            {
                var pad = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                pad.name = "CanopyCluster";
                pad.transform.SetParent(g.transform, false);
                pad.transform.localPosition = offsets[i] * scale;
                pad.transform.localScale = sizes[i] * scale;
                pad.GetComponent<Renderer>().sharedMaterial = (i % 2 == 0) ? leafA : leafB;
                UnityEngine.Object.DestroyImmediate(pad.GetComponent<Collider>());
            }
        }

        private static void BuildZoneD_Buildings(Transform parent, Terrain terrain, Material concrete, Material brick, Material rebar, Material wood, Material tin, Material steel)
        {
            var root = new GameObject("Zone_PG_D_RCC_Site");
            root.transform.SetParent(parent, false);
            float y = BaseHeightM;

            // Hero unfinished 3-story Bangladeshi RCC frame building (columns, floor slabs, brick infill, exposed roof rebar)
            BuildUnfinishedRccBuilding(root.transform, new Vector3(198f, y, 336f), width: 22f, depth: 14f, floors: 3, concrete, brick, rebar);
            // Adjacent 2-story unfinished wing
            BuildUnfinishedRccBuilding(root.transform, new Vector3(162f, y, 326f), width: 14f, depth: 12f, floors: 2, concrete, brick, rebar);
            // Corrugated tin construction guard shed
            PlaceStaticBox(root.transform, "GuardShedBody", new Vector3(228f, y + 1.4f, 294f), new Vector3(5.6f, 2.8f, 4.2f), brick, true);
            PlaceStaticBox(root.transform, "GuardShedRoof", new Vector3(228f, y + 2.95f, 294f), new Vector3(6.4f, 0.2f, 5.0f), tin, true);

            // Concrete compound boundary walls (great for PG-D camera obstruction & concrete impact checks)
            PlaceStaticBox(root.transform, "CompoundWall_S", new Vector3(186f, y + 1.3f, 282f), new Vector3(44f, 2.6f, 0.5f), concrete, true);
            PlaceStaticBox(root.transform, "CompoundWall_E", new Vector3(236f, y + 1.3f, 332f), new Vector3(0.5f, 2.6f, 54f), concrete, true);

            // Concrete jersey barriers shifted clear of the PG-D camera route pose (x=198, z=295)
            for (int i = 0; i < 4; i++)
            {
                PlaceStaticBox(root.transform, $"JerseyBarrier_{i}", new Vector3(174f + i * 4.6f, y + 0.55f, 290f), new Vector3(3.4f, 1.1f, 0.8f), concrete, true);
            }
            PlaceStaticBox(root.transform, "TimberStack_1", new Vector3(215f, y + 0.45f, 298f), new Vector3(4.2f, 0.9f, 1.6f), wood, true);
            PlaceStaticBox(root.transform, "SteelStack", new Vector3(215f, y + 0.25f, 303f), new Vector3(5.0f, 0.5f, 0.9f), steel, true);
        }

        private static void BuildUnfinishedRccBuilding(Transform parent, Vector3 origin, float width, float depth, int floors, Material concrete, Material brick, Material rebar)
        {
            var g = new GameObject($"UnfinishedRCC_{floors}F");
            g.transform.SetParent(parent, false);
            g.transform.position = origin;
            const float floorH = 3.6f;

            // Column grid
            int colsX = Mathf.Max(2, Mathf.RoundToInt(width / 5.5f));
            int colsZ = 2;
            for (int iz = 0; iz <= colsZ; iz++)
            {
                for (int ix = 0; ix <= colsX; ix++)
                {
                    float lx = -width * 0.5f + ix * (width / colsX);
                    float lz = -depth * 0.5f + iz * (depth / colsZ);
                    float h = floors * floorH;
                    PlaceStaticBox(g.transform, "Col", new Vector3(lx, h * 0.5f, lz), new Vector3(0.45f, h, 0.45f), concrete, true);
                    // Exposed roof starter rebar bundles
                    PlaceStaticBox(g.transform, "StarterRebar", new Vector3(lx, h + 0.6f, lz), new Vector3(0.22f, 1.2f, 0.22f), rebar, false);
                }
            }

            // Floor slabs + partial brick infill walls
            for (int f = 0; f <= floors; f++)
            {
                float fy = f * floorH;
                PlaceStaticBox(g.transform, $"Slab_{f}", new Vector3(0f, fy + 0.14f, 0f), new Vector3(width + 0.9f, 0.28f, depth + 0.9f), concrete, true);
                if (f < floors)
                {
                    // Brick infill on back & partial side walls (classic unfinished Dhaka apartment/office frame)
                    PlaceStaticBox(g.transform, $"BrickBack_{f}", new Vector3(0f, fy + floorH * 0.5f, depth * 0.5f - 0.15f), new Vector3(width - 0.6f, floorH - 0.3f, 0.28f), brick, true);
                    if (f == 0)
                    {
                        PlaceStaticBox(g.transform, "BrickFrontHalf", new Vector3(-width * 0.25f, fy + floorH * 0.5f, -depth * 0.5f + 0.15f), new Vector3(width * 0.46f, floorH - 0.3f, 0.28f), brick, true);
                    }
                    else
                    {
                        // Low unfinished parapet brick courses
                        PlaceStaticBox(g.transform, $"Parapet_{f}", new Vector3(width * 0.2f, fy + 0.85f, -depth * 0.5f + 0.15f), new Vector3(width * 0.55f, 1.15f, 0.26f), brick, true);
                    }
                }
            }
        }

        private static void BuildZoneF_SignageAndAtmosphere(
            Transform parent, Terrain terrain, Material steel, Material concrete,
            Material matSignEnt, Material matSignCaution, Material matSignZones)
        {
            var root = new GameObject("Zone_PG_F_Signage");
            root.transform.SetParent(parent, false);
            float y = BaseHeightM;

            // Overhead entrance gantry across main boulevard at Z=218 (sign cleanly mounted in front of beam!)
            PlaceStaticBox(root.transform, "GantryPillarL", new Vector3(241.5f, y + 4.2f, 218f), new Vector3(0.45f, 8.4f, 0.45f), steel, true);
            PlaceStaticBox(root.transform, "GantryPillarR", new Vector3(258.5f, y + 4.2f, 218f), new Vector3(0.45f, 8.4f, 0.45f), steel, true);
            PlaceStaticBox(root.transform, "GantryBeam", new Vector3(250f, y + 7.6f, 218.18f), new Vector3(18.0f, 0.45f, 0.40f), steel, true);
            PlaceSignBoard(root.transform, "Sign_EntranceGantry", new Vector3(250f, y + 7.6f, 217.50f), new Vector3(9.6f, 4.8f, 0.16f), 0f, matSignEnt);

            // Roadside caution sign (right side facing approaching player; post sits cleanly behind board)
            PlaceStaticBox(root.transform, "CautionPost", new Vector3(260.2f, y + 2.0f, 206.25f), new Vector3(0.18f, 4.0f, 0.18f), concrete, true);
            PlaceSignBoard(root.transform, "Sign_Caution", new Vector3(260.2f, y + 3.4f, 205.85f), new Vector3(4.0f, 2.0f, 0.12f), 12f, matSignCaution);

            // Zone directory sign (left side facing spawn; post sits cleanly behind board)
            PlaceStaticBox(root.transform, "ZonesPost", new Vector3(239.8f, y + 2.1f, 207.25f), new Vector3(0.18f, 4.2f, 0.18f), concrete, true);
            PlaceSignBoard(root.transform, "Sign_Zones", new Vector3(239.8f, y + 3.5f, 206.85f), new Vector3(4.4f, 2.2f, 0.12f), -12f, matSignZones);

            // Warm subtropical Dhaka late-morning daylight & restrained atmospheric haze (no washout)
            Light sun = UnityEngine.Object.FindAnyObjectByType<Light>();
            if (sun != null && sun.type == LightType.Directional)
            {
                sun.transform.rotation = Quaternion.Euler(42f, 136f, 0f);
                sun.color = new Color(1.00f, 0.95f, 0.86f);
                sun.intensity = 1.38f;
                sun.shadows = LightShadows.Soft;
                sun.shadowStrength = 0.88f;
                sun.shadowBias = 0.03f;
                sun.shadowNormalBias = 0.35f;
            }
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = new Color(0.75f, 0.81f, 0.84f);
            RenderSettings.fogDensity = 0.0014f;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.58f, 0.70f, 0.84f);
            RenderSettings.ambientEquatorColor = new Color(0.55f, 0.54f, 0.46f);
            RenderSettings.ambientGroundColor = new Color(0.30f, 0.27f, 0.21f);
            // Global Reflection Probe for balanced metallic/asphalt reflections
            var probeGo = new GameObject("PG_GlobalReflectionProbe");
            probeGo.transform.SetParent(parent, false);
            probeGo.transform.position = new Vector3(250f, BaseHeightM + 18f, 220f);
            var rp = probeGo.AddComponent<ReflectionProbe>();
            rp.mode = ReflectionProbeMode.Realtime;
            rp.refreshMode = ReflectionProbeRefreshMode.OnAwake;
            rp.size = new Vector3(520f, 120f, 520f);
            rp.resolution = 256;
            rp.intensity = 0.75f;
        }

        private static void PlaceSignBoard(Transform parent, string name, Vector3 pos, Vector3 scale, float yawDeg, Material mat)
        {
            var board = GameObject.CreatePrimitive(PrimitiveType.Cube);
            board.name = name;
            board.layer = EnvironmentLayerIdx;
            board.transform.SetParent(parent, false);
            board.transform.position = pos;
            // Rotate 180 deg around Z so Unity Cube's -Z face renders Bangla/English text right-side-up & LTR.
            board.transform.rotation = Quaternion.Euler(0f, yawDeg, 180f);
            board.transform.localScale = scale;
            board.GetComponent<Renderer>().sharedMaterial = mat;
        }

        private static TrainingTargetPractice[] BuildZoneE_Targets(Transform parent, Terrain terrain, Material standMat, Material panelMat, Material steelMat, Material concreteMat)
        {
            var specs = new (ulong id, string name, string label, float x, float z, Vector3 size)[]
            {
                (1, "PG_Target_01_40m", "Range Close (40m)", 315f, 308f, new Vector3(3.4f, 2.8f, 0.8f)),
                (2, "PG_Target_02_75m", "Range Mid (75m)", 305f, 343f, new Vector3(3.6f, 3.0f, 0.8f)),
                (3, "PG_Target_03_110m", "Range Far (110m)", 330f, 378f, new Vector3(4.0f, 3.2f, 0.9f)),
                (4, "PG_Target_04_145m", "Range Long (145m)", 318f, 412f, new Vector3(4.4f, 3.6f, 0.9f)),
            };

            // Add concrete & steel witness blocks for surface-distinct impact testing (VFX-001)
            float yRef = SampleY(terrain, 294f, 308f);
            PlaceStaticBox(parent, "ImpactFixture_ConcreteBlock", new Vector3(294f, yRef + 1.5f, 308f), new Vector3(3.5f, 3.0f, 1.2f), concreteMat, true);
            PlaceStaticBox(parent, "ImpactFixture_SteelPlate", new Vector3(336f, yRef + 1.5f, 308f), new Vector3(3.5f, 3.0f, 0.35f), steelMat, true);

            var list = new TrainingTargetPractice[specs.Length];
            for (int i = 0; i < specs.Length; i++)
            {
                var sp = specs[i];
                float y = SampleY(terrain, sp.x, sp.z);
                var root = new GameObject(sp.name);
                root.transform.SetParent(parent, false);
                root.transform.position = new Vector3(sp.x, y, sp.z);

                var stand = GameObject.CreatePrimitive(PrimitiveType.Cube);
                stand.name = "Stand";
                stand.transform.SetParent(root.transform, false);
                stand.transform.localPosition = new Vector3(0f, 0.7f, 0f);
                stand.transform.localScale = new Vector3(1.2f, 1.4f, 0.6f);
                stand.GetComponent<Renderer>().sharedMaterial = standMat;

                var panel = GameObject.CreatePrimitive(PrimitiveType.Cube);
                panel.name = "Panel";
                panel.layer = 10; // Targets layer matching CombatTest
                panel.transform.SetParent(root.transform, false);
                panel.transform.localPosition = new Vector3(0f, 1.4f + sp.size.y * 0.5f, 0f);
                panel.transform.localScale = sp.size;
                var pr = panel.GetComponent<Renderer>();
                pr.sharedMaterial = panelMat;

                var target = root.AddComponent<TrainingTargetPractice>();
                var so = new SerializedObject(target);
                so.FindProperty("targetId").longValue = (long)sp.id;
                so.FindProperty("displayLabel").stringValue = sp.label;
                so.FindProperty("targetRenderer").objectReferenceValue = pr;
                so.ApplyModifiedPropertiesWithoutUndo();
                list[i] = target;
            }
            return list;
        }

        private static void BuildPerimeter(Transform parent, Material concrete)
        {
            var root = new GameObject("PerimeterBoundary");
            root.transform.SetParent(parent, false);
            float h = BaseHeightM + 8f;
            PlaceStaticBox(root.transform, "Wall_N", new Vector3(250f, h * 0.5f, 498f), new Vector3(500f, h, 4f), concrete, true);
            PlaceStaticBox(root.transform, "Wall_S", new Vector3(250f, h * 0.5f, 2f), new Vector3(500f, h, 4f), concrete, true);
            PlaceStaticBox(root.transform, "Wall_E", new Vector3(498f, h * 0.5f, 250f), new Vector3(4f, h, 500f), concrete, true);
            PlaceStaticBox(root.transform, "Wall_W", new Vector3(2f, h * 0.5f, 250f), new Vector3(4f, h, 500f), concrete, true);
        }

        private static GameObject PlaceStaticBox(Transform parent, string name, Vector3 pos, Vector3 scale, Material mat, bool withCollider)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.layer = EnvironmentLayerIdx;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = mat;
            if (!withCollider) UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
            return go;
        }

        private static float SampleY(Terrain t, float x, float z) =>
            t != null ? t.SampleHeight(new Vector3(x, 0f, z)) + t.transform.position.y : BaseHeightM;

        private static float SmoothStep(float a, float b, float x)
        {
            float t = Mathf.Clamp01((x - a) / Mathf.Max(0.0001f, b - a));
            return t * t * (3f - 2f * t);
        }

        private static void DestroyIfExists(string name)
        {
            var go = GameObject.Find(name);
            if (go != null) UnityEngine.Object.DestroyImmediate(go);
        }

        private static void ConfigureTextureImporters()
        {
            string[] signFiles = { "pg_sign_entrance.png", "pg_sign_caution.png", "pg_sign_zones.png" };
            foreach (string fn in Directory.GetFiles(Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".", TexDir), "*.png"))
            {
                string fileName = Path.GetFileName(fn);
                string assetPath = TexDir + "/" + fileName;
                var ti = AssetImporter.GetAtPath(assetPath) as TextureImporter;
                if (ti == null) continue;
                bool isSign = signFiles.Contains(fileName);
                ti.wrapMode = isSign ? TextureWrapMode.Clamp : TextureWrapMode.Repeat;
                ti.maxTextureSize = 1024;
                ti.SaveAndReimport();
            }
        }

        private static Texture2D LoadTex(string fileName) =>
            AssetDatabase.LoadAssetAtPath<Texture2D>(TexDir + "/" + fileName);

        private static TerrainLayer EnsureTerrainLayer(string name, Texture2D tex, Vector2 tileSize)
        {
            string path = EnvDir + "/" + name + ".terrainlayer";
            var layer = AssetDatabase.LoadAssetAtPath<TerrainLayer>(path);
            if (layer == null)
            {
                layer = new TerrainLayer { diffuseTexture = tex, tileSize = tileSize, smoothness = 0.08f };
                AssetDatabase.CreateAsset(layer, path);
            }
            else
            {
                layer.diffuseTexture = tex;
                layer.tileSize = tileSize;
                EditorUtility.SetDirty(layer);
            }
            return layer;
        }

        private static Material EnsureLitMat(string name, Texture2D tex, Color color, float smooth, float metal, Vector2 tiling)
        {
            string path = MatDir + "/" + name + ".mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            Shader sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            if (mat == null)
            {
                mat = new Material(sh);
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.color = color;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            if (tex != null && mat.HasProperty("_BaseMap"))
            {
                mat.SetTexture("_BaseMap", tex);
                mat.SetTextureScale("_BaseMap", tiling);
            }
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smooth);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metal);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material EnsureSignMat(string name, Texture2D tex)
        {
            // Lit surface so signs react naturally to daylight without glowing unnaturally
            return EnsureLitMat(name, tex, Color.white, 0.22f, 0.05f, Vector2.one);
        }

        private static void EnsureBuildSettingsContainsScene()
        {
            var list = EditorBuildSettings.scenes.ToList();
            if (!list.Any(s => string.Equals(s.path, ScenePath, StringComparison.Ordinal)))
            {
                list.Add(new EditorBuildSettingsScene(ScenePath, true));
                EditorBuildSettings.scenes = list.ToArray();
            }
        }
    }
}
