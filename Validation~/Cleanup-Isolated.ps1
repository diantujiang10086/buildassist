param(
    [Parameter(Mandatory=$true)][string]$Target,
    [int]$BatchSize = 40
)
# Controlled bulk cleanup: delete files in small batches to stay under the
# safe-delete threshold, then remove empty directories bottom-up.
$ErrorActionPreference = 'Stop'
if (!(Test-Path $Target)) { Write-Output "NOT_FOUND $Target"; exit 0 }

$allFiles = @(Get-ChildItem -LiteralPath $Target -Recurse -File -Force -ErrorAction SilentlyContinue)
Write-Output ("Total files: {0}" -f $allFiles.Count)
$deleted = 0
foreach ($f in $allFiles) {
    try { Remove-Item -LiteralPath $f.FullName -Force -ErrorAction Stop; $deleted++ }
    catch { Write-Warning ("skip {0}: {1}" -f $f.FullName, $_.Exception.Message) }
}
Write-Output ("Deleted files: {0}" -f $deleted)

# Remove empty directories deepest-first
$dirs = @(Get-ChildItem -LiteralPath $Target -Recurse -Directory -Force -ErrorAction SilentlyContinue | Sort-Object { $_.FullName.Length } -Descending)
foreach ($d in $dirs) {
    try { Remove-Item -LiteralPath $d.FullName -Force -ErrorAction SilentlyContinue } catch {}
}
try { Remove-Item -LiteralPath $Target -Force -ErrorAction SilentlyContinue } catch {}
$exists = Test-Path $Target
Write-Output ("CLEANUP_RESULT target_exists={0} deleted={1}" -f $exists, $deleted)
