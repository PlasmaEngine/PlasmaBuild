// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

namespace PlasmaBuild.Core.Rules;

/// <summary>
/// Files of the compiled rule cache: <c>&lt;key&gt;.dll</c> holds the rule assembly and <c>&lt;key&gt;.types</c> maps
/// each rule type to the file that declares it, so a cache hit does not parse the rule files again. The type map's
/// write time records when the entry was last used.
/// </summary>
internal static class RuleCacheStore
{
    /// <summary>
    /// Cache entries kept besides the one in use. Older entries are removed after every rule compilation.
    /// </summary>
    internal const int MaxEntries = 8;

    private const string TypeMapExtension = ".types";
    private const string TypeMapHeader = "plasmabuild-rule-types-v1";
    private static readonly TimeSpan TemporaryFileLifetime = TimeSpan.FromHours(1);

    /// <summary>
    /// Writes the assembly atomically: a concurrent build never loads a partly written file.
    /// </summary>
    public static async Task WriteAssemblyAsync(string assemblyPath, byte[] image, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(assemblyPath)!);
        var temporaryPath = GetTemporaryPath(assemblyPath);
        await File.WriteAllBytesAsync(temporaryPath, image, ct);
        Replace(temporaryPath, assemblyPath);
    }

    /// <summary>
    /// Writes the type map of a cached assembly atomically.
    /// </summary>
    public static void WriteTypeMap(string assemblyPath, IReadOnlyDictionary<string, string> ruleFileByTypeName)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(assemblyPath)!);
        var lines = ruleFileByTypeName
            .OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => $"{pair.Key}\t{pair.Value}")
            .Prepend(TypeMapHeader);
        var mapPath = GetTypeMapPath(assemblyPath);
        var temporaryPath = GetTemporaryPath(mapPath);
        File.WriteAllLines(temporaryPath, lines);
        Replace(temporaryPath, mapPath);
    }

    /// <summary>
    /// Reads the type map of a cached assembly, or null when it is missing or unreadable.
    /// </summary>
    public static Dictionary<string, string>? TryReadTypeMap(string assemblyPath)
    {
        try
        {
            var mapPath = GetTypeMapPath(assemblyPath);
            if (!File.Exists(mapPath))
            {
                return null;
            }

            var lines = File.ReadAllLines(mapPath);
            if (lines.Length == 0 || lines[0] != TypeMapHeader)
            {
                return null;
            }

            var map = new Dictionary<string, string>();
            foreach (var line in lines.Skip(1))
            {
                var separator = line.IndexOf('\t');
                if (separator <= 0)
                {
                    return null;
                }

                map[line[..separator]] = line[(separator + 1)..];
            }

            return map;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Records that a cache entry was used, so pruning keeps it.
    /// </summary>
    public static void MarkUsed(string assemblyPath)
    {
        TryRun(() => File.SetLastWriteTimeUtc(GetTypeMapPath(assemblyPath), DateTime.UtcNow));
    }

    /// <summary>
    /// Removes all but the <see cref="MaxEntries"/> most recently used entries, never the one in use, and
    /// temporary files left behind by interrupted writes. Files another process has loaded are skipped.
    /// </summary>
    public static void Prune(string cacheDirectory, string inUseAssemblyPath)
    {
        if (!Directory.Exists(cacheDirectory))
        {
            return;
        }

        var stale = Directory.EnumerateFiles(cacheDirectory, "*.dll")
            .Where(path => !string.Equals(Path.GetFullPath(path), Path.GetFullPath(inUseAssemblyPath), StringComparison.OrdinalIgnoreCase))
            .Select(path => (Path: path, LastUsed: GetLastUsed(path)))
            .OrderByDescending(entry => entry.LastUsed)
            .Skip(MaxEntries - 1);

        foreach (var (path, _) in stale)
        {
            TryRun(() => File.Delete(path));
            if (!File.Exists(path))
            {
                TryRun(() => File.Delete(GetTypeMapPath(path)));
            }
        }

        var temporaryCutoff = DateTime.UtcNow - TemporaryFileLifetime;
        foreach (var temporaryFile in Directory.EnumerateFiles(cacheDirectory, "*.tmp"))
        {
            if (File.GetLastWriteTimeUtc(temporaryFile) < temporaryCutoff)
            {
                TryRun(() => File.Delete(temporaryFile));
            }
        }
    }

    internal static string GetTypeMapPath(string assemblyPath) => Path.ChangeExtension(assemblyPath, TypeMapExtension);

    private static DateTime GetLastUsed(string assemblyPath)
    {
        var mapPath = GetTypeMapPath(assemblyPath);
        return File.Exists(mapPath) ? File.GetLastWriteTimeUtc(mapPath) : File.GetLastWriteTimeUtc(assemblyPath);
    }

    private static string GetTemporaryPath(string path) => $"{path}.{Guid.NewGuid():N}.tmp";

    private static void Replace(string temporaryPath, string destinationPath)
    {
        try
        {
            File.Move(temporaryPath, destinationPath, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Another build loaded the file it wrote under the same key: the content is the same, keep it.
            TryRun(() => File.Delete(temporaryPath));
            if (!File.Exists(destinationPath))
            {
                throw;
            }
        }
    }

    private static void TryRun(Action action)
    {
        try
        {
            action();
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
