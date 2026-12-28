[CmdletBinding()]param([Parameter(Mandatory)][string]$Distribution,[string]$Baseline="e9cc9af")
$ErrorActionPreference="Stop"
$src=(Resolve-Path "$PSScriptRoot/..").Path
$dist=(Resolve-Path $Distribution).Path
$testRoot=Join-Path $src ("../build-temp/refresh-"+[guid]::NewGuid().ToString("N"))
$trial=Join-Path $testRoot "build-temp/bg2-test"
$trial=[IO.Directory]::CreateDirectory($trial).FullName
$testRoot=(Resolve-Path $testRoot).Path
try{
    foreach($data in "launcher","D3D12","shader-replace","config"){
        [void][IO.Directory]::CreateDirectory("$trial/$data")
    }
    foreach($file in 'Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll'){
        Copy-Item "$dist/launcher/$file" $trial
    }
    Copy-Item "$dist/config/fusion.ini" "$trial/config"
    Copy-Item "$dist/launcher/shader-bindings.txt" "$trial/launcher"
    Copy-Item "$dist/shader-replace/*" "$trial/shader-replace"
    $old=git -C $src show "$($Baseline):fusion-vodka/launcher/Launcher.cs"
    if($LASTEXITCODE){throw 'Missing baseline'}
    [IO.File]::WriteAllLines((Join-Path $testRoot "Original.cs"),$old,[Text.UTF8Encoding]::new($true))
    $csc="$env:WINDIR/Microsoft.NET/Framework64/v4.0.30319/csc.exe"
    $refs=& "$src/uri-references.ps1"
    $refs+=& "$src/update-references.ps1"
    $common='Integration.cs','Desktop.cs','Transfers.cs','Advanced.cs','DeviceOptions.cs','LiveLog.cs','tests/CheckCost.cs'|ForEach-Object {Join-Path $src $_}
    foreach($variant in 'baseline','current'){
        $inputFile=if($variant -eq 'current'){(Join-Path $src "Launcher.cs")}else{(Join-Path $testRoot "Original.cs")}
        $exe=Join-Path $trial "$variant.exe"
        & $csc /nologo /optimize+ /platform:x64 /main:Cost "/out:$exe" "/reference:$trial/Microsoft.Web.WebView2.Core.dll" "/reference:$trial/Microsoft.Web.WebView2.WinForms.dll" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll /reference:System.Xml.Linq.dll @refs $common $inputFile
        if($LASTEXITCODE){throw 'Compile failed'}
        $values=& $exe --refresh
        if($LASTEXITCODE){throw 'Benchmark failed'}
        $samples=$values|ForEach-Object {[double]$_}|Sort-Object
        "$variant ms per State() call | median=$($samples[4]) samples=$values"
    }
}finally{
    $path=(Resolve-Path $testRoot).Path
    if((Split-Path $path -Parent) -eq (Resolve-Path "$src/../build-temp").Path -and (Split-Path $path -Leaf) -match '^refresh-[a-f0-9]{32}$' -and !((Get-Item $path).Attributes -band [IO.FileAttributes]::ReparsePoint)){
        Remove-Item -LiteralPath $path -Recurse -Force
    }
}
