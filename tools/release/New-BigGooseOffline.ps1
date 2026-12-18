# Wrap an existing signed release for transfer on a cloud drive or USB stick.
# No private key is needed. The launcher verifies both the signature and the ZIP.
[CmdletBinding()]param([Parameter(Mandatory)][string]$Release,[Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$root=(Resolve-Path -LiteralPath $Release).Path
$manifest=Join-Path $root 'update.json'
$info=Get-Content -LiteralPath $manifest -Raw -Encoding UTF8|ConvertFrom-Json
if($info.product -cne 'BigGoose' -or $info.asset -cnotmatch '^BigGoose-v\d+\.\d+(\.\d+)?-windows-x64\.zip$'){throw 'Unexpected release.'}
$package=Join-Path $root $info.asset
$signature=Join-Path $root 'update.json.sig'
if((Get-Item -LiteralPath $signature).Length -ne 384 -or (Get-Item -LiteralPath $package).Length -ne $info.size -or
   (Get-FileHash -LiteralPath $package -Algorithm SHA256).Hash -ne $info.sha256){throw 'Missing signature or mismatched ZIP.'}
$path=[IO.Path]::GetFullPath($Destination)
if([IO.Path]::GetExtension($path) -ne '.zip'){throw 'Choose a new ZIP filename.'}
$zip=[IO.Compression.ZipFile]::Open($path,[IO.Compression.ZipArchiveMode]::Create)
try {
    foreach($file in $manifest,$signature,$package){
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$file,[IO.Path]::GetFileName($file),[IO.Compression.CompressionLevel]::NoCompression)
    }
} finally { $zip.Dispose() }
Get-FileHash -LiteralPath $path -Algorithm SHA256