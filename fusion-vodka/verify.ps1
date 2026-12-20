[CmdletBinding()]param([string]$Destination = (Join-Path $PSScriptRoot 'dist'),
    [ValidatePattern('^[0-9a-fA-F]{40}$')][string]$SigningThumbprint)
$ErrorActionPreference='Stop'
$root=$PSScriptRoot
$scratch=(New-Item -ItemType Directory -Force (Join-Path $root 'build-temp')).FullName
$dist=(Resolve-Path -LiteralPath $Destination).Path
$runtime=Join-Path $dist 'vodka.exe'
$baseline=Join-Path $root 'upstream/target/release/vodka.exe'
if ($SigningThumbprint) {
    $baseline=Join-Path $root ('build-temp/signed/'+(Get-FileHash -LiteralPath $baseline).Hash+'/'+$SigningThumbprint+'/vodka.exe')
    foreach ($file in $runtime,(Join-Path $dist 'Biggoose.exe')) {
        $signature=Get-AuthenticodeSignature -LiteralPath $file
        if ($signature.Status -ne 'Valid' -or !$signature.TimeStamperCertificate -or
            $signature.SignerCertificate.Thumbprint -ne $SigningThumbprint) { throw "Invalid publisher or timestamp for $file" }
    }
}
if ((Get-FileHash $runtime).Hash -ne (Get-FileHash $baseline).Hash) { throw 'Runtime differs from the release build.' }
$source=Join-Path $root 'upstream/target/shader-replace'
$target=Join-Path $dist 'shader-replace'
$shaderList=Join-Path $root 'shader-package.ps1'
$files=@(& $shaderList -Directory $source -BuildOutput)
$packaged=@(& $shaderList -Directory $target)
if (Compare-Object $files $packaged -CaseSensitive) { throw 'Shader package file list differs.' }
foreach ($rel in $files) {
    if ((Get-FileHash -LiteralPath (Join-Path $source $rel)).Hash -ne (Get-FileHash -LiteralPath (Join-Path $target $rel)).Hash) { throw "Shader mismatch: $rel" }
}
foreach ($file in 'Biggoose.exe','Biggoose.exe.config','WebView2Loader.dll','licenses/WorldSmith-NOTICE.md','licenses/WorldSmith-LICENSE') {
    if (!(Test-Path -LiteralPath (Join-Path $dist $file) -PathType Leaf)) { throw "Missing $file" }
}
if ((Get-Item (Join-Path $dist 'Biggoose.exe')).VersionInfo.ProductVersion -ne '2.3.4') { throw 'Launcher version mismatch' }
$before=$env:FUSION_CONFIG
try {
    foreach ($id in 'fusion') {
        $env:FUSION_CONFIG=Join-Path $dist "config/$id.ini"
        $out=(& $runtime config 2>&1) -join [Environment]::NewLine
        if ($LASTEXITCODE -ne 0 -or !$out.Contains("Biggoose-2.3.4-vodka-0.7.7-release")) { throw $out }
        foreach ($expected in (Join-Path $dist 'cache'),(Join-Path $dist 'data')) {
            if (!$out.Contains($expected)) { throw "$id did not report $expected" }
        }
        $mode = Select-String -LiteralPath $env:FUSION_CONFIG -Pattern '^\s*mode\s*=\s*([^;#]+)' | Select-Object -First 1
        if ($mode -and $mode.Matches[0].Groups[1].Value.Trim() -ne 'default') {
            if ($out -notmatch '(?m)^\s*LARP_UPSCALER_SCALE=(\d+(?:\.\d+)?)\s*$') { throw "$id did not supply a numeric render scale." }
            $scale = [double]::Parse($Matches[1],[Globalization.CultureInfo]::InvariantCulture)
            if ($scale -lt 0.33 -or $scale -gt 1) { throw "$id supplied an unsupported render scale." }
        }
        $ini=Get-Content -LiteralPath $env:FUSION_CONFIG -Raw
        foreach ($entry in @{'base_fps'='LARP_FRAME_RATE';'generation'='LARP_FRAME_GENERATION';'generator'='LARP_FRAME_GENERATOR';'upscaler'='LARP_UPSCALER'}.GetEnumerator()) {
            $key=$entry.Key; $name=$entry.Value
            $configured=[regex]::Match($ini,"(?mi)^\s*$key\s*=\s*([^\s;#]+)").Groups[1].Value
            if ($configured -and $configured -notin 'default','auto' -and !$out.Contains("$name=$configured")) { throw "$id did not apply $name=$configured. Check external overrides." }
        }
        $out | Set-Content -Encoding utf8 (Join-Path $root "build-temp/$id-config.log")
        Write-Output "$id passed"
    }
} finally { $env:FUSION_CONFIG=$before }
Write-Output "Verified binary and $($files.Count) matching shader package files."

$spec = Get-Content -Raw (Join-Path $root 'upstream/scripts/get-runtimes.ps1')
$opt=Join-Path $dist 'launcher/optional.sha256'
if((Get-FileHash $opt).Hash -ne 'A473CB8475AA4A323F0E36EF014CB69859F0D8C25725F8D31CACA5B3DC8C5BA0'){throw 'Optional manifest differs.'}
foreach ($entry in Get-Content -LiteralPath $opt){
    $file,$digest=$entry.Split('|')
    if((Get-FileHash -LiteralPath (Join-Path $dist $file)).Hash -ne $digest){throw "Mismatch: $file"}
}
foreach ($section in 'SDL3','Streamline','XeSS') {
    $block = [regex]::Match($spec,"(?ms)^    ${section} = @\{.*?^    \}").Value
    $pins = [regex]::Matches($block,"New-RuntimeFile '([^']+)' '([a-fA-F0-9]{64})'")
    if (!$pins.Count) { throw "Missing upstream pins for $section" }
    $folder = if ($section -eq 'SDL3') {$dist} else {Join-Path $dist $section}
    foreach ($pin in $pins) {
        $file = Join-Path $folder $pin.Groups[1].Value
        if ((Get-FileHash $file).Hash -ne $pin.Groups[2].Value) { throw "Component mismatch: $file" }
    }
}
foreach ($ui in Get-ChildItem (Join-Path $root 'launcher/ui') -File) {
    if ((Get-FileHash $ui.FullName).Hash -ne (Get-FileHash (Join-Path $dist "launcher/$($ui.Name)")).Hash) { throw "Launcher UI mismatch: $($ui.Name)" }
}
$fixture = (New-Item -ItemType Directory (Join-Path $scratch ('fusion-vodka-check-'+[guid]::NewGuid().ToString('N')))).FullName
try {
    $checker = Join-Path $fixture 'IntegrationChecks.exe'
    $csc = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
    & $csc /nologo /platform:x64 /reference:System.Xml.Linq.dll "/out:$checker" (Join-Path $root 'launcher/Integration.cs') (Join-Path $root 'launcher/tests/IntegrationChecks.cs')
    if ($LASTEXITCODE) { throw 'Integration check build failed.' }
    & $checker $fixture $dist
    if ($LASTEXITCODE) { throw 'Integration checks failed.' }
    $transfer = Join-Path $fixture 'TransferChecks.exe'
    & $csc /nologo /platform:x64 /reference:System.Web.Extensions.dll "/out:$transfer" (Join-Path $root 'launcher/Transfers.cs') (Join-Path $root 'launcher/tests/TransferChecks.cs')
    if ($LASTEXITCODE) {throw 'Transfer check build failed.'}
    & $transfer
    if ($LASTEXITCODE) {throw 'Transfer tests failed.'}
} finally {
    foreach ($name in 'TransferChecks.exe','IntegrationChecks.exe','game_scarlett_master.exe','layout_test_xs.xml','one.bin','MicrosoftGame.Config','appdata0.rpf','data/ttdb/graphics/ttdb_graphics.ttpf') {
        $path=Join-Path $fixture $name
        if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path }
    }
    foreach($sub in 'data/ttdb/graphics','data/ttdb','data'){
        $path=Join-Path $fixture $sub
        if(Test-Path -LiteralPath $path){[IO.Directory]::Delete($path)}
    }
    [IO.Directory]::Delete($fixture)
}
& (Join-Path $root 'launcher/tests/RunLogChecks.ps1') -WebViewDirectory (Join-Path $dist 'launcher')
& (Join-Path $root 'launcher/tests/WebViewRecovery.ps1') -Distribution $dist
& (Join-Path $root 'launcher/tests/UpdateChecks.ps1') -Distribution $dist
foreach($removed in 'performance.js','performance.css','metrics.js'){
    if(Test-Path -LiteralPath (Join-Path $dist ('launcher/'+$removed))){throw ('Obsolete launcher asset '+$removed)}
}
Write-Output 'SDL3, Streamline, launcher UI and integration checks passed.'
if (Get-Command node -ErrorAction SilentlyContinue) {
    node (Join-Path $root 'launcher/tests/vodka-contract.cjs')
    if ($LASTEXITCODE) {throw 'Vodka settings coverage changed.'}
    foreach($script in 'app.js','desktop.js','controls.js','language.js','workspace.js','activity.js','keymap.js','advanced.js','device-options.js','session-log.js','updates.js','settings-history.js'){
        node --check (Join-Path $dist ('launcher/'+$script))
        if ($LASTEXITCODE) {throw ('Script failed '+$script)}
    }
    node (Join-Path $root 'launcher/tests/metrics.cjs')
    if ($LASTEXITCODE) { throw 'Timing tests failed.' }
} else { Write-Warning 'Node.js unavailable. Skipped launcher script and metrics checks.' }
