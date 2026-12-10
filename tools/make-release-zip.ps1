param([Parameter(Mandatory = $true)][string]$Package,
    [Parameter(Mandatory = $true)][string]$Output)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem

$packagePath = [IO.Path]::GetFullPath($Package)
$outputPath = [IO.Path]::GetFullPath($Output)
if (!(Test-Path -LiteralPath (Join-Path $packagePath 'manifest.json') -PathType Leaf) -or
    !(Test-Path -LiteralPath (Join-Path $packagePath 'BigGoose.exe') -PathType Leaf)) {
    throw '发行目录缺少 manifest.json 或 BigGoose.exe'
}
if (Test-Path -LiteralPath $outputPath) { throw "目标 ZIP 已存在：$outputPath" }
New-Item -ItemType Directory -Path (Split-Path -Parent $outputPath) -Force | Out-Null

# false: entries start with BigGoose.exe, bin/, etc., without an extra package folder.
[IO.Compression.ZipFile]::CreateFromDirectory($packagePath, $outputPath,
    [IO.Compression.CompressionLevel]::Optimal, $false)
try {
    $archive = [IO.Compression.ZipFile]::OpenRead($outputPath)
    try {
        $names = @($archive.Entries | ForEach-Object FullName)
        if ($names -notcontains 'BigGoose.exe' -or $names -notcontains 'manifest.json' -or
            @($names | Where-Object { $_ -like 'bin/*' }).Count -eq 0) {
            throw 'ZIP 根目录内容不完整或多了一层文件夹'
        }
    } finally { $archive.Dispose() }
} catch {
    Remove-Item -LiteralPath $outputPath -Force
    throw
}
Write-Output $outputPath
