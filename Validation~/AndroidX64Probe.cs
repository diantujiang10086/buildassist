using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
#if UNITY_7000_0_OR_NEWER
using UnityEngine.Rendering.Universal;
#endif

// 构建 Android APK，用于在 x86 模拟器上原生运行验证，
// 彻底规避 armeabi-v7a 经 libhoudini 转译导致的图形线程崩溃。
// 支持从环境变量选择架构/后端：
//   BUILD_ARCH    X86_64（默认）| ARM64 | X86
//   BUILD_BACKEND IL2CPP（2019+ 默认）| Mono（旧版默认）
// 旧版 Unity（<2019）通过 EditorPrefs 配置外部 SDK/JDK 路径，
// 并使用 BuildPipeline 旧 API 构建（插件包依赖 2020.2+ API，旧版不加载）。
public static class AndroidX64Probe
{
    static string Output = "Builds/Android/Game-x86_64.apk";

    public static void Run()
    {
        try
        {
            var archEnv = Environment.GetEnvironmentVariable("BUILD_ARCH");
            var archName = string.IsNullOrEmpty(archEnv) ? "X86_64" : archEnv.ToUpperInvariant();
            if (archName == "ARM64") Output = "Builds/Android/Game-arm64.apk";
            else if (archName == "X86") Output = "Builds/Android/Game-x86.apk";

            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
                throw new Exception("Android target was not activated.");

            // 将 Android SDK/NDK/JDK 指向内置或指定工具目录，避免依赖全局 External Tools 配置。
            UseBundledTools();

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // 构建带明确可辨识内容的场景：蓝色清屏背景 + 红色立方体 + 定向光。
            // 截图若显示蓝色背景与红色方块，即可客观证明渲染管线正常，而非空场景的纯色。
            var camGo = new GameObject("VerificationCamera");
            camGo.tag = "MainCamera";
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.05f, 0.25f, 0.75f, 1f); // 明显蓝色
            cam.transform.position = new Vector3(0f, 0f, -5f);
            cam.transform.rotation = Quaternion.identity;
#if UNITY_7000_0_OR_NEWER
            camGo.AddComponent<UniversalAdditionalCameraData>();
#endif

            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = "RedCube";
            cube.transform.position = Vector3.zero;
            cube.transform.localScale = new Vector3(1.6f, 1.6f, 1.6f);
            // Unity 7 禁用 Built-in 渲染管线（官方说明：渲染黑屏），必须使用 URP 的 Lit 着色器。
            Shader cubeShader = Shader.Find("Standard");
#if UNITY_7000_0_OR_NEWER
            var urpLit = Shader.Find("Universal Render Pipeline/Lit");
            if (urpLit != null) cubeShader = urpLit;
#endif
            var mat = new Material(cubeShader);
            mat.color = new Color(0.95f, 0.1f, 0.1f, 1f); // 明显红色
            mat.SetColor("_BaseColor", new Color(0.95f, 0.1f, 0.1f, 1f));
            cube.GetComponent<Renderer>().material = mat;

            var lightGo = new GameObject("DirectionalLight");
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.4f;
            lightGo.transform.rotation = Quaternion.Euler(45f, -30f, 0f);

            // 运行时诊断探针：若 Assets/ValidationRuntimeProbe.cs 已编译进 Assembly-CSharp，则挂到相机上。
            // 用于记录图形设备信息、帧缓冲回读颜色与 Unity 自身截图，排查“进程存活但画面全黑”。
            Type probeType = null;
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                probeType = assembly.GetType("ValidationRuntimeProbe");
                if (probeType != null) break;
            }
            if (probeType != null)
            {
                camGo.AddComponent(probeType);
                Debug.Log("ANDROID_BUILD_RUNTIME_PROBE attached");
            }

#if UNITY_7000_0_OR_NEWER
            // Unity 7 已禁用 Built-in Render Pipeline 的渲染路径（7000.0.0a20 发布说明：
            // "Graphics: Disabled Built-in Render Pipeline rendering paths, render black instead."），
            // 使用内置管线的工程会直接渲染成黑屏。验证场景改用 URP：创建并挂载 URP 管线资产。
            SetupUrpPipeline();
#endif

            EditorSceneManager.SaveScene(scene, "Assets/Test.unity");
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene("Assets/Test.unity", true) };

            SetApplicationIdentifier("com.buildassist.validation.x64");
#if UNITY_2018_2_OR_NEWER
            EditorUserBuildSettings.buildAppBundle = false;
#endif

            // 后端：旧版默认 Mono（x86 32 位原生，无转译），新版默认 IL2CPP。
            var backendEnv = Environment.GetEnvironmentVariable("BUILD_BACKEND");
            bool useMono = string.Equals(backendEnv, "Mono", StringComparison.OrdinalIgnoreCase);
#if !UNITY_2019_1_OR_NEWER
            if (string.IsNullOrEmpty(backendEnv)) useMono = true;
#endif
            if (useMono)
                PlayerSettings.SetScriptingBackend(BuildTargetGroup.Android, ScriptingImplementation.Mono2x);
            else
                PlayerSettings.SetScriptingBackend(BuildTargetGroup.Android, ScriptingImplementation.IL2CPP);

            SetArchitecture(archName);

            // 可选图形 API（环境变量 BUILD_GRAPHICS）：
            //   GLES   -> 仅 OpenGLES3（Unity 7 默认 Vulkan，在 ARM 转译模拟器上黑屏时改用 GLES）
            //   VULKAN -> 仅 Vulkan
            // 未设置时保持编辑器默认（Unity 7 为 Vulkan，旧版为自动）。
#if UNITY_2019_1_OR_NEWER
            var gfxEnv = Environment.GetEnvironmentVariable("BUILD_GRAPHICS");
            if (!string.IsNullOrEmpty(gfxEnv))
            {
                var gfxName = gfxEnv.ToUpperInvariant();
                if (gfxName == "GLES" || gfxName == "GLES3")
                {
                    PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
                    PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.OpenGLES3 });
                    Debug.Log("ANDROID_BUILD_GRAPHICS OpenGLES3");
                }
                else if (gfxName == "VULKAN")
                {
                    PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
                    PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.Vulkan });
                    Debug.Log("ANDROID_BUILD_GRAPHICS Vulkan");
                }
            }
#endif
            // 可选：关闭 Optimized Frame Pacing（Swappy）。在 ARM 转译模拟器上 Swappy 可能导致画面不呈现（黑屏）。
#if UNITY_2020_1_OR_NEWER
            var pacingEnv = Environment.GetEnvironmentVariable("BUILD_FRAME_PACING");
            if (!string.IsNullOrEmpty(pacingEnv) && pacingEnv.ToUpperInvariant() == "OFF")
            {
                PlayerSettings.Android.optimizedFramePacing = false;
                Debug.Log("ANDROID_BUILD_FRAME_PACING off");
            }
#endif

            Debug.Log("ANDROID_BUILD_ARCH " + archName + " backend=" + (useMono ? "Mono" : "IL2CPP"));

            // 插件包可用时走 BuildAssist.BuildChecks；否则走独立构建回退（旧版验证）。
            Type checks = null;
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                checks = assembly.GetType("BuildAssist.BuildChecks");
                if (checks != null) break;
            }
            if (checks != null)
            {
                var report = checks.GetMethod("Build").Invoke(null, new object[] { BuildTarget.Android, Output, false });
                var summary = report.GetType().GetProperty("summary").GetValue(report, null);
                var result = summary.GetType().GetProperty("result").GetValue(summary, null).ToString();
                if (result != "Succeeded" || !File.Exists(Output))
                    throw new Exception("build result: " + result);
            }
            else
            {
                Debug.Log("ANDROID_X64_STANDALONE_BUILD");
                BuildStandalone();
            }

            Debug.Log("ANDROID_X64_BUILD_SUCCEEDED " + new FileInfo(Output).Length + " bytes");
            EditorApplication.Exit(0);
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            EditorApplication.Exit(1);
        }
    }

#if UNITY_7000_0_OR_NEWER
    static void SetupUrpPipeline()
    {
        Directory.CreateDirectory("Assets/Settings");
        var rendererData = ScriptableObject.CreateInstance<UniversalRendererData>();
        const string rendererPath = "Assets/Settings/ValidationURP_Renderer.asset";
        AssetDatabase.CreateAsset(rendererData, rendererPath);
        ResourceReloader.ReloadAllNullIn(rendererData, UniversalRenderPipelineAsset.packagePath);
        var urp = UniversalRenderPipelineAsset.Create(rendererData);
        const string urpPath = "Assets/Settings/ValidationURP.asset";
        AssetDatabase.CreateAsset(urp, urpPath);
        AssetDatabase.SaveAssets();
        GraphicsSettings.defaultRenderPipeline = urp;
        QualitySettings.renderPipeline = urp;
        Debug.Log("ANDROID_BUILD_PIPELINE URP asset=" + urpPath + " renderer=" + rendererPath);
    }
#endif

    static void BuildStandalone()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Output));
#if UNITY_2018_1_OR_NEWER
        var opts = new BuildPlayerOptions
        {
            target = BuildTarget.Android,
            scenes = new[] { "Assets/Test.unity" },
            locationPathName = Output,
            options = BuildOptions.None
        };
        var report = BuildPipeline.BuildPlayer(opts);
        var result = report.summary.result.ToString();
        if (result != "Succeeded" || !File.Exists(Output))
            throw new Exception("standalone build result: " + result);
#else
        var error = BuildPipeline.BuildPlayer(new[] { "Assets/Test.unity" }, Output, BuildTarget.Android, BuildOptions.None);
        if (!string.IsNullOrEmpty(error) || !File.Exists(Output))
            throw new Exception("standalone build errors: " + error);
#endif
    }

    static void SetApplicationIdentifier(string id)
    {
        var m = typeof(PlayerSettings).GetMethod("SetApplicationIdentifier",
            new[] { typeof(BuildTargetGroup), typeof(string) });
        if (m != null)
        {
            m.Invoke(null, new object[] { BuildTargetGroup.Android, id });
            return;
        }
        var p = typeof(PlayerSettings).GetProperty("applicationIdentifier");
        if (p != null && p.CanWrite)
        {
            p.SetValue(null, id, null);
            return;
        }
        throw new Exception("SetApplicationIdentifier unavailable.");
    }

    static void SetArchitecture(string archName)
    {
#if UNITY_2017_1_OR_NEWER
        var prop = typeof(PlayerSettings.Android).GetProperty("targetArchitectures");
        if (prop == null || !prop.CanWrite) throw new Exception("targetArchitectures unavailable.");
        var enumType = prop.PropertyType;
        string want = archName == "ARM64" ? "ARM64" : (archName == "X86" ? "X86" : "X86_64");
        string match = null;
        foreach (var n in Enum.GetNames(enumType))
            if (string.Equals(n, want, StringComparison.OrdinalIgnoreCase)) { match = n; break; }
        if (match == null && want == "X86_64")
            foreach (var n in Enum.GetNames(enumType))
                if (string.Equals(n, "X86", StringComparison.OrdinalIgnoreCase)) { match = n; break; }
        if (match == null)
            throw new Exception("architecture not supported: " + want + " available=" + string.Join(",", Enum.GetNames(enumType)));
        prop.SetValue(null, Enum.Parse(enumType, match), null);
#else
        // Unity 5.6: targetDevice (x86 / ARMv7)
        var prop = typeof(PlayerSettings.Android).GetProperty("targetDevice");
        if (prop == null || !prop.CanWrite) throw new Exception("targetDevice unavailable.");
        var enumType = prop.PropertyType;
        string want = archName == "X86" ? "x86" : "ARMv7";
        string match = null;
        foreach (var n in Enum.GetNames(enumType))
            if (string.Equals(n, want, StringComparison.OrdinalIgnoreCase)) { match = n; break; }
        if (match == null)
            throw new Exception("targetDevice not supported: " + archName + " available=" + string.Join(",", Enum.GetNames(enumType)));
        prop.SetValue(null, Enum.Parse(enumType, match), null);
#endif
    }

    static string ToolPath(string envName, string fallback)
    {
        var v = Environment.GetEnvironmentVariable(envName);
        if (!string.IsNullOrEmpty(v) && Directory.Exists(v)) return v;
        return fallback;
    }

    static void UseBundledTools()
    {
        // Unity 5.6 的 Mono 2.0 只有两参数 Path.Combine 重载，避免使用三参数版本。
        var root = Path.Combine(Path.Combine(EditorApplication.applicationContentsPath, "PlaybackEngines"), "AndroidPlayer");
        var sdk = ToolPath("BUILD_ANDROID_SDK_ROOT", Path.Combine(root, "SDK"));
        var ndk = ToolPath("BUILD_ANDROID_NDK_ROOT", Path.Combine(root, "NDK"));
        var jdk = ToolPath("BUILD_ANDROID_JDK_ROOT", Path.Combine(root, "OpenJDK"));

#if UNITY_2019_1_OR_NEWER
        var type = Type.GetType("UnityEditor.Android.AndroidExternalToolsSettings, UnityEditor.Android.Extensions");
        if (type == null)
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                type = assembly.GetType("UnityEditor.Android.AndroidExternalToolsSettings");
                if (type != null) break;
            }
        }
        if (type == null) throw new Exception("Android tools settings unavailable.");

        foreach (var pair in new[] { "sdkRootPath:" + sdk, "ndkRootPath:" + ndk, "jdkRootPath:" + jdk })
        {
            var parts = pair.Split(new[] { ':' }, 2);
            var property = type.GetProperty(parts[0]);
            if (!Directory.Exists(parts[1]) || property == null || !property.CanWrite)
                throw new Exception("Bundled tool unavailable: " + parts[1]);
            property.SetValue(null, parts[1], null);
        }
        Debug.Log("ANDROID_X64_BUNDLED_TOOLS_SET sdk=" + sdk + " ndk=" + ndk + " jdk=" + jdk);
#else
        // Old editors (2018/2017/5.6) resolve Android tools via EditorPrefs.
        EditorPrefs.SetString("AndroidSdkRoot", sdk);
        EditorPrefs.SetString("AndroidSDKRoot", sdk);
        EditorPrefs.SetString("AndroidNdkRoot", ndk);
        EditorPrefs.SetString("AndroidNdkRootR16b", ndk);
        EditorPrefs.SetString("AndroidNDKRoot", ndk);
        EditorPrefs.SetString("JdkPath", jdk);
        EditorPrefs.SetString("AndroidJavaRoot", jdk);
        EditorPrefs.SetBool("JdkUseEmbedded", false);
        Debug.Log("ANDROID_X64_LEGACY_TOOLS_PREF_SET sdk=" + sdk + " ndk=" + ndk + " jdk=" + jdk);
#endif
    }
}
