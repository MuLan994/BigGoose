# Build in a disposable copy of the Windows release so the redistributables,
# artwork and WebView2 assemblies stay outside the source repository.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Distribution,
    [switch]$UseBuiltRuntime,
    [ValidatePattern('^[0-9a-fA-F]{40}$')][string]$SigningThumbprint,
    [uri]$TimestampServer='https://timestamp.digicert.com'
)
$ErrorActionPreference = 'Stop'
$dist = (Resolve-Path -LiteralPath $Distribution).Path
$ui = Join-Path $dist 'launcher'
$src = Join-Path $PSScriptRoot 'launcher'
$exe = Join-Path $dist 'Biggoose.exe'
$manifest = Join-Path $ui 'build.sha256'
# Publisher signatures never use the update-feed private key.
$signBinary=$null
if ($SigningThumbprint) {
    if (!$UseBuiltRuntime) { throw 'Only sign locally built binaries.' }
    if (!$TimestampServer.IsAbsoluteUri -or $TimestampServer.Scheme -ne 'https') { throw 'Use an HTTPS timestamp server.' }
    $identity=Get-Item -LiteralPath "Cert:\CurrentUser\My\$SigningThumbprint" -ErrorAction SilentlyContinue
    if (!$identity -or !$identity.HasPrivateKey -or $identity.NotBefore -gt (Get-Date) -or $identity.NotAfter -lt (Get-Date) -or
        '1.3.6.1.5.5.7.3.3' -notin $identity.EnhancedKeyUsageList.ObjectId.Value) {
        throw 'A valid code-signing certificate with a private key is required in CurrentUser\My.'
    }
    $kits=Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Windows Kits/10/bin'
    $signTool=Get-ChildItem "$kits/*/x64/signtool.exe" | Sort-Object { [version]$_.Directory.Parent.Name } -Descending | Select-Object -First 1
    if (!$signTool) { throw 'Install Windows SDK SignTool to sign this build.' }
    $signBinary={
        param([string]$File)
        & $signTool.FullName sign /sha1 $SigningThumbprint /fd SHA256 /tr $TimestampServer.AbsoluteUri /td SHA256 $File | Out-Host
        if ($LASTEXITCODE) { throw "Signing failed for $File." }
        & $signTool.FullName verify /pa /tw $File | Out-Host
        if ($LASTEXITCODE) { throw "SignTool verification failed for $File." }
        $signature=Get-AuthenticodeSignature -LiteralPath $File
        if ($signature.Status -ne 'Valid' -or !$signature.TimeStamperCertificate -or
            $signature.SignerCertificate.Thumbprint -ne $SigningThumbprint) { throw "Signature verification failed for $File." }
    }.GetNewClosure()
}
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
        throw 'The shader set does not match the 2.3 distribution.'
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
# The managed fallback is executable code. Pin the actual redistributables,
# not just their version strings, before embedding them in the launcher.
$sdkHashes = @{
    Core = '43319ABB99F77A74CC7E05C987E8E3DC9029BFD95BB2BBB9EEF61C4976998313'
    WinForms = 'AD7FA76950F997368C17E8CC83CBAA2E75F8F9B4E66AD793CED7DB82CB66CAEC'
}
$catalogResources = foreach ($name in 'vehicles.txt','vehicle-names.txt','ped-models.tsv','Kerosene-LICENSE.txt') {
    "/resource:$(Join-Path $src "catalogs/$name"),catalog.$name"
}
$browserResources = foreach ($component in 'Core','WinForms') {
    $name = "Microsoft.Web.WebView2.$component.dll"
    $file = Join-Path $ui $name
    if ((Get-FileHash -Algorithm SHA256 -LiteralPath $file).Hash -ne $sdkHashes[$component]) {
        throw "Unexpected WebView2 SDK component: $name"
    }
    "/resource:$file,$name"
}
$updates = & (Join-Path $src 'update-references.ps1') -BuildWorker -SignBinary $signBinary
& $csc /nologo /optimize+ /target:winexe /platform:x64 "/win32icon:$src/Biggoose.ico" "/out:$exe" `
    "/reference:$ui/Microsoft.Web.WebView2.Core.dll" "/reference:$ui/Microsoft.Web.WebView2.WinForms.dll" `
    /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll `
    /reference:System.Xml.Linq.dll @uriReferences @browserResources @catalogResources $sources @updates
if ($LASTEXITCODE) { throw 'Launcher compilation failed.' }
Copy-Item -LiteralPath (Join-Path $src 'Biggoose.exe.config') -Destination $dist -Force
Get-ChildItem -LiteralPath (Join-Path $src 'ui') -File | Copy-Item -Destination $ui -Force
if ($UseBuiltRuntime) {
    Copy-Item -LiteralPath $runtime -Destination (Join-Path $dist 'vodka.exe') -Force
    foreach ($relative in $built) {
        Copy-Item -LiteralPath (Join-Path $shaders $relative) -Destination (Join-Path $target $relative) -Force
    }
}
if ($signBinary) {
    & $signBinary $exe
    $runtimeCopy=Join-Path $dist 'vodka.exe'
    $original=(Get-FileHash -LiteralPath $runtime).Hash
    if ((Get-FileHash -LiteralPath $runtimeCopy).Hash -ne $original) { throw 'Runtime changed before signing.' }
    & $signBinary $runtimeCopy
    $signedDir=Join-Path $PSScriptRoot ('build-temp/signed/'+$original+'/'+$SigningThumbprint)
    [void][IO.Directory]::CreateDirectory($signedDir)
    Copy-Item -LiteralPath $runtimeCopy -Destination (Join-Path $signedDir 'vodka.exe') -Force
}
# Desktop.cs accepts root shader files only. verify.ps1 also hashes subdirectories.
$files = @((Get-Item -LiteralPath $exe),(Get-Item -LiteralPath (Join-Path $dist 'vodka.exe'))) +
    @(Get-ChildItem -LiteralPath (Join-Path $dist 'shader-replace') -File | Sort-Object Name)
$checks = foreach ($file in $files) {
    [IO.Path]::GetRelativePath($dist,$file.FullName).Replace('\','/')+'|'+(Get-FileHash -LiteralPath $file.FullName).Hash
}
[IO.File]::WriteAllLines($manifest,[string[]]$checks)
Write-Output "Built $exe and recorded $($checks.Count) file hashes."
$inventory=Join-Path $ui 'update-files.sha256'
$records=foreach($file in (Get-ChildItem -LiteralPath $dist -Recurse -File -Force | Sort-Object FullName)){
    $path=[IO.Path]::GetRelativePath($dist,$file.FullName).Replace('\','/')
    if($path -in 'launcher/update-files.sha256','config/fusion.ini'){continue}
    if($file.Attributes -band [IO.FileAttributes]::ReparsePoint){throw "Unsafe file $path"}
    $path+'|'+(Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
}
[IO.File]::WriteAllLines($inventory,[string[]]$records,[Text.UTF8Encoding]::new($false))
