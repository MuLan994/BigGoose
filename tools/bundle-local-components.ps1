param(
    [Parameter(Mandatory=$true)][string]$SourcePackage,
    [Parameter(Mandatory=$true)][string]$DestinationPackage
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
# [IO.Path]::GetRelativePath is .NET Core only; keep this working on Windows PowerShell 5.1.
if (!([IO.Path] | Get-Member -Static -Name GetRelativePath)) {
    function Get-RelPath([string]$base, [string]$target) {
        $b = [IO.Path]::GetFullPath($base).TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
        $t = [IO.Path]::GetFullPath($target)
        if (!$t.StartsWith($b, [StringComparison]::OrdinalIgnoreCase)) { return $t }
        return $t.Substring($b.Length)
    }
} else {
    function Get-RelPath([string]$base, [string]$target) { return [IO.Path]::GetRelativePath($base, $target) }
}
$source = [IO.Path]::GetFullPath($SourcePackage)
$destination = [IO.Path]::GetFullPath($DestinationPackage)
if ($source -eq $destination) { throw 'source and destination must differ' }
if (!(Test-Path -LiteralPath (Join-Path $destination 'BigGoose.exe') -PathType Leaf)) { throw 'destination is not a BigGoose package' }
$launcher = Join-Path $destination 'BigGoose.exe'
foreach ($component in @(
    @{ Name = 'dlss'; Command = '--import-dlss' },
    @{ Name = 'fsr'; Command = '--import-fsr' },
    @{ Name = 'xess'; Command = '--import-xess' }
)) {
    $name = $component.Name
    $folder = Join-Path $source "bin/$name"
    if (!(Test-Path -LiteralPath $folder -PathType Container)) { throw "missing local component: $folder" }
    $target = Join-Path $destination "bin/$name"
    if (Test-Path -LiteralPath $target) { throw "component folder already exists: $target" }
    & $launcher $component.Command $folder | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "component import failed: $name" }
}
$manifestPath = Join-Path $destination 'manifest.json'
$manifest = Get-Content -LiteralPath $manifestPath -Raw -Encoding utf8 | ConvertFrom-Json
$manifest.files = @(Get-ChildItem -LiteralPath $destination -Recurse -File |
    Where-Object { $_.FullName -ne $manifestPath } |
    ForEach-Object {
        [pscustomobject]@{
            path = Get-RelPath $destination $_.FullName
            sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        }
    })
$manifest | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $manifestPath -Encoding utf8
Write-Output $destination
