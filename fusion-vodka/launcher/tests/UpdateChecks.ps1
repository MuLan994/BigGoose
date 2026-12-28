[CmdletBinding()]param([string]$Distribution,[switch]$Online)
$ErrorActionPreference='Stop'
$src=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$before=$env:TEMP,$env:TMP
$dir=[IO.Directory]::CreateDirectory((Join-Path $src ('../build-temp/check-updates-'+[guid]::NewGuid().ToString('N')))).FullName
$csc=Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
try {
    $env:TEMP=$env:TMP=$dir
    & $csc /nologo /platform:x64 /target:exe "/out:$dir/transaction.exe" (Join-Path $src 'UpdateTransaction.cs') (Join-Path $PSScriptRoot 'UpdateTransactionChecks.cs')
    if($LASTEXITCODE){throw 'Update transaction test build failed.'}
    if($Distribution){& "$dir/transaction.exe" ([IO.Path]::GetFullPath($Distribution))}else{& "$dir/transaction.exe"}
    if($LASTEXITCODE){throw 'Update transaction tests failed.'}
    $sources='UpdateFeed.cs','ReleaseDownload.cs','UpdateTransaction.cs','UpdateTrust.cs','tests/UpdateFeedChecks.cs','tests/ReleaseDownloadChecks.cs' | ForEach-Object {Join-Path $src $_}
    & $csc /nologo /platform:x64 /target:exe /main:UpdateFeedChecks /reference:System.IO.Compression.dll /reference:System.Web.Extensions.dll "/resource:$src/UpdateKey.xml,BigGoose.UpdateKey.xml" "/resource:$src/ui/update-notes.json,BigGoose.UpdateNotes.json" "/out:$dir/feed.exe" $sources
    if($LASTEXITCODE){throw 'Update feed test build failed.'}
    if($Online){ & "$dir/feed.exe" --online }else{ & "$dir/feed.exe" }
    if($LASTEXITCODE){throw 'Update feed tests failed.'}
} finally {
    $env:TEMP,$env:TMP=$before
    foreach($name in 'transaction.exe','feed.exe'){[IO.File]::Delete((Join-Path $dir $name))}
    if(![IO.Directory]::GetFileSystemEntries($dir).Length){[IO.Directory]::Delete($dir)}
}
