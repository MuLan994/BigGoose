# Compile against the SDK. Windows and .NET Framework supply these APIs at runtime.
$kits = Get-ItemPropertyValue 'HKLM:\SOFTWARE\Microsoft\Windows Kits\Installed Roots' KitsRoot10
$winmd = Get-ChildItem (Join-Path $kits 'UnionMetadata/10.*/Windows.winmd') -File |
    Sort-Object { [version]$_.Directory.Name } -Descending | Select-Object -First 1
if (!$winmd) { throw 'Install the Windows 10 or 11 SDK with Windows.winmd.' }
"/reference:$($winmd.FullName)"
'/reference:System.Runtime.dll'
'/reference:System.Runtime.InteropServices.WindowsRuntime.dll'
'/reference:System.Runtime.WindowsRuntime.dll'
