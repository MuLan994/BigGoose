[CmdletBinding()] param([string]$WebViewDirectory)
$ErrorActionPreference='Stop'
$source=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
if(!$WebViewDirectory){$WebViewDirectory=Join-Path $source '../build-temp/bg2-test/launcher'}
$libs=@('Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll') | ForEach-Object {
    (Resolve-Path -LiteralPath (Join-Path $WebViewDirectory $_)).Path
}
$name='Biggoose-RunLog-'+[Guid]::NewGuid().ToString('N')
$parent=(Resolve-Path -LiteralPath ([IO.Path]::GetTempPath())).Path
$dir=New-Item -ItemType Directory -Path (Join-Path $parent $name)
try {
    $exe=Join-Path $dir.FullName 'RunLogTest.exe'
    Copy-Item -LiteralPath $libs -Destination $dir.FullName
    $csc=Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
    $sources=@('Integration.cs','Launcher.cs','Desktop.cs','Transfers.cs','Advanced.cs','DeviceOptions.cs','LiveLog.cs','tests/RunLogChecks.cs') | ForEach-Object {Join-Path $source $_}
    $uriReferences = & (Join-Path $source 'uri-references.ps1')
    $uriReferences += & (Join-Path $source 'update-references.ps1')
    & $csc /nologo /optimize+ /target:exe /main:RunLogTest /platform:x64 "/out:$exe" "/reference:$($libs[0])" "/reference:$($libs[1])" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll /reference:System.Xml.Linq.dll @uriReferences $sources
    if($LASTEXITCODE){throw 'RunLogTest compile failed.'}
    & $exe
    if($LASTEXITCODE){throw 'RunLogTest failed.'}
} finally {
    $resolved=(Resolve-Path -LiteralPath $dir.FullName).Path
    if((Split-Path $resolved -Parent) -eq $parent.TrimEnd('\') -and (Split-Path $resolved -Leaf) -eq $name -and
        ((Get-Item -LiteralPath $resolved).Attributes -band [IO.FileAttributes]::ReparsePoint) -eq 0) {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
