[CmdletBinding()]param([string]$Distribution)
$ErrorActionPreference='Stop'
$project=(Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$bin=Join-Path $project 'upstream/target/release/vodka.exe'
if(!$Distribution){$Distribution=Join-Path $project 'dist'}
else{$bin=Join-Path $Distribution 'vodka.exe'}
$base=Get-Content -LiteralPath (Join-Path $Distribution 'config/fusion.ini') -Raw
$before=$env:FUSION_CONFIG
$test=Join-Path $project ('build-temp/sr-matrix-'+[guid]::NewGuid().ToString('N')+'.ini')
$checks=0
try {
    $env:FUSION_CONFIG=$test
    $modes=@('native','ultra quality','quality','balanced','performance','ultra performance')
    foreach($sr in 'dlss','xess','fsr','off'){
        $n=0
        foreach($size in '1280x720','1280x800','1664x936','1680x1050','1920x1080','1920x1200','2560x1080','2560x1440','2560x1600','3440x1440','3840x1600','3840x2160','3840x2400','5120x1440','5120x2160'){
            $preset=$modes[($n%6)]
            $n++
            $fg=if($sr -eq 'off'){'off'}else{'2x'}
            $text=$base -replace '(?m)^upscaler\s*=.*$',"upscaler = $sr" -replace '(?m)^generation\s*=.*$',"generation = $fg" -replace '(?m)^generator\s*=.*$',"generator = fsr" -replace '(?m)^resolution\s*=.*$',"resolution = $size" -replace '(?m)^mode\s*=.*$',"mode = $preset"
            [IO.File]::WriteAllText($test,$text)
            $out=(& $bin config 2>&1) -join [Environment]::NewLine
            if($LASTEXITCODE -ne 0 -or !$out.Contains("LARP_UPSCALER=$sr") -or !$out.Contains("LARP_RESOLUTION=$size") -or !$out.Contains("LARP_FRAME_GENERATION=$fg") -or !$out.Contains("LARP_UPSCALER_SCALE=")){throw "Config mismatch $sr $size $fg $preset $out"}
            $checks++
        }
    }
    Write-Output "$checks launcher configuration combinations passed. No GPU output measured."
}finally{
    $env:FUSION_CONFIG=$before
    if(Test-Path -LiteralPath $test){Remove-Item -LiteralPath $test}
}
