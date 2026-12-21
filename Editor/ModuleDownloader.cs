using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml;
using UnityEditor;
using UnityEngine;
using UnityEngine.Networking;

namespace BuildAssist
{
    // 当 Unity Hub / CLI 无法为当前编辑器安装模块（例如手动安装或解压的编辑器，Hub 会报
    // "No modules found for this editor" / "only supported for editors installed with Unity Hub"）时，
    // 直接从 Unity 官方发布接口读取模块信息，下载官方模块包并解压到编辑器目录，实现一键补全。
    // 仅作为 Hub / CLI 安装失败后的自动回退，不替代官方安装器。
    // 支持 Windows 编辑器（EXE / ZIP）与 Linux 编辑器（PKG / TAR_XZ / ZIP）。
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
            public string archiveType;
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

        // 直接下载回退支持 Windows 与 Linux 编辑器；macOS 的编辑器目录结构不同，不在支持范围。
        public static bool HostSupported
        {
            get
            {
                return Application.platform == RuntimePlatform.WindowsEditor ||
                       Application.platform == RuntimePlatform.LinuxEditor;
            }
        }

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
            status = "正在获取 Unity 发布信息……";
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
                        Fail("Unity 发布信息请求失败：" + err);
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
                    if (code != 0) { Fail("模块安装程序退出码：" + code); return true; }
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
                        Fail("下载失败：" + current.module.id + "：" + err);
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
            status = "下载已取消。";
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
                Fail("未获取到 Unity " + version + " 的发布信息。");
                return;
            }
            Release release = null;
            foreach (var r in catalog.results)
                if (r != null && r.version == version) { release = r; break; }
            if (release == null) release = catalog.results[0];

            string moduleId = ModuleInstaller.ModuleId(target);
            if (string.IsNullOrEmpty(moduleId))
            {
                Fail("当前目标平台不支持自动安装。");
                return;
            }

            string hostPlatform = HostPlatform();
            string hostArch = HostArchitecture();
            ReleaseModule module = null;
            if (release.downloads != null)
            {
                foreach (var d in release.downloads)
                {
                    if (d == null || d.modules == null) continue;
                    if (!string.Equals(d.platform, hostPlatform, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!string.Equals(d.architecture, hostArch, StringComparison.OrdinalIgnoreCase)) continue;
                    var m = FindModule(d.modules, moduleId);
                    if (m != null) { module = m; break; }
                }
                if (module == null)
                {
                    // 架构未精确匹配时（例如 ARM64 编辑器），退回到同平台的模块列表。
                    foreach (var d in release.downloads)
                    {
                        if (d == null || d.modules == null) continue;
                        if (!string.Equals(d.platform, hostPlatform, StringComparison.OrdinalIgnoreCase)) continue;
                        var m = FindModule(d.modules, moduleId);
                        if (m != null) { module = m; break; }
                    }
                }
            }
            if (module == null)
            {
                Fail("未找到模块信息：" + moduleId + "（" + hostPlatform + " / " + hostArch + "）");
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
                // Android 平台模块缺失时先安装主模块；SDK/NDK/OpenJDK 缺失时安装子模块。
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

        static bool IsArchiveType(string type)
        {
            return type == "ZIP" || type == "TAR_XZ" || type == "PKG";
        }

        void AddModule(ReleaseModule module)
        {
            if (module == null || string.IsNullOrEmpty(module.url)) return;
            if (module.type == "EXE") AddItem(module, true, null);
            else if (IsArchiveType(module.type)) AddItem(module, false, module.type);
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
            if (module.type == "EXE") AddItem(module, true, null);
            else if (IsArchiveType(module.type))
            {
                // 只含子模块的占位包（如 android-sdk-ndk-tools，大小仅数百字节）不单独下载。
                if (!hasChildren || SizeOf(module) > 4096) AddItem(module, false, module.type);
            }
            if (hasChildren) foreach (var sub in module.subModules) AddTree(sub);
        }

        static long SizeOf(ReleaseModule module)
        {
            return module != null && module.downloadSize != null ? module.downloadSize.value : 0;
        }

        void AddItem(ReleaseModule module, bool isExe, string archiveType)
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
                isExe = isExe,
                archiveType = archiveType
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

        static string HostPlatform()
        {
            if (Application.platform == RuntimePlatform.LinuxEditor) return "LINUX";
            if (Application.platform == RuntimePlatform.OSXEditor) return "MAC_OS";
            return "WINDOWS";
        }

        static string HostArchitecture()
        {
            try
            {
                if (Application.platform == RuntimePlatform.WindowsEditor)
                {
                    string pa = Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE") ?? "";
                    if (pa.IndexOf("ARM64", StringComparison.OrdinalIgnoreCase) >= 0) return "ARM64";
                    return "X86_64";
                }
                if (Application.platform == RuntimePlatform.LinuxEditor || Application.platform == RuntimePlatform.OSXEditor)
                {
                    string machine = RunCapture("uname", "-m").Trim().ToLowerInvariant();
                    if (machine == "aarch64" || machine == "arm64") return "ARM64";
                    return "X86_64";
                }
            }
            catch (Exception) { }
            return "X86_64";
        }

        static string RunCapture(string fileName, string arguments)
        {
            try
            {
                var info = new ProcessStartInfo {
                    FileName = fileName, Arguments = arguments,
                    UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardOutput = true, RedirectStandardError = true
                };
                using (var process = Process.Start(info))
                {
                    if (process == null) return "";
                    string output = process.StandardOutput.ReadToEnd();
                    process.StandardError.ReadToEnd();
                    process.WaitForExit();
                    return output ?? "";
                }
            }
            catch (Exception) { return ""; }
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
            status = "正在下载 " + current.module.id + " (" + Mb(done) + " / " + total + ")";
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
            if (Application.platform != RuntimePlatform.WindowsEditor)
            {
                Fail("当前平台不支持 EXE 安装程序：" + item.module.id);
                return;
            }
            status = "正在安装 " + item.module.id + "……";
            var info = new ProcessStartInfo {
                FileName = item.cacheFile,
                Arguments = "/S /D=" + editorRoot,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            installerProcess = Process.Start(info);
            if (installerProcess == null) Fail("无法启动模块安装程序。");
        }

        void Extract(Item item)
        {
            string id = item.module.id;
            status = "正在解压 " + id + "……";
            var rename = item.module.extractedPathRename;
            var dest = Resolve(item.module.destination);
            // PKG 模块没有路径重命名时直接解压到目标目录，避免大文件二次拷贝并保留权限。
            if (item.archiveType == "PKG" && (rename == null || string.IsNullOrEmpty(rename.to)))
            {
                try
                {
                    Directory.CreateDirectory(LP(dest));
                    EditorUtility.DisplayProgressBar("Build Assist", status, 0.5f);
                    ExtractPkg(item.cacheFile, dest);
                }
                finally
                {
                    EditorUtility.ClearProgressBar();
                }
                return;
            }
            var staging = Path.Combine(Path.Combine(workRoot, "Stage"), SafeName(id));
            try
            {
                if (Directory.Exists(LP(staging))) Directory.Delete(LP(staging), true);
                Directory.CreateDirectory(LP(staging));
                EditorUtility.DisplayProgressBar("Build Assist", status, 0.5f);
                if (item.archiveType == "PKG") ExtractPkg(item.cacheFile, staging);
                else ExtractArchive(item.cacheFile, item.archiveType, staging);
                EditorUtility.ClearProgressBar();
                // Linux 的 tar.xz 模块包内路径为 ./Editor/Data/PlaybackEngines/...（相对编辑器根目录），
                // 直接按包内结构合并到编辑器根目录。
                if (item.archiveType == "TAR_XZ" && Directory.Exists(Path.Combine(staging, "Editor")))
                    MergeTree(staging, editorRoot);
                else
                    Place(item, staging);
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                try { if (Directory.Exists(LP(staging))) Directory.Delete(LP(staging), true); } catch (Exception) { }
            }
        }

        // 使用系统自带的解压工具（Windows 10+ 的 bsdtar、Linux/macOS 的 tar/unzip），
        // 避免旧版 Unity 编辑器脚本未引用 System.IO.Compression 程序集的问题。
        static void ExtractArchive(string archive, string archiveType, string destination)
        {
            if (Application.platform == RuntimePlatform.WindowsEditor)
            {
                string tool = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "tar.exe");
                if (!File.Exists(tool)) tool = "tar";
                RunExtractor(tool, "-xf \"" + archive + "\" -C \"" + destination + "\"");
                return;
            }
            if (archiveType == "TAR_XZ")
            {
                // GNU tar 通常自带 xz 支持；若系统 tar 不支持，再通过 xz 管道解压。
                try
                {
                    RunExtractor("tar", "-xf \"" + archive + "\" -C \"" + destination + "\"");
                    return;
                }
                catch (Exception first)
                {
                    try
                    {
                        RunExtractor("/bin/sh", "-c " + ShellQuote("xz -dc " + ShellQuote(archive) + " | tar -xf - -C " + ShellQuote(destination)));
                        return;
                    }
                    catch (Exception)
                    {
                        throw first;
                    }
                }
            }
            // Linux/macOS 解压 ZIP：优先 unzip（保留可执行权限），其次 bsdtar、7z。
            Exception last = null;
            string[] tools = { "unzip", "bsdtar", "7z" };
            foreach (var tool in tools)
            {
                string args = tool == "unzip"
                    ? "-o -q \"" + archive + "\" -d \"" + destination + "\""
                    : (tool == "bsdtar"
                        ? "-xf \"" + archive + "\" -C \"" + destination + "\""
                        : "x -y -o\"" + destination + "\" \"" + archive + "\"");
                try
                {
                    RunExtractor(tool, args);
                    return;
                }
                catch (Exception e) { last = e; }
            }
            throw new IOException("解压失败（未找到可用的 unzip/bsdtar/7z）：" + (last != null ? last.Message : archive));
        }

        static string ShellQuote(string value)
        {
            return "'" + (value ?? "").Replace("'", "'\\''") + "'";
        }

        static void RunExtractor(string tool, string arguments)
        {
            var info = new ProcessStartInfo {
                FileName = tool,
                Arguments = arguments,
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
            if (Application.platform != RuntimePlatform.WindowsEditor)
            {
                Directory.CreateDirectory(LP(dst));
                // 使用 cp -a 合并目录，保留可执行权限与符号链接（JDK/NDK/SDK 工具链需要）。
                RunExtractor("cp", "-a \"" + src + "/.\" \"" + dst + "/\"");
                try { if (Directory.Exists(LP(src))) Directory.Delete(LP(src), true); } catch (Exception) { }
                return;
            }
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

        // ===== PKG（xar 归档，内含 gzip 压缩的 cpio 载荷）解压 =====

        static void ExtractPkg(string pkgFile, string destination)
        {
            using (var fs = new FileStream(LP(pkgFile), FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                byte[] header = new byte[28];
                if (!ReadExact(fs, header, 0, header.Length))
                    throw new IOException("PKG 文件不完整：" + pkgFile);
                if (header[0] != 'x' || header[1] != 'a' || header[2] != 'r' || header[3] != '!')
                    throw new IOException("不是有效的 PKG（xar）文件：" + pkgFile);
                int headerSize = (header[4] << 8) | header[5];
                ulong tocCompressed = ReadBE64(header, 8);
                if (tocCompressed == 0 || tocCompressed > 64UL * 1024 * 1024)
                    throw new IOException("PKG 目录大小异常：" + tocCompressed);
                fs.Seek(headerSize, SeekOrigin.Begin);
                byte[] tocBytes = new byte[(int)tocCompressed];
                if (!ReadExact(fs, tocBytes, 0, tocBytes.Length))
                    throw new IOException("PKG 目录读取失败：" + pkgFile);
                string tocXml = InflateZlib(tocBytes);
                ulong payloadOffset, payloadLength;
                FindPkgPayload(tocXml, out payloadOffset, out payloadLength);
                long heapStart = (long)headerSize + (long)tocCompressed;
                long payloadStart = heapStart + (long)payloadOffset;
                if (payloadStart < 0 || payloadStart + (long)payloadLength > fs.Length)
                    throw new IOException("PKG 载荷范围无效：" + pkgFile);

                fs.Seek(payloadStart, SeekOrigin.Begin);
                byte[] magic = new byte[6];
                if (!ReadExact(fs, magic, 0, magic.Length))
                    throw new IOException("PKG 载荷为空：" + pkgFile);
                fs.Seek(payloadStart, SeekOrigin.Begin);

                using (var bounded = new BoundedReadStream(fs, (long)payloadLength))
                {
                    if (magic[0] == 0x1f && magic[1] == 0x8b)
                    {
                        using (var gzip = new GZipStream(bounded, CompressionMode.Decompress))
                            ExtractCpio(gzip, destination);
                    }
                    else if (IsCpioMagic(magic))
                    {
                        ExtractCpio(bounded, destination);
                    }
                    else if (magic[0] == 'p' && magic[1] == 'b' && magic[2] == 'z' && magic[3] == 'x')
                    {
                        throw new IOException("暂不支持 pbzx 格式的 PKG 载荷。");
                    }
                    else
                    {
                        throw new IOException("不支持的 PKG 载荷格式。");
                    }
                }
            }
        }

        static string InflateZlib(byte[] data)
        {
            if (data.Length < 2) throw new IOException("PKG 目录数据为空。");
            int offset = 2;
            if ((data[1] & 0x20) != 0) offset += 4; // 含预设字典时跳过字典标识
            using (var input = new MemoryStream(data, offset, data.Length - offset, false))
            using (var deflate = new DeflateStream(input, CompressionMode.Decompress))
            using (var output = new MemoryStream())
            {
                byte[] buffer = new byte[16384];
                int read;
                while ((read = deflate.Read(buffer, 0, buffer.Length)) > 0) output.Write(buffer, 0, read);
                return Encoding.UTF8.GetString(output.ToArray());
            }
        }

        static void FindPkgPayload(string xml, out ulong offset, out ulong length)
        {
            var doc = new XmlDocument();
            doc.LoadXml(xml);
            ulong bestOffset = 0, bestLength = 0;
            bool found = false;
            var root = doc.DocumentElement;
            if (root != null)
            {
                XmlNode toc = null;
                foreach (XmlNode c in root.ChildNodes)
                    if (c.Name == "toc") { toc = c; break; }
                FindPkgPayloadNode(toc ?? root, ref found, ref bestOffset, ref bestLength);
            }
            if (!found) throw new IOException("PKG 中未找到载荷（Payload）。");
            offset = bestOffset;
            length = bestLength;
        }

        static void FindPkgPayloadNode(XmlNode node, ref bool found, ref ulong bestOffset, ref ulong bestLength)
        {
            if (node == null) return;
            foreach (XmlNode child in node.ChildNodes)
            {
                if (child.Name != "file") continue;
                string name = "";
                string type = "";
                XmlNode data = null;
                bool hasFileChild = false;
                foreach (XmlNode c in child.ChildNodes)
                {
                    if (c.Name == "name") name = c.InnerText;
                    else if (c.Name == "type") type = c.InnerText;
                    else if (c.Name == "data") data = c;
                    else if (c.Name == "file") hasFileChild = true;
                }
                if (data != null && name == "Payload")
                {
                    ulong off = 0, len = 0;
                    bool hasOff = false, hasLen = false;
                    foreach (XmlNode c in data.ChildNodes)
                    {
                        if (c.Name == "offset") hasOff = ulong.TryParse(c.InnerText.Trim(), out off);
                        else if (c.Name == "length") hasLen = ulong.TryParse(c.InnerText.Trim(), out len);
                    }
                    if (hasOff && hasLen && len > 0 && (!found || len > bestLength))
                    {
                        found = true;
                        bestOffset = off;
                        bestLength = len;
                    }
                }
                if (hasFileChild || type == "directory") FindPkgPayloadNode(child, ref found, ref bestOffset, ref bestLength);
            }
        }

        static bool IsCpioMagic(byte[] magic)
        {
            if (magic == null || magic.Length < 6) return false;
            string text = Encoding.ASCII.GetString(magic, 0, 6);
            return text == "070707" || text == "070701" || text == "070702";
        }

        // 解析 cpio（支持旧格式 070707 与新格式 070701/070702），按条目写入目标目录并恢复权限。
        static void ExtractCpio(Stream source, string destination)
        {
            var stream = new BufferedStream(source, 1 << 16);
            Directory.CreateDirectory(LP(destination));
            var dirModes = new List<KeyValuePair<string, uint>>();
            byte[] magic = new byte[6];
            while (true)
            {
                int first = stream.ReadByte();
                if (first < 0) break;
                magic[0] = (byte)first;
                if (!ReadExact(stream, magic, 1, 5)) break;
                string magicText = Encoding.ASCII.GetString(magic, 0, 6);
                bool odc = magicText == "070707";
                bool newc = magicText == "070701" || magicText == "070702";
                if (!odc && !newc) throw new IOException("不支持的 cpio 格式：" + magicText);
                byte[] rest = new byte[odc ? 70 : 104];
                if (!ReadExact(stream, rest, 0, rest.Length)) throw new IOException("cpio 头不完整。");
                // 旧格式 070707 的字段为八进制，新格式 070701/070702 的字段为十六进制。
                uint mode = (uint)(newc ? ParseHex(rest, 8, 8) : ParseOctal(rest, 12, 6));
                long fileSize = newc ? ParseHex(rest, 48, 8) : ParseOctal(rest, 59, 11);
                long nameSize = newc ? ParseHex(rest, 88, 8) : ParseOctal(rest, 53, 6);
                if (nameSize <= 0 || nameSize > 65536) throw new IOException("cpio 文件名长度异常：" + nameSize);
                byte[] nameBytes = new byte[nameSize];
                if (!ReadExact(stream, nameBytes, 0, nameBytes.Length)) throw new IOException("cpio 文件名读取失败。");
                if (newc)
                {
                    int namePad = (int)((4 - (nameSize % 4)) % 4);
                    if (namePad > 0) SkipBytes(stream, namePad);
                }
                int nul = Array.IndexOf(nameBytes, (byte)0);
                string name = Encoding.UTF8.GetString(nameBytes, 0, nul >= 0 ? nul : nameBytes.Length);
                if (name == "TRAILER!!!") break;

                string clean = name.Replace('\\', '/');
                while (clean.StartsWith("./", StringComparison.Ordinal)) clean = clean.Substring(2);
                clean = clean.TrimStart('/');
                string safePath = "";
                bool invalid = clean.Length == 0 || clean == ".";
                if (!invalid)
                {
                    string full = destination;
                    foreach (var part in clean.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        if (part == ".") continue;
                        if (part == "..") { invalid = true; break; }
                        full = Path.Combine(full, part);
                    }
                    safePath = full;
                }

                int type = (int)(mode & 0xF000);
                const int TypeDir = 0x4000;
                const int TypeReg = 0x8000;
                const int TypeLink = 0xA000;
                if (!invalid && type == TypeDir)
                {
                    Directory.CreateDirectory(LP(safePath));
                    uint dirMode = mode & 0x1FF;
                    if (dirMode == 0) dirMode = 0x1ED; // 0755
                    dirModes.Add(new KeyValuePair<string, uint>(safePath, dirMode));
                    SkipBytes(stream, fileSize);
                }
                else if (!invalid && type == TypeReg)
                {
                    string parent = Path.GetDirectoryName(safePath);
                    if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(LP(parent));
                    CopyBytes(stream, safePath, fileSize);
                    uint fileMode = mode & 0x1FF;
                    if (fileMode == 0) fileMode = 0x1A4; // 0644
                    Chmod(safePath, fileMode);
                }
                else if (!invalid && type == TypeLink)
                {
                    byte[] targetBytes = new byte[fileSize];
                    if (fileSize > 0 && !ReadExact(stream, targetBytes, 0, targetBytes.Length))
                        throw new IOException("cpio 符号链接读取失败。");
                    string parent = Path.GetDirectoryName(safePath);
                    if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(LP(parent));
                    string target = Encoding.UTF8.GetString(targetBytes);
                    if (!Symlink(target, safePath))
                        UnityEngine.Debug.LogWarning("Build Assist: 无法创建符号链接 " + safePath + " -> " + target);
                }
                else
                {
                    SkipBytes(stream, fileSize);
                }

                if (newc)
                {
                    int dataPad = (int)((4 - (fileSize % 4)) % 4);
                    if (dataPad > 0) SkipBytes(stream, dataPad);
                }
            }
            for (int i = dirModes.Count - 1; i >= 0; i--)
                Chmod(dirModes[i].Key, dirModes[i].Value);
        }

        static long ParseOctal(byte[] data, int offset, int length)
        {
            long value = 0;
            for (int i = 0; i < length; i++)
            {
                byte c = data[offset + i];
                if (c < '0' || c > '7') continue;
                value = (value << 3) + (c - '0');
            }
            return value;
        }

        static long ParseHex(byte[] data, int offset, int length)
        {
            long value = 0;
            for (int i = 0; i < length; i++)
            {
                byte c = data[offset + i];
                int digit;
                if (c >= '0' && c <= '9') digit = c - '0';
                else if (c >= 'a' && c <= 'f') digit = c - 'a' + 10;
                else if (c >= 'A' && c <= 'F') digit = c - 'A' + 10;
                else continue;
                value = (value << 4) + digit;
            }
            return value;
        }

        static void SkipBytes(Stream stream, long count)
        {
            byte[] buffer = new byte[8192];
            while (count > 0)
            {
                int want = (int)Math.Min(buffer.Length, count);
                int read = stream.Read(buffer, 0, want);
                if (read <= 0) throw new IOException("cpio 数据不完整。");
                count -= read;
            }
        }

        static void CopyBytes(Stream stream, string path, long count)
        {
            using (var output = new FileStream(LP(path), FileMode.Create, FileAccess.Write, FileShare.None, 65536))
            {
                byte[] buffer = new byte[65536];
                long remaining = count;
                while (remaining > 0)
                {
                    int want = (int)Math.Min(buffer.Length, remaining);
                    int read = stream.Read(buffer, 0, want);
                    if (read <= 0) throw new IOException("cpio 数据不完整。");
                    output.Write(buffer, 0, read);
                    remaining -= read;
                }
            }
        }

        static bool ReadExact(Stream stream, byte[] buffer, int offset, int count)
        {
            int total = 0;
            while (total < count)
            {
                int read = stream.Read(buffer, offset + total, count - total);
                if (read <= 0) return false;
                total += read;
            }
            return true;
        }

        static ulong ReadBE64(byte[] data, int offset)
        {
            ulong value = 0;
            for (int i = 0; i < 8; i++) value = (value << 8) | data[offset + i];
            return value;
        }

        [DllImport("libc.so.6", EntryPoint = "chmod", SetLastError = true, CharSet = CharSet.Ansi)]
        static extern int chmod_libc6(string path, uint mode);
        [DllImport("libc", EntryPoint = "chmod", SetLastError = true, CharSet = CharSet.Ansi)]
        static extern int chmod_libc(string path, uint mode);
        [DllImport("libc.so.6", EntryPoint = "symlink", SetLastError = true, CharSet = CharSet.Ansi)]
        static extern int symlink_libc6(string target, string linkPath);
        [DllImport("libc", EntryPoint = "symlink", SetLastError = true, CharSet = CharSet.Ansi)]
        static extern int symlink_libc(string target, string linkPath);

        static void Chmod(string path, uint mode)
        {
            if (Application.platform == RuntimePlatform.WindowsEditor) return;
            try
            {
                if (Application.platform == RuntimePlatform.LinuxEditor)
                {
                    if (chmod_libc6(path, mode) == 0) return;
                }
                if (chmod_libc(path, mode) == 0) return;
            }
            catch (Exception) { }
            try { RunCapture("chmod", Convert.ToString(mode, 8) + " \"" + path + "\""); } catch (Exception) { }
        }

        static bool Symlink(string target, string linkPath)
        {
            if (Application.platform == RuntimePlatform.WindowsEditor) return false;
            try
            {
                if (Application.platform == RuntimePlatform.LinuxEditor)
                {
                    if (symlink_libc6(target, linkPath) == 0) return true;
                }
                if (symlink_libc(target, linkPath) == 0) return true;
            }
            catch (Exception) { }
            try
            {
                var info = new ProcessStartInfo {
                    FileName = "ln",
                    Arguments = "-s \"" + target.Replace("\"", "\\\"") + "\" \"" + linkPath.Replace("\"", "\\\"") + "\"",
                    UseShellExecute = false, CreateNoWindow = true
                };
                using (var process = Process.Start(info))
                {
                    if (process == null) return false;
                    process.WaitForExit();
                    return process.ExitCode == 0;
                }
            }
            catch (Exception) { return false; }
        }

        sealed class BoundedReadStream : Stream
        {
            readonly Stream inner;
            long remaining;
            public BoundedReadStream(Stream inner, long length) { this.inner = inner; remaining = length; }
            public override bool CanRead { get { return true; } }
            public override bool CanSeek { get { return false; } }
            public override bool CanWrite { get { return false; } }
            public override long Length { get { return remaining; } }
            public override long Position { get { return 0; } set { throw new NotSupportedException(); } }
            public override void Flush() { }
            public override int Read(byte[] buffer, int offset, int count)
            {
                if (remaining <= 0 || count <= 0) return 0;
                int want = (int)Math.Min(count, remaining);
                int read = inner.Read(buffer, offset, want);
                if (read > 0) remaining -= read;
                return read;
            }
            public override long Seek(long offset, SeekOrigin origin) { throw new NotSupportedException(); }
            public override void SetLength(long value) { throw new NotSupportedException(); }
            public override void Write(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }
            protected override void Dispose(bool disposing) { /* 不关闭底层文件流 */ }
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
                    Fail("模块下载完成，但 Android 工具链仍不完整：" +
                        "SDK=" + sdk + ", NDK=" + ndk + ", OpenJDK=" + jdk);
                    return;
                }
            }
            status = "模块安装完成，请重启 Unity 编辑器后重新打开本窗口确认环境。";
            running = false;
            finished = true;
            failed = false;
        }

        void Fail(string message)
        {
            error = message;
            status = "模块下载失败：" + message;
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
