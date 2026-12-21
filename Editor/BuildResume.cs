using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace BuildAssist
{
    [InitializeOnLoad]
    public static class BuildResume
    {
        [Serializable]
        class Job
        {
            public int target;
            public string output, manifest;
            public bool development;
        }

        static string Key => "BuildAssist.resume." + Application.dataPath;
        const string Waiting = "BuildAssist.waitingForRestart";
        static ResourceDownload download;
        static Job job;

        static BuildResume() { EditorApplication.update += Tick; }

        public static bool WaitingForRestart => SessionState.GetBool(Waiting, false) && EditorPrefs.HasKey(Key);

        public static void Queue(BuildTarget target, string output, string manifest, bool development, bool waitForRestart)
        {
            EditorPrefs.SetString(Key, JsonUtility.ToJson(new Job {
                target = (int)target, output = output, manifest = manifest, development = development
            }));
            SessionState.SetBool(Waiting, waitForRestart);
        }

        public static void Cancel()
        {
            EditorPrefs.DeleteKey(Key);
            SessionState.EraseBool(Waiting);
            if (download != null) { download.Dispose(); download = null; }
            job = null;
        }

        static void Tick()
        {
            if (SessionState.GetBool(Waiting, false) || !EditorPrefs.HasKey(Key) ||
                EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode)
                return;
            try
            {
                if (EditorUtility.scriptCompilationFailed) throw new InvalidOperationException("Script compilation failed.");
                if (job == null) job = JsonUtility.FromJson<Job>(EditorPrefs.GetString(Key));
                var target = (BuildTarget)job.target;
                if (!BuildChecks.Supported(target))
                    throw new InvalidOperationException("Module is still unavailable after restarting the Editor.");
                if (EditorUserBuildSettings.activeBuildTarget != target)
                {
                    if (!EditorUserBuildSettings.SwitchActiveBuildTarget(BuildChecks.Group(target), target))
                        throw new InvalidOperationException("Unable to switch build target.");
                    return;
                }
                if (!string.IsNullOrEmpty(job.manifest))
                {
                    if (download == null) download = new ResourceDownload(ResourceManifest.Load(job.manifest));
                    if (!download.Poll()) return;
                    download.Dispose(); download = null;
                    BuildContinuation.Schedule(target, job.output, job.development, job.manifest);
                    Cancel();
                    AssetDatabase.Refresh();
                }
                else
                {
                    var output = job.output;
                    var development = job.development;
                    Cancel();
                    var report = BuildChecks.Build(target, output, development);
                    SessionState.SetString("BuildAssist.lastStatus", BuildChecks.WriteReport(report, output));
                }
            }
            catch (Exception e)
            {
                Cancel();
                SessionState.SetString("BuildAssist.lastStatus", "Resumed build failed: " + e.Message);
                Debug.LogException(e);
            }
        }
    }
}
