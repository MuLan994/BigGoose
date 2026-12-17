#requires -Version 7.0
# Creates the four release assets locally. The private key is a DPAPI
# CurrentUser-protected PKCS#8 file. Neither key belongs in the package.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Distribution,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][string]$Tag,
    [Parameter(Mandatory)][string]$SigningKeyPath,
    [Parameter(Mandatory)][string]$PublicKeyPath
)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if (!$IsWindows) { throw 'Release signing requires Windows DPAPI.' }
if ($Tag -cnotmatch '^v(0|[1-9][0-9]{0,4})(\.(0|[1-9][0-9]{0,4})){1,2}\z') {
    throw 'Expected a numeric tag such as v2.1 or v2.1.1.'
}
$version=$Tag.Substring(1)
$archiveName="BigGoose-$Tag-windows-x64.zip"
$assets=@($archiveName,'update.json.sig','update-notes.json','update.json')
$index='launcher/update-files.sha256'
$notesPath='launcher/update-notes.json'
$config='config/fusion.ini'
$utf8=[Text.UTF8Encoding]::new($false,$true)

function Resolve-ReleasePath([string]$Path) {
    $full=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Path)
    # Reject directory junctions as well as symlinks, including parent directories.
    for ($p=$full; $p; $p=[IO.Path]::GetDirectoryName($p)) {
        if ((Test-Path -LiteralPath $p) -and
            ([IO.File]::GetAttributes($p) -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Unexpected reparse point at $p"
        }
    }
    [IO.Path]::TrimEndingDirectorySeparator($full)
}

function Read-ReleaseText([IO.FileStream]$Stream, [int]$Limit) {
    if (!$Stream.Length -or $Stream.Length -gt $Limit) { throw 'Invalid release text size.' }
    $reader=[IO.StreamReader]::new($Stream,$utf8,$false,4096,$true)
    try { $reader.ReadToEnd() } finally { $reader.Dispose(); $Stream.Position=0 }
}

function Read-ReleaseNotes([IO.FileStream]$Stream) {
    $document=[Text.Json.JsonDocument]::Parse([string](Read-ReleaseText $Stream 16384))
    try {
        $fields=[Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
        if ($document.RootElement.ValueKind -ne [Text.Json.JsonValueKind]::Object) { throw 'Expected a release notes object.' }
        foreach ($field in $document.RootElement.EnumerateObject()) {
            if ($field.Name -cnotin 'zh','en' -or $fields.ContainsKey($field.Name) -or
                $field.Value.ValueKind -ne [Text.Json.JsonValueKind]::String) {
                throw 'Expected exactly two release notes strings, zh and en.'
            }
            $text=$field.Value.GetString()
            if ([string]::IsNullOrWhiteSpace($text) -or $text.Length -gt 1200 -or
                $text -match '[\x00-\x08\x0b\x0c\x0e-\x1f\x7f]') {
                throw 'Each language in the release notes must have 1 to 1200 plain text characters.'
            }
            $fields.Add($field.Name,$text)
        }
        if ($fields.Count -ne 2) { throw 'Incomplete bilingual release notes.' }
        $fields
    } finally { $document.Dispose() }
}

# Mirror UpdateTransaction.ValidatePath so a declared user folder cannot be
# smuggled into a signed distribution by adding its files to the inventory.
function Assert-ProgramPath([string]$Path) {
    if ($Path.Length -gt 180 -or $Path.Split('/')[0] -cnotin $programFolders) { throw "Unmanaged path: $Path" }
    foreach ($part in $Path.Split('/')) {
        if ($part -cnotmatch '^[a-zA-Z0-9_][a-zA-Z0-9_.-]*\z' -or $part.EndsWith('.') -or
            $part -match '^(CON|NUL|PRN|AUX|COM[0-9]|LPT[0-9])(\.|$)' -or
            $part -in 'config','data','cache','logs','launcher-data','mods','bindings.ini','migration-backups') {
            throw "Unsafe path: $Path"
        }
    }
}

$root=Resolve-ReleasePath $Distribution
$out=Resolve-ReleasePath $OutputDirectory
$secret=Resolve-ReleasePath $SigningKeyPath
$public=Resolve-ReleasePath $PublicKeyPath
foreach ($item in $out,$secret,$public) {
    if ($item -eq $root -or $item.StartsWith($root+'\',[StringComparison]::OrdinalIgnoreCase)) {
        throw 'Keep outputs and signing keys outside the distribution.'
    }
}
foreach ($asset in $assets) {
    if (Test-Path -LiteralPath (Join-Path $out $asset)) { throw "Output already exists: $asset" }
}
$programFolders='D3D12','dlss','dlss-int8','fsr','launcher','licenses','mfg','shader-replace','streamline','xess'
$rootFiles='Biggoose.exe','Biggoose.exe.config','vodka.exe','SDL3.dll','WebView2Loader.dll','sdl3-license.txt','Vodka-LICENSE','使用指南.txt'
$files=[Collections.Generic.Dictionary[string,IO.FileStream]]::new([StringComparer]::OrdinalIgnoreCase)
$hash=[Security.Cryptography.SHA256]::Create()
$signer=[Security.Cryptography.RSA]::Create()
$verifier=[Security.Cryptography.RSA]::Create()
$stage=$null
$written=[Collections.Generic.List[string]]::new()
try {
    # Enumerate even hidden entries. Hold the same read handles through
    # validation and compression to prevent substituting files after hashing.
    $pending=[Collections.Generic.Stack[IO.DirectoryInfo]]::new()
    $pending.Push([IO.DirectoryInfo]::new($root))
    $expanded=0L
    while ($pending.Count) {
        foreach ($entry in $pending.Pop().EnumerateFileSystemInfos()) {
            $rel=[IO.Path]::GetRelativePath($root,$entry.FullName).Replace('\','/')
            if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Unexpected reparse point: $rel" }
            if ($entry -is [IO.DirectoryInfo]) {
                if ($rel -cne 'config') { Assert-ProgramPath $rel }
                $pending.Push($entry)
                continue
            }
            if ($rel -cne $config -and $rel -cnotin $rootFiles) {
                if (!$rel.Contains('/')) { throw "Unexpected file: $rel" }
                Assert-ProgramPath $rel
            }
            if ($files.Count -ge 4097 -or $files.ContainsKey($rel)) { throw "Too many files or duplicate path: $rel" }
            $files.Add($rel,$entry.OpenRead())
            $expanded+=$files[$rel].Length
            if ($expanded -gt 2GB) { throw 'Expanded package exceeds 2 GiB.' }
        }
    }
    foreach ($required in $index,$config,$notesPath,'Biggoose.exe','vodka.exe','Biggoose.exe.config','WebView2Loader.dll',
                          'launcher/build.sha256','launcher/index.html','launcher/app.js') {
        if (!$files.ContainsKey($required)) { throw "Missing file: $required" }
    }
    $notes=Read-ReleaseNotes $files[$notesPath]
    $ini=Read-ReleaseText $files[$config] 65536
    $paths=[regex]::Matches($ini,'(?im)^\s*game_dir\s*=\s*([^\r\n]*)')
    if ($paths.Count -ne 1 -or $paths[0].Groups[1].Value.Trim() -cne '.\Game' -or $ini -match '[a-zA-Z]:[\\/]|\\\\') {
        throw 'Only the portable game_dir = .\Game configuration may ship.'
    }
    $inventory=Read-ReleaseText $files[$index] 1048576
    $seen=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($line in (($inventory -replace '\r?\n\z','') -split '\r?\n')) {
        if ($line -cnotmatch '^([^|\\]+)\|([A-F0-9]{64})\z') { throw 'Malformed update-files.sha256 entry.' }
        $rel=$Matches[1]
        $expected=$Matches[2]
        if ($rel -in $index,$config -or !$seen.Add($rel) -or !$files.ContainsKey($rel) -or
            $rel -cne [IO.Path]::GetRelativePath($root,$files[$rel].Name).Replace('\','/')) {
            throw "Invalid or duplicate inventory file: $rel"
        }
        $actual=[BitConverter]::ToString($hash.ComputeHash($files[$rel])).Replace('-','')
        if ($actual -cne $expected) { throw "Hash mismatch: $rel" }
        $files[$rel].Position=0
    }
    if ($seen.Count+2 -ne $files.Count) { throw 'Unlisted files in the package.' }
    $build=[Diagnostics.FileVersionInfo]::GetVersionInfo($files['Biggoose.exe'].Name).FileVersion
    $tagVersion=if ($version.Split('.').Count -eq 2) { "$version.0" } else { $version }
    if ($build -cnotmatch '^[0-9]+(\.[0-9]+){3}\z' -or ([version]$build).ToString(3) -cne $tagVersion) {
        throw 'Tag and launcher file version disagree.'
    }
    $verifier.FromXmlString([IO.File]::ReadAllText($public,$utf8))
    $plain=[Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($secret),$null,[Security.Cryptography.DataProtectionScope]::CurrentUser)
    try {
        $n=0
        $signer.ImportPkcs8PrivateKey($plain,[ref]$n)
        if ($n -ne $plain.Length -or $signer.KeySize -ne 3072 -or $signer.ToXmlString($false) -cne $verifier.ToXmlString($false)) {
            throw 'The signing key does not match the 3072-bit update public key.'
        }
    } finally { [Array]::Clear($plain,0,$plain.Length) }

    $stage=Join-Path $out ('.release-'+[guid]::NewGuid().ToString('N'))
    [void][IO.Directory]::CreateDirectory($stage)
    $zip=Join-Path $stage $archiveName
    $archive=[IO.Compression.ZipFile]::Open($zip,[IO.Compression.ZipArchiveMode]::Create,$utf8)
    try {
        foreach ($rel in ($files.Keys | Sort-Object -CaseSensitive)) {
            $stream=$archive.CreateEntry("BigGoose $version/$rel",[IO.Compression.CompressionLevel]::Optimal).Open()
            try { $files[$rel].CopyTo($stream) } finally { $stream.Dispose() }
        }
    } finally { $archive.Dispose() }
    if (([IO.FileInfo]::new($zip)).Length -gt 1GB) { throw 'Compressed package exceeds 1 GiB.' }
    $now=[DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
    $info=[ordered]@{
        schema=1; product='BigGoose'; platform='windows-x64'; tag=$Tag; build=$build; minimum='2.1.0.7'
        published=$now; expires=$now+90*86400; asset=$archiveName; size=([IO.FileInfo]::new($zip)).Length
        sha256=(Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
    }
    $data=$utf8.GetBytes(($info | ConvertTo-Json -Compress))
    $algorithm=[Security.Cryptography.HashAlgorithmName]::SHA256
    $padding=[Security.Cryptography.RSASignaturePadding]::Pkcs1
    $sig=$signer.SignData($data,$algorithm,$padding)
    if (!$verifier.VerifyData($data,$sig,$algorithm,$padding)) { throw 'Failed signature verification.' }
    [IO.File]::WriteAllBytes((Join-Path $stage 'update.json'),$data)
    [IO.File]::WriteAllBytes((Join-Path $stage 'update.json.sig'),$sig)
    # Keep the signed 2.1.0.7 manifest unchanged. Bind the optional translation
    # to this exact build and archive, even if the tag is reused.
    $noteInfo=[ordered]@{
        schema=1; tag=$Tag; build=$build; sha256=$info.sha256; zh=$notes['zh']; en=$notes['en']
    }
    $payload=$utf8.GetBytes(($noteInfo | ConvertTo-Json -Compress))
    $signature=$signer.SignData($payload,$algorithm,$padding)
    if (!$verifier.VerifyData($payload,$signature,$algorithm,$padding)) { throw 'Failed release notes verification.' }
    $envelope=[ordered]@{
        payload=[Convert]::ToBase64String($payload)
        signature=[Convert]::ToBase64String($signature)
    }
    $encoded=$utf8.GetBytes(($envelope | ConvertTo-Json -Compress))
    if ($encoded.Length -gt 16384) { throw 'Signed release notes exceed 16384 bytes.' }
    [IO.File]::WriteAllBytes((Join-Path $stage 'update-notes.json'),$encoded)
    # Move metadata last. Never replace an existing release asset.
    foreach ($asset in $assets) {
        $dest=Join-Path $out $asset
        [IO.File]::Move((Join-Path $stage $asset),$dest)
        $written.Add($dest)
    }
    [pscustomobject]$info
} catch {
    foreach ($dest in $written) { [IO.File]::Delete($dest) }
    throw
} finally {
    foreach ($stream in $files.Values) { $stream.Dispose() }
    $hash.Dispose(); $signer.Dispose(); $verifier.Dispose()
    if ($stage -and [IO.Directory]::Exists($stage)) {
        foreach ($asset in $assets) { [IO.File]::Delete((Join-Path $stage $asset)) }
        [IO.Directory]::Delete($stage)
    }
}
