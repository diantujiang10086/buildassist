using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace BuildAssist
{
    // Build Assist 的定位：检查目标平台的打包环境，并在存在缺失时一键自动补全。
    // 构建不是本工具的功能：环境补全后直接使用 Unity 自带的 Build Settings 构建即可。
    // 构建相关的代码（BuildChecks.Build / BatchBuild / BuildResume / BuildContinuation）仅供开发验证使用。
    public class BuildAssistWindow : EditorWindow
    {
        BuildTarget target;
        string manifestPath = "";
        ResourceManifest manifest;
        string message = "";
        ResourceDownload download;
        bool downloading;
        Vector2 scroll;
        ModuleInstaller installer;
        InstallerKind installerKind;
        string installerPath = "";
        string installerName = "";
        ModuleDownloader direct;

        [MenuItem("Tools/Build Assist")]
        static void Open() { GetWindow<BuildAssistWindow>("Build Assist"); }

        void OnEnable()
        {
            // 模块安装器自动检测（Unity CLI 优先，其次 Unity Hub 3），无需用户选择。
            RefreshInstaller();
            target = EditorUserBuildSettings.activeBuildTarget;
            manifestPath = SessionState.GetString("BuildAssist.manifest", Path.GetFullPath("BuildAssist.resources.json"));
            if (File.Exists(manifestPath))
            {
                try
                {
                    manifest = ResourceManifest.Load(manifestPath);
                    foreach (var entry in manifest.resources) ResourceManifest.Validate(entry);
                }
                catch (Exception e) { manifest = null; message = e.Message; }
            }
            EditorApplication.update += Tick;
        }

        void OnDisable()
        {
            if (installer != null) { installer.Dispose(); installer = null; }
            if (direct != null) { direct.Dispose(); direct = null; }
            SessionState.SetString("BuildAssist.manifest", manifestPath ?? "");
            EditorApplication.update -= Tick;
            if (download != null) { download.Dispose(); download = null; }
            downloading = false;
        }

        int CountMissingResources()
        {
            if (manifest == null) return 0;
            int count = 0;
            foreach (var entry in manifest.resources)
                if (!ResourceManifest.Current(entry)) count++;
            return count;
        }

        bool ManifestRequired()
        {
            return manifest == null && !string.IsNullOrEmpty(manifestPath) &&
                (File.Exists(manifestPath) || manifestPath != Path.GetFullPath("BuildAssist.resources.json"));
        }

        void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.LabelField("Build Assist", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Unity", Application.unityVersion);
            EditorGUILayout.LabelField("系统", Application.platform.ToString());
            EditorGUILayout.Space();

            bool busy = installer != null || downloading || direct != null;
            using (new EditorGUI.DisabledScope(busy))
            {
                // ===== 目标平台环境信息 =====
                EditorGUILayout.LabelField("环境信息", EditorStyles.boldLabel);
                var selected = (BuildTarget)EditorGUILayout.EnumPopup("目标平台", target);
                if (selected != target) target = selected;

                bool supported = BuildChecks.Supported(target);
                int missing = 0;
                EditorGUILayout.LabelField((supported ? "✓ " : "✗ ") + "平台模块：" + (supported ? "已安装" : "缺失"));
                if (!supported) missing++;

                bool toolsMissing = false;
                if (target == BuildTarget.Android)
                {
                    bool sdk, ndk, jdk;
                    bool toolsReady = ModuleInstaller.AndroidToolsStatus(out sdk, out ndk, out jdk);
                    toolsMissing = supported && !toolsReady;
                    EditorGUI.indentLevel++;
                    EditorGUILayout.LabelField((sdk ? "✓ " : "✗ ") + "Android SDK：" + (sdk ? "OK" : "缺失"));
                    EditorGUILayout.LabelField((ndk ? "✓ " : "✗ ") + "Android NDK：" + (ndk ? "OK" : "缺失"));
                    EditorGUILayout.LabelField((jdk ? "✓ " : "✗ ") + "Android OpenJDK：" + (jdk ? "OK" : "缺失"));
                    EditorGUI.indentLevel--;
                    if (toolsMissing) missing++;
                }

                int sceneCount = BuildChecks.Scenes().Length;
                int missingScenes = BuildChecks.MissingScenes().Length;
                EditorGUILayout.LabelField((sceneCount > 0 && missingScenes == 0 ? "✓ " : "✗ ") + "启用场景：" + sceneCount);
                if (sceneCount == 0 || missingScenes > 0) missing++;
                if (missingScenes > 0) EditorGUILayout.HelpBox("部分启用的场景文件不存在。", MessageType.Error);

                var issues = BuildChecks.EnvironmentIssues(target);
                EditorGUILayout.LabelField((issues.Length == 0 ? "✓ " : "✗ ") + "构建配置：" +
                    (issues.Length == 0 ? "OK" : issues.Length + " 项问题"));
                if (issues.Length > 0) missing++;
                foreach (var issue in issues) EditorGUILayout.HelpBox(issue, MessageType.Error);

                int missingResources = CountMissingResources();
                bool manifestRequired = ManifestRequired();
                if (manifest != null)
                {
                    EditorGUILayout.LabelField((missingResources == 0 ? "✓ " : "✗ ") + "资源：" +
                        manifest.resources.Length + " 项，" + missingResources + " 项缺失");
                }
                if (missingResources > 0 || manifestRequired) missing++;
                if (manifestRequired) EditorGUILayout.HelpBox("请加载所选资源清单以检查资源。", MessageType.Warning);

                EditorGUILayout.Space();
                if (missing == 0)
                {
                    EditorGUILayout.HelpBox("环境已就绪，可直接使用 Unity 自带的构建（File > Build Settings）。", MessageType.Info);
                    if (GUILayout.Button("打开构建设置")) OpenBuildSettings();
                }
                else
                {
                    EditorGUILayout.HelpBox("环境存在缺失，点击下方按钮即可自动补全。", MessageType.Warning);
                    // 平台模块缺失或 Android 工具链缺失时，都会由自动检测到的安装器或直接下载补装。
                    bool needInstall = !supported || toolsMissing;
                    if (needInstall)
                    {
                        string installerInfo = string.IsNullOrEmpty(installerPath)
                            ? "未检测到 Unity Hub 3 或 Unity CLI，将直接下载 Unity 官方模块进行补全。"
                            : "安装器：" + installerName + " — " + installerPath;
                        EditorGUILayout.LabelField(installerInfo, EditorStyles.wordWrappedLabel);
                    }
                    if (GUILayout.Button("一键补全", GUILayout.Height(28))) Complete();
                }

                // ===== 资源清单（可选） =====
                EditorGUILayout.Space();
                bool manifestOpen = SessionState.GetBool("BuildAssist.manifestFoldout", false) || manifestRequired;
                manifestOpen = EditorGUILayout.Foldout(manifestOpen, "资源清单（可选）");
                SessionState.SetBool("BuildAssist.manifestFoldout", manifestOpen);
                if (manifestOpen)
                {
                    var editedPath = EditorGUILayout.TextField("资源清单路径", manifestPath);
                    if (editedPath != manifestPath) { manifestPath = editedPath; manifest = null; }
                    if (GUILayout.Button("选择清单"))
                    {
                        var path = EditorUtility.OpenFilePanel("资源清单", Application.dataPath, "json");
                        if (!string.IsNullOrEmpty(path)) { manifestPath = path; manifest = null; }
                    }
                    if (GUILayout.Button("加载清单"))
                    {
                        try
                        {
                            var loaded = ResourceManifest.Load(manifestPath);
                            foreach (var entry in loaded.resources) ResourceManifest.Validate(entry);
                            manifest = loaded;
                            message = "资源清单已加载。";
                        }
                        catch (Exception e) { manifest = null; message = e.Message; }
                    }
                }
            }

            if (installer != null) EditorGUILayout.HelpBox("安装器运行中……", MessageType.Info);
            if (direct != null)
            {
                EditorGUILayout.HelpBox(direct.Status, MessageType.Info);
                if (GUILayout.Button("取消下载"))
                {
                    direct.Cancel();
                    direct.Dispose();
                    direct = null;
                    message = "已取消下载。";
                }
            }
            if (downloading)
            {
                EditorGUILayout.LabelField(download != null ? download.Status : "正在下载缺失资源……", EditorStyles.wordWrappedLabel);
                if (GUILayout.Button("取消下载")) StopDownload("已取消下载。");
            }
            if (!string.IsNullOrEmpty(message)) EditorGUILayout.HelpBox(message, MessageType.Info);
            EditorGUILayout.EndScrollView();
        }

        // 一键补全：自动安装缺失的平台模块/工具链、下载缺失资源；需要手动处理的项自动打开对应设置窗口。
        void Complete()
        {
            bool supported = BuildChecks.Supported(target);
            bool sdk = false, ndk = false, jdk = false;
            bool toolsReady = true;
            if (target == BuildTarget.Android) toolsReady = ModuleInstaller.AndroidToolsStatus(out sdk, out ndk, out jdk);
            bool needInstall = !supported || (target == BuildTarget.Android && !toolsReady);
            int missingResources = CountMissingResources();
            bool needDownload = manifest != null && missingResources > 0;
            int sceneCount = BuildChecks.Scenes().Length;
            int missingScenes = BuildChecks.MissingScenes().Length;
            var issues = BuildChecks.EnvironmentIssues(target);
            bool manifestRequired = ManifestRequired();
            bool needSettings = sceneCount == 0 || missingScenes > 0 || issues.Length > 0;

            message = "";
            bool started = false;
            if (needInstall)
            {
                RefreshInstaller();
                if (string.IsNullOrEmpty(ModuleInstaller.ModuleId(target)))
                {
                    message = "当前目标平台不支持自动安装。";
                    return;
                }
                bool hasInstaller = !string.IsNullOrEmpty(installerPath) && File.Exists(installerPath);
                if (!hasInstaller)
                {
                    if (ModuleDownloader.HostSupported)
                    {
                        // 没有 Hub/CLI 时直接下载官方模块。
                        StartDirect();
                        started = direct != null;
                    }
                    else
                    {
                        message = "未检测到 Unity Hub 3 或 Unity CLI。请先安装 Unity Hub 3 或 Unity CLI，然后重新打开本窗口。";
                        if (needDownload) { StartDownload(); started = true; }
                        return;
                    }
                }
                else
                {
                    var prompt = target == BuildTarget.Android
                        ? "将自动安装目标平台模块及 Android SDK/NDK/OpenJDK，是否继续？"
                        : "将自动安装目标平台模块，是否继续？";
                    if (!EditorUtility.DisplayDialog("补全环境",
                        prompt + "\n\n安装器已自动检测。安装会修改编辑器目录，可能需要管理员权限。" +
                        "\n" + installerName + " — " + installerPath,
                        "补全", "取消"))
                        return;
                    StartInstall();
                    started = true;
                }
            }
            if (needDownload)
            {
                StartDownload();
                started = true;
            }
            if (needSettings)
            {
                if (sceneCount == 0 || missingScenes > 0) OpenBuildSettings();
                else SettingsService.OpenProjectSettings("Project/Player");
                message = "部分项目需要手动设置，已为你打开对应设置窗口。";
            }
            else if (manifestRequired)
            {
                message = "请加载所选资源清单以检查资源。";
            }
            else if (!started)
            {
                message = "环境已就绪，可直接使用 Unity 自带的构建（File > Build Settings）。";
            }
        }

        static Type FindEditorType(string fullName)
        {
            var type = Type.GetType(fullName);
            if (type != null) return type;
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                type = assembly.GetType(fullName);
                if (type != null) return type;
            }
            return null;
        }

        static bool TryShowEditorWindow(string typeName, params string[] methods)
        {
            var type = FindEditorType(typeName);
            if (type == null) return false;
            foreach (var name in methods)
            {
                var method = type.GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
                    null, Type.EmptyTypes, null);
                if (method == null) continue;
                try { method.Invoke(null, null); return true; }
                catch (Exception) { }
            }
            if (typeof(EditorWindow).IsAssignableFrom(type))
            {
                try { EditorWindow.GetWindow(type, false, ObjectNames.NicifyVariableName(type.Name), true); return true; }
                catch (Exception) { }
            }
            return false;
        }

        // 打开 Unity 自带的构建窗口。Unity 6 起 Build Settings 改为 Build Profiles 窗口，
        // 通过反射调用窗口类型的方法，避免菜单名随版本变化导致 ExecuteMenuItem 报错。
        static void OpenBuildSettings()
        {
            if (TryShowEditorWindow("UnityEditor.Build.Profile.BuildProfileWindow", "ShowBuildProfileWindow")) return;
            if (TryShowEditorWindow("UnityEditor.BuildPlayerWindow", "ShowBuildPlayerWindow", "ShowBuildWindow")) return;
            if (EditorApplication.ExecuteMenuItem("File/Build Settings...")) return;
            EditorApplication.ExecuteMenuItem("File/Build Profiles");
        }

        void RefreshInstaller()
        {
            if (installer != null) return;
            if (!string.IsNullOrEmpty(installerPath) && File.Exists(installerPath)) return;
            InstallerKind kind;
            string path, name;
            if (ModuleInstaller.DetectInstaller(out kind, out path, out name))
            {
                installerKind = kind;
                installerPath = path;
                installerName = name;
            }
            else
            {
                installerKind = InstallerKind.Hub3;
                installerPath = "";
                installerName = "";
            }
        }

        void StartInstall()
        {
            try
            {
                installer = new ModuleInstaller();
                installer.Start(installerPath, installerKind, target);
            }
            catch (Exception e)
            {
                if (installer != null) installer.Dispose();
                installer = null;
                message = "模块安装失败：" + e.Message;
            }
        }

        void StartDirect()
        {
            try
            {
                direct = new ModuleDownloader(target);
                direct.Start();
            }
            catch (Exception e)
            {
                if (direct != null) direct.Dispose();
                direct = null;
                message = "模块下载失败：" + e.Message;
            }
        }

        void StartDownload()
        {
            downloading = true;
        }

        void StopDownload(string status)
        {
            if (download != null) { download.Dispose(); download = null; }
            downloading = false;
            message = status;
            Repaint();
        }

        void Tick()
        {
            if (installer != null && installer.Finished)
            {
                string result = installer.Result();
                Debug.Log(result);
                installer.Dispose();
                installer = null;
                if (result.StartsWith("Installer exit code: 0\n"))
                    message = "模块安装完成，请重启 Unity 编辑器后重新打开本窗口确认环境。";
                else if (ModuleDownloader.HostSupported && !string.IsNullOrEmpty(ModuleInstaller.ModuleId(target)))
                {
                    // 手动安装/解压的编辑器不被 Hub 管理，Hub 会报 "No modules found for this editor"。
                    // 此时自动改为直接下载官方模块。
                    Debug.Log("Build Assist: Unity Hub could not install modules, falling back to direct module download.\n" + result);
                    message = "Unity Hub 无法为该编辑器安装模块（可能是手动安装的编辑器），正在改为直接下载官方模块……";
                    StartDirect();
                }
                else
                {
                    var detail = result.Length > 500 ? result.Substring(0, 500) + "..." : result;
                    message = "模块安装失败：" + "\n" + detail;
                }
                Repaint();
            }
            if (direct != null)
            {
                if (direct.Poll())
                {
                    message = direct.Failed
                        ? direct.Status
                        : "模块安装完成，请重启 Unity 编辑器后重新打开本窗口确认环境。";
                    direct.Dispose();
                    direct = null;
                }
                Repaint();
            }
            if (!downloading) return;
            try
            {
                if (download == null) download = new ResourceDownload(manifest);
                if (download.Poll())
                {
                    AssetDatabase.Refresh();
                    StopDownload("资源已补全。");
                    return;
                }
                Repaint();
            }
            catch (Exception e) { StopDownload("资源下载失败：" + e.Message); }
        }
    }
}
