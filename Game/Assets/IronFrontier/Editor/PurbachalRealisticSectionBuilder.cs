using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
    /// IF-014 Checkpoint 3 — Realistic 100x100 m Bangladesh-inspired Quality-Reference Section
    /// inside PurbachalProvingGround.unity (x=195..305, z=155..275).
    ///
    /// Uses ONLY selectively prepared, verified assets from:
    ///   Assets/IronFrontier/Environments/Purbachal/Imported/
    ///     - Poly Haven CC0: HDRI sky, Asphalt02, Concrete006, RedBrick, SparseGrass, RedLaterite,
    ///       GrassMedium02 (3D cutout), Shrub02 (3D cutout)
    ///     - TropicalTrees: BanyanTree, KapokTree, BananaPlant (LOD0/LOD1 FBXs)
    ///     - Barriers: Concrete_Barrier_1/2/3 &amp; Metal_Barrier_1/2 (Abandoned World)
    ///     - Bamboo: Tree_Bamboo_Big/Mid_Green_01 (stripped of vendor scripts, URP alpha-clip)
    ///     - Rocks: FJG_Rock_A_01/02 (LOD0/LOD1)
    ///
    /// Zero primitive cylinder/sphere placeholder foliage inside the hero reference section.
    /// Does NOT alter EnvironmentTest, CombatTest, TrackedAimTest, or default no-arg launch.
    /// </summary>
    public static class PurbachalRealisticSectionBuilder
    {
        public const string ImpRoot = "Assets/IronFrontier/Environments/Purbachal/Imported";
        public const string MatDir = "Assets/IronFrontier/Environments/Purbachal/RealisticMaterials";
        public const string PrefabDir = "Assets/IronFrontier/Environments/Purbachal/RealisticPrefabs";
        public const string VolumeProfilePath = "Assets/IronFrontier/Environments/Purbachal/PurbachalVolumeProfile.asset";
        public const string ScenePath = PurbachalProvingGroundSetup.ScenePath;

        private const int EnvLayer = 9;
        private const int Seed = 20260414;

        [MenuItem("IronFrontier/Environments/Build Purbachal Realistic 100x100m Reference Section (IF-014 CP3)")]
        public static void BuildAndVerify()
        {
            Directory.CreateDirectory(MatDir);
            Directory.CreateDirectory(PrefabDir);

            // 1. Configure all imported texture & model importers cleanly
            ConfigureAllImporters();
            AssetDatabase.Refresh();

            // 2. Build base proving ground topology first (preserves terrain, signage, targets, route runner, audio/voice/training)
            PurbachalProvingGroundSetup.BuildAndVerify();
            Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Terrain terrain = Terrain.activeTerrain;
            if (terrain == null) throw new InvalidOperationException("PurbachalTerrain missing.");

            // 3. Upgrade TerrainLayers to Poly Haven CC0 photogrammetry maps WITH normal maps!
            UpgradeTerrainLayers(terrain);

            // 4. Create crisp URP Lit / Cutout / Panoramic Skybox materials (GPU Instancing enabled!)
            Material matSky = EnsureSkyboxHdri();
            Material matAsphalt = CreateUrpLit("Mat_Real_Asphalt02",
                $"{ImpRoot}/PolyHaven/Asphalt02/asphalt_02_diff.png",
                $"{ImpRoot}/PolyHaven/Asphalt02/asphalt_02_nor_gl.png",
                $"{ImpRoot}/PolyHaven/Asphalt02/asphalt_02_metallic_smooth.png",
                new Color(0.92f, 0.91f, 0.90f), 0.35f, new Vector2(2f, 18f), 1.25f);
            Material matAsphaltCross = CreateUrpLit("Mat_Real_AsphaltCross",
                $"{ImpRoot}/PolyHaven/Asphalt02/asphalt_02_diff.png",
                $"{ImpRoot}/PolyHaven/Asphalt02/asphalt_02_nor_gl.png",
                $"{ImpRoot}/PolyHaven/Asphalt02/asphalt_02_metallic_smooth.png",
                new Color(0.92f, 0.91f, 0.90f), 0.35f, new Vector2(18f, 2f), 1.25f);
            Material matConcrete = CreateUrpLit("Mat_Real_Concrete006",
                $"{ImpRoot}/PolyHaven/Concrete006/concrete_wall_006_diff.png",
                $"{ImpRoot}/PolyHaven/Concrete006/concrete_wall_006_nor_gl.png",
                $"{ImpRoot}/PolyHaven/Concrete006/concrete_wall_006_metallic_smooth.png",
                Color.white, 0.25f, new Vector2(1.5f, 1.5f), 1.15f);
            Material matCurb = CreateUrpLit("Mat_Real_CurbConcrete",
                $"{ImpRoot}/PolyHaven/Concrete006/concrete_wall_006_diff.png",
                $"{ImpRoot}/PolyHaven/Concrete006/concrete_wall_006_nor_gl.png",
                $"{ImpRoot}/PolyHaven/Concrete006/concrete_wall_006_metallic_smooth.png",
                new Color(1.00f, 0.99f, 0.96f), 0.08f, new Vector2(1.0f, 5.5f), 0.85f);
            Material matBrick = CreateUrpLit("Mat_Real_RedBrick",
                $"{ImpRoot}/PolyHaven/RedBrick/red_brick_diff.png",
                $"{ImpRoot}/PolyHaven/RedBrick/red_brick_nor_gl.png",
                $"{ImpRoot}/PolyHaven/RedBrick/red_brick_metallic_smooth.png",
                new Color(0.96f, 0.90f, 0.86f), 0.22f, new Vector2(2.2f, 1.4f), 1.20f);
            Material matPlaster = CreateUrpLit("Mat_Real_PlasterWeathered",
                $"{ImpRoot}/PolyHaven/Concrete006/concrete_wall_006_diff.png",
                $"{ImpRoot}/PolyHaven/Concrete006/concrete_wall_006_nor_gl.png",
                $"{ImpRoot}/PolyHaven/Concrete006/concrete_wall_006_metallic_smooth.png",
                new Color(0.86f, 0.80f, 0.69f), 0.16f, new Vector2(1.5f, 1.5f), 0.85f);
            Material matBarrier = CreateUrpLit("Mat_Real_Barrier",
                $"{ImpRoot}/Barriers/Textures/barrier_albedo.png",
                $"{ImpRoot}/Barriers/Textures/barrier_normal.png",
                $"{ImpRoot}/Barriers/Textures/barrier_metallic_smooth.png",
                Color.white, 0.85f, Vector2.one, 1.0f);
            Material matSteelDark = CreateUrpSolid("Mat_Real_SteelDark", new Color(0.20f, 0.22f, 0.23f), 0.44f, 0.78f);
            Material matRebarRust = CreateUrpSolid("Mat_Real_RebarRust", new Color(0.38f, 0.20f, 0.13f), 0.24f, 0.55f);
            Material matWood = CreateUrpSolid("Mat_Real_BambooPole", new Color(0.56f, 0.46f, 0.26f), 0.16f, 0.0f);
            Material matTinRoof = CreateUrpSolid("Mat_Real_TinCorrugated", new Color(0.42f, 0.49f, 0.51f), 0.42f, 0.70f);
            Material matLaneWhite = CreateUrpSolid("Mat_Real_LaneWhite", new Color(0.86f, 0.85f, 0.80f), 0.12f, 0.0f);
            Material matLaneYellow = CreateUrpSolid("Mat_Real_LaneYellow", new Color(0.88f, 0.73f, 0.28f), 0.12f, 0.0f);
            Material matRock = CreateUrpLit("Mat_Real_Rock",
                $"{ImpRoot}/PolyHaven/RedLaterite/red_laterite_soil_stones_diff.png",
                $"{ImpRoot}/PolyHaven/RedLaterite/red_laterite_soil_stones_nor_gl.png",
                $"{ImpRoot}/PolyHaven/RedLaterite/red_laterite_soil_stones_metallic_smooth.png",
                new Color(0.76f, 0.72f, 0.68f), 0.20f, new Vector2(2f, 2f), 1.15f);

            // Cutout double-sided GPU-instanced foliage materials
            Material matGrass3D = CreateUrpCutout("Mat_Real_GrassMedium02",
                $"{ImpRoot}/PolyHaven/GrassMedium02/grass_medium_02_albedo_alpha.png",
                $"{ImpRoot}/PolyHaven/GrassMedium02/grass_medium_02_nor_gl.png",
                new Color(0.88f, 0.98f, 0.72f), 0.20f, 0.12f);
            Material matShrub3D = CreateUrpCutout("Mat_Real_Shrub02",
                $"{ImpRoot}/PolyHaven/Shrub02/shrub_02_albedo_alpha.png",
                $"{ImpRoot}/PolyHaven/Shrub02/shrub_02_nor_gl.png",
                new Color(0.86f, 0.95f, 0.80f), 0.34f, 0.16f);
            Material matBambooLeaf = CreateUrpCutout("Mat_Real_BambooLeaf",
                $"{ImpRoot}/Bamboo/Textures/bamboo_leaf_albedo.png",
                $"{ImpRoot}/Bamboo/Textures/bamboo_leaf_normal.png",
                new Color(0.86f, 0.96f, 0.78f), 0.38f, 0.18f);
            Material matBambooBark = CreateUrpLit("Mat_Real_BambooBark",
                $"{ImpRoot}/Bamboo/Textures/bamboo_bark_albedo.png",
                $"{ImpRoot}/Bamboo/Textures/bamboo_bark_normal.png",
                null, new Color(0.90f, 0.94f, 0.78f), 0.28f, Vector2.one, 1.0f);

            // Botanical matte foliage (avoid glossy plastic sheen on sculpted canopies!)
            Material matBanyan = CreateUrpLit("Mat_Real_BanyanTree",
                $"{ImpRoot}/TropicalTrees/Banyan/BanyanTree_diff.png",
                $"{ImpRoot}/TropicalTrees/Banyan/BanyanTree_nor.png",
                null,
                new Color(0.90f, 0.98f, 0.86f), 0.16f, Vector2.one, 1.15f);
            Material matKapok = CreateUrpLit("Mat_Real_KapokTree",
                $"{ImpRoot}/TropicalTrees/Kapok/KapokTree_diff.png",
                $"{ImpRoot}/TropicalTrees/Kapok/KapokTree_nor.png",
                null,
                new Color(0.90f, 0.98f, 0.86f), 0.15f, Vector2.one, 1.15f);
            Material matBanana = CreateUrpLit("Mat_Real_BananaPlant",
                $"{ImpRoot}/TropicalTrees/Banana/BananaPlant_diff.png",
                $"{ImpRoot}/TropicalTrees/Banana/BananaPlant_nor.png",
                null,
                new Color(0.95f, 1.00f, 0.90f), 0.22f, Vector2.one, 1.0f);

            // 5. Remove ALL primitive placeholder trees/buildings/kerbs from the base scene inside our hero area
            //    and replace the entire zone cleanly with realistic imported assets!
            RemoveObjectIfExists("Zone_PG_C_Vegetation");
            RemoveObjectIfExists("Zone_PG_D_RCC_Site");
            RemoveObjectIfExists("Zone_PG_A_Roads");
            RemoveObjectIfExists("PG_GlobalReflectionProbe");

            var envRoot = GameObject.Find("PurbachalEnvironment");
            if (envRoot == null) envRoot = new GameObject("PurbachalEnvironment");

            // 6. Build upgraded HDRI skybox, matched sunlight, ambient IBL, reflection probe & restrained ACES Volume
            ApplyRealisticLightingAndVolume(envRoot.transform, matSky);

            // 7. Build upgraded road boulevard, intersection, crosswalks, curbs, storm drains & lamps
            BuildRealisticRoads(envRoot.transform, terrain, matAsphalt, matAsphaltCross, matCurb, matLaneWhite, matLaneYellow, matSteelDark);

            // 8. Build reusable LODGroup prefabs for imported TropicalTrees, Bamboo & Barriers
            GameObject pfBanyan = BuildLodTreePrefab("PF_BanyanTree", $"{ImpRoot}/TropicalTrees/Banyan/BanyanTree_LOD0.fbx", $"{ImpRoot}/TropicalTrees/Banyan/BanyanTree_LOD1.fbx", matBanyan, 0.40f, 0.10f);
            GameObject pfKapok = BuildLodTreePrefab("PF_KapokTree", $"{ImpRoot}/TropicalTrees/Kapok/KapokTree_LOD0.fbx", $"{ImpRoot}/TropicalTrees/Kapok/KapokTree_LOD1.fbx", matKapok, 0.38f, 0.10f);
            GameObject pfBanana = BuildLodTreePrefab("PF_BananaPlant", $"{ImpRoot}/TropicalTrees/Banana/BananaPlant_LOD0.fbx", $"{ImpRoot}/TropicalTrees/Banana/BananaPlant_LOD1.fbx", matBanana, 0.36f, 0.08f);
            GameObject pfBambooBig = BuildBambooPrefab("PF_BambooBig", $"{ImpRoot}/Bamboo/Tree_Bamboo_Big_Green_01.prefab", matBambooBark, matBambooLeaf);
            GameObject pfBambooMid = BuildBambooPrefab("PF_BambooMid", $"{ImpRoot}/Bamboo/Tree_Bamboo_Mid_Green_01.prefab", matBambooBark, matBambooLeaf);
            GameObject pfRock1 = BuildLodTreePrefab("PF_Rock_A01", $"{ImpRoot}/Rocks/FJG_Rock_A_01_LOD0.fbx", $"{ImpRoot}/Rocks/FJG_Rock_A_01_LOD1.fbx", matRock, 0.25f, 0.05f);
            GameObject pfRock2 = BuildLodTreePrefab("PF_Rock_A02", $"{ImpRoot}/Rocks/FJG_Rock_A_02_LOD0.fbx", $"{ImpRoot}/Rocks/FJG_Rock_A_02_LOD1.fbx", matRock, 0.25f, 0.05f);
            GameObject pfGrass = AssetDatabase.LoadAssetAtPath<GameObject>($"{ImpRoot}/PolyHaven/GrassMedium02/grass_medium_02_2k.fbx");
            GameObject pfShrub = AssetDatabase.LoadAssetAtPath<GameObject>($"{ImpRoot}/PolyHaven/Shrub02/shrub_02_2k.fbx");
            GameObject pfConcBar1 = AssetDatabase.LoadAssetAtPath<GameObject>($"{ImpRoot}/Barriers/Meshes/Concrete_Barrier_1.fbx");
            GameObject pfConcBar2 = AssetDatabase.LoadAssetAtPath<GameObject>($"{ImpRoot}/Barriers/Meshes/Concrete_Barrier_2.fbx");
            GameObject pfMetalBar1 = AssetDatabase.LoadAssetAtPath<GameObject>($"{ImpRoot}/Barriers/Meshes/Metal_Barrier_1.fbx");

            // 9. Build the 100x100 m detailed Bangladeshi-inspired architectural & construction site (ZERO bare boxes!)
            BuildHeroBangladeshiArchitecture(envRoot.transform, terrain, matConcrete, matBrick, matPlaster, matRebarRust, matWood, matTinRoof, matSteelDark, pfConcBar1, pfConcBar2, pfMetalBar1, matBarrier);

            // 10. Populate lush, natural, varied tropical vegetation + bamboo + shrubs + 3D grass + rocks
            BuildRealisticVegetation(envRoot.transform, terrain, pfBanyan, pfKapok, pfBanana, pfBambooBig, pfBambooMid, pfGrass, pfShrub, pfRock1, pfRock2, matGrass3D, matShrub3D);

            // 11. Move presentation combat fixtures RIGHT INTO the detailed boulevard/construction corridor
            //     so firing, smoke, recoil, destruction & surface impacts are framed against real buildings & groves!
            PlaceHeroCombatTargets(terrain, matConcrete, matSteelDark);

            // Ensure existing bilingual gantry sign sits cleanly with steel frame & zero overlap
            var gantryL = GameObject.Find("GantryPillarL");
            var gantryR = GameObject.Find("GantryPillarR");
            var gantryB = GameObject.Find("GantryBeam");
            if (gantryL != null) gantryL.GetComponent<Renderer>().sharedMaterial = matSteelDark;
            if (gantryR != null) gantryR.GetComponent<Renderer>().sharedMaterial = matSteelDark;
            if (gantryB != null) gantryB.GetComponent<Renderer>().sharedMaterial = matSteelDark;

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[IronFrontier.IF014.CP3] Realistic 100x100m Purbachal hero reference section built & verified!");
        }

        private static void ConfigureAllImporters()
        {
            string projRoot = Path.GetDirectoryName(Application.dataPath) ?? ".";
            string fullImp = Path.Combine(projRoot, ImpRoot);
            if (!Directory.Exists(fullImp)) throw new DirectoryNotFoundException($"Prepared assets missing at {fullImp}. Run scripts/env_prep/prepare_if014_cp3_assets.py first.");

            foreach (string file in Directory.GetFiles(fullImp, "*.*", SearchOption.AllDirectories))
            {
                string ext = Path.GetExtension(file).ToLowerInvariant();
                if (ext != ".png" && ext != ".hdr") continue;
                string rel = ImpRoot + file.Substring(fullImp.Length).Replace('\\', '/');
                var ti = AssetImporter.GetAtPath(rel) as TextureImporter;
                if (ti == null) continue;

                string fn = Path.GetFileName(file).ToLowerInvariant();
                if (ext == ".hdr")
                {
                    ti.textureShape = TextureImporterShape.TextureCube;
                    ti.sRGBTexture = false;
                    ti.maxTextureSize = 2048;
                    ti.mipmapEnabled = true;
                    ti.SaveAndReimport();
                }
                else if (fn.Contains("_nor") || fn.Contains("normal"))
                {
                    ti.textureType = TextureImporterType.NormalMap;
                    ti.sRGBTexture = false;
                    ti.maxTextureSize = 1024;
                    ti.wrapMode = fn.Contains("bamboo_leaf") ? TextureWrapMode.Clamp : TextureWrapMode.Repeat;
                    ti.SaveAndReimport();
                }
                else if (fn.Contains("metallic_smooth"))
                {
                    ti.textureType = TextureImporterType.Default;
                    ti.sRGBTexture = false;
                    ti.maxTextureSize = 1024;
                    ti.SaveAndReimport();
                }
                else if (fn.Contains("albedo_alpha") || fn.Contains("bamboo_leaf_albedo"))
                {
                    ti.textureType = TextureImporterType.Default;
                    ti.sRGBTexture = true;
                    ti.alphaIsTransparency = true;
                    ti.mipmapEnabled = true;
                    ti.wrapMode = TextureWrapMode.Clamp;
                    ti.maxTextureSize = 1024;
                    ti.SaveAndReimport();
                }
                else
                {
                    ti.textureType = TextureImporterType.Default;
                    ti.sRGBTexture = true;
                    ti.mipmapEnabled = true;
                    ti.maxTextureSize = 1024;
                    ti.SaveAndReimport();
                }
            }
        }

        private static void UpgradeTerrainLayers(Terrain terrain)
        {
            TerrainData td = terrain.terrainData;
            TerrainLayer[] layers = td.terrainLayers;
            if (layers.Length >= 3)
            {
                // Lush sunlit Bangladesh monsoon green ground
                ConfigureLayer(layers[0], "PolyHaven/SparseGrass/sparse_grass_diff.png", "PolyHaven/SparseGrass/sparse_grass_nor_gl.png", new Vector2(5.5f, 5.5f), 0.08f, 1.0f, new Color(0.76f, 1.00f, 0.56f, 1f));
                ConfigureLayer(layers[1], "PolyHaven/RedLaterite/red_laterite_soil_stones_diff.png", "PolyHaven/RedLaterite/red_laterite_soil_stones_nor_gl.png", new Vector2(5.0f, 5.0f), 0.10f, 1.15f, new Color(0.92f, 0.86f, 0.80f, 1f));
                ConfigureLayer(layers[2], "PolyHaven/Asphalt02/asphalt_02_diff.png", "PolyHaven/Asphalt02/asphalt_02_nor_gl.png", new Vector2(4.5f, 4.5f), 0.16f, 1.1f, Color.white);
                td.terrainLayers = layers;
                EditorUtility.SetDirty(td);
            }
            terrain.heightmapPixelError = 3f;
            terrain.basemapDistance = 450f;
            terrain.shadowCastingMode = ShadowCastingMode.On;
            EditorUtility.SetDirty(terrain);
        }

        private static void ConfigureLayer(TerrainLayer layer, string diffRel, string norRel, Vector2 tileSize, float smooth, float norScale, Color diffuseRemapMax)
        {
            if (layer == null) return;
            layer.diffuseTexture = AssetDatabase.LoadAssetAtPath<Texture2D>($"{ImpRoot}/{diffRel}");
            layer.normalMapTexture = AssetDatabase.LoadAssetAtPath<Texture2D>($"{ImpRoot}/{norRel}");
            layer.normalScale = norScale;
            layer.tileSize = tileSize;
            layer.smoothness = smooth;
            layer.metallic = 0f;
            layer.diffuseRemapMax = diffuseRemapMax;
            EditorUtility.SetDirty(layer);
        }

        private static Material EnsureSkyboxHdri()
        {
            string path = $"{MatDir}/Mat_Real_Sky_Kloofendal.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            Shader sh = Shader.Find("Skybox/Cubemap");
            if (mat == null)
            {
                mat = new Material(sh);
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.shader = sh;
            var cube = AssetDatabase.LoadAssetAtPath<Cubemap>($"{ImpRoot}/PolyHaven/HDRI/kloofendal_48d_partly_cloudy_puresky_2k.hdr");
            if (cube != null) mat.SetTexture("_Tex", cube);
            mat.SetFloat("_Exposure", 1.05f);
            mat.SetFloat("_Rotation", 132f);
            mat.SetColor("_Tint", new Color(0.54f, 0.54f, 0.52f, 1f));
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static void ApplyRealisticLightingAndVolume(Transform parent, Material skyMat)
        {
            RenderSettings.skybox = skyMat;
            RenderSettings.ambientMode = AmbientMode.Skybox;
            RenderSettings.ambientIntensity = 1.0f;
            RenderSettings.reflectionIntensity = 0.85f;

            // Match warm subtropical late-morning sun to Kloofendal HDRI sky
            Light sun = UnityEngine.Object.FindAnyObjectByType<Light>();
            if (sun != null && sun.type == LightType.Directional)
            {
                sun.transform.rotation = Quaternion.Euler(46f, 132f, 0f);
                sun.color = new Color(1.00f, 0.96f, 0.88f);
                sun.intensity = 1.48f;
                sun.shadows = LightShadows.Soft;
                sun.shadowStrength = 0.88f;
                sun.shadowBias = 0.03f;
                sun.shadowNormalBias = 0.30f;
            }

            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = new Color(0.76f, 0.83f, 0.89f);
            RenderSettings.fogDensity = 0.00095f; // Crisp hero section, soft distant atmospheric perspective

            // Reflection probe covering the 100x100 m hero quality-reference section
            var rpGo = new GameObject("PG_HeroReflectionProbe");
            rpGo.transform.SetParent(parent, false);
            rpGo.transform.position = new Vector3(250f, 12f, 220f);
            var rp = rpGo.AddComponent<ReflectionProbe>();
            rp.mode = ReflectionProbeMode.Realtime;
            rp.refreshMode = ReflectionProbeRefreshMode.OnAwake;
            rp.size = new Vector3(160f, 80f, 160f);
            rp.resolution = 256;
            rp.intensity = 0.85f;

            // Restrained URP Global Volume (ACES tone mapping, subtle contrast, zero motion blur / excess bloom)
            VolumeProfile vp = AssetDatabase.LoadAssetAtPath<VolumeProfile>(VolumeProfilePath);
            if (vp == null)
            {
                vp = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(vp, VolumeProfilePath);
            }
            vp.components.Clear();
            var tm = vp.Add<Tonemapping>(true);
            tm.active = true;
            tm.mode.Override(TonemappingMode.ACES);
            var ca = vp.Add<ColorAdjustments>(true);
            ca.active = true;
            ca.postExposure.Override(0.10f);
            ca.contrast.Override(8f);
            ca.saturation.Override(5f);
            EditorUtility.SetDirty(vp);

            var oldVol = GameObject.Find("PurbachalPostVolume");
            if (oldVol != null) UnityEngine.Object.DestroyImmediate(oldVol);
            var volGo = new GameObject("PurbachalPostVolume");
            volGo.transform.SetParent(parent, false);
            var vol = volGo.AddComponent<Volume>();
            vol.isGlobal = true;
            vol.priority = 10f;
            vol.sharedProfile = vp;

            DynamicGI.UpdateEnvironment();
        }

        private static void BuildRealisticRoads(Transform parent, Terrain terrain, Material asphaltNS, Material asphaltEW, Material concrete, Material whiteLine, Material yellowLine, Material steel)
        {
            var root = new GameObject("Zone_PG_A_Roads_Realistic");
            root.transform.SetParent(parent, false);
            float y = PurbachalProvingGroundSetup.BaseHeightM + 0.045f;

            // Main N-S boulevard (14 m wide) & E-W intersection — extended north through detailed target corridor
            Box(root.transform, "MainBoulevard_NS", new Vector3(250f, y - 0.05f, 195f), new Vector3(14f, 0.12f, 240f), asphaltNS, false);
            Box(root.transform, "CrossRoad_EW", new Vector3(250f, y - 0.055f, 165f), new Vector3(185f, 0.11f, 12f), asphaltEW, false);

            // Center dashed yellow markings & white shoulder edge lines
            for (float z = 82f; z <= 306f; z += 9f)
            {
                if (z > 155f && z < 175f) continue;
                Box(root.transform, "DashY", new Vector3(250f, y + 0.015f, z), new Vector3(0.22f, 0.01f, 4.0f), yellowLine, false);
                Box(root.transform, "EdgeW_L", new Vector3(243.6f, y + 0.014f, z), new Vector3(0.18f, 0.01f, 8.6f), whiteLine, false);
                Box(root.transform, "EdgeW_R", new Vector3(256.4f, y + 0.014f, z), new Vector3(0.18f, 0.01f, 8.6f), whiteLine, false);
            }
            // Zebra crosswalk just ahead of entrance plaza (z=211)
            for (int i = -5; i <= 5; i++)
            {
                Box(root.transform, "Crosswalk", new Vector3(250f + i * 1.1f, y + 0.016f, 211f), new Vector3(0.55f, 0.01f, 2.8f), whiteLine, false);
            }

            // Realistic concrete drainage curbs & shoulders
            for (float z = 86f; z <= 304f; z += 18f)
            {
                if (z > 154f && z < 176f) continue;
                Box(root.transform, "DrainCurb_L", new Vector3(242.55f, y + 0.10f, z), new Vector3(0.55f, 0.24f, 17.6f), concrete, true);
                Box(root.transform, "DrainCurb_R", new Vector3(257.45f, y + 0.10f, z), new Vector3(0.55f, 0.24f, 17.6f), concrete, true);
                Box(root.transform, "DrainApron_L", new Vector3(241.75f, y + 0.01f, z), new Vector3(1.1f, 0.06f, 17.6f), concrete, false);
                Box(root.transform, "DrainApron_R", new Vector3(258.25f, y + 0.01f, z), new Vector3(1.1f, 0.06f, 17.6f), concrete, false);

                if (((int)z) % 36 == 14)
                {
                    // Set lamp poles back onto outer sidewalk verge so curb-hugging camera orbits stay clear.
                    BuildLampPole(root.transform, new Vector3(240.35f, y, z), 1f, steel, whiteLine);
                    BuildLampPole(root.transform, new Vector3(259.65f, y, z), -1f, steel, whiteLine);
                }
            }

            // Roadside concrete mileage bollards along boulevard & PG-C east turnoff
            for (float z = 128f; z <= 296f; z += 42f)
            {
                if (z > 154f && z < 176f) continue;
                Box(root.transform, "Bollard_L", new Vector3(241.6f, y + 0.42f, z), new Vector3(0.22f, 0.84f, 0.22f), concrete, true);
                Box(root.transform, "BollardCap_L", new Vector3(241.6f, y + 0.78f, z), new Vector3(0.24f, 0.14f, 0.24f), yellowLine, false);
                Box(root.transform, "Bollard_R", new Vector3(258.4f, y + 0.42f, z), new Vector3(0.22f, 0.84f, 0.22f), concrete, true);
                Box(root.transform, "BollardCap_R", new Vector3(258.4f, y + 0.78f, z), new Vector3(0.24f, 0.14f, 0.24f), yellowLine, false);
            }
            for (float x = 278f; x <= 338f; x += 20f)
            {
                Box(root.transform, "TurnoffBollard_N", new Vector3(x, y + 0.42f, 172.0f), new Vector3(0.22f, 0.84f, 0.22f), concrete, true);
                Box(root.transform, "TurnoffBollard_S", new Vector3(x, y + 0.42f, 158.0f), new Vector3(0.22f, 0.84f, 0.22f), concrete, true);
            }

            // Iconic roadside concrete power/utility poles + sagging overhead lines along east verge (clear of signs & shopfront)
            Vector3 prevTop = Vector3.zero;
            for (float z = 114f; z <= 306f; z += 32f)
            {
                if (z > 154f && z < 176f) continue;
                var pole = new GameObject("UtilityPole");
                pole.transform.SetParent(root.transform, false);
                pole.transform.position = new Vector3(261.6f, y, z);
                Box(pole.transform, "Shaft", new Vector3(0f, 4.9f, 0f), new Vector3(0.24f, 9.8f, 0.24f), concrete, true);
                Box(pole.transform, "CrossArm", new Vector3(0f, 9.2f, 0f), new Vector3(2.4f, 0.14f, 0.14f), steel, false);
                Vector3 topA = new Vector3(260.8f, y + 9.2f, z);
                if (prevTop != Vector3.zero)
                {
                    BuildSaggingWire(root.transform, prevTop, topA, 0.65f, steel);
                    BuildSaggingWire(root.transform, prevTop + Vector3.right * 1.6f, topA + Vector3.right * 1.6f, 0.65f, steel);
                }
                prevTop = topA;
            }
        }

        private static void BuildLampPole(Transform parent, Vector3 pos, float armDirX, Material steel, Material lampFace)
        {
            var g = new GameObject("StreetLamp");
            g.transform.SetParent(parent, false);
            g.transform.position = pos;
            Box(g.transform, "Base", new Vector3(0f, 0.35f, 0f), new Vector3(0.36f, 0.7f, 0.36f), steel, true);
            Box(g.transform, "Pole", new Vector3(0f, 3.85f, 0f), new Vector3(0.14f, 7.0f, 0.14f), steel, true);
            Box(g.transform, "Arm", new Vector3(armDirX * 1.38f, 7.2f, 0f), new Vector3(2.80f, 0.10f, 0.12f), steel, false);
            Box(g.transform, "Head", new Vector3(armDirX * 2.55f, 7.12f, 0f), new Vector3(0.65f, 0.12f, 0.28f), steel, false);
            Box(g.transform, "Lens", new Vector3(armDirX * 2.55f, 7.04f, 0f), new Vector3(0.50f, 0.03f, 0.20f), lampFace, false);
        }

        private static void BuildHeroBangladeshiArchitecture(
            Transform parent, Terrain terrain, Material concrete, Material brick, Material plaster,
            Material rebar, Material bambooPole, Material tinRoof, Material steel,
            GameObject pfConcBar1, GameObject pfConcBar2, GameObject pfMetalBar1, Material barrierMat)
        {
            var root = new GameObject("Zone_PG_D_HeroArchitecture");
            root.transform.SetParent(parent, false);
            float y = PurbachalProvingGroundSetup.BaseHeightM;

            // Hero 3-story unfinished Bangladeshi residential RCC building flanking west side of hero boulevard (x=221, z=238)
            BuildDetailedRccBuilding(root.transform, new Vector3(221f, y, 238f), 20f, 13f, 3, concrete, brick, plaster, rebar, bambooPole, steel);

            // Second 2-story half-plastered gatehouse / utility wing flanking east side (x=276, z=230)
            BuildDetailedRccBuilding(root.transform, new Vector3(276f, y, 230f), 14f, 11f, 2, concrete, brick, plaster, rebar, bambooPole, steel);

            // Classic brick-and-concrete compound wall with pilaster piers & top coping running parallel to road
            BuildCompoundWall(root.transform, new Vector3(236.5f, y, 226f), new Vector3(236.5f, y, 258f), concrete, brick, plaster);
            BuildCompoundWall(root.transform, new Vector3(264.5f, y, 218f), new Vector3(264.5f, y, 248f), concrete, brick, plaster);

            // Corrugated tin construction site watchman shed with pitched overhang & timber supports
            var shed = new GameObject("SiteWatchmanShed");
            shed.transform.SetParent(root.transform, false);
            shed.transform.position = new Vector3(230f, y, 218f);
            Box(shed.transform, "Plinth", new Vector3(0f, 0.14f, 0f), new Vector3(5.6f, 0.28f, 4.4f), concrete, true);
            Box(shed.transform, "Walls", new Vector3(0f, 1.48f, 0f), new Vector3(5.0f, 2.4f, 3.8f), brick, true);
            Box(shed.transform, "DoorFrame", new Vector3(1.1f, 1.15f, -1.94f), new Vector3(1.0f, 2.0f, 0.12f), steel, false);
            Box(shed.transform, "WinFrame", new Vector3(-1.1f, 1.45f, -1.94f), new Vector3(1.2f, 0.95f, 0.12f), steel, false);
            var roof = Box(shed.transform, "TinRoof", new Vector3(0f, 2.86f, 0f), new Vector3(6.4f, 0.14f, 5.2f), tinRoof, true);
            roof.transform.localRotation = Quaternion.Euler(5f, 0f, 0f);

            // Realistic imported Metal & Concrete Barriers (Abandoned World) along construction edge & plaza — ZERO spawn overlap!
            PlaceBarrier(root.transform, pfConcBar1, new Vector3(239.2f, y, 216f), 0f, barrierMat);
            PlaceBarrier(root.transform, pfConcBar2, new Vector3(239.2f, y, 220f), 6f, barrierMat);
            PlaceBarrier(root.transform, pfConcBar1, new Vector3(260.8f, y, 216f), 178f, barrierMat);
            PlaceBarrier(root.transform, pfConcBar2, new Vector3(260.8f, y, 220f), -172f, barrierMat);
            PlaceBarrier(root.transform, pfMetalBar1, new Vector3(239.0f, y, 232f), 90f, barrierMat);
            PlaceBarrier(root.transform, pfMetalBar1, new Vector3(261.0f, y, 228f), 90f, barrierMat);
            PlaceBarrier(root.transform, pfConcBar1, new Vector3(235f, y, 250f), 90f, barrierMat);
            PlaceBarrier(root.transform, pfConcBar2, new Vector3(240f, y, 250f), 85f, barrierMat);

            // Also add roadside single-story unfinished brick-and-tin shopfront opposite watchman shed (x=270, z=210)
            var shop = new GameObject("RoadsideShopfront");
            shop.transform.SetParent(root.transform, false);
            shop.transform.position = new Vector3(270f, y, 206f);
            Box(shop.transform, "Plinth", new Vector3(0f, 0.16f, 0f), new Vector3(7.2f, 0.32f, 5.2f), concrete, true);
            Box(shop.transform, "BackWall", new Vector3(0f, 1.75f, 2.2f), new Vector3(6.8f, 3.0f, 0.3f), plaster, true);
            Box(shop.transform, "SideWallN", new Vector3(-3.2f, 1.75f, 0f), new Vector3(0.3f, 3.0f, 4.4f), brick, true);
            Box(shop.transform, "SideWallS", new Vector3(3.2f, 1.75f, 0f), new Vector3(0.3f, 3.0f, 4.4f), brick, true);
            Box(shop.transform, "FrontShutter", new Vector3(-1.4f, 1.45f, -2.0f), new Vector3(2.8f, 2.4f, 0.12f), steel, false);
            var awning = Box(shop.transform, "TinAwning", new Vector3(-0.2f, 3.05f, -0.8f), new Vector3(8.0f, 0.12f, 6.4f), tinRoof, true);
            awning.transform.localRotation = Quaternion.Euler(6f, 0f, 0f);

            // Construction material props (brick pallets, timber formwork stacks, corrugated tin site fence)
            for (int i = 0; i < 3; i++)
            {
                Box(root.transform, $"BrickPallet_{i}", new Vector3(231.5f + i * 2.1f, y + 0.55f, 224.5f), new Vector3(1.5f, 1.1f, 1.1f), brick, true);
            }
            Box(root.transform, "TimberStack_Hero", new Vector3(232.0f, y + 0.35f, 241.0f), new Vector3(4.2f, 0.7f, 1.4f), bambooPole, true);
            Box(root.transform, "TinSiteFence", new Vector3(238.5f, y + 1.0f, 240.0f), new Vector3(0.10f, 2.0f, 11.5f), tinRoof, true);
            Box(root.transform, "TinSiteFenceE", new Vector3(262.0f, y + 1.0f, 238.0f), new Vector3(0.10f, 2.0f, 10.0f), tinRoof, true);
            for (int fz = -5; fz <= 5; fz += 2)
            {
                Box(root.transform, "TinFencePostW", new Vector3(238.56f, y + 1.02f, 240.0f + fz), new Vector3(0.14f, 2.1f, 0.12f), steel, false);
                Box(root.transform, "TinFencePostE", new Vector3(261.94f, y + 1.02f, 238.0f + fz * 0.85f), new Vector3(0.14f, 2.1f, 0.12f), steel, false);
            }
            Box(root.transform, "TinFenceRailW", new Vector3(238.58f, y + 1.85f, 240.0f), new Vector3(0.08f, 0.10f, 11.5f), steel, false);
            Box(root.transform, "TinFenceRailE", new Vector3(261.92f, y + 1.85f, 238.0f), new Vector3(0.08f, 0.10f, 10.0f), steel, false);

            // Also place distant construction site wings back at PG-D (x=198, z=336) for neighbourhood skyline continuity
            BuildDetailedRccBuilding(root.transform, new Vector3(198f, y, 336f), 22f, 14f, 3, concrete, brick, plaster, rebar, bambooPole, steel);
            BuildDetailedRccBuilding(root.transform, new Vector3(282f, y, 290f), 16f, 12f, 2, concrete, brick, plaster, rebar, bambooPole, steel);
        }

        private static void BuildDetailedRccBuilding(
            Transform parent, Vector3 origin, float width, float depth, int floors,
            Material concrete, Material brick, Material plaster, Material rebar, Material bamboo, Material steel)
        {
            var g = new GameObject($"BangladeshiRCC_{floors}F");
            g.transform.SetParent(parent, false);
            g.transform.position = origin;
            const float fh = 3.55f;

            // Concrete foundation plinth
            Box(g.transform, "Plinth", new Vector3(0f, 0.25f, 0f), new Vector3(width + 1.2f, 0.50f, depth + 1.2f), concrete, true);

            // RCC column grid + tie beams + starter roof rebar
            int colsX = Mathf.Max(2, Mathf.RoundToInt(width / 5.0f));
            for (int iz = 0; iz <= 2; iz++)
            {
                for (int ix = 0; ix <= colsX; ix++)
                {
                    float lx = -width * 0.5f + ix * (width / colsX);
                    float lz = -depth * 0.5f + iz * (depth / 2f);
                    float h = floors * fh;
                    Box(g.transform, "Col", new Vector3(lx, 0.5f + h * 0.5f, lz), new Vector3(0.46f, h, 0.46f), concrete, true);
                    Box(g.transform, "RebarCluster", new Vector3(lx, 0.5f + h + 0.55f, lz), new Vector3(0.20f, 1.1f, 0.20f), rebar, false);
                }
            }

            // Floor slabs, projecting balconies, brick infill with real recessed window openings & lintels
            for (int f = 0; f <= floors; f++)
            {
                float fy = 0.5f + f * fh;
                Box(g.transform, $"Slab_{f}", new Vector3(0f, fy + 0.14f, 0f), new Vector3(width + 1.0f, 0.28f, depth + 1.0f), concrete, true);
                if (f >= 1 && f < floors)
                {
                    // Projecting front balcony facing boulevard + brick parapet & concrete coping
                    float balZ = -depth * 0.5f - 1.1f;
                    Box(g.transform, $"BalconySlab_{f}", new Vector3(0f, fy + 0.12f, balZ), new Vector3(width * 0.56f, 0.22f, 2.0f), concrete, true);
                    Box(g.transform, $"BalconyRail_{f}", new Vector3(0f, fy + 0.72f, balZ - 0.9f), new Vector3(width * 0.56f, 1.0f, 0.18f), (f % 2 == 1) ? plaster : brick, true);
                    Box(g.transform, $"BalconyCap_{f}", new Vector3(0f, fy + 1.25f, balZ - 0.9f), new Vector3(width * 0.58f, 0.10f, 0.26f), concrete, false);
                }

                if (f < floors)
                {
                    // Back & side brick infill walls with drop beams
                    Box(g.transform, $"BackBrick_{f}", new Vector3(0f, fy + fh * 0.5f, depth * 0.5f - 0.15f), new Vector3(width - 0.4f, fh - 0.28f, 0.26f), (f == 0 ? plaster : brick), true);
                    Box(g.transform, $"SideL_{f}", new Vector3(-width * 0.5f + 0.15f, fy + fh * 0.5f, 0f), new Vector3(0.26f, fh - 0.28f, depth - 0.4f), brick, true);
                    Box(g.transform, $"SideR_{f}", new Vector3(width * 0.5f - 0.15f, fy + fh * 0.5f, 0f), new Vector3(0.26f, fh - 0.28f, depth - 0.4f), (f == 0 ? brick : plaster), true);

                    // Front wall piers creating real window & doorway recesses + concrete lintels/sills
                    float frontZ = -depth * 0.5f + 0.16f;
                    Box(g.transform, $"FrontSpandrelBot_{f}", new Vector3(0f, fy + 0.60f, frontZ), new Vector3(width - 0.5f, 0.96f, 0.24f), brick, true);
                    Box(g.transform, $"FrontLintel_{f}", new Vector3(0f, fy + 2.75f, frontZ), new Vector3(width - 0.5f, 0.42f, 0.30f), concrete, false);
                    for (int p = 0; p < colsX; p++)
                    {
                        float px = -width * 0.5f + (p + 0.5f) * (width / colsX);
                        Box(g.transform, $"Pier_{f}_{p}", new Vector3(px - 1.55f, fy + 1.85f, frontZ), new Vector3(1.1f, 1.55f, 0.24f), brick, true);
                        // Recessed dark interior backing behind window bay
                        Box(g.transform, $"WinShade_{f}_{p}", new Vector3(px, fy + 1.85f, frontZ + 0.24f), new Vector3(1.9f, 1.55f, 0.08f), steel, false);
                    }
                    // Top concrete sun-shade (chajja) over windows — quintessential Bangladeshi architecture!
                    Box(g.transform, $"Chajja_{f}", new Vector3(0f, fy + 2.78f, frontZ - 0.48f), new Vector3(width + 0.2f, 0.10f, 0.85f), concrete, false);
                }
            }

            // Classic Bangladeshi bamboo scaffolding poles on front-left facade
            for (int i = 0; i < 4; i++)
            {
                float sx = -width * 0.45f + i * 2.2f;
                Box(g.transform, "BambooScaffV", new Vector3(sx, 0.5f + floors * fh * 0.45f, -depth * 0.5f - 1.5f), new Vector3(0.09f, floors * fh * 0.9f, 0.09f), bamboo, false);
            }
            for (int f = 1; f < floors; f++)
            {
                Box(g.transform, "BambooScaffH", new Vector3(-width * 0.45f + 3.3f, 0.5f + f * fh, -depth * 0.5f - 1.5f), new Vector3(7.0f, 0.08f, 0.08f), bamboo, false);
            }

            // Rooftop concrete water-tank pedestal & cylindrical overhead tank (iconic Dhaka rooftop silhouette!)
            float roofY = 0.5f + floors * fh + 0.28f;
            Box(g.transform, "TankPlinth", new Vector3(width * 0.22f, roofY + 0.8f, depth * 0.16f), new Vector3(2.8f, 1.6f, 2.8f), concrete, false);
            var tank = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            tank.name = "OverheadWaterTank";
            tank.layer = EnvLayer;
            tank.transform.SetParent(g.transform, false);
            tank.transform.localPosition = new Vector3(width * 0.22f, roofY + 2.5f, depth * 0.16f);
            tank.transform.localScale = new Vector3(1.9f, 1.1f, 1.9f);
            tank.GetComponent<Renderer>().sharedMaterial = steel;
            UnityEngine.Object.DestroyImmediate(tank.GetComponent<Collider>());
        }

        private static void BuildCompoundWall(Transform parent, Vector3 start, Vector3 end, Material concrete, Material brick, Material plaster)
        {
            Vector3 diff = end - start;
            float len = diff.magnitude;
            Vector3 mid = (start + end) * 0.5f;
            float yaw = Mathf.Atan2(diff.x, diff.z) * Mathf.Rad2Deg;
            var g = new GameObject("CompoundWall");
            g.transform.SetParent(parent, false);
            g.transform.position = mid;
            g.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            Box(g.transform, "Base", new Vector3(0f, 0.22f, 0f), new Vector3(0.42f, 0.44f, len), concrete, true);
            Box(g.transform, "BrickSpan", new Vector3(0f, 1.35f, 0f), new Vector3(0.28f, 1.85f, len), brick, true);
            Box(g.transform, "Coping", new Vector3(0f, 2.34f, 0f), new Vector3(0.44f, 0.14f, len + 0.3f), plaster, false);
            int piers = Mathf.Max(2, Mathf.RoundToInt(len / 5.5f));
            for (int i = 0; i <= piers; i++)
            {
                float lz = -len * 0.5f + i * (len / piers);
                Box(g.transform, "Pier", new Vector3(0f, 1.35f, lz), new Vector3(0.52f, 2.70f, 0.52f), plaster, true);
            }
        }

        private static void PlaceBarrier(Transform parent, GameObject prefab, Vector3 pos, float yawDeg, Material mat)
        {
            if (prefab == null) return;
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            go.transform.position = pos;
            go.transform.rotation = Quaternion.Euler(0f, yawDeg, 0f);
            foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
            {
                r.sharedMaterial = mat;
                r.gameObject.layer = EnvLayer;
                if (r.GetComponent<Collider>() == null) r.gameObject.AddComponent<BoxCollider>();
            }
        }

        private static void BuildRealisticVegetation(
            Transform parent, Terrain terrain,
            GameObject pfBanyan, GameObject pfKapok, GameObject pfBanana,
            GameObject pfBambooBig, GameObject pfBambooMid,
            GameObject pfGrass, GameObject pfShrub,
            GameObject pfRock1, GameObject pfRock2,
            Material matGrass, Material matShrub)
        {
            var root = new GameObject("Zone_PG_C_RealisticVegetation");
            root.transform.SetParent(parent, false);
            var rng = new System.Random(Seed + 77);

            bool ClearOfRoadsAndBuildings(float x, float z)
            {
                if (Mathf.Abs(x - 250f) < 9.4f && z >= 60f && z <= 318f) return false; // N-S boulevard
                if (Mathf.Abs(z - 165f) < 8.8f && x >= 155f && x <= 345f) return false; // E-W crossroad
                if (x > 208f && x < 234f && z > 228f && z < 248f) return false; // Hero 3F RCC
                if (x > 266f && x < 286f && z > 221f && z < 239f) return false; // East 2F RCC
                if (x > 224f && x < 237f && z > 212f && z < 224f) return false; // Watchman shed
                if (x > 264f && x < 276f && z > 200f && z < 212f) return false; // Shopfront
                if (x > 184f && x < 212f && z > 326f && z < 346f) return false; // Distant 3F RCC
                if (x > 272f && x < 292f && z > 282f && z < 298f) return false; // North 2F wing
                return true;
            }

            // 1. Multi-species organic groves wrapping BOTH sides of the corridor (no isolated lone domes!)
            Vector2[] groveAnchors =
            {
                new Vector2(226f, 184f), new Vector2(276f, 192f), new Vector2(204f, 206f), new Vector2(292f, 212f),
                new Vector2(224f, 264f), new Vector2(288f, 258f), new Vector2(202f, 262f), new Vector2(304f, 244f),
                new Vector2(222f, 146f), new Vector2(280f, 144f), new Vector2(182f, 218f), new Vector2(316f, 206f),
                new Vector2(186f, 286f), new Vector2(312f, 288f), new Vector2(218f, 306f), new Vector2(278f, 316f),
                // Continuous distant horizon treeline framing the boulevard vista (no empty brown horizon!)
                new Vector2(150f, 345f), new Vector2(180f, 365f), new Vector2(215f, 368f), new Vector2(246f, 362f),
                new Vector2(268f, 368f), new Vector2(298f, 358f), new Vector2(330f, 348f), new Vector2(358f, 325f),
                new Vector2(125f, 300f), new Vector2(342f, 275f), new Vector2(152f, 188f), new Vector2(338f, 185f),
            };
            for (int g = 0; g < groveAnchors.Length; g++)
            {
                Vector2 c = groveAnchors[g];
                // Mix Banyan + Kapok + Bamboo + Banana in overlapping irregular clusters
                if (g % 2 == 0)
                    PlaceTreeTilted(root.transform, pfBanyan, terrain, c.x, c.y, 0.85f + (float)rng.NextDouble() * 0.48f, (float)rng.NextDouble() * 360f, (float)(rng.NextDouble() - 0.5) * 4f);
                else
                    PlaceTreeTilted(root.transform, pfKapok, terrain, c.x, c.y, 0.90f + (float)rng.NextDouble() * 0.48f, (float)rng.NextDouble() * 360f, (float)(rng.NextDouble() - 0.5) * 4f);

                // Companion taller Kapok/Banyan offsetting silhouette into layered canopy
                float ox = (float)(rng.NextDouble() - 0.5) * 14f;
                float oz = (float)(rng.NextDouble() - 0.5) * 14f;
                if (ClearOfRoadsAndBuildings(c.x + ox, c.y + oz))
                    PlaceTreeTilted(root.transform, (g % 2 == 0) ? pfKapok : pfBanyan, terrain, c.x + ox, c.y + oz, 0.78f + (float)rng.NextDouble() * 0.45f, (float)rng.NextDouble() * 360f, (float)(rng.NextDouble() - 0.5) * 4f);

                // Bamboo thicket beside each grove
                for (int b = 0; b < 2; b++)
                {
                    float bx = c.x + (float)(rng.NextDouble() - 0.5) * 16f;
                    float bz = c.y + (float)(rng.NextDouble() - 0.5) * 16f;
                    if (ClearOfRoadsAndBuildings(bx, bz))
                        PlaceTree(root.transform, (b == 0) ? pfBambooBig : pfBambooMid, terrain, bx, bz, 0.85f + (float)rng.NextDouble() * 0.35f, (float)rng.NextDouble() * 360f);
                }
            }

            // 2. Lush Banana plant clumps (কলাগাছ) hugging yards, compound walls & ditches (clear of Sign_Zones!)
            Vector2[] bananaSpots =
            {
                new Vector2(233.5f, 195f), new Vector2(234.5f, 199f), new Vector2(232.0f, 203f),
                new Vector2(262.5f, 197f), new Vector2(265.0f, 200f), new Vector2(263.5f, 214f),
                new Vector2(234f, 224f), new Vector2(232.5f, 228f), new Vector2(266.5f, 217f),
                new Vector2(268f, 244f), new Vector2(266f, 248f), new Vector2(232f, 252f),
                new Vector2(235f, 257f), new Vector2(264f, 258f), new Vector2(267f, 262f),
                new Vector2(233f, 274f), new Vector2(236f, 278f), new Vector2(264f, 282f),
                new Vector2(230f, 178f), new Vector2(272f, 178f), new Vector2(228f, 192f),
                new Vector2(274f, 190f),
            };
            for (int i = 0; i < bananaSpots.Length; i++)
            {
                float sc = 0.72f + (float)rng.NextDouble() * 0.50f;
                PlaceTree(root.transform, pfBanana, terrain, bananaSpots[i].x, bananaSpots[i].y, sc, (float)rng.NextDouble() * 360f);
                if (i % 2 == 0)
                    PlaceTree(root.transform, pfBanana, terrain, bananaSpots[i].x + 1.8f, bananaSpots[i].y + 1.4f, sc * 0.72f, (float)rng.NextDouble() * 360f);
            }

            // 3. Irregular layered Shrub02 hedgerows & underbrush (180 instances!)
            if (pfShrub != null)
            {
                for (int i = 0; i < 180; i++)
                {
                    Vector2 anchor = groveAnchors[i % groveAnchors.Length];
                    float x = (i < 110)
                        ? 250f + ((i % 2 == 0) ? -1f : 1f) * (8.8f + (float)rng.NextDouble() * 38f)
                        : anchor.x + (float)(rng.NextDouble() - 0.5) * 20f;
                    float z = (i < 110)
                        ? 135f + (float)rng.NextDouble() * 195f
                        : anchor.y + (float)(rng.NextDouble() - 0.5) * 20f;
                    if (!ClearOfRoadsAndBuildings(x, z)) continue;
                    float sc = 0.85f + (float)rng.NextDouble() * 1.45f;
                    PlaceRawModel(root.transform, pfShrub, terrain, x, z, sc, (float)rng.NextDouble() * 360f, matShrub, castShadows: true);
                }
            }

            // 4. Dense clustered 3D GrassMedium02 patches (~1150 tufts, lush roadside verges + irregular drifts!)
            if (pfGrass != null)
            {
                for (int p = 0; p < 62; p++)
                {
                    float side = (p % 2 == 0) ? -1f : 1f;
                    float px = (p < 20)
                        ? 250f + side * (9.2f + (float)rng.NextDouble() * 8.0f) // Extra crisp immediate boulevard verge grass!
                        : 250f + side * (8.8f + Mathf.Pow((float)rng.NextDouble(), 1.3f) * 52f);
                    float pz = 132f + (float)rng.NextDouble() * 205f;
                    int count = 13 + rng.Next(10);
                    for (int k = 0; k < count; k++)
                    {
                        float x = px + (float)(rng.NextDouble() - 0.5) * 10f;
                        float z = pz + (float)(rng.NextDouble() - 0.5) * 10f;
                        if (!ClearOfRoadsAndBuildings(x, z)) continue;
                        float sc = 2.6f + (float)rng.NextDouble() * 2.4f;
                        PlaceRawModel(root.transform, pfGrass, terrain, x, z, sc, (float)rng.NextDouble() * 360f, matGrass, castShadows: false);
                    }
                }
            }

            // 5. PG-B Uneven slope zone framing (keeps slope driving lane wide open while eliminating barren clay look)
            Vector2[] slopeTrees =
            {
                new Vector2(96f, 224f), new Vector2(106f, 258f), new Vector2(140f, 210f),
                new Vector2(148f, 266f), new Vector2(118f, 194f), new Vector2(88f, 250f),
            };
            for (int i = 0; i < slopeTrees.Length; i++)
            {
                PlaceTreeTilted(root.transform, (i % 2 == 0) ? pfBanyan : pfKapok, terrain, slopeTrees[i].x, slopeTrees[i].y, 0.92f + (float)rng.NextDouble() * 0.35f, (float)rng.NextDouble() * 360f, (float)(rng.NextDouble() - 0.5) * 4f);
            }
            if (pfShrub != null)
            {
                for (int i = 0; i < 42; i++)
                {
                    float x = 84f + (float)rng.NextDouble() * 88f;
                    float z = 188f + (float)rng.NextDouble() * 94f;
                    if (Mathf.Abs(z - 240f) < 6.5f && x > 118f && x < 142f) continue; // Keep slope test lane clear
                    PlaceRawModel(root.transform, pfShrub, terrain, x, z, 0.9f + (float)rng.NextDouble() * 1.4f, (float)rng.NextDouble() * 360f, matShrub, castShadows: true);
                }
            }
            if (pfGrass != null)
            {
                for (int i = 0; i < 160; i++)
                {
                    float x = 86f + (float)rng.NextDouble() * 86f;
                    float z = 190f + (float)rng.NextDouble() * 90f;
                    PlaceRawModel(root.transform, pfGrass, terrain, x, z, 2.5f + (float)rng.NextDouble() * 2.2f, (float)rng.NextDouble() * 360f, matGrass, castShadows: false);
                }
            }

            // 6. Natural rocks & boulders nestled into grass/shrub clusters & hillside
            for (int i = 0; i < 36; i++)
            {
                float x, z;
                if (i < 28)
                {
                    float side = (i % 2 == 0) ? -1f : 1f;
                    x = 250f + side * (9.2f + (float)rng.NextDouble() * 32f);
                    z = 148f + (float)rng.NextDouble() * 160f;
                    if (!ClearOfRoadsAndBuildings(x, z)) continue;
                }
                else
                {
                    x = 92f + (float)rng.NextDouble() * 68f;
                    z = 205f + (float)rng.NextDouble() * 65f;
                    if (Mathf.Abs(z - 240f) < 7.0f && x > 116f && x < 145f) continue;
                }
                PlaceTree(root.transform, (i % 2 == 0) ? pfRock1 : pfRock2, terrain, x, z, 0.55f + (float)rng.NextDouble() * 0.55f, (float)rng.NextDouble() * 360f);
            }

            // 7. CP4 Extended Proving-Ground Continuity: PG-C dirt track, South approach, and outer horizon perimeter ring!
            Vector2[] extGroves =
            {
                // East PG-C laterite dirt track framing (keeps curved track clear)
                new Vector2(342f, 136f), new Vector2(398f, 138f), new Vector2(336f, 206f), new Vector2(406f, 210f),
                new Vector2(342f, 266f), new Vector2(412f, 268f), new Vector2(344f, 326f), new Vector2(418f, 336f),
                // South entrance approach (z=72..130)
                new Vector2(218f, 96f), new Vector2(282f, 96f), new Vector2(186f, 108f), new Vector2(314f, 108f),
                // Distant outer perimeter ring framing entire 500x500 m proving ground
                new Vector2(72f, 392f), new Vector2(128f, 412f), new Vector2(186f, 418f), new Vector2(246f, 424f),
                new Vector2(306f, 420f), new Vector2(368f, 412f), new Vector2(426f, 392f),
                new Vector2(56f, 152f), new Vector2(54f, 224f), new Vector2(58f, 304f),
                new Vector2(442f, 158f), new Vector2(444f, 238f), new Vector2(440f, 318f),
                new Vector2(126f, 74f), new Vector2(376f, 74f),
            };
            for (int i = 0; i < extGroves.Length; i++)
            {
                Vector2 c = extGroves[i];
                PlaceTreeTilted(root.transform, (i % 2 == 0) ? pfBanyan : pfKapok, terrain, c.x, c.y, 1.02f + (float)rng.NextDouble() * 0.55f, (float)rng.NextDouble() * 360f, (float)(rng.NextDouble() - 0.5) * 4f);
                float bx = c.x + (float)(rng.NextDouble() - 0.5) * 18f;
                float bz = c.y + (float)(rng.NextDouble() - 0.5) * 18f;
                if (ClearOfRoadsAndBuildings(bx, bz))
                    PlaceTree(root.transform, (i % 2 == 0) ? pfBambooBig : pfBambooMid, terrain, bx, bz, 0.90f + (float)rng.NextDouble() * 0.35f, (float)rng.NextDouble() * 360f);
            }
            if (pfShrub != null)
            {
                for (int i = 0; i < 64; i++)
                {
                    Vector2 c = extGroves[i % extGroves.Length];
                    float x = c.x + (float)(rng.NextDouble() - 0.5) * 26f;
                    float z = c.y + (float)(rng.NextDouble() - 0.5) * 26f;
                    if (!ClearOfRoadsAndBuildings(x, z)) continue;
                    PlaceRawModel(root.transform, pfShrub, terrain, x, z, 1.05f + (float)rng.NextDouble() * 1.45f, (float)rng.NextDouble() * 360f, matShrub, castShadows: false);
                }
            }
            if (pfGrass != null)
            {
                // Lush verge patches along east PG-C dirt track turnoff & north approach
                for (int i = 0; i < 220; i++)
                {
                    float x = i < 120 ? (268f + (float)rng.NextDouble() * 135f) : (205f + (float)rng.NextDouble() * 120f);
                    float z = i < 120 ? (150f + (float)rng.NextDouble() * 190f) : (315f + (float)rng.NextDouble() * 88f);
                    if (Mathf.Abs(z - 165f) < 9f && x < 345f) continue;
                    if (!ClearOfRoadsAndBuildings(x, z)) continue;
                    PlaceRawModel(root.transform, pfGrass, terrain, x, z, 2.7f + (float)rng.NextDouble() * 2.2f, (float)rng.NextDouble() * 360f, matGrass, castShadows: false);
                }
            }
        }

        private static void PlaceTreeTilted(Transform parent, GameObject prefab, Terrain terrain, float x, float z, float scale, float yawDeg, float tiltDeg)
        {
            if (prefab == null) return;
            float y = terrain.SampleHeight(new Vector3(x, 0f, z)) + terrain.transform.position.y;
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            go.transform.position = new Vector3(x, y - 0.14f, z);
            go.transform.rotation = Quaternion.Euler(tiltDeg, yawDeg, tiltDeg * 0.6f);
            go.transform.localScale = Vector3.one * scale;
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
                Vector3 mid = (prev + next) * 0.5f;
                Vector3 d = next - prev;
                var seg = GameObject.CreatePrimitive(PrimitiveType.Cube);
                seg.name = "PowerWire";
                seg.transform.SetParent(parent, false);
                seg.transform.position = mid;
                seg.transform.rotation = Quaternion.LookRotation(d.normalized, Vector3.up);
                seg.transform.localScale = new Vector3(0.035f, 0.035f, d.magnitude + 0.04f);
                seg.GetComponent<Renderer>().sharedMaterial = mat;
                UnityEngine.Object.DestroyImmediate(seg.GetComponent<Collider>());
                prev = next;
            }
        }

        private static void PlaceHeroCombatTargets(Terrain terrain, Material concreteMat, Material steelMat)
        {
            // CP4: Replace primitive orange rectangular targets in Purbachal presentation gameplay with
            // stationary vehicle-shaped training targets reusing the existing AbramsTankVisual prefab.
            // Keeps exact TrainingTargetPractice IDs, HP, layer 10 colliders, hit-flash, neutralized state,
            // and leaves CombatTest.unity engineering sandbox fixtures completely untouched.
            GameObject abramsVisualPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/IronFrontier/Prefabs/AbramsTankVisual.prefab");
            Material stripeMat = CreateUrpSolid("Mat_TargetTank_Stripe", new Color(0.76f, 0.22f, 0.16f), 0.24f, 0.15f);

            var poses = new (string name, float x, float z, float yawDeg)[]
            {
                ("PG_Target_01_40m", 247.6f, 274f, 168f),
                ("PG_Target_02_75m", 253.2f, 294f, 192f),
                ("PG_Target_03_110m", 246.5f, 314f, 175f),
                ("PG_Target_04_145m", 255.0f, 336f, 186f),
                ("ImpactFixture_ConcreteBlock", 240.0f, 266f, 0f),
                ("ImpactFixture_SteelPlate", 261.2f, 262f, 0f),
            };
            foreach (var p in poses)
            {
                var go = GameObject.Find(p.name);
                if (go == null) continue;
                float y = terrain.SampleHeight(new Vector3(p.x, 0f, p.z)) + terrain.transform.position.y;
                if (p.name.StartsWith("ImpactFixture"))
                {
                    go.transform.position = new Vector3(p.x, y + 1.5f, p.z);
                    if (p.name == "ImpactFixture_ConcreteBlock") go.GetComponent<Renderer>().sharedMaterial = concreteMat;
                    if (p.name == "ImpactFixture_SteelPlate") go.GetComponent<Renderer>().sharedMaterial = steelMat;
                    continue;
                }

                go.transform.position = new Vector3(p.x, y, p.z);
                go.transform.rotation = Quaternion.Euler(0f, p.yawDeg, 0f);

                // Remove primitive stand & orange panel completely on presentation proving-ground instances
                Transform oldStand = go.transform.Find("Stand");
                Transform oldPanel = go.transform.Find("Panel");
                if (oldStand != null) UnityEngine.Object.DestroyImmediate(oldStand.gameObject);
                if (oldPanel != null) UnityEngine.Object.DestroyImmediate(oldPanel.gameObject);
                Transform oldVisual = go.transform.Find("TargetTankVisual");
                if (oldVisual != null) UnityEngine.Object.DestroyImmediate(oldVisual.gameObject);
                Transform oldHitbox = go.transform.Find("TargetTankHitbox");
                if (oldHitbox != null) UnityEngine.Object.DestroyImmediate(oldHitbox.gameObject);

                if (abramsVisualPrefab == null) continue;

                var tankVis = (GameObject)PrefabUtility.InstantiatePrefab(abramsVisualPrefab, go.transform);
                tankVis.name = "TargetTankVisual";
                PrefabUtility.UnpackPrefabInstance(tankVis, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                tankVis.transform.localPosition = Vector3.zero;
                tankVis.transform.localRotation = Quaternion.identity;

                // Strip ALL runtime scripts, audio, particles, and loose colliders (zero wasted voices/particles/AI!)
                foreach (var mb in tankVis.GetComponentsInChildren<MonoBehaviour>(true)) UnityEngine.Object.DestroyImmediate(mb);
                foreach (var a in tankVis.GetComponentsInChildren<AudioSource>(true)) UnityEngine.Object.DestroyImmediate(a);
                foreach (var al in tankVis.GetComponentsInChildren<AudioListener>(true)) UnityEngine.Object.DestroyImmediate(al);
                foreach (var ps in tankVis.GetComponentsInChildren<ParticleSystem>(true)) UnityEngine.Object.DestroyImmediate(ps.gameObject);
                foreach (var c in tankVis.GetComponentsInChildren<Collider>(true)) UnityEngine.Object.DestroyImmediate(c);

                // Subtle red-oxide practice tank stripe so target reads clearly against tactical backdrop
                Renderer primaryHull = null;
                foreach (var r in tankVis.GetComponentsInChildren<Renderer>(true))
                {
                    r.gameObject.layer = 10; // Targets layer
                    if (r.name.Contains("PeerStripe"))
                    {
                        r.sharedMaterial = stripeMat;
                    }
                    else if (primaryHull == null && r.name.Contains("Hull") && r.name.Contains("LOD0"))
                    {
                        primaryHull = r;
                    }
                }
                if (primaryHull == null) primaryHull = tankVis.GetComponentInChildren<Renderer>(true);

                // Single clean authoritative target collider on layer 10 (Targets) matching Abrams hull envelope
                var hb = new GameObject("TargetTankHitbox");
                hb.layer = 10;
                hb.transform.SetParent(go.transform, false);
                hb.transform.localPosition = Vector3.zero;
                var box = hb.AddComponent<BoxCollider>();
                box.center = new Vector3(0f, 1.35f, 0f);
                box.size = new Vector3(3.6f, 2.5f, 6.2f);

                // Rebind TrainingTargetPractice renderer so damage darkening & hit-flash drive the tank hull!
                var tp = go.GetComponent<TrainingTargetPractice>();
                if (tp != null && primaryHull != null)
                {
                    var so = new SerializedObject(tp);
                    so.FindProperty("targetRenderer").objectReferenceValue = primaryHull;
                    so.FindProperty("idleColor").colorValue = new Color(0.58f, 0.62f, 0.54f, 1f);
                    so.FindProperty("neutralizedColor").colorValue = new Color(0.18f, 0.17f, 0.16f, 1f);
                    so.FindProperty("neutralizedTiltDeg").floatValue = 0f; // Tank stays grounded on tracks when neutralized!
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
            }
        }

        private static GameObject BuildLodTreePrefab(string prefabName, string lod0Path, string lod1Path, Material mat, float lod0Screen, float lod1Screen)
        {
            string outPath = $"{PrefabDir}/{prefabName}.prefab";
            var lod0Src = AssetDatabase.LoadAssetAtPath<GameObject>(lod0Path);
            var lod1Src = AssetDatabase.LoadAssetAtPath<GameObject>(lod1Path);
            if (lod0Src == null) return null;

            var root = new GameObject(prefabName);
            var g0 = (GameObject)PrefabUtility.InstantiatePrefab(lod0Src, root.transform);
            g0.name = "LOD0";
            foreach (Renderer r in g0.GetComponentsInChildren<Renderer>(true)) { r.sharedMaterial = mat; r.gameObject.layer = EnvLayer; }

            var lods = new List<LOD> { new LOD(lod0Screen, g0.GetComponentsInChildren<Renderer>(true)) };
            if (lod1Src != null)
            {
                var g1 = (GameObject)PrefabUtility.InstantiatePrefab(lod1Src, root.transform);
                g1.name = "LOD1";
                foreach (Renderer r in g1.GetComponentsInChildren<Renderer>(true)) { r.sharedMaterial = mat; r.gameObject.layer = EnvLayer; }
                lods.Add(new LOD(lod1Screen, g1.GetComponentsInChildren<Renderer>(true)));
            }
            var lg = root.AddComponent<LODGroup>();
            lg.SetLODs(lods.ToArray());
            lg.RecalculateBounds();

            var saved = PrefabUtility.SaveAsPrefabAsset(root, outPath);
            UnityEngine.Object.DestroyImmediate(root);
            return saved;
        }

        private static GameObject BuildBambooPrefab(string prefabName, string srcPrefabPath, Material barkMat, Material leafMat)
        {
            string outPath = $"{PrefabDir}/{prefabName}.prefab";
            var src = AssetDatabase.LoadAssetAtPath<GameObject>(srcPrefabPath);
            if (src == null) return null;

            var inst = (GameObject)PrefabUtility.InstantiatePrefab(src);
            inst.name = prefabName;
            // Remove any vendor script references cleanly (zero runtime dependency on vendor scripts!)
            foreach (Transform t in inst.GetComponentsInChildren<Transform>(true))
            {
                GameObjectUtility.RemoveMonoBehavioursWithMissingScript(t.gameObject);
            }

            var lod0List = new List<Renderer>();
            var lod1List = new List<Renderer>();
            foreach (Renderer r in inst.GetComponentsInChildren<Renderer>(true))
            {
                string nm = r.name.ToLowerInvariant();
                // Disable legacy BroccoTree/SpeedTree billboard, LOD_2, and LOD_3 cross-card slabs!
                if (nm.Contains("billboard") || nm.Contains("lod_2") || nm.Contains("lod2") || nm.Contains("lod_3") || nm.Contains("lod3"))
                {
                    r.gameObject.SetActive(false);
                    continue;
                }
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    mats[i] = (i == 0) ? barkMat : leafMat;
                }
                r.sharedMaterials = mats;
                r.gameObject.layer = EnvLayer;
                if (nm.Contains("lod_1") || nm.Contains("lod1")) lod1List.Add(r);
                else lod0List.Add(r);
            }
            // Proper mutually-exclusive LODGroup (LOD0 close, LOD1 medium/far, zero slab overlap!)
            var existingLg = inst.GetComponent<LODGroup>();
            if (existingLg != null) UnityEngine.Object.DestroyImmediate(existingLg);
            if (lod0List.Count > 0)
            {
                var lg = inst.AddComponent<LODGroup>();
                var lods = lod1List.Count > 0
                    ? new[] { new LOD(0.32f, lod0List.ToArray()), new LOD(0.05f, lod1List.ToArray()) }
                    : new[] { new LOD(0.05f, lod0List.ToArray()) };
                lg.SetLODs(lods);
                lg.RecalculateBounds();
            }
            var saved = PrefabUtility.SaveAsPrefabAsset(inst, outPath);
            UnityEngine.Object.DestroyImmediate(inst);
            return saved;
        }

        private static void PlaceTree(Transform parent, GameObject prefab, Terrain terrain, float x, float z, float scale, float yawDeg)
        {
            if (prefab == null) return;
            float y = terrain.SampleHeight(new Vector3(x, 0f, z)) + terrain.transform.position.y;
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            go.transform.position = new Vector3(x, y - 0.08f, z); // Slight embed prevents any floating gap on slopes
            go.transform.rotation = Quaternion.Euler(0f, yawDeg, 0f);
            go.transform.localScale = Vector3.one * scale;
        }

        private static void PlaceRawModel(Transform parent, GameObject prefab, Terrain terrain, float x, float z, float scale, float yawDeg, Material mat, bool castShadows)
        {
            float y = terrain.SampleHeight(new Vector3(x, 0f, z)) + terrain.transform.position.y;
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            go.transform.position = new Vector3(x, y - 0.03f, z);
            go.transform.rotation = Quaternion.Euler(0f, yawDeg, 0f);
            go.transform.localScale = Vector3.one * scale;
            foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
            {
                r.sharedMaterial = mat;
                r.shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            }
        }

        private static GameObject Box(Transform parent, string name, Vector3 pos, Vector3 scale, Material mat, bool withCollider)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.layer = EnvLayer;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = mat;
            if (!withCollider) UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
            return go;
        }

        private static Material CreateUrpLit(string name, string diffPath, string norPath, string msPath, Color tint, float smoothFallback, Vector2 tiling, float norScale)
        {
            string path = $"{MatDir}/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            Shader sh = Shader.Find("Universal Render Pipeline/Lit");
            if (mat == null) { mat = new Material(sh); AssetDatabase.CreateAsset(mat, path); }
            mat.shader = sh;
            mat.enableInstancing = true;
            var diff = AssetDatabase.LoadAssetAtPath<Texture2D>(diffPath);
            var nor = AssetDatabase.LoadAssetAtPath<Texture2D>(norPath);
            var ms = string.IsNullOrEmpty(msPath) ? null : AssetDatabase.LoadAssetAtPath<Texture2D>(msPath);
            mat.SetColor("_BaseColor", tint);
            if (diff != null) { mat.SetTexture("_BaseMap", diff); mat.SetTextureScale("_BaseMap", tiling); }
            if (nor != null) { mat.SetTexture("_BumpMap", nor); mat.SetTextureScale("_BumpMap", tiling); mat.SetFloat("_BumpScale", norScale); mat.EnableKeyword("_NORMALMAP"); }
            if (ms != null) { mat.SetTexture("_MetallicGlossMap", ms); mat.SetTextureScale("_MetallicGlossMap", tiling); mat.SetFloat("_Smoothness", smoothFallback); mat.EnableKeyword("_METALLICSPECGLOSSMAP"); }
            else { mat.SetFloat("_Smoothness", smoothFallback); mat.SetFloat("_Metallic", 0f); }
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
            if (nor != null) { mat.SetTexture("_BumpMap", nor); mat.SetFloat("_BumpScale", 0.7f); mat.EnableKeyword("_NORMALMAP"); }
            mat.SetFloat("_AlphaClip", 1f);
            mat.SetFloat("_Cutoff", cutoff);
            mat.SetFloat("_Cull", 0f); // Double-sided foliage!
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

        private static void RemoveObjectIfExists(string name)
        {
            var go = GameObject.Find(name);
            if (go != null) UnityEngine.Object.DestroyImmediate(go);
        }
    }
}
