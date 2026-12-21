using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Networking;

namespace BuildAssist
{
    // 当 Unity Hub / CLI 无法为当前编辑器安装模块（例如手动安装或解压的编辑器，Hub 会报
    // "No modules found for this editor" / "only supported for editors installed with Unity Hub"）时，
    // 直接从 Unity 官方发布接口读取模块信息，下载官方模块压缩包并解压到编辑器目录，实现一键补全。
    // 仅作为 Hub / CLI 安装失败后的自动回退，不替代官方安装器。
    public sealed class ModuleDownloader : IDisposable
    {
        [Serializable]
        class Catalog { public Release[] results; }
        [Serializable]
        class Release { public string version; public Download[] downloads; }
        [Serializable]
        class Download { public string platform; public string architecture; public ReleaseModule[] modules; }
        [Serializable]
        class ReleaseModule
        {
            public string id;
            public string type;
            public string url;
            public string destination;
            public Rename extractedPathRename;
            public ReleaseModule[] subModules;
            public Size downloadSize;
        }
        [Serializable]
        class Rename { public string from; public string to; }
        [Serializable]
        class Size { public long value; }

        sealed class Item
        {
            public ReleaseModule module;
            public string[] urls;
            public int urlIndex;
            public string cacheFile;
            public long expectedSize;
            public bool isExe;
        }

        readonly string version;
        readonly string editorRoot;
        readonly BuildTarget target;
        readonly string androidPlayer;
        readonly string workRoot;
        readonly List<Item> items = new List<Item>();

        UnityWebRequest request;
        string tempFile;
        Item current;
        int itemIndex;
        bool fetchingCatalog;
        int catalogAttempts;
        Process installerProcess;
        string status = "";
        string error = "";
        bool running;
        bool finished;
        bool failed;

        public string Status { get { return status; } }
        public bool Finished { get { return finished; } }
        public bool Failed { get { return failed; } }
        public string Error { get { return error; } }

        public ModuleDownloader() : this(Application.unityVersion,
            Path.GetDirectoryName(Path.GetDirectoryName(EditorApplication.applicationContentsPath)),
            EditorUserBuildSettings.activeBuildTarget) { }

        public ModuleDownloader(BuildTarget target) : this(Application.unityVersion,
            Path.GetDirectoryName(Path.GetDirectoryName(EditorApplication.applicationContentsPath)),
            target) { }

        // editorRoot 为包含 Editor 子目录的 Unity 安装根目录，便于测试与复用。
        public ModuleDownloader(string version, string editorRoot, BuildTarget target)
        {
            this.version = version;
            this.editorRoot = editorRoot;
            this.target = target;
            androidPlayer = Path.Combine(Path.Combine(Path.Combine(Path.Combine(editorRoot, "Editor"), "Data"), "PlaybackEngines"), "AndroidPlayer");
            workRoot = Path.Combine(Path.Combine(Path.GetDirectoryName(Application.dataPath), "Library"), Path.Combine("BuildAssist", "Modules"));
        }

        public void Start()
        {
            if (running || finished) throw new InvalidOperationException("Module download already started.");
            running = true;
            status = BuildLanguage.Text("Fetching Unity release metadata...");
            catalogAttempts = 0;
            SendCatalog();
        }

        void SendCatalog()
        {
            fetchingCatalog = true;
            // 官方接口失败时尝试备用目录（返回结构相同）。
            string baseUrl = catalogAttempts >= 2
                ? "https://www.nounitycn.top/api/releases"
                : "https://services.api.unity.com/unity/editor/release/v1/releases";
            request = UnityWebRequest.Get(baseUrl + "?version=" + Uri.EscapeDataString(version) + "&limit=10");
            request.timeout = 45;
            request.SendWebRequest();
        }

        // 每帧调用；返回 true 表示已结束（成功或失败）。
        public bool Poll()
        {
            if (finished) return true;
            if (!running) return false;
            try
            {
                if (fetchingCatalog)
                {
                    if (request == null || !request.isDone) return false;
                    if (!RequestOk())
                    {
                        string err = request.error;
                        DisposeRequest(true);
                        catalogAttempts++;
                        if (catalogAttempts < 4) { SendCatalog(); return false; }
                        Fail("Unity release metadata request failed: " + err);
                        return true;
                    }
                    string text = request.downloadHandler.text;
                    DisposeRequest(false);
                    fetchingCatalog = false;
                    ParseCatalog(text);
                    return finished;
                }
                if (installerProcess != null)
                {
                    if (!installerProcess.HasExited) return false;
                    int code = installerProcess.ExitCode;
                    installerProcess.Dispose();
                    installerProcess = null;
                    if (code != 0) { Fail("Module installer exit code: " + code); return true; }
                    current = null;
                    BeginNextItem();
                    return finished;
                }
                if (current == null)
                {
                    BeginNextItem();
                    return finished;
                }
                if (request != null)
                {
                    if (!request.isDone) { UpdateStatus(); return false; }
                    if (!RequestOk())
                    {
                        string err = request.error;
                        DisposeRequest(true);
                        if (current.urlIndex + 1 < current.urls.Length)
                        {
                            current.urlIndex++;
                            BeginDownload(current);
                            return false;
                        }
                        Fail("Download failed: " + current.module.id + ": " + err);
                        return true;
                    }
                    DisposeRequest(false);
                    CommitDownload();
                }
                return false;
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogException(e);
                Fail(e.Message);
                return true;
            }
        }

        public void Cancel()
        {
            if (finished) return;
            Cleanup();
            running = false;
            finished = true;
            failed = false;
            status = BuildLanguage.Text("Download cancelled.");
        }

        public void Dispose()
        {
            Cleanup();
        }

        void Cleanup()
        {
            DisposeRequest(true);
            if (installerProcess != null)
            {
                try { if (!installerProcess.HasExited) installerProcess.Kill(); } catch (Exception) { }
                installerProcess.Dispose();
                installerProcess = null;
            }
        }

        void DisposeRequest(bool deleteTemp)
        {
            if (request != null) { request.Dispose(); request = null; }
            if (deleteTemp)
            {
                if (tempFile != null)
                {
                    try { if (File.Exists(LP(tempFile))) File.Delete(LP(tempFile)); } catch (Exception) { }
                }
                tempFile = null;
            }
        }

        bool RequestOk()
        {
#if UNITY_2020_2_OR_NEWER
            return request.result == UnityWebRequest.Result.Success;
#else
            return !request.isNetworkError && !request.isHttpError;
#endif
        }

        void ParseCatalog(string text)
        {
            Catalog catalog = null;
            try { catalog = JsonUtility.FromJson<Catalog>(text); } catch (Exception) { }
            if (catalog == null || catalog.results == null || catalog.results.Length == 0)
            {
                Fail("Unity release metadata unavailable for " + version + ".");
                return;
            }
            Release release = null;
            foreach (var r in catalog.results)
                if (r != null && r.version == version) { release = r; break; }
            if (release == null) release = catalog.results[0];

            string moduleId = ModuleInstaller.ModuleId(target);
            if (string.IsNullOrEmpty(moduleId))
            {
                Fail(BuildLanguage.Text("This target platform is not supported by the installer."));
                return;
            }

            ReleaseModule module = null;
            if (release.downloads != null)
            {
                foreach (var d in release.downloads)
                {
                    if (d == null || d.modules == null) continue;
                    if (Application.platform == RuntimePlatform.WindowsEditor &&
                        (d.platform != "WINDOWS" || d.architecture != "X86_64")) continue;
                    var m = FindModule(d.modules, moduleId);
                    if (m != null) { module = m; break; }
                }
            }
            if (module == null)
            {
                Fail("Module metadata not found: " + moduleId);
                return;
            }

            bool supported = target == BuildTarget.Android ? Directory.Exists(androidPlayer) : BuildChecks.Supported(target);
            bool toolsReady = true;
            if (target == BuildTarget.Android)
            {
                bool sdk, ndk, jdk;
                toolsReady = ModuleInstaller.AndroidToolsStatus(out sdk, out ndk, out jdk);
            }

            items.Clear();
            if (target == BuildTarget.Android)
            {
                // Android 平台模块（EXE）缺失时先安装；SDK/NDK/OpenJDK 缺失时安装 ZIP 子模块。
                if (!supported) AddModule(module);
                if (!supported || !toolsReady) AddSubModules(module);
            }
            else
            {
                AddModule(module);
                AddSubModules(module);
            }
            if (items.Count == 0) { Finish(); return; }
            BeginNextItem();
        }

        static ReleaseModule FindModule(ReleaseModule[] modules, string id)
        {
            if (modules == null) return null;
            foreach (var m in modules)
            {
                if (m == null) continue;
                if (m.id == id) return m;
                var nested = FindModule(m.subModules, id);
                if (nested != null) return nested;
            }
            return null;
        }

        void AddModule(ReleaseModule module)
        {
            if (module == null || string.IsNullOrEmpty(module.url)) return;
            if (module.type == "EXE") AddItem(module, true);
            else if (module.type == "ZIP") AddItem(module, false);
        }

        void AddSubModules(ReleaseModule parent)
        {
            if (parent == null || parent.subModules == null) return;
            foreach (var sub in parent.subModules) AddTree(sub);
        }

        void AddTree(ReleaseModule module)
        {
            if (module == null || string.IsNullOrEmpty(module.url)) return;
            bool hasChildren = module.subModules != null && module.subModules.Length > 0;
            if (module.type == "EXE") AddItem(module, true);
            else if (module.type == "ZIP")
            {
                // 只含子模块的占位包（如 android-sdk-ndk-tools，大小仅数百字节）不单独下载。
                if (!hasChildren || SizeOf(module) > 4096) AddItem(module, false);
            }
            if (hasChildren) foreach (var sub in module.subModules) AddTree(sub);
        }

        static long SizeOf(ReleaseModule module)
        {
            return module != null && module.downloadSize != null ? module.downloadSize.value : 0;
        }

        void AddItem(ReleaseModule module, bool isExe)
        {
            foreach (var existing in items)
                if (existing.module.id == module.id) return;
            if (!isExe && AlreadyInstalled(module)) return;
            string fileName = "";
            try { fileName = Path.GetFileName(new Uri(module.url).AbsolutePath); } catch (Exception) { }
            if (string.IsNullOrEmpty(fileName)) fileName = module.id + (isExe ? ".exe" : ".zip");
            var cacheFile = Path.Combine(Path.Combine(workRoot, "Cache"), module.id.Replace('+', '_') + "-" + fileName);
            items.Add(new Item {
                module = module,
                urls = CandidateUrls(module.url),
                cacheFile = cacheFile,
                expectedSize = SizeOf(module),
                isExe = isExe
            });
        }

        // 已存在的组件跳过，便于补全部分缺失的工具链（例如只缺 NDK 或 OpenJDK）。
        bool AlreadyInstalled(ReleaseModule module)
        {
            if (module == null) return false;
            string dest = Resolve(module.destination);
            var rename = module.extractedPathRename;
            if (rename != null && !string.IsNullOrEmpty(rename.to))
            {
                var to = Resolve(rename.to);
                return Directory.Exists(LP(to)) && Directory.GetFileSystemEntries(LP(to)).Length > 0;
            }
            if (module.id != null && module.id.StartsWith("android-sdk-platforms-", StringComparison.Ordinal))
            {
                string suffix = module.id.Substring("android-sdk-platforms-".Length);
                return File.Exists(LP(Path.Combine(Path.Combine(dest, "android-" + suffix), "android.jar")));
            }
            if (module.id != null && module.id.StartsWith("android-sdk-platform-tools", StringComparison.Ordinal))
                return Directory.Exists(LP(Path.Combine(dest, "platform-tools")));
            return Directory.Exists(LP(dest)) && Directory.GetFileSystemEntries(LP(dest)).Length > 0;
        }

        // 国内优先尝试镜像（Unity 中国 CDN、腾讯云 AndroidSDK 镜像），失败后再尝试官方原始地址。
        static string[] CandidateUrls(string url)
        {
            var list = new List<string>();
            Uri uri;
            if (Uri.TryCreate(url, UriKind.Absolute, out uri))
            {
                if (uri.Host == "download.unity3d.com" || uri.Host == "download.unitychina.cn" || uri.Host == "netstorage.unity3d.com")
                    list.Add("https://download.unitychina.cn" + uri.PathAndQuery);
                else if (uri.Host == "dl.google.com" || uri.Host == "dl-ssl.google.com")
                    list.Add("https://mirrors.cloud.tencent.com/AndroidSDK/" + Path.GetFileName(uri.AbsolutePath));
            }
            if (!list.Contains(url)) list.Add(url);
            return list.ToArray();
        }

        void BeginNextItem()
        {
            while (itemIndex < items.Count)
            {
                var item = items[itemIndex++];
                if (File.Exists(LP(item.cacheFile)) &&
                    (item.expectedSize <= 0 || new FileInfo(LP(item.cacheFile)).Length == item.expectedSize))
                {
                    current = item;
                    if (item.isExe) { RunInstaller(item); return; }
                    Extract(item);
                    current = null;
                    continue;
                }
                current = item;
                BeginDownload(item);
                return;
            }
            Finish();
        }

        void BeginDownload(Item item)
        {
            Directory.CreateDirectory(LP(Path.GetDirectoryName(item.cacheFile)));
            tempFile = item.cacheFile + ".part";
            try { if (File.Exists(LP(tempFile))) File.Delete(LP(tempFile)); } catch (Exception) { }
            request = new UnityWebRequest(item.urls[item.urlIndex], UnityWebRequest.kHttpVerbGET);
            request.downloadHandler = new DownloadHandlerFile(tempFile) { removeFileOnAbort = true };
            request.timeout = 3600;
            request.SendWebRequest();
            UpdateStatus();
        }

        void UpdateStatus()
        {
            if (current == null || request == null) return;
            long done = (long)request.downloadedBytes;
            string total = current.expectedSize > 0 ? Mb(current.expectedSize) : "?";
            status = BuildLanguage.Text("Downloading ") + current.module.id + " (" + Mb(done) + " / " + total + ")";
        }

        static string Mb(long bytes)
        {
            return (bytes / (1024.0 * 1024.0)).ToString("0.0") + " MB";
        }

        void CommitDownload()
        {
            var item = current;
            if (File.Exists(LP(item.cacheFile))) { try { File.Delete(LP(item.cacheFile)); } catch (Exception) { } }
            File.Move(LP(tempFile), LP(item.cacheFile));
            tempFile = null;
            if (item.isExe) RunInstaller(item);
            else { Extract(item); current = null; }
        }

        void RunInstaller(Item item)
        {
            status = BuildLanguage.Text("Installing ") + item.module.id + "...";
            var info = new ProcessStartInfo {
                FileName = item.cacheFile,
                Arguments = "/S /D=" + editorRoot,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            installerProcess = Process.Start(info);
            if (installerProcess == null) Fail("Unable to start module installer.");
        }

        void Extract(Item item)
        {
            string id = item.module.id;
            status = BuildLanguage.Text("Extracting ") + id + "...";
            var staging = Path.Combine(Path.Combine(workRoot, "Stage"), SafeName(id));
            try
            {
                if (Directory.Exists(LP(staging))) Directory.Delete(LP(staging), true);
                Directory.CreateDirectory(LP(staging));
                EditorUtility.DisplayProgressBar("Build Assist", status, 0.5f);
                ExtractArchive(item.cacheFile, staging);
                EditorUtility.ClearProgressBar();
                Place(item, staging);
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                try { if (Directory.Exists(LP(staging))) Directory.Delete(LP(staging), true); } catch (Exception) { }
            }
        }

        // 使用系统自带的解压工具（Windows 10+ 的 bsdtar / macOS 的 tar / Linux 的 unzip），
        // 避免旧版 Unity 编辑器脚本未引用 System.IO.Compression 程序集的问题。
        static void ExtractArchive(string archive, string destination)
        {
            string tool;
            string args;
            if (Application.platform == RuntimePlatform.WindowsEditor)
            {
                tool = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "tar.exe");
                if (!File.Exists(tool)) tool = "tar";
                args = "-xf \"" + archive + "\" -C \"" + destination + "\"";
            }
            else if (Application.platform == RuntimePlatform.OSXEditor)
            {
                tool = "tar";
                args = "-xf \"" + archive + "\" -C \"" + destination + "\"";
            }
            else
            {
                tool = "unzip";
                args = "-o -q \"" + archive + "\" -d \"" + destination + "\"";
            }
            var info = new ProcessStartInfo {
                FileName = tool,
                Arguments = args,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using (var process = Process.Start(info))
            {
                if (process == null) throw new IOException("Unable to start extractor: " + tool);
                string output = process.StandardOutput.ReadToEnd();
                string error = process.StandardError.ReadToEnd();
                process.WaitForExit();
                if (process.ExitCode != 0)
                    throw new IOException("Extract failed (" + process.ExitCode + "): " + (error + output).Trim());
            }
        }

        void Place(Item item, string staging)
        {
            var dest = Resolve(item.module.destination);
            var rename = item.module.extractedPathRename;
            if (rename != null && !string.IsNullOrEmpty(rename.from) && !string.IsNullOrEmpty(rename.to))
            {
                var fromAbs = Resolve(rename.from);
                var toAbs = Resolve(rename.to);
                string srcDir;
                if (string.Equals(fromAbs, dest, StringComparison.OrdinalIgnoreCase))
                    srcDir = staging;
                else if (fromAbs.StartsWith(dest + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    srcDir = Path.Combine(staging, fromAbs.Substring(dest.Length + 1));
                else
                {
                    var parts = fromAbs.TrimStart('\\', '/').Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
                    srcDir = parts.Length > 0 ? Path.Combine(staging, parts[parts.Length - 1]) : staging;
                }
                if (!Directory.Exists(LP(srcDir)))
                {
                    var dirs = Directory.GetDirectories(LP(staging));
                    if (dirs.Length == 1) srcDir = dirs[0];
                }
                MergeTree(srcDir, toAbs);
            }
            else
            {
                MergeTree(staging, dest);
            }
        }

        string Resolve(string template)
        {
            if (string.IsNullOrEmpty(template)) return "";
            return template.Replace("{UNITY_PATH}", editorRoot)
                .Replace('/', Path.DirectorySeparatorChar)
                .Replace('\\', Path.DirectorySeparatorChar);
        }

        static void MergeTree(string src, string dst)
        {
            Directory.CreateDirectory(LP(dst));
            foreach (var dir in Directory.GetDirectories(LP(src)))
            {
                var name = Path.GetFileName(dir);
                if (string.IsNullOrEmpty(name)) continue;
                MergeTree(dir, Path.Combine(dst, name));
            }
            foreach (var file in Directory.GetFiles(LP(src)))
            {
                var name = Path.GetFileName(file);
                if (string.IsNullOrEmpty(name)) continue;
                var target = Path.Combine(dst, name);
                File.Copy(LP(file), LP(target), true);
                try { File.Delete(LP(file)); } catch (Exception) { }
            }
        }

        void Finish()
        {
            if (target == BuildTarget.Android)
            {
                bool sdk = Directory.Exists(Path.Combine(androidPlayer, "SDK"));
                bool ndk = Directory.Exists(Path.Combine(androidPlayer, "NDK"));
                bool jdk = Directory.Exists(Path.Combine(androidPlayer, "OpenJDK"));
                if (!sdk || !ndk || !jdk)
                {
                    Fail(BuildLanguage.Text("Module download finished but Android tools are still incomplete: ") +
                        "SDK=" + sdk + ", NDK=" + ndk + ", OpenJDK=" + jdk);
                    return;
                }
            }
            status = BuildLanguage.Text("Module installed. Restart the Editor, then reopen this window to confirm the environment.");
            running = false;
            finished = true;
            failed = false;
        }

        void Fail(string message)
        {
            error = message;
            status = BuildLanguage.Text("Module download failed: ") + message;
            Cleanup();
            running = false;
            finished = true;
            failed = true;
        }

        static string SafeName(string value)
        {
            foreach (var c in Path.GetInvalidFileNameChars())
                value = value.Replace(c, '_');
            return value.Replace('+', '_');
        }

        // Windows 长路径支持：短路径保持原样，超长路径加 \\?\ 前缀。
        static string LP(string path)
        {
            if (Application.platform != RuntimePlatform.WindowsEditor) return path;
            string full = path.StartsWith(@"\\?\") ? path : Path.GetFullPath(path);
            if (full.Length < 240) return full.StartsWith(@"\\?\") ? full.Substring(4) : full;
            return full.StartsWith(@"\\?\") ? full : @"\\?\" + full;
        }
    }
}
