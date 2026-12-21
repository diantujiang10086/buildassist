param(
    [Parameter(Mandatory = $true)][string]$UnityExecutable,
    [string]$TestProject = (Join-Path ([IO.Path]::GetTempPath()) ("BuildAssist-" + [Guid]::NewGuid().ToString("N"))),
    [string]$UnityVersion = "2022.3.16f1",
    [switch]$RemoteTest,
    [switch]$RestartTest,
    [switch]$AndroidTest,
    [string]$PackageTarball
)
$ErrorActionPreference = "Stop"
if (Test-Path $TestProject) { throw "TestProject must be a new directory." }
$packageRoot = Split-Path $PSScriptRoot -Parent
$project = [IO.Path]::GetFullPath($TestProject)
New-Item -ItemType Directory -Force "$project/Packages", "$project/Assets/Editor", "$project/ProjectSettings" | Out-Null
if ($PackageTarball) {
    & tar -xzf (Resolve-Path $PackageTarball).Path -C "$project/Packages"
    if ($LASTEXITCODE -ne 0) { throw 'Package extraction failed.' }
    Move-Item -LiteralPath "$project/Packages/package" -Destination "$project/Packages/com.buildassist.editor"
} else {
    New-Item -ItemType Directory -Force "$project/Packages/com.buildassist.editor/Editor" | Out-Null
    Copy-Item "$packageRoot/package.json" "$project/Packages/com.buildassist.editor/package.json"
    Copy-Item "$packageRoot/Editor/*" "$project/Packages/com.buildassist.editor/Editor"
}
Copy-Item "$PSScriptRoot/BuildAssistValidation.cs" "$project/Assets/Editor/BuildAssistValidation.cs"
[IO.File]::WriteAllText("$project/Packages/manifest.json", '{"dependencies":{"com.unity.modules.unitywebrequest":"1.0.0","com.unity.modules.jsonserialize":"1.0.0"}}')
[IO.File]::WriteAllText("$project/ProjectSettings/ProjectVersion.txt", "m_EditorVersion: $UnityVersion`n")
$log = "$project/unity.log"
$arguments = @("-batchmode","-nographics","-projectPath", "`"$project`"", "-logFile", "`"$log`"", "-executeMethod", "BuildAssistValidation.Run")
if ($RemoteTest) { $arguments += "-buildAssistRemoteTest" }
$p = Start-Process -FilePath $UnityExecutable -ArgumentList $arguments -WindowStyle Hidden -Wait -PassThru
if ($p.ExitCode -ne 0 -or !(Select-String -Path $log -Pattern "BUILDASSIST_VALIDATION_SUCCEEDED" -Quiet)) {
    throw "Validation failed. Inspect $log"
}
if ($RemoteTest -and !(Select-String -Path $log -Pattern "BUILDASSIST_REMOTE_VALIDATION_SUCCEEDED" -Quiet)) {
    throw "Remote validation failed. Inspect $log"
}
if ($RestartTest) {
    foreach ($method in @('QueueRestart', 'VerifyRestart')) {
        $restartLog = "$project/$method.log"
        $argsForRestart = @('-batchmode','-nographics','-projectPath', "`"$project`"", '-logFile', "`"$restartLog`"", '-executeMethod', "BuildAssistValidation.$method")
        $run = Start-Process -FilePath $UnityExecutable -ArgumentList $argsForRestart -WindowStyle Hidden -Wait -PassThru
        if ($run.ExitCode -ne 0) { throw "$method failed. Inspect $restartLog" }
    }
    if (!(Select-String -Path $restartLog -Pattern 'BUILDASSIST_RESTART_VALIDATION_SUCCEEDED' -Quiet)) {
        throw "Restart validation failed. Inspect $restartLog"
    }
}
if ($AndroidTest) {
    $androidLog = "$project/AndroidBuild.log"
    $androidArgs = @('-batchmode','-nographics','-quit','-buildTarget','Android','-projectPath', "`"$project`"", '-logFile', "`"$androidLog`"", '-executeMethod', 'BuildAssistValidation.AndroidRun')
    $android = Start-Process -FilePath $UnityExecutable -ArgumentList $androidArgs -WindowStyle Hidden -PassThru
    $android.WaitForExit()
    if ($android.ExitCode -ne 0 -or !(Select-String -Path $androidLog -Pattern 'BUILDASSIST_ANDROID_VALIDATION_SUCCEEDED' -Quiet)) {
        throw "Android validation failed. Inspect $androidLog"
    }
    $apk = "$project/Builds/Android/Game.apk"
    if (!(Test-Path -LiteralPath $apk)) { throw "APK missing: $apk" }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipFile]::OpenRead($apk)
    try {
        if (!$zip.GetEntry('AndroidManifest.xml') -or !$zip.GetEntry('classes.dex')) {
            throw "APK is missing expected Android entries."
        }
    } finally { $zip.Dispose() }
}
Write-Output "Validation succeeded. Project and log: $project"
