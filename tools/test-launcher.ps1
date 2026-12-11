Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$package = & (Join-Path $PSScriptRoot 'package-fusion.ps1')
$manifest = Get-Content -LiteralPath (Join-Path $package 'manifest.json') -Raw -Encoding utf8 | ConvertFrom-Json
if ($manifest.version -ne '1.3') { throw "launcher package version mismatch: $($manifest.version)" }
foreach ($entry in $manifest.files) {
    $actual = (Get-FileHash -LiteralPath (Join-Path $package $entry.path) -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($actual -ne $entry.sha256) { throw "package hash mismatch: $($entry.path)" }
}
if (Test-Path -LiteralPath (Join-Path $package 'game_scarlett_master.exe')) { throw 'game file included in package' }
if (Test-Path -LiteralPath (Join-Path $package 'bin/larp.exe')) { throw 'legacy core included in package' }
if (!(Test-Path -LiteralPath (Join-Path $package 'bin/fusion-runtime.exe') -PathType Leaf)) { throw 'fusion core missing from package' }
foreach ($hash in @('926c46bab3b86bd6', '6871d6e4b3ac9a10')) {
    $waterShader = Join-Path $package "bin/shader-replace/$hash.compute"
    if (!(Test-Path -LiteralPath "$waterShader.dxil" -PathType Leaf) -or
        !(Test-Path -LiteralPath "$waterShader.interface" -PathType Leaf)) {
        throw "water shader replacement is incomplete: $hash"
    }
}
$nativeLauncher = Join-Path $package 'BigGoose.exe'
if (!(Test-Path -LiteralPath $nativeLauncher -PathType Leaf)) { throw 'native launcher missing from package' }
if ((Get-Item -LiteralPath $nativeLauncher).VersionInfo.ProductVersion -ne '1.3') { throw 'launcher EXE product version mismatch' }
foreach ($file in @('bin/dlss/nvngx_dlss.dll', 'bin/dlss/nvngx_dlssg.dll',
    'bin/fsr/amd_fidelityfx_loader_dx12.dll', 'bin/fsr/amd_fidelityfx_upscaler_dx12.dll',
    'bin/fsr/amd_fidelityfx_framegeneration_dx12.dll', 'bin/xess/libxess_fg.dll', 'bin/xess/libxell.dll',
    'bin/streamline/sl.interposer.dll', 'bin/streamline/sl.common.dll', 'bin/streamline/sl.dlss_g.dll',
    'bin/streamline/sl.reflex.dll', 'bin/streamline/sl.pcl.dll', 'bin/streamline/Streamline-license.txt',
    'bin/streamline/reflex.license.txt', 'bin/dittosr/amd_fidelityfx_dx12.dll',
    'bin/dittosr/LICENSE', 'bin/dittosr/THIRD-PARTY-NOTICES.md', 'bin/sdl/SDL3.dll', 'bin/sdl/LICENSE.txt')) {
    if (!(Test-Path -LiteralPath (Join-Path $package $file) -PathType Leaf)) { throw "bundled component missing: $file" }
}
if (!(Test-Path -LiteralPath (Join-Path $package 'controls.example.ini') -PathType Leaf)) { throw 'controls example missing from package' }
$agilityCore = Join-Path $package 'bin/D3D12/D3D12Core.dll'
if (!(Test-Path -LiteralPath $agilityCore -PathType Leaf)) { throw 'Agility SDK runtime missing from package' }
if ((Get-Item -LiteralPath $agilityCore).VersionInfo.FileVersion -notmatch '^1\.620\.2\.') { throw 'Agility SDK runtime version mismatch' }
if (!(Test-Path -LiteralPath (Join-Path $package 'licenses/Microsoft-DirectX.txt') -PathType Leaf)) { throw 'Microsoft runtime license missing' }
if (!(Test-Path -LiteralPath (Join-Path $package 'licenses/WorldSmith-NOTICE.md') -PathType Leaf)) { throw 'WorldSmith attribution notice missing' }
if (!(Test-Path -LiteralPath (Join-Path $package 'licenses/WorldSmith-LICENSE') -PathType Leaf)) { throw 'WorldSmith license missing' }
if (Test-Path -LiteralPath (Join-Path $package 'bin/D3D12/d3d12SDKLayers.dll')) { throw 'debug layer included in release package' }
$systemExe = Join-Path $env:SystemRoot 'System32/cmd.exe'
$inspection = & (Join-Path $package 'bin/fusion-runtime.exe') inspect $systemExe 2>&1
if ($LASTEXITCODE -ne 0 -or ($inspection -join "`n") -notmatch 'kind\s+exe') {
    throw "packaged fusion core could not inspect a Windows PE image: $inspection"
}
$fixture = Join-Path $env:TEMP ('fusion-launcher-test-' + [guid]::NewGuid().ToString('N'))
$game = Join-Path $fixture 'game with spaces'
New-Item -ItemType Directory -Path $game -Force | Out-Null
Set-Content -LiteralPath (Join-Path $game 'game_scarlett_master.exe') -Value 'test fixture'
$launcher = Join-Path $package 'launcher.ps1'
$settings = Join-Path $fixture 'settings.json'

function Invoke-NativeLauncher([string[]]$arguments) {
    $start = [Diagnostics.ProcessStartInfo]::new($nativeLauncher)
    $start.WorkingDirectory = $package
    $start.UseShellExecute = $false
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    foreach ($argument in $arguments) { $start.ArgumentList.Add($argument) }
    $process = [Diagnostics.Process]::Start($start)
    $stdout = $process.StandardOutput.ReadToEndAsync()
    $stderr = $process.StandardError.ReadToEndAsync()
    $process.WaitForExit()
    return [pscustomobject]@{ exitCode = $process.ExitCode; output = $stdout.Result.Trim(); error = $stderr.Result.Trim() }
}

$nativeSelfTest = Invoke-NativeLauncher @('--self-test')
if ($nativeSelfTest.exitCode -ne 0 -or $nativeSelfTest.output -ne 'SELF_TEST_OK') { throw "native launcher self-test failed: $($nativeSelfTest.error)" }
$probeName = 'BigGoose.Test.' + [guid]::NewGuid().ToString('N')
$ownerOutput = Join-Path $env:TEMP ($probeName + '.out')
$owner = Start-Process -FilePath $nativeLauncher -ArgumentList @('--instance-probe', $probeName) `
    -WindowStyle Hidden -RedirectStandardOutput $ownerOutput -PassThru
try {
    $ready = $false
    for ($attempt = 0; $attempt -lt 100; $attempt++) {
        if ((Get-Content -LiteralPath $ownerOutput -Raw -ErrorAction SilentlyContinue) -match 'OWNER_READY') {
            $ready = $true
            break
        }
        if ($owner.HasExited) { break }
        Start-Sleep -Milliseconds 100
    }
    if (!$ready) { throw 'single-instance owner did not become ready' }
    $second = Invoke-NativeLauncher @('--instance-probe', $probeName)
    if ($second.exitCode -ne 0 -or $second.output -ne 'SECOND_SIGNALLED') {
        throw 'second launcher instance was not rejected and signalled'
    }
    if (!$owner.WaitForExit(10000) -or $owner.ExitCode -ne 0) {
        throw 'first launcher did not receive the second-instance activation'
    }
} finally {
    if (!$owner.HasExited) { Stop-Process -Id $owner.Id -Force }
    Remove-Item -LiteralPath $ownerOutput -Force -ErrorAction SilentlyContinue
}
$nativeUi = Invoke-NativeLauncher @('--ui-smoke')
if ($nativeUi.exitCode -ne 0 -or $nativeUi.output -notmatch 'inputs=(\d+)' -or [int]$Matches[1] -lt 103) { throw "native launcher UI failed: $($nativeUi.error)" }
$progressUi = Invoke-NativeLauncher @('--progress-smoke')
if ($progressUi.exitCode -ne 0 -or $progressUi.output -ne 'PROGRESS_OK') { throw "progress dialog failed: $($progressUi.error)" }
$hardware = Invoke-NativeLauncher @('--probe-json')
if ($hardware.exitCode -ne 0 -or ($hardware.output | ConvertFrom-Json).RamGiB -le 0) { throw "hardware detection failed: $($hardware.error)" }
$nativeVerify = Invoke-NativeLauncher @('--verify-package')
if ($nativeVerify.exitCode -ne 0 -or $nativeVerify.output -ne 'PACKAGE_OK') { throw "native package verification failed: $($nativeVerify.error)" }
$verify = & pwsh -NoProfile -File $launcher -VerifyPackageOnly 2>&1
if ($LASTEXITCODE -ne 0 -or $verify -notcontains 'package hashes verified') { throw "launcher verification failed: $verify" }

function Assert([bool]$condition, [string]$message) {
    if (!$condition) { throw $message }
}
function Check($choice) {
    $choice | ConvertTo-Json | Set-Content -LiteralPath $settings -Encoding utf8
    $output = & pwsh -NoProfile -File $launcher -ValidateOnly -SettingsPath $settings -GameDirectory $game 2>&1
    Assert ($LASTEXITCODE -eq 0) "launch spec rejected: $output"
    return (($output -join "`n") | ConvertFrom-Json)
}

$base = [ordered]@{ gameDirectory = $game; console = 'series-s'; upscaler = 'auto'; frameGeneration = 'off'; generator = 'auto' }
$spec = Check $base
Assert ($spec.executable -eq (Join-Path $package 'bin/fusion-runtime.exe')) 'launcher does not target the fused core'
Assert ($spec.arguments[1] -eq (Join-Path $game 'game_scarlett_master.exe')) 'game path with spaces was not preserved'
Assert ($spec.environment.LARP_FRAME_GENERATION -eq 'off') 'default generation was not off'
Assert ($spec.environment.LARP_CACHE_DIR -eq (Join-Path $package 'cache')) 'script cache is not portable'
Assert ($spec.environment.LARP_PIPELINE_CACHE_DIR -eq (Join-Path $package 'cache/pipelines')) 'script pipeline cache is not portable'
$nativeSpec = Invoke-NativeLauncher @('--launch-spec', $settings)
Assert ($nativeSpec.exitCode -eq 0) "native launch spec failed: $($nativeSpec.error)"
$nativeSpec = $nativeSpec.output | ConvertFrom-Json
Assert ($nativeSpec.executable -eq (Join-Path $package 'bin/fusion-runtime.exe')) 'native launcher does not target fusion core'
Assert ($nativeSpec.arguments[1] -eq (Join-Path $game 'game_scarlett_master.exe')) 'native launcher lost game path spaces'
Assert ($nativeSpec.environment.LARP_FRAME_GENERATION -eq 'off') 'native default frame generation was not off'
Assert ($nativeSpec.environment.LARP_CACHE_DIR -eq (Join-Path $package 'cache')) 'native cache is not portable'
Assert ($nativeSpec.environment.LARP_PIPELINE_CACHE_DIR -eq (Join-Path $package 'cache/pipelines')) 'native pipeline cache is not portable'
Assert ($nativeSpec.environment.FUSION_RETURN_TO_LAUNCHER -eq '1') 'game exit would not return to BigGoose'
Assert ($nativeSpec.createNoWindow -eq $true -and $nativeSpec.windowStyle -eq 'Hidden') 'game runtime would open a console window'
$base.streamBudget = '2500'
$streamSpec = Check $base
Assert ($streamSpec.arguments -contains '--stream-budget' -and $streamSpec.arguments[-1] -eq '2500') 'legacy launcher lost streaming budget'
$nativeStream = Invoke-NativeLauncher @('--launch-spec', $settings)
Assert ($nativeStream.exitCode -eq 0 -and (($nativeStream.output | ConvertFrom-Json).arguments)[-1] -eq '2500') 'native launcher lost streaming budget'
$base.Remove('streamBudget')
$base.worldSmithEnabled = $true
$base | ConvertTo-Json | Set-Content -LiteralPath $settings -Encoding utf8
$trainerSpec = Invoke-NativeLauncher @('--launch-spec', $settings)
Assert ($trainerSpec.exitCode -eq 0) "native WorldSmith launch spec failed: $($trainerSpec.error)"
$trainerArgs = @((($trainerSpec.output | ConvertFrom-Json).arguments))
$trainerIndex = [array]::IndexOf($trainerArgs, '--worldsmith')
Assert ($trainerIndex -ge 0 -and $trainerIndex -eq ($trainerArgs.Count - 1)) 'enabled built-in WorldSmith flag was not passed to core'
$base.worldSmithEnabled = $false
$base | ConvertTo-Json | Set-Content -LiteralPath $settings -Encoding utf8
$trainerSpec = Invoke-NativeLauncher @('--launch-spec', $settings)
Assert ($trainerSpec.exitCode -eq 0) "native WorldSmith off spec failed: $($trainerSpec.error)"
Assert ((($trainerSpec.output | ConvertFrom-Json).arguments) -notcontains '--worldsmith') 'disabled WorldSmith was still passed to core'
$base.Remove('worldSmithEnabled')
$base.gpuCrashDiagnostics = $true
$base | ConvertTo-Json | Set-Content -LiteralPath $settings -Encoding utf8
$diagnosticSpec = Invoke-NativeLauncher @('--launch-spec', $settings)
Assert ($diagnosticSpec.exitCode -eq 0) "native DRED spec failed: $($diagnosticSpec.error)"
Assert ((($diagnosticSpec.output | ConvertFrom-Json).environment.LARP_D3D12_DRED) -eq '1') 'DRED flag not passed to core'
$base.gpuCrashDiagnostics = $false
$base | ConvertTo-Json | Set-Content -LiteralPath $settings -Encoding utf8
$diagnosticSpec = Invoke-NativeLauncher @('--launch-spec', $settings)
Assert ($diagnosticSpec.exitCode -eq 0) "native DRED off spec failed: $($diagnosticSpec.error)"
Assert ((($diagnosticSpec.output | ConvertFrom-Json).environment.PSObject.Properties.Name) -notcontains 'LARP_D3D12_DRED') 'DRED remained enabled'
$base.Remove('gpuCrashDiagnostics')
$base.pipelineCacheDirectory = $fixture
Check $base | Out-Null
$nativeSpec = Invoke-NativeLauncher @('--launch-spec', $settings)
Assert ($nativeSpec.exitCode -eq 0) "native pipeline cache spec failed: $($nativeSpec.error)"
$nativeSpec = $nativeSpec.output | ConvertFrom-Json
Assert ($nativeSpec.environment.LARP_PIPELINE_CACHE_DIR -eq (Join-Path $package 'cache/pipelines')) 'legacy pipeline override should not redirect away from portable cache'
$base.Remove('pipelineCacheDirectory')
$base.console = 'series-x'; $base.upscaler = 'fsr'; $base.frameGeneration = '6x'; $base.generator = 'mvfg'; $base.mvfgGhost = '50'
$fsr = Join-Path $package 'bin/fsr'
$spec = Check $base
Assert ($spec.arguments[4] -eq 'series-x') 'console mapping failed'
Assert ($spec.environment.LARP_FRAME_GENERATION -eq '6x') '6x mapping failed'
Assert ($spec.environment.LARP_FRAME_GENERATOR -eq 'mvfg') 'generator mapping failed'
$nativeSpec = Invoke-NativeLauncher @('--launch-spec', $settings)
Assert ($nativeSpec.exitCode -eq 0) "native MVFG spec failed: $($nativeSpec.error)"
$nativeSpec = $nativeSpec.output | ConvertFrom-Json
Assert ($nativeSpec.environment.LARP_FRAME_GENERATION -eq '6x' -and $nativeSpec.environment.LARP_FRAME_GENERATOR -eq 'mvfg') 'native MVFG mapping failed'
Assert ($nativeSpec.environment.LARP_MVFG_GHOST -eq '50') 'native MVFG ghost mapping failed'
$base.generator = 'fsr'
$base.frameGeneration = '2x'
$base | ConvertTo-Json | Set-Content -LiteralPath $settings -Encoding utf8
$fsrFgFile = Join-Path $fsr 'amd_fidelityfx_framegeneration_dx12.dll'
$heldFsrFg = Join-Path $fixture 'held-fsr-fg.dll'
Move-Item -LiteralPath $fsrFgFile -Destination $heldFsrFg
try {
    $missingFsrFg = Invoke-NativeLauncher @('--launch-spec', $settings)
    Assert ($missingFsrFg.exitCode -ne 0 -and $missingFsrFg.error -match 'framegeneration') 'incomplete FSR FG DLL set was accepted'
} finally { Move-Item -LiteralPath $heldFsrFg -Destination $fsrFgFile }
$fsrFgSpec = Invoke-NativeLauncher @('--launch-spec', $settings)
Assert ($fsrFgSpec.exitCode -eq 0) 'complete FSR FG DLL set was rejected'
Assert ((($fsrFgSpec.output | ConvertFrom-Json).environment.PSObject.Properties.Name) -notcontains 'LARP_MVFG_GHOST') 'MVFG ghost flag leaked into FSR'
$base.generator = 'dlss'; $base.dlssBackend = 'streamline'; $base.upscaler = 'dlss'; $base.reflex = 'on'
$base | ConvertTo-Json | Set-Content -LiteralPath $settings -Encoding utf8
$streamlineSpec = Invoke-NativeLauncher @('--launch-spec', $settings)
Assert ($streamlineSpec.exitCode -eq 0) "Streamline launch spec failed: $($streamlineSpec.error)"
$streamlineEnv = ($streamlineSpec.output | ConvertFrom-Json).environment
Assert ($streamlineEnv.LARP_FG_BACKEND -eq 'streamline' -and
    $streamlineEnv.LARP_STREAMLINE_DIR -eq (Join-Path $package 'bin/streamline')) 'Streamline backend did not use bundled DLLs'
$streamlineDll = Join-Path $package 'bin/streamline/sl.pcl.dll'
$heldStreamline = Join-Path $fixture 'held-sl-pcl.dll'
Move-Item -LiteralPath $streamlineDll -Destination $heldStreamline
try {
    $missingStreamline = Invoke-NativeLauncher @('--launch-spec', $settings)
    Assert ($missingStreamline.exitCode -ne 0 -and $missingStreamline.error -match 'Streamline') 'incomplete Streamline set was accepted'
} finally { Move-Item -LiteralPath $heldStreamline -Destination $streamlineDll }
$base.generator = 'fsr'; $base.dlssBackend = 'ngx'; $base.upscaler = 'fsr'
$base | ConvertTo-Json | Set-Content -LiteralPath $settings -Encoding utf8
$nonStreamline = Invoke-NativeLauncher @('--launch-spec', $settings)
Assert ($nonStreamline.exitCode -eq 0 -and
    (($nonStreamline.output | ConvertFrom-Json).environment.PSObject.Properties.Name) -notcontains 'LARP_FG_BACKEND') 'Streamline backend leaked into FSR'
$base.sdlController = 'on'
$base | ConvertTo-Json | Set-Content -LiteralPath $settings -Encoding utf8
$sdlSpec = Invoke-NativeLauncher @('--launch-spec', $settings)
Assert ($sdlSpec.exitCode -eq 0 -and
    (($sdlSpec.output | ConvertFrom-Json).environment.LARP_SDL_PATH) -eq (Join-Path $package 'bin/sdl')) 'bundled SDL path was not passed'
$base.Remove('sdlController'); $base.Remove('dlssBackend'); $base.Remove('reflex')
$base.generator = 'xess'
$base.frameGeneration = 'xess-3x'
$xess = Join-Path $package 'bin/xess'
$spec = Check $base
Assert ($spec.environment.LARP_XESS_FG -eq '3x') 'XeSS mapping failed'
Assert ($spec.environment.PSObject.Properties.Name -notcontains 'LARP_FRAME_GENERATION') 'XeSS and core FG were both enabled'
$nativeSpec = Invoke-NativeLauncher @('--launch-spec', $settings)
Assert ($nativeSpec.exitCode -eq 0) "native XeSS spec failed: $($nativeSpec.error)"
$nativeSpec = $nativeSpec.output | ConvertFrom-Json
Assert ($nativeSpec.environment.LARP_XESS_FG -eq '3x' -and $nativeSpec.environment.LARP_FRAME_GENERATION -eq 'off') 'native XeSS mapping failed'
Assert (($nativeSpec.environment.PSObject.Properties.Name) -notcontains 'LARP_MVFG_GHOST') 'MVFG ghost flag leaked into XeSS'
$base.generator = 'mvfg'; $base.frameGeneration = '6x'; $base.mvfgGhost = '999'
$base | ConvertTo-Json | Set-Content -LiteralPath $settings -Encoding utf8
$invalidGhost = Invoke-NativeLauncher @('--launch-spec', $settings)
Assert ($invalidGhost.exitCode -ne 0 -and $invalidGhost.error -match 'MvfgGhost') 'invalid MVFG ghost value was accepted'
$base.mvfgGhost = '50'
$base | ConvertTo-Json | Set-Content -LiteralPath $settings -Encoding utf8
$ui = & pwsh -NoProfile -STA -File $launcher -ValidateUiOnly -SettingsPath $settings | ConvertFrom-Json
Assert ($LASTEXITCODE -eq 0 -and $ui.controls -ge 10) 'UI construction failed'
$savedPath = $env:PATH
try {
    # Simulate Explorer's environment, where Codex's private pwsh is absent.
    $env:PATH = "$env:SystemRoot\System32;$env:SystemRoot;$env:SystemRoot\System32\WindowsPowerShell\v1.0"
    $cmd = Join-Path $package 'launcher.cmd'
    $ui5 = & $cmd -ValidateUiOnly -SettingsPath $settings | ConvertFrom-Json
    Assert ($LASTEXITCODE -eq 0 -and $ui5.title -eq 'BigGoose') 'Windows PowerShell UI fallback failed'
    $spec5 = & $cmd -ValidateOnly -SettingsPath $settings -GameDirectory $game | ConvertFrom-Json
    Assert ($LASTEXITCODE -eq 0 -and $spec5.arguments[1] -eq (Join-Path $game 'game_scarlett_master.exe')) 'Windows PowerShell path-with-spaces fallback failed'
} finally {
    $env:PATH = $savedPath
}
$readme = Join-Path $package 'README.md'
$readmeBytes = [IO.File]::ReadAllBytes($readme)
try {
    Add-Content -LiteralPath $readme -Value 'tamper for test'
    $badVerify = & pwsh -NoProfile -File $launcher -VerifyPackageOnly 2>&1
    Assert ($LASTEXITCODE -eq 1 -and ($badVerify -join ' ') -match 'README.md') 'tampered package was accepted'
    $badNativeVerify = Invoke-NativeLauncher @('--verify-package')
    Assert ($badNativeVerify.exitCode -eq 1 -and $badNativeVerify.error -match 'README.md') 'native launcher accepted a tampered package'
} finally {
    [IO.File]::WriteAllBytes($readme, $readmeBytes)
}
$cleanNativeVerify = Invoke-NativeLauncher @('--verify-package')
Assert ($cleanNativeVerify.exitCode -eq 0 -and $cleanNativeVerify.output -match 'PACKAGE_OK') 'package was not restored after tests'
Write-Output "launcher tests passed; package: $package"
exit 0
