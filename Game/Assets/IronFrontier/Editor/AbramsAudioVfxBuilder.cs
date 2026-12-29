using System;
using System.IO;
using System.Reflection;
using IronFrontier.Input;
using IronFrontier.Networking;
using IronFrontier.Presentation;
using IronFrontier.Simulation;
using IronFrontier.UI;
using Unity.Netcode;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace IronFrontier.Editor
{
    /// <summary>
    /// Idempotent Editor builder for IF-009 / v0.16 Abrams audio &amp; environmental VFX integration.
    /// Configures the 14 Design A audio clip importers, procedural soft dust texture + URP particle material,
    /// Unity AudioMixer asset (via documented Editor API reflection — zero guessed YAML),
    /// AbramsAudioProfile, AbramsVfxProfile, prefab rigs, and TrackedAimTest + TrackedNetworkTest bindings.
    ///
    /// Strictly preserves TrackedNetworkPlaceholderTank.prefab, legacy scenes, ModelOffset = -0.557 m,
    /// Agile C handling, and the single AudioListener invariant.
    /// </summary>
    public static class AbramsAudioVfxBuilder
    {
        public const string BaseDir = AbramsPrefabBuilder.BaseDir;
        public const string AudioDir = BaseDir + "/Audio";
        public const string VfxDir = BaseDir + "/Vfx";
        public const string AudioProfilePath = AudioDir + "/AbramsAudioProfile.asset";
        public const string VfxProfilePath = VfxDir + "/AbramsVfxProfile.asset";
        public const string MixerPath = AudioDir + "/VehicleAudioMixer.mixer";
        public const string DustTexPath = VfxDir + "/Tex_TankDustParticle.png";
        public const string DustMatPath = VfxDir + "/Mat_TankDustParticle.mat";
        public const string VisualPrefabPath = AbramsPrefabBuilder.VisualPrefabPath;
        public const string NetworkPrefabPath = AbramsPrefabBuilder.NetworkPrefabPath;

        [MenuItem("IronFrontier/Vehicles/Build and Validate Abrams Audio & VFX (IF-009)")]
        public static void BuildAndVerifyMenu() => BuildAndVerify();

        public static void BuildAndVerify()
        {
            Directory.CreateDirectory(AudioDir);
            Directory.CreateDirectory(VfxDir);

            ConfigureAudioImporters();
            AudioMixer mixerAsset = TryCreateOrLoadAudioMixer(
                out AudioMixerGroup masterGrp,
                out AudioMixerGroup engineGrp,
                out AudioMixerGroup mechGrp,
                out AudioMixerGroup surfGrp,
                out AudioMixerGroup impGrp);

            Material dustMat = EnsureDustParticleMaterial();
            TrackedVehicleAudioProfile audioProfile = EnsureAudioProfile();
            TrackedVehicleVfxProfile vfxProfile = EnsureVfxProfile();

            UpdateVisualPrefab(audioProfile, vfxProfile, dustMat);
            UpdateNetworkPrefab();

            EnsureSceneAudioVfxSetup(
                TrackedAimTestSetup.ScenePath,
                mixerAsset, masterGrp, engineGrp, mechGrp, surfGrp, impGrp,
                rebindOfflineAdapter: true);
            EnsureSceneAudioVfxSetup(
                TrackedNetworkTestSetup.TrackedNetworkTestScenePath,
                mixerAsset, masterGrp, engineGrp, mechGrp, surfGrp, impGrp,
                rebindOfflineAdapter: false);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            VerifyReferencesAndInvariants();
            Debug.Log("[IronFrontier.IF009] AbramsAudioVfxBuilder.BuildAndVerify complete.");
        }

        private static void ConfigureAudioImporters()
        {
            var specs = new[]
            {
                // Short one-shots: instant zero-latency playback, tiny memory footprint.
                ("abrams_obstacle_thud_01.wav", AudioClipLoadType.DecompressOnLoad, AudioCompressionFormat.PCM, 24000, 1.0f),
                ("abrams_obstacle_thud_02.wav", AudioClipLoadType.DecompressOnLoad, AudioCompressionFormat.PCM, 24000, 1.0f),
                ("abrams_suspension_creak_01.wav", AudioClipLoadType.DecompressOnLoad, AudioCompressionFormat.PCM, 24000, 1.0f),
                ("abrams_suspension_creak_02.wav", AudioClipLoadType.DecompressOnLoad, AudioCompressionFormat.PCM, 24000, 1.0f),

                // Core engine & track loops: crisp ADPCM decompressed for low CPU overhead & tight looping.
                ("abrams_turbine_idle_loop.wav", AudioClipLoadType.DecompressOnLoad, AudioCompressionFormat.ADPCM, 32000, 0.7f),
                ("abrams_turbine_load_loop.wav", AudioClipLoadType.DecompressOnLoad, AudioCompressionFormat.ADPCM, 32000, 0.7f),
                ("abrams_track_roll_loop.wav", AudioClipLoadType.DecompressOnLoad, AudioCompressionFormat.ADPCM, 32000, 0.7f),

                // Servos: preserve 44.1 kHz high-frequency whine detail (>2.5 kHz).
                ("abrams_turret_servo_loop.wav", AudioClipLoadType.DecompressOnLoad, AudioCompressionFormat.ADPCM, 44100, 0.7f),
                ("abrams_barrel_servo_loop.wav", AudioClipLoadType.DecompressOnLoad, AudioCompressionFormat.ADPCM, 44100, 0.7f),

                // Longer startup/shutdown & surface loops: Vorbis CompressedInMemory to keep shared RAM well below 4 MiB.
                ("abrams_engine_startup.wav", AudioClipLoadType.CompressedInMemory, AudioCompressionFormat.Vorbis, 32000, 0.55f),
                ("abrams_engine_shutdown.wav", AudioClipLoadType.CompressedInMemory, AudioCompressionFormat.Vorbis, 32000, 0.55f),
                ("abrams_surface_dry_earth_loop.wav", AudioClipLoadType.CompressedInMemory, AudioCompressionFormat.Vorbis, 32000, 0.55f),
                ("abrams_surface_concrete_loop.wav", AudioClipLoadType.CompressedInMemory, AudioCompressionFormat.Vorbis, 32000, 0.55f),
                ("abrams_surface_grass_loop.wav", AudioClipLoadType.CompressedInMemory, AudioCompressionFormat.Vorbis, 32000, 0.55f),
            };

            foreach (var (file, loadType, format, sampleRate, quality) in specs)
            {
                string path = $"{AudioDir}/{file}";
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
                var imp = AssetImporter.GetAtPath(path) as AudioImporter;
                if (imp == null) throw new FileNotFoundException($"Missing AudioImporter at {path}");

                var settings = imp.defaultSampleSettings;
                bool dirty = !imp.forceToMono ||
                             imp.loadInBackground ||
                             settings.loadType != loadType ||
                             settings.compressionFormat != format ||
                             settings.sampleRateSetting != AudioSampleRateSetting.OverrideSampleRate ||
                             settings.sampleRateOverride != (uint)sampleRate ||
                             (format == AudioCompressionFormat.Vorbis && Mathf.Abs(settings.quality - quality) > 0.01f);

                if (dirty)
                {
                    imp.forceToMono = true;
                    imp.loadInBackground = false;
                    settings.loadType = loadType;
                    settings.compressionFormat = format;
                    settings.sampleRateSetting = AudioSampleRateSetting.OverrideSampleRate;
                    settings.sampleRateOverride = (uint)sampleRate;
                    settings.quality = quality;
                    settings.preloadAudioData = true;
                    imp.defaultSampleSettings = settings;
                    imp.SaveAndReimport();
                }
            }
        }

        private static AudioMixer TryCreateOrLoadAudioMixer(
            out AudioMixerGroup masterGrp,
            out AudioMixerGroup engineGrp,
            out AudioMixerGroup mechGrp,
            out AudioMixerGroup surfGrp,
            out AudioMixerGroup impGrp)
        {
            masterGrp = engineGrp = mechGrp = surfGrp = impGrp = null;
            AudioMixer existing = AssetDatabase.LoadAssetAtPath<AudioMixer>(MixerPath);
            if (existing == null || existing.FindMatchingGroups("Engine").Length == 0 || !AllFiveParamsExposed(existing))
            {
                try
                {
                    Type ctrlType = Type.GetType("UnityEditor.Audio.AudioMixerController, UnityEditor.CoreModule");
                    if (ctrlType == null) ctrlType = Type.GetType("UnityEditor.Audio.AudioMixerController, UnityEditor");
                    MethodInfo createMethod = ctrlType?.GetMethod("CreateMixerControllerAtPath", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string) }, null);
                    if (existing == null && createMethod != null)
                    {
                        existing = createMethod.Invoke(null, new object[] { MixerPath }) as AudioMixer;
                    }

                    if (existing != null && ctrlType != null)
                    {
                        PropertyInfo masterProp = ctrlType.GetProperty("masterGroup", BindingFlags.Public | BindingFlags.Instance);
                        object masterObj = masterProp?.GetValue(existing);
                        MethodInfo createGroup = ctrlType.GetMethod("CreateNewGroup", BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(string), typeof(bool) }, null);
                        MethodInfo addChild = ctrlType.GetMethod("AddChildToParent", BindingFlags.Public | BindingFlags.Instance);
                        MethodInfo addToView = ctrlType.GetMethod("AddGroupToCurrentView", BindingFlags.Public | BindingFlags.Instance);
                        MethodInfo exposeMethod = ctrlType.GetMethod("AddExposedParameter", BindingFlags.Public | BindingFlags.Instance);
                        MethodInfo renameExpose = ctrlType.GetMethod("SetExposedParameterName", BindingFlags.Public | BindingFlags.Instance);

                        if (masterObj != null && createGroup != null && addChild != null)
                        {
                            // Expose Master volume parameter
                            TryExposeVolume(existing, masterObj, VehicleAudioMixer.MasterVolumeParam, exposeMethod);

                            string[] names = { "Engine", "Mechanical", "Surfaces", "Impacts" };
                            string[] paramNames =
                            {
                                VehicleAudioMixer.EngineVolumeParam,
                                VehicleAudioMixer.MechanicalVolumeParam,
                                VehicleAudioMixer.SurfaceVolumeParam,
                                VehicleAudioMixer.ImpactVolumeParam
                            };
                            for (int i = 0; i < names.Length; i++)
                            {
                                var found = existing.FindMatchingGroups(names[i]);
                                object grpObj;
                                if (found != null && found.Length > 0)
                                {
                                    grpObj = found[0];
                                }
                                else
                                {
                                    grpObj = createGroup.Invoke(existing, new object[] { names[i], false });
                                    if (grpObj == null) continue;
                                    var acParams = addChild.GetParameters();
                                    if (acParams.Length == 2 && acParams[0].Name != null && acParams[0].Name.ToLowerInvariant().Contains("parent"))
                                        addChild.Invoke(existing, new[] { masterObj, grpObj });
                                    else
                                        addChild.Invoke(existing, new[] { grpObj, masterObj });
                                    if (addToView != null)
                                    {
                                        try { addToView.Invoke(existing, new[] { grpObj }); } catch { }
                                    }
                                }
                                TryExposeVolume(existing, grpObj, paramNames[i], exposeMethod);
                            }
                            RenameExposedParametersByVolumeGuid(existing);
                            EditorUtility.SetDirty(existing);
                            AssetDatabase.SaveAssets();
                            Debug.Log($"[IronFrontier.IF009] Configured Unity AudioMixer groups & exposed params at {MixerPath}");
                        }
                        else
                        {
                            Debug.LogWarning($"[IronFrontier.IF009] AudioMixerController reflection missing master={masterObj != null} create={createGroup != null} addChild={addChild != null}");
                        }
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[IronFrontier.IF009] AudioMixerController setup warning ({ex.InnerException?.Message ?? ex.Message}); linear fallback remains active.");
                }
            }

            if (existing != null)
            {
                AudioMixerGroup[] masters = existing.FindMatchingGroups("Master");
                if (masters != null && masters.Length > 0) masterGrp = masters[0];
                AudioMixerGroup[] eng = existing.FindMatchingGroups("Engine");
                if (eng != null && eng.Length > 0) engineGrp = eng[0];
                AudioMixerGroup[] mech = existing.FindMatchingGroups("Mechanical");
                if (mech != null && mech.Length > 0) mechGrp = mech[0];
                AudioMixerGroup[] surf = existing.FindMatchingGroups("Surfaces");
                if (surf != null && surf.Length > 0) surfGrp = surf[0];
                AudioMixerGroup[] imp = existing.FindMatchingGroups("Impacts");
                if (imp != null && imp.Length > 0) impGrp = imp[0];
            }
            return existing;
        }

        private static bool AllFiveParamsExposed(AudioMixer mixer)
        {
            if (mixer == null) return false;
            var so = new SerializedObject(mixer);
            SerializedProperty list = so.FindProperty("m_ExposedParameters");
            if (list == null || list.arraySize < 5) return false;
            string[] needed =
            {
                VehicleAudioMixer.MasterVolumeParam,
                VehicleAudioMixer.EngineVolumeParam,
                VehicleAudioMixer.MechanicalVolumeParam,
                VehicleAudioMixer.SurfaceVolumeParam,
                VehicleAudioMixer.ImpactVolumeParam
            };
            foreach (string n in needed)
            {
                bool found = false;
                for (int i = 0; i < list.arraySize; i++)
                {
                    if (list.GetArrayElementAtIndex(i).FindPropertyRelative("name")?.stringValue == n)
                    {
                        found = true;
                        break;
                    }
                }
                if (!found) return false;
            }
            return true;
        }

        private static void RenameExposedParametersByVolumeGuid(AudioMixer mixer)
        {
            var groupToParam = new[]
            {
                ("Master", VehicleAudioMixer.MasterVolumeParam),
                ("Engine", VehicleAudioMixer.EngineVolumeParam),
                ("Mechanical", VehicleAudioMixer.MechanicalVolumeParam),
                ("Surfaces", VehicleAudioMixer.SurfaceVolumeParam),
                ("Impacts", VehicleAudioMixer.ImpactVolumeParam)
            };

            Type ctrlType = mixer.GetType();
            PropertyInfo expProp = ctrlType.GetProperty("exposedParameters", BindingFlags.Public | BindingFlags.Instance);
            if (!(expProp?.GetValue(mixer) is Array arr) || arr.Length == 0) return;

            bool changed = false;
            foreach (var (groupName, targetParam) in groupToParam)
            {
                AudioMixerGroup[] grps = mixer.FindMatchingGroups(groupName);
                if (grps == null || grps.Length == 0) continue;
                MethodInfo getGuid = grps[0].GetType().GetMethod("GetGUIDForVolume", BindingFlags.Public | BindingFlags.Instance);
                object volGuid = getGuid?.Invoke(grps[0], null);
                if (volGuid == null) continue;

                for (int i = 0; i < arr.Length; i++)
                {
                    object elem = arr.GetValue(i);
                    if (elem == null) continue;
                    FieldInfo guidField = elem.GetType().GetField("guid", BindingFlags.Public | BindingFlags.Instance);
                    FieldInfo nameField = elem.GetType().GetField("name", BindingFlags.Public | BindingFlags.Instance);
                    object elemGuid = guidField?.GetValue(elem);
                    if (elemGuid != null && elemGuid.Equals(volGuid) && nameField != null)
                    {
                        string curName = nameField.GetValue(elem) as string;
                        if (curName != targetParam)
                        {
                            nameField.SetValue(elem, targetParam);
                            arr.SetValue(elem, i); // struct-safe writeback
                            changed = true;
                        }
                        break;
                    }
                }
            }

            if (changed)
            {
                expProp.SetValue(mixer, arr);
                EditorUtility.SetDirty(mixer);
                Debug.Log("[IronFrontier.IF009] Renamed 5 AudioMixer exposed volume parameters cleanly via AudioMixerController.exposedParameters.");
            }
        }

        private static string ReadSerializedGuidHex(SerializedProperty guidProp)
        {
            if (guidProp == null) return null;
            if (guidProp.propertyType == SerializedPropertyType.String) return guidProp.stringValue;
            // GUID serialized as 4 uints (data[0]..data[3]) in nibble-swapped Unity internal order or string
            var sb = new System.Text.StringBuilder(32);
            for (int d = 0; d < 4; d++)
            {
                SerializedProperty dp = guidProp.FindPropertyRelative($"data[{d}]");
                if (dp == null) return null;
                uint v = (uint)dp.intValue;
                for (int shift = 0; shift < 32; shift += 4)
                {
                    sb.Append(((v >> shift) & 0xFu).ToString("x"));
                }
            }
            return sb.ToString();
        }

        private static void TryExposeVolume(AudioMixer mixer, object groupObj, string paramName, MethodInfo addExposed)
        {
            if (groupObj == null || addExposed == null) return;
            try
            {
                var grpSo = new SerializedObject((UnityEngine.Object)groupObj);
                string volGuid = grpSo.FindProperty("m_Volume")?.stringValue;
                var mixSo = new SerializedObject(mixer);
                SerializedProperty list = mixSo.FindProperty("m_ExposedParameters");
                if (list != null && !string.IsNullOrEmpty(volGuid))
                {
                    for (int i = 0; i < list.arraySize; i++)
                    {
                        var elem = list.GetArrayElementAtIndex(i);
                        if (string.Equals(ReadSerializedGuidHex(elem.FindPropertyRelative("guid")), volGuid, StringComparison.OrdinalIgnoreCase) ||
                            elem.FindPropertyRelative("name")?.stringValue == paramName)
                        {
                            return; // already exposed
                        }
                    }
                }

                MethodInfo getGuid = groupObj.GetType().GetMethod("GetGUIDForVolume", BindingFlags.Public | BindingFlags.Instance);
                object guid = getGuid?.Invoke(groupObj, null);
                Type pathType = Type.GetType("UnityEditor.Audio.AudioGroupParameterPath, UnityEditor.CoreModule")
                                ?? Type.GetType("UnityEditor.Audio.AudioGroupParameterPath, UnityEditor");
                if (guid == null || pathType == null) return;
                object pathObj = Activator.CreateInstance(pathType, new[] { groupObj, guid });
                addExposed.Invoke(mixer, new[] { pathObj });
            }
            catch
            {
                // Non-fatal: VehicleAudioMixer automatically falls back to linear bus scaling.
            }
        }

        private static Material EnsureDustParticleMaterial()
        {
            if (!File.Exists(DustTexPath))
            {
                const int size = 64;
                var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
                float c = (size - 1) * 0.5f;
                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        float dx = (x - c) / c;
                        float dy = (y - c) / c;
                        float d = Mathf.Sqrt(dx * dx + dy * dy);
                        float a = Mathf.Clamp01(1f - d);
                        a = a * a * (3f - 2f * a); // smooth radial cloud falloff
                        tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                    }
                }
                tex.Apply();
                File.WriteAllBytes(DustTexPath, tex.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(tex);
                AssetDatabase.ImportAsset(DustTexPath, ImportAssetOptions.ForceSynchronousImport);
            }

            var ti = AssetImporter.GetAtPath(DustTexPath) as TextureImporter;
            if (ti != null && (!ti.alphaIsTransparency || ti.wrapMode != TextureWrapMode.Clamp || ti.isReadable))
            {
                ti.textureType = TextureImporterType.Default;
                ti.alphaSource = TextureImporterAlphaSource.FromInput;
                ti.alphaIsTransparency = true;
                ti.wrapMode = TextureWrapMode.Clamp;
                ti.mipmapEnabled = true;
                ti.isReadable = false;
                ti.textureCompression = TextureImporterCompression.Compressed;
                ti.SaveAndReimport();
            }

            Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (shader == null) throw new InvalidOperationException("URP Particles/Unlit shader not found.");

            var mat = AssetDatabase.LoadAssetAtPath<Material>(DustMatPath);
            bool created = mat == null;
            if (created) mat = new Material(shader);
            else if (mat.shader != shader) mat.shader = shader;

            mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(DustTexPath));
            mat.SetColor("_BaseColor", Color.white);
            // Transparent alpha blend (Surface = 1, Blend = 0 Alpha)
            mat.SetFloat("_Surface", 1f);
            mat.SetFloat("_Blend", 0f);
            mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            mat.SetFloat("_ZWrite", 0f);
            mat.SetFloat("_SoftParticlesEnabled", 0f);
            mat.renderQueue = (int)RenderQueue.Transparent;
            mat.enableInstancing = true;
            mat.SetOverrideTag("RenderType", "Transparent");

            if (created) AssetDatabase.CreateAsset(mat, DustMatPath);
            else EditorUtility.SetDirty(mat);
            return mat;
        }

        private static TrackedVehicleAudioProfile EnsureAudioProfile()
        {
            var p = AssetDatabase.LoadAssetAtPath<TrackedVehicleAudioProfile>(AudioProfilePath);
            bool created = p == null;
            if (created) p = ScriptableObject.CreateInstance<TrackedVehicleAudioProfile>();

            p.profileId = "Abrams_DesignA_M1A1_Hybrid";
            p.propulsionType = "GasTurbine";
            p.engineStartupClip = LoadClip("abrams_engine_startup.wav");
            p.engineShutdownClip = LoadClip("abrams_engine_shutdown.wav");
            p.engineIdleLoop = LoadClip("abrams_turbine_idle_loop.wav");
            p.engineLoadLoop = LoadClip("abrams_turbine_load_loop.wav");
            p.trackRollLoop = LoadClip("abrams_track_roll_loop.wav");
            p.turretServoLoop = LoadClip("abrams_turret_servo_loop.wav");
            p.barrelServoLoop = LoadClip("abrams_barrel_servo_loop.wav");
            p.suspensionCreakClips = new[] { LoadClip("abrams_suspension_creak_01.wav"), LoadClip("abrams_suspension_creak_02.wav") };
            p.obstacleThudClips = new[] { LoadClip("abrams_obstacle_thud_01.wav"), LoadClip("abrams_obstacle_thud_02.wav") };
            p.surfaceDryEarthLoop = LoadClip("abrams_surface_dry_earth_loop.wav");
            p.surfaceDefaultLoop = p.surfaceDryEarthLoop;
            p.surfaceConcreteLoop = LoadClip("abrams_surface_concrete_loop.wav");
            p.surfaceGrassLoop = LoadClip("abrams_surface_grass_loop.wav");
            p.startupVolume = 0.18f;
            p.shutdownVolume = 0.72f;
            p.previewDuckFadeOutSeconds = 0.18f;
            p.previewResumeFadeInSeconds = 0.65f;
            p.previewShutdownSilenceHoldSeconds = 0.50f;
            p.playStartupOnLocalSpawn = true;

            if (created) AssetDatabase.CreateAsset(p, AudioProfilePath);
            else EditorUtility.SetDirty(p);
            return p;
        }

        private static AudioClip LoadClip(string file)
        {
            var c = AssetDatabase.LoadAssetAtPath<AudioClip>($"{AudioDir}/{file}");
            if (c == null) throw new FileNotFoundException($"Missing AudioClip at {AudioDir}/{file}");
            return c;
        }

        private static TrackedVehicleVfxProfile EnsureVfxProfile()
        {
            var p = AssetDatabase.LoadAssetAtPath<TrackedVehicleVfxProfile>(VfxProfilePath);
            bool created = p == null;
            if (created) p = ScriptableObject.CreateInstance<TrackedVehicleVfxProfile>();
            p.maxDustRatePerTrack = 22f;
            p.maxDebrisRatePerTrack = 9f;
            p.neutralTurnDustBoost = 0.60f;
            p.defaultDustColor = new Color(0.68f, 0.61f, 0.48f, 0.42f);
            p.defaultDustScale = 0.85f;
            p.defaultDebrisScale = 0.55f;
            p.concreteDustColor = new Color(0.76f, 0.76f, 0.74f, 0.24f);
            p.concreteDustScale = 0.30f;
            p.concreteDebrisScale = 0.08f;
            p.dryEarthDustColor = new Color(0.72f, 0.56f, 0.36f, 0.52f);
            p.dryEarthDustScale = 1.15f;
            p.dryEarthDebrisScale = 1.00f;
            p.grassDustColor = new Color(0.50f, 0.48f, 0.34f, 0.40f);
            p.grassDustScale = 0.75f;
            p.grassDebrisScale = 0.65f;
            p.enableExhaustHaze = true;
            p.exhaustColor = new Color(0.72f, 0.72f, 0.70f, 0.14f);
            p.exhaustIdleRate = 4.0f;
            p.exhaustFullLoadRate = 11.0f;
            if (created) AssetDatabase.CreateAsset(p, VfxProfilePath);
            else EditorUtility.SetDirty(p);
            return p;
        }

        private static void UpdateVisualPrefab(TrackedVehicleAudioProfile audioProfile, TrackedVehicleVfxProfile vfxProfile, Material dustMat)
        {
            GameObject root = PrefabUtility.LoadPrefabContents(VisualPrefabPath);
            try
            {
                // Preserve ModelOffset = -0.557 m and all visual rig bindings strictly untouched!
                Transform audioRoot = EnsureChild(root.transform, "AudioRoot");
                Transform vfxRoot = EnsureChild(root.transform, "VfxRoot");

                // Ensure ZERO AudioListeners on vehicle prefab (single scene listener invariant).
                foreach (AudioListener al in root.GetComponentsInChildren<AudioListener>(true))
                {
                    UnityEngine.Object.DestroyImmediate(al);
                }

                var audioRig = root.GetComponent<TrackedVehicleAudioRig>();
                if (audioRig == null) audioRig = root.AddComponent<TrackedVehicleAudioRig>();
                audioRig.Configure(audioProfile, null, audioRoot);

                ParticleSystem lDust = EnsureParticleEmitter(vfxRoot, "Dust_Left", vfxProfile.leftTrackEmitterLocalPos, dustMat, isDebris: false, isExhaust: false);
                ParticleSystem rDust = EnsureParticleEmitter(vfxRoot, "Dust_Right", vfxProfile.rightTrackEmitterLocalPos, dustMat, isDebris: false, isExhaust: false);
                ParticleSystem lDebris = EnsureParticleEmitter(vfxRoot, "Debris_Left", vfxProfile.leftTrackEmitterLocalPos, dustMat, isDebris: true, isExhaust: false);
                ParticleSystem rDebris = EnsureParticleEmitter(vfxRoot, "Debris_Right", vfxProfile.rightTrackEmitterLocalPos, dustMat, isDebris: true, isExhaust: false);
                ParticleSystem exhaust = EnsureParticleEmitter(vfxRoot, "Exhaust_Rear", vfxProfile.exhaustLocalPos, dustMat, isDebris: false, isExhaust: true);

                var vfxRig = root.GetComponent<TrackedVehicleVfxRig>();
                if (vfxRig == null) vfxRig = root.AddComponent<TrackedVehicleVfxRig>();
                vfxRig.ConfigureReferences(vfxProfile, lDust, rDust, lDebris, rDebris, exhaust, null);

                PrefabUtility.SaveAsPrefabAsset(root, VisualPrefabPath);
                Debug.Log($"[IronFrontier.IF009] Updated {VisualPrefabPath} with AudioRig & VfxRig.");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static void UpdateNetworkPrefab()
        {
            GameObject root = PrefabUtility.LoadPrefabContents(NetworkPrefabPath);
            try
            {
                foreach (AudioListener al in root.GetComponentsInChildren<AudioListener>(true))
                {
                    UnityEngine.Object.DestroyImmediate(al);
                }
                var auth = root.GetComponent<TrackedNetworkVehicleAuthority>();
                var rig = root.GetComponentInChildren<TrackedVehicleVisualRig>(true);
                if (auth != null && rig != null)
                {
                    var so = new SerializedObject(auth);
                    so.FindProperty("audioRig").objectReferenceValue = rig.GetComponent<TrackedVehicleAudioRig>();
                    so.FindProperty("vfxRig").objectReferenceValue = rig.GetComponent<TrackedVehicleVfxRig>();
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
                PrefabUtility.SaveAsPrefabAsset(root, NetworkPrefabPath);
                Debug.Log($"[IronFrontier.IF009] Updated {NetworkPrefabPath} Audio/VFX bindings.");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static void EnsureSceneAudioVfxSetup(
            string scenePath,
            AudioMixer mixerAsset,
            AudioMixerGroup masterGrp,
            AudioMixerGroup engineGrp,
            AudioMixerGroup mechGrp,
            AudioMixerGroup surfGrp,
            AudioMixerGroup impGrp,
            bool rebindOfflineAdapter)
        {
            Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);

            var coord = UnityEngine.Object.FindAnyObjectByType<VehicleAudioBudgetCoordinator>();
            GameObject coordGo;
            if (coord == null)
            {
                coordGo = new GameObject("VehicleAudioBudgetCoordinator");
                coord = coordGo.AddComponent<VehicleAudioBudgetCoordinator>();
            }
            else
            {
                coordGo = coord.gameObject;
            }

            var mixerComp = coordGo.GetComponent<VehicleAudioMixer>();
            if (mixerComp == null) mixerComp = coordGo.AddComponent<VehicleAudioMixer>();
            mixerComp.Configure(mixerAsset, masterGrp, engineGrp, mechGrp, surfGrp, impGrp);

            var inputReader = UnityEngine.Object.FindAnyObjectByType<PlayerInputReader>();
            coord.Configure(mixerComp, inputReader, VehicleAudioBudgetCoordinator.DefaultMaxRealVoices, VehicleAudioBudgetCoordinator.DefaultMaxActiveParticles);

            var hud = coordGo.GetComponent<VehicleAudioVfxDiagnosticsHud>();
            if (hud == null) hud = coordGo.AddComponent<VehicleAudioVfxDiagnosticsHud>();
            hud.Configure(coord);

            if (rebindOfflineAdapter)
            {
                var adapter = UnityEngine.Object.FindAnyObjectByType<TrackedArticulatedVehicleAdapter>();
                if (adapter != null && adapter.VisualRig != null)
                {
                    var so = new SerializedObject(adapter);
                    so.FindProperty("audioRig").objectReferenceValue = adapter.VisualRig.GetComponent<TrackedVehicleAudioRig>();
                    so.FindProperty("vfxRig").objectReferenceValue = adapter.VisualRig.GetComponent<TrackedVehicleVfxRig>();
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
            }

            // Enforce single AudioListener invariant
            AudioListener[] listeners = UnityEngine.Object.FindObjectsByType<AudioListener>(FindObjectsInactive.Exclude);
            if (listeners.Length != 1)
            {
                throw new InvalidOperationException($"Scene {scenePath} has {listeners.Length} active AudioListeners (expected exactly 1).");
            }

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, scenePath);
            Debug.Log($"[IronFrontier.IF009] Configured Audio/VFX coordinator in {scenePath} (AudioListeners={listeners.Length}).");
        }

        private static Transform EnsureChild(Transform parent, string name)
        {
            Transform existing = parent.Find(name);
            if (existing != null) return existing;
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;
            return go.transform;
        }

        private static ParticleSystem EnsureParticleEmitter(Transform parent, string name, Vector3 localPos, Material mat, bool isDebris, bool isExhaust)
        {
            Transform existing = parent.Find(name);
            GameObject go = existing != null ? existing.gameObject : new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.Euler(isExhaust ? -12f : -18f, 180f, 0f);
            go.transform.localScale = Vector3.one;

            var ps = go.GetComponent<ParticleSystem>();
            if (ps == null) ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.playOnAwake = false;
            main.loop = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            main.startLifetime = isExhaust ? 0.70f : (isDebris ? 0.60f : 1.25f);
            main.startSpeed = isExhaust ? 1.5f : (isDebris ? 2.6f : 1.9f);
            main.startSize = isExhaust ? 0.68f : (isDebris ? 0.12f : 1.05f);
            main.gravityModifier = isDebris ? 0.85f : (isExhaust ? -0.10f : -0.02f);
            main.maxParticles = isDebris ? 16 : (isExhaust ? 12 : 42);

            var em = ps.emission;
            em.enabled = true;
            em.rateOverTime = 0f;

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = isDebris ? 22f : (isExhaust ? 16f : 28f);
            shape.radius = isExhaust ? 0.28f : 0.30f;

            var colOverLife = ps.colorOverLifetime;
            colOverLife.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.18f), new GradientAlphaKey(0f, 1f) });
            colOverLife.color = grad;

            var sizeOverLife = ps.sizeOverLifetime;
            sizeOverLife.enabled = !isDebris;
            if (!isDebris)
            {
                sizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.65f, 1f, 2.2f));
            }

            var rend = go.GetComponent<ParticleSystemRenderer>();
            if (rend != null)
            {
                rend.sharedMaterial = mat;
                rend.shadowCastingMode = ShadowCastingMode.Off;
                rend.receiveShadows = false;
                rend.sortMode = ParticleSystemSortMode.None;
            }
            return ps;
        }

        private static void VerifyReferencesAndInvariants()
        {
            var vis = AssetDatabase.LoadAssetAtPath<GameObject>(VisualPrefabPath);
            var net = AssetDatabase.LoadAssetAtPath<GameObject>(NetworkPrefabPath);
            if (vis.GetComponent<TrackedVehicleAudioRig>() == null || vis.GetComponent<TrackedVehicleVfxRig>() == null)
                throw new InvalidOperationException("Visual prefab missing AudioRig or VfxRig.");
            if (vis.GetComponentsInChildren<AudioListener>(true).Length != 0)
                throw new InvalidOperationException("Visual prefab must have 0 AudioListeners.");
            if (net.GetComponentsInChildren<AudioListener>(true).Length != 0)
                throw new InvalidOperationException("Network prefab must have 0 AudioListeners.");
            if (vis.GetComponentsInChildren<ParticleSystem>(true).Length != 5)
                throw new InvalidOperationException($"Expected exactly 5 ParticleSystems on visual prefab, found {vis.GetComponentsInChildren<ParticleSystem>(true).Length}.");
            if (vis.GetComponentsInChildren<AudioSource>(true).Length != 0)
                throw new InvalidOperationException("Visual prefab should allocate AudioSources dynamically in Initialize() without duplicate serialized sources.");
            Debug.Log("[IronFrontier.IF009] All prefab invariants PASS (5 emitters, 0 AudioListeners, 0 duplicate components).");
        }
    }
}
