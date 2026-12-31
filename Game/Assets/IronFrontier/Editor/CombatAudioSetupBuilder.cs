using System.IO;
using IronFrontier.Presentation;
using UnityEditor;
using UnityEngine;

namespace IronFrontier.Editor
{
    /// <summary>
    /// Idempotent Editor builder for IF-012 Stage B combat audio import and bank generation.
    /// Configures mono 32 kHz AudioImporter settings for compact runtime memory and creates/updates
    /// Assets/IronFrontier/Resources/CombatAudioBank.asset.
    /// </summary>
    public static class CombatAudioSetupBuilder
    {
        public const string CombatAudioDir = "Assets/IronFrontier/Audio/Combat";
        public const string DestructionVfxDir = "Assets/IronFrontier/VFX/Destruction";
        public const string BankAssetPath = "Assets/IronFrontier/Resources/CombatAudioBank.asset";
        public const string VfxAssetsResourcePath = "Assets/IronFrontier/Resources/DestructionVfxAssets.asset";

        [MenuItem("IronFrontier/Combat/Build Combat Audio Bank (IF-012 Stage B)")]
        public static void BuildAndValidate()
        {
            ConfigureImporter(CombatAudioDir + "/combat_fire_main.wav", AudioCompressionFormat.Vorbis, 0.72f, 32000);
            if (File.Exists(CombatAudioDir + "/combat_fire_design_c.wav"))
            {
                ConfigureImporter(CombatAudioDir + "/combat_fire_design_c.wav", AudioCompressionFormat.Vorbis, 0.72f, 32000);
            }
            ConfigureImporter(CombatAudioDir + "/combat_reload_latch.wav", AudioCompressionFormat.PCM, 1.0f, 24000);
            ConfigureImporter(CombatAudioDir + "/combat_impact_metal_01.wav", AudioCompressionFormat.PCM, 1.0f, 24000);
            ConfigureImporter(CombatAudioDir + "/combat_impact_ground_dirt.wav", AudioCompressionFormat.PCM, 1.0f, 24000);
            ConfigureImporter(CombatAudioDir + "/combat_impact_env_concrete.wav", AudioCompressionFormat.Vorbis, 0.70f, 24000);
            ConfigureImporter(CombatAudioDir + "/combat_tank_explosion.wav", AudioCompressionFormat.Vorbis, 0.76f, 24000);

            ConfigureTextureImporter(DestructionVfxDir + "/destruction_explosion_01.png", 2048);
            ConfigureTextureImporter(DestructionVfxDir + "/destruction_explosion_02.png", 2048);
            ConfigureTextureImporter(DestructionVfxDir + "/destruction_smoke_8x16.png", 2048);

            AssetDatabase.Refresh();
            Directory.CreateDirectory(Path.GetDirectoryName(BankAssetPath) ?? "Assets/IronFrontier/Resources");

            var bank = AssetDatabase.LoadAssetAtPath<CombatAudioBank>(BankAssetPath);
            if (bank == null)
            {
                bank = ScriptableObject.CreateInstance<CombatAudioBank>();
                AssetDatabase.CreateAsset(bank, BankAssetPath);
            }

            // IF-014 Checkpoint 2 owner-approved Design C (Hybrid Realism); original v0.24 combat_fire_main.wav preserved on disk.
            bank.fireMain = File.Exists(CombatAudioDir + "/combat_fire_design_c.wav")
                ? LoadClip(CombatAudioDir + "/combat_fire_design_c.wav")
                : LoadClip(CombatAudioDir + "/combat_fire_main.wav");
            bank.reloadLatch = LoadClip(CombatAudioDir + "/combat_reload_latch.wav");
            bank.impactMetal = LoadClip(CombatAudioDir + "/combat_impact_metal_01.wav");
            bank.impactGround = LoadClip(CombatAudioDir + "/combat_impact_ground_dirt.wav");
            bank.impactEnvironment = LoadClip(CombatAudioDir + "/combat_impact_env_concrete.wav");
            bank.tankExplosion = LoadClip(CombatAudioDir + "/combat_tank_explosion.wav");

            EditorUtility.SetDirty(bank);

            var vfxAssets = AssetDatabase.LoadAssetAtPath<DestructionVfxAssets>(VfxAssetsResourcePath);
            if (vfxAssets == null)
            {
                vfxAssets = ScriptableObject.CreateInstance<DestructionVfxAssets>();
                AssetDatabase.CreateAsset(vfxAssets, VfxAssetsResourcePath);
            }
            vfxAssets.explosionFlipbook01 = AssetDatabase.LoadAssetAtPath<Texture2D>(DestructionVfxDir + "/destruction_explosion_01.png");
            vfxAssets.explosionFlipbook02 = AssetDatabase.LoadAssetAtPath<Texture2D>(DestructionVfxDir + "/destruction_explosion_02.png");
            vfxAssets.smokeFlipbook8x16 = AssetDatabase.LoadAssetAtPath<Texture2D>(DestructionVfxDir + "/destruction_smoke_8x16.png");
            EditorUtility.SetDirty(vfxAssets);

            AssetDatabase.SaveAssets();

            long totalRuntimeBytes = 0;
            AudioClip[] all = { bank.fireMain, bank.reloadLatch, bank.impactMetal, bank.impactGround, bank.impactEnvironment, bank.tankExplosion };
            foreach (AudioClip c in all)
            {
                if (c == null) continue;
                int bytes = c.samples * c.channels * 2;
                totalRuntimeBytes += bytes;
                Debug.Log($"[IF-012 Audio] {c.name}: {c.length:F2}s, {c.frequency}Hz, {c.channels}ch, estPCM={bytes}B");
            }
            Debug.Log($"[IF-012 Audio] Bank validated at {BankAssetPath}. Est decoded PCM={totalRuntimeBytes}B ({totalRuntimeBytes / 1048576f:F3} MiB).");
        }

        private static void ConfigureImporter(string path, AudioCompressionFormat fmt, float quality, int sampleRate)
        {
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            var importer = AssetImporter.GetAtPath(path) as AudioImporter;
            if (importer == null)
            {
                throw new System.InvalidOperationException($"AudioImporter missing for {path}");
            }
            importer.forceToMono = true;
            importer.loadInBackground = false;
            var settings = importer.defaultSampleSettings;
            settings.loadType = AudioClipLoadType.DecompressOnLoad;
            settings.compressionFormat = fmt;
            settings.quality = quality;
            settings.sampleRateSetting = AudioSampleRateSetting.OverrideSampleRate;
            settings.sampleRateOverride = (uint)sampleRate;
            importer.defaultSampleSettings = settings;
            importer.SaveAndReimport();
        }

        private static void ConfigureTextureImporter(string path, int maxSize)
        {
            if (!File.Exists(path)) return;
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            var ti = AssetImporter.GetAtPath(path) as TextureImporter;
            if (ti == null) return;
            ti.textureType = TextureImporterType.Default;
            ti.sRGBTexture = true;
            ti.alphaIsTransparency = true;
            ti.mipmapEnabled = true;
            ti.wrapMode = TextureWrapMode.Clamp;
            ti.maxTextureSize = maxSize;
            ti.textureCompression = TextureImporterCompression.Compressed;
            ti.SaveAndReimport();
        }

        private static AudioClip LoadClip(string path)
        {
            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
            if (clip == null) throw new System.InvalidOperationException($"Failed to load AudioClip at {path}");
            return clip;
        }
    }
}
