[CmdletBinding()]param([Parameter(Mandatory)][string]$Distribution)
$ErrorActionPreference='Stop'
$project=(Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$trial=Join-Path $project ('build-temp/webview-'+[guid]::NewGuid().ToString('N')+'/build-temp/bg2-test')
if (!$env:LARP_GAME_DIR -or !(Test-Path -LiteralPath (Join-Path $env:LARP_GAME_DIR 'game_scarlett_master.exe'))) {
    throw 'Set LARP_GAME_DIR to the game folder for the startup checks. This test does not start the game.'
}
$original=(Resolve-Path -LiteralPath $Distribution).Path
if (!(Test-Path -LiteralPath (Join-Path $original 'launcher/build.sha256'))) { throw 'Choose the extracted BigGoose 2.2 distribution.' }
foreach($item in 'data','cache','logs','migration-backups','launcher-data'){
    if(Test-Path -LiteralPath (Join-Path $original $item)){throw 'Use a clean distribution, not an active installation.'}
}
New-Item -ItemType Directory -Path (Split-Path -Parent $trial) -Force | Out-Null
Copy-Item -LiteralPath $original -Destination $trial -Recurse
& (Join-Path $project 'build-launcher.ps1') -Distribution $trial
$ui=Join-Path $trial 'launcher'
$csc=Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$checker=Join-Path $trial 'WebViewChecks.exe'
Copy-Item (Join-Path $trial 'Biggoose.exe.config') "$checker.config" -Force
$uriReferences = & (Join-Path $project 'launcher/uri-references.ps1')
$uriReferences += & (Join-Path $project 'launcher/update-references.ps1')
& $csc /nologo /optimize+ /target:exe /main:WebViewChecks /platform:x64 "/out:$checker" "/reference:$ui/Microsoft.Web.WebView2.Core.dll" "/reference:$ui/Microsoft.Web.WebView2.WinForms.dll" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll /reference:System.Xml.Linq.dll @uriReferences (Join-Path $project 'launcher/Integration.cs') (Join-Path $project 'launcher/Launcher.cs') (Join-Path $project 'launcher/Desktop.cs') (Join-Path $project 'launcher/Transfers.cs') (Join-Path $project 'launcher/Advanced.cs') (Join-Path $project 'launcher/DeviceOptions.cs') (Join-Path $project 'launcher/LiveLog.cs') (Join-Path $PSScriptRoot 'WebViewChecks.cs')
if($LASTEXITCODE){throw 'WebView check build failed.'}
& $checker
if($LASTEXITCODE){throw 'WebView checks failed.'}
