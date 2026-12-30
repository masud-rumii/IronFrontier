using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering;

namespace IronFrontier.Editor
{
    /// <summary>
    /// Reproducible desktop build methods for IF-002 / v0.02.
    /// Outputs go under Game/Builds/ (excluded from Git).
    /// No signing, notarization, installers, or cloud services.
    /// </summary>
    public static class DesktopBuildPipeline
    {
        private const string MacOutputRelativePath = "Builds/macOS/IronFrontier.app";
        private const string MacVersionedOutputRelativePath = "Builds/macOS/v0.20/IronFrontier.app";
        private const string MacRc2OutputRelativePath = "Builds/macOS/v0.20-rc2/IronFrontier.app";
        private const string MacV0201OutputRelativePath = "Builds/macOS/v0.20.1/IronFrontier.app";
        private const string MacV0202OutputRelativePath = "Builds/macOS/v0.20.2/IronFrontier.app";
        private const string MacV0203OutputRelativePath = "Builds/macOS/v0.20.3/IronFrontier.app";
        private const string MacV022OutputRelativePath = "Builds/macOS/v0.22/IronFrontier.app";
        private const string MacV024OutputRelativePath = "Builds/macOS/v0.24/IronFrontier.app";
        private const string MacV024Rc1OutputRelativePath = "Builds/macOS/v0.24-rc1/IronFrontier.app";
        private const string MacV024Rc2OutputRelativePath = "Builds/macOS/v0.24-rc2/IronFrontier.app";
        public const string ReleaseStartupConfigAssetPath = "Assets/IronFrontier/Resources/ReleaseStartupConfig.asset";
        public const string DefaultGameplayScene = "CombatTest";
        public const string AppVersion = "0.24-rc2";
        public const string MacBuildNumber = "30";
        private const string WindowsOutputRelativePath = "Builds/Windows64/IronFrontier.exe";
        private const int DefaultWindowWidth = 1920;
        private const int DefaultWindowHeight = 1080;

        [MenuItem("IronFrontier/Build/Build macOS (ARM64 Dev)")]
        public static void BuildMacOS()
        {
            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Standalone, BuildTarget.StandaloneOSX))
            {
                throw new InvalidOperationException(
                    "BLOCKED: Mac Standalone Build Support module is not installed for this Unity Editor.");
            }

            string[] scenes = GetEnabledBuildScenes();
            EnsureAndValidateReleaseStartupConfig(scenes);
            string outputPath = GetProjectRelativeFullPath(MacOutputRelativePath);
            EnsureParentDirectory(outputPath);

            ConfigureCommonDesktopPlayerSettings();
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneOSX, new[] { GraphicsDeviceType.Metal });
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneOSX, false);

#if UNITY_EDITOR_OSX
            UnityEditor.OSXStandalone.UserBuildSettings.architecture = OSArchitecture.ARM64;
#else
            EditorUserBuildSettings.SetPlatformSettings("OSXUniversal", "Architecture", "ARM64");
#endif

            var options = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = outputPath,
                target = BuildTarget.StandaloneOSX,
                targetGroup = BuildTargetGroup.Standalone,
                options = BuildOptions.Development
            };

            BuildReport report = BuildPipeline.BuildPlayer(options);
            LogBuildResult("macOS ARM64 Mono Metal (Development)", outputPath, report);
        }

        [MenuItem("IronFrontier/Build/Build Windows (x64 Dev)")]
        public static void BuildWindows64()
        {
            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Standalone, BuildTarget.StandaloneWindows64))
            {
                throw new InvalidOperationException(
                    "BLOCKED: Windows Build Support (Mono) module is not installed for Unity " +
                    Application.unityVersion + ". Install windows-mono via Unity Hub before running BuildWindows64.");
            }

            string[] scenes = GetEnabledBuildScenes();
            string outputPath = GetProjectRelativeFullPath(WindowsOutputRelativePath);
            EnsureParentDirectory(outputPath);

            ConfigureCommonDesktopPlayerSettings();
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);

            var options = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = outputPath,
                target = BuildTarget.StandaloneWindows64,
                targetGroup = BuildTargetGroup.Standalone,
                options = BuildOptions.Development
            };

            BuildReport report = BuildPipeline.BuildPlayer(options);
            LogBuildResult("Windows x64 Mono (Development)", outputPath, report);
        }

        [MenuItem("IronFrontier/Build/Build macOS v0.20 (Versioned Clean ARM64 Dev)")]
        public static void BuildMacOSVersioned()
        {
            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Standalone, BuildTarget.StandaloneOSX))
            {
                throw new InvalidOperationException(
                    "BLOCKED: Mac Standalone Build Support module is not installed for this Unity Editor.");
            }

            string[] scenes = GetEnabledBuildScenes();
            EnsureAndValidateReleaseStartupConfig(scenes);
            string outputPath = GetProjectRelativeFullPath(MacVersionedOutputRelativePath);
            if (Directory.Exists(outputPath))
            {
                Directory.Delete(outputPath, true);
            }
            EnsureParentDirectory(outputPath);

            ConfigureCommonDesktopPlayerSettings();
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneOSX, new[] { GraphicsDeviceType.Metal });
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneOSX, false);

#if UNITY_EDITOR_OSX
            UnityEditor.OSXStandalone.UserBuildSettings.architecture = OSArchitecture.ARM64;
#else
            EditorUserBuildSettings.SetPlatformSettings("OSXUniversal", "Architecture", "ARM64");
#endif

            var options = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = outputPath,
                target = BuildTarget.StandaloneOSX,
                targetGroup = BuildTargetGroup.Standalone,
                options = BuildOptions.Development
            };

            BuildReport report = BuildPipeline.BuildPlayer(options);
            LogBuildResult("macOS v0.20 ARM64 Mono Metal (Clean Versioned Dev)", outputPath, report);
        }

        [MenuItem("IronFrontier/Build/Build macOS v0.20-rc2 (Stabilized ARM64 Dev)")]
        public static void BuildMacOSCandidateRC2()
        {
            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Standalone, BuildTarget.StandaloneOSX))
            {
                throw new InvalidOperationException(
                    "BLOCKED: Mac Standalone Build Support module is not installed for this Unity Editor.");
            }

            string[] scenes = GetEnabledBuildScenes();
            EnsureAndValidateReleaseStartupConfig(scenes);
            string outputPath = GetProjectRelativeFullPath(MacRc2OutputRelativePath);
            if (Directory.Exists(outputPath))
            {
                Directory.Delete(outputPath, true);
            }
            EnsureParentDirectory(outputPath);

            ConfigureCommonDesktopPlayerSettings();
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneOSX, new[] { GraphicsDeviceType.Metal });
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneOSX, false);

#if UNITY_EDITOR_OSX
            UnityEditor.OSXStandalone.UserBuildSettings.architecture = OSArchitecture.ARM64;
#else
            EditorUserBuildSettings.SetPlatformSettings("OSXUniversal", "Architecture", "ARM64");
#endif

            var options = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = outputPath,
                target = BuildTarget.StandaloneOSX,
                targetGroup = BuildTargetGroup.Standalone,
                options = BuildOptions.Development
            };

            BuildReport report = BuildPipeline.BuildPlayer(options);
            LogBuildResult("macOS v0.20-rc2 ARM64 Mono Metal (Stabilized Dev)", outputPath, report);
        }

        [MenuItem("IronFrontier/Build/Build macOS v0.20.1 (Lifecycle & Health ARM64 Dev)")]
        public static void BuildMacOSv0201()
        {
            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Standalone, BuildTarget.StandaloneOSX))
            {
                throw new InvalidOperationException(
                    "BLOCKED: Mac Standalone Build Support module is not installed for this Unity Editor.");
            }

            string[] scenes = GetEnabledBuildScenes();
            EnsureAndValidateReleaseStartupConfig(scenes);
            string outputPath = GetProjectRelativeFullPath(MacV0201OutputRelativePath);
            if (Directory.Exists(outputPath))
            {
                Directory.Delete(outputPath, true);
            }
            EnsureParentDirectory(outputPath);

            ConfigureCommonDesktopPlayerSettings();
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneOSX, new[] { GraphicsDeviceType.Metal });
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneOSX, false);

#if UNITY_EDITOR_OSX
            UnityEditor.OSXStandalone.UserBuildSettings.architecture = OSArchitecture.ARM64;
#else
            EditorUserBuildSettings.SetPlatformSettings("OSXUniversal", "Architecture", "ARM64");
#endif

            var options = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = outputPath,
                target = BuildTarget.StandaloneOSX,
                targetGroup = BuildTargetGroup.Standalone,
                options = BuildOptions.Development
            };

            BuildReport report = BuildPipeline.BuildPlayer(options);
            LogBuildResult("macOS v0.20.1 ARM64 Mono Metal (Lifecycle & Health Dev)", outputPath, report);
        }

        [MenuItem("IronFrontier/Build/Build macOS v0.20.2 (Dynamic Aim, Distance & Audio ARM64 Dev)")]
        public static void BuildMacOSv0202()
        {
            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Standalone, BuildTarget.StandaloneOSX))
            {
                throw new InvalidOperationException(
                    "BLOCKED: Mac Standalone Build Support module is not installed for this Unity Editor.");
            }

            string[] scenes = GetEnabledBuildScenes();
            EnsureAndValidateReleaseStartupConfig(scenes);
            string outputPath = GetProjectRelativeFullPath(MacV0202OutputRelativePath);
            if (Directory.Exists(outputPath))
            {
                Directory.Delete(outputPath, true);
            }
            EnsureParentDirectory(outputPath);

            ConfigureCommonDesktopPlayerSettings();
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneOSX, new[] { GraphicsDeviceType.Metal });
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneOSX, false);

#if UNITY_EDITOR_OSX
            UnityEditor.OSXStandalone.UserBuildSettings.architecture = OSArchitecture.ARM64;
#else
            EditorUserBuildSettings.SetPlatformSettings("OSXUniversal", "Architecture", "ARM64");
#endif

            var options = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = outputPath,
                target = BuildTarget.StandaloneOSX,
                targetGroup = BuildTargetGroup.Standalone,
                options = BuildOptions.Development
            };

            BuildReport report = BuildPipeline.BuildPlayer(options);
            LogBuildResult("macOS v0.20.2 ARM64 Mono Metal (Dynamic Aim, Distance & Audio Dev)", outputPath, report);
        }

        [MenuItem("IronFrontier/Build/Build macOS v0.20.3 (Vehicle Contact & Audio ARM64 Dev)")]
        public static void BuildMacOSv0203()
        {
            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Standalone, BuildTarget.StandaloneOSX))
            {
                throw new InvalidOperationException(
                    "BLOCKED: Mac Standalone Build Support module is not installed for this Unity Editor.");
            }

            string[] scenes = GetEnabledBuildScenes();
            EnsureAndValidateReleaseStartupConfig(scenes);
            string outputPath = GetProjectRelativeFullPath(MacV0203OutputRelativePath);
            if (Directory.Exists(outputPath))
            {
                Directory.Delete(outputPath, true);
            }
            EnsureParentDirectory(outputPath);

            ConfigureCommonDesktopPlayerSettings();
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneOSX, new[] { GraphicsDeviceType.Metal });
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneOSX, false);

#if UNITY_EDITOR_OSX
            UnityEditor.OSXStandalone.UserBuildSettings.architecture = OSArchitecture.ARM64;
#else
            EditorUserBuildSettings.SetPlatformSettings("OSXUniversal", "Architecture", "ARM64");
#endif

            var options = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = outputPath,
                target = BuildTarget.StandaloneOSX,
                targetGroup = BuildTargetGroup.Standalone,
                options = BuildOptions.Development
            };

            BuildReport report = BuildPipeline.BuildPlayer(options);
            LogBuildResult("macOS v0.20.3 ARM64 Mono Metal (Vehicle Contact & Audio Dev)", outputPath, report);
        }

        [MenuItem("IronFrontier/Build/Build macOS v0.22 (IF-012 Combat Audio & VFX ARM64 Dev)")]
        public static void BuildMacOSv022()
        {
            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Standalone, BuildTarget.StandaloneOSX))
            {
                throw new InvalidOperationException(
                    "BLOCKED: Mac Standalone Build Support module is not installed for this Unity Editor.");
            }

            string[] scenes = GetEnabledBuildScenes();
            EnsureAndValidateReleaseStartupConfig(scenes);
            string outputPath = GetProjectRelativeFullPath(MacV022OutputRelativePath);
            if (Directory.Exists(outputPath))
            {
                Directory.Delete(outputPath, true);
            }
            EnsureParentDirectory(outputPath);

            ConfigureCommonDesktopPlayerSettings();
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneOSX, new[] { GraphicsDeviceType.Metal });
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneOSX, false);

#if UNITY_EDITOR_OSX
            UnityEditor.OSXStandalone.UserBuildSettings.architecture = OSArchitecture.ARM64;
#else
            EditorUserBuildSettings.SetPlatformSettings("OSXUniversal", "Architecture", "ARM64");
#endif

            var options = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = outputPath,
                target = BuildTarget.StandaloneOSX,
                targetGroup = BuildTargetGroup.Standalone,
                options = BuildOptions.Development
            };

            BuildReport report = BuildPipeline.BuildPlayer(options);
            LogBuildResult("macOS v0.22 ARM64 Mono Metal (IF-012 Combat Audio & VFX Dev)", outputPath, report);
        }

        [MenuItem("IronFrontier/Build/Build macOS v0.24 (IF-013 Destruction, Spectator & Respawn ARM64 Dev)")]
        public static void BuildMacOSv024()
        {
            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Standalone, BuildTarget.StandaloneOSX))
            {
                throw new InvalidOperationException(
                    "BLOCKED: Mac Standalone Build Support module is not installed for this Unity Editor.");
            }

            string[] scenes = GetEnabledBuildScenes();
            EnsureAndValidateReleaseStartupConfig(scenes);
            string outputPath = GetProjectRelativeFullPath(MacV024OutputRelativePath);
            if (Directory.Exists(outputPath))
            {
                Directory.Delete(outputPath, true);
            }
            EnsureParentDirectory(outputPath);

            ConfigureCommonDesktopPlayerSettings();
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneOSX, new[] { GraphicsDeviceType.Metal });
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneOSX, false);

#if UNITY_EDITOR_OSX
            UnityEditor.OSXStandalone.UserBuildSettings.architecture = OSArchitecture.ARM64;
#else
            EditorUserBuildSettings.SetPlatformSettings("OSXUniversal", "Architecture", "ARM64");
#endif

            var options = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = outputPath,
                target = BuildTarget.StandaloneOSX,
                targetGroup = BuildTargetGroup.Standalone,
                options = BuildOptions.Development
            };

            BuildReport report = BuildPipeline.BuildPlayer(options);
            LogBuildResult("macOS v0.24 ARM64 Mono Metal (IF-013 Destruction, Spectator & Respawn Dev)", outputPath, report);
        }

        [MenuItem("IronFrontier/Build/Build macOS v0.24-rc1 (IF-013 Corrected Candidate ARM64 Dev)")]
        public static void BuildMacOSv024Rc1()
        {
            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Standalone, BuildTarget.StandaloneOSX))
            {
                throw new InvalidOperationException(
                    "BLOCKED: Mac Standalone Build Support module is not installed for this Unity Editor.");
            }

            string[] scenes = GetEnabledBuildScenes();
            EnsureAndValidateReleaseStartupConfig(scenes);
            string outputPath = GetProjectRelativeFullPath(MacV024Rc1OutputRelativePath);
            if (Directory.Exists(outputPath))
            {
                Directory.Delete(outputPath, true);
            }
            EnsureParentDirectory(outputPath);

            ConfigureCommonDesktopPlayerSettings();
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneOSX, new[] { GraphicsDeviceType.Metal });
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneOSX, false);

#if UNITY_EDITOR_OSX
            UnityEditor.OSXStandalone.UserBuildSettings.architecture = OSArchitecture.ARM64;
#else
            EditorUserBuildSettings.SetPlatformSettings("OSXUniversal", "Architecture", "ARM64");
#endif

            var options = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = outputPath,
                target = BuildTarget.StandaloneOSX,
                targetGroup = BuildTargetGroup.Standalone,
                options = BuildOptions.Development
            };

            BuildReport report = BuildPipeline.BuildPlayer(options);
            LogBuildResult("macOS v0.24-rc1 ARM64 Mono Metal (IF-013 Corrected Candidate Dev)", outputPath, report);
        }

        [MenuItem("IronFrontier/Build/Build macOS v0.24-rc2 (IF-013 Final Native Verification ARM64 Dev)")]
        public static void BuildMacOSv024Rc2()
        {
            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Standalone, BuildTarget.StandaloneOSX))
            {
                throw new InvalidOperationException(
                    "BLOCKED: Mac Standalone Build Support module is not installed for this Unity Editor.");
            }

            string[] scenes = GetEnabledBuildScenes();
            EnsureAndValidateReleaseStartupConfig(scenes);
            string outputPath = GetProjectRelativeFullPath(MacV024Rc2OutputRelativePath);
            if (Directory.Exists(outputPath))
            {
                Directory.Delete(outputPath, true);
            }
            EnsureParentDirectory(outputPath);

            ConfigureCommonDesktopPlayerSettings();
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneOSX, new[] { GraphicsDeviceType.Metal });
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneOSX, false);

#if UNITY_EDITOR_OSX
            UnityEditor.OSXStandalone.UserBuildSettings.architecture = OSArchitecture.ARM64;
#else
            EditorUserBuildSettings.SetPlatformSettings("OSXUniversal", "Architecture", "ARM64");
#endif

            var options = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = outputPath,
                target = BuildTarget.StandaloneOSX,
                targetGroup = BuildTargetGroup.Standalone,
                options = BuildOptions.Development
            };

            BuildReport report = BuildPipeline.BuildPlayer(options);
            LogBuildResult("macOS v0.24-rc2 ARM64 Mono Metal (IF-013 Final Native Verification Dev)", outputPath, report);
        }

        public static void EnsureAndValidateReleaseStartupConfig(string[] enabledScenes = null)
        {
            string[] scenes = enabledScenes ?? GetEnabledBuildScenes();
            bool defaultInBuild = scenes.Any(s =>
                string.Equals(Path.GetFileNameWithoutExtension(s), DefaultGameplayScene, StringComparison.Ordinal));
            if (!defaultInBuild)
            {
                throw new InvalidOperationException(
                    $"ReleaseStartupConfig default gameplay scene '{DefaultGameplayScene}' is missing or disabled in EditorBuildSettings.");
            }

            string dir = Path.GetDirectoryName(ReleaseStartupConfigAssetPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var cfg = AssetDatabase.LoadAssetAtPath<IronFrontier.Core.ReleaseStartupConfig>(ReleaseStartupConfigAssetPath);
            bool created = cfg == null;
            if (created) cfg = ScriptableObject.CreateInstance<IronFrontier.Core.ReleaseStartupConfig>();

            bool dirty = created ||
                         cfg.releaseVersion != AppVersion ||
                         cfg.defaultGameplayScene != DefaultGameplayScene ||
                         cfg.defaultWindowWidth != DefaultWindowWidth ||
                         cfg.defaultWindowHeight != DefaultWindowHeight ||
                         !cfg.defaultWindowed;

            if (dirty)
            {
                cfg.releaseVersion = AppVersion;
                cfg.defaultGameplayScene = DefaultGameplayScene;
                cfg.defaultWindowWidth = DefaultWindowWidth;
                cfg.defaultWindowHeight = DefaultWindowHeight;
                cfg.defaultWindowed = true;
                if (created) AssetDatabase.CreateAsset(cfg, ReleaseStartupConfigAssetPath);
                else EditorUtility.SetDirty(cfg);
                AssetDatabase.SaveAssets();
            }
        }

        private static void ConfigureCommonDesktopPlayerSettings()
        {
            PlayerSettings.companyName = "IronFrontier";
            PlayerSettings.productName = "IronFrontier";
            PlayerSettings.bundleVersion = AppVersion;
            PlayerSettings.macOS.buildNumber = MacBuildNumber;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = DefaultWindowWidth;
            PlayerSettings.defaultScreenHeight = DefaultWindowHeight;
            PlayerSettings.resizableWindow = true;
            PlayerSettings.runInBackground = false;
        }

        private static string[] GetEnabledBuildScenes()
        {
            string[] scenes = EditorBuildSettings.scenes
                .Where(s => s.enabled)
                .Select(s => s.path)
                .ToArray();

            if (scenes.Length == 0)
            {
                throw new InvalidOperationException("No enabled scenes found in EditorBuildSettings.");
            }

            return scenes;
        }

        private static void LogBuildResult(string label, string outputPath, BuildReport report)
        {
            BuildSummary summary = report.summary;
            if (summary.result != BuildResult.Succeeded)
            {
                throw new InvalidOperationException(
                    $"{label} build FAILED (result={summary.result}, errors={summary.totalErrors}, warnings={summary.totalWarnings}).");
            }

            Debug.Log(
                $"[IronFrontier.Build] {label} build SUCCEEDED: path={outputPath}, " +
                $"sizeBytes={summary.totalSize}, duration={summary.totalTime.TotalSeconds:F2}s, " +
                $"warnings={summary.totalWarnings}, errors={summary.totalErrors}.");
        }

        private static string GetProjectRelativeFullPath(string relativePath)
        {
            string projectRoot = Path.GetDirectoryName(Application.dataPath) ?? ".";
            return Path.Combine(projectRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
        }

        private static void EnsureParentDirectory(string filePath)
        {
            string dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
        }
    }
}
