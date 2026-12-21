using System.Collections.Generic;
using UnityEditor;

namespace BuildAssist
{
    public static class BuildLanguage
    {
        const string Key = "BuildAssist.chinese";
        public static bool Chinese
        {
            get => EditorPrefs.GetBool(Key, true);
            set => EditorPrefs.SetBool(Key, value);
        }

        static readonly Dictionary<string, string> translations = new Dictionary<string, string> {
            { "Target", "目标平台" },
            { "Environment info", "环境信息" },
            { "Platform module", "平台模块" },
            { "installed", "已安装" },
            { "missing", "缺失" },
            { "Enabled scenes", "启用场景" },
            { "Some enabled scenes are missing.", "部分启用的场景文件不存在。" },
            { "Build configuration", "构建配置" },
            { "issues", "项问题" },
            { "Resources", "资源" },
            { "entries", "项" },
            { "Load the selected resource manifest to check resources.", "请加载所选资源清单以检查资源。" },
            { "Environment is ready. Use Unity's built-in build (File > Build Settings) to build.", "环境已就绪，可直接使用 Unity 自带的构建（File > Build Settings）。" },
            { "Open Build Settings", "打开构建设置" },
            { "Environment is incomplete. Click the button below to complete it automatically.", "环境存在缺失，点击下方按钮即可自动补全。" },
            { "Complete automatically", "一键补全" },
            { "Complete environment", "补全环境" },
            { "Complete", "补全" },
            { "Cancel", "取消" },
            { "Resource manifest (optional)", "资源清单（可选）" },
            { "Manifest JSON", "资源清单路径" },
            { "Choose manifest", "选择清单" },
            { "Load manifest", "加载清单" },
            { "Manifest loaded.", "资源清单已加载。" },
            { "Installer", "安装器" },
            { "Installer running...", "安装器运行中……" },
            { "Installer detected automatically. Installation modifies the Editor installation and may require administrator approval.", "安装器已自动检测。安装会修改编辑器目录，可能需要管理员权限。" },
            { "No Unity Hub 3 or Unity CLI detected. Install Unity Hub 3 or Unity CLI, then reopen this window.", "未检测到 Unity Hub 3 或 Unity CLI。请先安装 Unity Hub 3 或 Unity CLI，然后重新打开本窗口。" },
            { "Install the target module and Android SDK/NDK/OpenJDK automatically?", "将自动安装目标平台模块及 Android SDK/NDK/OpenJDK，是否继续？" },
            { "Install the target module automatically?", "将自动安装目标平台模块，是否继续？" },
            { "This target platform is not supported by the installer.", "安装器不支持该目标平台。" },
            { "Some items require manual setup. The related settings window has been opened.", "部分项目需要手动设置，已为你打开对应设置窗口。" },
            { "Module installed. Restart the Editor, then reopen this window to confirm the environment.", "模块安装完成，请重启 Unity 编辑器后重新打开本窗口确认环境。" },
            { "Module installation failed: ", "模块安装失败：" },
            { "Unity Hub cannot install modules for this Editor. Downloading official modules directly...", "Unity Hub 无法为该编辑器安装模块（可能是手动安装的编辑器），正在改为直接下载官方模块……" },
            { "Fetching Unity release metadata...", "正在获取 Unity 发布信息……" },
            { "Downloading ", "正在下载 " },
            { "Extracting ", "正在解压 " },
            { "Installing ", "正在安装 " },
            { "Module download failed: ", "模块下载失败：" },
            { "Module download finished but Android tools are still incomplete: ", "模块下载完成，但 Android 工具链仍不完整：" },
            { "Resources are ready.", "资源已补全。" },
            { "Resource download failed: ", "资源下载失败：" },
            { "Downloading resources...", "正在下载缺失资源……" },
            { "Download cancelled.", "已取消下载。" },
            { "Cancel download", "取消下载" }
        };

        public static string Text(string english)
        {
            return Chinese && translations.TryGetValue(english, out var translated) ? translated : english;
        }
    }
}
