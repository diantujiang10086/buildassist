using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace BuildAssist
{
    public static class BatchBuild
    {
        // Select the target with Unity's -buildTarget argument before invoking this method.
        public static void Run()
        {
            try
            {
                var args = Environment.GetCommandLineArgs();
                var output = Value(args, "-buildAssistOutput");
                var manifestPath = Value(args, "-buildAssistManifest");
                if (string.IsNullOrEmpty(output))
                    throw new ArgumentException("-buildAssistOutput is required.");
                if (!string.IsNullOrEmpty(manifestPath))
                {
                    var manifest = ResourceManifest.Load(manifestPath);
                    foreach (var entry in manifest.resources)
                    {
                        ResourceManifest.Validate(entry);
                        if (!ResourceManifest.Current(entry))
                            throw new IOException("Resource not prepared: " + entry.assetPath);
                    }
                }
                var report = BuildChecks.Build(EditorUserBuildSettings.activeBuildTarget, output,
                    Array.IndexOf(args, "-buildAssistDevelopment") >= 0);
                Debug.Log("Build Assist: " + report.summary.result + " " + report.summary.outputPath);
                if (report.summary.result != BuildResult.Succeeded)
                    throw new Exception("Unity build did not succeed.");
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                throw;
            }
        }

        static string Value(string[] args, string key)
        {
            var index = Array.IndexOf(args, key);
            return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
        }
    }
}
