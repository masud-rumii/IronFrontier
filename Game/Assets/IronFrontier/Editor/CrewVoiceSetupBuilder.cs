using System;
using System.IO;
using IronFrontier.Presentation;
using UnityEditor;
using UnityEngine;

namespace IronFrontier.Editor
{
    /// <summary>
    /// Idempotent Editor builder for IF-014 CP5 English crew voice recordings (16 clips from Speechma
    /// processed through scripts/audio_prep/prepare_if014_cp5_crew_voices.py).
    /// Configures mono 32 kHz CompressedInMemory Vorbis importers for crisp voice clarity and minimal RAM,
    /// populates Assets/IronFrontier/Resources/CrewVoiceBank.asset, and keeps Bangla cleanly empty.
    /// </summary>
    public static class CrewVoiceSetupBuilder
    {
        public const string VoiceEnDir = "Assets/IronFrontier/Audio/CrewVoice/en";
        public const string BankAssetPath = "Assets/IronFrontier/Resources/CrewVoiceBank.asset";

        [MenuItem("IronFrontier/Audio/Build Crew Voice Bank (IF-014 CP5 English)")]
        public static void BuildAndValidate()
        {
            string[] outcomes =
            {
                "hit_damage",
                "miss",
                "no_damage",
                "target_destroyed",
                "player_damaged",
                "player_destroyed",
                "reload_ready",
                "respawned"
            };

            AssetDatabase.Refresh();
            foreach (string o in outcomes)
            {
                for (int v = 1; v <= 2; v++)
                {
                    string path = $"{VoiceEnDir}/crew_en_{o}_{v:00}.wav";
                    ConfigureVoiceImporter(path);
                }
            }
            AssetDatabase.Refresh();

            Directory.CreateDirectory(Path.GetDirectoryName(BankAssetPath) ?? "Assets/IronFrontier/Resources");
            var bank = AssetDatabase.LoadAssetAtPath<CrewVoiceBank>(BankAssetPath);
            if (bank == null)
            {
                bank = ScriptableObject.CreateInstance<CrewVoiceBank>();
                AssetDatabase.CreateAsset(bank, BankAssetPath);
            }

            bank.englishClips = new CrewVoiceCoordinator.OutcomeClipSet
            {
                hitDamage = LoadPair("hit_damage"),
                miss = LoadPair("miss"),
                noDamage = LoadPair("no_damage"),
                targetDestroyed = LoadPair("target_destroyed"),
                playerDamaged = LoadPair("player_damaged"),
                playerDestroyed = LoadPair("player_destroyed"),
                reloadReady = LoadPair("reload_ready"),
                respawned = LoadPair("respawned"),
            };
            // Bangla remains explicitly deferred (zero synthetic placeholder clips).
            bank.banglaClips = new CrewVoiceCoordinator.OutcomeClipSet();

            EditorUtility.SetDirty(bank);
            AssetDatabase.SaveAssets();

            int totalClips = bank.englishClips.CountTotalClips();
            if (totalClips != 16 || !bank.englishClips.HasAllCoreOutcomes(2))
            {
                throw new InvalidOperationException($"CrewVoiceBank validation failed: expected 16 English clips (2 per outcome), got {totalClips}.");
            }
            if (bank.banglaClips.CountTotalClips() != 0)
            {
                throw new InvalidOperationException("Bangla crew bank must remain empty until fluent licensed recordings are supplied.");
            }

            float totalSec = 0f;
            long estCompressedBytes = 0;
            long decodedPcm32k = 0;
            foreach (CrewVoiceOutcome oc in Enum.GetValues(typeof(CrewVoiceOutcome)))
            {
                AudioClip[] arr = bank.englishClips.GetArray(oc);
                foreach (AudioClip c in arr)
                {
                    totalSec += c.length;
                    estCompressedBytes += (long)(c.length * 6000.0); // ~48 kbps Vorbis q=0.72 est
                    decodedPcm32k += (long)c.samples * c.channels * 2;
                    Debug.Log($"[IF-014 CP5 Voice] {c.name}: {c.length:F2}s, {c.frequency}Hz, {c.channels}ch, loadType={c.loadType}");
                }
            }
            Debug.Log($"[IF-014 CP5 Voice] Bank VALIDATED at {BankAssetPath}: 16/16 English clips ({totalSec:F2}s), estCompressed={estCompressedBytes / 1048576f:F3} MiB (decodedPCM32k={decodedPcm32k / 1048576f:F3} MiB), Bangla=0 (deferred).");
        }

        private static AudioClip[] LoadPair(string outcomeId)
        {
            return new[]
            {
                LoadClip($"{VoiceEnDir}/crew_en_{outcomeId}_01.wav"),
                LoadClip($"{VoiceEnDir}/crew_en_{outcomeId}_02.wav"),
            };
        }

        private static void ConfigureVoiceImporter(string path)
        {
            if (!File.Exists(path))
            {
                throw new FileNotFoundException($"Missing prepared crew voice WAV at {path}");
            }
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            var importer = AssetImporter.GetAtPath(path) as AudioImporter;
            if (importer == null)
            {
                throw new InvalidOperationException($"AudioImporter missing for {path}");
            }
            importer.forceToMono = true;
            importer.loadInBackground = false;
            var settings = importer.defaultSampleSettings;
            // CompressedInMemory Vorbis q=0.72 @ 32kHz preserves full speech intelligibility (~16kHz bandwidth)
            // while keeping 16 clips ~0.20 MiB runtime RAM (leaving ample headroom inside 4.000 MiB for future Bangla).
            settings.loadType = AudioClipLoadType.CompressedInMemory;
            settings.compressionFormat = AudioCompressionFormat.Vorbis;
            settings.quality = 0.72f;
            settings.sampleRateSetting = AudioSampleRateSetting.OverrideSampleRate;
            settings.sampleRateOverride = 32000u;
            importer.defaultSampleSettings = settings;
            importer.SaveAndReimport();
        }

        private static AudioClip LoadClip(string path)
        {
            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
            if (clip == null) throw new InvalidOperationException($"Failed to load AudioClip at {path}");
            return clip;
        }
    }
}

