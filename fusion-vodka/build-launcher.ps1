# Build in a disposable copy of the Windows release so the redistributables,
# artwork and WebView2 assemblies stay outside the source repository.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Distribution,
    [switch]$UseBuiltRuntime
)
$ErrorActionPreference = 'Stop'
$dist = (Resolve-Path -LiteralPath $Distribution).Path
$ui = Join-Path $dist 'launcher'
$src = Join-Path $PSScriptRoot 'launcher'
$exe = Join-Path $dist 'Biggoose.exe'
$manifest = Join-Path $ui 'build.sha256'
foreach ($part in 'Biggoose.exe','vodka.exe','launcher/build.sha256','launcher/cover.png','config/fusion.ini','WebView2Loader.dll') {
    if (!(Test-Path -LiteralPath (Join-Path $dist $part) -PathType Leaf)) { throw "Incomplete distribution: $part" }
}
foreach ($part in 'data','cache','logs','launcher-data','migration-backups') {
    if (Test-Path -LiteralPath (Join-Path $dist $part)) { throw 'Use a fresh, unused copy of the release.' }
}
$runtime = Join-Path $PSScriptRoot 'upstream/target/release/vodka.exe'
$shaders = Join-Path $PSScriptRoot 'upstream/target/shader-replace'
$target = Join-Path $dist 'shader-replace'
$shaderList = Join-Path $PSScriptRoot 'shader-package.ps1'
$packaged = @(& $shaderList -Directory $target)
if ($UseBuiltRuntime) {
    if (!(Test-Path -LiteralPath $runtime -PathType Leaf)) { throw 'Run build.ps1 first.' }
    $built = @(& $shaderList -Directory $shaders -BuildOutput)
    # An original 2.0 distribution predates the tiled water replacement.
    # Allow only this one addition, never a missing or extra shader.
    $water = '6f225b641c5b0708.compute.dxil'
    $delta = @(Compare-Object $packaged $built -CaseSensitive)
    if (!$built.Count -or ($delta.Count -and ($delta.Count -ne 1 -or
        $delta[0].SideIndicator -ne '=>' -or $delta[0].InputObject -cne $water))) {
        throw 'The shader set does not match the 2.1 distribution.'
    }
    if ((Get-FileHash -LiteralPath (Join-Path $shaders $water) -Algorithm SHA256).Hash -ne
        'd13c5620d3c2fcf21b903e8f0fff7253c2f7dfd8bf0160bf2c9c369579517bc7') {
        throw 'Unexpected tiled water shader digest.'
    }
}
$sources = 'Integration.cs','Launcher.cs','Desktop.cs','Transfers.cs','Advanced.cs','DeviceOptions.cs','LiveLog.cs' |
    ForEach-Object { Join-Path $src $_ }
$csc = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$uriReferences = & (Join-Path $src 'uri-references.ps1')
& $csc /nologo /optimize+ /target:winexe /platform:x64 "/win32icon:$src/Biggoose.ico" "/out:$exe" `
    "/reference:$ui/Microsoft.Web.WebView2.Core.dll" "/reference:$ui/Microsoft.Web.WebView2.WinForms.dll" `
    /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll `
    /reference:System.Xml.Linq.dll @uriReferences $sources
if ($LASTEXITCODE) { throw 'Launcher compilation failed.' }
Copy-Item -LiteralPath (Join-Path $src 'Biggoose.exe.config') -Destination $dist -Force
Get-ChildItem -LiteralPath (Join-Path $src 'ui') -File | Copy-Item -Destination $ui -Force
if ($UseBuiltRuntime) {
    Copy-Item -LiteralPath $runtime -Destination (Join-Path $dist 'vodka.exe') -Force
    foreach ($relative in $built) {
        Copy-Item -LiteralPath (Join-Path $shaders $relative) -Destination (Join-Path $target $relative) -Force
    }
}
# Desktop.cs accepts root shader files only. verify.ps1 also hashes subdirectories.
$files = @((Get-Item -LiteralPath $exe),(Get-Item -LiteralPath (Join-Path $dist 'vodka.exe'))) +
    @(Get-ChildItem -LiteralPath (Join-Path $dist 'shader-replace') -File | Sort-Object Name)
$checks = foreach ($file in $files) {
    [IO.Path]::GetRelativePath($dist,$file.FullName).Replace('\','/')+'|'+(Get-FileHash -LiteralPath $file.FullName).Hash
}
[IO.File]::WriteAllLines($manifest,[string[]]$checks)
Write-Output "Built $exe and recorded $($checks.Count) file hashes."
