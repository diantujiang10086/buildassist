using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using BuildAssist;

public static class BuildAssistValidation
{
    static double started;
    static ResourceDownload download;
    static ResourceManifest remote;
    static int downloadStage;

    public static void Run()
    {
        if (!BuildChecks.Supported(EditorUserBuildSettings.activeBuildTarget))
            throw new Exception("Active target is unsupported.");
        if (ResourceManifest.Hash(new byte[0]) != "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855")
            throw new Exception("SHA-256 mismatch.");
        bool rejected = false;
        try { ResourceManifest.Destination("Assets/../outside"); }
        catch (InvalidDataException) { rejected = true; }
        if (!rejected) throw new Exception("Invalid resource path accepted.");
        var args = ModuleInstaller.Arguments(InstallerKind.UnityCli, Application.unityVersion, "android");
        if (!args.Contains("android-sdk-ndk-tools") || !args.Contains("android-open-jdk"))
            throw new Exception("Android child modules missing.");
        if (!Array.Exists(BuildChecks.ConfigurationIssues(BuildTarget.Android, "Builds/invalid.txt"),
            issue => issue.Contains("Android output must end")))
            throw new Exception("Android output validation failed.");
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        EditorSceneManager.SaveScene(scene, "Assets/Test.unity");
        EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene("Assets/Test.unity", true) };
        if (BuildChecks.Scenes().Length != 1) throw new Exception("Scene detection failed.");
        if (Array.IndexOf(Environment.GetCommandLineArgs(), "-buildAssistRemoteTest") >= 0)
        {
            File.WriteAllText("Assets/remote-test.bytes", "Previous resource version");
            remote = new ResourceManifest { resources = new[] { new ResourceEntry {
                url = "https://www.rfc-editor.org/rfc/rfc9110.txt", assetPath = "Assets/remote-test.bytes",
                sha256 = "21c1cdce6ab0e5509b04d84a28000836c7a087cf786efe6f04877ebfff47232a"
            } } };
            download = new ResourceDownload(remote);
            started = EditorApplication.timeSinceStartup;
            EditorApplication.update += TestDownload;
            return;
        }
        StartBuild();
    }

    static void TestDownload()
    {
        try
        {
            if (EditorApplication.timeSinceStartup - started > 150) throw new TimeoutException("Download test timed out.");
            if (!download.Poll()) return;
            if (downloadStage == 1) throw new Exception("Invalid hash was accepted.");
            if (!ResourceManifest.Current(remote.resources[0])) throw new Exception("Downloaded file missing.");
            download.Dispose();
            remote.resources[0].assetPath = "Assets/rejected-test.bytes";
            remote.resources[0].sha256 = new string('0', 64);
            downloadStage = 1;
            download = new ResourceDownload(remote);
        }
        catch (IOException e) when (downloadStage == 1 && e.Message.StartsWith("Resource hash mismatch"))
        {
            if (File.Exists("Assets/rejected-test.bytes")) { EditorApplication.Exit(1); return; }
            download.Dispose();
            EditorApplication.update -= TestDownload;
            Debug.Log("BUILDASSIST_REMOTE_VALIDATION_SUCCEEDED");
            StartBuild();
        }
        catch (Exception e)
        {
            download.Dispose();
            Debug.LogException(e);
            EditorApplication.Exit(1);
        }
    }

    static void StartBuild()
    {
        if (downloadStage == 1)
        {
            remote.resources[0].assetPath = "Assets/remote-test.bytes";
            remote.resources[0].sha256 = "21c1cdce6ab0e5509b04d84a28000836c7a087cf786efe6f04877ebfff47232a";
            File.WriteAllText("BuildAssist.resources.json", JsonUtility.ToJson(remote));
        }
        else File.WriteAllText("BuildAssist.resources.json", "{\"resources\":[]}");
        AssetDatabase.Refresh();
        SessionState.EraseString("BuildAssist.lastStatus");
        var manifestPath = Path.GetFullPath("BuildAssist.resources.json");
        BuildResume.Queue(EditorUserBuildSettings.activeBuildTarget, "Builds/Test/Game.exe", manifestPath, false, true);
        if (!BuildResume.WaitingForRestart) throw new Exception("Restart queue failed.");
        BuildResume.Cancel();
        if (BuildResume.WaitingForRestart) throw new Exception("Restart cancellation failed.");
        BuildResume.Queue(EditorUserBuildSettings.activeBuildTarget, "Builds/Test/Game.exe", manifestPath, false, false);
        started = EditorApplication.timeSinceStartup;
        EditorApplication.update += WaitForBuild;
    }

    static void WaitForBuild()
    {
        var status = SessionState.GetString("BuildAssist.lastStatus", "");
        if (string.IsNullOrEmpty(status) && EditorApplication.timeSinceStartup - started < 300) return;
        EditorApplication.update -= WaitForBuild;
        if (status.StartsWith("Build: Succeeded") && File.Exists("Builds/Test/Game.exe.build-report.txt"))
        {
            Debug.Log("BUILDASSIST_VALIDATION_SUCCEEDED");
            EditorApplication.Exit(0);
        }
        else
        {
            Debug.LogError("Deferred build failed or timed out: " + status);
            EditorApplication.Exit(1);
        }
    }

    public static void QueueRestart()
    {
        SessionState.EraseString("BuildAssist.lastStatus");
        BuildResume.Queue(EditorUserBuildSettings.activeBuildTarget, "Builds/Restart/Game.exe",
            Path.GetFullPath("BuildAssist.resources.json"), false, true);
        if (!BuildResume.WaitingForRestart) throw new Exception("Restart queue was not saved.");
        EditorApplication.Exit(0);
    }

    public static void VerifyRestart()
    {
        if (BuildResume.WaitingForRestart) throw new Exception("Session state survived an editor restart.");
        started = EditorApplication.timeSinceStartup;
        EditorApplication.update += WaitForRestartBuild;
    }

    public static void AndroidRun()
    {
        if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
            throw new Exception("Android target was not activated.");
        PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.Android, "com.buildassist.validation");
        EditorUserBuildSettings.buildAppBundle = false;
        const string output = "Builds/Android/Game.apk";
        var report = BuildChecks.Build(BuildTarget.Android, output, false);
        BuildChecks.WriteReport(report, output);
        if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded ||
            !File.Exists(output) || new FileInfo(output).Length == 0)
            throw new Exception("Android build failed: " + report.summary.result);
        Debug.Log("BUILDASSIST_ANDROID_VALIDATION_SUCCEEDED");
    }

    static void WaitForRestartBuild()
    {
        var status = SessionState.GetString("BuildAssist.lastStatus", "");
        if (string.IsNullOrEmpty(status) && EditorApplication.timeSinceStartup - started < 300) return;
        EditorApplication.update -= WaitForRestartBuild;
        if (status.StartsWith("Build: Succeeded") && File.Exists("Builds/Restart/Game.exe"))
        {
            Debug.Log("BUILDASSIST_RESTART_VALIDATION_SUCCEEDED");
            EditorApplication.Exit(0);
        }
        else
        {
            Debug.LogError("Restart build failed or timed out: " + status);
            EditorApplication.Exit(1);
        }
    }
}
