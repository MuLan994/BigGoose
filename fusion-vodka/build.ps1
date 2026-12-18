[CmdletBinding()]param()
$ErrorActionPreference = 'Stop'
$project = $PSScriptRoot
$env:Path = "$env:USERPROFILE\.cargo\bin;$env:Path"
$env:VODKA_BUILD_ID = 'Biggoose-2.3.2-vodka-0.7.7-release'
$env:BIGGOOSE_PORTABLE_BUILD = '1'
$env:RUSTFLAGS = "-C target-cpu=x86-64-v3 --remap-path-prefix=$env:USERPROFILE=home --remap-path-prefix=$([IO.Path]::GetFullPath((Join-Path $project '..')))=project"
$env:LARP_OPUS_SRC="../../third-party/opus-1.5.2"
$env:LARP_DEFLATE_SRC="../../third-party/libdeflate-1.27"
$env:CARGO_ENCODED_RUSTFLAGS = $null
$env:CARGO_PROFILE_RELEASE_LTO = 'fat'
$env:CARGO_PROFILE_RELEASE_CODEGEN_UNITS = '1'
$env:CARGO_PROFILE_RELEASE_DEBUG = '0'
$env:TMP = $env:TEMP = (New-Item -ItemType Directory -Force (Join-Path $project 'build-temp')).FullName
if (!$env:DXC) {
    $sdk = Get-ChildItem "${env:ProgramFiles(x86)}/Windows Kits/10/bin/*/x64/dxc.exe" | Sort-Object { [version]$_.Directory.Parent.Name } -Descending | Select-Object -First 1
    if (!$sdk) { throw 'Set DXC to the x64 DirectX Shader Compiler.' }
    $env:DXC = $sdk.FullName
}
Push-Location (Join-Path $project 'upstream')
try {
    cargo build --locked --release -p larp --bin vodka
    if ($LASTEXITCODE) { throw "Cargo build failed ($LASTEXITCODE)." }
} finally { Pop-Location }
