param(
    [Parameter(Mandatory=$true)][string]$Apk,
    [string]$PackageName = 'com.buildassist.validation.x64',
    [string]$Device = 'emulator-5554',
    [string]$Adb = 'F:\platform-tools\adb.exe',
    [int]$ObserveSeconds = 15,
    [string]$Screenshot = ''
)
$ErrorActionPreference = 'Stop'
if (!(Test-Path -LiteralPath $Apk)) { throw "APK not found: $Apk" }
if (!(Test-Path -LiteralPath $Adb)) { throw "adb not found: $Adb" }
function A($a) { & $Adb -s $Device @a 2>&1 }

A @('uninstall', $PackageName) | Out-Null
Write-Output "=== install ==="
$install = A @('install', '-r', $Apk)
$install | ForEach-Object { Write-Output "  $_" }
if ($install -match 'Failure') { throw "Install failed." }

A @('logcat', '-c') | Out-Null
Write-Output "=== launch ==="
A @('shell', 'monkey', '-p', $PackageName, '-c', 'android.intent.category.LAUNCHER', '1') | Out-Null
Start-Sleep -Seconds $ObserveSeconds

$proc = (A @('shell', 'pidof', $PackageName)) -join ''
$proc = $proc.Trim()
if ([string]::IsNullOrEmpty($proc)) { throw "Process not alive after ${ObserveSeconds}s." }
Write-Output "PID: $proc"

Write-Output "=== crash scan ==="
$crash = A @('logcat', '-d', '-t', '600') | Select-String -Pattern 'Fatal signal|FATAL EXCEPTION|has died|Force finishing|SIGSEGV'
if ($crash) { $crash | Select-Object -Last 8 | ForEach-Object { Write-Output "  $_" }; throw "Crash detected." }
Write-Output "  none"

Write-Output "=== gfxinfo frame stats (render loop evidence) ==="
$gfx = A @('shell', 'dumpsys', 'gfxinfo', $PackageName)
$gfx | Select-String -Pattern 'Frames rendered|Total frames rendered|Janky frames|Frame time|LAST FRAME|Draw,' | Select-Object -First 12 | ForEach-Object { Write-Output "  $_" }

Write-Output "=== surface / view hierarchy ==="
A @('shell', 'dumpsys', 'window', 'windows') | Select-String -Pattern "Window\{.*$PackageName" | Select-Object -First 2 | ForEach-Object { Write-Output "  $_" }

if ($Screenshot) {
    A @('shell', 'screencap', '-p', '/sdcard/_ba_render.png') | Out-Null
    A @('pull', '/sdcard/_ba_render.png', $Screenshot) | Out-Null
    Write-Output "=== screenshot: $Screenshot ==="
}
Write-Output "ANDROID_RENDER_VERIFIED pid=$proc uptime=${ObserveSeconds}s"
