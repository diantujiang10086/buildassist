using System;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;

namespace BuildAssist
{
    public sealed class ResourceDownload : IDisposable
    {
        readonly ResourceManifest manifest;
        UnityWebRequest request;
        string temporaryFile;
        int index;

        public ResourceDownload(ResourceManifest manifest)
        {
            this.manifest = manifest ?? throw new ArgumentNullException(nameof(manifest));
            foreach (var entry in manifest.resources) ResourceManifest.Validate(entry);
        }

        public string Status { get; private set; } = "Preparing resources.";

        // Call from the Editor update loop. Returns true when every resource is ready.
        public bool Poll()
        {
            if (request != null)
            {
                if (!request.isDone) return false;
#if UNITY_2020_2_OR_NEWER
                if (request.result != UnityWebRequest.Result.Success)
                    throw new IOException(request.error);
#else
                if (request.isNetworkError || request.isHttpError)
                    throw new IOException(request.error);
#endif
                var entry = manifest.resources[index];
                request.Dispose();
                request = null;
                if (!string.Equals(ResourceManifest.HashFile(temporaryFile), entry.sha256, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Resource hash mismatch: " + entry.assetPath);
                var destination = ResourceManifest.Destination(entry.assetPath);
                Directory.CreateDirectory(Path.GetDirectoryName(destination));
                if (File.Exists(destination)) File.Replace(temporaryFile, destination, null);
                else File.Move(temporaryFile, destination);
                temporaryFile = null;
                index++;
            }
            while (index < manifest.resources.Length && ResourceManifest.Current(manifest.resources[index])) index++;
            if (index == manifest.resources.Length) { Status = "Resources are ready."; return true; }
            var next = manifest.resources[index];
            var cache = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Library", "BuildAssist", "Downloads");
            Directory.CreateDirectory(cache);
            temporaryFile = Path.Combine(cache, Guid.NewGuid().ToString("N") + ".tmp");
            request = new UnityWebRequest(next.url, UnityWebRequest.kHttpVerbGET);
            request.downloadHandler = new DownloadHandlerFile(temporaryFile) { removeFileOnAbort = true };
            request.timeout = 120;
            request.SendWebRequest();
            Status = "Downloading " + next.assetPath;
            return false;
        }

        public void Dispose()
        {
            if (request != null) { request.Dispose(); request = null; }
            if (temporaryFile != null && File.Exists(temporaryFile)) File.Delete(temporaryFile);
            temporaryFile = null;
        }
    }
}
