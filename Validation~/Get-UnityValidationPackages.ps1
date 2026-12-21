param([Parameter(Mandatory=$true)][string[]]$Versions, [switch]$EditorsOnly, [switch]$ModulesOnly)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$plan=Get-Content (Join-Path $root 'Artifacts~/AndroidMatrix/sources.json') -Raw | ConvertFrom-Json
$cache=Join-Path $root 'EditorCache~/packages'
New-Item -ItemType Directory -Force $cache | Out-Null
$client=[Net.Http.HttpClient]::new()
$client.Timeout=[Threading.Timeout]::InfiniteTimeSpan

function Receive-File([Uri]$uri, [string]$file, [long]$estimated, [bool]$editor) {
 $partial=$file+'.partial'
 for($attempt=1; $attempt -le 5; $attempt++) {
  $offset=if(Test-Path $partial) { (Get-Item $partial).Length } else { 0L }
  $request=[Net.Http.HttpRequestMessage]::new([Net.Http.HttpMethod]::Get,$uri)
  $request.Headers.Range=[Net.Http.Headers.RangeHeaderValue]::new($offset,$null)
  try {
   $response=$client.SendAsync($request,[Net.Http.HttpCompletionOption]::ResponseHeadersRead).GetAwaiter().GetResult()
   try {
    $response.EnsureSuccessStatusCode() | Out-Null
    if(!$editor -and $response.RequestMessage.RequestUri.Host -notin @('download.unitychina.cn','mirrors.cloud.tencent.com')) {
     throw 'Module redirected outside the selected domestic mirrors.'
    }
    $range=$response.Content.Headers.ContentRange
    if([int]$response.StatusCode -ne 206 -or !$range -or $range.From -ne $offset -or !$range.Length) {
     throw 'Server did not honor the requested byte range.'
    }
    $total=[long]$range.Length
    if([math]::Abs($total-$estimated) -gt 1048576) { throw "Unexpected download size: $total (expected $estimated)" }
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
   } finally { $response.Dispose() }
   Move-Item -LiteralPath $partial -Destination $file -Force
   return
  } catch {
   if($attempt -eq 5) { throw }
   Write-Warning "Attempt $attempt failed: $($_.Exception.Message). Retrying."
   Start-Sleep -Seconds 3
  } finally { $request.Dispose() }
 }
}
try {
 foreach($version in $Versions) {
  $row=$plan | Where-Object version -eq $version | Select-Object -First 1
  if(!$row -or !$row.editor) { throw "No official editor metadata: $version" }
  if($EditorsOnly -and $ModulesOnly) { throw 'Choose either EditorsOnly or ModulesOnly.' }
  $items=@()
  if(!$ModulesOnly) { $items += @{url=$row.editor; bytes=$row.editorBytes; integrity=$row.editorIntegrity; kind='editor'} }
  if(!$EditorsOnly) {
   $items += @($row.modules | ForEach-Object { @{url=$_.source; bytes=$_.bytes; integrity=$_.integrity; kind=$_.id} })
  }
  foreach($item in $items) {
   if(!$item.url -or !$item.bytes) { throw "Missing source or size for $version $($item.kind)" }
   $uri=[Uri]$item.url
   if($item.kind -eq 'editor') {
    if($uri.Host -ne 'download.unity3d.com') { throw "Unexpected official editor host: $uri" }
   } elseif($uri.Host -notin @('download.unitychina.cn','mirrors.cloud.tencent.com')) { throw "Unexpected module mirror: $uri" }
   $hash=[Security.Cryptography.SHA256]::Create()
   try { $key=[Convert]::ToHexString($hash.ComputeHash([Text.Encoding]::UTF8.GetBytes($item.url))).Substring(0,16) }
   finally { $hash.Dispose() }
   $file=Join-Path $cache ($key+'-'+[IO.Path]::GetFileName($uri.AbsolutePath))
   if(!(Test-Path $file)) {
    Write-Output "Downloading $version $($item.kind): $uri"
    Receive-File $uri $file ([long]$item.bytes) ($item.kind -eq 'editor')
   }
   if($item.integrity -match '^(md5|sha384)-(.+)$') {
    $algorithm=$Matches[1]; $expected=$Matches[2]
    $digest=if($algorithm -eq 'md5') { [Security.Cryptography.MD5]::Create() } else { [Security.Cryptography.SHA384]::Create() }
    $stream=[IO.File]::OpenRead($file)
    try { $actual=[Convert]::ToBase64String($digest.ComputeHash($stream)) }
    finally { $stream.Dispose(); $digest.Dispose() }
    if($actual -ne $expected) { throw "Integrity mismatch: $file" }
   }
   Write-Output "Ready $file"
  }
 }
} finally { $client.Dispose() }
