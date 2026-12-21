param(
    [Parameter(Mandatory=$true)][string]$Version,
    [Parameter(Mandatory=$true)][string]$InstallerPath,
    [string]$InstallRoot = 'E:\UnityIsolated',
    [int]$TimeoutMinutes = 30
)
# 静默安装 Unity 编辑器到隔离目录（不进入 Hub 管理，不写全局注册表）。
# UnitySetup64.exe 基于 NSIS，支持 /S 静默与 /D=<path> 指定目标目录。
# /D 必须是最后一个参数且路径不能加引号。
$ErrorActionPreference = 'Stop'

$target = Join-Path $InstallRoot $Version
if (Test-Path (Join-Path $target 'Editor\Unity.exe')) {
    Write-Output ("ALREADY_INSTALLED {0}" -f $target)
    exit 0
}
if (!(Test-Path $InstallerPath)) { throw "Installer not found: $InstallerPath" }

Write-Output ("Installing {0} -> {1}" -f $Version, $target)
New-Item -ItemType Directory -Force $InstallRoot | Out-Null

# NSIS: /S silent, /D=path (last, unquoted)
$psi = [Diagnostics.ProcessStartInfo]::new()
$psi.FileName = $InstallerPath
$psi.Arguments = "/S /D=$target"
$psi.UseShellExecute = $false
$psi.CreateNoWindow = $true
$proc = [Diagnostics.Process]::Start($psi)
if (!$proc.WaitForExit($TimeoutMinutes * 60 * 1000)) {
    Write-Warning "Installer did not exit within $TimeoutMinutes min; killing."
    try { $proc.Kill($true) } catch {}
    throw "Install timeout for $Version"
}
Write-Output ("Installer exit code: {0}" -f $proc.ExitCode)

$unityExe = Join-Path $target 'Editor\Unity.exe'
if (!(Test-Path $unityExe)) {
    throw "Editor executable missing after install: $unityExe"
}
$androidPlayer = Join-Path $target 'Editor\Data\PlaybackEngines\AndroidPlayer'
Write-Output ("ANDROID_PLAYER_PRESENT {0}" -f (Test-Path $androidPlayer))
Write-Output ("ISOLATED_INSTALLED {0}" -f $unityExe)
