param(
    [Parameter(Mandatory=$true)][string[]]$Versions,
    [switch]$EditorsOnly,
    [switch]$ModulesOnly,
    [string]$PlanPath = 'Artifacts~/AndroidMatrix/sources.json',
    [switch]$UseProxy,
    [switch]$AutoProxy,
    [string]$ProxyAddress = 'http://127.0.0.1:7890'
)
# 信任 CDN 实际值版本：官方 CDN 安装包在 2025-10 被替换，API 摘要过期。
# 本脚本以 CDN 返回的 Content-Range 总长为权威大小，下载后计算实际 MD5，
# 并把 actualBytes / actualIntegrity / actualEtag / verifiedAt 回写清单。
# 来源主机白名单仍然强制校验，确保包来自官方 CDN 或指定国内镜像。
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$planPathAbs=Join-Path $root $PlanPath
$plan=Get-Content $planPathAbs -Raw | ConvertFrom-Json
$cache=Join-Path $root 'EditorCache~/packages'
New-Item -ItemType Directory -Force $cache | Out-Null
function New-ProxiedClient([string]$address) {
    $handler=[Net.Http.HttpClientHandler]::new()
    $handler.Proxy=[Net.WebProxy]::new($address)
    $handler.UseProxy=$true
    $c=[Net.Http.HttpClient]::new($handler)
    $c.Timeout=[Threading.Timeout]::InfiniteTimeSpan
    return $c
}
$client=[Net.Http.HttpClient]::new()
$client.Timeout=[Threading.Timeout]::InfiniteTimeSpan
$proxyClient=$null
if($UseProxy) {
    $client.Dispose()
    $client=New-ProxiedClient $ProxyAddress
    Write-Output "Using proxy (all hosts): $ProxyAddress"
} elseif($AutoProxy) {
    # Official CDN needs proxy (China IP redirected to missing unitychina.cn files);
    # domestic mirrors go direct for stability.
    $proxyClient=New-ProxiedClient $ProxyAddress
    Write-Output "AutoProxy: download.unity3d.com via $ProxyAddress, mirrors direct"
}

$script:updates=@()

function Get-Md5Base64([string]$file) {
    $digest=[Security.Cryptography.MD5]::Create()
    $stream=[IO.File]::OpenRead($file)
    try { return [Convert]::ToBase64String($digest.ComputeHash($stream)) }
    finally { $stream.Dispose(); $digest.Dispose() }
}

function Receive-File([Uri]$uri, [string]$file, [bool]$editor) {
    $partial=$file+'.partial'
    $activeClient=if($proxyClient -and $uri.Host -eq 'download.unity3d.com') { $proxyClient } else { $client }
    $maxAttempts=12
    for($attempt=1; $attempt -le $maxAttempts; $attempt++) {
        $offset=if(Test-Path $partial) { (Get-Item $partial).Length } else { 0L }
        $request=[Net.Http.HttpRequestMessage]::new([Net.Http.HttpMethod]::Get,$uri)
        $request.Headers.Range=[Net.Http.Headers.RangeHeaderValue]::new($offset,$null)
        try {
            $response=$activeClient.SendAsync($request,[Net.Http.HttpCompletionOption]::ResponseHeadersRead).GetAwaiter().GetResult()
            try {
                $response.EnsureSuccessStatusCode() | Out-Null
                if(!$editor -and $response.RequestMessage.RequestUri.Host -notin @('download.unitychina.cn','mirrors.cloud.tencent.com','download.unity3d.com')) {
                    throw 'Module redirected outside the selected mirrors or official CDN.'
                }
                $range=$response.Content.Headers.ContentRange
                if([int]$response.StatusCode -ne 206 -or !$range -or $range.From -ne $offset -or !$range.Length) {
                    throw 'Server did not honor the requested byte range.'
                }
                $total=[long]$range.Length
                $etag=if($response.Headers.ETag) { $response.Headers.ETag.ToString() } else { '' }
                $input=$response.Content.ReadAsStreamAsync().GetAwaiter().GetResult()
                $output=[IO.File]::Open($partial,[IO.FileMode]::Append,[IO.FileAccess]::Write,[IO.FileShare]::Read)
                try {
                    $buffer=New-Object byte[] 1048576
                    $nextLog=$offset+134217728
                    while($offset -lt $total) {
                        $cancel=[Threading.CancellationTokenSource]::new(90000)
                        try { $n=$input.ReadAsync($buffer,0,$buffer.Length,$cancel.Token).GetAwaiter().GetResult() }
                        finally { $cancel.Dispose() }
                        if($n -eq 0) { throw 'Download ended before the expected byte count.' }
                        $output.Write($buffer,0,$n)
                        $offset+=$n
                        if($offset -ge $nextLog) { $output.Flush(); Write-Output "$($uri.Host): $offset / $total"; $nextLog=$offset+134217728 }
                    }
                } finally { $output.Dispose(); $input.Dispose() }
                Move-Item -LiteralPath $partial -Destination $file -Force
                return @{ total=$total; etag=$etag }
            } finally { $response.Dispose() }
        } catch {
            if($attempt -eq $maxAttempts) { throw }
            $wait=[Math]::Min(30, $attempt * 10)
            Write-Warning "Attempt $attempt failed: $($_.Exception.Message). Retrying in ${wait}s."
            Start-Sleep -Seconds $wait
        } finally { $request.Dispose() }
    }
}

try {
    foreach($version in $Versions) {
        $row=$plan | Where-Object version -eq $version | Select-Object -First 1
        if(!$row -or !$row.editor) { throw "No metadata for version: $version" }
        if($EditorsOnly -and $ModulesOnly) { throw 'Choose either EditorsOnly or ModulesOnly.' }

        $items=@()
        if(!$ModulesOnly) { $items += @{ kind='editor'; url=$row.editor; sizeField='editorBytes'; integField='editorIntegrity' } }
        if(!$EditorsOnly) {
            foreach($m in $row.modules) {
                if($m.status -ne 'http-200') { Write-Warning "Skip $version $($m.id): source status $($m.status)"; continue }
                $items += @{ kind=$m.id; url=$m.source; sizeField='bytes'; integField='integrity'; module=$m }
            }
        }

        foreach($item in $items) {
            $uri=[Uri]$item.url
            if($item.kind -eq 'editor') {
                if($uri.Host -ne 'download.unity3d.com') { throw "Unexpected official editor host: $uri" }
            } elseif($uri.Host -notin @('download.unitychina.cn','mirrors.cloud.tencent.com','download.unity3d.com')) {
                throw "Unexpected module mirror or official CDN: $uri"
            }
            $hash=[Security.Cryptography.SHA256]::Create()
            try { $key=[Convert]::ToHexString($hash.ComputeHash([Text.Encoding]::UTF8.GetBytes($item.url))).Substring(0,16) }
            finally { $hash.Dispose() }
            $file=Join-Path $cache ($key+'-'+[IO.Path]::GetFileName($uri.AbsolutePath))

            $meta=$null
            if(!(Test-Path $file)) {
                Write-Output "Downloading $version $($item.kind): $uri"
                $meta=Receive-File $uri $file ($item.kind -eq 'editor')
            } else {
                Write-Output "Cached $version $($item.kind): $file"
            }

            $actualSize=(Get-Item $file).Length
            $actualHash='md5-'+(Get-Md5Base64 $file)
            $declaredSize=if($item.module) { $item.module.bytes } else { $row.editorBytes }
            $declaredInteg=if($item.module) { $item.module.integrity } else { $row.editorIntegrity }
            $sizeChanged=([long]$declaredSize -ne $actualSize)
            $integChanged=($declaredInteg -ne $actualHash)

            if($sizeChanged -or $integChanged) {
                Write-Output ("  CDN 实际值更新 {0} {1}: size {2} -> {3}, integrity {4} -> {5}" -f $version,$item.kind,$declaredSize,$actualSize,$declaredInteg,$actualHash)
                if($item.module) {
                    $item.module | Add-Member -NotePropertyName 'actualBytes' -NotePropertyValue $actualSize -Force
                    $item.module | Add-Member -NotePropertyName 'actualIntegrity' -NotePropertyValue $actualHash -Force
                    if($meta) { $item.module | Add-Member -NotePropertyName 'actualEtag' -NotePropertyValue $meta.etag -Force }
                } else {
                    $row | Add-Member -NotePropertyName 'actualEditorBytes' -NotePropertyValue $actualSize -Force
                    $row | Add-Member -NotePropertyName 'actualEditorIntegrity' -NotePropertyValue $actualHash -Force
                    if($meta) { $row | Add-Member -NotePropertyName 'actualEditorEtag' -NotePropertyValue $meta.etag -Force }
                }
                $script:updates+="$version $($item.kind)"
            }
            $row | Add-Member -NotePropertyName 'verifiedAt' -NotePropertyValue (Get-Date -Format o) -Force
            Write-Output ("Ready {0} ({1} bytes, {2})" -f $file,$actualSize,$actualHash)
        }
    }
    $plan | ConvertTo-Json -Depth 6 | Set-Content $planPathAbs -Encoding utf8
    Write-Output ("清单已回写: {0}" -f $planPathAbs)
    Write-Output ("更新条目: {0}" -f ($script:updates -join ', '))
} finally { $client.Dispose(); if($proxyClient) { $proxyClient.Dispose() } }
