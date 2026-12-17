#requires -Version 7.2
# Offline validation only. No game, compilation, downloads or trusted install changes.
[CmdletBinding()]param([string]$Components)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$project = Split-Path $PSScriptRoot -Parent
$scriptFile = Join-Path $project 'build-optimized.ps1'
$testRoot = Join-Path $project 'build-temp'
$token = 'opt-check-' + [guid]::NewGuid().ToString('N')
$scratch = (New-Item -ItemType Directory -Path (Join-Path $testRoot $token)).FullName
function Assert-Rejected([string]$Expected,[scriptblock]$Work) {
    try { & $Work | Out-Null }
    catch {
        if ($_.Exception.Message -match $Expected) { return }
        throw
    }
    throw "Expected rejection matching $Expected"
}
try {
    $generic = & $scriptFile Plan
    $zen = & $scriptFile Plan -Cpu znver5
    if ($generic.Key -eq $zen.Key -or $generic.Root -eq $zen.Root) { throw 'Target collision.' }
    if ($zen.HostCpu -ne 'znver5' -and $zen.CanRunHere) { throw 'Incompatible CPU accepted.' }
    if ($Components) {
        $dlls = @(& $scriptFile CheckComponents -Components $Components)
        if ($dlls.Count -ne 4) { throw 'Incomplete training components.' }
    }
    $bad = Join-Path $scratch 'components/D3D12'
    [void][IO.Directory]::CreateDirectory($bad)
    [IO.File]::WriteAllText("$bad/D3D12Core.dll",'invalid')
    Assert-Rejected 'runtime mismatch' { & $scriptFile CheckComponents -Components "$scratch/components" }

    # Plan only loads the helper functions. Keep its variables scoped here.
    & {
        . $scriptFile Plan -Cpu znver5 | Out-Null
        if ($key -cne $zen.Key) { throw 'Repeated plan changed.' }
        $output = Join-Path $scratch 'fixture'
        $folder = Join-Path $output "$target/release"
        $shader = Join-Path $folder 'shader-replace'
        [void][IO.Directory]::CreateDirectory("$shader/nvidia-od")
        $sidecar = "$shader/nvidia-od/191ecaed66eea3b1.compute.dxil"
        [IO.File]::WriteAllText($sidecar,'sidecar')
        foreach ($n in 1..182) {
            [IO.File]::WriteAllText((Join-Path $shader ('{0:x16}.pixel.dxil' -f $n)),'fixture')
        }
        # Data-only PE header with no code, sections or entry point.
        $path = "$folder/vodka.exe"
        $bytes = [byte[]]::new(256)
        [IO.File]::WriteAllBytes($path,$bytes)
        Assert-Rejected 'header' { Get-LocalBuild $output build '' }
        $bytes[0]=0x4d; $bytes[1]=0x5a; $bytes[60]=64
        $bytes[64]=0x50; $bytes[65]=0x45; $bytes[68]=0x64; $bytes[69]=0x86
        $bytes[88]=0x0b; $bytes[89]=0x02
        [Text.Encoding]::ASCII.GetBytes("$buildId-local-znver5-build").CopyTo($bytes,128)
        [IO.File]::WriteAllBytes($path,$bytes)
        Assert-Rejected 'marker' { Get-LocalBuild $output optimize '' }
        $receipt = Get-LocalBuild $output build ''
        Write-Metadata "$output/local-build.json" $receipt
        $verified = Test-LocalBuild $output build ''
        if ($verified.binary -cne $receipt.binary) { throw 'Binary hash changed.' }
        Assert-Rejected 'stale \(profile\)' { Test-LocalBuild $output build 'changed' }
        [IO.File]::AppendAllText($sidecar,'tamper')
        Assert-Rejected 'stale \(shaders\)' { Test-LocalBuild $output build '' }
        [IO.File]::WriteAllText($sidecar,'sidecar')
        [IO.File]::AppendAllText($path,'tamper')
        Assert-Rejected 'stale \(binary\)' { Test-LocalBuild $output build '' }
        $record = @{key=$key;release=$buildId;cpu=$Cpu;target=$target;trainer=$receipt.binary}
        Assert-Binding $record $key $receipt.binary
        Assert-Rejected 'different source' { Assert-Binding $record $key 'changed' }
        Assert-Rejected 'different source' { Assert-Binding $record $generic.Key $receipt.binary }
        $record.cpu = 'x86-64-v3'
        Assert-Rejected 'different source' { Assert-Binding $record $key $receipt.binary }
    }
    Write-Output "PASS. Isolated CPU plans, component hashes, local x64 receipts, stale binaries, shaders and PGO bindings. Host $($zen.HostCpu). Zen5 runnable $($zen.CanRunHere). LLVM profile tools $($zen.ProfdataTool)."
} finally {
    $resolved = (Resolve-Path -LiteralPath $scratch).Path
    if ((Split-Path $resolved -Parent) -ne [IO.Path]::GetFullPath($testRoot) -or
        (Split-Path $resolved -Leaf) -cne $token -or $token -cnotmatch '^opt-check-[0-9a-f]{32}$' -or
        ((Get-Item -LiteralPath $resolved).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'Refusing to remove an unexpected test directory.'
    }
    Remove-Item -LiteralPath $resolved -Recurse -Force
}
