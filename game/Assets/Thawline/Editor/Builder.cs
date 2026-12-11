using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering;

namespace Thawline.EditorTools
{
    /// <summary>
    /// Project setup and one-call builds for every platform.
    ///   Unity -batchmode -quit -projectPath game -executeMethod Thawline.EditorTools.Builder.BuildAll [-thawOut path] [-thawTargets mac,win,linux,android,ios,webgl]
    /// </summary>
    public static class Builder
    {
        public const string Version = "1.0.1";
        public const int AndroidVersionCode = 2;
        public const string BundleId = "com.nearbycoder.thawline";
        const string Scene = "Assets/Scenes/Thawline.unity";

        static string OutRoot
        {
            get
            {
                var a = Environment.GetCommandLineArgs();
                for (int i = 0; i < a.Length - 1; i++) if (a[i] == "-thawOut") return a[i + 1];
                var env = Environment.GetEnvironmentVariable("THAWLINE_BUILD_OUT");
                if (!string.IsNullOrEmpty(env)) return env;
                return Path.GetFullPath(Path.Combine(Application.dataPath, "../../builds"));
            }
        }

        [MenuItem("Thawline/Setup Project")]
        public static void Setup()
        {
            PlayerSettings.productName = "Thawline";
            PlayerSettings.companyName = "nearbycoder";
            PlayerSettings.bundleVersion = Version;
            foreach (var t in new[] { NamedBuildTarget.Standalone, NamedBuildTarget.Android, NamedBuildTarget.iOS, NamedBuildTarget.WebGL })
                PlayerSettings.SetApplicationIdentifier(t, BundleId);
            PlayerSettings.colorSpace = ColorSpace.Linear;
            PlayerSettings.SplashScreen.show = false;
            PlayerSettings.SplashScreen.showUnityLogo = false;
            PlayerSettings.runInBackground = false;
            PlayerSettings.muteOtherAudioSources = false;

            // desktop
            PlayerSettings.fullScreenMode = FullScreenMode.FullScreenWindow;
            PlayerSettings.defaultScreenWidth = 1600;
            PlayerSettings.defaultScreenHeight = 900;
            PlayerSettings.resizableWindow = true;
            PlayerSettings.macRetinaSupport = true;
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneOSX, new[] { GraphicsDeviceType.Metal });
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, new[] { GraphicsDeviceType.Direct3D11, GraphicsDeviceType.Vulkan });
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneLinux64, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneLinux64, new[] { GraphicsDeviceType.Vulkan, GraphicsDeviceType.OpenGLCore });

            // mobile: landscape only
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
            PlayerSettings.allowedAutorotateToLandscapeLeft = true;
            PlayerSettings.allowedAutorotateToLandscapeRight = true;
            PlayerSettings.allowedAutorotateToPortrait = false;
            PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
            PlayerSettings.useAnimatedAutorotation = true;

            // android
            PlayerSettings.Android.bundleVersionCode = AndroidVersionCode;
            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel26;
            PlayerSettings.Android.targetSdkVersion = AndroidSdkVersions.AndroidApiLevelAuto;
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.Android.renderOutsideSafeArea = true;
            PlayerSettings.Android.startInFullscreen = true;
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.Vulkan, GraphicsDeviceType.OpenGLES3 });
            PlayerSettings.SetManagedStrippingLevel(NamedBuildTarget.Android, ManagedStrippingLevel.Low);

            // ios
            PlayerSettings.iOS.buildNumber = AndroidVersionCode.ToString();
            PlayerSettings.iOS.targetOSVersionString = "15.0";
            PlayerSettings.iOS.requiresFullScreen = true;
            PlayerSettings.iOS.hideHomeButton = false;
            PlayerSettings.iOS.appleEnableAutomaticSigning = true;
            PlayerSettings.SetManagedStrippingLevel(NamedBuildTarget.iOS, ManagedStrippingLevel.Low);

            // webgl
            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Gzip;
            PlayerSettings.WebGL.decompressionFallback = true;
            PlayerSettings.WebGL.dataCaching = true;
            PlayerSettings.WebGL.exceptionSupport = WebGLExceptionSupport.None;
            PlayerSettings.WebGL.initialMemorySize = 256;
            PlayerSettings.WebGL.maximumMemorySize = 2048;
            PlayerSettings.WebGL.memoryGrowthMode = WebGLMemoryGrowthMode.Geometric;
            PlayerSettings.WebGL.nameFilesAsHashes = false;
            PlayerSettings.WebGL.showDiagnostics = false;
            PlayerSettings.SetManagedStrippingLevel(NamedBuildTarget.WebGL, ManagedStrippingLevel.Low);
            var tpl = "PROJECT:Thawline";
            if (Directory.Exists(Path.Combine(Application.dataPath, "WebGLTemplates/Thawline"))) PlayerSettings.WebGL.template = tpl;

            SetIcons();
            EnsureScene();
            AssetDatabase.SaveAssets();
            Debug.Log("[Builder] project setup done");
        }

        static void SetIcons()
        {
            var icon = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Thawline/Art/AppIcon.png");
            if (icon == null) return;
            foreach (var t in new[] { NamedBuildTarget.Unknown, NamedBuildTarget.Standalone, NamedBuildTarget.iOS, NamedBuildTarget.WebGL })
            {
                var sizes = PlayerSettings.GetIconSizes(t, IconKind.Any);
                if (sizes.Length == 0) continue;
                PlayerSettings.SetIcons(t, Enumerable.Repeat(icon, sizes.Length).ToArray(), IconKind.Any);
            }
            // iOS needs every kind filled in (app, spotlight, settings, notification, marketing)
            foreach (IconKind k in Enum.GetValues(typeof(IconKind)))
            {
                if (k == IconKind.Any) continue;
                var sizes = PlayerSettings.GetIconSizes(NamedBuildTarget.iOS, k);
                if (sizes.Length > 0) PlayerSettings.SetIcons(NamedBuildTarget.iOS, Enumerable.Repeat(icon, sizes.Length).ToArray(), k);
            }
            // android adaptive + legacy + round
            var fg = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Thawline/Art/AppIconForeground.png") ?? icon;
            var bg = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Thawline/Art/AppIconBackground.png") ?? icon;
            var kind = UnityEditor.Android.AndroidPlatformIconKind.Adaptive;
            var icons = PlayerSettings.GetPlatformIcons(NamedBuildTarget.Android, kind);
            foreach (var pi in icons) pi.SetTextures(bg, fg);
            PlayerSettings.SetPlatformIcons(NamedBuildTarget.Android, kind, icons);
        }

        static void EnsureScene()
        {
            if (!File.Exists(Path.Combine(Application.dataPath, "../" + Scene)))
            {
                // an empty scene: GameRoot builds everything at runtime
                var s = UnityEditor.SceneManagement.EditorSceneManager.NewScene(UnityEditor.SceneManagement.NewSceneSetup.EmptyScene, UnityEditor.SceneManagement.NewSceneMode.Single);
                UnityEditor.SceneManagement.EditorSceneManager.SaveScene(s, Scene);
            }
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(Scene, true) };
        }

        // ------------------------------------------------------------------ builds
        [MenuItem("Thawline/Build/macOS")] public static void BuildMac() => Build(BuildTarget.StandaloneOSX, "mac/Thawline.app");
        [MenuItem("Thawline/Build/Windows")] public static void BuildWindows() => Build(BuildTarget.StandaloneWindows64, "windows/Thawline.exe");
        [MenuItem("Thawline/Build/Linux")] public static void BuildLinux() => Build(BuildTarget.StandaloneLinux64, "linux/Thawline.x86_64");
        [MenuItem("Thawline/Build/Android APK")] public static void BuildAndroid() => Build(BuildTarget.Android, "android/Thawline.apk");
        [MenuItem("Thawline/Build/iOS (Xcode project)")] public static void BuildIOS() => Build(BuildTarget.iOS, "ios");
        [MenuItem("Thawline/Build/WebGL")] public static void BuildWebGL() => Build(BuildTarget.WebGL, "webgl");

        [MenuItem("Thawline/Build/All")]
        public static void BuildAll()
        {
            string targets = "mac,win,linux,android,ios,webgl";
            var a = Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++) if (a[i] == "-thawTargets") targets = a[i + 1];
            bool ok = true;
            foreach (var t in targets.Split(','))
            {
                switch (t.Trim())
                {
                    case "mac": ok &= Build(BuildTarget.StandaloneOSX, "mac/Thawline.app"); break;
                    case "win": ok &= Build(BuildTarget.StandaloneWindows64, "windows/Thawline.exe"); break;
                    case "linux": ok &= Build(BuildTarget.StandaloneLinux64, "linux/Thawline.x86_64"); break;
                    case "android": ok &= Build(BuildTarget.Android, "android/Thawline.apk"); break;
                    case "ios": ok &= Build(BuildTarget.iOS, "ios"); break;
                    case "webgl": ok &= Build(BuildTarget.WebGL, "webgl"); break;
                }
            }
            if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
        }

        static bool Build(BuildTarget target, string rel)
        {
            AssetDatabase.Refresh();
            Setup();
            var group = BuildPipeline.GetBuildTargetGroup(target);
            if (target == BuildTarget.Android) EditorUserBuildSettings.buildAppBundle = false;
            if (target == BuildTarget.StandaloneOSX)
                UnityEditor.OSXStandalone.UserBuildSettings.architecture = UnityEditor.Build.OSArchitecture.x64ARM64;
            string path = Path.Combine(OutRoot, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var opts = new BuildPlayerOptions
            {
                scenes = new[] { Scene },
                locationPathName = path,
                target = target,
                targetGroup = group,
                options = BuildOptions.None,
            };
            var report = BuildPipeline.BuildPlayer(opts);
            var s = report.summary;
            Debug.Log($"[Builder] {target}: {s.result}  {s.totalSize / (1024f * 1024f):0.0} MB  {s.totalTime.TotalSeconds:0}s  errors {s.totalErrors}  -> {path}");
            return s.result == BuildResult.Succeeded;
        }
    }
}
