[CmdletBinding()] param([Parameter(Mandatory)][string]$Distribution,[switch]$Online,[string]$OfflineBundle,[string]$ModBundles,[string]$Extras,[string]$PackFile,[string]$PluginArchives)
$ErrorActionPreference='Stop'
$source=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$ui=(Resolve-Path -LiteralPath (Join-Path $Distribution 'launcher')).Path
$parent=(Resolve-Path -LiteralPath ([IO.Path]::GetTempPath())).Path
$name='Biggoose-AddonChecks-'+[Guid]::NewGuid().ToString('N')
$dir=[IO.Directory]::CreateDirectory((Join-Path $parent $name)).FullName
$old=$env:TEMP,$env:TMP
try {
    $env:TEMP=$env:TMP=$dir
    $exe=Join-Path $dir 'AddonChecks.exe'
    $csc=Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
    $sources=@('Integration.cs','Launcher.cs','Desktop.cs','Transfers.cs','Advanced.cs','DeviceOptions.cs','LiveLog.cs','tests/AddonChecks.cs') | ForEach-Object {Join-Path $source $_}
    $refs=& (Join-Path $source 'uri-references.ps1')
    $refs+=& (Join-Path $source 'update-references.ps1')
    & $csc /nologo /optimize+ /target:exe /main:AddonChecks /platform:x64 "/out:$exe" "/reference:$ui\Microsoft.Web.WebView2.Core.dll" "/reference:$ui\Microsoft.Web.WebView2.WinForms.dll" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll /reference:System.Xml.Linq.dll @refs $sources
    if($LASTEXITCODE){throw 'AddonChecks compile failed.'}
    & $exe
    if($LASTEXITCODE){throw 'AddonChecks failed.'}
    $pack=Join-Path $ui "offline-mods.zip"
    if($PackFile){$pack=(Resolve-Path -LiteralPath $PackFile).Path}
    if(Test-Path -LiteralPath $pack){
        & $exe --pack $pack
        if($LASTEXITCODE){throw 'Offline mod checks failed.'}
    }
    if($PluginArchives){
        & $exe --plugins (Resolve-Path -LiteralPath $PluginArchives).Path
        if($LASTEXITCODE){throw 'Plugin archive checks failed.'}
    }
    if($Extras){
        & $exe --extras (Resolve-Path -LiteralPath $Extras).Path
        if($LASTEXITCODE){throw 'Extra mod checks failed.'}
    }
    if($ModBundles){
        & $exe --bundles (Resolve-Path -LiteralPath $ModBundles).Path
        if($LASTEXITCODE){throw 'Mod bundle checks failed.'}
    }
    if($OfflineBundle){
        & $exe --offline-update $OfflineBundle
        if($LASTEXITCODE){throw 'Offline bundle checks failed.'}
    }
    if($Online){
        foreach($case in '--online','--blackwell','--update'){
            & $exe $case
            if($LASTEXITCODE){throw "AddonChecks $case failed."}
        }
    }
} finally {
    $env:TEMP,$env:TMP=$old
    $resolved=(Resolve-Path -LiteralPath $dir).Path
    if((Split-Path $resolved -Parent) -eq $parent.TrimEnd('\') -and (Split-Path $resolved -Leaf) -eq $name -and
       ((Get-Item -LiteralPath $resolved).Attributes -band [IO.FileAttributes]::ReparsePoint) -eq 0){
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
