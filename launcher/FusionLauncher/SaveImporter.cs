using System.Globalization;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Xml.Linq;

namespace FusionLauncher;

internal sealed record SaveImportPlan(string SourceTitle, string TargetTitle, string TitleId,
    int Files, long Bytes, bool ReplacesExisting);
internal sealed record SaveImportResult(int Files, long Bytes, string? BackupDirectory);

internal static class SaveImporter
{
    internal static string DefaultOldData => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "larp", "data");
    internal static string DefaultNewData => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FusionLarp", "data");

    internal static string TitleId(string gameDirectory)
    {
        var manifest = Path.Combine(gameDirectory, "MicrosoftGame.config");
        if (!File.Exists(manifest)) return "00000000";
        try
        {
            var game = XDocument.Load(manifest).Root;
            var value = game?.Elements().FirstOrDefault(e => e.Name.LocalName == "TitleId")?.Value.Trim();
            return uint.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var id)
                ? id.ToString("X8", CultureInfo.InvariantCulture) : "00000000";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            return "00000000";
        }
    }

    private static bool IsTitleFolder(string path) => Path.GetFileName(Path.TrimEndingDirectorySeparator(path))
        is { Length: 8 } name && name.All(Uri.IsHexDigit);

    private static IEnumerable<string> TitleFolders(string selected)
    {
        var full = Path.GetFullPath(selected);
        if (Path.GetFileName(Path.TrimEndingDirectorySeparator(full)) is "saves" or "storage")
            full = Directory.GetParent(full)?.FullName ?? full;
        if (IsTitleFolder(full)) yield return full;
        foreach (var root in new[] { full, Path.Combine(full, "data"), Path.Combine(full, "larp", "data") })
        {
            if (!Directory.Exists(root)) continue;
            foreach (var child in Directory.EnumerateDirectories(root).Where(IsTitleFolder))
                yield return child;
        }
    }

    private static List<(string Source, string Relative, long Length)> SaveFiles(string title)
    {
        var files = new List<(string, string, long)>();
        foreach (var name in new[] { "saves", "storage" })
        {
            var top = Path.Combine(title, name);
            if (!Directory.Exists(top)) continue;
            var pending = new Stack<DirectoryInfo>();
            pending.Push(new DirectoryInfo(top));
            while (pending.Count > 0)
            {
                var dir = pending.Pop();
                if ((dir.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException($"存档目录包含链接，已拒绝导入：{dir.FullName}");
                foreach (var item in dir.EnumerateFileSystemInfos())
                {
                    if ((item.Attributes & FileAttributes.ReparsePoint) != 0)
                        throw new InvalidDataException($"存档包含链接，已拒绝导入：{item.FullName}");
                    if (item is DirectoryInfo sub) pending.Push(sub);
                    else if (item is FileInfo file)
                        files.Add((file.FullName, Path.GetRelativePath(title, file.FullName), file.Length));
                }
            }
        }
        return files;
    }

    private static byte[] HashFile(string path)
    {
        using var stream = File.OpenRead(path);
        return SHA256.HashData(stream);
    }

    internal static SaveImportPlan Preview(string selected, string gameDirectory, string? destinationRoot = null)
    {
        if (!Directory.Exists(selected)) throw new DirectoryNotFoundException("旧存档目录不存在。");
        var id = TitleId(gameDirectory);
        destinationRoot ??= DefaultNewData;
        var target = Path.GetFullPath(Path.Combine(destinationRoot, id));
        var candidates = TitleFolders(selected).Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(path => (Path: path, Files: SaveFiles(path)))
            .Where(candidate => candidate.Files.Count > 0).ToList();
        if (candidates.Count == 0)
            throw new FileNotFoundException("没有找到旧游戏存档；所选位置只有设置或缓存文件时不会导入。");
        var matching = candidates.Where(candidate => Path.GetFileName(candidate.Path)
            .Equals(id, StringComparison.OrdinalIgnoreCase)).ToList();
        var chosen = matching.Count == 1 ? matching[0] : candidates.Count == 1 ? candidates[0]
            : throw new InvalidDataException("找到多个游戏存档目录，请直接选择要导入的 8 位标题 ID 文件夹。");
        var source = Path.GetFullPath(chosen.Path);
        var destRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destinationRoot));
        if (source.Equals(target, StringComparison.OrdinalIgnoreCase) ||
            source.StartsWith(destRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("所选目录已经是融合核心的存档目录。");
        var replaces = new[] { "saves", "storage" }.Any(name =>
            Directory.Exists(Path.Combine(source, name)) && Directory.Exists(Path.Combine(target, name)));
        return new SaveImportPlan(source, target, id, chosen.Files.Count,
            chosen.Files.Sum(file => file.Length), replaces);
    }

    internal static SaveImportResult Import(string selected, string gameDirectory,
        IProgress<OperationProgress>? progress = null, string? destinationRoot = null, bool ensureStopped = true)
    {
        if (ensureStopped && Process.GetProcessesByName("fusion-runtime").Length != 0)
            throw new InvalidOperationException("请先退出正在运行的游戏，再导入存档。");
        var plan = Preview(selected, gameDirectory, destinationRoot);
        var sourceFiles = SaveFiles(plan.SourceTitle);
        var targetRoot = Path.GetDirectoryName(plan.TargetTitle)!;
        var drive = new DriveInfo(Path.GetPathRoot(targetRoot)!);
        if (drive.AvailableFreeSpace < plan.Bytes + (128L << 20))
            throw new IOException("目标磁盘空间不足；需要存档大小加 128 MiB 空余。");
        Directory.CreateDirectory(plan.TargetTitle);
        var staging = Path.Combine(plan.TargetTitle, ".save-import-" + Guid.NewGuid().ToString("N"));
        var backup = Path.Combine(Path.GetDirectoryName(targetRoot)!, "save-backups",
            plan.TitleId + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)
            + "-" + Guid.NewGuid().ToString("N"));
        var installed = new List<string>();
        var backed = new List<string>();
        Directory.CreateDirectory(staging);
        try
        {
            long processedBytes = 0;
            progress?.Report(new OperationProgress(OperationStage.Copying, 0, sourceFiles.Count, 0, plan.Bytes));
            for (var i = 0; i < sourceFiles.Count; i++)
            {
                var file = sourceFiles[i];
                var destination = Path.Combine(staging, file.Relative);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                var before = HashFile(file.Source);
                File.Copy(file.Source, destination);
                if (!before.SequenceEqual(HashFile(destination)))
                    throw new IOException($"复制校验失败：{file.Relative}");
                processedBytes += file.Length;
                if (i % 25 == 0 || i == sourceFiles.Count - 1)
                    progress?.Report(new OperationProgress(OperationStage.Verifying,
                        i + 1, sourceFiles.Count, processedBytes, plan.Bytes));
            }
            progress?.Report(new OperationProgress(OperationStage.Finishing));
            foreach (var name in new[] { "saves", "storage" })
            {
                var from = Path.Combine(staging, name);
                if (!Directory.Exists(from)) continue;
                var target = Path.Combine(plan.TargetTitle, name);
                if (Directory.Exists(target))
                {
                    Directory.CreateDirectory(backup);
                    Directory.Move(target, Path.Combine(backup, name));
                    backed.Add(name);
                }
                Directory.Move(from, target);
                installed.Add(name);
            }
            return new SaveImportResult(sourceFiles.Count, plan.Bytes, backed.Count == 0 ? null : backup);
        }
        catch
        {
            foreach (var name in installed.AsEnumerable().Reverse())
                Directory.Delete(Path.Combine(plan.TargetTitle, name), recursive: true);
            foreach (var name in backed.AsEnumerable().Reverse())
                Directory.Move(Path.Combine(backup, name), Path.Combine(plan.TargetTitle, name));
            throw;
        }
        finally
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
        }
    }
}
