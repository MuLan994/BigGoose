#requires -Version 7.0
# Exercise a real signed release without any private key or network access.
[CmdletBinding()]param(
    [Parameter(Mandatory)][string]$Release,
    [Parameter(Mandatory)][string]$Mods,
    [string]$ScratchDirectory=[IO.Path]::GetTempPath()
)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$scriptPath=Join-Path $PSScriptRoot 'New-BigGooseMirror.ps1'
$root=(Resolve-Path -LiteralPath $Release).ProviderPath
$parent=(Resolve-Path -LiteralPath $ScratchDirectory).ProviderPath
$scratch=Join-Path $parent ('bg-mirror-'+[guid]::NewGuid().ToString('N'))
$out=Join-Path $scratch 'attachments'
$info=Get-Content -LiteralPath "$root/update.json" -Raw | ConvertFrom-Json
$records='update.json','update.json.sig','update-notes.json'
$options=@{Release=$root;Mods=$Mods;Destination=$out}

function Assert-Rejected([string]$Expected){
    try { $null=& $scriptPath @options }
    catch {
        if($_.Exception.Message -notmatch $Expected){throw}
        return
    }
    throw "Expected failure: $Expected"
}

function Test-RoundTrip([string]$Name,[string]$Original){
    $hash=[Security.Cryptography.SHA256]::Create()
    try {
        $buffer=[byte[]]::new(1MB)
        $remaining=(Get-Item -LiteralPath $Original).Length
        for($i=1; $remaining -gt 0; $i++){
            $part=Get-Item -LiteralPath (Join-Path $out ('{0}.{1:000}' -f $Name,$i))
            if($part.Length -ne [Math]::Min([long]88MB,$remaining)){throw "Unexpected part size: $part"}
            $remaining-=$part.Length
            $stream=$part.OpenRead()
            try {
                while(($n=$stream.Read($buffer,0,$buffer.Length)) -gt 0){
                    [void]$hash.TransformBlock($buffer,0,$n,$null,0)
                }
            } finally { $stream.Dispose() }
        }
        [void]$hash.TransformFinalBlock($buffer,0,0)
        if([BitConverter]::ToString($hash.Hash).Replace('-','') -ne (Get-FileHash -LiteralPath $Original).Hash){
            throw "Reassembled file differs from $Original"
        }
        $i-1
    } finally { $hash.Dispose() }
}

[void][IO.Directory]::CreateDirectory($scratch)
try {
    $result=& $scriptPath @options
    Assert-Rejected 'new mirror directory'
    $count=Test-RoundTrip $info.asset "$root/$($info.asset)"
    $count+=Test-RoundTrip "BigGoose-$($info.tag)-mods.zip" $Mods
    foreach($name in $records){
        if((Get-FileHash -LiteralPath "$out/$name").Hash -ne (Get-FileHash -LiteralPath "$root/$name").Hash){
            throw "Changed metadata: $name"
        }
        [IO.File]::Copy("$root/$name","$scratch/$name")
    }
    $files=Get-ChildItem -LiteralPath $out -Force
    if($files.Count -ne $count+3 -or $result.Attachments -ne $files.Count -or $result.Bytes -gt 1000000000 -or
       $result.Bytes -ne ($files | Measure-Object Length -Sum).Sum){throw 'Unexpected mirror contents.'}
    $options.Destination=Join-Path $scratch 'rejected'
    $options.Release=$scratch
    $bad=[IO.File]::ReadAllBytes("$root/update.json.sig")
    $bad[0]=$bad[0] -bxor 1
    [IO.File]::WriteAllBytes("$scratch/update.json.sig",$bad)
    Assert-Rejected 'Invalid publisher signature'
    [IO.File]::Copy("$root/update.json.sig","$scratch/update.json.sig",$true)
    $envelope=Get-Content -LiteralPath "$root/update-notes.json" -Raw | ConvertFrom-Json
    $envelope.signature=[Convert]::ToBase64String($bad)
    $envelope | ConvertTo-Json -Compress | Set-Content -LiteralPath "$scratch/update-notes.json" -Encoding utf8
    Assert-Rejected 'Invalid publisher signature'
    [IO.File]::Copy("$root/update-notes.json","$scratch/update-notes.json",$true)
    $fake=[IO.File]::Create("$scratch/$($info.asset)")
    try { $fake.SetLength($info.size) } finally { $fake.Dispose() }
    Assert-Rejected 'SHA-256 mismatch'
    $options.Release=$root
    $options.Mods="$scratch/update.json"
    Assert-Rejected 'Size mismatch'
    if((Test-Path -LiteralPath $options.Destination) -or (Get-ChildItem -LiteralPath $scratch -Force -Filter '.mirror-*')){
        throw 'A failed run left partial outputs.'
    }
    "PASS: $($result.Tag), $($result.Attachments) attachments, $($result.Bytes) bytes, round trip and rejection checks."
} finally {
    if([IO.Path]::GetDirectoryName($scratch) -eq [IO.Path]::TrimEndingDirectorySeparator($parent) -and
       [IO.Path]::GetFileName($scratch) -cmatch '^bg-mirror-[a-f0-9]{32}$'){
        Remove-Item -LiteralPath $scratch -Recurse -Force
    }
}
