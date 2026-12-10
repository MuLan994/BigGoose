using System.Diagnostics;

namespace FusionLauncher;

internal sealed record GpuCompatibility(string Adapter, bool? Barycentrics, bool? MeshShaders,
    int? DxrTier)
{
    internal bool WouldExit78 => Barycentrics == false || MeshShaders == false || DxrTier is < 10;
    internal bool FullySupported => Barycentrics == true && MeshShaders == true && DxrTier is >= 11;

    internal string Describe()
    {
        var missing = new List<string>();
        if (Barycentrics == false) missing.Add("SV_Barycentrics");
        if (MeshShaders == false) missing.Add("Mesh Shader / SM 6.6");
        if (DxrTier is < 10) missing.Add("DXR");
        if (missing.Count > 0)
            return LauncherLocale.English
                ? $"{Adapter} lacks {string.Join(", ", missing)}. The runtime would exit with code 78. Graphics quality and frame generation settings cannot add these GPU capabilities. Select another compatible GPU if available."
                : $"{Adapter} 缺少 {string.Join("、", missing)}，融合核心会以代码 78 退出。画质和帧生成设置无法补齐硬件能力；如有其他兼容显卡，请在画面与性能中选择。";
        if (DxrTier is >= 10 and < 11)
            return LauncherLocale.English
                ? $"{Adapter} reports DXR tier 1.0. The game may start, but ray-traced lighting is unavailable and scenes can appear dark."
                : $"{Adapter} 仅支持 DXR tier 1.0。游戏可能启动，但光线追踪照明不可用，场景可能偏暗。";
        if (!FullySupported)
            return LauncherLocale.English
                ? $"Some GPU capabilities could not be verified for {Adapter}; the recommendation is not guaranteed."
                : $"未能确认 {Adapter} 的全部显卡能力，推荐配置不能保证可运行。";
        return LauncherLocale.English
            ? $"{Adapter}: required shader features and DXR tier 1.1+ verified."
            : $"{Adapter}：已确认具备所需着色器能力及 DXR tier 1.1 以上。";
    }

    internal static GpuCompatibility Parse(string output)
    {
        var line = output.Split('\n', StringSplitOptions.TrimEntries)
            .FirstOrDefault(value => value.StartsWith("GPU_CAPS ", StringComparison.Ordinal))
            ?? throw new InvalidDataException("融合核心未返回显卡能力检查结果。");
        var fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Skip(1).Select(part => part.Split('=', 2)).Where(pair => pair.Length == 2)
            .ToDictionary(pair => pair[0], pair => pair[1], StringComparer.Ordinal);
        static bool? Flag(string value) => value switch { "1" => true, "0" => false, "?" => null,
            _ => throw new InvalidDataException("无效的显卡能力检查结果。") };
        var barycentrics = Flag(fields["barycentrics"]);
        var meshShaders = Flag(fields["mesh_shaders"]);
        var tier = fields["dxr_tier"] == "?" ? (int?)null : int.Parse(fields["dxr_tier"]);
        var adapterLine = output.Split('\n', StringSplitOptions.TrimEntries)
            .FirstOrDefault(value => value.StartsWith("D3D12 host device ready: ", StringComparison.Ordinal));
        var adapter = adapterLine is null ? "GPU" : adapterLine["D3D12 host device ready: ".Length..];
        return new(adapter, barycentrics, meshShaders, tier);
    }

    internal static async Task<GpuCompatibility> ProbeAsync(string root, string? adapter)
    {
        var exe = Path.Combine(root, "bin", "fusion-runtime.exe");
        if (!File.Exists(exe)) throw new FileNotFoundException("缺少融合核心。", exe);
        var start = new ProcessStartInfo(exe)
        {
            WorkingDirectory = root,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.ArgumentList.Add("gpu-check");
        start.Environment.Remove("LARP_ADAPTER");
        if (!string.IsNullOrWhiteSpace(adapter) && adapter != "auto")
            start.Environment["LARP_ADAPTER"] = adapter;
        using var process = Process.Start(start) ?? throw new InvalidOperationException("显卡能力检查未能启动。");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            throw new TimeoutException("显卡能力检查超时，请检查显卡驱动。");
        }
        await Task.WhenAll(output, error);
        if (process.ExitCode != 0)
            throw new InvalidOperationException((LauncherLocale.English
                ? "The runtime could not create a usable D3D12 device. Select a compatible discrete GPU and update its driver. Details: "
                : "融合核心无法创建可用的 D3D12 显卡设备。请选用兼容独显并更新驱动。详情：") + error.Result.Trim());
        return Parse(output.Result);
    }
}
