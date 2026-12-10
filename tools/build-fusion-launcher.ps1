param([string]$OutputDirectory)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (!$OutputDirectory) { $OutputDirectory = Join-Path $root 'target/fusion-launcher-publish' }
$project = Join-Path $root 'launcher/FusionLauncher/FusionLauncher.csproj'
$publishOutput = dotnet publish $project -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=None -p:DebugSymbols=false -o $OutputDirectory -v:minimal 2>&1
if ($LASTEXITCODE -ne 0) { throw "BigGoose 发布构建失败：$($publishOutput -join [Environment]::NewLine)" }
$exe = Join-Path $OutputDirectory 'BigGoose.exe'
if (!(Test-Path -LiteralPath $exe -PathType Leaf)) { throw '发布目录缺少 BigGoose.exe' }
& $exe --self-test | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'BigGoose 自检失败' }
Write-Output $exe
