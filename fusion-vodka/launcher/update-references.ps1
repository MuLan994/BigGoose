# The standalone updater shares verification code, but contains no browser,
# download client or network configuration. Keep the helper out of the ZIP root.
[CmdletBinding()]param([switch]$BuildWorker,[scriptblock]$SignBinary)
$ErrorActionPreference='Stop'
$common=@('/reference:System.IO.Compression.dll',"/resource:$PSScriptRoot/UpdateKey.xml,BigGoose.UpdateKey.xml",
    (Join-Path $PSScriptRoot 'UpdateTrust.cs'),(Join-Path $PSScriptRoot 'UpdateTransaction.cs'))
if($BuildWorker) {
    $csc=Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
    $folder=[IO.Directory]::CreateDirectory((Join-Path $PSScriptRoot '../build-temp')).FullName
    $worker=Join-Path $folder ('worker-'+[guid]::NewGuid().ToString('N')+'.exe')
    $messages=& $csc /nologo /optimize+ /target:winexe /platform:x64 "/out:$worker" /reference:System.Web.Extensions.dll /reference:System.Windows.Forms.dll @common (Join-Path $PSScriptRoot 'UpdateWorker.cs')
    if($LASTEXITCODE){throw "Updater compilation failed. $messages"}
    if ($SignBinary) { & $SignBinary $worker }
    "/resource:$worker,BigGoose.Update.exe"
}
$common
"/resource:$PSScriptRoot/ui/update-notes.json,BigGoose.UpdateNotes.json"
Join-Path $PSScriptRoot 'UpdateFeed.cs'
Join-Path $PSScriptRoot 'ReleaseDownload.cs'
Join-Path $PSScriptRoot 'LauncherUpdates.cs'
Join-Path $PSScriptRoot 'Addons.cs'
Join-Path $PSScriptRoot 'ModKeys.cs'
