param([Parameter(Mandatory)][string]$Distribution)
$ErrorActionPreference='Stop'
$exe=(Resolve-Path -LiteralPath (Join-Path $Distribution 'Biggoose.exe')).Path
$method=[Reflection.Assembly]::LoadFrom($exe).GetType('Launcher').GetMethod('EnsureTrainerCatalogs',[Reflection.BindingFlags]'NonPublic,Static')
$root=Join-Path $env:TEMP ('catalog-test-'+[guid]::NewGuid().ToString('N'))
$data=Join-Path $root 'data'
try {
    if($method.Invoke($null,@($root.PSObject.BaseObject,$false)) -ne 0 -or (Test-Path $data)){throw 'Disabled mod created files'}
    if($method.Invoke($null,@($root.PSObject.BaseObject,$true)) -ne 3){throw 'Incomplete install'}
    $names=Get-Content "$data/vehicle-names.txt"
    $cars=Get-Content "$data/vehicles.txt"
    $people=Get-Content "$data/ped-models.tsv"
    if($cars.Count -ne 327 -or $names.Count -ne 327 -or $people.Count -ne 2234){throw 'Counts'}
    $keys=@{}
    for($i=0;$i -lt $cars.Count;$i++){
        if($cars[$i] -cnotmatch '^([a-f0-9]{16}) ([a-z0-9_]+) (6x6|12x12)$' -or $Matches[2] -cne $names[$i]){throw "Car $i"}
        $keys.Add($Matches[1],$true)
    }
    foreach($row in $people){
        if($row -cnotmatch '^([a-f0-9]{16})\t[a-f0-9]{8}\t[a-z0-9_]+$'){throw 'Ped format'}
        $keys.Add($Matches[1],$true)
    }
    if(!$keys.ContainsKey('c5dfeb180225a12a') -or !$keys.ContainsKey('6b13b6b43f959856')){throw 'Known keys'}
    Set-Content "$data/vehicles.txt" 'custom'
    if($method.Invoke($null,@($root.PSObject.BaseObject,$true)) -ne 0 -or (Get-Content "$data/vehicles.txt") -ne 'custom'){throw 'Overwrite'}
    Remove-Item -LiteralPath "$data/vehicle-names.txt"
    if($method.Invoke($null,@($root.PSObject.BaseObject,$true)) -ne 1 -or (Get-Content "$data/vehicles.txt") -ne 'custom'){throw 'Partial repair'}
    if(!(Test-Path "$data/Kerosene-LICENSE.txt") -or !(Test-Path "$data/vehicle-names.txt")){throw 'Missing resources'}
    'PASS disabled mod, offline catalog creation, known keys, repeat launch, custom data and partial repair'
} finally {
    if((Split-Path $root -Parent) -eq $env:TEMP -and (Split-Path $root -Leaf) -match '^catalog-test-[0-9a-f]{32}$' -and (Test-Path $root)){
        Remove-Item -LiteralPath $root -Recurse -Force
    }
}
