#requires -Version 7.0
# Offline test. Both the synthetic launcher and DPAPI-protected key are disposable.
[CmdletBinding()] param()
$ErrorActionPreference='Stop'
$publish=Join-Path $PSScriptRoot 'New-BigGooseUpdate.ps1'
$parent=[IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$scratch=[IO.Path]::Combine($parent,'bg-release-'+[guid]::NewGuid().ToString('N'))
$dist=Join-Path $scratch '测试包 2.1'
$out=Join-Path $scratch 'published'
$params=@{
    Distribution=$dist; OutputDirectory=$out; Tag='v2.1'
    SigningKeyPath=Join-Path $scratch 'private.dpapi'
    PublicKeyPath=Join-Path $scratch 'update.xml'
}
$rsa=[Security.Cryptography.RSA]::Create(3072)
$utf8=[Text.UTF8Encoding]::new($false)
function Assert-PublishFailure([string]$Expected) {
    try { $null=& $publish @params }
    catch {
        if ($_.Exception.Message -notmatch $Expected) { throw }
        return
    }
    throw "Publisher did not reject $Expected"
}

function Start-UpdateFixture([string]$Program,[string]$Arguments) {
    if (![IO.Path]::GetFullPath($Program).StartsWith($scratch+'\',[StringComparison]::OrdinalIgnoreCase)) {
        throw 'Fixture must run in the disposable test directory.'
    }
    $start=[Diagnostics.ProcessStartInfo]::new($Program,$Arguments)
    $start.WorkingDirectory=[IO.Path]::GetDirectoryName($Program)
    $start.UseShellExecute=$false
    $start.CreateNoWindow=$true
    $start.WindowStyle=[Diagnostics.ProcessWindowStyle]::Hidden
    # The rollback scenario intentionally emits an informational message.
    $start.RedirectStandardOutput=$true
    [void]$start.Environment.Remove('BIGGOOSE_UPDATE_PROBE')
    [Diagnostics.Process]::Start($start)
}

function Test-UpdateWorker([bool]$FailStartup) {
    $scenario=if ($FailStartup) { 'rollback' } else { 'success' }
    $root=Join-Path $scratch "安装 2.1 $scenario"
    $work=Join-Path $root '.biggoose-update'
    Copy-Item -LiteralPath $dist -Destination $root -Recurse
    [void][IO.Directory]::CreateDirectory($work)
    [IO.File]::Copy($worker,"$work/Worker.exe")
    [IO.File]::Copy("$out/update.json","$work/update.json")
    [IO.File]::Copy("$out/update.json.sig","$work/update.json.sig")
    [IO.File]::Copy($file.FullName,"$work/package.zip")
    [IO.File]::Copy($oldApp,"$root/Biggoose.exe",$true)
    [IO.File]::WriteAllText("$root/launcher/index.html",'old UI',$utf8)
    # A 2.1.0.7 installation predates the signed release notes.
    [IO.File]::Delete("$root/launcher/update-notes.json")
    $before=foreach ($name in (@('Biggoose.exe')+$payload)) {
        if ($name -eq 'launcher/update-notes.json') { continue }
        $name+'|'+(Get-FileHash -LiteralPath "$root/$name").Hash
    }
    [IO.File]::WriteAllLines("$root/launcher/update-files.sha256",[string[]]$before,$utf8)
    $personal=@{'config/fusion.ini'='[paths]'+"`n"+'game_dir = .\MyGame'; 'bindings.ini'='custom'; 'data/save.bin'='progress'; 'cache/history.bin'='reuse'}
    foreach ($entry in $personal.GetEnumerator()) {
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName("$root/$($entry.Key)"))
        [IO.File]::WriteAllText("$root/$($entry.Key)",$entry.Value,$utf8)
    }
    if ($FailStartup) { [IO.File]::WriteAllText("$root/fail-probe",'1',$utf8) }
    $active=Start-UpdateFixture "$root/Biggoose.exe" 'parent'
    $updater=$null
    try {
        $updater=Start-UpdateFixture "$work/Worker.exe" "install $($active.Id) en"
        if (!$updater.WaitForExit(14000)) { throw "Update worker timed out ($scenario)." }
        if (!$active.WaitForExit(1000) -or $active.ExitCode -ne 0) { throw 'Old launcher did not exit normally.' }
        if ($updater.ExitCode -ne [int]$FailStartup) { throw "Unexpected worker exit $($updater.ExitCode) ($scenario)." }
    } finally {
        foreach ($process in $updater,$active) {
            if (!$process) { continue }
            if (!$process.HasExited) { $process.Kill($true); [void]$process.WaitForExit(1000) }
            $process.Dispose()
        }
    }
    # On success the probe acknowledges the commit. On failure the old app
    # must actually restart, not just have its files restored.
    $expected=if ($FailStartup) { '2.1.0.7' } else { '2.1.0.8' }
    $clock=[Diagnostics.Stopwatch]::StartNew()
    while (![IO.File]::Exists("$root/finished") -and $clock.ElapsedMilliseconds -lt 3500) {
        Start-Sleep -Milliseconds 30
    }
    $result=[IO.File]::ReadAllText("$root/finished").Split('|')
    $last=Get-Process -Id ([int]$result[1]) -ErrorAction SilentlyContinue
    if ($last) {
        try { if (!$last.WaitForExit(1000)) { throw 'Test launcher did not exit.' } }
        finally { $last.Dispose() }
    }
    if ($result[0] -ne $expected -or [IO.File]::ReadAllText("$root/probe") -ne '2.1.0.8' -or
        [Diagnostics.FileVersionInfo]::GetVersionInfo("$root/Biggoose.exe").FileVersion -ne $expected) {
        throw "Incorrect launcher version or missing health handshake ($scenario)."
    }
    $inventory=if ($FailStartup) { $before } else { $items }
    $installed=[IO.File]::ReadAllLines("$root/launcher/update-files.sha256")
    if (Compare-Object $inventory $installed -CaseSensitive) { throw 'Wrong installed inventory.' }
    if ($FailStartup -and [IO.File]::Exists("$root/launcher/update-notes.json")) { throw 'New release notes survived rollback.' }
    foreach ($line in $installed) {
        $name,$digest=$line.Split('|')
        if ((Get-FileHash -LiteralPath "$root/$name").Hash -ne $digest) { throw "Wrong installed hash: $name" }
    }
    foreach ($entry in $personal.GetEnumerator()) {
        if ([IO.File]::ReadAllText("$root/$($entry.Key)") -cne $entry.Value) { throw 'Personal data changed.' }
    }
    foreach ($leftover in 'backup','stage','package.zip','update.json','update.json.sig') {
        if (Test-Path -LiteralPath "$work/$leftover") { throw "Incomplete worker cleanup: $leftover" }
    }
    Write-Output "PASS: UpdateWorker $scenario, verified 2.1.0.8 probe, installed $expected, preserved config, bindings, data and cache."
}

try {
    [void][IO.Directory]::CreateDirectory("$dist/launcher")
    [void][IO.Directory]::CreateDirectory("$dist/config")
    $source=@'
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
[assembly: AssemblyFileVersion("2.1.0.8")]
internal class Fixture {
    static int Main(string[] args) {
        try {
            if (args.Length == 1 && args[0] == "parent") {
                for (int i=0; i<200; i++) {
                    if (File.Exists(@".biggoose-update\updating.lock")) { Thread.Sleep(300); return 0; }
                    Thread.Sleep(25);
                }
                return 3;
            }
            string version = FileVersionInfo.GetVersionInfo(Assembly.GetExecutingAssembly().Location).FileVersion;
            string token = Environment.GetEnvironmentVariable("BIGGOOSE_UPDATE_PROBE");
            if (token != null) {
                File.WriteAllText("probe", version);
                if (File.Exists("fail-probe")) return 41;
                using (var ready = EventWaitHandle.OpenExisting(@"Local\BigGooseReady-"+token))
                using (var commit = EventWaitHandle.OpenExisting(@"Local\BigGooseCommit-"+token)) {
                    ready.Set();
                    if (!commit.WaitOne(6000)) return 4;
                }
            }
            File.WriteAllText("finished.tmp", version + "|" + Process.GetCurrentProcess().Id);
            File.Move("finished.tmp", "finished");
            return 0;
        } catch { return 5; }
    }
}
'@
    $cs=Join-Path $scratch 'Fixture.cs'
    $oldApp=Join-Path $scratch 'Old.exe'
    [IO.File]::WriteAllText($cs,$source.Replace('2.1.0.8','2.1.0.7'),$utf8)
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe "/out:$oldApp" $cs
    if ($LASTEXITCODE) { throw 'Could not compile old launcher fixture.' }
    [IO.File]::WriteAllText($cs,$source,$utf8)
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe "/out:$dist\Biggoose.exe" $cs
    if ($LASTEXITCODE) { throw 'Could not compile fixture.' }
    $payload=@('vodka.exe','Biggoose.exe.config','WebView2Loader.dll','launcher/build.sha256','launcher/index.html','launcher/app.js','launcher/update-notes.json','使用指南.txt')
    foreach ($name in $payload) {
        [IO.File]::WriteAllText("$dist/$name",'fixture',$utf8)
    }
    [IO.File]::WriteAllText("$dist/Biggoose.exe.config",'<?xml version="1.0" encoding="utf-8"?><configuration/>',$utf8)
    $notesPath="$dist/launcher/update-notes.json"
    $notes='{"zh":"测试\n更新","en":"Test\nupdate"}'
    [IO.File]::WriteAllText($notesPath,$notes,$utf8)
    $config='[paths]'+"`n"+'game_dir = .\Game'
    [IO.File]::WriteAllText("$dist/config/fusion.ini",$config,$utf8)
    $index="$dist/launcher/update-files.sha256"
    $items=foreach ($name in (@('Biggoose.exe')+$payload)) {
        $name+'|'+(Get-FileHash -LiteralPath "$dist/$name").Hash
    }
    [IO.File]::WriteAllLines($index,[string[]]$items,$utf8)
    $secret=$rsa.ExportPkcs8PrivateKey()
    try {
        [IO.File]::WriteAllBytes($params.SigningKeyPath,[Security.Cryptography.ProtectedData]::Protect($secret,$null,'CurrentUser'))
    } finally { [Array]::Clear($secret,0,$secret.Length) }
    $other=[Security.Cryptography.RSA]::Create(2048)
    try { [IO.File]::WriteAllText($params.PublicKeyPath,$other.ToXmlString($false),$utf8) } finally { $other.Dispose() }
    Assert-PublishFailure 'signing key does not match'
    [IO.File]::WriteAllText($params.PublicKeyPath,$rsa.ToXmlString($false),$utf8)
    [IO.File]::Delete($notesPath)
    Assert-PublishFailure 'Missing file: launcher/update-notes.json'
    foreach ($invalid in '{"zh":"ok"}','{"zh":"ok","en":3}','{"zh":"ok","en":["bad"]}',
                         '{"zh":"ok","en":" "}','{"zh":"ok","zh":"extra","en":"ok"}',
                         '{"zh":"\u0000","en":"ok"}',('{"zh":"ok","en":"'+('x'*1201)+'"}')) {
        [IO.File]::WriteAllText($notesPath,$invalid,$utf8)
        Assert-PublishFailure 'release notes'
    }
    [IO.File]::WriteAllText($notesPath,$notes,$utf8)
    $params.Tag='v2.2.1'
    Assert-PublishFailure 'version disagree'
    $params.Tag='v2.1'
    [IO.File]::WriteAllText("$dist/config/fusion.ini",'game_dir = C:\private',$utf8)
    Assert-PublishFailure 'portable game_dir'
    [IO.File]::WriteAllText("$dist/config/fusion.ini",$config,$utf8)
    [IO.File]::WriteAllText("$dist/launcher/index.html",'changed',$utf8)
    Assert-PublishFailure 'Hash mismatch'
    [IO.File]::WriteAllText("$dist/launcher/index.html",'fixture',$utf8)
    [IO.File]::WriteAllLines($index,[string[]]($items+$items[0]),$utf8)
    Assert-PublishFailure 'duplicate inventory'
    [IO.File]::WriteAllLines($index,[string[]]$items,$utf8)
    [IO.File]::WriteAllText("$dist/launcher/unlisted.txt",'extra',$utf8)
    Assert-PublishFailure 'Unlisted files'
    [IO.File]::Delete("$dist/launcher/unlisted.txt")
    [void][IO.Directory]::CreateDirectory("$dist/data")
    Assert-PublishFailure 'Unmanaged path'
    [IO.Directory]::Delete("$dist/data")
    [void][IO.Directory]::CreateDirectory("$dist/launcher/cache")
    Assert-PublishFailure 'Unsafe path'
    [IO.Directory]::Delete("$dist/launcher/cache")
    $empty=Join-Path $scratch 'empty'
    [void][IO.Directory]::CreateDirectory($empty)
    $junction=Join-Path $dist 'launcher/link'
    [void](New-Item -ItemType Junction -Path $junction -Target $empty)
    try { Assert-PublishFailure 'reparse point' } finally { [IO.Directory]::Delete($junction) }
    if (![IO.Directory]::Exists($empty)) { throw 'Unexpected modification to junction target.' }
    $params.OutputDirectory="$dist/output"
    Assert-PublishFailure 'outside the distribution'
    $params.OutputDirectory=$out
    if (Test-Path -LiteralPath $out) { throw 'Unexpected files after a failed check.' }
    $null=& $publish @params
    $raw=[IO.File]::ReadAllBytes("$out/update.json")
    $sig=[IO.File]::ReadAllBytes("$out/update.json.sig")
    $algorithm=[Security.Cryptography.HashAlgorithmName]::SHA256
    $padding=[Security.Cryptography.RSASignaturePadding]::Pkcs1
    if ($raw[0] -ne 123 -or $sig.Length -ne 384 -or !$rsa.VerifyData($raw,$sig,$algorithm,$padding)) { throw 'Invalid metadata signature.' }
    $meta=$utf8.GetString($raw) | ConvertFrom-Json
    if ($meta.product -cne 'BigGoose' -or $meta.schema -ne 1 -or $meta.tag -cne 'v2.1' -or $meta.platform -cne 'windows-x64' -or
        $meta.minimum -cne '2.1.0.7' -or $meta.build -cne '2.1.0.8' -or $meta.expires-$meta.published -ne 90*86400 -or
        $meta.asset -cne 'BigGoose-v2.1-windows-x64.zip') { throw 'Unexpected update metadata.' }
    $file=Get-Item -LiteralPath (Join-Path $out $meta.asset)
    if ($meta.size -ne $file.Length -or $meta.sha256 -cne (Get-FileHash -LiteralPath $file.FullName).Hash.ToLowerInvariant()) {
        throw 'Bad package hash or size.'
    }
    $raw[0]=$raw[0] -bxor 1
    if ($rsa.VerifyData($raw,$sig,$algorithm,$padding)) { throw 'Accepted modified metadata.' }
    $zip=[IO.Compression.ZipFile]::OpenRead($file.FullName)
    try {
        if ($zip.Entries.Count -ne $items.Count+2) { throw 'Wrong archive entry count.' }
        foreach ($entry in $zip.Entries) {
            if (!$entry.FullName.StartsWith('BigGoose 2.1/')) { throw 'Incorrect ZIP root.' }
            $stream=$entry.Open()
            try { $hash=(Get-FileHash -InputStream $stream).Hash } finally { $stream.Dispose() }
            if ($hash -ne (Get-FileHash -LiteralPath (Join-Path $dist $entry.FullName.Substring('BigGoose 2.1/'.Length))).Hash) {
                throw 'Archive payload differs from the source.'
            }
        }
    } finally { $zip.Dispose() }
    # Compile the same .NET Framework reader used by the update worker
    # with the disposable public key embedded.
    $probe=@'
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
class ReaderProbe {
    static readonly JavaScriptSerializer json = new JavaScriptSerializer();
    const string UntrustedBody = "NEVER_DISPLAY_THIS_RELEASE_BODY";
    static byte[] Feed(UpdateTrust u, string hash, byte[] notes = null) {
        var assets = new List<object> {
            new { name="update.json", state="uploaded", size=u.Manifest.Length },
            new { name="update.json.sig", state="uploaded", size=u.Signature.Length },
            new { name=u.Asset, state="uploaded", size=u.Size, digest="sha256:"+hash }
        };
        if(notes!=null) assets.Add(new { name="update-notes.json", state="uploaded", size=notes.Length });
        var release = new { tag_name=u.Tag, draft=false, prerelease=false, assets=assets, body=UntrustedBody };
        return Encoding.UTF8.GetBytes(json.Serialize(release));
    }
    static void CheckAvailable(UpdateFeed.Result result, UpdateTrust verified) {
        if(result.status!="available" || result.version!="2.1.0.8" || result.candidate==null ||
           result.candidate.Hash!=verified.Hash || json.Serialize(result).Contains(UntrustedBody))
            throw new Exception("Invalid signed feed or unsigned GitHub release body exposed");
    }
    static void Main(string[] args) {
        var path = args[0];
        var stage = args[1];
        var verified = UpdateTrust.Verify(
            File.ReadAllBytes(Path.Combine(path, "update.json")),
            File.ReadAllBytes(Path.Combine(path, "update.json.sig")),
            new Version(2, 1, 0, 7), DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var current = new Version(2,1,0,7);
        var notes = File.ReadAllBytes(Path.Combine(path, "update-notes.json"));
        if(notes.Length>16384 || notes[0]!='{') throw new Exception("Invalid notes envelope");
        int requests=0;
        Func<string,int,byte[]> fetch = (name,max) => {
            if (name=="v2.1/update.json" && max==4096) return verified.Manifest;
            if (name=="v2.1/update.json.sig" && max==384) return verified.Signature;
            if (name=="v2.1/update-notes.json" && max==16384) { requests++; return notes; }
            throw new Exception("Unexpected asset request");
        };
        var feed = Feed(verified,verified.Hash);
        var result = UpdateFeed.Parse(current,feed,fetch,now);
        CheckAvailable(result,verified);
        if(requests!=0 || result.notes!=null) throw new Exception("Legacy release gained unsigned notes");
        result=UpdateFeed.Parse(current,Feed(verified,verified.Hash,notes),fetch,now);
        CheckAvailable(result,verified);
        if(requests!=1 || result.notes==null || result.notes.zh!="\u6d4b\u8bd5\n\u66f4\u65b0" ||
           result.notes.en!="Test\nupdate") throw new Exception("Bilingual notes missing or altered");
        var envelope=json.Deserialize<Dictionary<string,string>>(Encoding.UTF8.GetString(notes));
        var signature=Convert.FromBase64String(envelope["signature"]);
        if(signature.Length!=384 || Convert.FromBase64String(envelope["payload"])[0]!='{')
            throw new Exception("Malformed notes payload or signature");
        signature[0]^=1;
        envelope["signature"]=Convert.ToBase64String(signature);
        notes=Encoding.UTF8.GetBytes(json.Serialize(envelope));
        result=UpdateFeed.Parse(current,Feed(verified,verified.Hash,notes),fetch,now);
        CheckAvailable(result,verified);
        if(requests!=2 || result.notes!=null) throw new Exception("Damaged release notes accepted");
        Console.WriteLine("PASS: signed bilingual release notes, damaged signature, legacy three assets and no untrusted body.");
        if(UpdateFeed.Parse(verified.Build,feed,fetch,now).candidate!=null ||
           UpdateFeed.Parse(current,feed,fetch,now+94L*86400).candidate!=null)
            throw new Exception("Accepted expired or replayed update");
        verified.Signature[0]^=1;
        if(UpdateFeed.Parse(current,feed,fetch,now).candidate!=null) throw new Exception("Damaged signature accepted");
        verified.Signature[0]^=1;
        try {
            UpdateFeed.Parse(current,Feed(verified,new string('0',64)),fetch,now);
            throw new Exception("Mismatched GitHub digest accepted");
        } catch(InvalidDataException) {}
        Console.WriteLine("PASS: signed feed, same-tag revision, replay, expiration, damaged signature and digest mismatch.");
        var files = verified.Stage(Path.Combine(path, verified.Asset), stage);
        foreach (var pair in files) UpdateTrust.HashCheck(Path.Combine(stage, pair.Key), pair.Value);
        if (File.Exists(Path.Combine(stage, "config/fusion.ini"))) throw new Exception("Staged user config");
    }
}
'@
    [IO.File]::WriteAllText($cs,$probe,$utf8)
    $launcher=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../fusion-vodka/launcher'))
    $probeExe=Join-Path $scratch 'Probe.exe'
    $probeArgs=@('/nologo',"/out:$probeExe", "/resource:$($params.PublicKeyPath),BigGoose.UpdateKey.xml",
        '/reference:System.IO.Compression.dll','/reference:System.Web.Extensions.dll',
        "$launcher\UpdateTrust.cs","$launcher\UpdateTransaction.cs","$launcher\UpdateFeed.cs","$launcher\ReleaseDownload.cs",$cs)
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" @probeArgs
    if ($LASTEXITCODE) { throw 'Could not compile update reader.' }
    & $probeExe $out (Join-Path $scratch 'stage')
    if ($LASTEXITCODE) { throw 'The launcher rejected the published update.' }
    $worker=Join-Path $scratch 'Worker.exe'
    $workerArgs=@('/nologo','/define:UPDATE_TEST',"/out:$worker","/resource:$($params.PublicKeyPath),BigGoose.UpdateKey.xml",
        '/reference:System.IO.Compression.dll','/reference:System.Web.Extensions.dll','/reference:System.Windows.Forms.dll',
        "$launcher\UpdateTrust.cs","$launcher\UpdateTransaction.cs","$launcher\UpdateWorker.cs")
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" @workerArgs
    if ($LASTEXITCODE) { throw 'Could not compile worker under test.' }
    Test-UpdateWorker $false
    Test-UpdateWorker $true
    Assert-PublishFailure 'Output already exists'
    if (@(Get-ChildItem -LiteralPath $out -Force).Count -ne 4) { throw 'Unexpected release file count.' }
    Write-Output 'PASS: local package, signed metadata, SHA-256, version, privacy, key mismatch, tampering and overwrite protections.'
} finally {
    $rsa.Dispose()
    $expected=(Join-Path $parent ([IO.Path]::GetFileName($scratch)))
    if ([IO.Directory]::Exists($scratch) -and [IO.Path]::GetFullPath($scratch) -eq $expected -and
        [IO.Path]::GetFileName($scratch) -match '^bg-release-[a-f0-9]{32}$' -and
        !([IO.File]::GetAttributes($scratch) -band [IO.FileAttributes]::ReparsePoint)) {
        Remove-Item -LiteralPath $scratch -Recurse -Force
    }
}
