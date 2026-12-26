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

            // Optional explicit standalone scene override (e.g. -ironfrontier-scene NetworkTest).
            if (!Application.isEditor)
            {
                string[] args = System.Environment.GetCommandLineArgs();
                for (int i = 0; i < args.Length; i++)
                {
                    if (args[i] == "-ironfrontier-scene" && i + 1 < args.Length && !string.IsNullOrWhiteSpace(args[i + 1]))
                    {
                        targetSceneName = args[i + 1];
                        if (string.Equals(targetSceneName, "NetworkTest", System.StringComparison.Ordinal) ||
                            string.Equals(targetSceneName, "TrackedNetworkTest", System.StringComparison.Ordinal))
                        {
                            // Ensure unfocused multi-process launches transition immediately
                            // instead of blocking inside the macOS run loop after unloading Bootstrap.
                            Application.runInBackground = true;
                        }
                    }
                    else if (args[i] == "-ironfrontier-net-host" || args[i] == "-ironfrontier-net-client" ||
                             args[i] == "-ironfrontier-tracked-net-host" || args[i] == "-ironfrontier-tracked-net-client" ||
                             args[i] == "-ironfrontier-tracked-bench" || args[i] == "-ironfrontier-tracked-integrated-bench" ||
                             args[i] == "-ironfrontier-tracked-trace" || args[i] == "-ironfrontier-tracked-handling" ||
                             args[i] == "-ironfrontier-tracked-shots" || args[i] == "-ironfrontier-tracked-aim-capture" ||
                             args[i] == "-ironfrontier-tracked-aim-quit-after")
                    {
                        Application.runInBackground = true;
                    }
                }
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
