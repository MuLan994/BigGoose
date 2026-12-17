#requires -Version 7.0
# One-time publisher setup. Only the public XML belongs in source control.
[CmdletBinding()]
param(
    [string]$SigningKeyPath=(Join-Path $env:LOCALAPPDATA 'BigGooseReleaseKeys/updates-v1.dpapi'),
    [string]$PublicKeyPath=(Join-Path $PSScriptRoot '../../fusion-vodka/launcher/UpdateKey.xml')
)
$ErrorActionPreference='Stop'
if(!$IsWindows){throw 'Windows DPAPI is required.'}
foreach($file in @($PublicKeyPath,$SigningKeyPath)){
    if(Test-Path -LiteralPath $file){ throw 'Existing key detected. Do not overwrite a deployed trust anchor.' }
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($file)))
}
$rsa=[Security.Cryptography.RSA]::Create(3072)
try {
    $plain=$rsa.ExportPkcs8PrivateKey()
    $sealed=[Security.Cryptography.ProtectedData]::Protect($plain,$null,[Security.Cryptography.DataProtectionScope]::CurrentUser)
    $out=[IO.File]::Open($SigningKeyPath,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
    try { $out.Write($sealed,0,$sealed.Length); $out.Flush($true) } finally { $out.Dispose() }
    $xml=[Text.Encoding]::ASCII.GetBytes($rsa.ToXmlString($false))
    $out=[IO.File]::Open($PublicKeyPath,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
    try { $out.Write($xml,0,$xml.Length) } finally { $out.Dispose() }
    Write-Output 'Created local DPAPI-protected update key and public verification key.'
} finally {
    if($plain){[Array]::Clear($plain,0,$plain.Length)}
    $rsa.Dispose()
}
