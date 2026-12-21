using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace BuildAssist
{
    public enum InstallerKind { UnityCli, Hub3 }

    // Unity installs modules by editor version. The installer must manage this editor.
    public sealed class ModuleInstaller : IDisposable
    {
        Process process;
        Task<string> stdout;
        Task<string> stderr;

        public static string FindHub3()
        {
            string[] candidates = {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Unity Hub", "Unity Hub.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Unity Hub", "Unity Hub.exe"),
                "/Applications/Unity Hub.app/Contents/MacOS/Unity Hub",
                "/opt/unityhub/unityhub",
                "/usr/bin/unityhub",
                "/usr/local/bin/unityhub",
                "/snap/bin/unityhub"
            };
            foreach (var path in candidates)
            {
                try
                {
                    if (!File.Exists(path)) continue;
                    // Windows 下校验主版本为 3；Linux/macOS 的 ELF/Mach-O 无法用 FileVersionInfo 读取版本，存在即可。
                    if (Application.platform == RuntimePlatform.WindowsEditor &&
                        System.Diagnostics.FileVersionInfo.GetVersionInfo(path).FileMajorPart != 3) continue;
                    return path;
                }
                catch (Exception) { }
            }
            return "";
        }

        // 自动定位 Unity CLI（unity / unity.exe）。Unity Hub 3.11+ 会自动安装 CLI，也支持 UNITY_CLI_HOME 自定义位置。
        public static string FindUnityCli()
        {
            string exe = Application.platform == RuntimePlatform.WindowsEditor ? "unity.exe" : "unity";
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string[] roots = {
                Environment.GetEnvironmentVariable("UNITY_CLI_HOME"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".unity"),
                string.IsNullOrEmpty(local) ? "" : Path.Combine(local, "Unity", "CLI"),
                string.IsNullOrEmpty(local) ? "" : Path.Combine(local, "Programs", "Unity", "CLI")
            };
            foreach (var root in roots)
            {
                if (string.IsNullOrEmpty(root)) continue;
                if (IsCliExecutable(Path.Combine(Path.Combine(root, "bin"), exe))) return Path.Combine(Path.Combine(root, "bin"), exe);
                if (IsCliExecutable(Path.Combine(root, exe))) return Path.Combine(root, exe);
            }
            if (Application.platform == RuntimePlatform.WindowsEditor && !string.IsNullOrEmpty(local))
            {
                var alias = Path.Combine(local, "Microsoft", "WindowsApps", "unity.exe");
                if (IsCliExecutable(alias)) return alias;
            }
            var envPath = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (var dir in envPath.Split(Path.PathSeparator))
            {
                if (string.IsNullOrEmpty(dir)) continue;
                var candidate = Path.Combine(dir.Trim('"'), exe);
                if (IsCliExecutable(candidate)) return candidate;
            }
            return "";
        }

        static bool IsCliExecutable(string path)
        {
            try
            {
                if (!File.Exists(path)) return false;
                var full = Path.GetFullPath(path);
                // 排除编辑器本体（...\Editor\Unity.exe），它不是 CLI，不支持 install-modules 子命令。
                if (full.IndexOf("\\Editor\\Unity.exe", StringComparison.OrdinalIgnoreCase) >= 0) return false;
                if (full.IndexOf("/Editor/Unity", StringComparison.OrdinalIgnoreCase) >= 0) return false;
                if (full.IndexOf(".app/Contents/MacOS/Unity", StringComparison.OrdinalIgnoreCase) >= 0) return false;
                return true;
            }
            catch (Exception) { return false; }
        }

        // 自动选择模块安装器：优先 Unity CLI（兼容 Hub 3/4），其次 Unity Hub 3。不向用户暴露选择项。
        public static bool DetectInstaller(out InstallerKind kind, out string path, out string name)
        {
            path = FindUnityCli();
            if (!string.IsNullOrEmpty(path))
            {
                kind = InstallerKind.UnityCli;
                name = AppendVersion("Unity CLI", path);
                return true;
            }
            path = FindHub3();
            if (!string.IsNullOrEmpty(path))
            {
                kind = InstallerKind.Hub3;
                name = AppendVersion("Unity Hub", path);
                return true;
            }
            kind = InstallerKind.Hub3;
            path = "";
            name = "";
            return false;
        }

        static string AppendVersion(string label, string path)
        {
            try
            {
                var v = System.Diagnostics.FileVersionInfo.GetVersionInfo(path);
                if (v.FileMajorPart > 0) return label + " " + v.FileMajorPart + "." + v.FileMinorPart + "." + v.FileBuildPart;
            }
            catch (Exception) { }
            return label;
        }

        // 检查当前生效的 Android 工具链：优先 External Tools 配置，其次编辑器自带目录。
        public static bool AndroidToolsStatus(out bool sdk, out bool ndk, out bool jdk)
        {
            var root = Path.Combine(EditorApplication.applicationContentsPath, "PlaybackEngines", "AndroidPlayer");
            string sdkPath = Path.Combine(root, "SDK");
            string ndkPath = Path.Combine(root, "NDK");
            string jdkPath = Path.Combine(root, "OpenJDK");
            try
            {
                var type = AppDomain.CurrentDomain.GetAssemblies()
                    .Select(a => a.GetType("UnityEditor.Android.AndroidExternalToolsSettings"))
                    .FirstOrDefault(t => t != null);
                if (type != null)
                {
                    var s = type.GetProperty("sdkRootPath").GetValue(null, null) as string;
                    var n = type.GetProperty("ndkRootPath").GetValue(null, null) as string;
                    var j = type.GetProperty("jdkRootPath").GetValue(null, null) as string;
                    if (!string.IsNullOrEmpty(s)) sdkPath = s;
                    if (!string.IsNullOrEmpty(n)) ndkPath = n;
                    if (!string.IsNullOrEmpty(j)) jdkPath = j;
                }
            }
            catch (Exception) { }
            sdk = Directory.Exists(sdkPath);
            ndk = Directory.Exists(ndkPath);
            jdk = Directory.Exists(jdkPath);
            return sdk && ndk && jdk;
        }

        public static string AndroidBundledTools()
        {
            bool sdk, ndk, jdk;
            AndroidToolsStatus(out sdk, out ndk, out jdk);
            return "Android tools — SDK: " + sdk + ", NDK: " + ndk + ", OpenJDK: " + jdk;
        }

        public static bool AndroidBundledToolsPresent()
        {
            bool sdk, ndk, jdk;
            return AndroidToolsStatus(out sdk, out ndk, out jdk);
        }
        public static string ModuleId(BuildTarget target)
        {
            switch (target)
            {
                case BuildTarget.Android: return "android";
                case BuildTarget.iOS: return "ios";
                case BuildTarget.WebGL: return "webgl";
                case BuildTarget.StandaloneWindows:
                case BuildTarget.StandaloneWindows64:
                    return PlayerSettings.GetScriptingBackend(BuildTargetGroup.Standalone) == ScriptingImplementation.IL2CPP
                        ? "windows-il2cpp" : "windows-mono";
                case BuildTarget.StandaloneLinux64:
                    return PlayerSettings.GetScriptingBackend(BuildTargetGroup.Standalone) == ScriptingImplementation.IL2CPP
                        ? "linux-il2cpp" : "linux-mono";
                case BuildTarget.StandaloneOSX:
                    return PlayerSettings.GetScriptingBackend(BuildTargetGroup.Standalone) == ScriptingImplementation.IL2CPP
                        ? "mac-il2cpp" : "mac-mono";
                default: return null;
            }
        }

        public static string Arguments(InstallerKind kind, string version, string module)
        {
            if (string.IsNullOrEmpty(version) ||
                !System.Text.RegularExpressions.Regex.IsMatch(version, @"^[0-9]+\.[0-9]+\.[0-9]+[a-z][0-9]+$"))
                throw new ArgumentException("Unsupported editor version format.");
            if (string.IsNullOrEmpty(module) ||
                !System.Text.RegularExpressions.Regex.IsMatch(module, "^[a-z0-9-]+$"))
                throw new ArgumentException("Unsupported module.");
            var children = module == "android" ? " android-sdk-ndk-tools android-open-jdk" : "";
            return kind == InstallerKind.UnityCli
                ? "install-modules --editor-version " + version + " -m " + module + children
                : "-- --headless install-modules --version " + version + " -m " + module + children;
        }

        public void Start(string executable, InstallerKind kind, BuildTarget target)
        {
            if (process != null) throw new InvalidOperationException("Installation already started.");
            if (!File.Exists(executable)) throw new FileNotFoundException("Installer executable not found.", executable);
            var args = Arguments(kind, Application.unityVersion, ModuleId(target));
            var info = new ProcessStartInfo {
                FileName = Path.GetFullPath(executable), Arguments = args,
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            process = new Process { StartInfo = info };
            try
            {
                if (!process.Start()) throw new IOException("Unable to start installer.");
                stdout = process.StandardOutput.ReadToEndAsync();
                stderr = process.StandardError.ReadToEndAsync();
            }
            catch { Dispose(); throw; }
        }

        public bool Finished
        {
            get { return process != null && process.HasExited && stdout.IsCompleted && stderr.IsCompleted; }
        }

        public string Result()
        {
            if (!Finished) throw new InvalidOperationException("Installer is still running.");
            return "Installer exit code: " + process.ExitCode + "\n" + stdout.Result + "\n" + stderr.Result;
        }

        // Closing the window does not terminate an installation managed by Unity.
        public void Dispose()
        {
            if (process != null) { process.Dispose(); process = null; }
        }
    }
}
