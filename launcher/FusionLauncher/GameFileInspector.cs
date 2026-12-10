using System.Globalization;
using System.Xml.Linq;

namespace FusionLauncher;

internal sealed record GameFileReport(bool ExecutableFound, bool LayoutFound, int CheckedFiles,
    IReadOnlyList<string> Missing, string? Error, int UncheckedGroups = 0)
{
    internal bool CanLaunch => ExecutableFound && Missing.Count == 0 && Error is null;
    internal bool Verified => CanLaunch && LayoutFound && CheckedFiles > 0 && UncheckedGroups == 0;
}

internal static class GameFileInspector
{
    internal static GameFileReport Inspect(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            return new(false, false, 0, [], null);
        try
        {
            var exe = Path.Combine(directory, "game_scarlett_master.exe");
            if (!File.Exists(exe) || new FileInfo(exe).Length == 0)
                return new(false, false, 0, [], null);
            var layout = Directory.EnumerateFiles(directory, "layout_*_xs.xml", SearchOption.TopDirectoryOnly)
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
            if (layout is null) return new(true, false, 0, [], null);
            var config = Path.Combine(directory, "MicrosoftGame.Config");
            if (File.Exists(config))
            {
                var title = XDocument.Load(config).Descendants().FirstOrDefault(node => node.Name.LocalName == "TitleId")?.Value;
                if (!uint.TryParse(title?.Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _))
                    return new(true, true, 0, [], "游戏配置中的 TitleId 无效。");
            }
            var root = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var missing = new List<string>();
            var checkedFiles = 0;
            var uncheckedGroups = 0;
            var document = XDocument.Load(layout);
            foreach (var group in document.Descendants().Where(element => element.Name.LocalName == "FileGroup"))
            {
                var include = (string?)group.Attribute("Include");
                if (string.IsNullOrWhiteSpace(include) || include.IndexOfAny(['*', '?']) >= 0)
                {
                    uncheckedGroups++;
                    continue;
                }
                var destination = ((string?)group.Attribute("DestinationPath") ?? "")
                    .TrimStart('\\', '/').Replace('\\', Path.DirectorySeparatorChar);
                var relative = Path.Combine(destination, include.Replace('\\', Path.DirectorySeparatorChar));
                var full = Path.GetFullPath(Path.Combine(root, relative));
                if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    return new(true, true, checkedFiles, missing, "布局清单包含游戏目录外的路径。");
                checkedFiles++;
                if (!File.Exists(full) || new FileInfo(full).Length == 0)
                    missing.Add(relative);
            }
            return new(true, true, checkedFiles, missing,
                checkedFiles == 0 ? "布局清单没有可核对的文件。" : null, uncheckedGroups);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException or ArgumentException)
        {
            return new(true, true, 0, [], $"无法检查游戏文件：{ex.Message}");
        }
    }
}
