using System.IO;
using System.Linq;
using IronFrontier.Networking;
using IronFrontier.Presentation;
using IronFrontier.Simulation;
using IronFrontier.UI;
using Unity.Netcode;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace IronFrontier.Editor
{
    /// <summary>
    /// Idempotent Editor builder for IF-011 CombatNetworkTest.unity (Build Settings index 8)
    /// and AbramsCombatNetworkTank.prefab (with dedicated Layer 10 CombatHitbox BoxCollider).
    /// Suppresses legacy TrackedAimHud & TrackedNetworkStatusHud so exactly ONE clean
    /// MinimalDynamic HUD renders per client, matching offline CombatTest visually.
    /// </summary>
    public static class CombatNetworkTestSetup
    {
        public const string ScenePath = "Assets/IronFrontier/Scenes/CombatNetworkTest.unity";
        public const string SourceScenePath = "Assets/IronFrontier/Scenes/TrackedNetworkTest.unity";
        public const string SourcePrefabPath = "Assets/IronFrontier/Prefabs/AbramsTrackedNetworkTank.prefab";
        public const string PrefabPath = "Assets/IronFrontier/Prefabs/AbramsCombatNetworkTank.prefab";
        private const int EnvLayer = 9;
        private const int VehicleLayer = 10;

        [MenuItem("IronFrontier/Combat/Build Combat Network Test (IF-011)")]
        public static void BuildAndVerifyMenu() => BuildAndVerify();

        public static void BuildAndVerify()
        {
            bool changed = false;
            string projectRoot = Path.GetDirectoryName(Application.dataPath) ?? ".";

            // 1. Clone AbramsTrackedNetworkTank.prefab -> AbramsCombatNetworkTank.prefab + CombatNetworkVehicleAuthority + Layer 10 BoxCollider hitbox!
            if (!File.Exists(Path.Combine(projectRoot, PrefabPath)))
            {
                AssetDatabase.CopyAsset(SourcePrefabPath, PrefabPath);
                AssetDatabase.Refresh();
                changed = true;
            }
            GameObject prefabRoot = PrefabUtility.LoadPrefabContents(PrefabPath);
            bool prefabDirty = false;
            if (prefabRoot.GetComponent<CombatNetworkVehicleAuthority>() == null)
            {
                prefabRoot.AddComponent<CombatNetworkVehicleAuthority>();
                prefabDirty = true;
            }
            // Dedicated Layer 10 combat raycast hitbox matching visible Abrams hull + turret envelope (0..2.70 m Y, 3.90 m W, 7.80 m L).
            // Never enters groundMask (8,9) or obstacleMask (9) so SAT driving/suspension is completely unaffected.
            Transform hbTr = prefabRoot.transform.Find("CombatHitbox");
            if (hbTr == null)
            {
                var hbGo = new GameObject("CombatHitbox");
                hbGo.layer = VehicleLayer;
                hbGo.transform.SetParent(prefabRoot.transform, false);
                var box = hbGo.AddComponent<BoxCollider>();
                box.isTrigger = false;
                box.center = new Vector3(0f, 1.35f, 0f);
                box.size = new Vector3(3.90f, 2.70f, 7.80f);
                prefabDirty = true;
            }
            else
            {
                if (hbTr.gameObject.layer != VehicleLayer) { hbTr.gameObject.layer = VehicleLayer; prefabDirty = true; }
                var box = hbTr.GetComponent<BoxCollider>() ?? hbTr.gameObject.AddComponent<BoxCollider>();
                var c = new Vector3(0f, 1.35f, 0f);
                var s = new Vector3(3.90f, 2.70f, 7.80f);
                if (box.isTrigger || (box.center - c).sqrMagnitude > 0.0001f || (box.size - s).sqrMagnitude > 0.0001f)
                {
                    box.isTrigger = false;
                    box.center = c;
                    box.size = s;
                    prefabDirty = true;
                }
            }
            if (prefabDirty)
            {
                PrefabUtility.SaveAsPrefabAsset(prefabRoot, PrefabPath);
                changed = true;
            }
            PrefabUtility.UnloadPrefabContents(prefabRoot);
            GameObject combatTankPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);

            // 2. Clone TrackedNetworkTest.unity -> CombatNetworkTest.unity.
            if (!File.Exists(Path.Combine(projectRoot, ScenePath)))
            {
                Scene src = EditorSceneManager.OpenScene(SourceScenePath, OpenSceneMode.Single);
                EditorSceneManager.SaveScene(src, ScenePath);
                changed = true;
            }
            Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            // Wire PlayerPrefab on NetworkManager.
            var nm = UnityEngine.Object.FindAnyObjectByType<NetworkManager>();
            if (nm != null && nm.NetworkConfig.PlayerPrefab != combatTankPrefab)
            {
                nm.NetworkConfig.PlayerPrefab = combatTankPrefab;
                EditorUtility.SetDirty(nm);
                changed = true;
            }

            // Disable legacy TrackedAimHud and TrackedNetworkStatusHud so zero duplicate reticle or debug clutter appears.
            foreach (var legacyAim in UnityEngine.Object.FindObjectsByType<TrackedAimHud>(FindObjectsInactive.Include))
            {
                if (legacyAim.gameObject.activeSelf) { legacyAim.gameObject.SetActive(false); changed = true; }
            }
            foreach (var legacyNet in UnityEngine.Object.FindObjectsByType<TrackedNetworkStatusHud>(FindObjectsInactive.Include))
            {
                if (legacyNet.gameObject.activeSelf) { legacyNet.gameObject.SetActive(false); changed = true; }
            }

            // Match accepted offline CombatTest elevated TP camera + close-range aim-point convergence.
            var aimCam = UnityEngine.Object.FindAnyObjectByType<TrackedAimCameraController>();
            if (aimCam != null)
            {
                var cso = new SerializedObject(aimCam);
                changed |= SetFloatIfChanged(cso, "thirdPersonPivotHeight", 3.35f);
                changed |= SetFloatIfChanged(cso, "defaultDistance", 12.0f);
                changed |= SetFloatIfChanged(cso, "minDistance", 5.5f);
                changed |= SetFloatIfChanged(cso, "maxDistance", 22.0f);
                changed |= SetFloatIfChanged(cso, "gunnerLocalHeight", 1.18f);
                changed |= SetFloatIfChanged(cso, "gunnerLocalForward", 1.65f);
                changed |= SetBoolIfChanged(cso, "useAimPointConvergence", true);
                changed |= SetFloatIfChanged(cso, "minConvergenceDistanceM", 1.2f);
                changed |= SetFloatIfChanged(cso, "defaultAimPitchDeg", -1.0f);
                cso.ApplyModifiedPropertiesWithoutUndo();
            }

            // Ensure 6 practice targets (IDs 1..6, 500 HP, neutral team 0).
            GameObject targetsGo = GameObject.Find("CombatNetTargets");
            if (targetsGo == null) { targetsGo = new GameObject("CombatNetTargets"); changed = true; }
            Terrain terrain = Terrain.activeTerrain;
            Material standMat = AssetDatabase.LoadAssetAtPath<Material>(CombatTestSetup.TargetStandMatPath);
            Material panelMat = AssetDatabase.LoadAssetAtPath<Material>(CombatTestSetup.TargetPanelMatPath);
            Vector2[] coords = {
                new Vector2(0f, 18f), new Vector2(-10f, 22f), new Vector2(10f, 22f),
                new Vector2(-16f, 10f), new Vector2(16f, 10f), new Vector2(0f, -24f)
            };
            var targetList = new TrainingTargetPractice[coords.Length];
            for (int i = 0; i < coords.Length; i++)
            {
                string tName = $"NetTarget_{i + 1:00}";
                Transform tr = targetsGo.transform.Find(tName);
                GameObject root;
                if (tr == null) { root = new GameObject(tName); root.transform.SetParent(targetsGo.transform, false); changed = true; }
                else root = tr.gameObject;

                float y = terrain != null && terrain.terrainData != null
                    ? terrain.SampleHeight(new Vector3(coords[i].x, 0f, coords[i].y)) + terrain.transform.position.y
                    : 0f;
                Vector3 pos = new Vector3(coords[i].x, y, coords[i].y);
                if ((root.transform.position - pos).sqrMagnitude > 0.001f) { root.transform.position = pos; changed = true; }
                root.layer = EnvLayer;

                if (root.transform.Find("Stand") == null)
                {
                    var stand = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    stand.name = "Stand"; stand.layer = EnvLayer;
                    stand.transform.SetParent(root.transform, false);
                    stand.transform.localPosition = new Vector3(0f, 0.75f, 0f);
                    stand.transform.localScale = new Vector3(1.1f, 1.5f, 0.6f);
                    if (standMat != null) stand.GetComponent<Renderer>().sharedMaterial = standMat;
                    changed = true;
                }
                Transform pTr = root.transform.Find("Panel");
                GameObject panel;
                if (pTr == null)
                {
                    panel = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    panel.name = "Panel"; panel.layer = EnvLayer;
                    panel.transform.SetParent(root.transform, false);
                    panel.transform.localPosition = new Vector3(0f, 2.8f, 0f);
                    panel.transform.localScale = new Vector3(3.4f, 2.8f, 0.8f);
                    if (panelMat != null) panel.GetComponent<Renderer>().sharedMaterial = panelMat;
                    changed = true;
                }
                else panel = pTr.gameObject;

                var comp = root.GetComponent<TrainingTargetPractice>() ?? root.AddComponent<TrainingTargetPractice>();
                var cso = new SerializedObject(comp);
                cso.FindProperty("targetId").longValue = i + 1;
                cso.FindProperty("displayLabel").stringValue = $"Net Target {i + 1}";
                cso.FindProperty("maxHealth").intValue = DamageProfile.DefaultPracticeTargetMaxHealth;
                cso.FindProperty("targetRenderer").objectReferenceValue = panel.GetComponent<Renderer>();
                cso.ApplyModifiedPropertiesWithoutUndo();
                targetList[i] = comp;
            }

            // Ensure ProjectileVisualPool (64 slots).
            GameObject poolGo = GameObject.Find("CombatNetProjectilePool");
            if (poolGo == null) { poolGo = new GameObject("CombatNetProjectilePool"); changed = true; }
            var pool = poolGo.GetComponent<ProjectileVisualPool>() ?? poolGo.AddComponent<ProjectileVisualPool>();
            pool.ConfigureMaterials(
                AssetDatabase.LoadAssetAtPath<Material>(CombatTestSetup.TracerMatPath),
                AssetDatabase.LoadAssetAtPath<Material>(CombatTestSetup.ImpactTargetMatPath),
                AssetDatabase.LoadAssetAtPath<Material>(CombatTestSetup.ImpactEnvMatPath),
                WeaponProfile.DefaultPoolCapacity);

            // Ensure CombatNetworkSessionController.
            GameObject sessGo = GameObject.Find("CombatNetworkSession");
            if (sessGo == null)
            {
                sessGo = new GameObject("CombatNetworkSession", typeof(NetworkObject), typeof(CombatNetworkSessionController));
                changed = true;
            }
            var sess = sessGo.GetComponent<CombatNetworkSessionController>();
            var vehSess = UnityEngine.Object.FindAnyObjectByType<TrackedNetworkSessionController>();
            var sso = new SerializedObject(sess);
            sso.FindProperty("vehicleSession").objectReferenceValue = vehSess;
            sso.FindProperty("visualPool").objectReferenceValue = pool;
            var tArr = sso.FindProperty("targets");
            tArr.arraySize = targetList.Length;
            for (int i = 0; i < targetList.Length; i++) tArr.GetArrayElementAtIndex(i).objectReferenceValue = targetList[i];
            sso.ApplyModifiedPropertiesWithoutUndo();

            // Rebuild CombatNetworkHudCanvas idempotently whenever missing new MinimalDynamic parity fields.
            RebuildCombatNetHudIfNeeded(sess, vehSess, aimCam, ref changed);

            if (changed)
            {
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene, ScenePath);
            }

            bool buildChanged = EnsureBuildSettings();
            if (changed || buildChanged)
            {
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
            }

            Debug.Log($"[IronFrontier.IF011] CombatNetworkTestSetup.BuildAndVerify complete (sceneChanged={changed}, buildSettingsChanged={buildChanged}).");
        }

        private static void RebuildCombatNetHudIfNeeded(
            CombatNetworkSessionController sess,
            TrackedNetworkSessionController vehSess,
            TrackedAimCameraController aimCam,
            ref bool changed)
        {
            GameObject existing = GameObject.Find("CombatNetworkHudCanvas");
            if (existing != null && existing.transform.Find("DesiredCenterRoot/TargetHpRoot") != null &&
                existing.transform.Find("F9DiagPanel") != null)
            {
                return; // Already up-to-date and strictly idempotent!
            }
            if (existing != null)
            {
                UnityEngine.Object.DestroyImmediate(existing);
            }

            var canvasGo = new GameObject("CombatNetworkHudCanvas");
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 22;
            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            // Subtle received-damage vignette
            var vigGo = new GameObject("DamageVignette", typeof(RectTransform), typeof(Image));
            vigGo.transform.SetParent(canvasGo.transform, false);
            var vig = vigGo.GetComponent<Image>(); vig.raycastTarget = false;
            vig.rectTransform.anchorMin = Vector2.zero; vig.rectTransform.anchorMax = Vector2.one;
            vig.rectTransform.offsetMin = Vector2.zero; vig.rectTransform.offsetMax = Vector2.zero;
            vigGo.SetActive(false);

            // DesiredCenterRoot (center dot, hit marker, inward polygons, target HP bar, damage popup)
            var centerGo = new GameObject("DesiredCenterRoot", typeof(RectTransform));
            centerGo.transform.SetParent(canvasGo.transform, false);
            var centerRt = centerGo.GetComponent<RectTransform>();
            centerRt.anchorMin = new Vector2(0.5f, 0.5f); centerRt.anchorMax = new Vector2(0.5f, 0.5f);
            centerRt.sizeDelta = new Vector2(260f, 220f);

            var dotGo = new GameObject("CenterDotImage", typeof(RectTransform), typeof(Image));
            dotGo.transform.SetParent(centerRt, false);
            var dotImg = dotGo.GetComponent<Image>(); dotImg.raycastTarget = false;
            dotImg.rectTransform.sizeDelta = new Vector2(10f, 10f);

            var hmGo = new GameObject("HitMarkerRoot", typeof(RectTransform), typeof(Image));
            hmGo.transform.SetParent(centerRt, false);
            var hmImg = hmGo.GetComponent<Image>(); hmImg.raycastTarget = false;
            hmImg.rectTransform.sizeDelta = new Vector2(56f, 56f);
            hmGo.SetActive(false);

            // Left inward-pointing reload polygon
            var reloadBg = CreatePointer(centerRt, "ReloadBacking", new Vector2(TacticalAimHud.MinimalReloadOffsetX, 0f), new Vector2(54f, 22f), pointRight: true);
            var reloadTxt = CreateText(centerRt, "ReloadText", font, 13, TextAnchor.MiddleCenter, FontStyle.Normal, new Vector2(46f, 22f), new Vector2(TacticalAimHud.MinimalReloadOffsetX - 3f, 0f), TacticalAimHud.MinYellowColor, true);
            reloadBg.gameObject.SetActive(false); reloadTxt.gameObject.SetActive(false);

            // Right inward-pointing distance polygon
            var distBg = CreatePointer(centerRt, "DistanceBacking", new Vector2(TacticalAimHud.MinimalDistanceOffsetX, 0f), new Vector2(64f, 22f), pointRight: false);
            var distTxt = CreateText(centerRt, "DistanceText", font, 13, TextAnchor.MiddleCenter, FontStyle.Normal, new Vector2(56f, 22f), new Vector2(TacticalAimHud.MinimalDistanceOffsetX + 3f, 0f), new Color(0.95f, 0.97f, 0.99f, 0.94f), true);
            distBg.gameObject.SetActive(false); distTxt.gameObject.SetActive(false);

            // Target / enemy vehicle HP bar above reticle
            var tRoot = new GameObject("TargetHpRoot", typeof(RectTransform), typeof(Image));
            tRoot.transform.SetParent(centerRt, false);
            var tBg = tRoot.GetComponent<Image>(); tBg.color = new Color(0.05f, 0.07f, 0.10f, 0.54f); tBg.raycastTarget = false;
            tBg.rectTransform.anchoredPosition = new Vector2(0f, 68f); tBg.rectTransform.sizeDelta = new Vector2(116f, 18f);
            var tFillGo = new GameObject("TargetHpFill", typeof(RectTransform), typeof(Image));
            tFillGo.transform.SetParent(tRoot.transform, false);
            var tFill = tFillGo.GetComponent<Image>(); tFill.raycastTarget = false;
            tFill.rectTransform.anchorMin = Vector2.zero; tFill.rectTransform.anchorMax = Vector2.one;
            tFill.rectTransform.pivot = new Vector2(0f, 0.5f);
            tFill.rectTransform.offsetMin = new Vector2(2f, 2f); tFill.rectTransform.offsetMax = new Vector2(-2f, -2f);
            var tTxt = CreateText(tRoot.GetComponent<RectTransform>(), "TargetHpText", font, 11, TextAnchor.MiddleCenter, FontStyle.Bold, new Vector2(112f, 16f), Vector2.zero, Color.white, false);
            tTxt.rectTransform.anchorMin = Vector2.zero; tTxt.rectTransform.anchorMax = Vector2.one;
            tTxt.rectTransform.offsetMin = Vector2.zero; tTxt.rectTransform.offsetMax = Vector2.zero;
            tRoot.SetActive(false);

            var popTxt = CreateText(centerRt, "DamagePopupText", font, 16, TextAnchor.MiddleCenter, FontStyle.Bold, new Vector2(84f, 24f), new Vector2(0f, 44f), new Color(1f, 0.84f, 0.32f, 0.98f), true);
            popTxt.gameObject.SetActive(false);

            // Moving 40-dot barrel reticle directly under canvas (projected in screen pixels)
            var barrelGo = new GameObject("BarrelRingRoot", typeof(RectTransform), typeof(CanvasRenderer), typeof(MinimalReticleRingGraphic));
            barrelGo.transform.SetParent(canvasGo.transform, false);
            var ring = barrelGo.GetComponent<MinimalReticleRingGraphic>(); ring.raycastTarget = false;
            ring.rectTransform.anchorMin = new Vector2(0.5f, 0.5f); ring.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            ring.rectTransform.sizeDelta = new Vector2(60f, 60f);

            // Unobstructed Player HP bar bottom-left (above speed readout)
            var hpBgGo = new GameObject("PlayerHpBarBg", typeof(RectTransform), typeof(Image));
            hpBgGo.transform.SetParent(canvasGo.transform, false);
            var hpBg = hpBgGo.GetComponent<Image>(); hpBg.color = new Color(0.05f, 0.07f, 0.10f, 0.50f); hpBg.raycastTarget = false;
            hpBg.rectTransform.anchorMin = Vector2.zero; hpBg.rectTransform.anchorMax = Vector2.zero; hpBg.rectTransform.pivot = Vector2.zero;
            hpBg.rectTransform.anchoredPosition = new Vector2(24f, 52f); hpBg.rectTransform.sizeDelta = new Vector2(180f, 20f);
            var hpFillGo = new GameObject("PlayerHpFill", typeof(RectTransform), typeof(Image));
            hpFillGo.transform.SetParent(hpBgGo.transform, false);
            var hpFill = hpFillGo.GetComponent<Image>(); hpFill.color = new Color(0.36f, 0.86f, 0.50f, 0.94f); hpFill.raycastTarget = false;
            hpFill.rectTransform.anchorMin = Vector2.zero; hpFill.rectTransform.anchorMax = Vector2.one;
            hpFill.rectTransform.pivot = new Vector2(0f, 0.5f);
            hpFill.rectTransform.offsetMin = new Vector2(2f, 2f); hpFill.rectTransform.offsetMax = new Vector2(-2f, -2f);
            var hpTxt = CreateText(hpBgGo.GetComponent<RectTransform>(), "PlayerHpText", font, 12, TextAnchor.MiddleCenter, FontStyle.Bold, new Vector2(176f, 18f), Vector2.zero, Color.white, false);
            hpTxt.text = "1000 / 1000";
            hpTxt.rectTransform.anchorMin = Vector2.zero; hpTxt.rectTransform.anchorMax = Vector2.one;
            hpTxt.rectTransform.offsetMin = Vector2.zero; hpTxt.rectTransform.offsetMax = Vector2.zero;

            // Clean minimal corner labels matching offline CombatTest
            var topTxt = CreateCornerText(canvasGo.GetComponent<RectTransform>(), "CornerTopText", font, 14, TextAnchor.UpperLeft, FontStyle.Normal, new Vector2(0f, 1f), new Vector2(24f, -20f), new Vector2(560f, 24f));
            var spdTxt = CreateCornerText(canvasGo.GetComponent<RectTransform>(), "CornerSpeedText", font, 14, TextAnchor.LowerLeft, FontStyle.Normal, new Vector2(0f, 0f), new Vector2(24f, 20f), new Vector2(160f, 24f));
            var statTxt = CreateCornerText(canvasGo.GetComponent<RectTransform>(), "CornerStatsText", font, 15, TextAnchor.LowerRight, FontStyle.Bold, new Vector2(1f, 0f), new Vector2(-24f, 42f), new Vector2(260f, 24f));

            // Collapsible F9 Diagnostics panel (hidden by default!)
            var f9Go = new GameObject("F9DiagPanel", typeof(RectTransform), typeof(Image));
            f9Go.transform.SetParent(canvasGo.transform, false);
            var f9Bg = f9Go.GetComponent<Image>(); f9Bg.color = new Color(0.05f, 0.07f, 0.10f, 0.78f); f9Bg.raycastTarget = false;
            var f9Rt = f9Bg.rectTransform;
            f9Rt.anchorMin = new Vector2(0f, 1f); f9Rt.anchorMax = new Vector2(0f, 1f); f9Rt.pivot = new Vector2(0f, 1f);
            f9Rt.anchoredPosition = new Vector2(24f, -54f); f9Rt.sizeDelta = new Vector2(380f, 148f);
            var f9Txt = CreateText(f9Rt, "F9DiagText", font, 13, TextAnchor.UpperLeft, FontStyle.Normal, new Vector2(360f, 132f), Vector2.zero, new Color(0.92f, 0.96f, 0.99f, 0.95f), false);
            f9Txt.rectTransform.anchorMin = Vector2.zero; f9Txt.rectTransform.anchorMax = Vector2.one;
            f9Txt.rectTransform.offsetMin = new Vector2(10f, 8f); f9Txt.rectTransform.offsetMax = new Vector2(-10f, -8f);
            f9Go.SetActive(false);

            var hud = canvasGo.AddComponent<CombatNetworkHud>();
            var hso = new SerializedObject(hud);
            hso.FindProperty("session").objectReferenceValue = sess;
            hso.FindProperty("vehicleSession").objectReferenceValue = vehSess;
            hso.FindProperty("aimCamera").objectReferenceValue = aimCam;
            hso.FindProperty("desiredCenterRoot").objectReferenceValue = centerRt;
            hso.FindProperty("centerDotImage").objectReferenceValue = dotImg;
            hso.FindProperty("barrelRingRoot").objectReferenceValue = ring.rectTransform;
            hso.FindProperty("ringGraphic").objectReferenceValue = ring;
            hso.FindProperty("hitMarkerRoot").objectReferenceValue = hmImg.rectTransform;
            hso.FindProperty("hitMarkerImage").objectReferenceValue = hmImg;
            hso.FindProperty("reloadBacking").objectReferenceValue = reloadBg;
            hso.FindProperty("reloadText").objectReferenceValue = reloadTxt;
            hso.FindProperty("distanceBacking").objectReferenceValue = distBg;
            hso.FindProperty("distanceText").objectReferenceValue = distTxt;
            hso.FindProperty("hpFillBar").objectReferenceValue = hpFill;
            hso.FindProperty("hpText").objectReferenceValue = hpTxt;
            hso.FindProperty("targetHpRoot").objectReferenceValue = tRoot;
            hso.FindProperty("targetHpFillBar").objectReferenceValue = tFill;
            hso.FindProperty("targetHpText").objectReferenceValue = tTxt;
            hso.FindProperty("damagePopupText").objectReferenceValue = popTxt;
            hso.FindProperty("damageVignette").objectReferenceValue = vig;
            hso.FindProperty("cornerTopText").objectReferenceValue = topTxt;
            hso.FindProperty("cornerSpeedText").objectReferenceValue = spdTxt;
            hso.FindProperty("cornerStatsText").objectReferenceValue = statTxt;
            hso.FindProperty("f9DiagPanel").objectReferenceValue = f9Go;
            hso.FindProperty("f9DiagText").objectReferenceValue = f9Txt;
            hso.ApplyModifiedPropertiesWithoutUndo();
            changed = true;
        }

        private static InwardPointerPillGraphic CreatePointer(RectTransform parent, string name, Vector2 pos, Vector2 size, bool pointRight)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(InwardPointerPillGraphic));
            go.transform.SetParent(parent, false);
            var p = go.GetComponent<InwardPointerPillGraphic>();
            p.raycastTarget = false;
            p.color = new Color(0.05f, 0.07f, 0.10f, 0.48f);
            p.SetDirection(pointRight);
            p.rectTransform.anchoredPosition = pos;
            p.rectTransform.sizeDelta = size;
            return p;
        }

        private static Text CreateText(RectTransform parent, string name, Font font, int size, TextAnchor anchor, FontStyle style, Vector2 rectSize, Vector2 pos, Color col, bool outline)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text), typeof(Shadow));
            go.transform.SetParent(parent, false);
            var t = go.GetComponent<Text>();
            t.font = font; t.fontSize = size; t.alignment = anchor; t.fontStyle = style; t.color = col; t.raycastTarget = false;
            t.rectTransform.sizeDelta = rectSize; t.rectTransform.anchoredPosition = pos;
            var sh = go.GetComponent<Shadow>(); sh.effectColor = new Color(0f, 0f, 0f, 0.72f); sh.effectDistance = new Vector2(1f, -1f);
            if (outline)
            {
                var ol = go.AddComponent<Outline>(); ol.effectColor = new Color(0f, 0f, 0f, 0.72f); ol.effectDistance = new Vector2(1f, -1f);
            }
            return t;
        }

        private static Text CreateCornerText(RectTransform parent, string name, Font font, int size, TextAnchor anchor, FontStyle style, Vector2 cornerAnchor, Vector2 pos, Vector2 rectSize)
        {
            var t = CreateText(parent, name, font, size, anchor, style, rectSize, pos, new Color(0.94f, 0.96f, 0.98f, 0.88f), false);
            t.rectTransform.anchorMin = cornerAnchor; t.rectTransform.anchorMax = cornerAnchor; t.rectTransform.pivot = cornerAnchor;
            return t;
        }

        private static bool SetFloatIfChanged(SerializedObject so, string prop, float val)
        {
            var p = so.FindProperty(prop);
            if (p == null || Mathf.Abs(p.floatValue - val) <= 0.0001f) return false;
            p.floatValue = val;
            return true;
        }

        private static bool SetBoolIfChanged(SerializedObject so, string prop, bool val)
        {
            var p = so.FindProperty(prop);
            if (p == null || p.boolValue == val) return false;
            p.boolValue = val;
            return true;
        }

        private static bool EnsureBuildSettings()
        {
            var list = EditorBuildSettings.scenes.ToList();
            if (list.Any(s => s.path == ScenePath)) return false;
            list.Add(new EditorBuildSettingsScene(ScenePath, true));
            EditorBuildSettings.scenes = list.ToArray();
            return true;
        }
    }
}
