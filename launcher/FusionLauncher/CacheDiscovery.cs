using System.Diagnostics;

namespace FusionLauncher;

internal enum CacheOrigin { BigGoose, Larp }

internal sealed record CacheCandidate(CacheOrigin Origin, string CacheRoot, string Pipelines,
    int Files, long Bytes);

internal static class CacheDiscovery
{
    private static readonly HashSet<string> SkipNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "$Recycle.Bin", "System Volume Information", "Windows", "Program Files",
        "Program Files (x86)", "ProgramData", "AppData", ".git", "node_modules",
        "target", "cache", "data", "bin", "shaders", "pipelines"
    };

    internal static string AttemptMarker(string packageRoot) =>
        Path.Combine(Path.GetFullPath(packageRoot), ".cache-discovery-v1");

    internal static bool HasPipelines(string cacheRoot) => FindPipelines(cacheRoot) is not null;

    internal static CacheCandidate? Find(string packageRoot, IEnumerable<string>? searchRoots = null,
        string? oldBigGooseCache = null, string? oldLarpCache = null,
        TimeSpan? timeLimit = null, string? previousPipelinePath = null,
        IProgress<OperationProgress>? progress = null)
    {
        var current = Path.GetFullPath(packageRoot);
        if (HasPipelines(CacheManager.Root(current))) return null;

        CacheCandidate? bestOwned = null;
        CacheCandidate? bestLarp = null;
        var roots = searchRoots?.ToArray() ?? DefaultRoots(current);
        var stopwatch = Stopwatch.StartNew();
        var limit = timeLimit ?? TimeSpan.FromSeconds(15);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var inspected = 0;
        progress?.Report(new OperationProgress(OperationStage.Searching));
        foreach (var searchRoot in roots)
        {
            if (stopwatch.Elapsed >= limit || inspected >= 40000) break;
            var pending = new Queue<(string Path, int Depth)>();
            pending.Enqueue((Path.GetFullPath(searchRoot), 0));
            while (pending.Count > 0 && stopwatch.Elapsed < limit && inspected < 40000)
            {
                var (path, depth) = pending.Dequeue();
                if (!visited.Add(path) || !Directory.Exists(path)) continue;
                inspected++;
                if (inspected % 128 == 0)
                    progress?.Report(new OperationProgress(OperationStage.Searching, inspected));
                if (!path.Equals(current, StringComparison.OrdinalIgnoreCase))
                {
                    if (File.Exists(Path.Combine(path, "BigGoose.exe")) &&
                        File.Exists(Path.Combine(path, "bin", "fusion-runtime.exe")))
                        bestOwned = Larger(bestOwned, Candidate(CacheOrigin.BigGoose, Path.Combine(path, "cache")));
                    else if (Path.GetFileName(path).Equals("larp", StringComparison.OrdinalIgnoreCase) &&
                             (File.Exists(Path.Combine(path, "larp.exe")) ||
                              File.Exists(Path.Combine(path, "bin", "larp.exe"))))
                        bestLarp = Larger(bestLarp, Candidate(CacheOrigin.Larp, Path.Combine(path, "cache")));
                }
                if (depth >= 9) continue;
                try
                {
                    foreach (var child in Directory.EnumerateDirectories(path))
                    {
                        if (SkipNames.Contains(Path.GetFileName(child)) ||
                            (File.GetAttributes(child) & FileAttributes.ReparsePoint) != 0) continue;
                        pending.Enqueue((child, depth + 1));
                    }
                }
                catch (UnauthorizedAccessException) { }
                catch (IOException) { }
            }
        }

        progress?.Report(new OperationProgress(OperationStage.Searching, inspected));
        bestOwned = Larger(bestOwned, Candidate(CacheOrigin.BigGoose,
            oldBigGooseCache ?? CacheManager.LegacyRoot));
        if (!string.IsNullOrWhiteSpace(previousPipelinePath) && Directory.Exists(previousPipelinePath))
        {
            var previous = Path.GetFullPath(previousPipelinePath);
            var cacheRoot = Path.GetDirectoryName(previous)!;
            var owner = Path.GetDirectoryName(cacheRoot);
            if (cacheRoot.Equals(Path.GetFullPath(oldBigGooseCache ?? CacheManager.LegacyRoot),
                    StringComparison.OrdinalIgnoreCase) ||
                owner is not null && File.Exists(Path.Combine(owner, "BigGoose.exe")) &&
                File.Exists(Path.Combine(owner, "bin", "fusion-runtime.exe")))
                bestOwned = Larger(bestOwned, Candidate(CacheOrigin.BigGoose, cacheRoot));
            else
            {
                try
                {
                    if (PipelineCacheImporter.ResolveSource(previous).Equals(previous, StringComparison.OrdinalIgnoreCase))
                    {
                        var size = CacheManager.Measure(previous);
                        bestLarp = Larger(bestLarp, new CacheCandidate(CacheOrigin.Larp, cacheRoot,
                            previous, size.Files, size.Bytes));
                    }
                }
                catch (InvalidDataException) { }
                catch (DirectoryNotFoundException) { }
            }
        }
        if (bestOwned is not null) return bestOwned;
        bestLarp = Larger(bestLarp, Candidate(CacheOrigin.Larp, oldLarpCache ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "larp", "cache")));
        return bestLarp;
    }

    private static CacheCandidate? Candidate(CacheOrigin origin, string cacheRoot)
    {
        var pipelines = FindPipelines(cacheRoot);
        if (pipelines is null) return null;
        var size = CacheManager.Measure(pipelines);
        return size.Files == 0 ? null : new CacheCandidate(origin, Path.GetFullPath(cacheRoot),
            pipelines, size.Files, size.Bytes);
    }

    private static CacheCandidate? Larger(CacheCandidate? left, CacheCandidate? right) =>
        right is not null && (left is null || right.Bytes > left.Bytes) ? right : left;

    private static string? FindPipelines(string cacheRoot)
    {
        if (!Directory.Exists(cacheRoot) ||
            (File.GetAttributes(cacheRoot) & FileAttributes.ReparsePoint) != 0) return null;
        var paths = new List<string> { Path.Combine(cacheRoot, "pipelines") };
        paths.AddRange(Directory.GetDirectories(cacheRoot, "pipelines-imported-*", SearchOption.TopDirectoryOnly));
        foreach (var path in paths)
        {
            if (!Directory.Exists(path) || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) continue;
            try
            {
                if (PipelineCacheImporter.ResolveSource(path).Equals(Path.GetFullPath(path),
                    StringComparison.OrdinalIgnoreCase)) return Path.GetFullPath(path);
            }
            catch (InvalidDataException) { }
            catch (DirectoryNotFoundException) { }
            catch (IOException) { }
        }
        return null;
    }

    private static string[] DefaultRoots(string packageRoot)
    {
        var roots = new List<string>();
        var parent = Directory.GetParent(packageRoot);
        for (var level = 0; parent is not null && level < 3; parent = parent.Parent, level++)
            roots.Add(parent.FullName);
        foreach (var drive in DriveInfo.GetDrives())
        {
            try { if (drive.DriveType == DriveType.Fixed && drive.IsReady) roots.Add(drive.RootDirectory.FullName); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return roots.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }
}
