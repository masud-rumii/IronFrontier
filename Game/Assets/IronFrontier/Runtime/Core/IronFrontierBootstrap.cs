using UnityEngine;

namespace IronFrontier.Core
{
    /// <summary>
    /// Minimal IF-001 bootstrap entry point verifying runtime readiness without gameplay logic.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class IronFrontierBootstrap : MonoBehaviour
    {
        [SerializeField] private string projectLabel = "IronFrontier";
        [SerializeField] private string milestoneVersion = "0.01";

        public string ProjectLabel => projectLabel;
        public string MilestoneVersion => milestoneVersion;
        public bool IsInitialized { get; private set; }

        private void Awake()
        {
            Initialize();
        }

        public void Initialize()
        {
            if (IsInitialized)
            {
                return;
            }

            IsInitialized = true;
            Debug.Log(
                $"[{projectLabel}] Bootstrap initialized (v{milestoneVersion}) on Unity {Application.unityVersion} ({Application.platform}).");
        }
    }
}
