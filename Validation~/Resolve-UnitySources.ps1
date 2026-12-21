param([string]$Output = (Join-Path (Split-Path $PSScriptRoot -Parent) 'Artifacts~/AndroidMatrix/sources.json'))
$ErrorActionPreference='Stop'
$versions=@('7000.0.0a20','6000.0.54f1','2023.2.20f1','2022.3.16f1',
    '2021.3.45f1','2020.3.48f1','2019.4.40f1','2018.4.36f1','2017.4.40f1','5.6.7f1')
$client=[Net.Http.HttpClient]::new()
$client.Timeout=[TimeSpan]::FromSeconds(25)

function Probe-Url([string]$url) {
    if (!$url) { return @{status='no-source'; finalHost=''} }
    try {
        $r=$client.SendAsync([Net.Http.HttpRequestMessage]::new([Net.Http.HttpMethod]::Head,$url)).GetAwaiter().GetResult()
        try { return @{status=('http-'+[int]$r.StatusCode); finalHost=$r.RequestMessage.RequestUri.Host} }
        finally { $r.Dispose() }
    } catch { return @{status='request-failed'; finalHost=''; detail=$_.Exception.Message} }
}

function Resolve-Module($module) {
    $source=''
    if ($module.url) {
        $uri=[Uri]$module.url
        if ($uri.Host -eq 'download.unity3d.com' -or $uri.Host -eq 'download.unitychina.cn') {
            $source='https://download.unitychina.cn'+$uri.PathAndQuery
        } elseif ($uri.Host -in @('dl.google.com','dl-ssl.google.com')) {
            $source='https://mirrors.cloud.tencent.com/AndroidSDK/'+[IO.Path]::GetFileName($uri.AbsolutePath)
        }
    }
    $probe=Probe-Url $source
    [pscustomobject]@{
        id=$module.id; original=$module.url; source=$source; status=$probe.status
        finalHost=$probe.finalHost; bytes=$module.downloadSize.value; integrity=$module.integrity
        destination=$module.destination; type=$module.type; rename=$module.extractedPathRename
    }
    foreach($child in $module.subModules) { if ($child) { Resolve-Module $child } }
}

function Get-EditorRelease([string]$version) {
    $firstResult=$null
    $catalogs=@(
        @{name='unity-official'; url='https://services.api.unity.com/unity/editor/release/v1/releases'},
        @{name='nounitycn'; url='https://www.nounitycn.top/api/releases'}
    )
    foreach($catalog in $catalogs) {
        try {
            $data=Invoke-RestMethod -Uri "$($catalog.url)?version=$version&limit=10" -TimeoutSec 45
            $release=$data.results | Where-Object version -eq $version | Select-Object -First 1
            $editor=$release.downloads | Where-Object { $_.platform -eq 'WINDOWS' -and $_.architecture -eq 'X86_64' } | Select-Object -First 1
            if(!$editor.url) { continue }
            $probe=Probe-Url $editor.url
            $result=@{release=$release; editor=$editor; probe=$probe; catalog=$catalog.name}
            if($probe.status -eq 'http-200' -or $probe.status -eq 'http-206') { return $result }
            if(!$firstResult) { $firstResult=$result }
        } catch { Write-Warning "$($catalog.name) catalog failed for ${version}: $($_.Exception.Message)" }
    }
    if($firstResult) { return $firstResult }
    throw "No editor metadata for $version"
}

try {
    $rows=foreach($version in $versions) {
        try {
            $resolved=Get-EditorRelease $version
            $editor=$resolved.editor
            if (!$editor) { [pscustomobject]@{version=$version; editorStatus='metadata-unavailable'; modules=@()}; continue }
            $probe=$resolved.probe
            $android=$editor.modules | Where-Object id -eq 'android' | Select-Object -First 1
            $modules=@()
            if ($android) { $modules=@(Resolve-Module $android) }
            [pscustomobject]@{
                version=$version; editor=$editor.url; editorStatus=$probe.status; editorFinalHost=$probe.finalHost
                editorCatalog=$resolved.catalog; editorFallbackCatalog='https://www.nounitycn.top/api/releases'
                editorBytes=$editor.downloadSize.value; editorIntegrity=$editor.integrity; modules=$modules
            }
        } catch { [pscustomobject]@{version=$version; editorStatus='request-failed'; detail=$_.Exception.Message; modules=@()} }
    }
    New-Item -ItemType Directory -Force (Split-Path $Output -Parent) | Out-Null
    $rows | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath $Output -Encoding utf8
    $rows | Select-Object version,editorStatus,@{n='modules';e={$_.modules.Count}},@{n='unavailable';e={@($_.modules | Where-Object status -ne 'http-200').Count}} | Format-Table
} finally { $client.Dispose() }
