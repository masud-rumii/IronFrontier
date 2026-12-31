using System;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace IronFrontier.Core
{
    /// <summary>
    /// Standalone startup router (IF-002 / hardened IF-010 v0.18).
    /// - TargetSceneName retains the serialized legacy fixture value ("EnvironmentTest")
    ///   so Phase 1 regression tests remain completely intact.
    /// - At standalone Start(), priority order is:
    ///     1. Explicit CLI -ironfrontier-scene &lt;SceneName&gt;
    ///     2. Resources/ReleaseStartupConfig.defaultGameplayScene ("CombatTest" for v0.18)
    ///     3. Serialized targetSceneName fallback
    /// - Applies ReleaseStartupConfig window dimensions (clamped to primary display)
    ///   unless explicit -screen-width / -screen-height flags are supplied.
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

        public static ReleaseStartupConfig LoadReleaseConfig()
        {
            return Resources.Load<ReleaseStartupConfig>(ReleaseStartupConfig.ResourcePath);
        }

        /// <summary>
        /// Pure static scene resolution logic (unit-testable in EditMode).
        /// </summary>
        public static string ResolveStartupScene(
            string legacyFallbackScene,
            string releaseDefaultScene,
            string[] commandLineArgs,
            out bool shouldRunInBackground,
            out bool hasExplicitResolutionArgs)
        {
            string explicitScene = null;
            shouldRunInBackground = false;
            hasExplicitResolutionArgs = false;

            if (commandLineArgs != null)
            {
                for (int i = 0; i < commandLineArgs.Length; i++)
                {
                    string arg = commandLineArgs[i];
                    if (arg == "-ironfrontier-scene" && i + 1 < commandLineArgs.Length && !string.IsNullOrWhiteSpace(commandLineArgs[i + 1]))
                    {
                        explicitScene = commandLineArgs[i + 1];
                        if (string.Equals(explicitScene, "NetworkTest", StringComparison.Ordinal) ||
                            string.Equals(explicitScene, "TrackedNetworkTest", StringComparison.Ordinal) ||
                            string.Equals(explicitScene, "CombatNetworkTest", StringComparison.Ordinal))
                        {
                            shouldRunInBackground = true;
                        }
                    }
                    else if (arg == "-screen-width" || arg == "-screen-height" || arg == "-screen-fullscreen")
                    {
                        hasExplicitResolutionArgs = true;
                    }
                    else if (arg == "-ironfrontier-net-host" || arg == "-ironfrontier-net-client" ||
                             arg == "-ironfrontier-tracked-net-host" || arg == "-ironfrontier-tracked-net-client" ||
                             arg == "-ironfrontier-tracked-bench" || arg == "-ironfrontier-tracked-integrated-bench" ||
                             arg == "-ironfrontier-tracked-trace" || arg == "-ironfrontier-tracked-handling" ||
                             arg == "-ironfrontier-tracked-shots" || arg == "-ironfrontier-tracked-aim-capture" ||
                             arg == "-ironfrontier-tracked-aim-quit-after" ||
                             arg == "-ironfrontier-combat-capture" || arg == "-ironfrontier-combat-quit-after" ||
                             arg == "-ironfrontier-combat-autofire" || arg == "-ironfrontier-combat-gunner" ||
                             arg == "-ironfrontier-pg-route" ||
                             arg == "-ironfrontier-pg-perf" ||
                             arg == "-ironfrontier-pg-showcase" ||
                             arg == "-ironfrontier-pg-bench10" ||
                             arg == "-ironfrontier-om-route" ||
                             arg == "-ironfrontier-om-showcase" ||
                             arg == "-ironfrontier-om-bench10" ||
                             arg == "-ironfrontier-om-audition")
                    {
                        shouldRunInBackground = true;
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(explicitScene)) return explicitScene;
            if (!string.IsNullOrWhiteSpace(releaseDefaultScene)) return releaseDefaultScene;
            return legacyFallbackScene;
        }

        public static Vector2Int ClampWindowResolution(int desiredW, int desiredH, int displayW, int displayH)
        {
            int w = Mathf.Max(640, desiredW);
            int h = Mathf.Max(480, desiredH);
            if (displayW >= 640 && w > displayW) w = displayW;
            if (displayH >= 480 && h > displayH) h = displayH;
            return new Vector2Int(w, h);
        }

        private void Start()
        {
            if (loadOnlyOutsideEditor && Application.isEditor)
            {
                return;
            }

            ReleaseStartupConfig releaseConfig = LoadReleaseConfig();
            string releaseScene = releaseConfig != null ? releaseConfig.defaultGameplayScene : null;
            string[] args = Application.isEditor ? null : Environment.GetCommandLineArgs();
            string resolved = ResolveStartupScene(targetSceneName, releaseScene, args, out bool runInBg, out bool hasResArgs);

            if (runInBg)
            {
                Application.runInBackground = true;
            }

            if (!Application.isEditor && !hasResArgs && releaseConfig != null && releaseConfig.defaultWindowWidth > 0 && releaseConfig.defaultWindowHeight > 0)
            {
                int dispW = Display.main != null ? Display.main.systemWidth : releaseConfig.defaultWindowWidth;
                int dispH = Display.main != null ? Display.main.systemHeight : releaseConfig.defaultWindowHeight;
                Vector2Int clamped = ClampWindowResolution(releaseConfig.defaultWindowWidth, releaseConfig.defaultWindowHeight, dispW, dispH);
                Screen.SetResolution(clamped.x, clamped.y, releaseConfig.defaultWindowed ? FullScreenMode.Windowed : FullScreenMode.FullScreenWindow);
                Debug.Log($"[IronFrontier.Startup] v{Application.version} default window -> {clamped.x}x{clamped.y} (windowed={releaseConfig.defaultWindowed}, display={dispW}x{dispH}).");
            }

            Debug.Log($"[IronFrontier.Startup] v{Application.version} loading scene '{resolved}' (releaseDefault='{releaseScene ?? "none"}', legacyFallback='{targetSceneName}').");
            LoadSceneByName(resolved);
        }

        public bool LoadTargetScene()
        {
            return LoadSceneByName(targetSceneName);
        }

        public static bool LoadSceneByName(string sceneName)
        {
            if (string.IsNullOrWhiteSpace(sceneName))
            {
                Debug.LogError("[IronFrontier] BootstrapSceneTransition has an empty targetSceneName.");
                return false;
            }

            if (SceneManager.GetActiveScene().name == sceneName)
            {
                return true;
            }

            SceneManager.LoadScene(sceneName, LoadSceneMode.Single);
            return true;
        }
    }
}
