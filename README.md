# Build Assist

项目现状、验证记录和后续开发步骤见 [HANDOFF.md](HANDOFF.md)。

Unity 编辑器打包环境补全插件，面向 Unity 2018.3 及更新版本（UPM 自 2018.3 起支持 Git URL 安装；插件已在 2018.4、2019.4、2020.3、2022.3、2023.2、6000.6.5 中编译通过）。Unity 5.6 / 2017 没有 Package Manager，不能通过 Git URL 安装，此前的 10 版本打包验证是用 `Validation~` 脚本完成的，不代表插件界面可在这些版本中安装。插件显示目标平台的打包环境信息（平台模块、SDK/NDK/JDK 工具链、场景与构建配置、资源），存在缺失时提供一个「一键补全」按钮，点击后自动补全；补全完成后直接使用 Unity 自带的构建即可。构建不是本工具的功能。

## 安装

**方式一：Git URL（推荐）**。在 Unity 的 Package Manager 中点击 `+` → **Add package from git URL**，填入：

```
https://github.com/diantujiang10086/buildassist.git
```

需要固定版本时可加标签，例如 `https://github.com/diantujiang10086/buildassist.git#v0.3.0`。Git 仓库地址为 `E:/unity_game/buildassist`（只包含插件包本身），源码更新后提交并推送即可，Unity 重新解析包后生效。

**方式二：本地磁盘**。在 Package Manager 中选择 **Add package from disk**，选择本目录的 `package.json`。

**方式三：tarball**。使用 `Distribution~/com.buildassist.editor-0.3.0.tgz`，在 Package Manager 中选择 **Add package from tarball**。源码更新后可运行 `Validation~/Pack.ps1` 重新打包。

安装后打开 **Tools > Build Assist**。

界面固定为中文，不提供中英文切换。

也可以在项目的 `Packages/manifest.json` 的 dependencies 中加入：

```json
"com.buildassist.editor": "https://github.com/diantujiang10086/buildassist.git"
```

本地调试时可改为 `"file:E:/unity_game"`（路径替换成插件所在目录）。

## 环境检查与一键补全

1. 选择目标平台。窗口的「环境信息」会逐项列出并显示状态（✓/✗）：平台模块、Android SDK/NDK/OpenJDK（读取 External Tools 配置或编辑器自带目录）、启用场景、构建配置（包名、keystore 等）、资源清单。
2. 环境全部就绪时，窗口提示可直接使用 Unity 自带的构建（File > Build Settings）。
3. 环境存在缺失时，窗口只显示一个「一键补全」按钮，点击后自动执行：
   - 平台模块或 Android 工具链缺失：由自动检测到的 Unity 安装器（Unity CLI 优先，其次 Unity Hub 3）安装对应模块，Android 会同时安装 SDK、NDK、OpenJDK；确认后开始，安装完成后重启 Unity 再打开窗口确认。安装器不可用或无法为当前编辑器安装模块时，会自动改为直接下载 Unity 官方模块（Windows 与 Linux 编辑器支持，见下文「自动安装平台模块」）。
   - 资源缺失：自动下载清单中缺失的资源并校验 SHA-256。
   - 场景或构建配置问题（未启用场景、包名或 keystore 无效等）无法完全自动修正，会自动打开对应的 Build Settings 或 Player Settings 窗口供手动处理。

## 资源准备

可在 Unity 项目根目录放置 `BuildAssist.resources.json`，窗口打开时会自动加载。也可手动选择并加载清单。格式如下。

```json
{
  "resources": [
    {
      "url": "https://example.com/assets/data.bytes",
      "assetPath": "Assets/StreamingAssets/data.bytes",
      "sha256": "替换为文件的64位十六进制SHA256摘要"
    }
  ]
}
```

资源下载后会校验 SHA-256，校验成功才写入目标文件。已有且摘要一致的文件会跳过。请仅使用可信资源地址和清单。摘要可用 PowerShell 的 `Get-FileHash -Algorithm SHA256` 获取。

资源缺失时，点击「一键补全」会自动下载并校验。清单可以为空数组。下载失败时会在窗口提示，不会覆盖已有文件。资源导入后等待编辑器完成导入即可。

## 当前边界

插件界面只负责检查并补全环境，不提供构建功能；环境补全后直接使用 Unity 自带的 Build Settings 构建。签名、平台账号和第三方插件的专属配置需按项目设置。资源下载适合普通非代码资源。涉及脚本导入或编译时，应等待 Unity 完成编译后再构建。

代码中的 `BatchBuild`、`BuildResume`、`BuildContinuation` 与 `BuildChecks.Build` 仅作为开发验证手段保留（用于验证环境是否补全正确），不属于面向用户的功能。

## 验证

Android 版本矩阵的编辑器目录优先使用 [Unity 官方归档](https://unity.com/releases/editor/archive)对应的公开版本接口。目录请求失败或编辑器地址不可访问时，验证脚本尝试 [NoUnityCN](https://www.nounitycn.top/#download-section) 的公开目录接口。该站返回的安装包地址可能仍指向 Unity 官方 CDN，因此备用目录无法保证解决官方 CDN 不通的问题。Android 模块分别使用 `download.unitychina.cn` 和腾讯云 AndroidSDK 镜像。镜像可用性以实际响应为准。

`Validation~/Resolve-UnitySources.ps1` 保存目录和模块的探测结果到 `Artifacts~/AndroidMatrix/sources.json`。HTTP 探测成功仅表示地址响应，完整下载和实际构建需另行验证。NoUnityCN 是非官方目录，使用前请核实其使用条款及适用地区要求。

Windows 上可运行隔离的 Unity 测试工程。脚本会创建新项目并保留日志和产物，要求对应版本的 Windows 构建模块可用。

```powershell
& '.\Validation~\Run-Validation.ps1' -UnityExecutable 'C:\Program Files\Unity\Hub\Editor\2022.3.16f1\Editor\Unity.exe'
```

使用其他版本时同时指定 `-UnityVersion`。验证涵盖资源摘要、路径检查、模块命令生成、场景检测和 Windows 实际构建。

加上 `-RemoteTest` 会通过 HTTPS 下载 RFC Editor 的公开文本，检查正确摘要和错误摘要的处理，并使用下载的资源执行构建。此测试需要编辑器可访问 `www.rfc-editor.org`。

加上 `-RestartTest` 会启动多个编辑器进程，验证排队的构建能在重新启动后继续。使用 `-PackageTarball` 可从已生成的压缩包验证。

加上 `-AndroidTest` 会在测试工程中构建 APK 并检查包内文件。请先在 Unity Preferences > External Tools 配置有效的 Android SDK、NDK 和 JDK。测试脚本不会修改这些全局路径。

本机已验证的 APK 位于 `Artifacts~/Android/Game.apk`，对应信息见 `Verification.txt`。构建前检查会提示无效的 Android 工具路径和包名。

## 命令行验证（开发用途）

以下批处理入口仅用于开发阶段验证环境是否补全正确，不属于插件功能。在已准备好资源和平台模块的项目中可使用 Unity 批处理模式。以下为 Windows 示例，替换实际路径。

```powershell
& "C:\Unity\Editor\Unity.exe" -batchmode -quit -projectPath "E:\Game" -buildTarget Win64 -executeMethod BuildAssist.BatchBuild.Run -buildAssistOutput "E:\GameBuild\Game.exe" -buildAssistManifest "E:\Game\BuildAssist.resources.json" -logFile "E:\GameBuild\unity.log"
```

`-buildAssistManifest` 为可选项。提供时会验证资源已就绪，缺失资源会使构建失败。可加 `-buildAssistDevelopment` 构建开发版本。批处理失败会抛出异常，供自动化系统检查退出码和日志。

## 自动安装平台模块

平台模块或 Android 工具链缺失时，点击「一键补全」即可。插件会**自动检测**安装器（优先 Unity CLI，其次 Unity Hub 3），无需手动选择；检测结果以只读方式显示在窗口里，确认后由官方安装器下载并安装模块。Android 会同时请求 SDK、NDK 和 OpenJDK。未检测到安装器时，Windows 与 Linux 编辑器会直接改为下载 Unity 官方模块；macOS 编辑器会提示先安装 Unity Hub 3 或 Unity CLI。

**手动安装的编辑器回退**：如果编辑器不是通过 Unity Hub 安装的（例如手动解压），Hub 会报 `No modules found for this editor` / `Module installation is only supported for editors installed with Unity Hub`。此时插件会自动改为直接读取 Unity 官方发布接口（`services.api.unity.com`），按当前编辑器平台（Windows / Linux）和架构选择对应版本的官方模块包，下载后安装或解压到编辑器目录。

- Windows 编辑器：模块为 EXE（Android Support 安装程序，静默安装）和 ZIP（Android SDK/NDK/OpenJDK 等），解压到 `PlaybackEngines/AndroidPlayer` 等目标目录。
- Linux 编辑器：模块为 PKG（xar 归档，内含 gzip 压缩的 cpio 载荷，由插件直接解析解压）、TAR_XZ（目标平台支持模块，按包内 `Editor/...` 结构合并到编辑器根目录）和 ZIP（Android 工具链子模块，使用系统 `unzip`/`bsdtar`/`7z` 解压，失败自动切换）。解压时恢复可执行权限与符号链接，保证 JDK/NDK/SDK 工具链可直接运行。

下载优先使用 Unity 中国 CDN 和腾讯云 AndroidSDK 镜像，失败后回退官方地址（Linux 的模块路径国内镜像可能返回 404，会自动回退）；已下载的包缓存在项目的 `Library/BuildAssist/Modules/Cache`。安装完成后重启 Unity 再打开窗口确认。macOS 编辑器的直接下载回退暂不支持。

安装器必须管理当前编辑器对应的版本。Unity 的模块安装命令按版本选择编辑器，无法区分同版本的多个安装目录。请检查安装器中的版本路径。Hub 4 不支持 Hub 3 命令，会自动改用 Unity CLI（若已安装）。安装完成后重启 Unity 编辑器，再检查目标模块并构建。手动安装的编辑器可能需要先由官方安装器重新安装。

模块 ID 和命令格式参考 Unity 官方文档
- https://docs.unity.com/en-us/unity-cli/reference/editor-project-commands
- https://docs.unity.com/en-us/hub/hub-cli-reference

Android 工具目录状态仅显示随编辑器安装的工具。自定义 SDK 路径请在 Unity External Tools 设置中检查。系统级安装可能需要管理员权限和网络访问。
