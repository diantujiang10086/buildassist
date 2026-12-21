param([string]$OutputDirectory = (Join-Path (Split-Path $PSScriptRoot -Parent) 'Distribution~'))
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Split-Path $PSScriptRoot -Parent)).Path
$version = (Get-Content (Join-Path $root 'package.json') -Raw | ConvertFrom-Json).version
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Invalid package version.' }
New-Item -ItemType Directory -Force $OutputDirectory | Out-Null
$out = (Resolve-Path $OutputDirectory).Path
$stage = Join-Path $out ([Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force "$stage/package" | Out-Null
try {
    foreach ($name in @('package.json','package.json.meta','Editor','Editor.meta','README.md','README.md.meta','BuildAssist.resources.example.json','BuildAssist.resources.example.json.meta','Validation~')) {
        Copy-Item -LiteralPath (Join-Path $root $name) -Destination "$stage/package" -Recurse
    }
    $archive = Join-Path $out "com.buildassist.editor-$version.tgz"
    & tar -czf $archive -C $stage package
    if ($LASTEXITCODE -ne 0) { throw 'tar failed.' }
    Write-Output $archive
}
finally {
    if ((Split-Path $stage -Parent) -eq $out -and (Test-Path -LiteralPath $stage)) {
        Remove-Item -LiteralPath $stage -Recurse -Force
    }
}
