param(
    [Parameter(Mandatory=$true)][string]$Apk,
    [string]$PackageName = 'com.buildassist.validation.x64',
    [string]$Device = 'emulator-5554',
    [string]$Adb = 'F:\platform-tools\adb.exe',
    [int]$ObserveSeconds = 20,
    [string]$Screenshot = ''
)
$ErrorActionPreference = 'Stop'
if (!(Test-Path -LiteralPath $Apk)) { throw "APK not found: $Apk" }
if (!(Test-Path -LiteralPath $Adb)) { throw "adb not found: $Adb" }

function Invoke-Adb([string[]]$Arguments) {
    & $Adb -s $Device @Arguments 2>&1
}

Write-Output "=== aapt arch / package info ==="
$aapt = Get-ChildItem 'C:\Users\Administrator\AppData\Local\Android\Sdk\build-tools' -Filter 'aapt.exe' -Recurse -ErrorAction SilentlyContinue |
    Sort-Object FullName -Descending | Select-Object -First 1
if ($aapt) {
    $badging = & $aapt.FullName dump badging $Apk 2>&1
    $badging | Select-String 'package:|native-code|sdkVersion:|targetSdkVersion:'
}

Write-Output "=== uninstall previous (if any) ==="
Invoke-Adb @('uninstall', $PackageName) | Out-Null

Write-Output "=== install APK ==="
$install = Invoke-Adb @('install', '-r', $Apk)
$install | ForEach-Object { Write-Output "  $_" }
if ($install -match 'Failure') { throw "APK install failed: $($install -join ' ')" }

Write-Output "=== clear logcat and launch ==="
Invoke-Adb @('logcat', '-c') | Out-Null
Invoke-Adb @('shell', 'monkey', '-p', $PackageName, '-c', 'android.intent.category.LAUNCHER', '1') | Out-Null

Write-Output "=== observing for $ObserveSeconds seconds ==="
Start-Sleep -Seconds $ObserveSeconds
$appPid = (Invoke-Adb @('shell', 'pidof', $PackageName)) -join ''
$appPid = $appPid.Trim()
if ([string]::IsNullOrEmpty($appPid)) { throw "Process not alive after ${ObserveSeconds}s (app crashed on launch)." }
Write-Output "  PID: $appPid"

$crash = Invoke-Adb @('logcat', '-d', '-t', '500') |
    Select-String -Pattern 'Fatal signal|FATAL EXCEPTION|has died|Force finishing|SIGSEGV'
if ($crash) {
    Write-Output "=== crash detected ==="
    $crash | Select-Object -Last 10 | ForEach-Object { Write-Output "  $_" }
    throw "App crashed during observation."
}
Write-Output "=== foreground Activity ==="
Invoke-Adb @('shell', 'dumpsys', 'activity', 'activities') |
    Select-String 'mResumedActivity|topResumedActivity' | Select-Object -First 2

if ($Screenshot) {
    Invoke-Adb @('shell', 'screencap', '-p', '/sdcard/_ba_screen.png') | Out-Null
    Invoke-Adb @('pull', '/sdcard/_ba_screen.png', $Screenshot) | Out-Null
    Write-Output "=== screenshot: $Screenshot ==="
}
Write-Output "ANDROID_RUN_VERIFIED pid=$appPid uptime=${ObserveSeconds}s"
