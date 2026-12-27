using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

public static class ValidateAbramsImport
{
    private const string OutDir = "ValidationOutput";
    private const string BodyTexPrefix = "Assets/Abrams/Textures/Abrams_Body_";
    private const string TrackTexPrefix = "Assets/Abrams/Textures/Abrams_Track_";

    [MenuItem("Validation/Run Abrams Import Validation")]
    public static void Run()
    {
        Directory.CreateDirectory(OutDir);
        var log = new StringBuilder();
        var errors = new List<string>();
        var warnings = new List<string>();
        Application.logMessageReceived += (msg, stack, type) =>
        {
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
                errors.Add($"{type}: {msg}");
            else if (type == LogType.Warning)
                warnings.Add(msg);
        };

        try
        {
            // 1. Setup URP asset in Linear color space
            PlayerSettings.colorSpace = ColorSpace.Linear;
            var urpAsset = SetupUrpPipeline();
            GraphicsSettings.defaultRenderPipeline = urpAsset;
            QualitySettings.renderPipeline = urpAsset;

            // 2. Configure explicit TextureImporter settings
            var texReport = ConfigureAndInspectTextures(errors);

            // 3. Configure FBX ModelImporters (LOD0, LOD1, LOD2)
            var lodPaths = new[]
            {
                "Assets/Abrams/Models/Abrams_LOD0.fbx",
                "Assets/Abrams/Models/Abrams_LOD1.fbx",
                "Assets/Abrams/Models/Abrams_LOD2.fbx"
            };
            foreach (string lp in lodPaths)
            {
                var mi = AssetImporter.GetAtPath(lp) as ModelImporter;
                if (mi == null) { errors.Add($"Missing ModelImporter for {lp}"); continue; }
                mi.globalScale = 1.0f;
                mi.useFileScale = true;
                mi.isReadable = true;
                mi.importNormals = ModelImporterNormals.Import;
                mi.importTangents = ModelImporterTangents.CalculateMikk;
                mi.importAnimation = false;
                mi.animationType = ModelImporterAnimationType.None;
                mi.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
                mi.SaveAndReimport();
            }

            // 4. Create URP Lit materials
            Material bodyMat = CreateUrpLitMaterial("Assets/Abrams/Mat_Abrams_Body.mat", BodyTexPrefix, isTrack: false, errors);
            Material trackMat = CreateUrpLitMaterial("Assets/Abrams/Mat_Abrams_Track.mat", TrackTexPrefix, isTrack: true, errors);
            AssetDatabase.SaveAssets();

            // 5. Build clean validation scene
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            SetupLightingAndGround();

            var lod0 = InstantiateAndAssignMaterials(lodPaths[0], "Abrams_LOD0", bodyMat, trackMat, errors);
            var lod1 = InstantiateAndAssignMaterials(lodPaths[1], "Abrams_LOD1", bodyMat, trackMat, errors);
            var lod2 = InstantiateAndAssignMaterials(lodPaths[2], "Abrams_LOD2", bodyMat, trackMat, errors);
            lod1.SetActive(false);
            lod2.SetActive(false);

            // 6. Measure geometry, orientation, hierarchy, transforms, wheel & turret axes
            string json = BuildReportJson(lod0, lod1, lod2, bodyMat, trackMat, texReport, errors, warnings);
            File.WriteAllText(Path.Combine(OutDir, "unity_import_validation.json"), json);

            // 7. Render real URP screenshots
            RenderScreenshots(lod0, lod1, lod2, trackMat);

            Debug.Log($"[ValidateAbramsImport] COMPLETE. errors={errors.Count} warnings={warnings.Count}");
            if (errors.Count > 0)
            {
                foreach (string e in errors) Debug.LogError($"[ValidationError] {e}");
                if (Application.isBatchMode) EditorApplication.Exit(2);
                return;
            }
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }
        catch (Exception ex)
        {
            Debug.LogException(ex);
            File.WriteAllText(Path.Combine(OutDir, "unity_import_exception.txt"), ex.ToString());
            if (Application.isBatchMode) EditorApplication.Exit(1);
        }
    }

    private static UniversalRenderPipelineAsset SetupUrpPipeline()
    {
        Directory.CreateDirectory("Assets/Settings");
        AssetDatabase.DeleteAsset("Assets/Settings/ValidationURP.asset");
        AssetDatabase.DeleteAsset("Assets/Settings/ValidationRenderer.asset");
        var rendererData = ScriptableObject.CreateInstance<UniversalRendererData>();
        AssetDatabase.CreateAsset(rendererData, "Assets/Settings/ValidationRenderer.asset");
        var pipeline = UniversalRenderPipelineAsset.Create(rendererData);
        pipeline.supportsHDR = false;
        pipeline.msaaSampleCount = 4;
        pipeline.shadowDistance = 60f;
        pipeline.mainLightShadowmapResolution = 2048;
        AssetDatabase.CreateAsset(pipeline, "Assets/Settings/ValidationURP.asset");
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        return pipeline;
    }

    private static string ConfigureAndInspectTextures(List<string> errors)
    {
        var specs = new[]
        {
            ("Assets/Abrams/Textures/Abrams_Body_BaseColor.png", TextureImporterType.Default, true, 2048, false),
            ("Assets/Abrams/Textures/Abrams_Body_Normal.png", TextureImporterType.NormalMap, false, 2048, false),
            ("Assets/Abrams/Textures/Abrams_Body_MetallicSmoothness.png", TextureImporterType.Default, false, 2048, true),
            ("Assets/Abrams/Textures/Abrams_Track_BaseColor.png", TextureImporterType.Default, true, 512, false),
            ("Assets/Abrams/Textures/Abrams_Track_Normal.png", TextureImporterType.NormalMap, false, 512, false),
            ("Assets/Abrams/Textures/Abrams_Track_MetallicSmoothness.png", TextureImporterType.Default, false, 512, true),
        };

        var sb = new StringBuilder();
        sb.Append("[\n");
        long totalRuntimeBytes = 0;
        for (int i = 0; i < specs.Length; i++)
        {
            var (path, type, srgb, maxSize, hasAlpha) = specs[i];
            var ti = AssetImporter.GetAtPath(path) as TextureImporter;
            if (ti == null) { errors.Add($"Missing texture: {path}"); continue; }
            ti.textureType = type;
            ti.sRGBTexture = srgb;
            ti.mipmapEnabled = true;
            ti.maxTextureSize = maxSize;
            ti.alphaSource = hasAlpha ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None;
            ti.isReadable = false;
            ti.wrapMode = path.Contains("Track") ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
            ti.textureCompression = TextureImporterCompression.CompressedHQ;
            var plat = ti.GetPlatformTextureSettings("Standalone");
            plat.overridden = false;
            plat.maxTextureSize = maxSize;
            ti.SetPlatformTextureSettings(plat);
            ti.SaveAndReimport();

            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (tex == null) { errors.Add($"Failed to load Texture2D: {path}"); continue; }
            long memBytes = Profiler.GetRuntimeMemorySizeLong(tex);
            totalRuntimeBytes += memBytes;
            sb.Append($"    {{\"path\":\"{path}\",\"w\":{tex.width},\"h\":{tex.height},\"format\":\"{tex.format}\",\"srgb\":{srgb.ToString().ToLower()},\"mips\":{tex.mipmapCount},\"runtimeBytes\":{memBytes},\"runtimeMiB\":" + (memBytes / (1024.0 * 1024.0)).ToString("F3", System.Globalization.CultureInfo.InvariantCulture) + "}");
            sb.Append(i < specs.Length - 1 ? ",\n" : "\n");
        }
        sb.Append("  ]");
        Debug.Log($"[ValidateAbramsImport] Total measured Texture2D runtime memory: {totalRuntimeBytes / (1024.0 * 1024.0):F2} MiB ({totalRuntimeBytes} bytes)");
        return $"{{\"items\":{sb},\"totalMeasuredBytes\":{totalRuntimeBytes},\"totalMeasuredMiB\":" + (totalRuntimeBytes / (1024.0 * 1024.0)).ToString("F3", System.Globalization.CultureInfo.InvariantCulture) + "}";
    }

    private static Material CreateUrpLitMaterial(string matPath, string prefix, bool isTrack, List<string> errors)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) { errors.Add("URP/Lit shader not found!"); return null; }
        if (ShaderUtil.ShaderHasError(shader)) errors.Add($"URP/Lit shader has compile error!");

        var mat = new Material(shader);
        mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(prefix + "BaseColor.png"));
        mat.SetColor("_BaseColor", Color.white);
        mat.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(prefix + "Normal.png"));
        mat.SetFloat("_BumpScale", 1.0f);
        mat.EnableKeyword("_NORMALMAP");
        mat.SetTexture("_MetallicGlossMap", AssetDatabase.LoadAssetAtPath<Texture2D>(prefix + "MetallicSmoothness.png"));
        mat.SetFloat("_Metallic", 1.0f);
        // Unity URP/Lit multiplies smoothness map alpha by _Smoothness ONLY when channel is Metallic Alpha (0)
        // and _METALLICSPECGLOSSMAP keyword is enabled. Keep 1.0f so map alpha (0.25 = roughness 0.75) drives it!
        mat.SetFloat("_Smoothness", 1.0f);
        mat.SetFloat("_SmoothnessTextureChannel", 0f);
        mat.EnableKeyword("_METALLICSPECGLOSSMAP");
        mat.SetFloat("_EnvironmentReflections", 1.0f);
        if (isTrack)
        {
            mat.mainTextureScale = Vector2.one;
            mat.mainTextureOffset = Vector2.zero;
        }
        mat.enableInstancing = true;
        AssetDatabase.DeleteAsset(matPath);
        AssetDatabase.CreateAsset(mat, matPath);
        EditorUtility.SetDirty(mat);
        Debug.Log($"[ValidateAbramsImport] Material {matPath} shader={mat.shader.name} keywords=[{string.Join(",", mat.shaderKeywords)}] baseMap={mat.GetTexture("_BaseMap") != null} bump={mat.GetTexture("_BumpMap") != null} metGloss={mat.GetTexture("_MetallicGlossMap") != null}");
        return mat;
    }

    private static GameObject InstantiateAndAssignMaterials(string path, string name, Material bodyMat, Material trackMat, List<string> errors)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null) { errors.Add($"Failed to load FBX prefab: {path}"); return null; }
        var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        go.name = name;
        // Preserve prefab root's FBX-imported rotation/scale so we verify exact raw import orientation!
        go.transform.position = Vector3.zero;
        Debug.Log($"[ValidateAbramsImport] Raw imported root transform for {name}: pos={go.transform.position} rot={go.transform.eulerAngles} localRot={go.transform.localEulerAngles} scale={go.transform.localScale}");
        foreach (var r in go.GetComponentsInChildren<Renderer>(true))
        {
            if (r.name.StartsWith("Track_")) r.sharedMaterial = trackMat;
            else r.sharedMaterial = bodyMat;
            if (r.sharedMaterial == null || r.sharedMaterial.shader.name.Contains("Error"))
                errors.Add($"Error/missing material on {name}/{r.name}");
        }
        return go;
    }

    private static Bounds ComputeBounds(GameObject root, Func<Renderer, bool> filter = null)
    {
        bool any = false;
        Bounds b = default;
        foreach (var r in root.GetComponentsInChildren<Renderer>(true))
        {
            if (filter != null && !filter(r)) continue;
            if (!any) { b = r.bounds; any = true; }
            else b.Encapsulate(r.bounds);
        }
        return b;
    }

    private static int CountTris(GameObject root)
    {
        int tris = 0;
        foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh != null) tris += mf.sharedMesh.triangles.Length / 3;
        }
        return tris;
    }

    private static Transform FindDeep(Transform root, string exactPrefix)
    {
        if (root.name == exactPrefix || root.name.StartsWith(exactPrefix + "_LOD")) return root;
        foreach (Transform c in root)
        {
            var hit = FindDeep(c, exactPrefix);
            if (hit != null) return hit;
        }
        return null;
    }

    private static string Vec3Json(Vector3 v) => $"[{v.x:F4},{v.y:F4},{v.z:F4}]";

    private static string BuildReportJson(GameObject lod0, GameObject lod1, GameObject lod2, Material bodyMat, Material trackMat, string texJson, List<string> errors, List<string> warnings)
    {
        lod1.SetActive(true); lod2.SetActive(true);
        Bounds bAll = ComputeBounds(lod0);
        Bounds bHull = ComputeBounds(lod0, r => r.name == "Hull");
        Bounds bTrackL = ComputeBounds(lod0, r => r.name == "Track_L");
        Bounds bTrackR = ComputeBounds(lod0, r => r.name == "Track_R");
        Bounds bLod1 = ComputeBounds(lod1);
        Bounds bLod2 = ComputeBounds(lod2);

        Transform tp = FindDeep(lod0.transform, "TurretPivot");
        Transform bp = FindDeep(lod0.transform, "BarrelPivot");
        Transform mp = FindDeep(lod0.transform, "MuzzlePoint");
        Transform wL1 = FindDeep(lod0.transform, "RoadWheel_L_01");
        Transform wL6 = FindDeep(lod0.transform, "RoadWheel_L_06");
        Transform wR1 = FindDeep(lod0.transform, "RoadWheel_R_01");

        // Wheel spin sign test (+90 deg local X -> top vertex moves +Z forward?)
        var wMesh = wL1.GetComponent<MeshFilter>().sharedMesh;
        Vector3 topLocal = Vector3.zero;
        float bestY = -999f;
        foreach (var v in wMesh.vertices)
        {
            if (v.y > bestY) { bestY = v.y; topLocal = v; }
        }
        Vector3 topBefore = wL1.TransformPoint(topLocal);
        Quaternion origWRot = wL1.localRotation;
        wL1.localRotation = origWRot * Quaternion.Euler(90f, 0f, 0f);
        Vector3 topAfter = wL1.TransformPoint(topLocal);
        wL1.localRotation = origWRot;
        bool wheelPlusXMovesTopFwd = (topAfter.z - topBefore.z) > 0.1f;

        // Turret yaw sign test (+45 deg local Y -> muzzle moves +X right?)
        Vector3 muz0 = mp.position;
        tp.localRotation = Quaternion.Euler(0f, 45f, 0f);
        Vector3 muzYaw = mp.position;
        tp.localRotation = Quaternion.identity;
        bool turretPlusYTurnsRight = muzYaw.x > 0.5f;

        // Barrel elevation sign test (-20 deg local X -> muzzle rises +Y?)
        bp.localRotation = Quaternion.Euler(-20f, 0f, 0f);
        Vector3 muzElev = mp.position;
        bp.localRotation = Quaternion.identity;
        bool barrelNegXRaisesMuzzle = (muzElev.y - muz0.y) > 0.5f;

        // Full restricted rear-deck clearance sweep (yaw 145..215, excluding mantlet vertices!)
        var hullObj = FindDeep(lod0.transform, "Hull");
        var hullMf = hullObj.GetComponent<MeshFilter>();
        float rearDeckMaxY = 0f;
        foreach (var v in hullMf.sharedMesh.vertices)
        {
            Vector3 wp = hullObj.TransformPoint(v);
            if (wp.z < -1.2f && wp.y > rearDeckMaxY) rearDeckMaxY = wp.y;
        }
        var barrelObj = FindDeep(lod0.transform, "Barrel");
        var barrelMf = barrelObj.GetComponent<MeshFilter>();
        var tubeLocalVerts = new List<Vector3>();
        foreach (var v in barrelMf.sharedMesh.vertices)
        {
            // Keep barrel tube/evacuator/MRS vertices ahead of mantlet (local z > 0.25)
            Vector3 bpSpace = bp.InverseTransformPoint(barrelObj.TransformPoint(v));
            if (bpSpace.z > 0.25f) tubeLocalVerts.Add(v);
        }
        Bounds hullB = bHull;
        var sweepSb = new StringBuilder();
        sweepSb.Append("[\n");
        float[] testYaws = { 145f, 150f, 160f, 170f, 180f, 190f, 200f, 210f, 215f };
        float[] testElevs = { -8f, -2f, -1f, 0f, 1f, 2f };
        bool first = true;
        foreach (float y in testYaws)
        {
            foreach (float el in testElevs)
            {
                tp.localRotation = Quaternion.Euler(0f, y, 0f);
                bp.localRotation = Quaternion.Euler(-el, 0f, 0f);
                float minOverDeck = 999f;
                int vertsOverDeck = 0;
                foreach (var v in tubeLocalVerts)
                {
                    Vector3 wp = barrelObj.TransformPoint(v);
                    if (wp.x >= hullB.min.x - 0.02f && wp.x <= hullB.max.x + 0.02f &&
                        wp.z >= hullB.min.z - 0.02f && wp.z <= hullB.max.z + 0.02f)
                    {
                        vertsOverDeck++;
                        if (wp.y < minOverDeck) minOverDeck = wp.y;
                    }
                }
                float clr = vertsOverDeck > 0 ? (minOverDeck - rearDeckMaxY) : 999f;
                if (!first) sweepSb.Append(",\n");
                first = false;
                float clrVal = vertsOverDeck > 0 ? clr : 999f;
                float tubeYVal = vertsOverDeck > 0 ? minOverDeck : -1f;
                string ic = System.Globalization.CultureInfo.InvariantCulture.ToString();
                sweepSb.Append("    {\"yaw\":" + y.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + ",\"elev\":" + el.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + ",\"vertsOverDeck\":" + vertsOverDeck
                    + ",\"minTubeY\":" + tubeYVal.ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                    + ",\"clearanceM\":" + clrVal.ToString("F4", System.Globalization.CultureInfo.InvariantCulture) + "}");
            }
        }
        sweepSb.Append("\n  ]");
        tp.localRotation = Quaternion.identity;
        bp.localRotation = Quaternion.identity;

        // Check LOD pivot alignment deltas (safe null guard)
        Transform tp1 = FindDeep(lod1.transform, "TurretPivot");
        Transform tp2 = FindDeep(lod2.transform, "TurretPivot");
        float lod1PivotDelta = tp1 != null ? Vector3.Distance(tp.position, tp1.position) : -1f;
        float lod2PivotDelta = tp2 != null ? Vector3.Distance(tp.position, tp2.position) : -1f;
        if (tp1 == null) errors.Add("Missing TurretPivot in LOD1!");
        if (tp2 == null) errors.Add("Missing TurretPivot in LOD2!");

        lod1.SetActive(false); lod2.SetActive(false);

        // Orientation assertions
        bool plusZForward = mp.position.z > bHull.max.z && bHull.max.z > 3.9f;
        bool plusYUp = bAll.max.y > 4.0f && Math.Abs(bAll.min.y) < 0.01f;
        bool rightHandedLR = wL1.position.x < -1.0f && wR1.position.x > 1.0f;

        var errsJson = new StringBuilder("[");
        for (int i = 0; i < errors.Count; i++) errsJson.Append($"\"{Escape(errors[i])}\"{(i < errors.Count - 1 ? "," : "")}");
        errsJson.Append("]");
        var warnJson = new StringBuilder("[");
        for (int i = 0; i < warnings.Count; i++) warnJson.Append($"\"{Escape(warnings[i])}\"{(i < warnings.Count - 1 ? "," : "")}");
        warnJson.Append("]");

        return $@"{{
  ""unityVersion"": ""{Application.unityVersion}"",
  ""colorSpace"": ""{PlayerSettings.colorSpace}"",
  ""renderPipeline"": ""{GraphicsSettings.defaultRenderPipeline.GetType().Name}"",
  ""orientationChecks"": {{
    ""plusZForward"": {plusZForward.ToString().ToLower()},
    ""plusYUpAndGrounded"": {plusYUp.ToString().ToLower()},
    ""leftNegXRightPosX"": {rightHandedLR.ToString().ToLower()},
    ""wheelPlusXSpinsForward"": {wheelPlusXMovesTopFwd.ToString().ToLower()},
    ""turretPlusYYawsRight"": {turretPlusYTurnsRight.ToString().ToLower()},
    ""barrelNegXElevatesUp"": {barrelNegXRaisesMuzzle.ToString().ToLower()}
  }},
  ""rootTransform"": {{
    ""pos"": {Vec3Json(lod0.transform.position)},
    ""rotEuler"": {Vec3Json(lod0.transform.eulerAngles)},
    ""scale"": {Vec3Json(lod0.transform.localScale)}
  }},
  ""bounds"": {{
    ""lod0OverallMin"": {Vec3Json(bAll.min)},
    ""lod0OverallMax"": {Vec3Json(bAll.max)},
    ""lod0OverallSize"": {Vec3Json(bAll.size)},
    ""hullMin"": {Vec3Json(bHull.min)},
    ""hullMax"": {Vec3Json(bHull.max)},
    ""hullSize"": {Vec3Json(bHull.size)},
    ""trackLSize"": {Vec3Json(bTrackL.size)},
    ""trackRSize"": {Vec3Json(bTrackR.size)},
    ""lod1Size"": {Vec3Json(bLod1.size)},
    ""lod2Size"": {Vec3Json(bLod2.size)}
  }},
  ""pivotsWorld"": {{
    ""TurretPivot"": {Vec3Json(tp.position)},
    ""BarrelPivot"": {Vec3Json(bp.position)},
    ""MuzzlePoint"": {Vec3Json(mp.position)},
    ""RoadWheel_L_01"": {Vec3Json(wL1.position)},
    ""RoadWheel_L_06"": {Vec3Json(wL6.position)},
    ""RoadWheel_R_01"": {Vec3Json(wR1.position)},
    ""trackSpacingMeasuredM"": {(wR1.position.x - wL1.position.x):F4},
    ""wheelbaseMeasuredM"": {(wL1.position.z - wL6.position.z):F4},
    ""wheelMidpointZ"": {((wL1.position.z + wL6.position.z) * 0.5f):F4},
    ""lod1TurretPivotDeltaM"": {lod1PivotDelta:F5},
    ""lod2TurretPivotDeltaM"": {lod2PivotDelta:F5}
  }},
  ""triangleCounts"": {{
    ""LOD0"": {CountTris(lod0)},
    ""LOD1"": {CountTris(lod1)},
    ""LOD2"": {CountTris(lod2)}
  }},
  ""wheelSpinSample"": {{
    ""topBefore"": {Vec3Json(topBefore)},
    ""topAfterPlus90X"": {Vec3Json(topAfter)}
  }},
  ""rearDeckMaxY"": {rearDeckMaxY:F4},
  ""rearDeckSweep"": {sweepSb},
  ""materials"": {{
    ""bodyShader"": ""{bodyMat.shader.name}"",
    ""bodyHasError"": {ShaderUtil.ShaderHasError(bodyMat.shader).ToString().ToLower()},
    ""trackShader"": ""{trackMat.shader.name}"",
    ""trackHasError"": {ShaderUtil.ShaderHasError(trackMat.shader).ToString().ToLower()}
  }},
  ""textures"": {texJson},
  ""errorCount"": {errors.Count},
  ""warningCount"": {warnings.Count},
  ""errors"": {errsJson},
  ""warnings"": {warnJson}
}}";
    }

    private static void SetupLightingAndGround()
    {
        var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
        ground.name = "ValidationGround";
        ground.transform.localScale = new Vector3(10f, 1f, 10f);
        var gm = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        gm.SetColor("_BaseColor", new Color(0.24f, 0.25f, 0.27f, 1f));
        gm.SetFloat("_Smoothness", 0.15f);
        ground.GetComponent<Renderer>().sharedMaterial = gm;

        var keyGo = new GameObject("KeyLight");
        var key = keyGo.AddComponent<Light>();
        key.type = LightType.Directional;
        key.intensity = 2.0f;
        key.color = new Color(1.0f, 0.96f, 0.90f);
        key.shadows = LightShadows.Soft;
        key.shadowBias = 0.05f;
        key.shadowNormalBias = 1.2f;
        keyGo.transform.rotation = Quaternion.Euler(45f, 145f, 0f);

        var fillGo = new GameObject("FillLight");
        var fill = fillGo.AddComponent<Light>();
        fill.type = LightType.Directional;
        fill.intensity = 0.65f;
        fill.color = new Color(0.80f, 0.88f, 1.0f);
        fillGo.transform.rotation = Quaternion.Euler(35f, -35f, 0f);

        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.42f, 0.45f, 0.50f);
    }

    private static void RenderScreenshots(GameObject lod0, GameObject lod1, GameObject lod2, Material trackMat)
    {
        var camGo = new GameObject("ValidationCam");
        var cam = camGo.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.56f, 0.63f, 0.72f, 1f);
        cam.nearClipPlane = 0.1f;
        cam.farClipPlane = 200f;
        cam.fieldOfView = 42f;
        var uac = cam.GetUniversalAdditionalCameraData();
        uac.renderShadows = true;

        var rt = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32);
        var tex = new Texture2D(1280, 720, TextureFormat.RGB24, false);
        cam.targetTexture = rt;

        void Shoot(string file, Vector3 pos, Vector3 target, bool ortho = false, float orthoSize = 5f)
        {
            cam.transform.position = pos;
            cam.transform.LookAt(target, Vector3.up);
            cam.orthographic = ortho;
            cam.orthographicSize = orthoSize;
            cam.Render();
            RenderTexture.active = rt;
            tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
            tex.Apply();
            File.WriteAllBytes(Path.Combine(OutDir, file), tex.EncodeToPNG());
            RenderTexture.active = null;
        }

        Shoot("unity_01_perspective_3q.png", new Vector3(-7.8f, 3.6f, 9.5f), new Vector3(0f, 1.35f, 0.8f)); // warm shader compile
        Shoot("unity_01_perspective_3q.png", new Vector3(-7.8f, 3.6f, 9.5f), new Vector3(0f, 1.35f, 0.8f));
        Shoot("unity_02_front.png", new Vector3(0f, 2.2f, 14f), new Vector3(0f, 2.2f, 0f), ortho: true, orthoSize: 3.1f);
        Shoot("unity_03_rear.png", new Vector3(0f, 2.2f, -14f), new Vector3(0f, 2.2f, 0f), ortho: true, orthoSize: 3.1f);
        Shoot("unity_04_side_left.png", new Vector3(-16f, 2.0f, 1.0f), new Vector3(0f, 2.0f, 1.0f), ortho: true, orthoSize: 4.1f);
        Shoot("unity_05_top.png", new Vector3(0f, 18f, 0.9f), new Vector3(0f, 1.0f, 0.9f), ortho: true, orthoSize: 6.2f);
        Shoot("unity_06_closeup_wheels_track.png", new Vector3(-5.2f, 0.85f, 1.6f), new Vector3(-1.55f, 0.50f, 0.5f));

        // Rear-deck comparison: -2 deg vs +1 deg (actual rear deck faces -Z, barrel turned 180 deg!)
        Transform tp = FindDeep(lod0.transform, "TurretPivot");
        Transform bp = FindDeep(lod0.transform, "BarrelPivot");
        tp.localRotation = Quaternion.Euler(0f, 180f, 0f);
        bp.localRotation = Quaternion.Euler(2f, 0f, 0f); // -2 deg depression
        Shoot("unity_07a_rear_deck_neg2.png", new Vector3(-7.4f, 2.45f, -3.8f), new Vector3(0f, 1.72f, -2.5f));
        bp.localRotation = Quaternion.Euler(-1f, 0f, 0f); // +1 deg elevation
        Shoot("unity_07b_rear_deck_pos1.png", new Vector3(-7.4f, 2.45f, -3.8f), new Vector3(0f, 1.72f, -2.5f));
        tp.localRotation = Quaternion.identity;
        bp.localRotation = Quaternion.identity;

        // Track UV scroll test (+0.5 tile shift)
        trackMat.SetTextureOffset("_BaseMap", new Vector2(0f, 0.5f));
        trackMat.SetTextureOffset("_BumpMap", new Vector2(0f, 0.5f));
        trackMat.SetTextureOffset("_MetallicGlossMap", new Vector2(0f, 0.5f));
        Shoot("unity_08_track_scrolled_half_tile.png", new Vector3(-5.2f, 0.85f, 1.6f), new Vector3(-1.55f, 0.50f, 0.5f));
        trackMat.SetTextureOffset("_BaseMap", Vector2.zero);
        trackMat.SetTextureOffset("_BumpMap", Vector2.zero);
        trackMat.SetTextureOffset("_MetallicGlossMap", Vector2.zero);

        // LOD0 / LOD1 / LOD2 comparison side by side
        lod1.SetActive(true); lod2.SetActive(true);
        lod0.transform.position = new Vector3(-5.2f, 0f, 0f);
        lod1.transform.position = Vector3.zero;
        lod2.transform.position = new Vector3(5.2f, 0f, 0f);
        Shoot("unity_09_lod_comparison.png", new Vector3(-11.2f, 5.8f, 15.8f), new Vector3(0f, 1.3f, 0.8f));
        lod0.transform.position = Vector3.zero;
        lod1.SetActive(false); lod2.SetActive(false);

        cam.targetTexture = null;
        UnityEngine.Object.DestroyImmediate(rt);
        UnityEngine.Object.DestroyImmediate(tex);
    }

    private static string Escape(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", " ").Replace("\r", " ");
}
