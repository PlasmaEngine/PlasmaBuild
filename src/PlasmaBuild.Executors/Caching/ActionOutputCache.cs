// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Diagnostics;
using PlasmaBuild.Core.Graph;
using PlasmaBuild.Core.Implementations;
using PlasmaBuild.Core.Interfaces;
using PlasmaBuild.Distributed.Cache;

namespace PlasmaBuild.Executors.Caching;

/// <summary>
/// Where an <see cref="ActionOutputCache"/> looks up and stores results.
/// </summary>
public sealed class ActionOutputCacheOptions
{
    /// <summary>
    /// Root of the checkout being built. Paths under it are stored relative to it.
    /// </summary>
    public required string ProjectRoot { get; init; }

    /// <summary>
    /// The per-user cache on this machine, searched first. Null to use only a remote cache.
    /// </summary>
    public LocalBuildCache? Local { get; init; }

    /// <summary>
    /// Action results of a shared cache, searched after <see cref="Local"/>.
    /// </summary>
    public IActionCache? RemoteActions { get; init; }

    /// <summary>
    /// Output blobs of the shared cache.
    /// </summary>
    public IContentAddressableStorage? RemoteBlobs { get; init; }

    /// <summary>
    /// Whether results are only read from the shared cache, never uploaded.
    /// </summary>
    public bool RemoteReadOnly { get; init; }

    /// <summary>
    /// Name reported as the agent of remote hits.
    /// </summary>
    public string RemoteName { get; init; } = "Remote cache";

    public IDigestCalculator DigestCalculator { get; init; } = new Sha256DigestCalculator();

    /// <summary>
    /// Lookups and stores running at once; each hashes and copies files.
    /// </summary>
    public int MaxConcurrency { get; init; } = Math.Max(2, Environment.ProcessorCount);

    /// <summary>
    /// Receives a message when the remote cache stops being used after repeated failures.
    /// </summary>
    public Action<string>? Warning { get; init; }
}

/// <summary>
/// The outcome of looking an action up, passed back to <see cref="ActionOutputCache.StoreAsync"/> after a miss.
/// </summary>
public sealed class CacheLookup
{
    internal CacheLookup(BuildAction action, ContentDigest? key, ActionResult? result)
    {
        Action = action;
        Key = key;
        Result = result;
    }

    public BuildAction Action { get; }

    /// <summary>
    /// The restored result on a hit, otherwise null.
    /// </summary>
    public ActionResult? Result { get; }

    internal ContentDigest? Key { get; }
}

/// <summary>
/// Build cache that restores outputs. A hit writes the outputs, side outputs and dependency file the action would
/// have produced, so it needs no execution and the next build finds the action up to date. Only compile,
/// precompiled header, link and archive actions with outputs are cached; output-less actions always run.
/// </summary>
public sealed class ActionOutputCache
{
    internal const string ManifestOutputPath = ".plasmabuild/dependency-manifest";

    // File systems record write times with differing precision; outputs a tool wrote count as new within this.
    private static readonly TimeSpan TimestampTolerance = TimeSpan.FromSeconds(2);

    private readonly CachePaths _paths;
    private readonly IDigestCalculator _calculator;
    private readonly FileDigestCache _files;
    private readonly LocalBuildCache? _local;
    private readonly IReadOnlyList<Tier> _tiers;
    private readonly Action<string>? _warning;
    private readonly SemaphoreSlim _concurrency;
    private readonly SemaphoreSlim _trimming = new(1, 1);
    private readonly object _activityLock = new();
    private CacheActivity _session = new();
    private CacheActivity _flushed = new();
    private long _storedSinceTrim;

    public ActionOutputCache(ActionOutputCacheOptions options)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(options.MaxConcurrency, 1);
        if (options.RemoteActions == null != (options.RemoteBlobs == null))
            throw new ArgumentException("A remote cache needs both action results and blobs.", nameof(options));

        _paths = new CachePaths(options.ProjectRoot);
        _calculator = options.DigestCalculator;
        _files = new FileDigestCache(_calculator);
        _local = options.Local;
        _warning = options.Warning;
        _concurrency = new SemaphoreSlim(options.MaxConcurrency);
        var tiers = new List<Tier>();
        if (_local != null)
            tiers.Add(new Tier("Local cache", _local.Actions, _local.Blobs, isRemote: false, writable: true));
        if (options.RemoteActions != null)
        {
            tiers.Add(new Tier(options.RemoteName, options.RemoteActions, options.RemoteBlobs!, isRemote: true,
                writable: !options.RemoteReadOnly));
        }

        _tiers = tiers;
    }

    /// <summary>
    /// Activity of this process so far.
    /// </summary>
    public CacheActivity Session
    {
        get
        {
            lock (_activityLock)
                return _session;
        }
    }

    /// <summary>
    /// Looks the action up and, on a hit, restores its outputs. Call it once every dependency has finished.
    /// A lookup that fails for any reason other than cancellation is a miss.
    /// </summary>
    public async Task<CacheLookup> LookupAsync(BuildAction action, CancellationToken ct = default)
    {
        if (_tiers.Count == 0 || !ActionCacheKey.IsCacheable(action))
            return new CacheLookup(action, null, null);

        await _concurrency.WaitAsync(ct);
        try
        {
            var stopwatch = Stopwatch.StartNew();
            var key = ActionCacheKey.Compute(action, _paths, _files, _calculator);
            if (key == null)
            {
                Record(new CacheActivity { Misses = 1 });
                return new CacheLookup(action, null, null);
            }

            foreach (var tier in _tiers.Where(tier => tier.Enabled))
            {
                try
                {
                    var found = await FindAsync(tier, action, key.Value, ct);
                    tier.Succeeded();
                    if (found == null)
                        continue;

                    var (stored, dependencies) = found.Value;
                    var restored = await RestoreAsync(tier, action, stored, dependencies, ct);
                    if (restored == null)
                        continue;

                    if (tier.IsRemote)
                        await PopulateLocalAsync(key.Value, dependencies, restored, stored, ct);

                    Record(tier.IsRemote
                        ? new CacheActivity { RemoteHits = 1, RestoredBytes = restored.Sum(file => file.Size) }
                        : new CacheActivity { LocalHits = 1, RestoredBytes = restored.Sum(file => file.Size) });
                    stopwatch.Stop();
                    return new CacheLookup(action, key, new ActionResult
                    {
                        Action = action,
                        Success = true,
                        Duration = stopwatch.Elapsed,
                        StandardOutput = RestoreRoot(stored.StandardOutput),
                        StandardError = RestoreRoot(stored.StandardError),
                        ExitCode = stored.ExitCode,
                        WasCached = true,
                        WasRemote = tier.IsRemote,
                        RemoteAgentId = tier.IsRemote ? tier.Name : null
                    });
                }
                catch (Exception exception) when (exception is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    Failed(tier, exception);
                }
            }

            Record(new CacheActivity { Misses = 1 });
            return new CacheLookup(action, key, null);
        }
        finally
        {
            _concurrency.Release();
        }
    }

    /// <summary>
    /// Stores the outputs of an action that ran after <paramref name="lookup"/> missed. Nothing is stored unless the
    /// execution succeeded and wrote every declared output after <paramref name="startedUtc"/>, and no input changed
    /// while it ran. A store that fails is skipped; the build is not affected.
    /// </summary>
    public async Task StoreAsync(CacheLookup lookup, ActionResult result, DateTime startedUtc, CancellationToken ct = default)
    {
        var writable = _tiers.Where(tier => tier.Writable && tier.Enabled).ToList();
        if (lookup.Key is not { } key || lookup.Result != null || writable.Count == 0 ||
            result is not { Success: true, ExitCode: 0, WasCached: false, WasRemote: false })
            return;

        await _concurrency.WaitAsync(ct);
        try
        {
            var action = lookup.Action;
            var files = CollectWrittenOutputs(action, startedUtc);
            if (files == null || action.Inputs.Any(input => !input.IgnoreTimestamp && ChangedSince(input.Path, startedUtc)))
                return;

            List<DependencyManifest.Dependency>? dependencies = null;
            if (action.DependencyFile != null)
            {
                dependencies = ReadDependencies(action, startedUtc);
                if (dependencies == null)
                    return;
            }

            var stored = false;
            foreach (var tier in writable)
            {
                try
                {
                    await StoreToTierAsync(tier, key, dependencies, files, result.ExitCode,
                        result.StandardOutput, result.StandardError, ct);
                    tier.Succeeded();
                    stored = true;
                }
                catch (Exception exception) when (exception is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    Failed(tier, exception);
                }
            }

            if (stored)
            {
                var bytes = files.Sum(file => file.Size);
                Record(new CacheActivity { Stores = 1, StoredBytes = bytes });
                Interlocked.Add(ref _storedSinceTrim, bytes);
            }
        }
        finally
        {
            _concurrency.Release();
        }
    }

    /// <summary>
    /// Adds this process's activity since the last flush to the local cache's counters and trims the local cache
    /// when outputs were stored.
    /// </summary>
    public async Task FlushAsync(CancellationToken ct = default)
    {
        if (_local == null)
            return;

        CacheActivity delta;
        lock (_activityLock)
        {
            delta = Subtract(_session, _flushed);
            _flushed = _session;
        }

        _local.RecordActivity(delta);
        if (Interlocked.Exchange(ref _storedSinceTrim, 0) == 0 || !await _trimming.WaitAsync(0, ct))
            return;

        try
        {
            await _local.TrimAsync(ct);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The next flush trims again.
        }
        finally
        {
            _trimming.Release();
        }
    }

    private async Task<(CachedActionResult Result, List<DependencyManifest.Dependency>? Dependencies)?> FindAsync(
        Tier tier,
        BuildAction action,
        ContentDigest key,
        CancellationToken ct)
    {
        var entry = await tier.Actions.GetAsync(key, ct);
        if (entry is not { Success: true })
            return null;

        if (action.DependencyFile == null)
            return (entry, null);

        var manifest = await ReadManifestAsync(tier, entry, ct);
        if (manifest == null)
            return null;

        foreach (var candidate in manifest.Entries)
        {
            if (!candidate.Dependencies.All(dependency =>
                    _files.TryGetDigest(_paths.FromKey(dependency.Path)) is { } digest &&
                    digest.Hash == dependency.Hash && digest.Size == dependency.Size))
                continue;

            var result = await tier.Actions.GetAsync(
                ActionCacheKey.DependencyKey(key, candidate.Dependencies, _calculator), ct);
            if (result is { Success: true })
                return (result, candidate.Dependencies);
        }

        return null;
    }

    /// <summary>
    /// Writes the stored outputs over the action's outputs. Every blob is downloaded before any output is replaced,
    /// so a failed download leaves the previous outputs as they were.
    /// </summary>
    private async Task<List<OutputFile>?> RestoreAsync(
        Tier tier,
        BuildAction action,
        CachedActionResult stored,
        List<DependencyManifest.Dependency>? dependencies,
        CancellationToken ct)
    {
        var files = new List<OutputFile>();
        foreach (var output in action.Outputs)
        {
            var key = _paths.ToKey(output.Path);
            var index = IndexOf(stored.OutputPaths, key);
            if (index < 0)
                return null;
            files.Add(new OutputFile(key, Path.GetFullPath(output.Path), stored.OutputDigests[index], output.IsExecutable));
        }

        foreach (var sideOutput in action.SideOutputs)
        {
            var key = _paths.ToKey(sideOutput);
            var index = IndexOf(stored.OutputPaths, key);
            if (index >= 0 && files.All(file => file.Key != key))
                files.Add(new OutputFile(key, Path.GetFullPath(sideOutput), stored.OutputDigests[index]));
        }

        var staged = new List<(string Temporary, string Destination)>();
        try
        {
            foreach (var file in files)
            {
                var temporary = $"{file.Path}.{Guid.NewGuid():N}.restore";
                await tier.Blobs.DownloadToFileAsync(file.Digest, temporary, ct);
                staged.Add((temporary, file.Path));
                // The local graph determines permissions, even for blobs from a shared cache.
                if (file.IsExecutable && !OperatingSystem.IsWindows())
                    File.SetUnixFileMode(temporary, File.GetUnixFileMode(temporary) | UnixFileMode.UserExecute);
            }

            foreach (var (temporary, destination) in staged)
                File.Move(temporary, destination, overwrite: true);
            staged.Clear();
        }
        finally
        {
            foreach (var (temporary, _) in staged)
                TryDelete(temporary);
        }

        if (action.DependencyFile != null && dependencies != null)
        {
            // Recreate the dependency file against this checkout, so the next build reads the same headers.
            CompilerDependencyFile.Write(
                action.DependencyFile,
                action.DependencyFormat,
                action.Outputs[0].Path,
                dependencies.Select(dependency => _paths.FromKey(dependency.Path)).ToList());
        }

        return files;
    }

    /// <summary>
    /// Copies a remote hit into the local cache, so a later clean build does not download it again.
    /// </summary>
    private async Task PopulateLocalAsync(
        ContentDigest key,
        List<DependencyManifest.Dependency>? dependencies,
        IReadOnlyList<OutputFile> restored,
        CachedActionResult stored,
        CancellationToken ct)
    {
        var local = _tiers.FirstOrDefault(tier => !tier.IsRemote);
        if (local == null)
            return;

        try
        {
            await StoreToTierAsync(local, key, dependencies, restored, stored.ExitCode,
                RestoreRoot(stored.StandardOutput), RestoreRoot(stored.StandardError), ct);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            Record(new CacheActivity { Errors = 1 });
        }
    }

    private async Task StoreToTierAsync(
        Tier tier,
        ContentDigest key,
        List<DependencyManifest.Dependency>? dependencies,
        IReadOnlyList<OutputFile> files,
        int exitCode,
        string standardOutput,
        string standardError,
        CancellationToken ct)
    {
        var digests = new List<ContentDigest>(files.Count);
        foreach (var file in files)
            digests.Add(await tier.Blobs.UploadFileAsync(file.Path, ct));

        var result = new CachedActionResult
        {
            Success = true,
            ExitCode = exitCode,
            StandardOutput = _paths.ReplaceRoot(standardOutput),
            StandardError = _paths.ReplaceRoot(standardError),
            OutputPaths = files.Select(file => file.Key).ToList(),
            OutputDigests = digests
        };
        if (dependencies == null)
        {
            await tier.Actions.StoreAsync(key, result, ct);
            return;
        }

        await tier.Actions.StoreAsync(ActionCacheKey.DependencyKey(key, dependencies, _calculator), result, ct);
        var existing = await tier.Actions.GetAsync(key, ct);
        var manifest = (existing == null ? null : await ReadManifestAsync(tier, existing, ct)) ?? new DependencyManifest();
        var content = manifest.With(new DependencyManifest.Entry(dependencies)).Serialize();
        var manifestDigest = await tier.Blobs.UploadAsync(new MemoryStream(content), content.Length, ct);
        await tier.Actions.StoreAsync(key, new CachedActionResult
        {
            Success = true,
            OutputPaths = [ManifestOutputPath],
            OutputDigests = [manifestDigest]
        }, ct);
    }

    private static async Task<DependencyManifest?> ReadManifestAsync(
        Tier tier,
        CachedActionResult entry,
        CancellationToken ct)
    {
        if (entry.OutputPaths is not [ManifestOutputPath] || entry.OutputDigests.Count != 1)
            return null;

        try
        {
            await using var content = await tier.Blobs.DownloadAsync(entry.OutputDigests[0], ct);
            return DependencyManifest.TryDeserialize(content);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
    }

    /// <summary>
    /// Declared outputs and existing side outputs, or null when a declared output was not written by this execution.
    /// </summary>
    private List<OutputFile>? CollectWrittenOutputs(BuildAction action, DateTime startedUtc)
    {
        var writtenAfter = startedUtc - TimestampTolerance;
        var files = new List<OutputFile>();
        foreach (var output in action.Outputs)
        {
            // An output this execution did not write, such as one left by an earlier build, must never be stored
            // under this action's key.
            var file = new FileInfo(output.Path);
            if (!file.Exists || file.LastWriteTimeUtc < writtenAfter)
                return null;
            files.Add(new OutputFile(_paths.ToKey(file.FullName), file.FullName, new ContentDigest(string.Empty, file.Length)));
        }

        foreach (var sideOutput in action.SideOutputs)
        {
            var file = new FileInfo(sideOutput);
            var key = _paths.ToKey(file.FullName);
            if (file.Exists && file.LastWriteTimeUtc >= writtenAfter && files.All(existing => existing.Key != key))
                files.Add(new OutputFile(key, file.FullName, new ContentDigest(string.Empty, file.Length)));
        }

        return files;
    }

    /// <summary>
    /// Every file the dependency file lists with its digest, or null when it cannot be read or a file changed
    /// while the compiler ran.
    /// </summary>
    private List<DependencyManifest.Dependency>? ReadDependencies(BuildAction action, DateTime startedUtc)
    {
        if (!CompilerDependencyFile.TryRead(
                action.DependencyFile!,
                action.DependencyFormat,
                action.WorkingDirectory,
                out var paths))
            return null;

        var dependencies = new List<DependencyManifest.Dependency>(paths.Count);
        foreach (var path in paths)
        {
            if (ChangedSince(path, startedUtc) || _files.TryGetDigest(path) is not { } digest)
                return null;
            dependencies.Add(new DependencyManifest.Dependency(_paths.ToKey(path), digest.Hash, digest.Size));
        }

        return dependencies;
    }

    private static bool ChangedSince(string path, DateTime startedUtc)
    {
        var file = new FileInfo(path);
        return !file.Exists || file.LastWriteTimeUtc >= startedUtc;
    }

    private string RestoreRoot(string text) =>
        text.Replace(CachePaths.RootToken, _paths.FromKey("."), StringComparison.Ordinal);

    private static int IndexOf(IReadOnlyList<string> paths, string key)
    {
        for (var index = 0; index < paths.Count; index++)
        {
            if (string.Equals(paths[index], key, OperatingSystem.IsWindows()
                    ? StringComparison.OrdinalIgnoreCase
                    : StringComparison.Ordinal))
                return index;
        }

        return -1;
    }

    private void Record(CacheActivity delta)
    {
        lock (_activityLock)
            _session = _session.Add(delta);
    }

    private static CacheActivity Subtract(CacheActivity total, CacheActivity part) => new()
    {
        LocalHits = total.LocalHits - part.LocalHits,
        RemoteHits = total.RemoteHits - part.RemoteHits,
        Misses = total.Misses - part.Misses,
        Stores = total.Stores - part.Stores,
        RestoredBytes = total.RestoredBytes - part.RestoredBytes,
        StoredBytes = total.StoredBytes - part.StoredBytes,
        Errors = total.Errors - part.Errors
    };

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A leftover temporary file next to an output is harmless.
        }
    }

    private void Failed(Tier tier, Exception exception)
    {
        Record(new CacheActivity { Errors = 1 });
        if (tier.Failed())
        {
            _warning?.Invoke($"{tier.Name} failed {Tier.MaxConsecutiveRemoteFailures} times in a row and is not used " +
                             $"for the rest of this build: {exception.Message}");
        }
    }

    /// <summary>
    /// One place results are looked up in and stored to. A remote one that keeps failing, for example because it
    /// is unreachable, is disabled so the build does not wait on it for every action.
    /// </summary>
    private sealed class Tier(
        string name,
        IActionCache actions,
        IContentAddressableStorage blobs,
        bool isRemote,
        bool writable)
    {
        public const int MaxConsecutiveRemoteFailures = 3;

        private int _consecutiveFailures;
        private volatile bool _disabled;

        public string Name => name;
        public IActionCache Actions => actions;
        public IContentAddressableStorage Blobs => blobs;
        public bool IsRemote => isRemote;
        public bool Writable => writable;
        public bool Enabled => !_disabled;

        public void Succeeded() => Volatile.Write(ref _consecutiveFailures, 0);

        /// <summary>
        /// Counts a failure; true when it disabled this tier.
        /// </summary>
        public bool Failed()
        {
            if (!isRemote || Interlocked.Increment(ref _consecutiveFailures) < MaxConsecutiveRemoteFailures || _disabled)
                return false;

            _disabled = true;
            return true;
        }
    }

    private sealed record OutputFile(string Key, string Path, ContentDigest Digest, bool IsExecutable = false)
    {
        public long Size => Digest.Size;
    }
}
