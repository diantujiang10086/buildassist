using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class AndroidMatrixProbe
{
    static object download;
    static MethodInfo poll;
    static Type checks;
    static double started;

    public static void Run()
    {
        try
        {
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
                throw new Exception("Android target unavailable.");
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-matrixBundledTools") >= 0)
                UseBundledTools();
            Type manifestType = Find("BuildAssist.ResourceManifest");
            Type downloadType = Find("BuildAssist.ResourceDownload");
            checks = Find("BuildAssist.BuildChecks");
            if (manifestType == null || downloadType == null || checks == null)
                throw new Exception("Build Assist assemblies were not loaded.");
            var manifest = manifestType.GetMethod("Load").Invoke(null, new object[] { "BuildAssist.resources.json" });
            download = Activator.CreateInstance(downloadType, new object[] { manifest });
            poll = downloadType.GetMethod("Poll");
            started = EditorApplication.timeSinceStartup;
            EditorApplication.update += Tick;
        }
        catch (Exception e) { Debug.LogException(e); EditorApplication.Exit(1); }
    }

    static void UseBundledTools()
    {
        var type = Find("UnityEditor.Android.AndroidExternalToolsSettings");
        if (type == null) throw new Exception("Android tools settings unavailable.");
        var root = Path.Combine(EditorApplication.applicationContentsPath, "PlaybackEngines", "AndroidPlayer");
        foreach (var pair in new[] { "sdkRootPath:SDK", "ndkRootPath:NDK", "jdkRootPath:OpenJDK" })
        {
            var parts = pair.Split(':');
            var path = Path.Combine(root, parts[1]);
            var property = type.GetProperty(parts[0]);
            if (!Directory.Exists(path) || property == null || !property.CanWrite)
                throw new Exception("Bundled tool unavailable: " + path);
            property.SetValue(null, path, null);
        }
    }

    static Type Find(string name)
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            var type = assembly.GetType(name);
            if (type != null) return type;
        }
        return null;
    }

    static void Tick()
    {
        try
        {
            if (EditorApplication.timeSinceStartup - started > 180) throw new Exception("Download timed out.");
            if (!(bool)poll.Invoke(download, null)) return;
            EditorApplication.update -= Tick;
            ((IDisposable)download).Dispose();
            AssetDatabase.Refresh();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            EditorSceneManager.SaveScene(scene, "Assets/Test.unity");
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene("Assets/Test.unity", true) };
            PlayerSettings.applicationIdentifier = "com.buildassist.matrix";
            EditorUserBuildSettings.buildAppBundle = false;
            var report = checks.GetMethod("Build").Invoke(null, new object[] { BuildTarget.Android, "Builds/Game.apk", false });
            var summary = report.GetType().GetProperty("summary").GetValue(report, null);
            var result = summary.GetType().GetProperty("result").GetValue(summary, null).ToString();
            if (result != "Succeeded" || !File.Exists("Builds/Game.apk")) throw new Exception("Build result: " + result);
            Debug.Log("MATRIX_SUCCESS " + Application.unityVersion);
            EditorApplication.Exit(0);
        }
        catch (Exception e)
        {
            EditorApplication.update -= Tick;
            if (download is IDisposable) ((IDisposable)download).Dispose();
            Debug.LogException(e);
            EditorApplication.Exit(1);
        }
    }
}
