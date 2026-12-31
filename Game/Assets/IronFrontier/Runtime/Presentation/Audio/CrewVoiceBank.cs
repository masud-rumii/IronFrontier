using UnityEngine;

namespace IronFrontier.Presentation
{
    /// <summary>
    /// Shared bilingual crew voice bank (IF-014 CP5 / VOICE-001..004).
    /// Stored at Resources/CrewVoiceBank.asset so CombatTest, CombatNetworkTest,
    /// PurbachalProvingGround, and OperationMonsoon share identical English crew recordings
    /// while preserving the Bangla bank for deferred localization.
    /// </summary>
    public sealed class CrewVoiceBank : ScriptableObject
    {
        public CrewVoiceCoordinator.OutcomeClipSet englishClips = new CrewVoiceCoordinator.OutcomeClipSet();
        public CrewVoiceCoordinator.OutcomeClipSet banglaClips = new CrewVoiceCoordinator.OutcomeClipSet();
    }
}

