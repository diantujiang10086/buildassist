param(
    [hashtable]$Editors = @{
        '2019.4.40f1'='C:\Program Files\Unity\Hub\Editor\2019.4.40f1c1\Editor\Unity.exe'
        '2022.3.16f1'='C:\Program Files\Unity\Hub\Editor\2022.3.16f1\Editor\Unity.exe'
    },
    [switch]$UseBundledTools
)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$out=Join-Path $root 'Artifacts~/AndroidMatrix'
$sources=Get-Content (Join-Path $out 'sources.json') -Raw | ConvertFrom-Json
$run=Join-Path $out ('run-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
New-Item -ItemType Directory -Force $run | Out-Null
$results=@()
foreach($source in $sources) {
    $version=$source.version
    $row=[ordered]@{ version=$version; editor=''; status='not-installed'; editorCatalog=$source.editorCatalog; editorSource=$source.editor; moduleSources=@($source.modules | ForEach-Object { $_.source }); log=''; detail='' }
    if (!$Editors.ContainsKey($version) -or !(Test-Path -LiteralPath $Editors[$version])) {
        if ($source.editorStatus -ne 'http-200') { $row.status='editor-source-unavailable' }
        elseif (@($source.modules | Where-Object status -ne 'http-200').Count -gt 0) { $row.detail='Domestic module source unavailable for one or more modules.' }
        $results += [pscustomobject]$row
        $results | ConvertTo-Json -Depth 5 | Set-Content "$run/results.json" -Encoding utf8
        continue
    }
    if (Get-Process Unity -ErrorAction SilentlyContinue) { throw 'Close Unity editors before running the matrix.' }
    $project=Join-Path $run $version
    New-Item -ItemType Directory -Force "$project/Assets/Editor","$project/ProjectSettings","$project/Packages" | Out-Null
    if ($version -match '^(5\.|2017\.)') {
        New-Item -ItemType Directory -Force "$project/Assets/BuildAssist" | Out-Null
        Copy-Item (Join-Path $root 'Editor') "$project/Assets/BuildAssist/Editor" -Recurse
    } else {
        New-Item -ItemType Directory -Force "$project/Packages/com.buildassist.editor" | Out-Null
        Copy-Item (Join-Path $root 'Editor') "$project/Packages/com.buildassist.editor/Editor" -Recurse
        Copy-Item (Join-Path $root 'package.json') "$project/Packages/com.buildassist.editor/package.json"
    }
    Copy-Item (Join-Path $PSScriptRoot 'AndroidMatrixProbe.cs') "$project/Assets/Editor/AndroidMatrixProbe.cs"
    [IO.File]::WriteAllText("$project/ProjectSettings/ProjectVersion.txt", "m_EditorVersion: $version`n")
    [IO.File]::WriteAllText("$project/Packages/manifest.json", '{"dependencies":{"com.unity.modules.unitywebrequest":"1.0.0","com.unity.modules.jsonserialize":"1.0.0"}}')
    [IO.File]::WriteAllText("$project/BuildAssist.resources.json", '{"resources":[{"url":"https://unity.cn/robots.txt","assetPath":"Assets/domestic-source.txt","sha256":"c2713b1161412c0b5b00ce5244b1ad503b0383c77093344f0f7142095dfbc904"}]}')
    $log="$project/Unity.log"
    $row.editor=$Editors[$version]
    $row.log=$log
    $reg=$null
    $backup=@{}
    try {
        if ($UseBundledTools) {
            $reg=[Microsoft.Win32.Registry]::CurrentUser.OpenSubKey('Software\Unity Technologies\Unity Editor 5.x',$true)
            if (!$reg) { throw 'Unity preferences registry key is missing.' }
            foreach($name in $reg.GetValueNames() | Where-Object { $_ -match '^(AndroidSdkRoot|AndroidNdkRoot|Jdk[0-9]*Path)' }) {
                $backup[$name]=@{ value=$reg.GetValue($name); kind=$reg.GetValueKind($name) }
            }
        }
        $argsList=@('-batchmode','-nographics','-buildTarget','Android','-projectPath', "`"$project`"", '-logFile', "`"$log`"", '-executeMethod','AndroidMatrixProbe.Run')
        if ($UseBundledTools) { $argsList += '-matrixBundledTools' }
        $proc=Start-Process -FilePath $Editors[$version] -ArgumentList $argsList -WindowStyle Hidden -PassThru
        if (!$proc.WaitForExit(1200000)) { throw 'Unity build exceeded 20 minutes; process remains running. Restore preferences after it exits.' }
        $content=if(Test-Path $log) { Get-Content $log -Raw } else { '' }
        if ($proc.ExitCode -eq 0 -and $content -match 'MATRIX_SUCCESS') { $row.status='passed' }
        elseif ($content -match 'error CS[0-9]+') { $row.status='compile-failed'; $row.detail=([regex]::Match($content,'[^\r\n]*error CS[0-9]+[^\r\n]*')).Value }
        else { $row.status='build-or-environment-failed'; $row.detail='See Unity.log' }
    } catch { $row.status='runner-failed'; $row.detail=$_.Exception.Message }
    finally {
        if ($reg) {
            foreach($name in $reg.GetValueNames() | Where-Object { $_ -match '^(AndroidSdkRoot|AndroidNdkRoot|Jdk[0-9]*Path)' }) {
                if (!$backup.ContainsKey($name)) { $reg.DeleteValue($name,$false) }
            }
            foreach($name in $backup.Keys) { $reg.SetValue($name,$backup[$name].value,$backup[$name].kind) }
            $reg.Dispose()
        }
    }
    $results += [pscustomobject]$row
    $results | ConvertTo-Json -Depth 4 | Set-Content "$run/results.json" -Encoding utf8
}
$results | ConvertTo-Json -Depth 4 | Set-Content "$run/results.json" -Encoding utf8
$results | Format-Table version,status,detail -AutoSize
Write-Output "Results: $run"
