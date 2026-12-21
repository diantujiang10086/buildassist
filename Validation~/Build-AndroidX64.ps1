param(
    [string]$UnityExecutable = 'C:\Program Files\Unity\Hub\Editor\2022.3.16f1\Editor\Unity.exe',
    [string]$UnityVersion = '2022.3.16f1',
    [string]$Project = (Join-Path (Split-Path $PSScriptRoot -Parent) ("BuildWork~/BuildAssistX64-" + [Guid]::NewGuid().ToString("N"))),
    [int]$TimeoutMinutes = 30,
    [ValidateSet('X86_64','ARM64','X86')][string]$Arch = 'X86_64',
    [ValidateSet('IL2CPP','Mono')][string]$Backend = 'IL2CPP',
    # Old editors (pre-2020.2) cannot compile the BuildAssist package
    # (UnityWebRequest.result / BuildReport APIs); use the standalone probe path.
    [switch]$SkipPackage,
    # Optional external Android toolchain roots for legacy editors (pre-2019) that do not bundle
    # SDK/NDK/JDK inside PlaybackEngines/AndroidPlayer. When empty, the probe falls back to bundled paths.
    [string]$AndroidSdkRoot = '',
    [string]$AndroidNdkRoot = '',
    [string]$AndroidJdkRoot = '',
    # 可选图形 API：GLES（仅 OpenGLES3）| VULKAN（仅 Vulkan）| 留空保持编辑器默认
    [ValidateSet('','GLES','VULKAN')][string]$Graphics = '',
    # 可选帧节奏：OFF 关闭 Optimized Frame Pacing（Swappy）| 留空保持编辑器默认
    [ValidateSet('','OFF')][string]$FramePacing = '',
    # 可选渲染管线：URP 向工程 manifest 加入 com.unity.render-pipelines.universal（Unity 7 禁用 Built-in 管线必需）
    [ValidateSet('','URP')][string]$RenderPipeline = ''
)
$ErrorActionPreference = 'Stop'
# 注意：宿主/自动化环境会注入大小写重复的代理变量（HTTP_PROXY 与 http_proxy 并存）以及
# NODE_OPTIONS=--require。旧版 Unity（5.6/2017/2018）的 Mono 复制环境变量时会因重复键抛
# "Key duplication when adding: http_proxy"，自带的 UnityPackageManager（旧 Node）会因
# NODE_OPTIONS 以退出码 9 退出。因此下面为 Unity 子进程构造一份干净的白名单环境块。
# 防护：临时构建工程不得落在系统盘（用户明确要求）
$systemDrive = $env:SystemDrive  # e.g. C:
$projectFull = [System.IO.Path]::GetFullPath($Project)
if ($projectFull.StartsWith($systemDrive + '\', [System.StringComparison]::OrdinalIgnoreCase)) {
    throw "Temporary build project must not be created on the system drive ($systemDrive). Project: $projectFull"
}
$root = Split-Path $PSScriptRoot -Parent
New-Item -ItemType Directory -Force "$Project/Assets/Editor","$Project/ProjectSettings","$Project/Packages" | Out-Null
if (!$SkipPackage) {
    New-Item -ItemType Directory -Force "$Project/Packages/com.buildassist.editor/Editor" | Out-Null
    Copy-Item "$root/package.json" "$Project/Packages/com.buildassist.editor/package.json"
    Copy-Item "$root/Editor/*" "$Project/Packages/com.buildassist.editor/Editor"
}
Copy-Item "$PSScriptRoot/AndroidX64Probe.cs" "$Project/Assets/Editor/AndroidX64Probe.cs"
# 运行时诊断探针（随场景打包，输出图形设备/帧缓冲回读/自身截图，用于排查黑屏）
Copy-Item "$PSScriptRoot/ValidationRuntimeProbe.cs" "$Project/Assets/ValidationRuntimeProbe.cs"
if ($RenderPipeline -eq 'URP') {
    [IO.File]::WriteAllText("$Project/Packages/manifest.json", '{"dependencies":{"com.unity.modules.unitywebrequest":"1.0.0","com.unity.modules.jsonserialize":"1.0.0","com.unity.render-pipelines.universal":"17.7.0"}}')
} else {
    [IO.File]::WriteAllText("$Project/Packages/manifest.json", '{"dependencies":{"com.unity.modules.unitywebrequest":"1.0.0","com.unity.modules.jsonserialize":"1.0.0"}}')
}
[IO.File]::WriteAllText("$Project/ProjectSettings/ProjectVersion.txt", "m_EditorVersion: $UnityVersion`n")
$log = "$Project/unity-x64.log"
# Pass the target architecture/backend to the probe via environment variables (inherited by child process).
$env:BUILD_ARCH = $Arch
$env:BUILD_BACKEND = $Backend
foreach ($toolPair in @(@('BUILD_ANDROID_SDK_ROOT', $AndroidSdkRoot), @('BUILD_ANDROID_NDK_ROOT', $AndroidNdkRoot), @('BUILD_ANDROID_JDK_ROOT', $AndroidJdkRoot))) {
    if (![string]::IsNullOrEmpty($toolPair[1])) { [Environment]::SetEnvironmentVariable($toolPair[0], $toolPair[1], 'Process') } else { [Environment]::SetEnvironmentVariable($toolPair[0], $null, 'Process') }
}
$args = @('-batchmode','-nographics','-quit','-buildTarget','Android','-projectPath',"`"$Project`"",'-logFile',"`"$log`"",'-executeMethod','AndroidX64Probe.Run')
Write-Output "Building $Arch/$Backend APK. Project: $Project"
# 为 Unity 子进程构造白名单环境块：不继承宿主注入的代理/NODE_OPTIONS/JAVA_HOME 等变量。
$psi = [System.Diagnostics.ProcessStartInfo]::new()
$psi.FileName = $UnityExecutable
$psi.Arguments = ($args -join ' ')
$psi.UseShellExecute = $false
$psi.CreateNoWindow = $true
$psi.WorkingDirectory = (Get-Location).Path
$psi.EnvironmentVariables.Clear()
$keepEnv = 'SystemRoot','windir','SystemDrive','TEMP','TMP','USERPROFILE','APPDATA','LOCALAPPDATA','ProgramData',
    'ProgramFiles','ProgramFiles(x86)','ProgramW6432','CommonProgramFiles','CommonProgramFiles(x86)','CommonProgramW6432',
    'PUBLIC','ComSpec','PATHEXT','HOMEDRIVE','HOMEPATH','USERNAME','USERDOMAIN','COMPUTERNAME',
    'PROCESSOR_ARCHITECTURE','PROCESSOR_IDENTIFIER','PROCESSOR_LEVEL','PROCESSOR_REVISION','NUMBER_OF_PROCESSORS','OS',
    'Path','PSModulePath','ALLUSERSPROFILE','SESSIONNAME','USERDOMAIN_ROAMINGPROFILE','LOGONSERVER','DriverData','OneDrive','HOME'
foreach ($envName in $keepEnv) {
    $envValue = [Environment]::GetEnvironmentVariable($envName, 'Process')
    if ($null -ne $envValue) { $psi.EnvironmentVariables[$envName] = $envValue }
}
$psi.EnvironmentVariables['BUILD_ARCH'] = $Arch
$psi.EnvironmentVariables['BUILD_BACKEND'] = $Backend
if (![string]::IsNullOrEmpty($Graphics)) { $psi.EnvironmentVariables['BUILD_GRAPHICS'] = $Graphics }
if (![string]::IsNullOrEmpty($FramePacing)) { $psi.EnvironmentVariables['BUILD_FRAME_PACING'] = $FramePacing }
if (![string]::IsNullOrEmpty($AndroidSdkRoot)) { $psi.EnvironmentVariables['BUILD_ANDROID_SDK_ROOT'] = $AndroidSdkRoot }
if (![string]::IsNullOrEmpty($AndroidNdkRoot)) { $psi.EnvironmentVariables['BUILD_ANDROID_NDK_ROOT'] = $AndroidNdkRoot }
if (![string]::IsNullOrEmpty($AndroidJdkRoot)) { $psi.EnvironmentVariables['BUILD_ANDROID_JDK_ROOT'] = $AndroidJdkRoot }
# 旧版 Android 工具脚本（如 sdk tools 的 avdmanager.bat）直接调用 PATH 中的 java；
# 宿主 PATH 可能指向 JDK 25，会让 5.6/2017 的 SDK 工具报 javax.xml.bind 缺失。把目标 JDK 放到 PATH 最前。
if (![string]::IsNullOrEmpty($AndroidJdkRoot)) {
    $psi.EnvironmentVariables['JAVA_HOME'] = $AndroidJdkRoot
    $jdkBin = Join-Path $AndroidJdkRoot 'bin'
    $psi.EnvironmentVariables['Path'] = "$jdkBin;$($psi.EnvironmentVariables['Path'])"
}
$p = [System.Diagnostics.Process]::Start($psi)
if (!$p.WaitForExit($TimeoutMinutes * 60000)) { throw "Unity build exceeded $TimeoutMinutes minutes; process remains running. Log: $log" }
if ($p.ExitCode -ne 0 -or !(Select-String -Path $log -Pattern 'ANDROID_X64_BUILD_SUCCEEDED' -Quiet)) {
    throw "$Arch/$Backend build failed. Inspect $log"
}
$apkName = switch ($Arch) { 'ARM64' { 'Game-arm64.apk' } 'X86' { 'Game-x86.apk' } default { 'Game-x86_64.apk' } }
$apk = Join-Path $Project "Builds/Android/$apkName"
if (!(Test-Path -LiteralPath $apk)) { throw "APK missing: $apk" }
Write-Output "APK: $apk"
Write-Output ("Size: {0} bytes" -f (Get-Item $apk).Length)
