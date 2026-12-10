param(
    [switch]$ValidateOnly,
    [switch]$ValidateUiOnly,
    [switch]$VerifyPackageOnly,
    [string]$GameDirectory,
    [string]$SettingsPath
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$packageRoot = if (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'bin/fusion-runtime.exe')) { $PSScriptRoot } else { Split-Path -Parent $PSScriptRoot }
$engineExe = Join-Path $packageRoot 'bin/fusion-runtime.exe'
$shaderDir = Join-Path $packageRoot 'bin/shader-replace'
$settingsFile = if ($SettingsPath) { $SettingsPath } else { Join-Path $env:LOCALAPPDATA 'FusionLarp/launcher-settings.json' }

function Test-Installation([string]$folder) {
    $issues = [System.Collections.Generic.List[string]]::new()
    if (!(Test-Path -LiteralPath $engineExe -PathType Leaf)) { $issues.Add('缺少 bin/fusion-runtime.exe') }
    if (!(Test-Path -LiteralPath $shaderDir -PathType Container) -or
        @((Get-ChildItem -LiteralPath $shaderDir -Filter '*.dxil' -File -Recurse -ErrorAction SilentlyContinue)).Count -eq 0) {
        $issues.Add('缺少已编译的 shader-replace 着色器')
    }
    if ([string]::IsNullOrWhiteSpace($folder) -or !(Test-Path -LiteralPath (Join-Path $folder 'game_scarlett_master.exe') -PathType Leaf)) {
        $issues.Add('游戏目录中未找到 game_scarlett_master.exe')
    }
    return @($issues)
}

function Test-PackageHashes {
    $manifestFile = Join-Path $packageRoot 'manifest.json'
    if (!(Test-Path -LiteralPath $manifestFile -PathType Leaf)) { return @('缺少 manifest.json') }
    try { $manifest = Get-Content -LiteralPath $manifestFile -Raw -Encoding utf8 | ConvertFrom-Json }
    catch { return @('manifest.json 无法解析') }
    $issues = [System.Collections.Generic.List[string]]::new()
    foreach ($entry in $manifest.files) {
        $path = [IO.Path]::GetFullPath((Join-Path $packageRoot $entry.path))
        if (!$path.StartsWith($packageRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
            $issues.Add("清单包含包外路径：$($entry.path)")
            continue
        }
        if (!(Test-Path -LiteralPath $path -PathType Leaf)) { $issues.Add("缺少文件：$($entry.path)"); continue }
        $actual = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($actual -ne [string]$entry.sha256) { $issues.Add("文件不匹配：$($entry.path)") }
    }
    return @($issues)
}

function Load-Settings {
    $defaults = [ordered]@{ gameDirectory = ''; console = 'series-s'; upscaler = 'auto'; frameGeneration = 'off'; generator = 'auto'; dlssBackend = 'ngx'; sdlController = 'off'; streamBudget = 'auto' }
    if (Test-Path -LiteralPath $settingsFile -PathType Leaf) {
        try {
            $saved = Get-Content -LiteralPath $settingsFile -Raw -Encoding utf8 | ConvertFrom-Json
            foreach ($key in @($defaults.Keys)) {
                if ($saved.PSObject.Properties.Name -contains $key -and $null -ne $saved.$key) { $defaults[$key] = [string]$saved.$key }
            }
        } catch { Write-Warning "配置文件无法读取，使用默认值：$($_.Exception.Message)" }
    }
    return $defaults
}

function Save-Settings($settings) {
    $parent = Split-Path -Parent $settingsFile
    if (!(Test-Path -LiteralPath $parent)) { New-Item -ItemType Directory -Force -Path $parent | Out-Null }
    $tempFile = "$settingsFile.tmp"
    $settings | ConvertTo-Json -Depth 3 | Set-Content -LiteralPath $tempFile -Encoding utf8
    Move-Item -LiteralPath $tempFile -Destination $settingsFile -Force
}

function New-LaunchSpec($settings) {
    $issues = @(Test-Installation $settings.gameDirectory)
    if ($issues.Count -gt 0) { throw ($issues -join '；') }
    if ($settings.console -notin @('series-s', 'series-x')) { throw '无效的主机档位' }
    if ($settings.upscaler -notin @('auto', 'off', 'dlss', 'fsr', 'dittosr')) { throw '无效的超分模式' }
    if ($settings.frameGeneration -notin @('off', '2x', '3x', '4x', '5x', '6x', 'xess-2x', 'xess-3x', 'xess-4x')) { throw '无效的帧生成模式' }
    if ($settings.generator -notin @('auto', 'dlss', 'fsr', 'mvfg', 'ditto', 'xess')) { throw '无效的帧生成器' }
    if ($settings.dlssBackend -notin @('ngx', 'streamline')) { throw '无效的 DLSS 帧生成后端' }
    if ($settings.sdlController -notin @('off', 'on')) { throw '无效的 SDL3 手柄设置' }
    if ($settings.frameGeneration -ne 'off' -and $settings.dlssBackend -eq 'streamline') {
        if ($settings.generator -ne 'dlss') { throw 'Streamline 需要明确选择 DLSS 帧生成器' }
        if ($settings.PSObject.Properties.Name -contains 'reflex' -and $settings.reflex -eq 'off') { throw 'Streamline 帧生成需要开启 NVIDIA Reflex' }
        foreach ($dll in @('sl.interposer.dll', 'sl.common.dll', 'sl.dlss_g.dll', 'sl.reflex.dll', 'sl.pcl.dll')) {
            if (!(Test-Path -LiteralPath (Join-Path $packageRoot "bin/streamline/$dll") -PathType Leaf)) { throw "Streamline 缺少 bin/streamline/$dll" }
        }
        if (!(Test-Path -LiteralPath (Join-Path $packageRoot 'bin/dlss/nvngx_dlssg.dll') -PathType Leaf)) { throw 'DLSS 帧生成模型缺失' }
    }
    if ($settings.sdlController -eq 'on' -and !(Test-Path -LiteralPath (Join-Path $packageRoot 'bin/sdl/SDL3.dll') -PathType Leaf)) { throw 'SDL3.dll 缺失' }
    if ($settings.streamBudget -notin @('auto', '1500', '2000', '2500', '3000', '4000', '6000')) { throw '无效的纹理流预算' }
    if ($settings.frameGeneration -ne 'off' -and $settings.upscaler -eq 'off') { throw '帧生成需要开启核心的超分模式' }
    $upscalerFiles = [ordered]@{
        dlss = 'bin/dlss/nvngx_dlss.dll'
        fsr = 'bin/fsr/amd_fidelityfx_upscaler_dx12.dll'
        dittosr = 'bin/dittosr/amd_fidelityfx_dx12.dll'
    }
    if ($settings.upscaler -in @('dlss', 'fsr', 'dittosr')) {
        $required = $upscalerFiles[$settings.upscaler]
        if (!(Test-Path -LiteralPath (Join-Path $packageRoot $required) -PathType Leaf)) { throw "缺少超分组件 $required" }
        if ($settings.upscaler -eq 'fsr' -and !(Test-Path -LiteralPath (Join-Path $packageRoot 'bin/fsr/amd_fidelityfx_loader_dx12.dll') -PathType Leaf)) {
            throw 'FSR 缺少 bin/fsr/amd_fidelityfx_loader_dx12.dll'
        }
    }
    if ($settings.frameGeneration -ne 'off' -and $settings.upscaler -eq 'auto') {
        $available = @($upscalerFiles.Values | Where-Object { Test-Path -LiteralPath (Join-Path $packageRoot $_) -PathType Leaf })
        if ($available.Count -eq 0) { throw '帧生成需要先提供至少一种超分组件（DLSS、FSR 或 DittoSR）' }
    }
    if ($settings.frameGeneration -like 'xess-*') {
        foreach ($dll in @('libxess_fg.dll', 'libxell.dll')) {
            if (!(Test-Path -LiteralPath (Join-Path $packageRoot "bin/xess/$dll") -PathType Leaf)) { throw "XeSS 缺少 bin/xess/$dll" }
        }
    }
    $gameExe = Join-Path $settings.gameDirectory 'game_scarlett_master.exe'
    $environment = [ordered]@{
        LARP_GAME_DIR = $settings.gameDirectory
        LARP_CACHE_DIR = (Join-Path $packageRoot 'cache')
        LARP_PIPELINE_CACHE_DIR = (Join-Path $packageRoot 'cache/pipelines')
        LARP_DATA_DIR = (Join-Path $env:LOCALAPPDATA 'FusionLarp/data')
        LARP_LANGUAGE = 'zh-CN'
    }
    if ($settings.upscaler -ne 'auto') { $environment.LARP_UPSCALER = $settings.upscaler }
    if ($settings.sdlController -eq 'on') { $environment.LARP_SDL_PATH = Join-Path $packageRoot 'bin/sdl' }
    if ($settings.frameGeneration -like 'xess-*') {
        $environment.LARP_XESS_FG = $settings.frameGeneration.Substring(5)
        $environment.LARP_XESS_PATH = Join-Path $packageRoot 'bin/xess'
    } elseif ($settings.frameGeneration -ne 'off') {
        $environment.LARP_FRAME_GENERATION = $settings.frameGeneration
        if ($settings.generator -ne 'auto') { $environment.LARP_FRAME_GENERATOR = $settings.generator }
    } else {
        $environment.LARP_FRAME_GENERATION = 'off'
    }
    if ($settings.frameGeneration -ne 'off' -and $settings.generator -eq 'dlss' -and $settings.dlssBackend -eq 'streamline') {
        $environment.LARP_FG_BACKEND = 'streamline'
        $environment.LARP_STREAMLINE_DIR = Join-Path $packageRoot 'bin/streamline'
    } else { $environment.LARP_FG_BACKEND = 'ngx' }
    if (Test-Path -LiteralPath (Join-Path $packageRoot 'bin/dlss') -PathType Container) { $environment.LARP_DLSS_PATH = Join-Path $packageRoot 'bin/dlss' }
    if (Test-Path -LiteralPath (Join-Path $packageRoot 'bin/fsr') -PathType Container) { $environment.LARP_FSR_PATH = Join-Path $packageRoot 'bin/fsr' }
    $arguments = @('run', $gameExe, '--execute', '--console', $settings.console)
    if ($settings.streamBudget -ne 'auto') { $arguments += @('--stream-budget', $settings.streamBudget) }
    return [pscustomobject]@{ executable = $engineExe; workingDirectory = $packageRoot; arguments = $arguments; environment = $environment }
}

function Start-Core($spec) {
    $process = [System.Diagnostics.ProcessStartInfo]::new()
    $process.FileName = $spec.executable
    $process.WorkingDirectory = $spec.workingDirectory
    $process.UseShellExecute = $false
    # The game path ends in .exe and Windows file names cannot contain quotes.
    # ProcessStartInfo.Arguments and EnvironmentVariables work in Windows PowerShell 5.1 too.
    $process.Arguments = (@($spec.arguments | ForEach-Object { '"' + $_ + '"' }) -join ' ')
    foreach ($key in @('LARP_FG_BACKEND', 'LARP_STREAMLINE_DIR', 'LARP_STREAMLINE_VERIFY', 'LARP_SDL_PATH')) { $process.EnvironmentVariables.Remove($key) }
    foreach ($key in $spec.environment.Keys) { $process.EnvironmentVariables[$key] = $spec.environment[$key] }
    [void][System.Diagnostics.Process]::Start($process)
}

$settings = Load-Settings
if ($GameDirectory) { $settings.gameDirectory = $GameDirectory }
if ($ValidateOnly) {
    try { New-LaunchSpec $settings | ConvertTo-Json -Depth 5; exit 0 }
    catch { Write-Error $_.Exception.Message; exit 1 }
}
if ($VerifyPackageOnly) {
    $issues = @(Test-PackageHashes)
    if ($issues.Count) { $issues | ForEach-Object { Write-Error $_ }; exit 1 }
    Write-Output 'package hashes verified'
    exit 0
}

Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
[System.Windows.Forms.Application]::EnableVisualStyles()
$form = [System.Windows.Forms.Form]::new()
$form.Text = 'BigGoose'
$form.ClientSize = [Drawing.Size]::new(650, 335)
$form.StartPosition = 'CenterScreen'
$form.FormBorderStyle = 'FixedDialog'
$form.MaximizeBox = $false

function Label([string]$text, [int]$x, [int]$y, [int]$w = 90) {
    $control = [System.Windows.Forms.Label]::new()
    $control.Text = $text; $control.Location = [Drawing.Point]::new($x, $y); $control.Size = [Drawing.Size]::new($w, 28)
    $form.Controls.Add($control)
}
function Combo([string[]]$choices, [string]$selected, [int]$x, [int]$y, [int]$w) {
    $control = [System.Windows.Forms.ComboBox]::new()
    $control.DropDownStyle = 'DropDownList'; $control.Location = [Drawing.Point]::new($x, $y); $control.Size = [Drawing.Size]::new($w, 28)
    [void]$control.Items.AddRange([object[]]$choices)
    $control.SelectedItem = if ($selected -in $choices) { $selected } else { $choices[0] }
    $form.Controls.Add($control)
    return $control
}
function Button([string]$text, [int]$x, [int]$y, [int]$w) {
    $control = [System.Windows.Forms.Button]::new()
    $control.Text = $text; $control.Location = [Drawing.Point]::new($x, $y); $control.Size = [Drawing.Size]::new($w, 31)
    $form.Controls.Add($control)
    return $control
}

Label '游戏目录' 18 23
$folder = [System.Windows.Forms.TextBox]::new()
$folder.Location = [Drawing.Point]::new(105, 20); $folder.Size = [Drawing.Size]::new(420, 27); $folder.Text = $settings.gameDirectory
$form.Controls.Add($folder)
$browse = Button '浏览…' 535 18 95
$browse.Add_Click({
    $dialog = [System.Windows.Forms.FolderBrowserDialog]::new()
    if ($folder.Text -and (Test-Path -LiteralPath $folder.Text)) { $dialog.SelectedPath = $folder.Text }
    if ($dialog.ShowDialog() -eq 'OK') { $folder.Text = $dialog.SelectedPath }
})
Label '主机档位' 18 68
$console = Combo @('series-s', 'series-x') $settings.console 105 64 160
Label '超分' 345 68 65
$upscaler = Combo @('auto', 'off', 'dlss', 'fsr', 'dittosr') $settings.upscaler 415 64 215
Label '帧生成' 18 111
$fg = Combo @('off', '2x', '3x', '4x', '5x', '6x', 'xess-2x', 'xess-3x', 'xess-4x') $settings.frameGeneration 105 107 160
Label '生成器' 345 111 65
$generator = Combo @('auto', 'dlss', 'fsr', 'mvfg', 'ditto', 'xess') $settings.generator 415 107 215
$recommend = Button '应用保守推荐' 18 158 145
$recommend.Add_Click({ $console.SelectedItem = 'series-s'; $upscaler.SelectedItem = 'auto'; $fg.SelectedItem = 'off'; $generator.SelectedItem = 'auto' })
$verify = Button '检查核心文件' 175 158 135
$verify.Add_Click({
    $issues = @(Test-PackageHashes)
    $status.Text = if ($issues.Count) { $issues -join '；' } else { '核心文件校验通过。' }
})
$zipLogs = Button '打包诊断日志' 322 158 140
$zipLogs.Add_Click({
    try {
        $process = [System.Diagnostics.ProcessStartInfo]::new()
        $process.FileName = $engineExe
        $process.WorkingDirectory = $packageRoot
        $process.UseShellExecute = $false
        $process.CreateNoWindow = $true
        $process.RedirectStandardOutput = $true
        $process.Arguments = 'zip-logs'
        $process.EnvironmentVariables['LARP_DATA_DIR'] = Join-Path $env:LOCALAPPDATA 'FusionLarp/data'
        $running = [System.Diagnostics.Process]::Start($process)
        $output = $running.StandardOutput.ReadToEnd()
        $running.WaitForExit()
        if ($running.ExitCode -ne 0) { throw "核心返回退出码 $($running.ExitCode)" }
        $status.Text = "日志已打包。$($output.Trim())"
    } catch { $status.Text = "打包日志失败：$($_.Exception.Message)" }
})
$status = [System.Windows.Forms.Label]::new()
$status.Location = [Drawing.Point]::new(18, 205); $status.Size = [Drawing.Size]::new(612, 55)
$status.Text = '首次启动需编译着色器；请等待进度完成。帧生成倍率是目标值，实际生效值取决于生成器与硬件。'
$form.Controls.Add($status)
$start = Button '启动游戏' 485 278 145
$start.Add_Click({
    $choice = [ordered]@{ gameDirectory = $folder.Text.Trim(); console = [string]$console.SelectedItem; upscaler = [string]$upscaler.SelectedItem; frameGeneration = [string]$fg.SelectedItem; generator = [string]$generator.SelectedItem }
    try {
        $spec = New-LaunchSpec $choice
        Save-Settings $choice
        Start-Core $spec
        $status.Text = '核心已启动。游戏运行日志可在数据目录或核心日志目录查看。'
    } catch { [System.Windows.Forms.MessageBox]::Show($_.Exception.Message, '无法启动', 'OK', 'Error') | Out-Null }
})
if ($ValidateUiOnly) {
    [pscustomobject]@{ controls = $form.Controls.Count; title = $form.Text; console = [string]$console.SelectedItem } | ConvertTo-Json
    $form.Dispose()
    exit 0
}
[void][System.Windows.Forms.Application]::Run($form)
