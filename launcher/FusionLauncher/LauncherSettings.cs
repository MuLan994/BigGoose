using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;

namespace FusionLauncher;

internal sealed class LauncherSettings
{
    public string GameDirectory { get; set; } = "";
    public string Console { get; set; } = "series-s";
    public string Resolution { get; set; } = "1080p";
    public string FrameRate { get; set; } = "30";
    public string TextureDetail { get; set; } = "full";
    public string StreamBudget { get; set; } = "auto";
    public string Upscaler { get; set; } = "auto";
    public string UpscalerScale { get; set; } = "quality";
    public string FrameGeneration { get; set; } = "off";
    public string Generator { get; set; } = "auto";
    public string DlssBackend { get; set; } = "ngx";
    public string MvfgGhost { get; set; } = "0";
    public string Controls { get; set; } = "auto";
    public string PromptStyle { get; set; } = "auto";
    public bool SkipIntro { get; set; }
    public string SdlController { get; set; } = "off";
    public string Reflex { get; set; } = "off";
    public string AntiLag2 { get; set; } = "off";
    public string Adapter { get; set; } = "auto";
    public string UiLanguage { get; set; } = "system";
    public Dictionary<string, string> TitleOptions { get; set; } = new(StringComparer.Ordinal)
    {
        ["language"] = "zh-CN"
    };
    public string PipelineCacheDirectory { get; set; } = "";
    public bool WorldSmithEnabled { get; set; }
    public bool GpuCrashDiagnostics { get; set; } = true;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    internal static string SettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "FusionLarp", "launcher-settings.json");

    internal static LauncherSettings Load(string? path = null)
    {
        path ??= SettingsPath;
        if (!File.Exists(path)) return new();
        try { return JsonSerializer.Deserialize<LauncherSettings>(File.ReadAllText(path), JsonOptions) ?? new(); }
        catch (JsonException) { return new(); }
    }

    internal void Save(string? path = null)
    {
        path ??= SettingsPath;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(this, JsonOptions));
        File.Move(temporary, path, true);
    }

    internal LauncherSettings Copy()
    {
        var copy = (LauncherSettings)MemberwiseClone();
        copy.TitleOptions = new Dictionary<string, string>(TitleOptions ?? new(), StringComparer.Ordinal);
        return copy;
    }
}

internal sealed record SdkFiles(bool Dlss, bool DlssFg, bool Fsr, bool Ditto, bool Xess)
{
    internal bool AnyUpscaler => Dlss || Fsr || Ditto;
    internal bool FsrFg { get; init; }
    internal bool Streamline { get; init; }

    internal static SdkFiles Detect(string root)
    {
        bool Has(string path) => File.Exists(Path.Combine(root, path));
        return new(
            Has(@"bin\dlss\nvngx_dlss.dll"),
            Has(@"bin\dlss\nvngx_dlssg.dll"),
            Has(@"bin\fsr\amd_fidelityfx_loader_dx12.dll") &&
                Has(@"bin\fsr\amd_fidelityfx_upscaler_dx12.dll"),
            Has(@"bin\dittosr\amd_fidelityfx_dx12.dll"),
            Has(@"bin\xess\libxess_fg.dll") && Has(@"bin\xess\libxell.dll"))
        {
            FsrFg = Has(@"bin\fsr\amd_fidelityfx_loader_dx12.dll") &&
                Has(@"bin\fsr\amd_fidelityfx_upscaler_dx12.dll") &&
                Has(@"bin\fsr\amd_fidelityfx_framegeneration_dx12.dll"),
            Streamline = new[] { "sl.interposer.dll", "sl.common.dll", "sl.dlss_g.dll", "sl.reflex.dll", "sl.pcl.dll" }
                .All(name => Has(Path.Combine("bin", "streamline", name)))
        };
    }
}

internal sealed record Recommendation(LauncherSettings Settings, string Reason);

internal static class RenderBudget
{
    internal static (int Width, int Height)? InternalSize(string resolution, string upscaler, string scale)
    {
        var output = resolution switch
        {
            "720p" => (1280, 720),
            "936p" => (1664, 936),
            "1080p" => (1920, 1080),
            "1440p" => (2560, 1440),
            "4k" => (3840, 2160),
            "3440x1440" => (3440, 1440),
            "5120x1440" => (5120, 1440),
            _ => ((int Width, int Height)?)null
        };
        if (output is null || upscaler == "auto") return null;
        var factor = upscaler == "off" ? 2.0 / 3.0 : scale switch
        {
            "native" => 1.0,
            "ultra quality" => 0.77,
            "quality" => 2.0 / 3.0,
            "balanced" => 0.58,
            "performance" => 0.5,
            "ultra performance" => 1.0 / 3.0,
            _ => 0.0
        };
        if (factor <= 0) return null;
        static int Aligned(int size, double ratio) => Math.Max(16, (int)Math.Round(size * ratio / 16.0) * 16);
        return (Aligned(output.Value.Width, factor), Aligned(output.Value.Height, factor));
    }
}

internal static class Recommender
{
    internal static Dictionary<string, string> RecommendedPictureOptions(string gameLanguage)
    {
        var result = TitleSettingCatalog.All.ToDictionary(item => item.Key, _ => "default", StringComparer.Ordinal);
        result["language"] = gameLanguage;
        return result;
    }

    internal static Recommendation For(Hardware hardware, SdkFiles sdk)
    {
        var gpu = hardware.BestGpu;
        var vram = gpu?.VramGiB ?? 0;
        var strong = vram >= 15.5 && hardware.RamGiB >= 24 && hardware.LogicalProcessors >= 8;
        var medium = vram >= 5.5 && hardware.RamGiB >= 16 && hardware.LogicalProcessors >= 6;
        var upscaler = gpu?.IsNvidia == true && sdk.Dlss ? "dlss"
            : sdk.Fsr ? "fsr" : sdk.Ditto ? "dittosr" : "auto";
        var generationRequested = vram >= 7.5 && upscaler != "auto";
        // Make the recommendation executable: the runtime's automatic generator
        // may try NGX on an RTX 20/30 even though those cards have no DLSS FG.
        var generator = !generationRequested ? "auto"
            : gpu?.IsNvidia == true && sdk.DlssFg &&
              System.Text.RegularExpressions.Regex.IsMatch(gpu.Name, @"\bRTX\s*(40|50)\d{2}\b",
                  System.Text.RegularExpressions.RegexOptions.IgnoreCase) ? "dlss"
            : sdk.FsrFg && sdk.Fsr ? "fsr" : "mvfg";
        var settings = new LauncherSettings
        {
            Console = strong ? "series-x" : "series-s",
            Resolution = strong && hardware.ScreenHeight >= 1440 ? "1440p"
                : medium && hardware.ScreenHeight >= 1080 ? "1080p" : "720p",
            FrameRate = strong ? "40" : "30",
            // On 8 GiB cards the automatic streaming pool is about 2.4 GiB.
            // Full textures repeatedly exhaust that pool in actual gameplay logs.
            TextureDetail = vram >= 11.5 ? "full" : vram >= 6 ? "1 level down" : "2 levels down",
            // Below 10 GiB the core already sizes the title's pool from the
            // current DXGI process budget; a fixed launcher value bypasses it.
            StreamBudget = vram >= 15.5 ? "auto" : vram >= 11.5 ? "3000" : vram >= 5.5 ? "auto" : "1500",
            Upscaler = upscaler,
            UpscalerScale = strong || vram >= 10 ? "quality" : vram >= 6 ? "balanced" : "performance",
            FrameGeneration = generationRequested ? "2x" : "off",
            Generator = generator,
            Controls = "auto",
            Reflex = gpu?.IsNvidia == true ? "on" : "off",
            AntiLag2 = "off",
            Adapter = gpu?.Name ?? "auto"
        };
        var explanation = gpu is null
            ? "未读取到显卡。\n建议 Series S · 720p · 30 FPS。"
            : $"{gpu.Name}\n显存 {vram:F1} GiB · 内存 {hardware.RamGiB:F1} GiB\n" +
              $"建议 {(settings.Console == "series-x" ? "Series X" : "Series S")} · {settings.Resolution} · {settings.FrameRate} FPS。";
        explanation += settings.FrameGeneration == "off"
            ? "\n缺少可用超分组件或显存不足；帧生成关闭。"
            : $"\n帧生成器 {generator.ToUpperInvariant()} 2x；纹理流预算 {(settings.StreamBudget == "auto" ? "随显存动态调整" : settings.StreamBudget + " MiB")}。";
        return new(settings, explanation);
    }
}

internal static class LaunchLogic
{
    private static readonly Dictionary<string, string[]> Allowed = new(StringComparer.Ordinal)
    {
        [nameof(LauncherSettings.Console)] = ["series-s", "series-x"],
        [nameof(LauncherSettings.Resolution)] = ["auto", "720p", "936p", "1080p", "1440p", "4k", "3440x1440", "5120x1440"],
        [nameof(LauncherSettings.FrameRate)] = ["30", "40", "60"],
        [nameof(LauncherSettings.TextureDetail)] = ["full", "1 level down", "2 levels down"],
        [nameof(LauncherSettings.StreamBudget)] = ["auto", "1500", "2000", "2500", "3000", "4000", "6000"],
        [nameof(LauncherSettings.Upscaler)] = ["auto", "off", "dlss", "fsr", "dittosr"],
        [nameof(LauncherSettings.UpscalerScale)] = ["native", "ultra quality", "quality", "balanced", "performance", "ultra performance"],
        [nameof(LauncherSettings.FrameGeneration)] = ["off", "2x", "3x", "4x", "5x", "6x", "xess-2x", "xess-3x", "xess-4x"],
        [nameof(LauncherSettings.Generator)] = ["auto", "dlss", "fsr", "mvfg", "ditto", "xess"],
        [nameof(LauncherSettings.DlssBackend)] = ["ngx", "streamline"],
        [nameof(LauncherSettings.MvfgGhost)] = ["0", "25", "50", "75", "100"],
        [nameof(LauncherSettings.Controls)] = ["auto", "mnk", "pad"],
        [nameof(LauncherSettings.PromptStyle)] = ["auto", "xbox", "playstation", "keys"],
        [nameof(LauncherSettings.SdlController)] = ["off", "on"],
        [nameof(LauncherSettings.Reflex)] = ["off", "on", "boost"],
        [nameof(LauncherSettings.AntiLag2)] = ["off", "on"]
    };

    internal static void Validate(LauncherSettings s, SdkFiles sdk, string root)
    {
        foreach (var (key, options) in Allowed)
        {
            var value = typeof(LauncherSettings).GetProperty(key)!.GetValue(s) as string;
            if (value is null || !options.Contains(value, StringComparer.Ordinal))
                throw new InvalidOperationException($"无效设置：{key} = {value}");
        }
        if (!File.Exists(Path.Combine(root, "bin", "fusion-runtime.exe")))
            throw new FileNotFoundException("缺少融合核心 bin\\fusion-runtime.exe");
        if (!Directory.Exists(Path.Combine(root, "bin", "shader-replace")) ||
            !Directory.EnumerateFiles(Path.Combine(root, "bin", "shader-replace"), "*.dxil", SearchOption.AllDirectories).Any())
            throw new FileNotFoundException("缺少已编译的 shader-replace 着色器");
        var gameFiles = GameFileInspector.Inspect(s.GameDirectory);
        if (!gameFiles.ExecutableFound)
            throw new FileNotFoundException("游戏目录中未找到 game_scarlett_master.exe");
        if (gameFiles.Error is not null) throw new InvalidDataException(gameFiles.Error);
        if (gameFiles.Missing.Count != 0)
            throw new FileNotFoundException($"游戏目录缺少 {gameFiles.Missing.Count} 个布局清单文件；首个：{gameFiles.Missing[0]}");
        if (s.Upscaler == "dlss" && !sdk.Dlss) throw new FileNotFoundException("缺少 bin\\dlss\\nvngx_dlss.dll");
        if (s.Upscaler == "fsr" && !sdk.Fsr) throw new FileNotFoundException("缺少 bin\\fsr\\amd_fidelityfx_loader_dx12.dll");
        if (s.Upscaler == "dittosr" && !sdk.Ditto) throw new FileNotFoundException("缺少 bin\\dittosr\\amd_fidelityfx_dx12.dll");
        if (s.SdlController == "on" && !File.Exists(Path.Combine(root, "bin", "sdl", "SDL3.dll")))
            throw new FileNotFoundException("SDL3 手柄后端缺少 bin\\sdl\\SDL3.dll");
        if (s.FrameGeneration != "off")
        {
            if (s.DlssBackend == "streamline" && s.Generator != "dlss")
                throw new InvalidOperationException("Streamline 仅适用于明确选择 DLSS 帧生成器");
            if (s.DlssBackend == "streamline" && s.Reflex == "off")
                throw new InvalidOperationException("Streamline 帧生成需要开启 NVIDIA Reflex");
            if (s.DlssBackend == "streamline" && (!sdk.Streamline || !sdk.DlssFg))
                throw new FileNotFoundException("Streamline 帧生成组件不完整：检查 bin\\streamline 中的 sl.*.dll 和 bin\\dlss\\nvngx_dlssg.dll");
            if (s.Generator == "xess" != s.FrameGeneration.StartsWith("xess-", StringComparison.Ordinal))
                throw new InvalidOperationException("XeSS 帧生成器与倍率不匹配");
            if (!FrameGenerationChoices.For(s.Generator).Contains(s.FrameGeneration, StringComparer.Ordinal))
                throw new InvalidOperationException("该帧生成器不支持选定倍率");
            if (s.Upscaler == "off") throw new InvalidOperationException("帧生成需要开启超分");
            if (s.Upscaler == "auto" && !sdk.AnyUpscaler)
                throw new InvalidOperationException("帧生成需要先放置 DLSS、FSR 或 DittoSR 超分组件");
            if (s.FrameGeneration.StartsWith("xess-", StringComparison.Ordinal))
            {
                if (!sdk.Xess) throw new FileNotFoundException("XeSS 需要 bin\\xess\\libxess_fg.dll 与 libxell.dll");
            }
            else
            {
                if (s.Generator == "dlss" && !sdk.DlssFg) throw new FileNotFoundException("DLSS 帧生成需要 bin\\dlss\\nvngx_dlssg.dll");
                if (s.Generator == "fsr" && (!sdk.Fsr || !sdk.FsrFg))
                    throw new FileNotFoundException("FSR 帧生成需要 bin\\fsr 中的 loader、upscaler 和 framegeneration 三个 DLL");
                if (s.Generator == "ditto" && !sdk.Ditto) throw new FileNotFoundException("DittoSR 帧生成组件缺失");
            }
        }
    }

    internal static ProcessStartInfo CreateProcess(LauncherSettings s, string root)
    {
        var sdk = SdkFiles.Detect(root);
        Validate(s, sdk, root);
        var game = Path.Combine(s.GameDirectory, "game_scarlett_master.exe");
        var info = new ProcessStartInfo(Path.Combine(root, "bin", "fusion-runtime.exe"))
        {
            WorkingDirectory = root,
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };
        foreach (var argument in new[] { "run", game, "--execute", "--console", s.Console })
            info.ArgumentList.Add(argument);
        if (s.StreamBudget != "auto")
        {
            info.ArgumentList.Add("--stream-budget");
            info.ArgumentList.Add(s.StreamBudget);
        }
        if (s.WorldSmithEnabled)
        {
            info.ArgumentList.Add("--worldsmith");
        }
        // UI choices must not be silently overridden by an old shell session.
        foreach (var name in new[]
        {
            "LARP_NATIVE_OUTPUT", "LARP_NATIVE_SIZE", "LARP_RESOLUTION", "LARP_UPSCALER",
            "LARP_UPSCALER_SCALE", "LARP_FRAME_GENERATOR", "LARP_MVFG_GHOST", "LARP_XESS_FG", "LARP_XESS_PATH",
            "LARP_FG_BACKEND", "LARP_STREAMLINE_DIR", "LARP_STREAMLINE_VERIFY",
            "LARP_SDL_PATH",
            "LARP_ADAPTER", "LARP_DLSS_PATH", "LARP_FSR_PATH", "LARP_DITTOSR_PATH",
            "LARP_PIPELINE_CACHE_DIR", "LARP_D3D12_DRED", "LARP_CONTROLS_INI",
            "LARP_LANGUAGE", "LARP_SHARPENING", "LARP_HUD_PLACEMENT", "LARP_HUD_SCALE",
            "LARP_EXPOSURE", "LARP_CVV", "LARP_FIRST_PERSON", "LARP_IME_DETACH",
            "LARP_PROMPTS", "LARP_SKIP_INTRO"
        }) info.Environment.Remove(name);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        info.Environment["LARP_GAME_DIR"] = s.GameDirectory;
        info.Environment["LARP_CACHE_DIR"] = CacheManager.Root(root);
        info.Environment["LARP_PIPELINE_CACHE_DIR"] = Path.Combine(CacheManager.Root(root), "pipelines");
        info.Environment["LARP_DATA_DIR"] = Path.Combine(local, "FusionLarp", "data");
        info.Environment["LARP_IME_DETACH"] = "1";
        // The launcher owns the game lifecycle. A title exit must return to this UI.
        info.Environment["FUSION_RETURN_TO_LAUNCHER"] = "1";
        var controlsIni = ConfigurationFiles.ControlsPath(s.GameDirectory);
        if (File.Exists(controlsIni)) info.Environment["LARP_CONTROLS_INI"] = controlsIni;
        if (s.GpuCrashDiagnostics) info.Environment["LARP_D3D12_DRED"] = "1";
        info.Environment["LARP_FRAME_RATE"] = s.FrameRate;
        info.Environment["LARP_TEXTURE_DETAIL"] = s.TextureDetail;
        info.Environment["LARP_CONTROLS"] = s.Controls;
        info.Environment["LARP_PROMPTS"] = s.PromptStyle == "auto" ? s.Controls switch
        {
            "mnk" => "keys",
            // Let the runtime distinguish a PlayStation pad from XInput.
            "pad" => "auto",
            _ => "auto"
        } : s.PromptStyle;
        if (s.SkipIntro) info.Environment["LARP_SKIP_INTRO"] = "1";
        if (s.SdlController == "on") info.Environment["LARP_SDL_PATH"] = Path.Combine(root, "bin", "sdl");
        info.Environment["LARP_REFLEX"] = s.Reflex;
        info.Environment["LARP_ANTILAG2"] = s.AntiLag2;
        info.Environment["LARP_FRAME_GENERATION"] = s.FrameGeneration.StartsWith("xess-", StringComparison.Ordinal)
            ? "off" : s.FrameGeneration;
        if (s.Resolution != "auto") info.Environment["LARP_RESOLUTION"] = s.Resolution;
        if (s.Upscaler != "auto") info.Environment["LARP_UPSCALER"] = s.Upscaler;
        if (s.Upscaler != "auto" && s.Upscaler != "off") info.Environment["LARP_UPSCALER_SCALE"] = s.UpscalerScale;
        if (s.Adapter != "auto" && !string.IsNullOrWhiteSpace(s.Adapter)) info.Environment["LARP_ADAPTER"] = s.Adapter;
        if (s.FrameGeneration.StartsWith("xess-", StringComparison.Ordinal))
        {
            info.Environment["LARP_XESS_FG"] = s.FrameGeneration[5..];
            info.Environment["LARP_XESS_PATH"] = Path.Combine(root, "bin", "xess");
        }
        else if (s.FrameGeneration != "off" && s.Generator != "auto")
            info.Environment["LARP_FRAME_GENERATOR"] = s.Generator;
        if (s.FrameGeneration != "off" && s.Generator == "dlss" && s.DlssBackend == "streamline")
        {
            info.Environment["LARP_FG_BACKEND"] = "streamline";
            info.Environment["LARP_STREAMLINE_DIR"] = Path.Combine(root, "bin", "streamline");
        }
        if (s.FrameGeneration is not "off" && !s.FrameGeneration.StartsWith("xess-", StringComparison.Ordinal) &&
            s.Generator == "mvfg" && s.MvfgGhost != "0")
            info.Environment["LARP_MVFG_GHOST"] = s.MvfgGhost;
        if (sdk.Dlss) info.Environment["LARP_DLSS_PATH"] = Path.Combine(root, "bin", "dlss");
        if (sdk.Fsr) info.Environment["LARP_FSR_PATH"] = Path.Combine(root, "bin", "fsr");
        if (sdk.Ditto) info.Environment["LARP_DITTOSR_PATH"] = Path.Combine(root, "bin", "dittosr");
        return info;
    }

    internal static void VerifyPackage(string root, IProgress<OperationProgress>? progress = null)
    {
        var manifestPath = Path.Combine(root, "manifest.json");
        using var document = JsonDocument.Parse(File.ReadAllText(manifestPath));
        var files = document.RootElement.GetProperty("files");
        var rootPrefix = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar;
        var total = files.GetArrayLength();
        progress?.Report(new OperationProgress(OperationStage.Verifying, 0, total));
        var completed = 0;
        foreach (var item in files.EnumerateArray())
        {
            var relative = item.GetProperty("path").GetString() ?? "";
            var path = Path.GetFullPath(Path.Combine(root, relative));
            if (!path.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"清单路径越界：{relative}");
            var expected = item.GetProperty("sha256").GetString();
            if (!File.Exists(path)) throw new FileNotFoundException($"缺少文件：{relative}");
            using var stream = File.OpenRead(path);
            var actual = Convert.ToHexString(SHA256.HashData(stream));
            if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"文件校验失败：{relative}");
            completed++;
            progress?.Report(new OperationProgress(OperationStage.Verifying, completed, total));
        }
    }
}

internal static class FrameGenerationChoices
{
    internal static string[] For(string? generator) => generator switch
    {
        "fsr" => ["off", "2x"],
        "ditto" => ["off"],
        "xess" => ["off", "xess-2x", "xess-3x", "xess-4x"],
        _ => ["off", "2x", "3x", "4x", "5x", "6x"]
    };
}
