using System;
using UnityEditor;
using UnityEngine;

namespace BuildAssist
{
    [InitializeOnLoad]
    public static class BuildContinuation
    {
        const string Key = "BuildAssist.pendingBuild";
        static double readySince;

        [Serializable]
        class Pending
        {
            public int target;
            public string output;
            public string manifest;
            public bool development;
        }

        static BuildContinuation() { EditorApplication.update += Tick; }

        public static void Schedule(BuildTarget target, string output, bool development, string manifest)
        {
            SessionState.SetString(Key, JsonUtility.ToJson(new Pending {
                target = (int)target, output = output, development = development, manifest = manifest
            }));
            readySince = 0;
        }

        public static void Cancel() { SessionState.EraseString(Key); }

        static void Tick()
        {
            var json = SessionState.GetString(Key, "");
            if (string.IsNullOrEmpty(json)) return;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode)
            { readySince = 0; return; }
            if (readySince == 0) { readySince = EditorApplication.timeSinceStartup; return; }
            if (EditorApplication.timeSinceStartup - readySince < 1) return;
            Cancel();
            try
            {
                var pending = JsonUtility.FromJson<Pending>(json);
                if (EditorUtility.scriptCompilationFailed)
                    throw new InvalidOperationException("Script compilation failed.");
                var manifest = ResourceManifest.Load(pending.manifest);
                foreach (var entry in manifest.resources)
                {
                    ResourceManifest.Validate(entry);
                    if (!ResourceManifest.Current(entry))
                        throw new InvalidOperationException("Resource changed before build: " + entry.assetPath);
                }
                var report = BuildChecks.Build((BuildTarget)pending.target, pending.output, pending.development);
                var status = BuildChecks.WriteReport(report, pending.output);
                SessionState.SetString("BuildAssist.lastStatus", status);
                Debug.Log(status);
            }
            catch (Exception e)
            {
                SessionState.SetString("BuildAssist.lastStatus", "Build failed: " + e.Message);
                Debug.LogException(e);
            }
        }
    }
}
