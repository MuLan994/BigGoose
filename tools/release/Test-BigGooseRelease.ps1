#requires -Version 7.0
# Read-only operator check. No downloads of executables, no installer, no telemetry.
[CmdletBinding()]
param(
    [string]$LocalArchive,
    [string]$InstalledDirectory
)
$ErrorActionPreference='Stop'
$repository='MuLan994/BigGoose'
$latest=Invoke-RestMethod -Uri "https://api.github.com/repos/$repository/releases/latest" -TimeoutSec 12 -MaximumRedirection 0 -Headers @{
    Accept='application/vnd.github+json'
    'User-Agent'='BigGoose-Release-Check'
}
if ($latest.draft -ne $false -or $latest.prerelease -ne $false -or
    $latest.tag_name -cnotmatch '^v[0-9]{1,5}(\.[0-9]{1,5}){1,3}\z') {
    throw 'Expected a full release with a numeric version.'
}
$zipName="BigGoose-$($latest.tag_name)-windows-x64.zip"
$matching=@($latest.assets | Where-Object { $_.name -ceq $zipName -and $_.state -ceq 'uploaded' })
if ($matching.Count -ne 1) { throw 'Expected one matching Windows x64 package.' }
$asset=$matching[0]
$expectedUrl="https://github.com/$repository/releases/download/$($latest.tag_name)/$zipName"
if ($asset.browser_download_url -cne $expectedUrl -or $asset.size -le 0 -or
    $asset.digest -cnotmatch '^sha256:[a-f0-9]{64}\z') {
    throw 'Unexpected package address, size or digest.'
}
$result=[ordered]@{
    Tag=$latest.tag_name
    Immutable=$latest.immutable
    Asset=$zipName
    Bytes=$asset.size
    SHA256=$asset.digest.Substring(7)
}
if ($LocalArchive) {
    $file=Get-Item -LiteralPath $LocalArchive
    if ($file.PSIsContainer) { throw 'Expected a ZIP file.' }
    $result.LocalArchiveMatches=($file.Length -eq $asset.size -and
        (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash -eq $result.SHA256)
}
if ($InstalledDirectory) {
    foreach ($exe in 'Biggoose.exe','vodka.exe') {
        $file=Get-Item -LiteralPath (Join-Path $InstalledDirectory $exe)
        if ($file.PSIsContainer) { throw "Expected a file for $exe" }
        $result["$exe Authenticode"]=(Get-AuthenticodeSignature -LiteralPath $file.FullName).Status.ToString()
    }
}
[pscustomobject]$result
