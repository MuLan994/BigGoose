<#
Optional local builds only. The ordinary release still uses build.ps1.
  .\build-optimized.ps1 Plan
  .\build-optimized.ps1 Build -Cpu znver5
  .\build-optimized.ps1 Verify -Cpu znver5 -Artifact Build
  .\build-optimized.ps1 CheckComponents -Components D:\Example\BigGoose
  .\build-optimized.ps1 Instrument
  .\build-optimized.ps1 Train -Components D:\Example\BigGoose -GameExe D:\Example\Title.exe
  .\build-optimized.ps1 Merge
  .\build-optimized.ps1 Optimize
  .\build-optimized.ps1 Verify -Artifact Optimize
Use the same -Cpu on each step. Run znver5 binaries only on compatible
hardware. Only Train executes the title. It requires the matching
llvm-tools-preview, a compatible host and an existing component bundle.
Each run gets fresh settings, cache and saves. Use a representative route
and exit normally. Build and Verify can also run on another host.
Run Merge only after the game has closed. A new Train replaces the active
sample, preserving old files. No mode edits an installation or publishes.
#>
#requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Position=0)][ValidateSet('Plan','CheckComponents','Build','Instrument','Train','Merge','Optimize','Verify')]
    [string]$Action = 'Plan',
    [ValidateSet('x86-64-v3','znver5')][string]$Cpu = 'x86-64-v3',
    [ValidateSet('Build','Instrument','Optimize')][string]$Artifact = 'Build',
    [string]$Components,
    [string]$GameExe,
    [ValidateSet('series-s','series-x')][string]$Console = 'series-s'
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$Cpu = $Cpu.ToLowerInvariant()
$Action = $Action.ToLowerInvariant()
$Artifact = $Artifact.ToLowerInvariant()
$target = 'x86_64-pc-windows-msvc'
$src = Join-Path $PSScriptRoot 'upstream'
$repo = Split-Path $PSScriptRoot -Parent
$release = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'build.ps1') -Raw
if ($release -notmatch "(?m)^\x24env:VODKA_BUILD_ID\s*=\s*'([A-Za-z0-9_.-]+)'") { throw 'Missing release identity.' }
$buildId = $Matches[1]
$pin = Get-Content -LiteralPath "$src\rust-toolchain.toml" -Raw
if ($pin -notmatch '(?m)^channel\s*=\s*"([0-9.]+)"') { throw 'Expected a pinned Rust toolchain.' }
$version = $Matches[1]
$rustHome = if ($env:RUSTUP_HOME) { $env:RUSTUP_HOME } else { Join-Path $env:USERPROFILE '.rustup' }
$rust = Join-Path $rustHome "toolchains\$version-$target"
$compiler = "$rust\bin\rustc.exe"
$profdata = "$rust\lib\rustlib\$target\bin\llvm-profdata.exe"
$rustId = (& $compiler -vV) -join [char]10
if ($LASTEXITCODE -or !$rustId.Contains("host: $target") -or !$rustId.Contains("release: $version")) {
    throw 'Rust compiler version or host architecture mismatch.'
}
$cpus = & $compiler --target $target --print target-cpus
if ($LASTEXITCODE -or !($cpus -match ('^\s*' + [regex]::Escape($Cpu) + '(\s|$)'))) { throw "Unsupported CPU $Cpu." }
$hostCpu = [regex]::Match(($cpus -join [char]10),'\(currently ([a-zA-Z0-9_-]+)\)').Groups[1].Value
function Get-CpuFeatures([string]$Name) {
    $cfg = & $compiler --target $target --print cfg "-Ctarget-cpu=$Name"
    if ($LASTEXITCODE) { throw "Cannot inspect compiler CPU features for $Name." }
    $features = @($cfg | ForEach-Object { if ($_ -cmatch '^target_feature="(.+)"$') { $Matches[1] } })
    if (!$features.Count) { throw "Empty CPU capability list for $Name." }
    $features
}
$supported = @(Get-CpuFeatures native)
$missing = @(Get-CpuFeatures $Cpu | Where-Object { $_ -cnotin $supported })
$canRun = !$missing.Count -and ($Cpu -ne 'znver5' -or $hostCpu -eq 'znver5')
$installTools = "rustup component add llvm-tools-preview --toolchain $version-$target"
$dxc = $env:DXC
if (!$dxc) {
    $sdk = Get-ChildItem "${env:ProgramFiles(x86)}/Windows Kits/10/bin/*/x64/dxc.exe" -ErrorAction SilentlyContinue |
        Sort-Object { [version]$_.Directory.Parent.Name } -Descending | Select-Object -First 1
    if ($sdk) { $dxc = $sdk.FullName }
}
if ($dxc) { $dxc = (Get-Item -LiteralPath $dxc).FullName }

function Get-TextDigest([string[]]$Lines) {
    [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($Lines -join [char]10)))
}

function Assert-PlainPath([string]$Path) {
    for ($item = [IO.Path]::GetFullPath($Path); $item; $item = [IO.Path]::GetDirectoryName($item)) {
        if ((Test-Path -LiteralPath $item) -and
            ((Get-Item -LiteralPath $item -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Refusing an optimized build path through a link: $item"
        }
    }
}

function Write-Metadata([string]$Path, [hashtable]$Record) {
    Assert-PlainPath $Path
    $tmp = "$Path.$([guid]::NewGuid().ToString('N')).tmp"
    [IO.File]::WriteAllText($tmp,($Record | ConvertTo-Json -Depth 5),[Text.UTF8Encoding]::new($false))
    [IO.File]::Move($tmp,$Path,$true)
}

function Get-TrainingComponents {
    if (!$Components) { throw 'Supply -Components pointing to a trusted BigGoose runtime directory.' }
    $location = (Get-Item -LiteralPath $Components).FullName
    $catalog = Get-Content -LiteralPath "$src/scripts/get-runtimes.ps1" -Raw
    # The trainer uses FSR Balanced with FG disabled. Never copy an installed
    # executable, arbitrary plug-ins, caller-provided profiles or config files.
    foreach ($section in 'D3D12','FSR') {
        $block = [regex]::Match($catalog,"(?ms)^    $section = @\{.*?^    \}").Value
        $pins = [regex]::Matches($block,"New-RuntimeFile '([a-zA-Z0-9_.-]+\.dll)' '([a-fA-F0-9]{64})'")
        if ($pins.Count -ne $(if ($section -eq 'FSR') { 3 } else { 1 })) { throw "Review the $section runtime pins." }
        foreach ($pin in $pins) {
            $relative = $section+'/'+$pin.Groups[1].Value
            $path = Join-Path $location $relative
            Assert-PlainPath $path
            $hash = $pin.Groups[2].Value
            if ((Get-FileHash -LiteralPath $path).Hash -ne $hash) { throw "Training runtime mismatch: $relative" }
            [pscustomobject]@{File=$relative; Source=$path; Hash=$hash}
        }
    }
}
if ($Action -eq 'checkcomponents') {
    Get-TrainingComponents | Select-Object File,Hash
    return
}

function Get-InputDigest {
    # Include dirty and untracked source changes. Avoid HEAD-only identities,
    # normal build outputs, and any files in build-temp.
    $roots = @("$src\apps","$src\crates","$src\shaders","$src\third-party","$src\.cargo","$repo\fusion\crates\fusion-core")
    $files = @("$src\Cargo.lock","$src\Cargo.toml","$src\rust-toolchain.toml","$PSScriptRoot\build.ps1","$PSCommandPath",
        "$repo\fusion\Cargo.toml","$PSScriptRoot\shader-package.ps1","$src\scripts\get-runtimes.ps1")
    $files += @(Get-ChildItem -LiteralPath $roots -Recurse -Force -File | ForEach-Object FullName)
    $lines = @('biggoose-pgo-v2',$buildId,$target,$Cpu,$rustId)
    foreach ($tool in @($compiler,"$rust\bin\cargo.exe",$dxc)) {
        if ($tool) { $lines += [IO.Path]::GetFileName($tool)+'='+(Get-FileHash -LiteralPath $tool).Hash }
    }
    if ($dxc) {
        foreach ($name in 'dxcompiler.dll','dxil.dll') {
            $part = Join-Path ([IO.Path]::GetDirectoryName($dxc)) $name
            if (Test-Path -LiteralPath $part -PathType Leaf) { $lines += $name+'='+(Get-FileHash -LiteralPath $part).Hash }
        }
    }
    $lines += @($files | Sort-Object -Unique | ForEach-Object {
        $_.Substring($repo.Length) + '=' + (Get-FileHash -LiteralPath $_ -Algorithm SHA256).Hash
    })
    Get-TextDigest $lines
}

function Assert-Binding($Metadata, [string]$Expected, [string]$BinaryHash) {
    if ($Metadata.key -cne $Expected -or $Metadata.cpu -cne $Cpu -or $Metadata.target -cne $target -or
        $Metadata.release -cne $buildId -or $Metadata.trainer -cne $BinaryHash) {
        throw 'PGO data belongs to a different source, toolchain, target, or training binary.'
    }
}

function Get-LocalBuild([string]$Output, [string]$Kind, [string]$ProfileHash) {
    $directory = Join-Path $Output "$target\release"
    $binary = Join-Path $directory 'vodka.exe'
    Assert-PlainPath $binary
    if (!(Test-Path -LiteralPath $binary -PathType Leaf)) {
        throw "No $Kind binary for this source. Run $Kind -Cpu $Cpu first."
    }
    $bytes = [IO.File]::ReadAllBytes($binary)
    if ($bytes.Length -lt 128 -or [BitConverter]::ToUInt16($bytes,0) -ne 0x5A4D) { throw 'Invalid executable header.' }
    $offset = [BitConverter]::ToUInt32($bytes,60)
    if ($offset -lt 64 -or $offset -gt $bytes.Length - 26 -or
        [BitConverter]::ToUInt32($bytes,$offset) -ne 0x4550 -or
        [BitConverter]::ToUInt16($bytes,$offset + 4) -ne 0x8664 -or
        [BitConverter]::ToUInt16($bytes,$offset + 24) -ne 0x20B) { throw 'Expected a Windows x64 PE32+ binary.' }
    $identity = "$buildId-local-$Cpu-$Kind"
    if (![Text.Encoding]::Latin1.GetString($bytes).Contains($identity)) { throw "Missing local build marker $identity." }
    $shaders = Join-Path $directory 'shader-replace'
    $inventory = @(& "$PSScriptRoot/shader-package.ps1" -Directory $shaders -BuildOutput | Sort-Object)
    $shaderLines = @(foreach ($relative in $inventory) {
        $relative+'='+(Get-FileHash -LiteralPath (Join-Path $shaders $relative)).Hash
    })
    @{key=$key;release=$buildId;target=$target;cpu=$Cpu;kind=$Kind;profile=$ProfileHash
      binary=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes))
      shaders=Get-TextDigest $shaderLines}
}

function Test-LocalBuild([string]$Output, [string]$Kind, [string]$ProfileHash) {
    $manifest = Join-Path $Output 'local-build.json'
    Assert-PlainPath $manifest
    $actual = Get-LocalBuild $Output $Kind $ProfileHash
    $expected = Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json
    foreach ($name in $actual.Keys) {
        if ($expected.$name -cne $actual[$name]) { throw "Local build changed or is stale ($name)." }
    }
    $actual
}

$key = Get-InputDigest
$root = Join-Path $PSScriptRoot ("build-temp\opt\$Cpu\" + $key.Substring(0,20))
$trainer = Join-Path $root "instrument\$target\release\vodka.exe"
$sample = Join-Path $root 'training.json'
$index = Join-Path $root 'merged.json'
$profile = Join-Path $root 'merged.profdata'
$kind = if ($Action -eq 'verify') { $Artifact } else { $Action }
$targetDir = Join-Path $root $kind
$profileHash = ''
Assert-PlainPath $targetDir
if ($Action -eq 'plan') {
    [pscustomobject]@{Release=$buildId; Target=$target; Cpu=$Cpu; Key=$key; Root=$root; Trainer=$trainer
        HostCpu=$hostCpu; CanRunHere=$canRun; MissingFeatures=$missing; Dxc=$dxc
        ProfdataTool=(Test-Path -LiteralPath $profdata -PathType Leaf); InstallTools=$installTools
        Binary=(Join-Path $root "build\$target\release\vodka.exe")}
    return
}
if ($Action -eq 'train' -and !$canRun) { throw "Cannot run $Cpu safely on host CPU $hostCpu." }
if ($Action -in 'train','merge' -and !(Test-Path -LiteralPath $profdata -PathType Leaf)) {
    throw "Install matching profile tools first. $installTools"
}
if ($kind -in 'train','merge','optimize') {
    $trainerState = Test-LocalBuild (Join-Path $root 'instrument') 'instrument' ''
    $binaryHash = $trainerState.binary
}
if ($kind -in 'merge','optimize') {
    Assert-PlainPath $sample
    $data = Get-Content -LiteralPath $sample -Raw | ConvertFrom-Json
    Assert-Binding $data $key $binaryHash
    if ($data.run -isnot [string] -or $data.run -cnotmatch '^[0-9a-f]{32}\z') { throw 'Invalid training session.' }
    $runDir = Join-Path $root $data.run
    Assert-PlainPath $runDir
    $raw = @(Get-ChildItem -LiteralPath $runDir -File -Filter '*.profraw' | Sort-Object Name)
    if (!$raw.Count -or $raw.Count -ne $data.hashes.Count -or $raw.Count -ne $data.names.Count) { throw 'Missing or extra raw profiles.' }
    for ($i=0; $i -lt $raw.Count; ++$i) {
        Assert-PlainPath $raw[$i].FullName
        if (!$raw[$i].Length -or $raw[$i].Name -cne $data.names[$i] -or
            (Get-FileHash -LiteralPath $raw[$i].FullName).Hash -cne $data.hashes[$i]) { throw 'Raw profile changed.' }
    }
    $sampleHash = (Get-FileHash -LiteralPath $sample).Hash
    Assert-PlainPath $profile
    Assert-PlainPath $index
    if ($Action -eq 'merge') {
        $temporary = "$profile.$([guid]::NewGuid().ToString('N')).tmp"
        & $profdata merge --failure-mode=any -o $temporary $raw.FullName
        if ($LASTEXITCODE -or !(Get-Item -LiteralPath $temporary).Length) { throw 'PGO merge failed.' }
        $summary = (& $profdata show $temporary) -join [char]10
        if ($LASTEXITCODE -or $summary -notmatch 'Total functions:\s*([1-9]\d*)') {
            throw 'No instrumented functions in the merged profile.'
        }
        $functions = [long]$Matches[1]
        if ($summary -notmatch 'Maximum function count:\s*([1-9]\d*)') { throw 'All training counters were zero.' }
        if ($sampleHash -cne (Get-FileHash -LiteralPath $sample).Hash) { throw 'Training changed during merge.' }
        [IO.File]::Move($temporary,$profile,$true)
        Write-Metadata $index @{training=$sampleHash;profile=(Get-FileHash -LiteralPath $profile).Hash
            functions=$functions;maxCount=[uint64]$Matches[1];tool=(Get-FileHash -LiteralPath $profdata).Hash}
        Write-Output $profile
        return
    }
    $merged = Get-Content -LiteralPath $index -Raw | ConvertFrom-Json
    if ($merged.training -cne $sampleHash -or $merged.profile -cne (Get-FileHash -LiteralPath $profile).Hash -or
        $merged.functions -le 0 -or $merged.maxCount -le 0 -or $merged.tool -cne (Get-FileHash -LiteralPath $profdata).Hash) {
        throw 'Merged PGO data changed or is stale. Run Merge again.'
    }
    # Cargo does not fingerprint the contents of -Cprofile-use. Give each
    # set of counters a new output path even when source code is identical.
    $profileHash = $merged.profile
    $targetDir = Join-Path $targetDir $profileHash.Substring(0,16)
    Assert-PlainPath $targetDir
}
if ($Action -eq 'verify') {
    $result = Test-LocalBuild $targetDir $kind $profileHash
    [pscustomobject]@{Verified=$true; Cpu=$Cpu; Kind=$kind; CanRunHere=$canRun; Key=$key; SHA256=$result.binary
        Runtime=(Join-Path $targetDir "$target\release\vodka.exe"); ShaderDigest=$result.shaders; Profile=$profileHash}
    return
}

function Invoke-Isolated([hashtable]$Values, [string]$Directory, [scriptblock]$Task) {
    $saved = @{}
    Push-Location -LiteralPath $Directory
    try {
        foreach ($name in $Values.Keys) {
            $saved[$name] = [Environment]::GetEnvironmentVariable($name,'Process')
            [Environment]::SetEnvironmentVariable($name,$Values[$name],'Process')
        }
        & $Task
    } finally {
        foreach ($name in $saved.Keys) { [Environment]::SetEnvironmentVariable($name,$saved[$name],'Process') }
        Pop-Location
    }
}
if ($Action -eq 'train') {
    if (!$GameExe -or !(Test-Path -LiteralPath $GameExe -PathType Leaf) -or [IO.Path]::GetExtension($GameExe) -ne '.exe') {
        throw 'Training requires -GameExe pointing to the title executable.'
    }
    $exe = (Get-Item -LiteralPath $GameExe).FullName
    $runtimeFiles = @(Get-TrainingComponents)
    $run = [guid]::NewGuid().ToString('N')
    $runDir = (New-Item -ItemType Directory -Path (Join-Path $root $run)).FullName
    $stage = (New-Item -ItemType Directory -Path (Join-Path $runDir 'session')).FullName
    $staged = Join-Path $stage 'vodka.exe'
    [IO.File]::Copy($trainer,$staged)
    if ((Get-FileHash -LiteralPath $staged).Hash -cne $binaryHash) { throw 'Trainer changed during staging.' }
    foreach ($file in $runtimeFiles) {
        $to = Join-Path $stage $file.File
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($to))
        [IO.File]::Copy($file.Source,$to)
        if ((Get-FileHash -LiteralPath $to).Hash -cne $file.Hash) { throw "Runtime changed: $($file.File)" }
    }
    $shaders = Join-Path ([IO.Path]::GetDirectoryName($trainer)) 'shader-replace'
    $shaderLines = @(foreach ($relative in (& "$PSScriptRoot/shader-package.ps1" -Directory $shaders -BuildOutput | Sort-Object)) {
        $to = Join-Path $stage "shader-replace/$relative"
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($to))
        [IO.File]::Copy((Join-Path $shaders $relative),$to)
        $relative+'='+(Get-FileHash -LiteralPath $to).Hash
    })
    if ((Get-TextDigest $shaderLines) -cne $trainerState.shaders) { throw 'Shaders changed during staging.' }
    $ini = Join-Path $stage 'training.ini'
    $config = @('[display]','resolution = 1920x1080','upscaler = fsr','mode = balanced','[frame]','generation = off')
    [IO.File]::WriteAllLines($ini,[string[]]$config)
    $environment = @{}
    foreach ($entry in Get-ChildItem Env:) {
        if ($entry.Name -match '^(LARP_|BIGGOOSE_|VODKA_|FUSION_|LLVM_PROFILE_)') { $environment[$entry.Name]=$null }
    }
    $environment['FUSION_CONFIG'] = $ini
    $environment['LARP_GAME_DIR'] = [IO.Path]::GetDirectoryName($exe)
    $environment['LARP_PRELOAD'] = '0'
    $environment['LLVM_PROFILE_FILE'] = "$runDir\%m-%p.profraw"
    Invoke-Isolated $environment $stage {
        & $staged run --execute --console $Console $exe
        if ($LASTEXITCODE) { throw "PGO training failed ($LASTEXITCODE)." }
    }
    if ((Get-InputDigest) -cne $key -or (Get-FileHash -LiteralPath $trainer).Hash -cne $binaryHash) {
        throw 'Source or trainer changed during training.'
    }
    $raw = @(Get-ChildItem -LiteralPath $runDir -File -Filter '*.profraw' | Sort-Object Name)
    if (!$raw.Count -or @($raw | Where-Object Length -eq 0).Count) { throw 'No complete training data.' }
    Write-Metadata $sample @{key=$key; release=$buildId; target=$target; cpu=$Cpu; trainer=$binaryHash; run=$run
      console=$Console;names=@($raw.Name); hashes=@($raw | ForEach-Object { (Get-FileHash -LiteralPath $_.FullName).Hash })}
    Write-Output $sample
    return
}

if (!$dxc) { throw 'Set DXC to the x64 DirectX Shader Compiler.' }
$flags = @("-Ctarget-cpu=$Cpu","--remap-path-prefix=$env:USERPROFILE=home","--remap-path-prefix=$repo=project")
if ($Action -eq 'instrument') { $flags += "-Cprofile-generate=$root\untracked" }
if ($Action -eq 'optimize') { $flags += "-Cprofile-use=$profile" }
$settings = @{
    PATH="$rust\bin;$env:PATH"; RUSTC=$compiler; DXC=$dxc; RUSTFLAGS=$null; LLVM_PROFILE_FILE=$null
    RUSTC_WRAPPER=$null; RUSTC_WORKSPACE_WRAPPER=$null; CARGO_INCREMENTAL='0'
    CARGO_ENCODED_RUSTFLAGS=($flags -join [char]31)
    VODKA_BUILD_ID="$buildId-local-$Cpu-$Action"; CARGO_PROFILE_RELEASE_LTO='fat'
    CARGO_PROFILE_RELEASE_CODEGEN_UNITS='1'; CARGO_PROFILE_RELEASE_DEBUG='0'
    LARP_OPUS_SRC='../../third-party/opus-1.5.2'; LARP_DEFLATE_SRC='../../third-party/libdeflate-1.27'
}
Invoke-Isolated $settings $src {
    & "$rust\bin\cargo.exe" build --locked --release --target $target --target-dir $targetDir -p larp --bin vodka
    if ($LASTEXITCODE) { throw "Optimized build failed ($LASTEXITCODE)." }
}
if ((Get-InputDigest) -cne $key) { throw 'Source changed during compilation. Rerun this step.' }
if ($Action -eq 'optimize' -and ($profileHash -cne (Get-FileHash -LiteralPath $profile).Hash -or
        $sampleHash -cne (Get-FileHash -LiteralPath $sample).Hash)) {
    throw 'Training data changed during compilation. Rerun Merge and Optimize.'
}
Write-Metadata (Join-Path $targetDir 'local-build.json') (Get-LocalBuild $targetDir $kind $profileHash)
Write-Output (Get-Item -LiteralPath "$targetDir\$target\release\vodka.exe").FullName
