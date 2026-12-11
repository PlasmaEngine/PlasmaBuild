// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Collections.Concurrent;
using PlasmaBuild.Core.Interfaces;

namespace PlasmaBuild.Core.Graph;

/// <summary>
/// Shares immutable file observations across all target graphs in one build invocation.
/// Entries are explicitly invalidated when a build action may have changed the filesystem.
/// </summary>
internal sealed class BuildInputSnapshot
{
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase
        : StringComparison.Ordinal;

    private readonly IDigestCalculator _digestCalculator;
    private readonly int _maxParallelism;
    private readonly ConcurrentDictionary<string, Lazy<ContentDigest>> _digests =
        new(PathComparer);
    private readonly ConcurrentDictionary<string, Lazy<IReadOnlyList<string>>> _directories =
        new(PathComparer);
    private readonly ConcurrentDictionary<string, bool> _existence = new(PathComparer);

    public BuildInputSnapshot(IDigestCalculator digestCalculator, int maxParallelism)
    {
        _digestCalculator = digestCalculator;
        _maxParallelism = Math.Max(1, maxParallelism);
    }

    public ContentDigest GetDigest(string path)
    {
        var fullPath = Path.GetFullPath(path);
        return _digests.GetOrAdd(
            fullPath,
            static (key, calculator) => new Lazy<ContentDigest>(
                () => ComputeDigest(key, calculator),
                LazyThreadSafetyMode.ExecutionAndPublication),
            _digestCalculator).Value;
    }

    public IReadOnlyDictionary<string, ContentDigest> GetDigests(IEnumerable<string> paths)
    {
        var distinctPaths = paths
            .Select(Path.GetFullPath)
            .Distinct(PathComparer)
            .ToList();
        var results = new ConcurrentDictionary<string, ContentDigest>(PathComparer);

        Parallel.ForEach(
            distinctPaths,
            new ParallelOptions { MaxDegreeOfParallelism = _maxParallelism },
            path => results[path] = GetDigest(path));

        return results;
    }

    /// <summary>
    /// Whether a file exists, observed once per path until invalidated. Headers reported by the compiler are
    /// shared by many translation units, so each is checked once instead of once per translation unit.
    /// </summary>
    /// <param name="fullPath">A full (normalized) path.</param>
    public bool FileExists(string fullPath) => _existence.GetOrAdd(fullPath, File.Exists);

    public IReadOnlyList<string> EnumerateFiles(string root)
    {
        var fullRoot = Path.GetFullPath(root);
        return _directories.GetOrAdd(
            fullRoot,
            static path => new Lazy<IReadOnlyList<string>>(
                () => Directory.Exists(path)
                    ? Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)
                        .Select(Path.GetFullPath)
                        .ToList()
                    : [],
                LazyThreadSafetyMode.ExecutionAndPublication)).Value;
    }

    public void Invalidate(IEnumerable<string> paths)
    {
        var roots = _directories.Keys.ToList();
        foreach (var path in paths)
        {
            var fullPath = Path.GetFullPath(path);
            _digests.TryRemove(fullPath, out _);
            _existence.TryRemove(fullPath, out _);

            foreach (var root in roots)
            {
                if (IsSameOrChildPath(root, fullPath))
                {
                    _directories.TryRemove(root, out _);
                }
            }
        }
    }

    public void Clear()
    {
        _digests.Clear();
        _directories.Clear();
        _existence.Clear();
    }

    private static ContentDigest ComputeDigest(string path, IDigestCalculator calculator)
    {
        using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete,
            bufferSize: 64 * 1024,
            FileOptions.SequentialScan);
        return calculator.ComputeDigest(stream);
    }

    private static bool IsSameOrChildPath(string parent, string candidate)
    {
        // Both paths are full paths, so a prefix test is enough and much cheaper than a relative path.
        if (!candidate.StartsWith(parent, PathComparison))
        {
            return false;
        }

        return candidate.Length == parent.Length ||
               Path.EndsInDirectorySeparator(parent) ||
               candidate[parent.Length] == Path.DirectorySeparatorChar ||
               candidate[parent.Length] == Path.AltDirectorySeparatorChar;
    }
}
