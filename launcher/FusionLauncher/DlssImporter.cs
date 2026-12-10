using System.Security.Cryptography;

namespace FusionLauncher;

internal sealed record DlssImportResult(string Directory, bool FrameGenerationDll, string? BackupDirectory);

internal static class DlssImporter
{
    private const string Upscaler = "nvngx_dlss.dll";
    private const string Generator = "nvngx_dlssg.dll";
    private const string License = "nvngx_dlss.license.txt";

    internal static string ResolveSource(string selected)
    {
        var root = Path.GetFullPath(selected);
        foreach (var directory in new[] { root, Path.Combine(root, "bin", "x64") })
        {
            if (!File.Exists(Path.Combine(directory, Upscaler))) continue;
            if (!File.Exists(Path.Combine(directory, License)))
                throw new FileNotFoundException("DLSS 组件缺少 NVIDIA 许可文件。", Path.Combine(directory, License));
            ComponentInstaller.ValidateDll(Path.Combine(directory, Upscaler));
            if (File.Exists(Path.Combine(directory, Generator)))
                ComponentInstaller.ValidateDll(Path.Combine(directory, Generator));
            return directory;
        }
        throw new FileNotFoundException("所选文件夹中未找到 bin\\x64\\nvngx_dlss.dll；请选择 DLSS 组件根目录或 bin\\x64。", root);
    }

    internal static DlssImportResult Import(string selected, string launcherRoot)
    {
        var source = ResolveSource(selected);
        var names = new List<string> { Upscaler, License };
        if (File.Exists(Path.Combine(source, Generator))) names.Add(Generator);
        var entries = names.Select(name => (Source: Path.Combine(source, name), Name: name)).ToArray();
        var result = ComponentInstaller.Install(entries, launcherRoot, "dlss");
        return new(result.Directory, names.Contains(Generator), result.BackupDirectory);
    }
}

internal sealed record ComponentInstallResult(string Directory, string? BackupDirectory);

internal static class ComponentInstaller
{
    internal static ComponentInstallResult Install(
        IReadOnlyList<(string Source, string Name)> entries, string launcherRoot, string folder)
    {
        if (entries.Count == 0 || entries.Any(e => Path.GetFileName(e.Name) != e.Name) ||
            entries.Select(e => e.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != entries.Count)
            throw new ArgumentException("组件文件列表无效。", nameof(entries));
        var destination = Path.Combine(Path.GetFullPath(launcherRoot), "bin", folder);
        if (entries.Any(e => Path.GetFullPath(e.Source).Equals(
            Path.Combine(destination, e.Name), StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("组件已位于启动器目录中，无需再次导入。");
        foreach (var entry in entries)
        {
            if (!File.Exists(entry.Source)) throw new FileNotFoundException($"缺少组件：{entry.Name}", entry.Source);
            if (entry.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) ValidateDll(entry.Source);
        }

        Directory.CreateDirectory(destination);
        var staging = Path.Combine(destination, ".import-" + Guid.NewGuid().ToString("N"));
        var backup = Path.Combine(destination, ".backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..6]);
        var movedOld = new List<string>();
        var installed = new List<string>();
        try
        {
            Directory.CreateDirectory(staging);
            foreach (var (from, name) in entries)
            {
                var staged = Path.Combine(staging, name);
                File.Copy(from, staged);
                using var original = File.OpenRead(from);
                using var copied = File.OpenRead(staged);
                if (!SHA256.HashData(original).SequenceEqual(SHA256.HashData(copied)))
                    throw new IOException($"复制校验失败：{name}");
            }
            foreach (var (_, name) in entries)
            {
                var target = Path.Combine(destination, name);
                if (File.Exists(target))
                {
                    Directory.CreateDirectory(backup);
                    File.Move(target, Path.Combine(backup, name));
                    movedOld.Add(name);
                }
                File.Move(Path.Combine(staging, name), target);
                installed.Add(name);
            }
            return new(destination, movedOld.Count == 0 ? null : backup);
        }
        catch
        {
            foreach (var name in installed) File.Delete(Path.Combine(destination, name));
            foreach (var name in movedOld)
                File.Move(Path.Combine(backup, name), Path.Combine(destination, name));
            throw;
        }
        finally
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
            if (Directory.Exists(backup) && !Directory.EnumerateFileSystemEntries(backup).Any()) Directory.Delete(backup);
        }
    }

    internal static void ValidateDll(string path)
    {
        using var file = File.OpenRead(path);
        using var reader = new BinaryReader(file);
        if (file.Length < 0x100 || reader.ReadUInt16() != 0x5A4D)
            throw new InvalidDataException($"组件不是有效的 Windows DLL：{path}");
        file.Position = 0x3C;
        var peOffset = reader.ReadInt32();
        if (peOffset < 0 || peOffset > file.Length - 6)
            throw new InvalidDataException($"组件 PE 头无效：{path}");
        file.Position = peOffset;
        if (reader.ReadUInt32() != 0x00004550 || reader.ReadUInt16() != 0x8664)
            throw new InvalidDataException($"组件不是 x64 Windows DLL：{path}");
    }
}
