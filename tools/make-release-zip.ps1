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
if (Test-Path -LiteralPath (Join-Path $packagePath 'cache')) {
    throw '发行目录含有运行缓存，请使用不含 cache 的干净发行目录打包'
}
if (Test-Path -LiteralPath $outputPath) { throw "目标 ZIP 已存在：$outputPath" }
New-Item -ItemType Directory -Path (Split-Path -Parent $outputPath) -Force | Out-Null

# Keep the archive name versioned while every release extracts into BigGoose/.
# The build directory itself may contain a timestamp, so includeBaseDirectory
# would make the installed cache path change on every release.
$prefix = $packagePath.TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
$files = @(Get-ChildItem -LiteralPath $packagePath -Recurse -File)
$archive = [IO.Compression.ZipFile]::Open($outputPath, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($file in $files) {
        $relative = $file.FullName.Substring($prefix.Length).Replace([IO.Path]::DirectorySeparatorChar, '/')
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName,
            "BigGoose/$relative", [IO.Compression.CompressionLevel]::Optimal) | Out-Null
    }
} finally { $archive.Dispose() }
try {
    $archive = [IO.Compression.ZipFile]::OpenRead($outputPath)
    try {
        $names = @($archive.Entries | ForEach-Object FullName)
        if ($names -notcontains 'BigGoose/BigGoose.exe' -or
            $names -notcontains 'BigGoose/manifest.json' -or
            @($names | Where-Object { $_ -like 'BigGoose/bin/*' }).Count -eq 0 -or
            $names.Count -ne $files.Count -or
            @($names | Where-Object { !($_ -like 'BigGoose/*') }).Count -ne 0) {
            throw 'ZIP 内容不完整或目录名不是 BigGoose'
        }
    } finally { $archive.Dispose() }
} catch {
    Remove-Item -LiteralPath $outputPath -Force
    throw
}
Write-Output $outputPath
