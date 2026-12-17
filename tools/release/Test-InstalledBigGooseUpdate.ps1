#requires -Version 7.0
# Opt-in desktop test. Run with a trusted, unused distribution on Windows.
# Uses disposable launchers and keys. It never replaces the provided files.
[CmdletBinding()]param([Parameter(Mandatory)][string]$Distribution)
$ErrorActionPreference='Stop'
$fv=(Resolve-Path -LiteralPath "$PSScriptRoot/../../fusion-vodka").Path
$inputDir=(Resolve-Path -LiteralPath $Distribution).Path
$dir=[IO.Directory]::CreateDirectory("$fv/build-temp/ui-update-$([guid]::NewGuid().ToString('N'))").FullName
$src=Join-Path $dir 'launcher'
$next=Join-Path $dir 'candidate'
$old=Join-Path $dir '安装 2.1'
$work=Join-Path $old '.biggoose-update'
$secret=Join-Path $dir 'temporary.dpapi'
$public=Join-Path $src 'UpdateKey.xml'
$utf8=[Text.UTF8Encoding]::new($false)
$exe=Join-Path $old 'Biggoose.exe'
$version=[version][Diagnostics.FileVersionInfo]::GetVersionInfo("$inputDir/Biggoose.exe").FileVersion
if($version.Revision -lt 0 -or $version.Revision -ge 65534){throw 'Expected four-part build version'}
$new=[version]::new($version.Major,$version.Minor,$version.Build,($version.Revision+1))
$tag='v'+$version.ToString($(if($version.Build){3}else{2}))
foreach($item in 'config/fusion.ini','launcher/update-files.sha256','Biggoose.exe.config'){
    if(![IO.File]::Exists("$inputDir/$item")){throw "Incomplete clean distribution: $item"}
}
if(!(Select-String -LiteralPath "$inputDir/config/fusion.ini" -Pattern '^\s*game_dir\s*=\s*\.\\Game\s*$' -Quiet)){
    throw 'Use a clean distribution with the portable configuration'
}
foreach($file in Get-ChildItem -LiteralPath $inputDir -Force -Recurse){
    if($file.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Unexpected link in test source'}
}
try {
    foreach($name in 'launcher','shader-package.ps1','build-launcher.ps1'){
        Copy-Item -LiteralPath "$fv/$name" -Destination $dir -Recurse
    }
    $rs='upstream/crates/larp-gpu/src'
    [void][IO.Directory]::CreateDirectory("$dir/$rs")
    Copy-Item -LiteralPath "$fv/$rs/retired_shaders.rs" -Destination "$dir/$rs"
    $rsa=[Security.Cryptography.RSA]::Create(3072)
    try {
        $bytes=$rsa.ExportPkcs8PrivateKey()
        [IO.File]::WriteAllBytes($secret,[Security.Cryptography.ProtectedData]::Protect($bytes,$null,'CurrentUser'))
        [IO.File]::WriteAllText($public,$rsa.ToXmlString($false),$utf8)
    } finally {
        if($bytes){[Array]::Clear($bytes,0,$bytes.Length)}
        $rsa.Dispose()
    }
    Copy-Item -LiteralPath $inputDir -Destination $old -Recurse
    & "$dir/build-launcher.ps1" -Distribution $old
    if([Diagnostics.FileVersionInfo]::GetVersionInfo($exe).FileVersion -ne $version.ToString()){throw 'Source version mismatch'}
    Copy-Item -LiteralPath $old -Destination $next -Recurse
    $file="$src/Launcher.cs"
    $text=[IO.File]::ReadAllText($file)
    $marker='AssemblyFileVersion("'+$version+'")'
    if(!$text.Contains($marker)){throw 'Missing version attribute'}
    [IO.File]::WriteAllText($file,$text.Replace($marker,'AssemblyFileVersion("'+$new+'")'),$utf8)
    & "$dir/build-launcher.ps1" -Distribution $next
    $null=& "$PSScriptRoot/New-BigGooseUpdate.ps1" -Distribution $next -OutputDirectory "$dir/out" -Tag $tag -SigningKeyPath $secret -PublicKeyPath $public
    [void][IO.Directory]::CreateDirectory($work)
    foreach($name in 'update.json','update.json.sig'){[IO.File]::Copy("$dir/out/$name","$work/$name")}
    [IO.File]::Copy("$dir/out/BigGoose-$tag-windows-x64.zip","$work/package.zip")
    $bundle=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($exe))
    $stream=$bundle.GetManifestResourceStream('BigGoose.Update.exe')
    $helper=Join-Path $work 'BigGoose.Update.exe'
    $target=[IO.File]::Open($helper,[IO.FileMode]::CreateNew)
    try{$stream.CopyTo($target)}finally{$stream.Dispose();$target.Dispose()}
    $personal=@('data/probe.txt','cache/probe.txt','config/bindings.ini')
    foreach($name in $personal){
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName("$old/$name"))
        [IO.File]::WriteAllText("$old/$name",'preserved')
    }
    [IO.File]::AppendAllText("$old/config/fusion.ini",[Environment]::NewLine+'; preserved')
    $cfg=(Get-FileHash -LiteralPath "$old/config/fusion.ini").Hash
    # Reproduce the old launcher exiting before the helper looks up its PID.
    $previous=[Diagnostics.ProcessStartInfo]::new($exe)
    $previous.WorkingDirectory=$old
    $previous.UseShellExecute=$false
    $previous.WindowStyle='Hidden'
    $previous.Environment['WEBVIEW2_USER_DATA_FOLDER']="$dir/previous-view"
    [void]$previous.Environment.Remove('BIGGOOSE_UPDATE_PROBE')
    $p=[Diagnostics.Process]::Start($previous)
    [void]$p.WaitForInputIdle(6000)
    if($p.HasExited){throw 'Old launcher exited unexpectedly'}
    [void]$p.CloseMainWindow()
    if(!$p.WaitForExit(5000)){$p.Kill();[void]$p.WaitForExit(3000)}
    $start=[Diagnostics.ProcessStartInfo]::new($helper,"install $($p.Id) en")
    $p.Dispose()
    $start.UseShellExecute=$false
    $start.WindowStyle='Hidden'
    $start.WorkingDirectory=$work
    $start.Environment['WEBVIEW2_USER_DATA_FOLDER']="$dir/webview"
    [void]$start.Environment.Remove('BIGGOOSE_UPDATE_PROBE')
    $worker=[Diagnostics.Process]::Start($start)
    try{
        if(!$worker.WaitForExit(95000)){throw 'Updater timed out'}
        if($worker.ExitCode -ne 0){throw "Updater failed ($($worker.ExitCode))"}
        if([Diagnostics.FileVersionInfo]::GetVersionInfo($exe).FileVersion -ne $new.ToString()){throw 'Wrong installed version'}
        foreach($name in $personal){
            if([IO.File]::ReadAllText("$old/$name") -ne 'preserved'){throw "User file lost: $name"}
        }
        if((Get-FileHash -LiteralPath "$old/config/fusion.ini").Hash -ne $cfg){throw 'Settings changed'}
        if((Get-FileHash "$old/launcher/update-files.sha256").Hash -ne (Get-FileHash "$next/launcher/update-files.sha256").Hash){throw 'Unexpected installed index'}
        foreach($line in [IO.File]::ReadAllLines("$old/launcher/update-files.sha256")){
            $name,$hash=$line.Split('|')
            if((Get-FileHash -LiteralPath "$old/$name").Hash -ne $hash){throw "Installed file mismatch: $name"}
        }
        if((Test-Path -LiteralPath "$work/backup") -or (Test-Path -LiteralPath "$work/package.zip")){throw 'Cleanup incomplete'}
        if(!(Get-Process -Name Biggoose -ErrorAction SilentlyContinue | Where-Object {$_.Path -eq $exe})){throw 'New launcher did not stay running'}
        "PASS: real embedded updater, $version to $new, WebView2 handshake, config, bindings, data, cache and installed hashes."
    } finally{
        foreach($app in Get-Process -Name Biggoose -ErrorAction SilentlyContinue | Where-Object {$_.Path -eq $exe}){
            [void]$app.CloseMainWindow()
            if(!$app.WaitForExit(5000)){$app.Kill();[void]$app.WaitForExit(3000)}
            $app.Dispose()
        }
        if(!$worker.HasExited){$worker.Kill();[void]$worker.WaitForExit(3000)}
        $worker.Dispose()
    }
} finally {
    [IO.File]::Delete($secret)
    # Keep any diagnostic output if a WebView process still owns a file.
    $base=[IO.Path]::GetFullPath("$fv/build-temp").TrimEnd('\')
    if([IO.Path]::GetDirectoryName($dir) -eq $base -and [IO.Path]::GetFileName($dir) -match '^ui-update-[a-f0-9]{32}$'){
        try{Remove-Item -LiteralPath $dir -Force -Recurse}catch{Write-Warning "Test files kept in $dir"}
    }
}
