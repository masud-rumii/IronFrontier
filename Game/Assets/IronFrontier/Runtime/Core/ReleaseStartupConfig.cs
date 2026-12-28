using UnityEngine;

namespace IronFrontier.Core
{
    /// <summary>
    /// Authoritative release-default standalone startup configuration loaded from
    /// Resources/ReleaseStartupConfig. Separates the double-clicked application entry
    /// scene from legacy Bootstrap.unity regression fixtures (which remain pinned to
    /// EnvironmentTest for Phase 1 tests).
    /// </summary>
    [CreateAssetMenu(menuName = "IronFrontier/Release/Release Startup Config", fileName = "ReleaseStartupConfig")]
    public sealed class ReleaseStartupConfig : ScriptableObject
    {
        public const string ResourcePath = "ReleaseStartupConfig";

        [Header("Release Identity & Default Gameplay Entry")]
        public string releaseVersion = "0.18";
        public string defaultGameplayScene = "CombatTest";

        [Header("Default Window Settings (Clamped to Display Bounds)")]
        public int defaultWindowWidth = 1920;
        public int defaultWindowHeight = 1080;
        public bool defaultWindowed = true;
    }
}
