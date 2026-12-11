namespace FusionLauncher;

internal sealed record RunExitReport(int ExitCode, string Reason, string Advice, string? Evidence,
    string? LogPath, string? PlainCause = null)
{
    internal string FrontMessage => (PlainCause is null
        ? LauncherLocale.English ? "The game closed unexpectedly." : "游戏意外关闭。"
        : PlainCause) + (LauncherLocale.English
        ? " Open Troubleshooting for the cause and next steps."
        : "请打开“故障排查”，查看原因和处理步骤。");

    internal string Details => $"{(LauncherLocale.English ? "Game exit code: " : "游戏退出码：")}{ExitCode}" +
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
        var outOfMemory = Find("LLVM ERROR: out of memory") ??
            lines.LastOrDefault(line => line.Contains("host mesh pipeline: refused", StringComparison.OrdinalIgnoreCase) &&
                (line.Contains("0x8007000E", StringComparison.OrdinalIgnoreCase) ||
                 line.Contains("内存资源不足", StringComparison.OrdinalIgnoreCase)));
        if (outOfMemory is not null)
        {
            var lowCommit = Find("Windows commit headroom fell below 4 GiB");
            var processMemory = Find("memory: process ");
            var evidence = string.Join(" | ", new[] { outOfMemory, lowCommit, processMemory }
                .Where(line => line is not null).Select(line => Brief(line)!));
            return new(exitCode,
                LauncherLocale.English ? "The NVIDIA driver could not create mesh pipelines because Windows ran short of committed memory."
                    : "NVIDIA 驱动创建网格管线时遇到系统提交内存不足。",
                LauncherLocale.English ? "In Windows virtual-memory settings, set the page file to system managed and ensure its disk has free space. Close memory-heavy apps and restart Windows, then retry without clearing the existing pipeline cache. If it repeats, bundle this run's logs in Troubleshooting; changing the NVIDIA shader heap is not the first fix for this error."
                    : "在 Windows 虚拟内存设置中将分页文件改为“系统管理”，并确认所在磁盘有空余空间；关闭占内存的程序、重启电脑后，保留现有管线缓存再试。若仍复现，到“故障排查”打包日志。这类内存不足不应优先靠修改 NVIDIA 着色器堆处理。",
                evidence, path,
                LauncherLocale.English ? "The game may have run out of system memory." : "游戏可能因系统内存不足而停止运行。");
        }
        var removed = lines.LastOrDefault(line =>
            !line.Contains("[advisor]", StringComparison.OrdinalIgnoreCase) &&
            (line.Contains("device removed", StringComparison.OrdinalIgnoreCase) ||
             line.Contains("0x887A0005", StringComparison.OrdinalIgnoreCase) ||
             line.Contains("0x887A0006", StringComparison.OrdinalIgnoreCase)));
        if (removed is not null)
        {
            var lowCommit = Find("Windows commit headroom fell below 4 GiB");
            var stalledQueue = Find("a wait for a memory value was not met at a present");
            var shaderHeap = Find("着色器堆仍为默认 512 MiB") ?? Find("shader heap is at the driver's 512 MiB default");
            var heapAdvice = shaderHeap is null ? "" : LauncherLocale.English
                ? " The 512 MiB NVIDIA shader heap warning may be relevant but does not prove the cause. In Troubleshooting, check its current value and try Set to 2048 MiB (administrator), then restart the game; on 8 GiB cards watch memory use."
                : " 如日志提示 NVIDIA 着色器堆仍为默认 512 MiB，可在“故障排查”中先检查当前值，再点“设置为 2048 MiB（管理员）”并重启游戏；8 GiB 显存请留意显存占用。该提示不能单独证明闪退原因。";
            if (lowCommit is not null && stalledQueue is not null)
                return new(exitCode,
                    LauncherLocale.English ? "The D3D12 device was lost after a GPU queue stall. Windows commit headroom was also below 4 GiB earlier; this log cannot prove which condition caused the failure."
                        : "GPU 队列等待异常后 D3D12 设备丢失；此前 Windows 提交内存余量也低于 4 GiB。这份日志无法证明哪一项是根因。",
                    (LauncherLocale.English ? "In Windows virtual memory settings, use a system-managed page file and close memory-heavy apps. In Graphics & Performance turn frame generation off, then retry the same scene. Keep GPU crash details on in Tools."
                        : "在 Windows 虚拟内存设置中将分页文件改为系统管理，并关闭占用大量内存的程序；到“画面与性能”关闭帧生成，在同一场景复测。“工具”中保留 GPU 崩溃详情记录。") + heapAdvice,
                    Brief(stalledQueue) + " | " + Brief(lowCommit), path);
            var noPageFault = Find("no list was in flight and no page fault");
            if (noPageFault is not null && shaderHeap is not null)
                return new(exitCode,
                    LauncherLocale.English ? "The NVIDIA GPU device was lost outside the recorded command lists; DRED found no page fault. The 512 MiB shader-heap warning is a possible lead, not proof of the cause."
                        : "NVIDIA 显卡在已记录的命令列表之外失去响应；DRED 未发现页错误。512 MiB 着色器堆提示是排查线索，不能证明根因。",
                    (LauncherLocale.English ? "In Troubleshooting, check the NVIDIA shader heap and try Set to 2048 MiB (administrator), then restart the game and retry the same scene. On an 8 GiB GPU, watch VRAM pressure. If it repeats, update or clean-install the NVIDIA driver outside BigGoose and bundle this run's logs."
                        : "到“故障排查”检查 NVIDIA 着色器堆，可尝试“设置为 2048 MiB（管理员）”，重启游戏后在同一场景复测；8 GiB 显存留意占用。若仍复现，在启动器外更新或干净安装 NVIDIA 驱动，并在“故障排查”打包本次日志。") +
                    (Find("frame generation off at the start") is not null
                        ? LauncherLocale.English ? " Frame generation was already off in this run."
                            : " 本次帧生成原本就处于关闭状态。"
                        : ""),
                    Brief(noPageFault) + " | " + Brief(shaderHeap), path);
            return new(exitCode,
                LauncherLocale.English ? "The D3D12 GPU device was lost during this run. The log alone does not establish why."
                    : "本次运行中 D3D12 显卡设备丢失；仅凭退出码无法确定具体诱因。",
                (LauncherLocale.English ? "In Graphics & Performance, turn frame generation off and lower texture or streaming settings, then retry the same scene. In Tools keep GPU crash details on. If it repeats, update the GPU driver outside BigGoose and bundle the logs in Troubleshooting."
                    : "到“画面与性能”关闭帧生成、降低纹理或流预算，在同一场景复测；在“工具”中保留 GPU 崩溃详情记录。若再次发生，请在启动器外更新显卡驱动，并在“故障排查”打包日志。") + heapAdvice,
                Brief(removed), path);
        }
        var amdCompilerCrash = Find("unhandled exception 0xc0000005 at amdxc64.dll") ??
            Find("first-chance exception 0xc0000005 at amdxc64.dll");
        if (amdCompilerCrash is not null)
            return new(exitCode,
                LauncherLocale.English ? "AMD's D3D12 shader compiler crashed while creating a pipeline. The log does not identify the exact shader."
                    : "AMD 的 D3D12 着色器编译器在创建管线时崩溃；这份日志无法确定具体是哪条着色器。",
                LauncherLocale.English ? "Retry with this BigGoose version and allow shader pipelines to rebuild. If it repeats, update the AMD driver outside BigGoose and bundle the run log in Troubleshooting."
                    : "使用当前 BigGoose 版本重试并等待管线重新编译。若仍复现，请在启动器外更新 AMD 显卡驱动，并在“故障排查”打包运行日志。",
                Brief(amdCompilerCrash), path);
        var shader = Find("shader: does not translate");
        // The NVIDIA driver updater may fail while the bundled Streamline plugin
        // still initializes and enables DLSS-G. Do not report that updater line
        // as the game's cause when a later Streamline success is recorded.
        var updaterFailureIndex = Array.FindLastIndex(lines, IsDriverUpdaterFailure);
        var dlssgStartedAfterUpdater = updaterFailureIndex >= 0 &&
            lines.Skip(updaterFailureIndex + 1).Any(line =>
                line.Contains("Streamline: DLSS Frame Generation switched on=true", StringComparison.OrdinalIgnoreCase) &&
                line.Contains("result=\"ok\"", StringComparison.OrdinalIgnoreCase));
        var failure = lines.LastOrDefault(line =>
            !((dlssgStartedAfterUpdater && IsDriverUpdaterFailure(line))) &&
            (line.Contains(" ERROR ", StringComparison.OrdinalIgnoreCase) ||
             line.Contains("panicked at", StringComparison.OrdinalIgnoreCase) ||
             line.Contains("fatal", StringComparison.OrdinalIgnoreCase)));
        if (shader is not null && (failure is null || Array.LastIndexOf(lines, shader) > Array.LastIndexOf(lines, failure)))
            return new(exitCode,
                LauncherLocale.English ? "A shader failed to translate; some draws may be dropped. This may not be the direct cause of the exit."
                    : "有着色器转换失败，部分模型可能缺失；它未必是本次退出的直接原因。",
                LauncherLocale.English ? "In Troubleshooting, bundle the full run log and include the shader hash when reporting missing models. Try the latest BigGoose build."
                    : "如有模型缺失，在“故障排查”中打包完整日志并保留着色器哈希；使用最新 BigGoose 版本复测。",
                Brief(shader), path);
        if (failure is not null)
            return new(exitCode,
                LauncherLocale.English ? "The runtime logged an error, but its exact cause needs the full context."
                    : "运行时记录了错误，具体原因还需要结合完整日志判断。",
                LauncherLocale.English ? "Open Troubleshooting and bundle this run's logs. Include your Graphics & Performance settings and the scene where it happened."
                    : "到“故障排查”打包本次日志，并附上“画面与性能”的设置及出错场景。",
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
            var advice = code switch
            {
                0xC0000135 => LauncherLocale.English ? "In Troubleshooting, verify the BigGoose package and restore missing files by extracting the complete ZIP again. If files are intact, install the Microsoft Visual C++ runtime outside BigGoose, then retry."
                    : "到“故障排查”校验启动器文件；若缺少文件，重新完整解压 BigGoose ZIP。文件齐全仍失败时，在启动器外安装 Microsoft Visual C++ 运行库后重试。",
                0xC000007B => LauncherLocale.English ? "In Troubleshooting, verify the package, then re-extract the complete 64-bit BigGoose ZIP. Do not replace DLLs with files from another build; if it repeats, bundle logs here."
                    : "到“故障排查”校验启动器文件并重新完整解压 64 位 BigGoose ZIP；不要混用其他版本的 DLL。若仍失败，在这里打包日志。",
                _ => LauncherLocale.English ? "In Troubleshooting, verify the package and turn off optional add-ons for a retry. If it repeats, update the GPU driver outside BigGoose and bundle logs here."
                    : "到“故障排查”校验启动器文件，关闭可选附加功能后复测；若仍失败，在启动器外更新显卡驱动，并在这里打包日志。"
            };
            return new(exitCode, reason, advice,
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
        var plain = System.Text.RegularExpressions.Regex.Replace(reader.ReadToEnd(), "\\x1B\\[[0-9;]*[A-Za-z]", "");
        return plain.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    private static string? Brief(string? line) => line is null ? null : line.Length <= 360 ? line : line[..360] + "…";

    internal static bool IsDriverUpdaterFailure(string line) =>
        line.Contains("ota.cpp", StringComparison.OrdinalIgnoreCase) &&
        line.Contains("Failed to create process", StringComparison.OrdinalIgnoreCase) &&
        line.Contains("nvngx_update.exe", StringComparison.OrdinalIgnoreCase);
}
