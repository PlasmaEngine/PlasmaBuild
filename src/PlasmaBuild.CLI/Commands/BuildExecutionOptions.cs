// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.CommandLine;
using System.CommandLine.Invocation;
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Implementations;
using PlasmaBuild.Core.Interfaces;
using PlasmaBuild.Distributed.Cache;
using PlasmaBuild.Distributed.RemoteCache;
using PlasmaBuild.Executors;
using PlasmaBuild.Executors.Caching;

namespace PlasmaBuild.CLI.Commands;

/// <summary>
/// Execution settings shared by <c>build</c> and <c>rebuild</c>: cancellation, how actions are scheduled and the
/// build cache.
/// </summary>
internal sealed class BuildExecutionOptions
{
    /// <summary>
    /// Settings used when a caller does not provide any.
    /// </summary>
    public static BuildExecutionOptions Default { get; } = new();

    /// <summary>
    /// Cancelled when the user stops the build (for example with Ctrl+C).
    /// </summary>
    public CancellationToken CancellationToken { get; init; }

    /// <summary>
    /// Keep building every action and target that does not depend on a failure.
    /// </summary>
    public bool KeepGoing { get; init; }

    /// <summary>
    /// Neither restore outputs from the build cache nor store them in it.
    /// </summary>
    public bool NoCache { get; init; }

    /// <summary>
    /// Local cache directory; null uses <see cref="LocalBuildCache.GetDefaultDirectory"/>.
    /// </summary>
    public string? CacheDirectory { get; init; }

    /// <summary>
    /// Address of a shared HTTP cache (Bazel protocol) searched after the local cache, or null.
    /// </summary>
    public Uri? RemoteCache { get; init; }

    /// <summary>
    /// Only read from <see cref="RemoteCache"/>; never upload results to it.
    /// </summary>
    public bool RemoteCacheReadOnly { get; init; }

    /// <summary>
    /// Creates the scheduling options for a build. Learned action durations are kept per platform and
    /// configuration under the intermediate directory.
    /// </summary>
    public ExecutionOptions CreateExecutorOptions(BuildContext context) => new()
    {
        KeepGoing = KeepGoing,
        Durations = new ActionDurationHistory(
            Path.Combine(context.IntermediateDirectory, "ActionDurations.json"),
            context.ProjectRoot),
        Cache = NoCache ? null : CreateCache(context),
        UseCoordinatorCache = !NoCache
    };

    /// <summary>
    /// Applies these settings to an executor.
    /// </summary>
    public IExecutor Apply(IExecutor executor) => new CancellableExecutor(executor, CancellationToken);

    /// <summary>
    /// The build cache for <paramref name="context"/>, or null with a warning when it cannot be opened: a build
    /// never fails because of the cache.
    /// </summary>
    internal ActionOutputCache? CreateCache(BuildContext context)
    {
        try
        {
            var remote = RemoteCache == null
                ? null
                : new HttpRemoteCache(RemoteCache, Environment.GetEnvironmentVariable(HttpRemoteCache.TokenEnvironmentVariable));
            return new ActionOutputCache(new ActionOutputCacheOptions
            {
                ProjectRoot = context.ProjectRoot,
                RemoteActions = remote?.Actions,
                RemoteBlobs = remote?.Blobs,
                RemoteReadOnly = RemoteCacheReadOnly,
                RemoteName = remote == null ? "Remote cache" : $"Remote cache {remote.Address.Authority}",
                Warning = message => Console.Error.WriteLine($"warning: {message}"),
                Local = new LocalBuildCache(
                    CacheDirectory ?? LocalBuildCache.GetDefaultDirectory(),
                    new Sha256DigestCalculator(),
                    LocalBuildCache.GetDefaultMaxSize())
            });
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or FormatException or
                                              ArgumentException)
        {
            Console.Error.WriteLine($"warning: Building without the build cache: {exception.Message}");
            return null;
        }
    }

    /// <summary>
    /// Registers the execution options on a command and reads them back for an invocation.
    /// </summary>
    internal sealed class Binder
    {
        private readonly Option<bool> _keepGoing = new(
            ["--keep-going", "-k"],
            "After a failure, keep building every action and target that does not depend on it, then report all failures");

        private readonly Option<bool> _noCache = new(
            "--no-cache",
            "Run every out-of-date action instead of restoring its outputs from the build cache, and store nothing");

        private readonly Option<Uri?> _remoteCache = new(
            "--remote-cache",
            $"Shared HTTP build cache (Bazel protocol), such as http://cache:8080; the token is read from {HttpRemoteCache.TokenEnvironmentVariable}");

        private readonly Option<bool> _remoteCacheReadOnly = new(
            "--remote-cache-read-only",
            "Restore outputs from the shared build cache but never upload to it");

        public Binder(Command command)
        {
            command.AddOption(_keepGoing);
            command.AddOption(_noCache);
            command.AddOption(_remoteCache);
            command.AddOption(_remoteCacheReadOnly);
        }

        public BuildExecutionOptions Read(InvocationContext context) => new()
        {
            CancellationToken = context.GetCancellationToken(),
            KeepGoing = context.ParseResult.GetValueForOption(_keepGoing),
            NoCache = context.ParseResult.GetValueForOption(_noCache),
            RemoteCache = context.ParseResult.GetValueForOption(_remoteCache),
            RemoteCacheReadOnly = context.ParseResult.GetValueForOption(_remoteCacheReadOnly)
        };
    }
}
