namespace FusionLauncher;

internal sealed record PipelineImportResult(string Directory, int Files, long Bytes,
    int WindowsBlobScopes, bool? MatchingDriverScope);

internal static class PipelineCacheImporter
{
    private const string CreatedTag = "VICPSOS1";
    private const string ShadersTag = "VICPSHD1";

    internal static string ResolveSource(string selected)
    {
        var candidates = new[]
        {
            selected,
            Path.Combine(selected, "pipelines"),
            Path.Combine(selected, "cache", "pipelines"),
            Path.Combine(selected, "Larp", "cache", "pipelines")
        };
        foreach (var path in candidates.Where(Directory.Exists))
        {
            var created = Path.Combine(path, "created-pipelines.bin");
            var shaders = Path.Combine(path, "created-shaders.bin");
            var hasCreated = File.Exists(created);
            var hasShaders = File.Exists(shaders);
            if (hasCreated != hasShaders ||
                hasCreated && (!HasTag(created, CreatedTag) || !HasTag(shaders, ShadersTag)))
                throw new InvalidDataException("旧管线清单格式不兼容或文件不完整，请选择另一份 LARP 缓存。");
            var hasBlobs = Directory.EnumerateDirectories(path, "blobs-windows-v1-*", SearchOption.TopDirectoryOnly).Any();
            if (hasCreated || hasBlobs) return Path.GetFullPath(path);
        }
        throw new DirectoryNotFoundException("未找到管线缓存。请选择旧 LARP 的 cache、pipelines 或启动器目录。");
    }

    private static bool HasTag(string path, string tag)
    {
        using var stream = File.OpenRead(path);
        Span<byte> actual = stackalloc byte[8];
        return stream.Read(actual) == actual.Length && actual.SequenceEqual(System.Text.Encoding.ASCII.GetBytes(tag));
    }

    private static List<FileInfo> FilesWithoutLinks(string source)
    {
        var files = new List<FileInfo>();
        var pending = new Stack<DirectoryInfo>();
        pending.Push(new DirectoryInfo(source));
        while (pending.Count > 0)
        {
            foreach (var item in pending.Pop().EnumerateFileSystemInfos())
            {
                if ((item.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                if (item is DirectoryInfo directory) pending.Push(directory);
                else if (item is FileInfo file) files.Add(file);
            }
        }
        return files;
    }

    internal static PipelineImportResult Import(string selected, string destinationRoot,
        IProgress<OperationProgress>? progress = null, bool ensureStopped = true)
    {
        if (ensureStopped && System.Diagnostics.Process.GetProcessesByName("fusion-runtime").Length > 0)
            throw new InvalidOperationException("请先退出游戏，再导入管线缓存。");
        var source = ResolveSource(selected);
        var root = Path.GetFullPath(destinationRoot);
        var destination = Path.Combine(root, "pipelines");
        if (string.Equals(source, destination, StringComparison.OrdinalIgnoreCase))
        {
            var already = FilesWithoutLinks(source);
            return new PipelineImportResult(destination, already.Count, already.Sum(file => file.Length),
                Directory.EnumerateDirectories(source, "blobs-windows-v1-*", SearchOption.TopDirectoryOnly).Count(), true);
        }
        if (destination.StartsWith(source + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
            source.StartsWith(destination + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("源缓存与目标缓存不能互相嵌套。");
        var files = FilesWithoutLinks(source);
        var bytes = files.Sum(file => file.Length);
        progress?.Report(new OperationProgress(OperationStage.Copying, 0, files.Count, 0, bytes));
        long copyBytes = 0;
        foreach (var file in files)
        {
            var target = Path.Combine(destination, Path.GetRelativePath(source, file.FullName));
            if (!File.Exists(target) || new FileInfo(target).Length != file.Length) copyBytes += file.Length;
        }
        var drive = new DriveInfo(Path.GetPathRoot(root)!);
        if (drive.AvailableFreeSpace < copyBytes + (512L << 20))
            throw new IOException($"目标磁盘空间不足：需要约 {copyBytes / (1L << 20)} MiB，且保留 512 MiB 空余。");

        var oldScopes = Directory.EnumerateDirectories(source, "blobs-windows-v1-*", SearchOption.TopDirectoryOnly)
            .Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var currentScopes = Directory.Exists(destination)
            ? Directory.EnumerateDirectories(destination, "blobs-windows-v1-*", SearchOption.TopDirectoryOnly)
                .Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase)
            : [];
        bool? matching = currentScopes.Count == 0 || oldScopes.Count == 0
            ? null : oldScopes.Overlaps(currentScopes);

        Directory.CreateDirectory(root);
        Directory.CreateDirectory(destination);
        long processedBytes = 0;
        for (var i = 0; i < files.Count; i++)
        {
            var relative = Path.GetRelativePath(source, files[i].FullName);
            var target = Path.Combine(destination, relative);
            CacheManager.CheckDestinationDirectories(root, target);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            if (File.Exists(target) && (File.GetAttributes(target) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("目标缓存包含链接，已拒绝覆盖。");
            if (!File.Exists(target) || !SameContent(files[i], target))
                files[i].CopyTo(target, overwrite: true);
            processedBytes += files[i].Length;
            if (i % 25 == 0 || i == files.Count - 1)
                progress?.Report(new OperationProgress(OperationStage.Copying,
                    i + 1, files.Count, processedBytes, bytes));
        }
        return new PipelineImportResult(destination, files.Count, bytes, oldScopes.Count, matching);
    }

    private static bool SameContent(FileInfo source, string target)
    {
        if (source.Length != new FileInfo(target).Length) return false;
        using var left = source.OpenRead();
        using var right = File.OpenRead(target);
        Span<byte> a = stackalloc byte[64 * 1024];
        Span<byte> b = stackalloc byte[64 * 1024];
        int count;
        while ((count = left.Read(a)) > 0)
        {
            right.ReadExactly(b[..count]);
            if (!a[..count].SequenceEqual(b[..count])) return false;
        }
        return true;
    }
}
