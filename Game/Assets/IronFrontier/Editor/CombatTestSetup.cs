using System;
using System.IO;
using System.Linq;
using IronFrontier.Input;
using IronFrontier.Presentation;
using IronFrontier.Simulation;
using IronFrontier.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace IronFrontier.Editor
{
    /// <summary>
    /// Idempotent Editor builder for IF-010 / v0.18 CombatTest.unity (Build Settings index 7).
    /// Clones TrackedAimTest.unity on first run (preserving TrackedAimTest byte-for-byte),
    /// disables R-key reset inside CombatTest so F5 owns training restart, and wires
    /// procedural materials, 6 practice targets, 64-slot projectile visual pool,
    /// CombatTrainingController, and minimal CombatInteractionHud.
    /// </summary>
    public static class CombatTestSetup
    {
        public const string ScenePath = "Assets/IronFrontier/Scenes/CombatTest.unity";
        public const string MaterialsDir = "Assets/IronFrontier/Combat/Materials";
        public const string TracerMatPath = MaterialsDir + "/Mat_CombatTracer.mat";
        public const string ImpactTargetMatPath = MaterialsDir + "/Mat_CombatImpactTarget.mat";
        public const string ImpactEnvMatPath = MaterialsDir + "/Mat_CombatImpactEnv.mat";
        public const string TargetStandMatPath = MaterialsDir + "/Mat_CombatTargetStand.mat";
        public const string TargetPanelMatPath = MaterialsDir + "/Mat_CombatTargetPanel.mat";

        private const int EnvironmentLayerIndex = 9;
        private const int ExpectedTargetCount = 6;

        private struct TargetSpec
        {
            public ulong Id;
            public string Name;
            public string Label;
            public float X;
            public float Z;
            public Vector3 PanelSize;
            public Color Color;
        }

        private static readonly TargetSpec[] Specs =
        {
            new TargetSpec { Id = 1, Name = "Target_01_Close_40m", Label = "Close Center (40m)", X = 0f, Z = -140f, PanelSize = new Vector3(3.4f, 2.8f, 0.8f), Color = new Color(0.90f, 0.30f, 0.16f, 1f) },
            new TargetSpec { Id = 2, Name = "Target_02_CloseLeft_48m", Label = "Close Left (48m)", X = -10f, Z = -132f, PanelSize = new Vector3(3.2f, 2.6f, 0.8f), Color = new Color(0.90f, 0.42f, 0.16f, 1f) },
            new TargetSpec { Id = 3, Name = "Target_03_MidRight_75m", Label = "Mid Right (75m)", X = 14f, Z = -105f, PanelSize = new Vector3(3.6f, 3.0f, 0.8f), Color = new Color(0.88f, 0.56f, 0.16f, 1f) },
            new TargetSpec { Id = 4, Name = "Target_04_MidLeft_95m", Label = "Mid Left (95m)", X = -18f, Z = -85f, PanelSize = new Vector3(3.8f, 3.2f, 0.8f), Color = new Color(0.90f, 0.36f, 0.18f, 1f) },
            new TargetSpec { Id = 5, Name = "Target_05_FarCenter_125m", Label = "Far Center (125m)", X = 4f, Z = -55f, PanelSize = new Vector3(4.2f, 3.4f, 0.9f), Color = new Color(0.86f, 0.24f, 0.22f, 1f) },
            new TargetSpec { Id = 6, Name = "Target_06_FarRight_160m", Label = "Far Right (160m)", X = 22f, Z = -20f, PanelSize = new Vector3(4.6f, 3.8f, 0.9f), Color = new Color(0.82f, 0.22f, 0.30f, 1f) },
        };

        [MenuItem("IronFrontier/Combat/Build and Validate Combat Test (IF-010)")]
        public static void BuildAndVerifyMenu() => BuildAndVerify();

        public static void BuildAndVerify()
        {
            Directory.CreateDirectory(MaterialsDir);
            Material tracerMat = EnsureUnlitMaterial(TracerMatPath, new Color(1.00f, 0.78f, 0.20f, 1f));
            Material impactTargetMat = EnsureUnlitMaterial(ImpactTargetMatPath, new Color(0.24f, 0.96f, 0.56f, 1f));
            Material impactEnvMat = EnsureUnlitMaterial(ImpactEnvMatPath, new Color(1.00f, 0.88f, 0.62f, 1f));
            Material standMat = EnsureLitMaterial(TargetStandMatPath, new Color(0.28f, 0.30f, 0.33f, 1f));
            Material panelMat = EnsureLitMaterial(TargetPanelMatPath, new Color(0.88f, 0.32f, 0.16f, 1f));

            bool cloned = false;
            string fullScenePath = Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".", ScenePath);
            if (!File.Exists(fullScenePath))
            {
                Scene src = EditorSceneManager.OpenScene(TrackedAimTestSetup.ScenePath, OpenSceneMode.Single);
                EditorSceneManager.SaveScene(src, ScenePath);
                cloned = true;
            }

            Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            bool changed = cloned;

            var adapter = UnityEngine.Object.FindAnyObjectByType<TrackedArticulatedVehicleAdapter>();
            if (adapter == null) throw new InvalidOperationException("CombatTest missing TrackedArticulatedVehicleAdapter.");
            var adapterSo = new SerializedObject(adapter);
            var allowRProp = adapterSo.FindProperty("allowRKeyReset");
            if (allowRProp != null && allowRProp.boolValue)
            {
                allowRProp.boolValue = false;
                adapterSo.ApplyModifiedPropertiesWithoutUndo();
                changed = true;
            }

            var inputReader = UnityEngine.Object.FindAnyObjectByType<PlayerInputReader>();
            var diagHud = UnityEngine.Object.FindAnyObjectByType<VehicleAudioVfxDiagnosticsHud>();
            var aimCam = UnityEngine.Object.FindAnyObjectByType<TrackedAimCameraController>();
            var legacyAimHud = UnityEngine.Object.FindAnyObjectByType<TrackedAimHud>(FindObjectsInactive.Include);
            Terrain terrain = Terrain.activeTerrain;

            // Third-person elevated framing & opt-in aim-point convergence (CombatTest only;
            // leaves TrackedAimTest / TrackedNetworkTest / AbramsVisualProfile completely untouched).
            // Abrams turret roof = 2.694 m; camera target = 1.607 m; pivotHeight = 3.35 -> tpPivot.y = 3.81 m (+1.11 m clear).
            // With defaultAimPitchDeg = -1.0 deg at 12.0 m back, spawn ray lands dead-center on Target_01 (2.90 m @ 40 m).
            if (aimCam != null)
            {
                var camSo = new SerializedObject(aimCam);
                changed |= SetFloatIfChanged(camSo, "thirdPersonPivotHeight", 3.35f);
                changed |= SetFloatIfChanged(camSo, "defaultDistance", 12.0f);
                changed |= SetFloatIfChanged(camSo, "minDistance", 5.5f);
                changed |= SetFloatIfChanged(camSo, "maxDistance", 22.0f);
                changed |= SetFloatIfChanged(camSo, "gunnerLocalHeight", 1.18f);
                changed |= SetFloatIfChanged(camSo, "gunnerLocalForward", 1.65f);
                changed |= SetBoolIfChanged(camSo, "useAimPointConvergence", true);
                // Keep aim-point convergence active down to close quarters (1.2 m from BarrelPivot)
                // so the elevated third-person camera never snaps back to parallel rays at 2-8 m.
                changed |= SetFloatIfChanged(camSo, "minConvergenceDistanceM", 1.2f);
                changed |= SetFloatIfChanged(camSo, "defaultAimPitchDeg", -1.0f);
                camSo.ApplyModifiedPropertiesWithoutUndo();
            }

            // Practice targets
            Transform targetsRoot = EnsureRoot("CombatTargets", ref changed);
            var targetList = new TrainingTargetPractice[Specs.Length];
            for (int i = 0; i < Specs.Length; i++)
            {
                targetList[i] = EnsureTarget(targetsRoot, Specs[i], terrain, standMat, panelMat, ref changed);
            }

            // Projectile visual pool (64 matched 1:1 with ProjectileSimulator)
            Transform poolRoot = EnsureRoot("ProjectilePoolRoot", ref changed);
            var visualPool = poolRoot.GetComponent<ProjectileVisualPool>();
            if (visualPool == null)
            {
                visualPool = poolRoot.gameObject.AddComponent<ProjectileVisualPool>();
                changed = true;
            }
            visualPool.ConfigureMaterials(tracerMat, impactTargetMat, impactEnvMat, WeaponProfile.DefaultPoolCapacity);
            EditorUtility.SetDirty(visualPool);

            // Combat controller
            Transform ctrlRoot = EnsureRoot("CombatController", ref changed);
            var controller = ctrlRoot.GetComponent<CombatTrainingController>();
            if (controller == null)
            {
                controller = ctrlRoot.gameObject.AddComponent<CombatTrainingController>();
                changed = true;
            }
            var ctrlSo = new SerializedObject(controller);
            ctrlSo.FindProperty("vehicleAdapter").objectReferenceValue = adapter;
            ctrlSo.FindProperty("inputReader").objectReferenceValue = inputReader;
            ctrlSo.FindProperty("visualPool").objectReferenceValue = visualPool;
            SerializedProperty tgtArr = ctrlSo.FindProperty("targets");
            tgtArr.arraySize = targetList.Length;
            for (int i = 0; i < targetList.Length; i++)
            {
                tgtArr.GetArrayElementAtIndex(i).objectReferenceValue = targetList[i];
            }
            ctrlSo.ApplyModifiedPropertiesWithoutUndo();

            // Minimal combat HUD (legacy ref, hidden under TacticalAimHud default)
            CombatInteractionHud combatHud = EnsureCombatHud(scene, controller, diagHud, ref changed);

            // Integrated curved TacticalAimHud (Designs A/B/C; A default; F8 cycles A->B->C->Legacy in dev builds)
            EnsureTacticalAimHud(scene, adapter, aimCam, controller, legacyAimHud, combatHud, ref changed);

            if (changed)
            {
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene, ScenePath);
            }

            bool buildChanged = EnsureBuildSettings();
            DesktopBuildPipeline.EnsureAndValidateReleaseStartupConfig();
            if (changed || buildChanged)
            {
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
            }

            VerifyInvariants(scene);
            Debug.Log($"[IronFrontier.IF010] CombatTestSetup.BuildAndVerify complete (sceneChanged={changed}, buildSettingsChanged={buildChanged}).");
        }

        private static Transform EnsureRoot(string name, ref bool changed)
        {
            GameObject existing = GameObject.Find(name);
            if (existing != null) return existing.transform;
            var go = new GameObject(name);
            changed = true;
            return go.transform;
        }

        private static TrainingTargetPractice EnsureTarget(
            Transform parent,
            TargetSpec spec,
            Terrain terrain,
            Material standMat,
            Material panelMat,
            ref bool changed)
        {
            Transform existing = parent.Find(spec.Name);
            GameObject root;
            if (existing != null)
            {
                root = existing.gameObject;
            }
            else
            {
                root = new GameObject(spec.Name);
                root.transform.SetParent(parent, false);
                changed = true;
            }

            float groundY = terrain != null && terrain.terrainData != null
                ? terrain.SampleHeight(new Vector3(spec.X, 0f, spec.Z)) + terrain.transform.position.y
                : 0f;
            Vector3 desiredPos = new Vector3(spec.X, groundY, spec.Z);
            if ((root.transform.position - desiredPos).sqrMagnitude > 0.0001f)
            {
                root.transform.position = desiredPos;
                changed = true;
            }
            root.layer = EnvironmentLayerIndex;

            // Stand pillar
            Transform standTr = root.transform.Find("Stand");
            if (standTr == null)
            {
                GameObject stand = GameObject.CreatePrimitive(PrimitiveType.Cube);
                stand.name = "Stand";
                stand.layer = EnvironmentLayerIndex;
                stand.transform.SetParent(root.transform, false);
                stand.transform.localPosition = new Vector3(0f, 0.75f, 0f);
                stand.transform.localScale = new Vector3(1.1f, 1.5f, 0.6f);
                if (standMat != null) stand.GetComponent<Renderer>().sharedMaterial = standMat;
                changed = true;
            }

            // Main high-contrast practice panel
            Transform panelTr = root.transform.Find("Panel");
            GameObject panel;
            if (panelTr != null)
            {
                panel = panelTr.gameObject;
            }
            else
            {
                panel = GameObject.CreatePrimitive(PrimitiveType.Cube);
                panel.name = "Panel";
                panel.layer = EnvironmentLayerIndex;
                panel.transform.SetParent(root.transform, false);
                changed = true;
            }
            panel.transform.localPosition = new Vector3(0f, 1.5f + spec.PanelSize.y * 0.5f, 0f);
            panel.transform.localScale = spec.PanelSize;
            var rend = panel.GetComponent<Renderer>();
            if (rend != null && panelMat != null) rend.sharedMaterial = panelMat;

            var comp = root.GetComponent<TrainingTargetPractice>();
            if (comp == null)
            {
                comp = root.AddComponent<TrainingTargetPractice>();
                changed = true;
            }
            var so = new SerializedObject(comp);
            so.FindProperty("targetId").longValue = (long)spec.Id;
            so.FindProperty("displayLabel").stringValue = spec.Label;
            so.FindProperty("targetRenderer").objectReferenceValue = rend;
            so.FindProperty("idleColor").colorValue = spec.Color;
            so.ApplyModifiedPropertiesWithoutUndo();
            return comp;
        }

        private static GameObject FindRootByName(Scene scene, string name)
        {
            var roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                if (roots[i].name == name) return roots[i];
            }
            return null;
        }

        private static CombatInteractionHud EnsureCombatHud(Scene scene, CombatTrainingController controller, VehicleAudioVfxDiagnosticsHud diagHud, ref bool changed)
        {
            var roots = scene.GetRootGameObjects();
            GameObject canvasGo = null;
            for (int i = 0; i < roots.Length; i++)
            {
                if (roots[i].name != "CombatHudCanvas") continue;
                if (canvasGo == null)
                {
                    canvasGo = roots[i];
                }
                else
                {
                    UnityEngine.Object.DestroyImmediate(roots[i]);
                    changed = true;
                }
            }
            if (canvasGo != null)
            {
                var existingHud = canvasGo.GetComponent<CombatInteractionHud>();
                if (existingHud != null)
                {
                    var so = new SerializedObject(existingHud);
                    so.FindProperty("combatController").objectReferenceValue = controller;
                    so.FindProperty("diagnosticsHud").objectReferenceValue = diagHud;
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
                return existingHud;
            }

            canvasGo = new GameObject("CombatHudCanvas");
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 15;
            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280f, 720f);
            canvasGo.AddComponent<GraphicRaycaster>();

            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            // Bottom-right status card
            var panelGo = new GameObject("CombatPanel");
            panelGo.transform.SetParent(canvasGo.transform, false);
            var panelImg = panelGo.AddComponent<Image>();
            panelImg.color = new Color(0.09f, 0.11f, 0.13f, 0.78f);
            panelImg.raycastTarget = false;
            var pr = panelImg.rectTransform;
            pr.anchorMin = new Vector2(1f, 0f);
            pr.anchorMax = new Vector2(1f, 0f);
            pr.pivot = new Vector2(1f, 0f);
            pr.anchoredPosition = new Vector2(-18f, 18f);
            pr.sizeDelta = new Vector2(310f, 108f);

            var statusGo = new GameObject("CombatStatusText");
            statusGo.transform.SetParent(panelGo.transform, false);
            var statusTxt = statusGo.AddComponent<Text>();
            statusTxt.font = font;
            statusTxt.fontSize = 14;
            statusTxt.color = new Color(0.95f, 0.96f, 0.98f, 1f);
            statusTxt.raycastTarget = false;
            var sr = statusTxt.rectTransform;
            sr.anchorMin = new Vector2(0f, 0f);
            sr.anchorMax = new Vector2(1f, 1f);
            sr.offsetMin = new Vector2(12f, 24f);
            sr.offsetMax = new Vector2(-12f, -8f);

            // Reload bar track & fill
            var barBg = new GameObject("ReloadBarBg");
            barBg.transform.SetParent(panelGo.transform, false);
            var barBgImg = barBg.AddComponent<Image>();
            barBgImg.color = new Color(0.22f, 0.24f, 0.27f, 0.95f);
            barBgImg.raycastTarget = false;
            var bgr = barBgImg.rectTransform;
            bgr.anchorMin = new Vector2(0f, 0f);
            bgr.anchorMax = new Vector2(1f, 0f);
            bgr.pivot = new Vector2(0.5f, 0f);
            bgr.offsetMin = new Vector2(12f, 9f);
            bgr.offsetMax = new Vector2(-12f, 19f);

            var barFill = new GameObject("ReloadBarFill");
            barFill.transform.SetParent(barBg.transform, false);
            var fillImg = barFill.AddComponent<Image>();
            fillImg.color = new Color(0.28f, 0.90f, 0.42f, 1f);
            fillImg.raycastTarget = false;
            var fr = fillImg.rectTransform;
            fr.anchorMin = Vector2.zero;
            fr.anchorMax = Vector2.one;
            fr.pivot = new Vector2(0f, 0.5f);
            fr.offsetMin = Vector2.zero;
            fr.offsetMax = Vector2.zero;

            // Transient center-top HIT banner
            var hitGo = new GameObject("HitBannerText");
            hitGo.transform.SetParent(canvasGo.transform, false);
            var hitTxt = hitGo.AddComponent<Text>();
            hitTxt.font = font;
            hitTxt.fontSize = 22;
            hitTxt.fontStyle = FontStyle.Bold;
            hitTxt.alignment = TextAnchor.MiddleCenter;
            hitTxt.color = new Color(0.28f, 0.96f, 0.58f, 1f);
            hitTxt.raycastTarget = false;
            var hr = hitTxt.rectTransform;
            hr.anchorMin = new Vector2(0.5f, 1f);
            hr.anchorMax = new Vector2(0.5f, 1f);
            hr.pivot = new Vector2(0.5f, 1f);
            hr.anchoredPosition = new Vector2(0f, -54f);
            hr.sizeDelta = new Vector2(420f, 36f);
            hitGo.SetActive(false);

            var hud = canvasGo.AddComponent<CombatInteractionHud>();
            var hso = new SerializedObject(hud);
            hso.FindProperty("combatController").objectReferenceValue = controller;
            hso.FindProperty("diagnosticsHud").objectReferenceValue = diagHud;
            hso.FindProperty("statusText").objectReferenceValue = statusTxt;
            hso.FindProperty("reloadFillBar").objectReferenceValue = fillImg;
            hso.FindProperty("hitBannerText").objectReferenceValue = hitTxt;
            hso.ApplyModifiedPropertiesWithoutUndo();
            changed = true;
            return hud;
        }

        private static bool SetFloatIfChanged(SerializedObject so, string propName, float value)
        {
            var p = so.FindProperty(propName);
            if (p == null || Mathf.Abs(p.floatValue - value) <= 0.0001f) return false;
            p.floatValue = value;
            return true;
        }

        private static bool SetBoolIfChanged(SerializedObject so, string propName, bool value)
        {
            var p = so.FindProperty(propName);
            if (p == null || p.boolValue == value) return false;
            p.boolValue = value;
            return true;
        }

        private static void EnsureTacticalAimHud(
            Scene scene,
            TrackedArticulatedVehicleAdapter adapter,
            TrackedAimCameraController aimCam,
            CombatTrainingController controller,
            TrackedAimHud legacyAimHud,
            CombatInteractionHud combatHud,
            ref bool changed)
        {
            GameObject legacyAimCanvas = legacyAimHud != null ? legacyAimHud.gameObject : null;
            GameObject legacyCombatCanvas = combatHud != null ? combatHud.gameObject : null;

            GameObject canvasGo = FindRootByName(scene, "TacticalAimHudCanvas");
            if (canvasGo != null)
            {
                var existing = canvasGo.GetComponent<TacticalAimHud>();
                if (existing != null)
                {
                    var eso = new SerializedObject(existing);
                    eso.FindProperty("vehicleAdapter").objectReferenceValue = adapter;
                    eso.FindProperty("aimCamera").objectReferenceValue = aimCam;
                    eso.FindProperty("combatController").objectReferenceValue = controller;
                    eso.FindProperty("legacyHudReference").objectReferenceValue = legacyAimHud;
                    eso.FindProperty("legacyHudCanvasRoot").objectReferenceValue = legacyAimCanvas;
                    eso.FindProperty("legacyCombatPanelRoot").objectReferenceValue = legacyCombatCanvas;
                    var styleProp = eso.FindProperty("activeStyle");
                    if (styleProp != null && styleProp.enumValueIndex != (int)TacticalAimHudStyle.MinimalDynamic)
                    {
                        styleProp.enumValueIndex = (int)TacticalAimHudStyle.MinimalDynamic;
                        changed = true;
                    }
                    eso.ApplyModifiedPropertiesWithoutUndo();
                }
                if (legacyAimCanvas != null && legacyAimCanvas.activeSelf)
                {
                    legacyAimCanvas.SetActive(false);
                    changed = true;
                }
                if (legacyCombatCanvas != null && legacyCombatCanvas.activeSelf)
                {
                    legacyCombatCanvas.SetActive(false);
                    changed = true;
                }
                Transform br = canvasGo.transform.Find("BottomRightText");
                if (br is RectTransform brt && (brt.anchoredPosition - new Vector2(-24f, 42f)).sqrMagnitude > 0.01f)
                {
                    brt.anchoredPosition = new Vector2(-24f, 42f);
                    changed = true;
                }
                Transform centerExisting = canvasGo.transform.Find("DesiredCenterRoot");
                if (centerExisting != null && existing != null)
                {
                    Transform distExisting = centerExisting.Find("DistanceLabel");
                    if (distExisting == null)
                    {
                        Font existingFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                        Text distTxtExisting = CreateHudText(centerExisting.GetComponent<RectTransform>(), "DistanceLabel", existingFont, 14, TextAnchor.MiddleCenter, FontStyle.Normal, new Vector2(96f, 22f));
                        distTxtExisting.color = new Color(0.96f, 0.98f, 1.00f, 0.94f);
                        distTxtExisting.rectTransform.anchoredPosition = new Vector2(0f, 68f);
                        ApplyDistanceOutline(distTxtExisting.gameObject, ref changed);
                        distTxtExisting.gameObject.SetActive(false);
                        var dso = new SerializedObject(existing);
                        dso.FindProperty("distanceLabel").objectReferenceValue = distTxtExisting;
                        dso.ApplyModifiedPropertiesWithoutUndo();
                        changed = true;
                    }
                    else
                    {
                        var dso = new SerializedObject(existing);
                        var dp = dso.FindProperty("distanceLabel");
                        var txtComp = distExisting.GetComponent<Text>();
                        if (txtComp != null)
                        {
                            if (txtComp.fontSize != 14) { txtComp.fontSize = 14; changed = true; }
                            var targetCol = new Color(0.96f, 0.98f, 1.00f, 0.94f);
                            if (txtComp.color != targetCol) { txtComp.color = targetCol; changed = true; }
                            if ((txtComp.rectTransform.anchoredPosition - new Vector2(0f, 68f)).sqrMagnitude > 0.01f)
                            {
                                txtComp.rectTransform.anchoredPosition = new Vector2(0f, 68f);
                                changed = true;
                            }
                            ApplyDistanceOutline(txtComp.gameObject, ref changed);
                        }
                        if (dp != null && dp.objectReferenceValue != txtComp)
                        {
                            dp.objectReferenceValue = txtComp;
                            dso.ApplyModifiedPropertiesWithoutUndo();
                            changed = true;
                        }
                    }

                    Transform reloadExisting = centerExisting.Find("ReloadCountdownLabel");
                    if (reloadExisting == null)
                    {
                        Font existingFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                        Text reloadTxt = CreateHudText(centerExisting.GetComponent<RectTransform>(), "ReloadCountdownLabel", existingFont, 13, TextAnchor.MiddleCenter, FontStyle.Normal, new Vector2(48f, 22f));
                        reloadTxt.color = TacticalAimHud.MinYellowColor;
                        reloadTxt.rectTransform.anchoredPosition = new Vector2(TacticalAimHud.MinimalReloadOffsetX, 0f);
                        ApplyDistanceOutline(reloadTxt.gameObject, ref changed);
                        reloadTxt.gameObject.SetActive(false);
                        var rso = new SerializedObject(existing);
                        rso.FindProperty("reloadCountdownLabel").objectReferenceValue = reloadTxt;
                        rso.ApplyModifiedPropertiesWithoutUndo();
                        reloadExisting = reloadTxt.transform;
                        changed = true;
                    }
                    else
                    {
                        var rso = new SerializedObject(existing);
                        var rp = rso.FindProperty("reloadCountdownLabel");
                        var rComp = reloadExisting.GetComponent<Text>();
                        if (rp != null && rp.objectReferenceValue != rComp)
                        {
                            rp.objectReferenceValue = rComp;
                            rso.ApplyModifiedPropertiesWithoutUndo();
                            changed = true;
                        }
                    }

                    // Ensure inward-pointing translucent polygon backings sit immediately BEHIND their corresponding labels.
                    InwardPointerPillGraphic distBacking = EnsurePointerBacking(centerExisting.GetComponent<RectTransform>(), "DistanceLabelBacking", centerExisting.Find("DistanceLabel"), new Vector2(TacticalAimHud.MinimalDistanceOffsetX, 0f), new Vector2(64f, 22f), pointRight: false, ref changed);
                    InwardPointerPillGraphic reloadBacking = EnsurePointerBacking(centerExisting.GetComponent<RectTransform>(), "ReloadCountdownBacking", reloadExisting, new Vector2(TacticalAimHud.MinimalReloadOffsetX, 0f), new Vector2(54f, 22f), pointRight: true, ref changed);
                    var bso = new SerializedObject(existing);
                    if (bso.FindProperty("distanceLabelBacking").objectReferenceValue != distBacking)
                    {
                        bso.FindProperty("distanceLabelBacking").objectReferenceValue = distBacking;
                        changed = true;
                    }
                    if (bso.FindProperty("reloadCountdownBacking").objectReferenceValue != reloadBacking)
                    {
                        bso.FindProperty("reloadCountdownBacking").objectReferenceValue = reloadBacking;
                        changed = true;
                    }
                    bso.ApplyModifiedPropertiesWithoutUndo();

                    EnsureIf011HudElements(canvasGo.GetComponent<RectTransform>(), centerExisting.GetComponent<RectTransform>(), existing, ref changed);
                }

                // Ensure vector-sharp MinimalReticleRingGraphic under BarrelRingRoot
                Transform barrelExisting = canvasGo.transform.Find("BarrelRingRoot");
                if (barrelExisting != null && existing != null)
                {
                    MinimalReticleRingGraphic minRing = EnsureMinimalRingChild(barrelExisting.GetComponent<RectTransform>(), ref changed);
                    var mso = new SerializedObject(existing);
                    var mp = mso.FindProperty("minimalRingGraphic");
                    if (mp != null && mp.objectReferenceValue != minRing)
                    {
                        mp.objectReferenceValue = minRing;
                        mso.ApplyModifiedPropertiesWithoutUndo();
                        changed = true;
                    }
                }
                return;
            }

            if (legacyAimCanvas != null) legacyAimCanvas.SetActive(false);
            if (legacyCombatCanvas != null) legacyCombatCanvas.SetActive(false);

            canvasGo = new GameObject("TacticalAimHudCanvas");
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 20;
            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            // Center root anchored at screen center (follows desired world point during free-look)
            var centerGo = new GameObject("DesiredCenterRoot", typeof(RectTransform));
            centerGo.transform.SetParent(canvasGo.transform, false);
            var centerRt = centerGo.GetComponent<RectTransform>();
            centerRt.anchorMin = new Vector2(0.5f, 0.5f);
            centerRt.anchorMax = new Vector2(0.5f, 0.5f);
            centerRt.pivot = new Vector2(0.5f, 0.5f);
            centerRt.anchoredPosition = Vector2.zero;
            centerRt.sizeDelta = new Vector2(240f, 240f);

            // Outer ring halves (Design C only)
            var outerTop = CreateArcChild(centerRt, "OuterRingTop");
            var outerBot = CreateArcChild(centerRt, "OuterRingBottom");

            // Left curved alignment arc (backing + live fill)
            var leftTrack = CreateArcChild(centerRt, "LeftTrackArc");
            var leftFill = CreateArcChild(centerRt, "LeftFillArc");

            // Right curved reload arc (backing + live fill)
            var rightTrack = CreateArcChild(centerRt, "RightTrackArc");
            var rightFill = CreateArcChild(centerRt, "RightFillArc");

            // Fine central crosshair
            var crossGo = new GameObject("CrosshairImage", typeof(RectTransform), typeof(Image));
            crossGo.transform.SetParent(centerRt, false);
            var crossImg = crossGo.GetComponent<Image>();
            crossImg.raycastTarget = false;
            crossImg.rectTransform.sizeDelta = new Vector2(60f, 60f);

            // Temporary diagonal hit-confirmation X marker
            var hitGo = new GameObject("HitMarkerRoot", typeof(RectTransform), typeof(Image));
            hitGo.transform.SetParent(centerRt, false);
            var hitImg = hitGo.GetComponent<Image>();
            hitImg.raycastTarget = false;
            hitImg.rectTransform.sizeDelta = new Vector2(56f, 56f);
            hitGo.SetActive(false);

            // Optional pill backing (Design C)
            var pillGo = new GameObject("AimStatePill", typeof(RectTransform), typeof(Image));
            pillGo.transform.SetParent(centerRt, false);
            var pillImg = pillGo.GetComponent<Image>();
            pillImg.color = new Color(0.05f, 0.07f, 0.09f, 0.62f);
            pillImg.raycastTarget = false;
            pillImg.rectTransform.anchoredPosition = new Vector2(0f, -118f);
            pillImg.rectTransform.sizeDelta = new Vector2(154f, 24f);
            pillGo.SetActive(false);

            // Minimal READY / RELOADING / OBSTRUCTED status label
            var stateTxt = CreateHudText(centerRt, "AimStateLabel", font, 14, TextAnchor.MiddleCenter, FontStyle.Bold, new Vector2(220f, 24f));
            stateTxt.rectTransform.anchoredPosition = new Vector2(0f, -102f);

            // Compact unobtrusive range label above central reticle (HUD B) / right of dot (MinimalDynamic)
            var distBackingNew = CreatePointerBacking(centerRt, "DistanceLabelBacking", new Vector2(TacticalAimHud.MinimalDistanceOffsetX, 0f), new Vector2(64f, 22f), pointRight: false);
            var distTxt = CreateHudText(centerRt, "DistanceLabel", font, 14, TextAnchor.MiddleCenter, FontStyle.Normal, new Vector2(96f, 22f));
            distTxt.color = new Color(0.96f, 0.98f, 1.00f, 0.94f);
            distTxt.rectTransform.anchoredPosition = new Vector2(0f, 68f);
            ApplyDistanceOutline(distTxt.gameObject, ref changed);
            distTxt.gameObject.SetActive(false);

            // Compact numeric reload countdown left of center dot (MinimalDynamic)
            var reloadBackingNew = CreatePointerBacking(centerRt, "ReloadCountdownBacking", new Vector2(TacticalAimHud.MinimalReloadOffsetX, 0f), new Vector2(54f, 22f), pointRight: true);
            var reloadTxtNew = CreateHudText(centerRt, "ReloadCountdownLabel", font, 13, TextAnchor.MiddleCenter, FontStyle.Normal, new Vector2(46f, 22f));
            reloadTxtNew.color = TacticalAimHud.MinYellowColor;
            reloadTxtNew.rectTransform.anchoredPosition = new Vector2(TacticalAimHud.MinimalReloadOffsetX - 3f, 0f);
            ApplyDistanceOutline(reloadTxtNew.gameObject, ref changed);
            reloadTxtNew.gameObject.SetActive(false);

            // Actual-barrel hollow ring directly under canvas (positioned in screen pixels)
            var barrelGo = new GameObject("BarrelRingRoot", typeof(RectTransform), typeof(Image));
            barrelGo.transform.SetParent(canvasGo.transform, false);
            var barrelImg = barrelGo.GetComponent<Image>();
            barrelImg.raycastTarget = false;
            var barrelRt = barrelImg.rectTransform;
            barrelRt.anchorMin = new Vector2(0.5f, 0.5f);
            barrelRt.anchorMax = new Vector2(0.5f, 0.5f);
            barrelRt.pivot = new Vector2(0.5f, 0.5f);
            barrelRt.sizeDelta = new Vector2(60f, 60f);
            var minRingNew = EnsureMinimalRingChild(barrelRt, ref changed);

            // Crisp top-center HIT flash label
            var hitFlashTxt = CreateHudText(canvasGo.GetComponent<RectTransform>(), "HitFlashLabel", font, 20, TextAnchor.MiddleCenter, FontStyle.Bold, new Vector2(240f, 30f));
            hitFlashTxt.color = TacticalAimHud.HitColor;
            hitFlashTxt.rectTransform.anchorMin = new Vector2(0.5f, 1f);
            hitFlashTxt.rectTransform.anchorMax = new Vector2(0.5f, 1f);
            hitFlashTxt.rectTransform.pivot = new Vector2(0.5f, 1f);
            hitFlashTxt.rectTransform.anchoredPosition = new Vector2(0f, -64f);
            hitFlashTxt.gameObject.SetActive(false);

            // Clean unobtrusive corner info
            var topBadge = CreateHudText(canvasGo.GetComponent<RectTransform>(), "TopBadgeText", font, 15, TextAnchor.UpperLeft, FontStyle.Normal, new Vector2(540f, 28f));
            topBadge.rectTransform.anchorMin = new Vector2(0f, 1f);
            topBadge.rectTransform.anchorMax = new Vector2(0f, 1f);
            topBadge.rectTransform.pivot = new Vector2(0f, 1f);
            topBadge.rectTransform.anchoredPosition = new Vector2(24f, -20f);
            topBadge.color = new Color(0.93f, 0.96f, 0.98f, 0.86f);

            var botLeft = CreateHudText(canvasGo.GetComponent<RectTransform>(), "BottomLeftText", font, 15, TextAnchor.LowerLeft, FontStyle.Normal, new Vector2(640f, 48f));
            botLeft.rectTransform.anchorMin = new Vector2(0f, 0f);
            botLeft.rectTransform.anchorMax = new Vector2(0f, 0f);
            botLeft.rectTransform.pivot = new Vector2(0f, 0f);
            botLeft.rectTransform.anchoredPosition = new Vector2(24f, 20f);
            botLeft.color = new Color(0.93f, 0.96f, 0.98f, 0.84f);

            var botRight = CreateHudText(canvasGo.GetComponent<RectTransform>(), "BottomRightText", font, 16, TextAnchor.LowerRight, FontStyle.Bold, new Vector2(260f, 28f));
            botRight.rectTransform.anchorMin = new Vector2(1f, 0f);
            botRight.rectTransform.anchorMax = new Vector2(1f, 0f);
            botRight.rectTransform.pivot = new Vector2(1f, 0f);
            botRight.rectTransform.anchoredPosition = new Vector2(-24f, 42f);
            botRight.color = new Color(0.93f, 0.96f, 0.98f, 0.90f);

            var hud = canvasGo.AddComponent<TacticalAimHud>();
            var so = new SerializedObject(hud);
            so.FindProperty("vehicleAdapter").objectReferenceValue = adapter;
            so.FindProperty("aimCamera").objectReferenceValue = aimCam;
            so.FindProperty("combatController").objectReferenceValue = controller;
            so.FindProperty("legacyHudReference").objectReferenceValue = legacyAimHud;
            so.FindProperty("legacyHudCanvasRoot").objectReferenceValue = legacyAimCanvas;
            so.FindProperty("legacyCombatPanelRoot").objectReferenceValue = legacyCombatCanvas;
            so.FindProperty("activeStyle").enumValueIndex = (int)TacticalAimHudStyle.MinimalDynamic;
            so.FindProperty("desiredCenterRoot").objectReferenceValue = centerRt;
            so.FindProperty("crosshairImage").objectReferenceValue = crossImg;
            so.FindProperty("barrelRingRoot").objectReferenceValue = barrelRt;
            so.FindProperty("barrelRingImage").objectReferenceValue = barrelImg;
            so.FindProperty("minimalRingGraphic").objectReferenceValue = minRingNew;
            so.FindProperty("hitMarkerRoot").objectReferenceValue = hitImg.rectTransform;
            so.FindProperty("hitMarkerImage").objectReferenceValue = hitImg;
            so.FindProperty("leftTrackArc").objectReferenceValue = leftTrack;
            so.FindProperty("leftFillArc").objectReferenceValue = leftFill;
            so.FindProperty("rightTrackArc").objectReferenceValue = rightTrack;
            so.FindProperty("rightFillArc").objectReferenceValue = rightFill;
            so.FindProperty("outerRingTop").objectReferenceValue = outerTop;
            so.FindProperty("outerRingBottom").objectReferenceValue = outerBot;
            so.FindProperty("aimStateLabel").objectReferenceValue = stateTxt;
            so.FindProperty("distanceLabel").objectReferenceValue = distTxt;
            so.FindProperty("distanceLabelBacking").objectReferenceValue = distBackingNew;
            so.FindProperty("reloadCountdownLabel").objectReferenceValue = reloadTxtNew;
            so.FindProperty("reloadCountdownBacking").objectReferenceValue = reloadBackingNew;
            so.FindProperty("aimStatePill").objectReferenceValue = pillImg;
            so.FindProperty("hitFlashLabel").objectReferenceValue = hitFlashTxt;
            so.FindProperty("topBadgeText").objectReferenceValue = topBadge;
            so.FindProperty("bottomLeftText").objectReferenceValue = botLeft;
            so.FindProperty("bottomRightText").objectReferenceValue = botRight;
            so.ApplyModifiedPropertiesWithoutUndo();
            EnsureIf011HudElements(canvasGo.GetComponent<RectTransform>(), centerRt, hud, ref changed);
            changed = true;
        }

        private static MinimalReticleRingGraphic EnsureMinimalRingChild(RectTransform parent, ref bool changed)
        {
            Transform existing = parent.Find("MinimalReticleRing");
            if (existing != null)
            {
                var comp = existing.GetComponent<MinimalReticleRingGraphic>();
                if (comp != null) return comp;
                comp = existing.gameObject.AddComponent<MinimalReticleRingGraphic>();
                comp.raycastTarget = false;
                changed = true;
                return comp;
            }
            var go = new GameObject("MinimalReticleRing", typeof(RectTransform), typeof(CanvasRenderer), typeof(MinimalReticleRingGraphic));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = new Vector2(60f, 60f);
            var ring = go.GetComponent<MinimalReticleRingGraphic>();
            ring.raycastTarget = false;
            changed = true;
            return ring;
        }

        private static InwardPointerPillGraphic CreatePointerBacking(RectTransform parent, string name, Vector2 anchoredPos, Vector2 size, bool pointRight)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(InwardPointerPillGraphic));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<InwardPointerPillGraphic>();
            img.color = new Color(0.05f, 0.07f, 0.10f, 0.48f);
            img.raycastTarget = false;
            img.SetDirection(pointRight);
            img.rectTransform.anchoredPosition = anchoredPos;
            img.rectTransform.sizeDelta = size;
            go.SetActive(false);
            return img;
        }

        private static InwardPointerPillGraphic EnsurePointerBacking(RectTransform parent, string name, Transform beforeLabel, Vector2 anchoredPos, Vector2 size, bool pointRight, ref bool changed)
        {
            Transform existing = parent.Find(name);
            InwardPointerPillGraphic poly;
            if (existing != null && existing.GetComponent<Image>() != null)
            {
                // Cleanly migrate old Image backing from v0.18.4 to vector InwardPointerPillGraphic.
                UnityEngine.Object.DestroyImmediate(existing.gameObject);
                existing = null;
                changed = true;
            }
            if (existing == null)
            {
                poly = CreatePointerBacking(parent, name, anchoredPos, size, pointRight);
                changed = true;
            }
            else
            {
                poly = existing.GetComponent<InwardPointerPillGraphic>();
                if (poly == null)
                {
                    poly = existing.gameObject.AddComponent<InwardPointerPillGraphic>();
                    poly.raycastTarget = false;
                    changed = true;
                }
                if (poly.PointRight != pointRight) { poly.SetDirection(pointRight); changed = true; }
                if ((poly.rectTransform.anchoredPosition - anchoredPos).sqrMagnitude > 0.01f)
                {
                    poly.rectTransform.anchoredPosition = anchoredPos;
                    changed = true;
                }
                if ((poly.rectTransform.sizeDelta - size).sqrMagnitude > 0.01f)
                {
                    poly.rectTransform.sizeDelta = size;
                    changed = true;
                }
            }
            if (beforeLabel != null)
            {
                int targetIdx = beforeLabel.GetSiblingIndex();
                if (poly.transform.GetSiblingIndex() > targetIdx)
                {
                    poly.transform.SetSiblingIndex(targetIdx);
                    changed = true;
                }
            }
            return poly;
        }

        private static void EnsureIf011HudElements(RectTransform canvasRt, RectTransform centerRt, TacticalAimHud hud, ref bool changed)
        {
            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var so = new SerializedObject(hud);

            // 1. Subtle screen-edge received-damage vignette (placed first under canvas so behind all HUD text)
            Transform vigTr = canvasRt.Find("DamageVignette");
            Image vigImg;
            if (vigTr == null)
            {
                var vg = new GameObject("DamageVignette", typeof(RectTransform), typeof(Image));
                vg.transform.SetParent(canvasRt, false);
                vg.transform.SetAsFirstSibling();
                vigImg = vg.GetComponent<Image>();
                vigImg.raycastTarget = false;
                vigImg.color = new Color(0.85f, 0.14f, 0.10f, 0f);
                var vrt = vigImg.rectTransform;
                vrt.anchorMin = Vector2.zero;
                vrt.anchorMax = Vector2.one;
                vrt.offsetMin = Vector2.zero;
                vrt.offsetMax = Vector2.zero;
                vg.SetActive(false);
                changed = true;
            }
            else
            {
                vigImg = vigTr.GetComponent<Image>();
            }

            // 2. Compact Player HP bar + numeric label (bottom-left above speed readout)
            Transform pRootTr = canvasRt.Find("PlayerHpRoot");
            GameObject pRoot;
            Image pFill;
            Text pText;
            if (pRootTr == null)
            {
                pRoot = new GameObject("PlayerHpRoot", typeof(RectTransform), typeof(Image));
                pRoot.transform.SetParent(canvasRt, false);
                var bg = pRoot.GetComponent<Image>();
                bg.color = new Color(0.05f, 0.07f, 0.10f, 0.50f);
                bg.raycastTarget = false;
                var pr = bg.rectTransform;
                pr.anchorMin = new Vector2(0f, 0f);
                pr.anchorMax = new Vector2(0f, 0f);
                pr.pivot = new Vector2(0f, 0f);
                pr.anchoredPosition = new Vector2(24f, 52f);
                pr.sizeDelta = new Vector2(180f, 20f);

                var fillGo = new GameObject("PlayerHpFill", typeof(RectTransform), typeof(Image));
                fillGo.transform.SetParent(pRoot.transform, false);
                pFill = fillGo.GetComponent<Image>();
                pFill.color = new Color(0.36f, 0.86f, 0.50f, 0.94f);
                pFill.raycastTarget = false;
                var fr = pFill.rectTransform;
                fr.anchorMin = new Vector2(0f, 0f);
                fr.anchorMax = new Vector2(1f, 1f);
                fr.pivot = new Vector2(0f, 0.5f);
                fr.offsetMin = new Vector2(2f, 2f);
                fr.offsetMax = new Vector2(-2f, -2f);

                pText = CreateHudText(pRoot.GetComponent<RectTransform>(), "PlayerHpText", font, 12, TextAnchor.MiddleCenter, FontStyle.Bold, new Vector2(176f, 18f));
                pText.text = "1000 / 1000";
                pText.color = new Color(0.96f, 0.98f, 1.00f, 0.96f);
                pText.rectTransform.anchorMin = Vector2.zero;
                pText.rectTransform.anchorMax = Vector2.one;
                pText.rectTransform.offsetMin = Vector2.zero;
                pText.rectTransform.offsetMax = Vector2.zero;
                changed = true;
            }
            else
            {
                pRoot = pRootTr.gameObject;
                pFill = pRootTr.Find("PlayerHpFill")?.GetComponent<Image>();
                pText = pRootTr.Find("PlayerHpText")?.GetComponent<Text>();
            }

            // 3. Unobtrusive Target Health indicator (above reticle, hidden until hit or aimed at damaged target)
            Transform tRootTr = centerRt.Find("TargetHpRoot");
            GameObject tRoot;
            Image tFill;
            Text tText;
            if (tRootTr == null)
            {
                tRoot = new GameObject("TargetHpRoot", typeof(RectTransform), typeof(Image));
                tRoot.transform.SetParent(centerRt, false);
                var bg = tRoot.GetComponent<Image>();
                bg.color = new Color(0.05f, 0.07f, 0.10f, 0.54f);
                bg.raycastTarget = false;
                var tr = bg.rectTransform;
                tr.anchoredPosition = new Vector2(0f, 68f);
                tr.sizeDelta = new Vector2(116f, 18f);

                var fillGo = new GameObject("TargetHpFill", typeof(RectTransform), typeof(Image));
                fillGo.transform.SetParent(tRoot.transform, false);
                tFill = fillGo.GetComponent<Image>();
                tFill.color = new Color(0.95f, 0.74f, 0.26f, 0.94f);
                tFill.raycastTarget = false;
                var fr = tFill.rectTransform;
                fr.anchorMin = Vector2.zero;
                fr.anchorMax = Vector2.one;
                fr.pivot = new Vector2(0f, 0.5f);
                fr.offsetMin = new Vector2(2f, 2f);
                fr.offsetMax = new Vector2(-2f, -2f);

                tText = CreateHudText(tRoot.GetComponent<RectTransform>(), "TargetHpText", font, 11, TextAnchor.MiddleCenter, FontStyle.Bold, new Vector2(112f, 16f));
                tText.color = new Color(0.96f, 0.98f, 1.00f, 0.96f);
                tText.rectTransform.anchorMin = Vector2.zero;
                tText.rectTransform.anchorMax = Vector2.one;
                tText.rectTransform.offsetMin = Vector2.zero;
                tText.rectTransform.offsetMax = Vector2.zero;
                tRoot.SetActive(false);
                changed = true;
            }
            else
            {
                tRoot = tRootTr.gameObject;
                tFill = tRootTr.Find("TargetHpFill")?.GetComponent<Image>();
                tText = tRootTr.Find("TargetHpText")?.GetComponent<Text>();
            }

            // 4. Brief numeric damage popup (-250) rising above central reticle
            Transform dmgTr = centerRt.Find("DamagePopupText");
            Text dmgTxt;
            if (dmgTr == null)
            {
                dmgTxt = CreateHudText(centerRt, "DamagePopupText", font, 16, TextAnchor.MiddleCenter, FontStyle.Bold, new Vector2(84f, 24f));
                dmgTxt.color = new Color(1.00f, 0.84f, 0.32f, 0.98f);
                dmgTxt.rectTransform.anchoredPosition = new Vector2(0f, 44f);
                ApplyDistanceOutline(dmgTxt.gameObject, ref changed);
                dmgTxt.gameObject.SetActive(false);
                changed = true;
            }
            else
            {
                dmgTxt = dmgTr.GetComponent<Text>();
            }

            bool refDirty = false;
            refDirty |= SetObjIfChanged(so, "damageVignetteImage", vigImg);
            refDirty |= SetObjIfChanged(so, "playerHpRoot", pRoot);
            refDirty |= SetObjIfChanged(so, "playerHpFillBar", pFill);
            refDirty |= SetObjIfChanged(so, "playerHpText", pText);
            refDirty |= SetObjIfChanged(so, "targetHpRoot", tRoot);
            refDirty |= SetObjIfChanged(so, "targetHpFillBar", tFill);
            refDirty |= SetObjIfChanged(so, "targetHpText", tText);
            refDirty |= SetObjIfChanged(so, "damagePopupText", dmgTxt);
            if (refDirty)
            {
                so.ApplyModifiedPropertiesWithoutUndo();
                changed = true;
            }
        }

        private static bool SetObjIfChanged(SerializedObject so, string propName, UnityEngine.Object target)
        {
            var p = so.FindProperty(propName);
            if (p == null || p.objectReferenceValue == target) return false;
            p.objectReferenceValue = target;
            return true;
        }

        private static TacticalArcGraphic CreateArcChild(RectTransform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TacticalArcGraphic));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = new Vector2(240f, 240f);
            var arc = go.GetComponent<TacticalArcGraphic>();
            arc.raycastTarget = false;
            return arc;
        }

        private static void ApplyDistanceOutline(GameObject go, ref bool changed)
        {
            var outline = go.GetComponent<Outline>();
            if (outline == null)
            {
                outline = go.AddComponent<Outline>();
                changed = true;
            }
            var oc = new Color(0f, 0f, 0f, 0.72f);
            var od = new Vector2(1.0f, -1.0f);
            if (outline.effectColor != oc) { outline.effectColor = oc; changed = true; }
            if (outline.effectDistance != od) { outline.effectDistance = od; changed = true; }
        }

        private static Text CreateHudText(RectTransform parent, string name, Font font, int fontSize, TextAnchor anchor, FontStyle style, Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text), typeof(Shadow));
            go.transform.SetParent(parent, false);
            var txt = go.GetComponent<Text>();
            txt.font = font;
            txt.fontSize = fontSize;
            txt.alignment = anchor;
            txt.fontStyle = style;
            txt.color = new Color(0.95f, 0.97f, 0.99f, 0.92f);
            txt.raycastTarget = false;
            txt.rectTransform.sizeDelta = size;
            var sh = go.GetComponent<Shadow>();
            sh.effectColor = new Color(0f, 0f, 0f, 0.72f);
            sh.effectDistance = new Vector2(1.2f, -1.2f);
            return txt;
        }

        private static bool EnsureBuildSettings()
        {
            var list = EditorBuildSettings.scenes.ToList();
            if (list.Any(s => s.path == ScenePath)) return false;
            list.Add(new EditorBuildSettingsScene(ScenePath, true));
            EditorBuildSettings.scenes = list.ToArray();
            return true;
        }

        private static Material EnsureUnlitMaterial(string path, Color color)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null) throw new InvalidOperationException("URP Unlit shader missing.");
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            bool created = mat == null;
            if (created) mat = new Material(shader);
            else if (mat.shader != shader) mat.shader = shader;
            mat.SetColor("_BaseColor", color);
            mat.enableInstancing = true;
            if (created) AssetDatabase.CreateAsset(mat, path);
            else EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material EnsureLitMaterial(string path, Color color)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) throw new InvalidOperationException("URP Lit shader missing.");
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            bool created = mat == null;
            if (created) mat = new Material(shader);
            else if (mat.shader != shader) mat.shader = shader;
            mat.SetColor("_BaseColor", color);
            mat.SetFloat("_Smoothness", 0.25f);
            mat.enableInstancing = true;
            if (created) AssetDatabase.CreateAsset(mat, path);
            else EditorUtility.SetDirty(mat);
            return mat;
        }

        private static void VerifyInvariants(Scene scene)
        {
            AudioListener[] listeners = UnityEngine.Object.FindObjectsByType<AudioListener>(FindObjectsInactive.Exclude);
            if (listeners.Length != 1)
                throw new InvalidOperationException($"CombatTest must have exactly 1 active AudioListener, found {listeners.Length}.");

            var targets = UnityEngine.Object.FindObjectsByType<TrainingTargetPractice>(FindObjectsInactive.Exclude);
            if (targets.Length != ExpectedTargetCount)
                throw new InvalidOperationException($"CombatTest expected {ExpectedTargetCount} practice targets, found {targets.Length}.");

            var ctrl = UnityEngine.Object.FindAnyObjectByType<CombatTrainingController>();
            if (ctrl == null || ctrl.VisualPool == null)
                throw new InvalidOperationException("CombatTest missing CombatTrainingController or ProjectileVisualPool.");

            var hud = UnityEngine.Object.FindAnyObjectByType<TacticalAimHud>();
            if (hud == null)
                throw new InvalidOperationException("CombatTest missing TacticalAimHud.");

            var legacyCombat = UnityEngine.Object.FindObjectsByType<CombatInteractionHud>(FindObjectsInactive.Include);
            if (legacyCombat.Length != 1)
                throw new InvalidOperationException($"CombatTest expected 1 CombatInteractionHud reference, found {legacyCombat.Length}.");

            var scenes = EditorBuildSettings.scenes;
            int idx = Array.FindIndex(scenes, s => s.path == ScenePath);
            if (idx != 7)
                throw new InvalidOperationException($"CombatTest expected at Build Settings index 7, found {idx}.");

            Debug.Log($"[IronFrontier.IF010] Invariants PASS (listeners={listeners.Length}, targets={targets.Length}, buildIdx={idx}, scene={scene.name}).");
        }
    }
}
