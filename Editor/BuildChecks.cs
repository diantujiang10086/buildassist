using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace BuildAssist
{
    public static class BuildChecks
    {
        public static BuildTargetGroup Group(BuildTarget target)
        {
            return BuildPipeline.GetBuildTargetGroup(target);
        }

        public static bool Supported(BuildTarget target)
        {
            return Group(target) != BuildTargetGroup.Unknown &&
                   BuildPipeline.IsBuildTargetSupported(Group(target), target);
        }

        public static string[] Scenes()
        {
            return EditorBuildSettings.scenes.Where(s => s.enabled && File.Exists(s.path))
                .Select(s => s.path).ToArray();
        }

        public static string[] MissingScenes()
        {
            return EditorBuildSettings.scenes.Where(s => s.enabled && !File.Exists(s.path))
                .Select(s => s.path).ToArray();
        }

        // 目标平台的环境/项目配置问题（不含输出路径，用于环境检查与一键补全）。
        public static string[] EnvironmentIssues(BuildTarget target)
        {
            var issues = new System.Collections.Generic.List<string>();
            if (target == BuildTarget.Android)
            {
                var applicationId = PlayerSettings.GetApplicationIdentifier(BuildTargetGroup.Android);
                if (string.IsNullOrEmpty(applicationId) ||
                    !System.Text.RegularExpressions.Regex.IsMatch(applicationId, @"^[A-Za-z][A-Za-z0-9_]*(\.[A-Za-z][A-Za-z0-9_]*)+$"))
                    issues.Add("Set a valid Android package name, such as com.company.game, in Player Settings.");
#if UNITY_2019_3_OR_NEWER
                bool useCustomKeystore = PlayerSettings.Android.useCustomKeystore;
#else
                bool useCustomKeystore = !string.IsNullOrEmpty(PlayerSettings.Android.keystoreName);
#endif
                if (useCustomKeystore)
                {
                    if (string.IsNullOrEmpty(PlayerSettings.Android.keystoreName) || !File.Exists(PlayerSettings.Android.keystoreName))
                        issues.Add("The configured Android keystore file is missing.");
                    if (string.IsNullOrEmpty(PlayerSettings.Android.keyaliasName))
                        issues.Add("The Android keystore alias is missing.");
                }
            }
            return issues.ToArray();
        }

        // 完整构建前检查（含输出路径），供构建与命令行验证使用。
        public static string[] ConfigurationIssues(BuildTarget target, string output)
        {
            var issues = new System.Collections.Generic.List<string>();
            if (string.IsNullOrWhiteSpace(output)) issues.Add("Output path is required.");
            if (target == BuildTarget.Android)
            {
                var extension = EditorUserBuildSettings.buildAppBundle ? ".aab" : ".apk";
                if (!string.Equals(Path.GetExtension(output ?? ""), extension, StringComparison.OrdinalIgnoreCase))
                    issues.Add("Android output must end with " + extension + " for the current Build App Bundle setting.");
                issues.AddRange(EnvironmentIssues(target));
                if (EditorUserBuildSettings.activeBuildTarget == BuildTarget.Android)
                    CheckAndroidTools(issues);
            }
            return issues.ToArray();
        }

        static void CheckAndroidTools(System.Collections.Generic.List<string> issues)
        {
            // Unity loads the Android editor assembly when the Android target is active.
            var type = AppDomain.CurrentDomain.GetAssemblies()
                .Select(a => a.GetType("UnityEditor.Android.AndroidExternalToolsSettings"))
                .FirstOrDefault(t => t != null);
            if (type == null) return;
            foreach (var name in new[] { "sdkRootPath", "ndkRootPath", "jdkRootPath" })
            {
                try
                {
                    var property = type.GetProperty(name);
                    if (property == null) continue;
                    var path = property.GetValue(null, null) as string;
                    if (string.IsNullOrEmpty(path) || !Directory.Exists(path))
                        issues.Add("Android " + name + " does not exist. Check Unity Preferences > External Tools.");
                    else if (name == "sdkRootPath" && !File.Exists(Path.Combine(path, "platform-tools", "source.properties")))
                        issues.Add("Android SDK platform-tools metadata is missing: " + path);
                    else if (name == "ndkRootPath" && !File.Exists(Path.Combine(path, "source.properties")))
                        issues.Add("Android NDK metadata is missing: " + path);
                }
                catch (Exception e) { issues.Add("Cannot read Android " + name + ": " + e.Message); }
            }
        }

        public static string WriteReport(BuildReport report, string output)
        {
            var status = "Build: " + report.summary.result + "\n" + report.summary.outputPath +
                "\nErrors: " + report.summary.totalErrors + ", warnings: " + report.summary.totalWarnings;
            File.WriteAllText(Path.GetFullPath(output) + ".build-report.txt", status + "\nDuration: " + report.summary.totalTime);
            return status;
        }

        public static BuildReport Build(BuildTarget target, string output, bool development)
        {
            if (!Supported(target)) throw new InvalidOperationException("Target support module is missing.");
            if (EditorUserBuildSettings.activeBuildTarget != target)
                throw new InvalidOperationException("Switch the active build target first.");
            var scenes = Scenes();
            if (scenes.Length == 0 || MissingScenes().Length != 0)
                throw new InvalidOperationException("Configure valid enabled scenes in Build Settings.");
            if (string.IsNullOrWhiteSpace(output)) throw new ArgumentException("Output path is required.");
            var issues = ConfigurationIssues(target, output);
            if (issues.Length > 0) throw new InvalidOperationException(string.Join("\n", issues));
            var full = Path.GetFullPath(output);
            var assets = Path.GetFullPath(Application.dataPath);
            if (full.StartsWith(assets + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(full, assets, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Build output must be outside Assets.");
            Directory.CreateDirectory(Path.GetDirectoryName(full));
            return BuildPipeline.BuildPlayer(new BuildPlayerOptions {
                target = target, scenes = scenes, locationPathName = full,
                options = development ? BuildOptions.Development : BuildOptions.None
            });
        }
    }
}
