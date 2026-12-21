using System;
using System.IO;
using System.Collections.Generic;
using System.Security.Cryptography;
using UnityEngine;

namespace BuildAssist
{
    [Serializable]
    public class ResourceEntry
    {
        public string url;
        public string assetPath;
        public string sha256;
    }

    [Serializable]
    public class ResourceManifest
    {
        public ResourceEntry[] resources = Array.Empty<ResourceEntry>();
        static readonly Dictionary<string, CachedHash> hashes = new Dictionary<string, CachedHash>();

        struct CachedHash
        {
            public long length, ticks;
            public string hash;
        }

        public static ResourceManifest Load(string path)
        {
            var result = JsonUtility.FromJson<ResourceManifest>(File.ReadAllText(path));
            if (result == null || result.resources == null)
                throw new InvalidDataException("Invalid resource manifest.");
            return result;
        }

        public static string Destination(string assetPath)
        {
            if (string.IsNullOrWhiteSpace(assetPath) ||
                !assetPath.Replace('\\', '/').StartsWith("Assets/", StringComparison.Ordinal))
                throw new InvalidDataException("Resource path must be under Assets/.");
            var root = Path.GetFullPath(Application.dataPath);
            var path = Path.GetFullPath(Path.Combine(Directory.GetParent(root).FullName, assetPath));
            if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Resource path escapes Assets.");
            return path;
        }

        public static string Hash(byte[] bytes)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }

        public static string HashFile(string path)
        {
            using (var sha = SHA256.Create())
            using (var stream = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }

        public static bool Current(ResourceEntry entry)
        {
            var path = Destination(entry.assetPath);
            var file = new FileInfo(path);
            if (!file.Exists) { hashes.Remove(path); return false; }
            if (!hashes.TryGetValue(path, out var cached) || cached.length != file.Length || cached.ticks != file.LastWriteTimeUtc.Ticks)
            {
                cached.hash = HashFile(path);
                cached.length = file.Length;
                cached.ticks = file.LastWriteTimeUtc.Ticks;
                hashes[path] = cached;
            }
            return string.Equals(cached.hash, entry.sha256, StringComparison.OrdinalIgnoreCase);
        }

        public static void Validate(ResourceEntry entry)
        {
            if (entry == null || !Uri.TryCreate(entry.url, UriKind.Absolute, out var uri) ||
                uri.Scheme != Uri.UriSchemeHttps)
                throw new InvalidDataException("Resource URL must use HTTPS.");
            Destination(entry.assetPath);
            if (string.IsNullOrEmpty(entry.sha256) || entry.sha256.Length != 64 ||
                !System.Text.RegularExpressions.Regex.IsMatch(entry.sha256, "^[0-9a-fA-F]{64}$"))
                throw new InvalidDataException("A SHA-256 digest is required.");
        }
    }
}
