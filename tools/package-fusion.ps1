param([string]$Destination, [string]$AgilityPackage, [string]$ComponentsFrom, [string]$StreamlinePackage,
    [string]$DittoPackage, [string]$SdlPackage)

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
$root = Split-Path -Parent $PSScriptRoot
$exe = Join-Path $root 'target/release/fusion-runtime.exe'
$launcherExe = & (Join-Path $PSScriptRoot 'build-fusion-launcher.ps1')
$shaders = Join-Path $root 'target/shader-replace'
if (!(Test-Path -LiteralPath $exe -PathType Leaf)) { throw '先执行 cargo build --release -p fusion-runtime' }
$runtimeBuiltAt = (Get-Item -LiteralPath $exe).LastWriteTimeUtc
$newerSource = Get-ChildItem -LiteralPath (Join-Path $root 'crates'), (Join-Path $root 'apps') -Recurse -File -Include '*.rs','Cargo.toml' |
    Where-Object { $_.LastWriteTimeUtc -gt $runtimeBuiltAt } | Select-Object -First 1
if (!$newerSource) {
    $newerSource = @('Cargo.toml', 'Cargo.lock') | ForEach-Object { Join-Path $root $_ } |
        Where-Object { (Get-Item -LiteralPath $_).LastWriteTimeUtc -gt $runtimeBuiltAt } | Select-Object -First 1
}
if ($newerSource) { throw "融合核心比源码旧，请先执行 cargo build --release -p fusion-runtime：$newerSource" }
if (!(Test-Path -LiteralPath $shaders -PathType Container)) { throw '缺少 target/shader-replace' }
if (@(Get-ChildItem -LiteralPath $shaders -Recurse -File -Filter '*.dxil').Count -eq 0) { throw '没有已编译的替换着色器' }
$shaderSource = Join-Path $root 'shaders/replace'
foreach ($source in (Get-ChildItem -LiteralPath $shaderSource -File -Filter '*.hlsl')) {
    $compiled = Join-Path $shaders ($source.Name -replace '\.hlsl$', '.dxil')
    if (!(Test-Path -LiteralPath $compiled -PathType Leaf) -or
        (Get-Item -LiteralPath $compiled).LastWriteTimeUtc -lt $source.LastWriteTimeUtc) {
        throw "替换着色器缺少或比源码旧：$($source.Name)"
    }
}
$newestInclude = Get-ChildItem -LiteralPath $shaderSource -File -Filter '*.hlsli' |
    Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
if ($newestInclude -and (Get-ChildItem -LiteralPath $shaders -Recurse -File -Filter '*.dxil' |
    Where-Object { $_.LastWriteTimeUtc -lt $newestInclude.LastWriteTimeUtc } | Select-Object -First 1)) {
    throw "替换着色器共用头文件比已编译 DXIL 新：$($newestInclude.Name)"
}

# The matching Microsoft runtime is fetched from the pinned official NuGet
# package into ignored build output. No proprietary DLL enters the source tree.
$agilityVersion = '1.620.2'
$agilityHash = '70489669C2BBEAF318B62D72B0AC3E753D521387BFC848C9763791C4E920BFCC'
if (!$AgilityPackage) {
    $downloadDir = Join-Path $root 'target/downloads'
    New-Item -ItemType Directory -Path $downloadDir -Force | Out-Null
    $AgilityPackage = Join-Path $downloadDir "Microsoft.Direct3D.D3D12.$agilityVersion.nupkg"
    if (!(Test-Path -LiteralPath $AgilityPackage -PathType Leaf)) {
        $partial = "$AgilityPackage.partial"
        $uri = "https://api.nuget.org/v3-flatcontainer/microsoft.direct3d.d3d12/$agilityVersion/microsoft.direct3d.d3d12.$agilityVersion.nupkg"
        Invoke-WebRequest -Uri $uri -OutFile $partial
        Move-Item -LiteralPath $partial -Destination $AgilityPackage
    }
}
if (!(Test-Path -LiteralPath $AgilityPackage -PathType Leaf)) { throw "缺少 Agility SDK NuGet 包：$AgilityPackage" }
$actualAgilityHash = (Get-FileHash -LiteralPath $AgilityPackage -Algorithm SHA256).Hash
if ($actualAgilityHash -ne $agilityHash) { throw "Agility SDK 包 SHA-256 不匹配：$actualAgilityHash" }

# The runtime refuses game-derived caches inside a source tree. Keep the
# distributable beside the checkout so its portable cache is writable there.
if (!$Destination) { $Destination = Join-Path (Split-Path -Parent $root) ('releases/BigGoose-' + (Get-Date -Format 'yyyyMMdd-HHmmss')) }
$fullDestination = [IO.Path]::GetFullPath($Destination)
if (Test-Path -LiteralPath $fullDestination) { throw "目标目录已存在：$fullDestination" }
$componentFiles = @(
    'bin/dlss/nvngx_dlss.dll',
    'bin/dlss/nvngx_dlssg.dll',
    'bin/dlss/nvngx_dlss.license.txt',
    'bin/fsr/amd_fidelityfx_loader_dx12.dll',
    'bin/fsr/amd_fidelityfx_upscaler_dx12.dll',
    'bin/fsr/amd_fidelityfx_framegeneration_dx12.dll',
    'bin/fsr/FidelityFX-license.md',
    'bin/xess/libxess_fg.dll',
    'bin/xess/libxell.dll',
    'bin/xess/LICENSE.txt'
)
$streamlineVersion = '2.14.16'
$streamlineHash = '32041E51DB0CAB709A271B72A352281B690C2ABBD669A827809401A5DD23956B'
if (!$StreamlinePackage) {
    $downloadDir = Join-Path $root 'target/downloads'
    New-Item -ItemType Directory -Path $downloadDir -Force | Out-Null
    $StreamlinePackage = Join-Path $downloadDir "streamline-sdk-v$streamlineVersion.zip"
    if (!(Test-Path -LiteralPath $StreamlinePackage -PathType Leaf)) {
        $asset = 'https://api.github.com/repos/NVIDIA-RTX/Streamline/releases/assets/647782879'
        $partial = "$StreamlinePackage.partial"
        Invoke-WebRequest -Uri $asset -Headers @{ Accept = 'application/octet-stream'; 'X-GitHub-Api-Version' = '2022-11-28' } -OutFile $partial
        Move-Item -LiteralPath $partial -Destination $StreamlinePackage
    }
}
if (!(Test-Path -LiteralPath $StreamlinePackage -PathType Leaf) -or
    (Get-FileHash -LiteralPath $StreamlinePackage -Algorithm SHA256).Hash -ne $streamlineHash) {
    throw 'NVIDIA Streamline SDK 2.14.16 官方包缺失或 SHA-256 不匹配'
}
function Test-ComponentSource([string]$source) {
    if (!(Test-Path -LiteralPath $source -PathType Container)) { return $false }
    foreach ($relative in $componentFiles) {
        $file = Join-Path $source $relative
        if (!(Test-Path -LiteralPath $file -PathType Leaf) -or (Get-Item -LiteralPath $file).Length -eq 0) { return $false }
    }
    return $true
}
if (!$ComponentsFrom) {
    $candidates = @()
    $staged = Join-Path $root 'target/components'
    if (Test-ComponentSource $staged) { $candidates += $staged }
    foreach ($container in @((Join-Path (Split-Path -Parent $root) 'releases'), (Join-Path $root 'dist'))) {
        if (Test-Path -LiteralPath $container -PathType Container) {
            $candidates += @(Get-ChildItem -LiteralPath $container -Directory -Filter 'BigGoose-*' |
                Sort-Object LastWriteTime -Descending | Select-Object -ExpandProperty FullName)
        }
    }
    $ComponentsFrom = $candidates | Where-Object { Test-ComponentSource $_ } | Select-Object -First 1
}
if (!(Test-ComponentSource $ComponentsFrom)) {
    throw '缺少完整的 DLSS、FSR、XeSS 本地组件。请先用 -ComponentsFrom 指定含三套组件及许可证的旧发行包。'
}
$ComponentsFrom = [IO.Path]::GetFullPath($ComponentsFrom)
$sourceManifest = Join-Path $ComponentsFrom 'manifest.json'
if (Test-Path -LiteralPath $sourceManifest -PathType Leaf) {
    $listed = @{}
    foreach ($entry in ((Get-Content -LiteralPath $sourceManifest -Raw -Encoding utf8 | ConvertFrom-Json).files)) {
        $listed[$entry.path.Replace('\', '/')] = $entry.sha256
    }
    foreach ($relative in $componentFiles) {
        $expected = $listed[$relative]
        $actual = (Get-FileHash -LiteralPath (Join-Path $ComponentsFrom $relative) -Algorithm SHA256).Hash
        if (!$expected -or $actual -ne $expected) { throw "组件来源文件校验失败：$relative" }
    }
}
New-Item -ItemType Directory -Path $fullDestination -Force | Out-Null
$bin = Join-Path $fullDestination 'bin'
New-Item -ItemType Directory -Path $bin -Force | Out-Null
Copy-Item -LiteralPath $exe -Destination (Join-Path $bin 'fusion-runtime.exe')
Copy-Item -LiteralPath $shaders -Destination (Join-Path $bin 'shader-replace') -Recurse
$replacementOutput = Join-Path $bin 'shader-replace'
# fusion-runtime has no shader build script. Keep the hand-authored binding
# metadata current even when target/shader-replace was compiled by an older build.
foreach ($kind in @('*.interface', '*.views')) {
    Get-ChildItem -LiteralPath (Join-Path $root 'shaders/replace') -File -Filter $kind | ForEach-Object {
        $shaderName = $_.Name -replace '\.(interface|views)$', '.dxil'
        if (!(Test-Path -LiteralPath (Join-Path $replacementOutput $shaderName) -PathType Leaf)) {
            throw "替换着色器缺少已编译 DXIL：$shaderName"
        }
        Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $replacementOutput $_.Name) -Force
    }
}
$d3d12 = Join-Path $bin 'D3D12'
$licenses = Join-Path $fullDestination 'licenses'
New-Item -ItemType Directory -Path $d3d12,$licenses -Force | Out-Null
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::OpenRead($AgilityPackage)
try {
    foreach ($copy in @(
        @{ From = 'build/native/bin/x64/D3D12Core.dll'; To = (Join-Path $d3d12 'D3D12Core.dll') },
        @{ From = 'LICENSE.txt'; To = (Join-Path $licenses 'Microsoft-DirectX.txt') },
        @{ From = 'distributable files.txt'; To = (Join-Path $licenses 'Microsoft-DirectX-distributables.txt') }
    )) {
        $entry = $archive.GetEntry($copy.From)
        if (!$entry) { throw "Agility SDK 包缺少 $($copy.From)" }
        $inputStream = $entry.Open()
        $outputStream = [IO.File]::Create($copy.To)
        try { $inputStream.CopyTo($outputStream) } finally { $outputStream.Dispose(); $inputStream.Dispose() }
    }
} finally { $archive.Dispose() }
$coreVersion = (Get-Item -LiteralPath (Join-Path $d3d12 'D3D12Core.dll')).VersionInfo.FileVersion
if ($coreVersion -notmatch '^1\.620\.2\.') { throw "Agility SDK 运行库版本不匹配：$coreVersion" }
Copy-Item -LiteralPath (Join-Path $root 'launcher/launcher.ps1') -Destination (Join-Path $fullDestination 'launcher.ps1')
Copy-Item -LiteralPath (Join-Path $root 'launcher/launcher.cmd') -Destination (Join-Path $fullDestination 'launcher.cmd')
Copy-Item -LiteralPath $launcherExe -Destination (Join-Path $fullDestination 'BigGoose.exe')
Copy-Item -LiteralPath (Join-Path $root 'launcher/README.md') -Destination (Join-Path $fullDestination 'README.md')
Copy-Item -LiteralPath (Join-Path $root 'docs/controls.example.ini') -Destination (Join-Path $fullDestination 'controls.example.ini')
Copy-Item -LiteralPath (Join-Path $root 'LICENSE') -Destination (Join-Path $fullDestination 'LICENSE')
Copy-Item -LiteralPath (Join-Path $root 'crates/worldsmith-core/NOTICE.md') -Destination (Join-Path $licenses 'WorldSmith-NOTICE.md')
Copy-Item -LiteralPath (Join-Path $root 'crates/worldsmith-core/LICENSE') -Destination (Join-Path $licenses 'WorldSmith-LICENSE')
foreach ($relative in $componentFiles) {
    $target = Join-Path $fullDestination $relative
    New-Item -ItemType Directory -Path (Split-Path -Parent $target) -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $ComponentsFrom $relative) -Destination $target
}
$streamlineDir = Join-Path $bin 'streamline'
New-Item -ItemType Directory -Path $streamlineDir -Force | Out-Null
$streamlineArchive = [IO.Compression.ZipFile]::OpenRead([IO.Path]::GetFullPath($StreamlinePackage))
try {
    foreach ($copy in @(
        @{ From = 'bin/x64/sl.interposer.dll'; To = 'sl.interposer.dll' },
        @{ From = 'bin/x64/sl.common.dll'; To = 'sl.common.dll' },
        @{ From = 'bin/x64/sl.dlss_g.dll'; To = 'sl.dlss_g.dll' },
        @{ From = 'bin/x64/sl.reflex.dll'; To = 'sl.reflex.dll' },
        @{ From = 'bin/x64/sl.pcl.dll'; To = 'sl.pcl.dll' },
        @{ From = 'license.txt'; To = 'Streamline-license.txt' },
        @{ From = 'bin/x64/reflex.license.txt'; To = 'reflex.license.txt' }
    )) {
        $entry = $streamlineArchive.GetEntry($copy.From)
        if (!$entry) { throw "Streamline SDK 包缺少 $($copy.From)" }
        $target = Join-Path $streamlineDir $copy.To
        $inputStream = $entry.Open()
        $outputStream = [IO.File]::Create($target)
        try { $inputStream.CopyTo($outputStream) } finally { $outputStream.Dispose(); $inputStream.Dispose() }
        if ($copy.To.EndsWith('.dll')) {
            $signature = Get-AuthenticodeSignature -LiteralPath $target
            if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch 'NVIDIA') {
                throw "Streamline 生产版 DLL 签名无效：$($copy.To)"
            }
        }
    }
} finally { $streamlineArchive.Dispose() }

# Optional engines ship in their own folders. SDL is activated only by the
# launcher's controller switch, since it replaces native PlayStation HID input.
function Get-PinnedAsset([string]$name, [string]$asset, [string]$sha256, [string]$provided) {
    $path = $provided
    if (!$path) {
        $path = Join-Path $root "target/downloads/$name"
        if (!(Test-Path -LiteralPath $path -PathType Leaf)) {
            $partial = "$path.partial"
            Invoke-WebRequest -Uri $asset -Headers @{ Accept = 'application/octet-stream'; 'X-GitHub-Api-Version' = '2022-11-28' } -OutFile $partial
            Move-Item -LiteralPath $partial -Destination $path
        }
    }
    if (!(Test-Path -LiteralPath $path -PathType Leaf) -or
        (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $sha256) {
        throw "官方组件包缺失或 SHA-256 不匹配：$name"
    }
    return [IO.Path]::GetFullPath($path)
}
function Copy-ZipEntry($archive, [string]$source, [string]$destination) {
    $entry = $archive.GetEntry($source)
    if (!$entry) { throw "官方组件包缺少 $source" }
    New-Item -ItemType Directory -Path (Split-Path -Parent $destination) -Force | Out-Null
    $inputStream = $entry.Open()
    $outputStream = [IO.File]::Create($destination)
    try { $inputStream.CopyTo($outputStream) } finally { $outputStream.Dispose(); $inputStream.Dispose() }
}
$DittoPackage = Get-PinnedAsset 'DittoSR-0.7.1.zip' 'https://api.github.com/repos/Vancete/DittoSR/releases/assets/854447936' `
    'BCAE6A9DFB095B5C3A081D7EED49C80CC336A80BCAB0CC16AA1FA32F28B3CEE2' $DittoPackage
$dittoArchive = [IO.Compression.ZipFile]::OpenRead($DittoPackage)
try {
    $dittoDir = Join-Path $bin 'dittosr'
    foreach ($copy in @(
        @{ From = 'DittoSR/build/amd_fidelityfx_dx12.dll'; To = 'amd_fidelityfx_dx12.dll' },
        @{ From = 'DittoSR/dittosr.ini'; To = 'dittosr.ini' },
        @{ From = 'DittoSR/LICENSE'; To = 'LICENSE' },
        @{ From = 'DittoSR/THIRD-PARTY-NOTICES.md'; To = 'THIRD-PARTY-NOTICES.md' },
        @{ From = 'DittoSR/licenses/LICENSE-cortao.txt'; To = 'licenses/LICENSE-cortao.txt' },
        @{ From = 'DittoSR/licenses/LICENSE-snapdragon-gsr.txt'; To = 'licenses/LICENSE-snapdragon-gsr.txt' },
        @{ From = 'DittoSR/licenses/ffx_api/LICENSE.txt'; To = 'licenses/ffx_api/LICENSE.txt' },
        @{ From = 'DittoSR/licenses/optiscaler/LICENSE.txt'; To = 'licenses/optiscaler/LICENSE.txt' }
    )) { Copy-ZipEntry $dittoArchive $copy.From (Join-Path $dittoDir $copy.To) }
} finally { $dittoArchive.Dispose() }
$SdlPackage = Get-PinnedAsset 'SDL3-3.4.22-win32-x64.zip' 'https://api.github.com/repos/libsdl-org/SDL/releases/assets/818308260' `
    '274A51D063F1E66DC4A529AF80E52E5F9DE382BE3F045B84F0560D76B277F417' $SdlPackage
$sdlArchive = [IO.Compression.ZipFile]::OpenRead($SdlPackage)
try { Copy-ZipEntry $sdlArchive 'SDL3.dll' (Join-Path $bin 'sdl/SDL3.dll') } finally { $sdlArchive.Dispose() }
$sdlLicense = Join-Path $root 'target/downloads/SDL3-LICENSE.txt'
if (!(Test-Path -LiteralPath $sdlLicense -PathType Leaf)) {
    Invoke-WebRequest 'https://raw.githubusercontent.com/libsdl-org/SDL/release-3.4.22/LICENSE.txt' -OutFile $sdlLicense
}
if ((Get-FileHash -LiteralPath $sdlLicense -Algorithm SHA256).Hash -ne
    '1C040B8271B37E5076359F8FD54240E371114112924D2DF81EF87C7D6A1DFDFD') { throw 'SDL3 许可证文件校验失败' }
Copy-Item -LiteralPath $sdlLicense -Destination (Join-Path $bin 'sdl/LICENSE.txt')
$hashes = Get-ChildItem -LiteralPath $fullDestination -Recurse -File | ForEach-Object {
    [pscustomobject]@{ path = Get-RelPath $fullDestination $_.FullName; sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant() }
}
$manifest = [ordered]@{
    version = (Get-Item -LiteralPath $launcherExe).VersionInfo.ProductVersion
    baseCommit = (git -C $root rev-parse HEAD).Trim()
    workingTreeDirty = [bool]@(git -C $root status --porcelain).Count
    packagedAt = (Get-Date).ToUniversalTime().ToString('o')
    components = [ordered]@{
        streamline = [ordered]@{ version = $streamlineVersion; source = 'NVIDIA-RTX/Streamline v2.14.16'; sha256 = $streamlineHash.ToLowerInvariant() }
        dittosr = [ordered]@{ version = '0.7.1'; source = 'Vancete/DittoSR v0.7.1'; sha256 = 'bcae6a9dfb095b5c3a081d7eed49c80cc336a80bcab0cc16aa1fa32f28b3cee2' }
        sdl = [ordered]@{ version = '3.4.22'; source = 'libsdl-org/SDL release-3.4.22'; sha256 = '274a51d063f1e66dc4a529af80e52e5f9de382be3f045b84f0560d76b277f417' }
    }
    files = @($hashes)
}
$manifest | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $fullDestination 'manifest.json') -Encoding utf8
Write-Output $fullDestination
