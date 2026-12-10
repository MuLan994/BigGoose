namespace FusionLauncher;

internal static class CacheManager
{
    internal static string Root(string packageRoot) => Path.Combine(Path.GetFullPath(packageRoot), "cache");

    internal static string LegacyRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FusionLarp", "cache");

    internal static void CheckDestinationDirectories(string cacheRoot, string target)
    {
        var root = Path.GetFullPath(cacheRoot);
        var full = Path.GetFullPath(target);
        if (!full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("目标文件不在缓存目录内。");
        for (var directory = Path.GetDirectoryName(full); directory is not null &&
             directory.Length >= root.Length; directory = Path.GetDirectoryName(directory))
        {
            if (Directory.Exists(directory) &&
                (File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("目标缓存包含链接，已拒绝写入。");
        }
    }

    internal static (int Folders, long Bytes) MigrateLegacy(string packageRoot, string? activeImported = null,
        IProgress<OperationProgress>? progress = null, string? legacyRoot = null, bool ensureStopped = true)
    {
        if (ensureStopped && System.Diagnostics.Process.GetProcessesByName("fusion-runtime").Length > 0)
            throw new InvalidOperationException("请先退出游戏，再迁移缓存。");
        var oldRoot = Path.GetFullPath(legacyRoot ?? LegacyRoot);
        var newRoot = Root(packageRoot);
        if (string.Equals(oldRoot, newRoot, StringComparison.OrdinalIgnoreCase)) return (0, 0);
        if (newRoot.StartsWith(oldRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
            oldRoot.StartsWith(newRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("旧缓存与目标缓存不能互相嵌套。");
        if (!Directory.Exists(oldRoot)) return (0, 0);
        var sources = new List<string>();
        foreach (var name in new[] { "pipelines", "shaders" })
        {
            var path = Path.Combine(oldRoot, name);
            if (Directory.Exists(path)) sources.Add(path);
        }
        sources.AddRange(Directory.GetDirectories(oldRoot, "pipelines-imported-*", SearchOption.TopDirectoryOnly));
        if (!string.IsNullOrWhiteSpace(activeImported) && Directory.Exists(activeImported) &&
            Path.GetFullPath(activeImported).StartsWith(oldRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) &&
            !sources.Contains(Path.GetFullPath(activeImported), StringComparer.OrdinalIgnoreCase))
            sources.Add(Path.GetFullPath(activeImported));
        long bytes = 0;
        var count = 0;
        progress?.Report(new OperationProgress(OperationStage.Counting));
        foreach (var source in sources)
        {
            var files = SafeFiles(source, progress);
            if (files.Count == 0) continue;
            var shaders = Path.GetFileName(source).Equals("shaders", StringComparison.OrdinalIgnoreCase);
            if (!shaders)
            {
                try { PipelineCacheImporter.ResolveSource(source); }
                catch (InvalidDataException) { continue; }
                catch (DirectoryNotFoundException) { continue; }
            }
            var destination = Path.Combine(newRoot, shaders ? "shaders" : "pipelines");
            CheckDestinationDirectories(newRoot, Path.Combine(destination, "placeholder"));
            if (!Directory.Exists(destination) &&
                Path.GetPathRoot(source)!.Equals(Path.GetPathRoot(destination), StringComparison.OrdinalIgnoreCase))
            {
                progress?.Report(new OperationProgress(OperationStage.Moving, count, sources.Count));
                Directory.CreateDirectory(newRoot);
                Directory.Move(source, destination);
                bytes += files.Sum(file => new FileInfo(Path.Combine(destination,
                    Path.GetRelativePath(source, file))).Length);
                count++;
                progress?.Report(new OperationProgress(OperationStage.Moving, count, sources.Count));
                continue;
            }
            if (shaders) CopyTree(source, destination, files, progress);
            else PipelineCacheImporter.Import(source, newRoot, progress, ensureStopped);
            var totalBytes = files.Sum(file => new FileInfo(file).Length);
            long verifiedBytes = 0;
            for (var i = 0; i < files.Count; i++)
            {
                var file = files[i];
                var target = Path.Combine(destination, Path.GetRelativePath(source, file));
                if (!File.Exists(target) || !SameFile(file, target))
                    throw new IOException($"复制校验失败：{file}");
                verifiedBytes += new FileInfo(file).Length;
                if (i % 25 == 0 || i == files.Count - 1)
                    progress?.Report(new OperationProgress(OperationStage.Verifying,
                        i + 1, files.Count, verifiedBytes, totalBytes));
            }
            bytes += verifiedBytes;
            progress?.Report(new OperationProgress(OperationStage.Finishing));
            Directory.Delete(source, recursive: true);
            count++;
        }
        return (count, bytes);
    }

    private static List<string> SafeFiles(string source, IProgress<OperationProgress>? progress)
    {
        var files = new List<string>();
        var pending = new Stack<string>();
        pending.Push(source);
        while (pending.Count > 0)
        {
            var dir = pending.Pop();
            if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("旧缓存包含链接，已拒绝迁移。");
            foreach (var item in Directory.EnumerateFileSystemEntries(dir))
            {
                if ((File.GetAttributes(item) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidOperationException("旧缓存包含链接，已拒绝迁移。");
                if (Directory.Exists(item)) pending.Push(item);
                else
                {
                    files.Add(item);
                    if (files.Count % 250 == 0)
                        progress?.Report(new OperationProgress(OperationStage.Counting, files.Count));
                }
            }
        }
        return files;
    }

    private static void CopyTree(string source, string destination, List<string> files,
        IProgress<OperationProgress>? progress)
    {
        var root = Path.GetPathRoot(Path.GetFullPath(destination))!;
        var bytes = files.Sum(file => new FileInfo(file).Length);
        if (new DriveInfo(root).AvailableFreeSpace < bytes + (512L << 20))
            throw new IOException($"目标磁盘空间不足：需要约 {bytes / (1L << 20)} MiB，且保留 512 MiB 空余。");
        long processed = 0;
        for (var i = 0; i < files.Count; i++)
        {
            var file = files[i];
            var target = Path.Combine(destination, Path.GetRelativePath(source, file));
            CheckDestinationDirectories(Path.GetDirectoryName(destination)!, target);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            if (File.Exists(target) && (File.GetAttributes(target) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("目标缓存包含链接，已拒绝覆盖。");
            if (!File.Exists(target) || !SameFile(file, target)) File.Copy(file, target, overwrite: true);
            processed += new FileInfo(file).Length;
            if (i % 25 == 0 || i == files.Count - 1)
                progress?.Report(new OperationProgress(OperationStage.Copying, i + 1, files.Count,
                    processed, bytes));
        }
    }

    private static bool SameFile(string left, string right)
    {
        if (new FileInfo(left).Length != new FileInfo(right).Length) return false;
        using var a = File.OpenRead(left);
        using var b = File.OpenRead(right);
        var aa = new byte[64 * 1024];
        var bb = new byte[64 * 1024];
        int n;
        while ((n = a.Read(aa)) > 0)
        {
            b.ReadExactly(bb.AsSpan(0, n));
            if (!aa.AsSpan(0, n).SequenceEqual(bb.AsSpan(0, n))) return false;
        }
        return true;
    }

    internal static (int Files, long Bytes) Measure(string path)
    {
        if (!Directory.Exists(path)) return (0, 0);
        var count = 0;
        long bytes = 0;
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint
        };
        foreach (var file in Directory.EnumerateFiles(path, "*", options))
        {
            count++;
            try { bytes += new FileInfo(file).Length; }
            catch (IOException) { }
        }
        return (count, bytes);
    }

    // Move active pipelines and shaders only when the user explicitly rebuilds them.
    internal static string BackupLocal(string cacheRoot, string backupRoot, bool ensureStopped = true,
        IProgress<OperationProgress>? progress = null)
    {
        if (ensureStopped && System.Diagnostics.Process.GetProcessesByName("fusion-runtime").Length > 0)
            throw new InvalidOperationException("请先退出游戏，再重建缓存。");
        cacheRoot = Path.GetFullPath(cacheRoot);
        backupRoot = Path.GetFullPath(backupRoot);
        if (backupRoot.StartsWith(cacheRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("备份目录不能位于缓存内部。");
        var selected = new[] { "pipelines", "shaders" }
            .Select(name => Path.Combine(cacheRoot, name))
            .Where(Directory.Exists).ToArray();
        if (selected.Length == 0) throw new DirectoryNotFoundException("尚无本机缓存可重建。");
        if (selected.Any(path => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0))
            throw new InvalidOperationException("缓存目录包含链接，已拒绝移动。");
        var backup = Path.Combine(backupRoot, DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(backup);
        var moved = new List<(string Source, string Target)>();
        try
        {
            progress?.Report(new OperationProgress(OperationStage.Moving, 0, selected.Length));
            foreach (var source in selected)
            {
                var target = Path.Combine(backup, Path.GetFileName(source));
                Directory.Move(source, target);
                moved.Add((source, target));
                progress?.Report(new OperationProgress(OperationStage.Moving, moved.Count, selected.Length));
            }
        }
        catch
        {
            foreach (var (source, target) in moved.AsEnumerable().Reverse())
                if (Directory.Exists(target) && !Directory.Exists(source)) Directory.Move(target, source);
            throw;
        }
        return backup;
    }
}
