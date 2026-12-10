using System.Text;

namespace FusionLauncher;

internal static class ConfigurationFiles
{
    internal static string TitleDirectory(string gameDirectory) => Path.Combine(
        SaveImporter.DefaultNewData, SaveImporter.TitleId(gameDirectory));

    internal static string SettingsPath(string gameDirectory) =>
        Path.Combine(TitleDirectory(gameDirectory), "settings.ini");

    internal static string ControlsPath(string gameDirectory) =>
        Path.Combine(TitleDirectory(gameDirectory), "controls.ini");

    internal static Dictionary<string, string> ReadOptions(string gameDirectory)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(gameDirectory)) return values;
        var path = SettingsPath(gameDirectory);
        if (!File.Exists(path)) return values;
        foreach (var line in File.ReadLines(path))
        {
            var plain = line.Split([';', '#'], 2)[0].Trim();
            if (plain.StartsWith('[') || !plain.Contains('=')) continue;
            var pair = plain.Split('=', 2);
            values[pair[0].Trim()] = pair[1].Trim();
        }
        return values;
    }

    internal static void SaveOptions(LauncherSettings settings, string? overridePath = null)
    {
        if (settings.TitleOptions.Count == 0) return;
        var catalog = TitleSettingCatalog.All.ToDictionary(x => x.Key, StringComparer.Ordinal);
        foreach (var (key, value) in settings.TitleOptions)
        {
            if (!catalog.TryGetValue(key, out var item) ||
                (value != "default" && !item.Choices.Contains(value, StringComparer.Ordinal)))
                throw new InvalidDataException($"无效的游戏设置：{key} = {value}");
        }
        var path = overridePath ?? SettingsPath(settings.GameDirectory);
        var lines = File.Exists(path) ? File.ReadAllLines(path).ToList() : new List<string>();
        foreach (var item in TitleSettingCatalog.All)
        {
            if (!settings.TitleOptions.TryGetValue(item.Key, out var value)) continue;
            var row = $"{item.Key} = {value}";
            var at = lines.FindLastIndex(line =>
                line.Split('=', 2) is { Length: 2 } pair && pair[0].Trim() == item.Key);
            if (at >= 0)
            {
                var commentAt = lines[at].IndexOfAny([';', '#']);
                lines[at] = commentAt >= 0 ? row + " " + lines[at][commentAt..] : row;
            }
            else
            {
                var section = item.Experimental ? "[untested]" : "[picture]";
                var start = lines.FindIndex(line => line.Trim() == section);
                if (start < 0)
                {
                    lines.Add("");
                    lines.Add(section);
                    lines.Add(row);
                }
                else
                {
                    var end = lines.FindIndex(start + 1, line => line.TrimStart().StartsWith('['));
                    lines.Insert(end < 0 ? lines.Count : end, row);
                }
            }
        }
        AtomicWrite(path, string.Join("\n", lines) + "\n");
    }

    internal static void SaveControls(string gameDirectory, string text, string? overridePath = null)
    {
        if (string.IsNullOrWhiteSpace(gameDirectory)) throw new InvalidOperationException("请先选择游戏目录。");
        foreach (var line in text.Split('\n'))
        {
            var plain = line.Trim();
            if (plain.Length == 0 || plain.StartsWith(';') || plain.StartsWith('#')) continue;
            if (!plain.Contains('=')) throw new InvalidDataException($"controls.ini 中存在无效行：{plain}");
        }
        AtomicWrite(overridePath ?? ControlsPath(gameDirectory), text.Replace("\r\n", "\n"));
    }

    private static void AtomicWrite(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + ".biggoose.tmp";
        File.WriteAllText(temporary, text, new UTF8Encoding(false));
        File.Move(temporary, path, true);
    }
}
