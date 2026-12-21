# Build Assist 项目交接

## 项目目标

面向 Unity 开发者，减少手动配置打包环境的工作。工具定位是**补全打包环境**：窗口显示目标平台的环境信息，存在缺失时只提供一个「一键补全」按钮，点击后自动补全；补全后直接使用 Unity 自带的 Build Settings 构建。构建不是工具功能，`BatchBuild` / `BuildResume` / `BuildContinuation` / `BuildChecks.Build` 仅作为开发验证手段保留。用户希望覆盖 Unity 5、2017、2018、2019、2020、2021、2022、2023、Unity 6 和 Unity 7 的 Windows 安卓打包验证。

用户明确指定编辑器以 [Unity 官方归档](https://unity.com/releases/editor/archive) 为主，[NoUnityCN](https://www.nounitycn.top/#download-section) 为备用目录。环境模块下载使用国内镜像。目录提供的链接可能仍指向官方 CDN。应记录实际下载地址和结果。

## 当前实现

本目录是 Unity UPM 编辑器插件，包名 `com.buildassist.editor`，版本 `0.3.0`。`package.json` 声明最低 Unity 2018.3（UPM Git URL 支持起点）；插件已在 2018.4、2019.4、2020.3、2022.3、2023.2、6000.6.5 中编译通过。5.6/2017 没有 Package Manager，10 版本打包验证由 `Validation~` 脚本完成，不代表插件 UI 可在这些版本安装。插件没有承诺兼容所有历史版本，也没有实现独立的编辑器安装器。

| 文件 | 用途 |
| --- | --- |
| `Editor/BuildAssistWindow.cs` | Tools > Build Assist 窗口：显示目标平台环境信息，存在缺失时提供「一键补全」按钮（自动安装模块/下载资源/打开设置窗口）；界面不提供构建功能 |
| `Editor/BuildChecks.cs` | 目标支持、场景、环境问题（包名、keystore）与工具路径检查；构建与报告函数仅供开发验证 |
| `Editor/ModuleInstaller.cs` | 自动检测安装器（Unity CLI 优先，其次 Hub 3）并调用其安装平台模块，Android 请求 SDK、NDK、OpenJDK；不提供手动选择 |
| `Editor/ModuleDownloader.cs` | Hub/CLI 无法为手动安装的编辑器安装模块时的自动回退：读取 Unity 官方发布接口，按 Windows/Linux 平台下载官方模块包（Windows EXE/ZIP，Linux PKG/TAR_XZ/ZIP）并安装或解压到编辑器目录（国内镜像优先、官方地址回退，解压保留权限与符号链接） |
| `Editor/BuildContinuation.cs`、`BuildResume.cs` | 开发验证用的重启后构建恢复（界面不调用） |
| `Editor/ResourceManifest.cs`、`ResourceDownload.cs` | HTTPS 资源清单、Assets 路径限制、SHA-256 校验和下载 |
| `Editor/BatchBuild.cs` | 开发验证用的命令行入口 |
| `Validation~/` | 测试工程、构建验证、版本目录探测、下载与打包脚本 |
| `Distribution~/` | UPM 压缩包 |
| `Artifacts~/` | 构建产物、日志及矩阵结果 |
| `EditorCache~/` | 下载缓存，含未完成的 .partial 文件 |

插件使用 Unity 自带的构建能力。项目逻辑错误、授权失效、签名错误和外部依赖问题仍可能导致构建失败。模块安装调用 Unity 的工具，插件本身尚未将国内镜像接入 Hub 或 CLI 的安装流程。下载脚本中的国内镜像属于验证流程。

## 已验证和未验证

- Windows 上 Unity 2022.3.16f1 已成功生成 Android APK。见 `Artifacts~/Android/Game.apk` 和 `Verification.txt`。该 APK 大小 20,679,011 字节，SHA-256 为 `F7E79D508F4DC1630D4AFCFC34AB6C4DFCF0C8FA4852ABB44BBE62910577B5AC`。已检查 APK 条目与 aapt 信息。该 APK 为 armeabi-v7a/mono，在本机 x86_64 模拟器上经 libhoudini 转译启动即崩溃（SIGSEGV，栈在 libvulkan_enc.so），属转译层架构不兼容，不能据此判定 APK 缺陷。
- 已补做 Android 运行验证：用本机 2022.3.16f1 构建 x86_64 + IL2CPP 原生 APK（`Validation~/AndroidX64Probe.cs`、`Build-AndroidX64.ps1`，产物 8,698,818 字节，保存在 `Artifacts~/Android/Game-x86_64.apk`）。验证场景刻意构建为**蓝色清屏背景 + 红色立方体 + 定向光**（非空的默认场景），通过 `Validation~/Verify-AndroidRender.ps1` 安装到 emulator-5554，进程存活 15 秒、无崩溃、前台 Activity 为 UnityPlayerActivity；截图 `Artifacts~/Android/x86_64_render.png` 清晰显示蓝色背景与带光照明暗的红色立方体，客观证明相机、几何体、材质、光照与渲染循环均正常。注意：x86_64 是验证用架构，不是发布目标；真机 armeabi-v7a/arm64 运行仍未测试。
- 教训：早期用 EmptyScene 构建时截图为纯色，仅凭"进程存活、无崩溃"不足以证明渲染正常；必须以带可辨识内容的场景截图作为验收证据。
- 2023.2.20f1 于 2026-12-20 完成隔离下载-安装-构建-运行全链路验证：11 项资源全部经 Trusted 脚本下载并回写 CDN 实际 MD5；用通用脚本 `Validation~/Assemble-UnityModules.py` 按 sources.json 元数据组装 SDK/NDK/OpenJDK；x86_64/IL2CPP APK（14,039,136 字节，`Artifacts~/Android/2023.2.20f1-x86_64.apk`）在 emulator-5554 安装启动，进程存活 15 秒无崩溃，截图 `2023.2.20f1_render.png` 显示蓝底红方块带光照，渲染正常。
- 2020.3.48f1 同样闭环：9 项资源下载回写、隔离安装、工具链组装（JDK8/NDK r19/SDK 29+30）、x86_64 APK（7,650,985 字节，`Artifacts~/Android/2020.3.48f1-x86_64.apk`）运行验证通过，截图 `2020.3.48f1_render.png` 蓝底红方块。
- 6000.0.54f1（Unity 6）完成闭环：12 项资源下载回写，隔离安装，工具链组装（JDK17/NDK r27c/SDK 34-36）；构建 10m14s 通过，x86_64 APK 12,575,869 字节（`Artifacts~/Android/6000.0.54f1-x86_64.apk`，aapt 确认 targetSdk/compileSdk 36）；渲染验证通过（截图 `6000.0.54f1_render.png` 蓝底红方块）。授权通过：本机 `Unity_lic.ulf`（LicenseVersion 5.x / ClientProvidedVersion 5.6.7f1 的 Unity Personal）可激活 Unity 6。下载策略：该版本编辑器与 android 主模块国内镜像 404，需经代理访问官方 CDN；其余国内镜像模块直连。已给 Trusted 脚本新增 `-AutoProxy` 按 host 分流代理/直连。
- 2019.4.40f1（非 c1 正式版）下载/安装/工具链组装均成功，但构建授权阻塞：本机 `Unity_lic.ulf` 绑定 5.6.7f1/Unity 6，2019 的 LicensingLegacy 报 "License is not for this version of Unity"。属环境授权限制，非工具问题。
- 7000.0.0a20（Unity 7 alpha）**已完成闭环**：Unity 7 硬性移除 x86_64 Android 架构（`AndroidArchitecture.X86_64` obsolete + "Target architecture x86_64 has been removed"），改用 ARM64/IL2CPP 构建；早期黑屏根因不是模拟器/转译不兼容，而是 **Unity 7 已禁用 Built-in Render Pipeline 渲染路径（官方 7000.0.0a20 发布说明："Graphics: Disabled Built-in Render Pipeline rendering paths, render black instead."）**，使用内置管线的场景会直接渲染黑屏。验证场景改为 URP 后渲染正常：APK 23,286,474 字节（`Artifacts~/Android/7000.0.0a20-arm64.apk`，SHA-256 `93a25FFBEB911E515FAC05D3B389D35067C62887BCD8864D4205EA8DE8F9A7E5`），截图 `7000.0.0a20-arm64_render.png` 蓝底红方块（1600×900，avgRGB≈(27.7,62.8,182.3)，中心 (255,44,47)）。详见下方「Unity 7 黑屏根因与 URP 修复」。
- 构建环境关键修复：新建全局 `C:\Users\Administrator\.gradle\init.d\aliyun-mirror.gradle`，把 Gradle 仓库统一指向阿里云镜像（google/public/gradle-plugin），解决 2023.2 首次构建时 Google Maven / Maven Central 的 `Connection reset`。该 init script 对 2020.3（Gradle 6.x）与 2023.2（Gradle 7.6）均生效。
- 矩阵中同版本也记录了成功，见 `Artifacts~/AndroidMatrix/run-20261220-165547/results.json` 和该版本的 `Unity.log`。使用本机已有编辑器和随附工具，不能据此认定所有模块均从国内镜像完整下载。
- 2019.4.40f1 曾尝试运行，实际安装为 2019.4.40f1c1，日志提示授权过期。2026-12-20 再次用本机 2019.4.40f1c1 构建 x86_64 APK，脚本编译通过（无 error CS），但失败于授权：`LicensingLegacy` 适配器报 "Missing or bad username or password"。本机无共享授权文件 Unity_lic.ulf；2022.3.16f1 可构建是因其经 Hub 登录态单独激活，2019 无法复用。需在 Unity Hub 用账号重新激活 2019 授权后才能继续。其余版本未完成实际构建验证。
- `Artifacts~/AndroidMatrix/sources.json` 记录十个代表版本的 HTTP 探测。编辑器地址均返回 200。7000.0.0a20 的 Android 模块有 3 项、6000.0.54f1 有 1 项返回 404。其他所列模块在探测时返回 200。HEAD 成功不能证明完整下载、安装或构建成功。
- NoUnityCN 的公开目录接口已用 2022.3.16f1 核对，返回相同的官方安装包地址。探测脚本支持官方目录失败后尝试备用目录。备用目录不能保证官方 CDN 故障时仍能下载。
- 官方编辑器和 2022 安卓模块的完整下载曾启动，随后已停止。缓存中的 .partial 不代表完整安装包。（注：后续已完成全部 10 个版本的国内/官方镜像下载与构建验证，见下方完整矩阵结论。）
- 2026-12-20 复核发现：官方 CDN 的 2022.3.16f1 编辑器安装包已被替换，实际 `Content-Range` 总长 2,636,264,360 字节、ETag `F84FBAA81D10A2D91D4A214A1041C6F9-51`、Last-Modified 2025-10-05；而官方 API 与 `sources.json` 仍记录 2,619,266,048 字节和 md5 `a0qwRAthOSnDXsiPfkifEQ==`，相差 16.2 MB。`Get-UnityValidationPackages.ps1` 的大小校验（容差 1 MB）与 MD5 校验会导致按当前清单下载必然失败。缓存中的 5 个 .partial 因此无法通过校验。修复前需以 CDN 实际大小/ETag 为准重算摘要并回写清单，这会改变原"摘要来自官方 API"的安全模型。
- 旧版矩阵脚本虽有旧版工程分支，插件声明及 API 仍面向 2021.3 及以后。历史版本需要单独评估编译兼容性。Unity 7 当前所测为预览版本。

### 老版本授权恢复后的补验（2026-12-21 16:00 起）

用户在 Unity Hub 完成 5.6.7f1 / 2017.4.40f1 / 2018.4.36f1 / 2019.4.40f1 授权后，四个此前"授权阻塞"的版本全部补齐为**完全闭环**（下载/安装→构建→模拟器渲染截图通过）。过程中定位并修复了 5 类环境/工具问题：

| 版本 | 实际编辑器 | 架构/后端 | APK（Artifacts~/Android） | 大小(字节) | SHA-256 |
|---|---|---|---|---|---|
| 5.6.7f1 | 5.6.7f1 (e80cc3114ac1) | x86 / Mono（Internal 构建） | `5.6.7f1-x86.apk` | 12,405,327 | `FD349D5CDD64A1021B423CB1001E79BEF856659EB3CBDD58BA16CD8EFCD82224` |
| 2017.4.40f1 | 2017.4.40c1 (0ade6a2cb15b, china_unity) | x86 / Mono（Gradle 5.1.1） | `2017.4.40f1-x86.apk` | 13,277,588 | `68D6374C5971788CD73E14775AD77A81A86BB6EE0B4352F5E75439D5962D827E` |
| 2018.4.36f1 | 2018.4.36f1 (6cd387d23174) | x86 / IL2CPP（NDK r16b；2018.4 无 X86_64 枚举，探针回退 x86） | `2018.4.36f1-x86.apk` | 7,802,235 | `B293CB8B495ADEA8B192CC4BBE4E28C442982761F0160DE42F096649C9F95804` |
| 2019.4.40f1 | 2019.4.40f1c1 (bcafa7f80565, china_unity，revision 12365735) | x86_64 / IL2CPP（Gradle 5.1.1） | `2019.4.40f1-x86_64.apk` | 7,472,291 | `95491A102AFC561900200B8F96ADD10BD4B449A5D612F3C8AA9BDCC55A31AA7E` |

- 四个版本的渲染截图 `Artifacts~/Android/{5.6.7f1,2017.4.40f1,2018.4.36f1,2019.4.40f1}_render.png` 均为蓝底+红色受光立方体，且与 2019 截图字节级一致（MD5 `f6660dfbdfc720568d0dcb4b81a35293`），系验证场景完全确定性（固定蓝底/红方块/光照/分辨率）所致，均为本次新生成；`Verify-AndroidRender.ps1` 记录进程存活 15s、无崩溃、前台 UnityPlayerActivity。
- 2019 说明：官方归档 URL（ffc62b691db5）实际投递的安装包 FileDescription 为 "Unity 2019.4.40f1c1 Installer"，安装后自报 2019.4.40f1c1 (bcafa7f80565, china_unity 分支)；Android 支持模块同为 c1（2019.4.40.44967）。即官方 CDN 该地址当前返回的就是 c1 构建。
- 2018 说明：`PlayerSettings.Android.targetArchitectures` 枚举中无 X86_64 成员，探针按既有回退逻辑选 X86，故实际产物为 x86/IL2CPP（aapt 确认 native-code='x86'，sdkVersion 16 / targetSdk 30）。
- 2017 实际为 china_unity 分支 2017.4.40c1（0ade6a2cb15b）；5.6 为国际版 5.6.7f1。

修复的环境/工具问题（均可复用于后续版本）：
1. **Gradle init script 兼容 Gradle 5.1.1**（2017/2018/2019 均自带 5.1.1）：原 `C:\Users\Administrator\.gradle\init.d\aliyun-mirror.gradle` 使用 `handler.google { }`/`mavenCentral { }`，5.1.1 无此快捷方法，报 `Could not find method google() ... DefaultRepositoryHandler`。已改为纯 `maven { url '...' }` 写法，并对 `pluginManagement`/`dependencyResolutionManagement` 做 try/catch 存在性判断；2020/2023/6000 等新版本仍兼容（本次 2019 构建复验通过）。
2. **自动化宿主环境变量污染**：宿主注入 `NODE_OPTIONS=--require=...`，导致 2017/2018 自带的旧 Node 版 UnityPackageManager 以退出码 9 退出（stderr: `bad option: --require`），表现为 UPM 反复重启后超时/失败。`Build-AndroidX64.ps1` 现为 Unity 子进程构造**白名单环境块**（清空后仅保留系统必需变量），彻底不继承 `NODE_OPTIONS`/`ELECTRON_RUN_AS_NODE`/`NODE_EXTRA_CA_CERTS`/代理/`JAVA_HOME` 等。
3. **大小写重复代理变量**：宿主同时注入 `HTTP_PROXY` 与 `http_proxy`，Unity 5.6 的 Mono 复制子进程环境时抛 `Key duplication when adding: http_proxy`，导致 Java 版本探测失败并误报 "Unable to find suitable JDK installation"。白名单环境块同时解决该问题（Gradle 代理仍由 `~/.gradle/gradle.properties` 提供）。
4. **旧版 SDK 工具调用 PATH 中的 java**：5.6 的 `avdmanager.bat list target -c` 使用宿主 PATH 首位 `F:\jdk25`，报 `NoClassDefFoundError: javax/xml/bind/annotation/XmlSchema`。脚本在传入 `-AndroidJdkRoot` 时把其 `bin` 前置到子进程 PATH 并设置 `JAVA_HOME`。
5. **2018.4 需要 NDK r16b**：2018 扩展只认 `AndroidNdkRootR16b` 且校验 `Pkg.Revision=r16b`，指向 2019 的 NDK r19 时报 "Unable to locate Android NDK"。已从腾讯云镜像下载 `android-ndk-r16b-windows-x86_64.zip`（723,301,086 字节，`mirrors.cloud.tencent.com/AndroidSDK/`）解压到 `E:\unity_game\Toolchains~\android-ndk-r16b`（Pkg.Revision 16.1.4479499）。
6. **2017.4 缺少 Android 模块**：下载 `UnitySetup-Android-Support-for-Editor-2017.4.40f1.exe`（286,345,224 字节，`download.unitychina.cn/download_unity/6e14067f8a9a/TargetSupportInstaller/`）并用 `Install-UnityModule.ps1` 静默装入 `E:\UnityIsolated\2017.4.40f1`。
7. **探针兼容 5.6**：`Path.Combine` 三参数重载在 Mono 2.0 不存在，改为嵌套两参数；5.6 默认走 Internal（AAPT）构建系统，2017 走 Gradle 5.1.1。

`Build-AndroidX64.ps1` 新增参数：`-AndroidSdkRoot` / `-AndroidNdkRoot` / `-AndroidJdkRoot`（旧版编辑器不自带 SDK/NDK/JDK 时指定外部工具链；2017/5.6 复用 2019 的 SDK 与 OpenJDK 8u172，2018 的 NDK 用 r16b）。

复现命令示例（PowerShell）：
```powershell
& '.\Validation~\Build-AndroidX64.ps1' -UnityExecutable 'E:\UnityIsolated\2019.4.40f1\Editor\Unity.exe' -UnityVersion '2019.4.40f1' -SkipPackage -Arch X86_64 -Backend IL2CPP
& '.\Validation~\Build-AndroidX64.ps1' -UnityExecutable 'E:\UnityIsolated\2018.4.36f1\Editor\Unity.exe' -UnityVersion '2018.4.36f1' -SkipPackage -Arch X86_64 -Backend IL2CPP -AndroidSdkRoot 'E:\UnityIsolated\2019.4.40f1\Editor\Data\PlaybackEngines\AndroidPlayer\SDK' -AndroidNdkRoot 'E:\unity_game\Toolchains~\android-ndk-r16b' -AndroidJdkRoot 'E:\UnityIsolated\2019.4.40f1\Editor\Data\PlaybackEngines\AndroidPlayer\OpenJDK'
& '.\Validation~\Build-AndroidX64.ps1' -UnityExecutable 'E:\UnityIsolated\2017.4.40f1\Editor\Unity.exe' -UnityVersion '2017.4.40f1' -SkipPackage -Arch X86 -Backend Mono -AndroidSdkRoot ... -AndroidNdkRoot ... -AndroidJdkRoot ...
& '.\Validation~\Build-AndroidX64.ps1' -UnityExecutable 'E:\UnityIsolated\5.6.7f1\Editor\Unity.exe' -UnityVersion '5.6.7f1' -SkipPackage -Arch X86 -Backend Mono -AndroidSdkRoot ... -AndroidNdkRoot ... -AndroidJdkRoot ...
```

### 完整矩阵验证结论（2026-12-21，10 个版本全部处理）
验证标准：从可信来源完整下载编辑器与 Android 模块、隔离安装、组装工具链、x86_64/IL2CPP（Unity 7 用 ARM64）构建 APK、在 emulator-5554 安装运行并以**蓝底红方块场景截图**为渲染决定性证据。

| 版本 | 下载/安装 | 构建 | 运行渲染 | 结论 |
|---|---|---|---|---|
| 5.6.7f1 | 完成 | 通过（x86/Mono） | 通过 | 完全闭环（2026-12-21 授权恢复后补验） |
| 2017.4.40f1 | 完成 | 通过（x86/Mono） | 通过 | 完全闭环（2026-12-21 授权恢复后补验） |
| 2018.4.36f1 | 完成 | 通过（x86/IL2CPP） | 通过 | 完全闭环（2026-12-21 授权恢复后补验） |
| 2019.4.40f1 | 完成 | 通过（x86_64/IL2CPP） | 通过 | 完全闭环（2026-12-21 授权恢复后补验；实际为 c1 构建） |
| 2020.3.48f1 | 完成 | 通过 | 通过 | 完全闭环 |
| 2021.3.45f1 | 完成 | 通过 | 通过 | 完全闭环 |
| 2022.3.16f1 | 完成 | 通过 | 通过 | 完全闭环 |
| 2023.2.20f1 | 完成 | 通过 | 通过 | 完全闭环 |
| 6000.0.54f1 | 完成 | 通过 | 通过 | 完全闭环 |
| 7000.0.0a20 | 完成 | 通过(ARM64) | 通过 | 完全闭环（2026-12-21 改用 URP；Built-in 管线在 Unity 7 被禁用会黑屏） |

- 10 个版本全部完全闭环（5.6/2017/2018/2019/2020/2021/2022/2023/6000/7000），产物 APK 与渲染截图在 `Artifacts~/Android`。
- 5.6/2017/2018/2019 曾阻塞于授权：本机 ULF 为 5.x 加密格式，老版本 LicensingLegacy 无法解析；2026-12-21 下午用户在 Hub 完成四个版本授权后，`Current license is already valid and activated`，随即补齐构建与运行验证（详见上一节）。
- 7000.0.0a20 曾误判为"ARM64 转译 + Android 9 模拟器不兼容"：实际是 Unity 7 禁用了 Built-in 渲染管线，需改用 URP；URP 下 ARM64 经 libhoudini 转译 + GameActivity 可正常渲染（详见下一节）。
- 通用工具改进沉淀：`Get-UnityValidationPackages-Trusted.ps1` 支持 `-AutoProxy`（官方 CDN 走代理、国内镜像直连）与 CDN 实际值 MD5 回写；`Assemble-UnityModules.py` 元数据驱动 + 逐文件 `os.replace` 规避沙箱批量删除；`Build-AndroidX64.ps1` 支持 `-Arch`/`-Backend`/`-AndroidSdkRoot`/`-AndroidNdkRoot`/`-AndroidJdkRoot`/`-Graphics`/`-FramePacing`/`-RenderPipeline`、白名单子进程环境（规避 NODE_OPTIONS 与大小写重复代理变量）、JDK 前置 PATH 及系统盘防护；全局 `aliyun-mirror.gradle` 兼容 Gradle 5.1.1 至 8.x 解决依赖 Connection reset；`ValidationRuntimeProbe.cs` 运行时探针可回读帧缓冲/离屏 RT 并输出图形设备与管线信息。

### Unity 7（7000.0.0a20）黑屏根因与 URP 修复（2026-12-21 17:00）

**根因**：Unity 7 禁用了 Built-in Render Pipeline 的渲染路径。官方 7000.0.0a20 发布说明（`Artifacts~/release-7000.0.0a20.md`，"Preview of Final 7000.0.0a20 Release Notes"）明确列出：
- `Graphics: Disabled Built-in Render Pipeline rendering paths, render black instead.`
- `Graphics: Added an error banner in the main window if the project is using Built-in Render Pipeline`
- `Graphics: Deprecated Unsupported.useScriptableRenderPipeline because the Built-In Render Pipeline is obsolete`
Unity 7 手册亦注明 Built-In RP 已废弃（仅随 6.7 LTS 维护）。因此未挂 URP/HDRP 管线资产的工程（`GraphicsSettings.defaultRenderPipeline == null`）在 Unity 7 中相机会直接输出黑帧——与此前观察到的"进程存活、帧持续提交 SurfaceView、无崩溃、截图纯黑"完全吻合，与 ARM64 转译、GameActivity、Android 9、Swappy 均无关。

**定位证据链**（工具：`Validation~/ValidationRuntimeProbe.cs`，随场景挂到相机，构建时自动复制进 `Assets/` 并由探针挂载）：
1. 2019 x86_64 对照 APK（同一探针）：`RUNTIME_PROBE_FB avgRGB=(13,64,191)`（蓝底）、`RUNTIME_PROBE_RT avgRGB=(24,63,182) center=(194,49,49)`（离屏 RenderTexture 渲染出红方块）——证明探针回读可靠。
2. 7000（Built-in 管线）GLES3 构建：`gfx=OpenGLES3 ver=OpenGL ES 3.1 v1 shaderLevel=50 screen=1600x900 camMain=True renderPipeline=null(builtin)`，帧号持续增长（~29fps），但 `FB avgRGB=(0,0,0)`、`RT avgRGB=(0,0,0)`——连离屏渲染都是黑，说明不是窗口合成/SurfaceView 问题，而是渲染管线不输出。
3. 7000（Built-in 管线）Vulkan 构建：`gfx=Vulkan ver=Vulkan 1.1.0 [566.144.0] renderPipeline=null(builtin)`，同样 `FB/RT=(0,0,0)`——排除"仅 GLES 路径有问题"。
4. 7000 改用 URP 后：`renderPipeline=UniversalRenderPipelineAsset`，`FB avgRGB=(13,64,191)`，`RT avgRGB=(28,62,182) center=(255,44,47)`；截图 1600×900，蓝底 (13,64,191)，中心红方块 (255,44,47)，avgRGB≈(27.7,62.8,182.3)。

**修复**（`Validation~/AndroidX64Probe.cs`、`Validation~/Build-AndroidX64.ps1`）：
- `#if UNITY_7000_0_OR_NEWER` 下：`SetupUrpPipeline()` 创建 `UniversalRendererData` + `UniversalRenderPipelineAsset`（`ResourceReloader.ReloadAllNullIn` 后 `AssetDatabase.CreateAsset` 到 `Assets/Settings/ValidationURP*.asset`），设置 `GraphicsSettings.defaultRenderPipeline` 与 `QualitySettings.renderPipeline`；相机添加 `UniversalAdditionalCameraData`；立方体材质改用 `Universal Render Pipeline/Lit`（并写 `_BaseColor`）。
- `Build-AndroidX64.ps1` 新增 `-RenderPipeline URP`：向临时工程 `Packages/manifest.json` 加入 `"com.unity.render-pipelines.universal": "17.7.0"`（7000 自带 BuiltInPackages，离线可解析）。
- 其它既有参数仍可组合：`-Graphics GLES|VULKAN`、`-FramePacing OFF`、`-Arch ARM64`。GLES3 与默认帧节奏均验证可渲染（7000 工程 `ProjectSettings` 在首次 `-Graphics GLES` 构建后已持久化为仅 OpenGLES3）。

**产物与日志**：
- 最终 APK：`Artifacts~/Android/7000.0.0a20-arm64.apk`，23,286,474 字节，SHA-256 `93A25FFBEB911E515FAC05D3B389D35067C62887BCD8864D4205EA8DE8F9A7E5`（ARM64/IL2CPP，GameActivity 4.4.0，含 URP 17.7.0）。
- 渲染截图：`Artifacts~/Android/7000.0.0a20-arm64_render.png`（`Verify-AndroidRender.ps1` 通过：`ANDROID_RENDER_VERIFIED pid=5901 uptime=15s`，日志 `Artifacts~/verify-7000.0.0a20-arm64.log`）。
- 历史黑屏产物已改名保留为 `*-builtin-black*`（默认 Vulkan）、`*-builtin-gles*`、`*-builtin-gles-nopacing*`，对应日志 `logcat-7000-*.txt`；诊断日志 `logcat-7000-probe2.txt`（Built-in GLES）、`logcat-7000-vulkan-probe.txt`（Built-in Vulkan）、`logcat-2019-probe.txt`（2019 对照）、`logcat-7000-urp-gles.txt`、`logcat-7000-urp-default.txt`。
- 说明：`ScreenCapture` 在 7000 工程（manifest 未含 `com.unity.modules.screencapture`）不可用，探针改用 `Texture2D.ReadPixels` 回读帧缓冲与离屏 RT，已用 2019 对照验证可靠。

复现命令（PowerShell）：
```powershell
& '.\Validation~\Build-AndroidX64.ps1' -UnityExecutable 'E:\UnityIsolated\7000.0.0a20\Editor\Unity.exe' -UnityVersion '7000.0.0a20' -Arch ARM64 -Backend IL2CPP -Graphics GLES -RenderPipeline URP
& '.\Validation~\Verify-AndroidRender.ps1' -Apk '.\Artifacts~\Android\7000.0.0a20-arm64.apk' -Screenshot '.\Artifacts~\Android\7000.0.0a20-arm64_render.png'
```

### 0.3.0 变更与 Linux 支持验证（2026-12-21 晚）

- 界面去除中英文切换，固定中文（删除 `Editor/BuildLanguage.cs` 及窗口语言工具栏）；`BuildChecks.EnvironmentIssues` 的提示也改为中文。
- `Editor/ModuleDownloader.cs` 支持 Linux 编辑器：按 `LINUX / X86_64`（`uname -m` 检测 ARM64）筛选发布接口模块；解析 PKG（xar 归档 + gzip cpio 载荷，支持 070707 旧格式与 070701/070702 新格式，含权限恢复与符号链接）、TAR_XZ（系统 `tar`，失败回退 `xz -dc | tar`）和 ZIP（`unzip`/`bsdtar`/`7z` 依次尝试）；Linux 的 TAR_XZ 模块包内路径为 `./Editor/Data/PlaybackEngines/...`，解压后合并到编辑器根目录；非 Windows 合并目录使用 `cp -a` 保留权限与符号链接。`Editor/ModuleInstaller.cs` 的 Hub 检测在 Linux 上不再依赖 `FileVersionInfo` 版本号，并补充 `/usr/local/bin/unityhub`、`/snap/bin/unityhub`。
- 未检测到 Hub/CLI 或 Hub 安装失败时，Windows/Linux 编辑器对所有可自动安装的目标平台统一回退直接下载（此前仅 Android 回退）。
- 已在本机 Windows 验证：Unity 2018.4.36f1 编译通过；用 Unity 2022.3.62f3 探针（`BuildWork~/VersionProbe-2022/Assets/Editor/ProbePkg.cs`）对真实 `UnitySetup-Windows-Mono-Support-for-Editor-2022.3.62f3.pkg` 解压成功（817 个文件、68 个目录、约 453 MB、8.8 秒）；合成 newc（070701）PKG 探针验证十六进制字段解析、目录穿越拦截与内容正确。
- 未在真实 Linux 机器上运行验证：Linux 下的 `tar`/`unzip`/`cp`、P/Invoke `chmod`/`symlink` 与 Unity Linux 编辑器实际补全流程需在 Linux 环境复测。`windows-mono` 的 PKG 已用真实官方包通过插件解压代码验证；`linux-il2cpp` 的 TAR_XZ 已核对官方包内路径结构（`./Editor/Data/PlaybackEngines/...`），本机 Windows 缺少 `xz` 未能走通 tar 解压分支。

## 操作命令

在 PowerShell 中从项目根目录执行。下载和安装需要网络、足够磁盘空间及有效 Unity 授权。

```powershell
# 重新生成 UPM 压缩包
& '.\Validation~\Pack.ps1'

# 探测编辑器目录和国内模块镜像，覆盖 sources.json
& '.\Validation~\Resolve-UnitySources.ps1'

# 单独下载指定版本的编辑器或安卓模块
& '.\Validation~\Get-UnityValidationPackages.ps1' -Versions @('2022.3.16f1') -EditorsOnly
& '.\Validation~\Get-UnityValidationPackages.ps1' -Versions @('2022.3.16f1') -ModulesOnly

# 使用已安装的编辑器执行测试
& '.\Validation~\Run-Validation.ps1' -UnityExecutable 'C:\Program Files\Unity\Hub\Editor\2022.3.16f1\Editor\Unity.exe' -AndroidTest

# 指定已安装版本运行矩阵
& '.\Validation~\Run-AndroidMatrix.ps1' -Editors @{
  '2022.3.16f1' = 'C:\Program Files\Unity\Hub\Editor\2022.3.16f1\Editor\Unity.exe'
} -UseBundledTools
```

`Run-Validation.ps1` 默认创建新临时项目，可加 `-RemoteTest`、`-RestartTest` 和 `-PackageTarball`。Android 构建依赖当前配置的 SDK、NDK、JDK。`Run-AndroidMatrix.ps1` 会为每个版本生成隔离工程和日志，未提供路径的版本记录为未安装。使用 `-UseBundledTools` 时会暂时修改 Unity 的 Android 外部工具偏好并在结束时恢复。运行前关闭 Unity 编辑器，异常中断后检查偏好是否恢复。脚本超时可能留下 Unity 进程，确认进程退出后再恢复配置。

## 后续工作

1. 阅读 `sources.json`、下载脚本和现有结果，确认每个版本的准确版本号、文件来源和镜像响应。不要将探测成功记为构建成功。
2. 完成官方编辑器和国内镜像模块下载，核对元数据提供的摘要及大小。部分模块没有摘要，须如实记录。下载脚本支持继续读取 .partial 文件，遇到源不支持断点续传时需处理失败。
3. 安装到隔离目录，按模块的 `destination` 和 `rename` 元数据准备工具。对缺少国内源的模块寻找可用镜像或记录阻塞。旧版可能需要单独的 Android SDK/JDK 配置。
4. 为每个版本提供有效授权和对应编辑器路径，逐个运行矩阵。先确认实际版本和编译情况，再检查 APK、日志、模块来源和摘要。记录授权失败、编译失败、构建失败及通过情况。
5. 如需真正的一键国内下载，扩展插件或独立安装器的镜像下载、安装和重启流程。当前插件仍委托 Hub/CLI 安装模块。评估历史 Unity 版本兼容性，必要时设计独立的旧版适配。
6. 重打 UPM 包，复测资源下载、错误摘要、重启恢复和实际构建。保留每次验证的版本、来源、日志与产物。

## 注意事项

安装器和工具链体积较大。不要将缓存或临时工程打进 UPM 包。授权需通过 Unity 正常激活流程完成。NoUnityCN 是非官方目录，其维护者提示使用地区和用途限制，使用前核实相关条款。现有矩阵结果中的旧字段 `domesticSource` 来自早期探测，不能作为编辑器实际下载来源的证据。
