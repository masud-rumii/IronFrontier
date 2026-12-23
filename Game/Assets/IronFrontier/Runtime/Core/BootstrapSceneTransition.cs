using UnityEngine;
using UnityEngine.SceneManagement;

namespace IronFrontier.Core
{
    /// <summary>
    /// Minimal explicit startup transition for standalone development builds so
    /// Bootstrap.unity stays clean while automatically entering FoundationTest.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BootstrapSceneTransition : MonoBehaviour
    {
        [SerializeField] private string targetSceneName = "FoundationTest";
        [SerializeField] private bool loadOnlyOutsideEditor = true;

        public string TargetSceneName => targetSceneName;
        public bool LoadOnlyOutsideEditor => loadOnlyOutsideEditor;

        public void SetTargetScene(string sceneName, bool onlyOutsideEditor = true)
        {
            targetSceneName = sceneName;
            loadOnlyOutsideEditor = onlyOutsideEditor;
        }

        private void Start()
        {
            if (loadOnlyOutsideEditor && Application.isEditor)
            {
                return;
            }

            LoadTargetScene();
        }

        public bool LoadTargetScene()
        {
            if (string.IsNullOrWhiteSpace(targetSceneName))
            {
                Debug.LogError("[IronFrontier] BootstrapSceneTransition has an empty targetSceneName.");
                return false;
            }

            if (SceneManager.GetActiveScene().name == targetSceneName)
            {
                return true;
            }

            SceneManager.LoadScene(targetSceneName, LoadSceneMode.Single);
            return true;
        }
    }
}
