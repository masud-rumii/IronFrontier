using System;
using UnityEngine;

namespace IronFrontier.Presentation
{
    public enum CameraShakeMode
    {
        Full = 0,
        Reduced = 1,
        Off = 2
    }

    public enum CrewVoiceLanguage
    {
        English = 0,
        Bangla = 1
    }

    /// <summary>
    /// Persistent independent audio, crew language, and camera-shake settings (AUD-004, VOICE-004, CAM-003).
    /// Changing any single control never alters unrelated buses.
    /// Zero gameplay authority impact.
    /// </summary>
    [Serializable]
    public sealed class AudioSettingsModel
    {
        public const string KeyMaster = "IF_Audio_Master";
        public const string KeyVehicle = "IF_Audio_Vehicle";
        public const string KeyCombat = "IF_Audio_Combat";
        public const string KeyCrewVoice = "IF_Audio_CrewVoice";
        public const string KeyMuted = "IF_Audio_Muted";
        public const string KeyShakeMode = "IF_Cam_ShakeMode";
        public const string KeyCrewLang = "IF_Voice_Language";

        public float masterVolume = 1.0f;
        public float vehicleVolume = 1.0f;
        public float combatVolume = 1.0f;
        public float crewVoiceVolume = 1.0f;
        public bool muted;
        public CameraShakeMode cameraShakeMode = CameraShakeMode.Full;
        public CrewVoiceLanguage crewLanguage = CrewVoiceLanguage.English;

        public void SetMasterVolume(float v) => masterVolume = Mathf.Clamp01(v);
        public void SetVehicleVolume(float v) => vehicleVolume = Mathf.Clamp01(v);
        public void SetCombatVolume(float v) => combatVolume = Mathf.Clamp01(v);
        public void SetCrewVoiceVolume(float v) => crewVoiceVolume = Mathf.Clamp01(v);
        public void SetMuted(bool m) => muted = m;
        public void SetCameraShakeMode(CameraShakeMode mode) => cameraShakeMode = mode;
        public void SetCrewLanguage(CrewVoiceLanguage lang) => crewLanguage = lang;

        public float GetCameraShakeMultiplier()
        {
            switch (cameraShakeMode)
            {
                case CameraShakeMode.Reduced: return 0.40f;
                case CameraShakeMode.Off: return 0.0f;
                default: return 1.0f;
            }
        }

        public void SaveToPlayerPrefs()
        {
            PlayerPrefs.SetFloat(KeyMaster, masterVolume);
            PlayerPrefs.SetFloat(KeyVehicle, vehicleVolume);
            PlayerPrefs.SetFloat(KeyCombat, combatVolume);
            PlayerPrefs.SetFloat(KeyCrewVoice, crewVoiceVolume);
            PlayerPrefs.SetInt(KeyMuted, muted ? 1 : 0);
            PlayerPrefs.SetInt(KeyShakeMode, (int)cameraShakeMode);
            PlayerPrefs.SetInt(KeyCrewLang, (int)crewLanguage);
            PlayerPrefs.Save();
        }

        public void LoadFromPlayerPrefs()
        {
            masterVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(KeyMaster, 1.0f));
            vehicleVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(KeyVehicle, 1.0f));
            combatVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(KeyCombat, 1.0f));
            crewVoiceVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(KeyCrewVoice, 1.0f));
            muted = PlayerPrefs.GetInt(KeyMuted, 0) != 0;
            cameraShakeMode = (CameraShakeMode)Mathf.Clamp(PlayerPrefs.GetInt(KeyShakeMode, 0), 0, 2);
            crewLanguage = (CrewVoiceLanguage)Mathf.Clamp(PlayerPrefs.GetInt(KeyCrewLang, 0), 0, 1);
        }

        public void ApplyTo(
            VehicleAudioMixer vehicleMixer,
            CombatAudioCoordinator combatAudio,
            CrewVoiceCoordinator crewVoice,
            TrackedAimCameraController aimCam)
        {
            if (vehicleMixer != null)
            {
                vehicleMixer.SetMuted(muted);
                vehicleMixer.SetBusScales(masterVolume, vehicleVolume, vehicleVolume, vehicleVolume, combatVolume);
            }
            if (combatAudio != null)
            {
                combatAudio.SetExternalCombatGain(muted ? 0f : masterVolume * combatVolume);
            }
            if (crewVoice != null)
            {
                crewVoice.SetVolume(crewVoiceVolume);
                crewVoice.SetMuted(muted);
                crewVoice.SetMasterScale(masterVolume);
                crewVoice.SetLanguage(crewLanguage);
            }
            if (aimCam != null)
            {
                aimCam.SetShakeMode(cameraShakeMode);
            }
        }
    }
}
