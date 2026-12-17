# Full regression in an isolated staging directory. Requires PowerShell 7,
# the SDK used for launcher builds, Edge, node and playwright-core.
[CmdletBinding()] param(
    [Parameter(Mandatory=$true)][string]$Distribution,
    [string]$NodeModules
)
$ErrorActionPreference='Stop'
$source=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$dist=(Resolve-Path -LiteralPath $Distribution).Path
$parent=(Resolve-Path -LiteralPath (Join-Path $source '../build-temp')).Path
$name='amd-matrix-'+[Guid]::NewGuid().ToString('N')
$stage=New-Item -ItemType Directory -Path (Join-Path $parent $name)
$oldNode=$env:NODE_PATH
$oldTemp=$env:TEMP
$oldTmp=$env:TMP
try {
    if ($NodeModules) { $env:NODE_PATH=(Resolve-Path -LiteralPath $NodeModules).Path }
    $env:TMP=$env:TEMP=$stage.FullName
    $refs=@('Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll') | ForEach-Object {
        $copy=Copy-Item -LiteralPath (Join-Path $dist "launcher/$_") -Destination $stage.FullName -PassThru
        "/reference:$($copy.FullName)"
    }
    $refs += & (Join-Path $source 'uri-references.ps1')
    $refs += & (Join-Path $source 'update-references.ps1')
    $sources=@('Integration.cs','Launcher.cs','Desktop.cs','Transfers.cs','Advanced.cs','DeviceOptions.cs','LiveLog.cs','tests/AmdMatrix.cs') |
        ForEach-Object {Join-Path $source $_}
    $csc=Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
    $exe=Join-Path $stage.FullName 'AdapterTest.exe'
    & $csc /nologo /optimize+ /target:exe /main:AdapterTest /platform:x64 "/out:$exe" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll /reference:System.Xml.Linq.dll @refs $sources
    if($LASTEXITCODE){throw 'AdapterTest compile failed.'}
    & $exe $dist
    if($LASTEXITCODE){throw 'Native adapter matrix failed.'}
    & node (Join-Path $source 'tests/amd-matrix.cjs') (Join-Path $stage.FullName 'adapters.json')
    if($LASTEXITCODE){throw 'UI adapter matrix failed.'}
} finally {
    $env:NODE_PATH=$oldNode
    $env:TEMP=$oldTemp
    $env:TMP=$oldTmp
    $target=(Resolve-Path -LiteralPath $stage.FullName).Path
    if((Split-Path $target -Parent) -eq $parent.TrimEnd('\') -and (Split-Path $target -Leaf) -eq $name -and
       ((Get-Item -LiteralPath $target).Attributes -band [IO.FileAttributes]::ReparsePoint) -eq 0) {
        Remove-Item -LiteralPath $target -Recurse -Force
    }
}
