namespace FusionLauncher;

internal static class GraphicsComponentImporter
{
    private static readonly string[] FsrFiles =
    [
        "amd_fidelityfx_loader_dx12.dll",
        "amd_fidelityfx_upscaler_dx12.dll",
        "amd_fidelityfx_framegeneration_dx12.dll"
    ];
    private static readonly string[] XessFiles = ["libxess_fg.dll", "libxell.dll"];

    internal static string ResolveFsrSource(string selected) => Resolve(selected, FsrFiles,
        "FSR 需要同一目录中的 loader、upscaler 和 framegeneration 三个 DX12 DLL。",
        "bin/fsr", "Kits/FidelityFX/signedbin");

    internal static string ResolveXessSource(string selected) => Resolve(selected, XessFiles,
        "XeSS FG 需要同一目录中的 libxess_fg.dll 与 libxell.dll。", "bin", "bin/x64");

    internal static ComponentInstallResult ImportFsr(string selected, string launcherRoot)
    {
        var source = ResolveFsrSource(selected);
        var files = FsrFiles.Select(name => (Source: Path.Combine(source, name), Name: name)).ToList();
        var license = new[]
        {
            Path.Combine(source, "FidelityFX-license.md"),
            Path.Combine(source, "license.md"),
            Path.Combine(selected, "Kits", "FidelityFX", "docs", "license.md")
        }.FirstOrDefault(File.Exists);
        if (license is not null) files.Add((license, "FidelityFX-license.md"));
        return ComponentInstaller.Install(files, launcherRoot, "fsr");
    }

    internal static ComponentInstallResult ImportXess(string selected, string launcherRoot)
    {
        var source = ResolveXessSource(selected);
        var license = new[]
        {
            Path.Combine(selected, "LICENSE.txt"),
            Path.Combine(source, "LICENSE.txt"),
            Path.Combine(Directory.GetParent(source)?.FullName ?? source, "LICENSE.txt")
        }.FirstOrDefault(File.Exists)
            ?? throw new FileNotFoundException("XeSS SDK 缺少 Intel LICENSE.txt；请选择官方 SDK 根目录。");
        var files = XessFiles.Select(name => (Source: Path.Combine(source, name), Name: name)).ToList();
        files.Add((license, "LICENSE.txt"));
        return ComponentInstaller.Install(files, launcherRoot, "xess");
    }

    private static string Resolve(string selected, string[] names, string error, params string[] subfolders)
    {
        var root = Path.GetFullPath(selected);
        foreach (var candidate in new[] { root }.Concat(subfolders.Select(folder => Path.Combine(root, folder))))
        {
            if (names.All(name => File.Exists(Path.Combine(candidate, name)))) return Path.GetFullPath(candidate);
        }
        throw new FileNotFoundException(error + " 请选 SDK 根目录或 DLL 所在文件夹。", root);
    }
}
