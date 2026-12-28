#requires -Version 7.0
# Prepare Gitee release attachments from the same signed assets as GitHub.
# No signing key or network access needed. The destination must not exist.
[CmdletBinding()]param(
    [Parameter(Mandatory)][string]$Release,
    [Parameter(Mandatory)][string]$Mods,
    [Parameter(Mandatory)][string]$Destination
)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$launcher=Join-Path $PSScriptRoot '../../fusion-vodka/launcher'
$source=(Resolve-Path -LiteralPath $Release).ProviderPath
$modPath=(Resolve-Path -LiteralPath $Mods).ProviderPath
$out=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Destination)
if(Test-Path -LiteralPath $out){throw 'Choose a new mirror directory.'}
$out=[IO.Path]::TrimEndingDirectorySeparator($out)
$stage=Join-Path ([IO.Path]::GetDirectoryName($out)) ('.mirror-'+[guid]::NewGuid().ToString('N'))
$utf8=[Text.UTF8Encoding]::new($false,$true)
# Must stay aligned with ReleaseDownload's 4 MiB blocks. 88 MiB < 100 MB.
$partBytes=88MB

function Read-Record([string]$Name,[int]$Limit){
    $file=Get-Item -LiteralPath (Join-Path $source $Name)
    if(!$file.Length -or $file.Length -gt $Limit){throw "Invalid size for $Name."}
    return ,([IO.File]::ReadAllBytes($file.FullName))
}

function Read-SignedRecord([byte[]]$Data,[byte[]]$Signature){
    if($Signature.Length -ne 384 -or !$rsa.VerifyData($Data,$Signature,
        [Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.RSASignaturePadding]::Pkcs1)){
        throw 'Invalid publisher signature.'
    }
    $utf8.GetString($Data) | ConvertFrom-Json -AsHashtable
}

function Split-Asset([string]$Path,[string]$Name,[long]$Bytes,[string]$Digest){
    $stream=[IO.File]::OpenRead($Path)
    $sha=[Security.Cryptography.SHA256]::Create()
    try {
        if($stream.Length -ne $Bytes){throw "Size mismatch: $Name"}
        $buffer=[byte[]]::new(1MB)
        for($i=1; $stream.Position -lt $Bytes; $i++){
            $file=Join-Path $stage ('{0}.{1:000}' -f $Name,$i)
            $part=[IO.File]::Open($file,[IO.FileMode]::CreateNew)
            try {
                $remaining=[Math]::Min([long]$partBytes,$Bytes-$stream.Position)
                while($remaining -gt 0){
                    $read=$stream.Read($buffer,0,[Math]::Min([long]$buffer.Length,$remaining))
                    if(!$read){throw "Unexpected end of $Name"}
                    $part.Write($buffer,0,$read)
                    [void]$sha.TransformBlock($buffer,0,$read,$null,0)
                    $remaining-=$read
                }
            } finally { $part.Dispose() }
        }
        [void]$sha.TransformFinalBlock($buffer,0,0)
        if([BitConverter]::ToString($sha.Hash).Replace('-','') -ne $Digest){throw "SHA-256 mismatch: $Name"}
    } finally { $stream.Dispose(); $sha.Dispose() }
}

$manifest=Read-Record 'update.json' 4096
$signature=Read-Record 'update.json.sig' 384
$notes=Read-Record 'update-notes.json' 16384
$rsa=[Security.Cryptography.RSA]::Create()
try {
    $rsa.FromXmlString([IO.File]::ReadAllText((Join-Path $launcher 'UpdateKey.xml')))
    if($rsa.KeySize -ne 3072){throw 'Unexpected update key.'}
    $info=Read-SignedRecord $manifest $signature
    $envelope=$utf8.GetString($notes) | ConvertFrom-Json -AsHashtable
    $body=Read-SignedRecord ([Convert]::FromBase64String($envelope.payload)) ([Convert]::FromBase64String($envelope.signature))
} finally { $rsa.Dispose() }
$tag=$info.tag
$now=[DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
if($info.Count -ne 11 -or $info.schema -ne 1 -or $info.product -cne 'BigGoose' -or $info.platform -cne 'windows-x64' -or
   $tag -cnotmatch '^v(0|[1-9][0-9]{0,4})(\.(0|[1-9][0-9]{0,4})){1,2}\z' -or $info.asset -cne "BigGoose-$tag-windows-x64.zip" -or
   $info.size -le 0 -or $info.sha256 -cnotmatch '^[a-f0-9]{64}\z' -or $info.published -gt $now+900 -or
   $info.expires -le $now -or $info.expires -le $info.published -or $info.expires-$info.published -gt 93*86400){
    throw 'Invalid or expired update manifest.'
}
if($envelope.Count -ne 2 -or $body.Count -ne 6 -or $body.schema -ne 1 -or $body.tag -cne $tag -or
   $body.build -cne $info.build -or $body.sha256 -cne $info.sha256 -or !$body.zh -or !$body.en){
    throw 'Release notes do not match this update.'
}

# The ZIP of optional mods has a separate hash pinned by the launcher.
# Reuse the current release checkout's pins, even when reusing an older ZIP.
$addons=[IO.File]::ReadAllText((Join-Path $launcher 'Addons.cs'))
if($addons -cnotmatch 'const\s+string\s+OfflineHash\s*=\s*"([A-Fa-f0-9]{64})"\s*;'){throw 'Missing OfflineHash pin.'}
$modHash=$Matches[1]
if($addons -cnotmatch 'const\s+long\s+PackBytes\s*=\s*([1-9][0-9]*)[lL]?\s*;'){throw 'Missing PackBytes pin.'}
$modBytes=[long]$Matches[1]
$total=$info.size+$modBytes+$manifest.Length+$signature.Length+$notes.Length
if($total -gt 1000000000){throw 'Attachments exceed the standard Gitee repository quota.'}

[void][IO.Directory]::CreateDirectory($stage)
try {
    Split-Asset (Join-Path $source $info.asset) $info.asset $info.size $info.sha256
    Split-Asset $modPath "BigGoose-$tag-mods.zip" $modBytes $modHash
    [IO.File]::WriteAllBytes("$stage/update.json",$manifest)
    [IO.File]::WriteAllBytes("$stage/update.json.sig",$signature)
    [IO.File]::WriteAllBytes("$stage/update-notes.json",$notes)
    [IO.Directory]::Move($stage,$out)
} finally {
    if([IO.Directory]::Exists($stage)){
        foreach($file in [IO.Directory]::GetFiles($stage)){[IO.File]::Delete($file)}
        [IO.Directory]::Delete($stage)
    }
}
[pscustomobject]@{Tag=$tag; Directory=$out; Attachments=[IO.Directory]::GetFiles($out).Length; Bytes=$total}
