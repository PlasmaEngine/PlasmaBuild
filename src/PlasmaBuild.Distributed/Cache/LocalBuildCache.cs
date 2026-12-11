// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Globalization;
using System.Text.Json;
using PlasmaBuild.Core.Interfaces;
using PlasmaBuild.Distributed.CAS;

namespace PlasmaBuild.Distributed.Cache;

/// <summary>
/// The per-user build cache on this machine: action results, the output blobs they reference, and lifetime
/// activity counters. Every checkout on the machine shares it.
/// </summary>
public sealed class LocalBuildCache
{
    /// <summary>
    /// Environment variable that overrides the cache directory.
    /// </summary>
    public const string DirectoryEnvironmentVariable = "PLASMABUILD_CACHE_DIR";

    /// <summary>
    /// Environment variable that overrides the size limit, in bytes or with a K, M or G suffix.
    /// </summary>
    public const string MaxSizeEnvironmentVariable = "PLASMABUILD_CACHE_MAX_SIZE";

    /// <summary>
    /// Size limit used when none is configured.
    /// </summary>
    public const long DefaultMaxSizeBytes = 10L * 1024 * 1024 * 1024;

    private const string ActivityFileName = "activity.json";

    // Trimming stops below the limit so the next few stores do not trigger another full scan.
    private const double TrimTargetRatio = 0.9;

    public LocalBuildCache(string directory, IDigestCalculator digestCalculator, long maxSizeBytes = DefaultMaxSizeBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxSizeBytes);
        Directory = Path.GetFullPath(directory);
        MaxSizeBytes = maxSizeBytes;
        Actions = new LocalActionCache(Path.Combine(Directory, "ac"));
        Blobs = new LocalContentAddressableStorage(Path.Combine(Directory, "cas"), digestCalculator);
    }

    /// <summary>
    /// Root directory of the cache.
    /// </summary>
    public string Directory { get; }

    /// <summary>
    /// Size the stored blobs are trimmed to.
    /// </summary>
    public long MaxSizeBytes { get; }

    /// <summary>
    /// Action results by action key.
    /// </summary>
    public LocalActionCache Actions { get; }

    /// <summary>
    /// Output blobs by content digest.
    /// </summary>
    public LocalContentAddressableStorage Blobs { get; }

    /// <summary>
    /// Cache directory from <see cref="DirectoryEnvironmentVariable"/>, otherwise the platform's per-user cache
    /// location.
    /// </summary>
    public static string GetDefaultDirectory()
    {
        var configured = Environment.GetEnvironmentVariable(DirectoryEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(configured))
            return Path.GetFullPath(configured);

        if (OperatingSystem.IsWindows())
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PlasmaBuild", "Cache");
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (OperatingSystem.IsMacOS())
            return Path.Combine(home, "Library", "Caches", "PlasmaBuild");

        var xdgCache = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
        return Path.Combine(string.IsNullOrWhiteSpace(xdgCache) ? Path.Combine(home, ".cache") : xdgCache, "plasmabuild");
    }

    /// <summary>
    /// Size limit from <see cref="MaxSizeEnvironmentVariable"/>, otherwise <see cref="DefaultMaxSizeBytes"/>.
    /// </summary>
    public static long GetDefaultMaxSize()
    {
        var configured = Environment.GetEnvironmentVariable(MaxSizeEnvironmentVariable);
        if (string.IsNullOrWhiteSpace(configured))
            return DefaultMaxSizeBytes;

        return TryParseSize(configured, out var size)
            ? size
            : throw new FormatException($"{MaxSizeEnvironmentVariable} must be a size such as 20G, 512M or 1048576.");
    }

    /// <summary>
    /// Parses a size in bytes, optionally with a K, M, G or T suffix (powers of 1024).
    /// </summary>
    public static bool TryParseSize(string text, out long bytes)
    {
        bytes = 0;
        var value = text.Trim().ToUpperInvariant();
        if (value.EndsWith("IB", StringComparison.Ordinal))
            value = value[..^2];
        else if (value.EndsWith('B'))
            value = value[..^1];

        var multiplier = 1L;
        if (value.Length > 0 && "KMGT".Contains(value[^1]))
        {
            multiplier = 1L << (10 * ("KMGT".IndexOf(value[^1]) + 1));
            value = value[..^1];
        }

        if (!double.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number) ||
            number <= 0 || number * multiplier > long.MaxValue)
            return false;

        bytes = (long)(number * multiplier);
        return bytes > 0;
    }

    /// <summary>
    /// Deletes the least recently used blobs when the cache is over its limit, then the action results that were
    /// not used since the oldest blob still kept.
    /// </summary>
    /// <returns>The number of blob bytes freed.</returns>
    public async Task<long> TrimAsync(CancellationToken ct = default)
    {
        var statistics = await Blobs.GetStatisticsAsync(ct);
        if (statistics.TotalSizeBytes <= MaxSizeBytes)
            return 0;

        var freed = await Blobs.CleanupAsync((long)(MaxSizeBytes * TrimTargetRatio), ct);
        if (Blobs.GetOldestUseTimeUtc() is { } oldest)
            Actions.RemoveUnusedSince(oldest);

        return freed;
    }

    /// <summary>
    /// Deletes every action result, blob and activity counter.
    /// </summary>
    public async Task ClearAsync(CancellationToken ct = default)
    {
        await Actions.ClearAsync(ct);
        await Blobs.ClearAsync(ct);
        var activity = Path.Combine(Directory, ActivityFileName);
        if (File.Exists(activity))
            File.Delete(activity);
    }

    /// <summary>
    /// Activity recorded by every build since the cache was created or cleared.
    /// </summary>
    public CacheActivity ReadActivity()
    {
        try
        {
            return JsonSerializer.Deserialize<CacheActivity>(File.ReadAllBytes(Path.Combine(Directory, ActivityFileName)))
                ?? new CacheActivity();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return new CacheActivity();
        }
    }

    /// <summary>
    /// Adds <paramref name="delta"/> to the lifetime activity counters. Builds running at the same time take turns.
    /// </summary>
    public void RecordActivity(CacheActivity delta)
    {
        if (delta.IsEmpty)
            return;

        var path = Path.Combine(Directory, ActivityFileName);
        System.IO.Directory.CreateDirectory(Directory);
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                using var stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                CacheActivity current;
                try
                {
                    current = stream.Length == 0 ? new CacheActivity() : JsonSerializer.Deserialize<CacheActivity>(stream) ?? new CacheActivity();
                }
                catch (JsonException)
                {
                    current = new CacheActivity();
                }

                stream.SetLength(0);
                JsonSerializer.Serialize(stream, current.Add(delta));
                return;
            }
            catch (IOException) when (attempt < 20)
            {
                Thread.Sleep(25);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Counters are informational; a build never fails because another holds the file.
                return;
            }
        }
    }
}

/// <summary>
/// Build cache activity counters.
/// </summary>
public sealed record CacheActivity
{
    /// <summary>Actions restored from the cache on this machine.</summary>
    public long LocalHits { get; init; }

    /// <summary>Actions restored from a remote cache.</summary>
    public long RemoteHits { get; init; }

    /// <summary>Cacheable actions found in no cache.</summary>
    public long Misses { get; init; }

    /// <summary>Action results stored after execution.</summary>
    public long Stores { get; init; }

    /// <summary>Bytes of outputs written by restores.</summary>
    public long RestoredBytes { get; init; }

    /// <summary>Bytes of outputs stored.</summary>
    public long StoredBytes { get; init; }

    /// <summary>Lookups or stores that failed and were treated as misses.</summary>
    public long Errors { get; init; }

    /// <summary>All hits.</summary>
    public long Hits => LocalHits + RemoteHits;

    /// <summary>Hits as a fraction of lookups.</summary>
    public double HitRate => Hits + Misses == 0 ? 0 : (double)Hits / (Hits + Misses);

    internal bool IsEmpty => this == new CacheActivity();

    public CacheActivity Add(CacheActivity other) => new()
    {
        LocalHits = LocalHits + other.LocalHits,
        RemoteHits = RemoteHits + other.RemoteHits,
        Misses = Misses + other.Misses,
        Stores = Stores + other.Stores,
        RestoredBytes = RestoredBytes + other.RestoredBytes,
        StoredBytes = StoredBytes + other.StoredBytes,
        Errors = Errors + other.Errors
    };
}
