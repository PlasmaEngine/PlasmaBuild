// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Collections.Concurrent;
using System.Text.Json;
using PlasmaBuild.Core.Interfaces;
using PlasmaBuild.Distributed.CAS;

namespace PlasmaBuild.Distributed.Cache;

/// <summary>
/// Action cache kept in memory, or on disk when a directory is given. On disk every entry is its own file under a
/// two-character subdirectory, written to a temporary file and moved into place, and read only when requested.
/// An entry's last write time records when it was last stored or read.
/// </summary>
public sealed class LocalActionCache : IActionCache
{
    private const int FormatVersion = 1;
    private const string EntryExtension = ".json";

    private readonly ConcurrentDictionary<string, CachedActionResult> _memory = new();
    private readonly string? _directory;
    private long _hitCount;
    private long _missCount;

    public LocalActionCache(string? persistPath = null)
    {
        if (persistPath == null)
            return;

        _directory = Path.GetFullPath(persistPath);
        Directory.CreateDirectory(_directory);
    }

    public Task<CachedActionResult?> GetAsync(ContentDigest actionDigest, CancellationToken ct = default)
    {
        var result = _directory == null
            ? _memory.GetValueOrDefault(actionDigest.Hash)
            : Read(GetEntryPath(actionDigest.Hash));
        if (result == null)
            Interlocked.Increment(ref _missCount);
        else
            Interlocked.Increment(ref _hitCount);
        return Task.FromResult(result);
    }

    public async Task StoreAsync(ContentDigest actionDigest, CachedActionResult result, CancellationToken ct = default)
    {
        if (result.OutputPaths.Count != result.OutputDigests.Count)
            throw new ArgumentException("Every output path needs exactly one digest.", nameof(result));

        if (_directory == null)
        {
            _memory[actionDigest.Hash] = result;
            return;
        }

        var path = GetEntryPath(actionDigest.Hash);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporaryPath = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            await using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write))
            {
                await JsonSerializer.SerializeAsync(stream, ToEntry(result), cancellationToken: ct);
            }

            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);
        }
    }

    public Task<bool> ContainsAsync(ContentDigest actionDigest, CancellationToken ct = default) =>
        Task.FromResult(_directory == null
            ? _memory.ContainsKey(actionDigest.Hash)
            : File.Exists(GetEntryPath(actionDigest.Hash)));

    public Task RemoveAsync(ContentDigest actionDigest, CancellationToken ct = default)
    {
        _memory.TryRemove(actionDigest.Hash, out _);
        var path = _directory == null ? null : GetEntryPath(actionDigest.Hash);
        if (File.Exists(path))
            File.Delete(path);

        return Task.CompletedTask;
    }

    public Task ClearAsync(CancellationToken ct = default)
    {
        _memory.Clear();
        foreach (var entry in EnumerateEntries())
        {
            ct.ThrowIfCancellationRequested();
            TryDelete(entry);
        }

        return Task.CompletedTask;
    }

    public Task<CacheStatistics> GetStatisticsAsync(CancellationToken ct = default)
    {
        long entries = _memory.Count;
        long size = 0;
        foreach (var entry in EnumerateEntries())
        {
            entries++;
            size += entry.Length;
        }

        return Task.FromResult(new CacheStatistics
        {
            TotalEntries = entries,
            TotalSizeBytes = size,
            HitCount = Interlocked.Read(ref _hitCount),
            MissCount = Interlocked.Read(ref _missCount)
        });
    }

    /// <summary>
    /// Deletes entries last stored or read before <paramref name="cutoffUtc"/>.
    /// </summary>
    /// <returns>The number of entries deleted.</returns>
    public int RemoveUnusedSince(DateTime cutoffUtc)
    {
        var removed = 0;
        foreach (var entry in EnumerateEntries().Where(entry => entry.LastWriteTimeUtc < cutoffUtc))
        {
            if (TryDelete(entry))
                removed++;
        }

        return removed;
    }

    private string GetEntryPath(string hash)
    {
        LocalContentAddressableStorage.ValidateHash(hash);
        return Path.Combine(_directory!, hash[..2], hash + EntryExtension);
    }

    private IEnumerable<FileInfo> EnumerateEntries() =>
        _directory == null || !Directory.Exists(_directory)
            ? []
            : new DirectoryInfo(_directory).EnumerateFiles("*" + EntryExtension, SearchOption.AllDirectories);

    private static CachedActionResult? Read(string path)
    {
        Entry? entry;
        try
        {
            entry = JsonSerializer.Deserialize<Entry>(File.ReadAllBytes(path));
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            // An unreadable entry is a miss; the next store replaces it.
            return null;
        }

        if (entry is not { Version: FormatVersion } || entry.Outputs == null)
            return null;

        try
        {
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Only eviction order depends on this.
        }

        return new CachedActionResult
        {
            Success = entry.Success,
            ExitCode = entry.ExitCode,
            StandardOutput = entry.StandardOutput ?? string.Empty,
            StandardError = entry.StandardError ?? string.Empty,
            CachedAt = entry.CachedAt,
            OutputPaths = entry.Outputs.Select(output => output.Path).ToList(),
            OutputDigests = entry.Outputs.Select(output => new ContentDigest(output.Hash, output.Size)).ToList()
        };
    }

    private static Entry ToEntry(CachedActionResult result) => new(
        FormatVersion,
        result.Success,
        result.ExitCode,
        result.StandardOutput,
        result.StandardError,
        result.CachedAt,
        result.OutputPaths
            .Select((path, index) => new EntryOutput(path, result.OutputDigests[index].Hash, result.OutputDigests[index].Size))
            .ToList());

    private static bool TryDelete(FileInfo file)
    {
        try
        {
            file.Delete();
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private sealed record Entry(
        int Version,
        bool Success,
        int ExitCode,
        string? StandardOutput,
        string? StandardError,
        DateTimeOffset CachedAt,
        List<EntryOutput>? Outputs);

    private sealed record EntryOutput(string Path, string Hash, long Size);
}
