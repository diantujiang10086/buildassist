param(
    [Parameter(Mandatory=$true)][string]$Version,
    [Parameter(Mandatory=$true)][string]$InstallerPath,
    [string]$InstallRoot = 'E:\UnityIsolated',
    [int]$TimeoutMinutes = 25
)
# Install a Unity support module (Android) silently into an existing isolated editor.
# Unity module installers are NSIS: /S silent, /D=<target editor dir> (last, unquoted).
$ErrorActionPreference = 'Stop'
$target = Join-Path $InstallRoot $Version
if (!(Test-Path (Join-Path $target 'Editor\Unity.exe'))) {
    throw "Base editor not found: $target"
}
if (!(Test-Path $InstallerPath)) { throw "Installer not found: $InstallerPath" }
Write-Output ("Installing module {0} -> {1}" -f $Version, $target)
Write-Output ("Installer size: {0} bytes" -f (Get-Item $InstallerPath).Length)

$psi = [Diagnostics.ProcessStartInfo]::new()
$psi.FileName = $InstallerPath
$psi.Arguments = "/S /D=$target"
$psi.UseShellExecute = $false
$psi.CreateNoWindow = $true
$proc = [Diagnostics.Process]::Start($psi)
if (!$proc.WaitForExit($TimeoutMinutes * 60 * 1000)) {
    Write-Warning "Installer did not exit within $TimeoutMinutes min; killing."
    try { $proc.Kill($true) } catch {}
    throw "Module install timeout for $Version"
}
Write-Output ("Installer exit code: {0}" -f $proc.ExitCode)

$ap = Join-Path $target 'Editor\Data\PlaybackEngines\AndroidPlayer'
Write-Output ("ANDROID_PLAYER_PRESENT {0}" -f (Test-Path $ap))
if (Test-Path $ap) {
    foreach ($d in 'SDK','NDK','OpenJDK') {
        Write-Output ("  {0}: {1}" -f $d, (Test-Path (Join-Path $ap $d)))
    }
}
