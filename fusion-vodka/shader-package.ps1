# List relative paths, including the NVIDIA variant. Only the build tree
# may contain retired replacements. Never silently ignore them in a package.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Directory, [switch]$BuildOutput)
$ErrorActionPreference = 'Stop'
$source = Join-Path $PSScriptRoot 'upstream/crates/larp-gpu/src/retired_shaders.rs'
$text = [IO.File]::ReadAllText($source) -replace '//[^\r\n]*',''
$list = [regex]::Match($text, '^\s*const\s+RETIRED\s*:\s*&\[&str\]\s*=\s*&\[\s*(?:"(?<stem>[a-f0-9]{16}\.[a-z]+)"\s*,\s*)+\];\s*$')
if (!$list.Success) { throw "Could not parse RETIRED in $source. Review the shader packaging rules." }
$retired = @($list.Groups['stem'].Captures | ForEach-Object { $_.Value })
$folder = Get-Item -LiteralPath $Directory -Force
if (!$folder.PSIsContainer -or ($folder.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
    throw 'Expected a plain shader-replace directory.'
}
$paths = @(foreach ($entry in Get-ChildItem -LiteralPath $folder.FullName -Recurse -Force) {
    if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Unexpected shader link: $($entry.Name)" }
    if ($entry.PSIsContainer) { continue }
    $relative = [IO.Path]::GetRelativePath($folder.FullName,$entry.FullName).Replace('\','/')
    if ($retired -ccontains ($relative -creplace '\.[^/.]+$','')) {
        if ($BuildOutput) { continue }
        throw "Retired replacement: $relative. Stage a fresh distribution with only the files listed by shader-package.ps1 -Directory upstream/target/shader-replace -BuildOutput."
    }
    $relative
})
if (($BuildOutput -and $paths.Count -ne 183) -or $paths -cnotcontains 'nvidia-od/191ecaed66eea3b1.compute.dxil') {
    throw 'Expected the 2.1 shader set including the NVIDIA variant.'
}
$paths
