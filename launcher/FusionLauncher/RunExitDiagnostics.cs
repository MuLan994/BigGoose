namespace FusionLauncher;

internal sealed record RunExitReport(int ExitCode, string Reason, string Advice, string? Evidence,
    string? LogPath)
{
    internal string Message => $"{(LauncherLocale.English ? "Game exited with code " : "游戏异常退出，代码 ")}{ExitCode}" +
        (ExitCode < 0 ? $" (0x{unchecked((uint)ExitCode):X8})" : "") + "\n\n" +
        $"{(LauncherLocale.English ? "Possible cause: " : "可能原因：")}{Reason}\n\n" +
        $"{(LauncherLocale.English ? "What to do: " : "处理建议：")}{Advice}" +
        (Evidence is null ? "" : $"\n\n{(LauncherLocale.English ? "Log evidence: " : "日志依据：")}{Evidence}") +
        (LogPath is null ? "" : $"\n\n{(LauncherLocale.English ? "Run log: " : "本次日志：")}{LogPath}");
}

internal static class RunExitDiagnostics
{
    internal static RunExitReport For(int exitCode, int processId, string? logsDirectory = null,
        DateTime? launchedUtc = null)
    {
        logsDirectory ??= Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FusionLarp", "logs");
        var path = Directory.Exists(logsDirectory)
            ? Directory.EnumerateFiles(logsDirectory, $"run-*-{processId}.log")
                .Where(file => launchedUtc is null || File.GetLastWriteTimeUtc(file) >= launchedUtc.Value.AddSeconds(-2))
                .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault()
            : null;
        string[] lines;
        try { lines = path is null ? [] : TailLines(path); }
        catch (IOException) { lines = []; }
        catch (UnauthorizedAccessException) { lines = []; }
        string? Find(string pattern) => lines.LastOrDefault(line =>
            line.Contains(pattern, StringComparison.OrdinalIgnoreCase));
        var unsupported = Find("unsupported GPU");
        if (unsupported is not null || exitCode == 78)
            return new(exitCode,
                LauncherLocale.English ? "The selected GPU lacks a required D3D12 capability (DXR, SV_Barycentrics or mesh shaders)."
                    : "所选显卡缺少游戏所需的 D3D12 能力（DXR、SV_Barycentrics 或 Mesh Shader）。",
                LauncherLocale.English ? "Select a compatible discrete GPU in Graphics & Performance, then update its driver. Graphics presets cannot add missing hardware features."
                    : "在“画面与性能”中选择兼容独显并更新驱动。降低画质或关闭帧生成无法补齐缺失的硬件能力。",
                Brief(unsupported), path);
        var removed = Find("0x887A0005") ?? Find("device removed");
        if (removed is not null)
        {
            var lowCommit = Find("Windows commit headroom fell below 4 GiB");
            var stalledQueue = Find("a wait for a memory value was not met at a present");
            if (lowCommit is not null && stalledQueue is not null)
                return new(exitCode,
                    LauncherLocale.English ? "The D3D12 device was lost after a GPU queue stall. Windows commit headroom was also below 4 GiB earlier; this log cannot prove which condition caused the failure."
                        : "GPU 队列等待异常后 D3D12 设备丢失；此前 Windows 提交内存余量也低于 4 GiB。这份日志无法证明哪一项是根因。",
                    LauncherLocale.English ? "Check that the Windows page file is system managed and close memory-heavy apps. Retry the same scene with frame generation off; if stable, enable it again for a comparison. Keep GPU crash details on."
                        : "检查 Windows 分页文件是否由系统管理，并关闭占用大量内存的程序；在同一场景关闭帧生成复测，稳定后再开启对照。保留 GPU 崩溃详情记录。",
                    Brief(stalledQueue) + " | " + Brief(lowCommit), path);
            return new(exitCode,
                LauncherLocale.English ? "The D3D12 GPU device was lost during this run. The log alone does not establish why."
                    : "本次运行中 D3D12 显卡设备丢失；仅凭退出码无法确定具体诱因。",
                LauncherLocale.English ? "First test with frame generation off and lower texture or streaming settings. Check the GPU crash details and driver status in Troubleshooting."
                    : "先关闭帧生成、降低纹理或流预算复测，再到“故障排查”查看 GPU 崩溃详情和驱动状态。",
                Brief(removed), path);
        }
        var amdCompilerCrash = Find("unhandled exception 0xc0000005 at amdxc64.dll") ??
            Find("first-chance exception 0xc0000005 at amdxc64.dll");
        if (amdCompilerCrash is not null)
            return new(exitCode,
                LauncherLocale.English ? "AMD's D3D12 shader compiler crashed while creating a pipeline. The log does not identify the exact shader."
                    : "AMD 的 D3D12 着色器编译器在创建管线时崩溃；这份日志无法确定具体是哪条着色器。",
                LauncherLocale.English ? "Update to a BigGoose build with the AMD descriptor-join fix and allow shader pipelines to rebuild. If it still happens, keep the full run log for the compiler signature."
                    : "更新到包含 AMD 描述符合并修复的 BigGoose 版本，并等待着色器管线重新编译。若仍复现，请保留完整日志以定位编译器崩溃位置。",
                Brief(amdCompilerCrash), path);
        var shader = Find("shader: does not translate");
        var failure = lines.LastOrDefault(line => line.Contains(" ERROR ", StringComparison.OrdinalIgnoreCase) ||
            line.Contains("panicked at", StringComparison.OrdinalIgnoreCase) ||
            line.Contains("fatal", StringComparison.OrdinalIgnoreCase));
        if (shader is not null && (failure is null || Array.LastIndexOf(lines, shader) > Array.LastIndexOf(lines, failure)))
            return new(exitCode,
                LauncherLocale.English ? "A shader failed to translate; some draws may be dropped. This may not be the direct cause of the exit."
                    : "有着色器转换失败，部分模型可能缺失；它未必是本次退出的直接原因。",
                LauncherLocale.English ? "Use Troubleshooting to bundle the full run log and report the shader hash."
                    : "在“故障排查”中打包完整日志，保留报错中的着色器哈希以便定位。",
                Brief(shader), path);
        if (failure is not null)
            return new(exitCode,
                LauncherLocale.English ? "The runtime logged an error, but its exact cause needs the full context."
                    : "运行时记录了错误，具体原因还需要结合完整日志判断。",
                LauncherLocale.English ? "Open Troubleshooting and bundle this run's logs. Keep the error line and settings together."
                    : "打开“故障排查”并打包本次日志，同时保留设置与错误行。",
                Brief(failure), path);
        if (unchecked((uint)exitCode) is 0xC0000005 or 0xC0000135 or 0xC000007B)
        {
            var code = unchecked((uint)exitCode);
            var reason = code switch
            {
                0xC0000005 => LauncherLocale.English ? "Windows reported an access violation; the faulty module is not known from the exit code alone."
                    : "Windows 报告了内存访问冲突；仅凭退出码无法确定故障模块。",
                0xC0000135 => LauncherLocale.English ? "A required DLL could not be loaded."
                    : "所需 DLL 未能加载。",
                _ => LauncherLocale.English ? "Windows rejected an executable or DLL image, possibly because its architecture or contents do not match."
                    : "Windows 拒绝加载程序或 DLL，可能是位数或文件内容不匹配。"
            };
            return new(exitCode, reason,
                LauncherLocale.English ? "Verify the BigGoose package, then bundle this run's logs in Troubleshooting. For an access violation, also retry with optional add-ons disabled."
                    : "先在启动器内校验发行包，再到“故障排查”打包本次日志；若是内存访问冲突，也请关闭可选附加功能后复测。",
                null, path);
        }
        return new(exitCode,
            LauncherLocale.English ? "No direct cause was found in this run's log."
                : "本次日志中未找到能直接解释退出的错误。",
            LauncherLocale.English ? "Open Troubleshooting and bundle the logs. If this repeats, share the package with the GPU model and the point where the game exited."
                : "打开“故障排查”打包日志；若再次发生，请连同显卡型号及退出时的游戏场景一起提供。",
            null, path);
    }

    private static string[] TailLines(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        stream.Seek(Math.Max(0, stream.Length - (2L << 20)), SeekOrigin.Begin);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    private static string? Brief(string? line) => line is null ? null : line.Length <= 360 ? line : line[..360] + "…";
}
