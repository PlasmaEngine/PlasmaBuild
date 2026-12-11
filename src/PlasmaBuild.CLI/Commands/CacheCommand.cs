// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.CommandLine;
using System.Globalization;
using System.Net;
using PlasmaBuild.Core.Implementations;
using PlasmaBuild.Distributed.Cache;
using PlasmaBuild.Distributed.RemoteCache;
using Spectre.Console;

namespace PlasmaBuild.CLI.Commands;

/// <summary>
/// <c>plasmabuild cache</c>: inspects and clears the build cache, and serves a shared one.
/// </summary>
public static class CacheCommand
{
    public static Command Create()
    {
        var command = new Command("cache", "Inspect, clear or serve the build cache that restores outputs of earlier builds");
        command.AddCommand(CreateStats());
        command.AddCommand(CreateClear());
        command.AddCommand(CreateServe());
        return command;
    }

    private static Command CreateStats()
    {
        var command = new Command("stats", "Show the build cache's location, size and hit rate");
        var directory = DirectoryOption();
        command.AddOption(directory);
        command.SetHandler(async context =>
        {
            var report = await ReadReportAsync(Open(context.ParseResult.GetValueForOption(directory)),
                context.GetCancellationToken());
            AnsiConsole.Write(new Text(Format(report)));
        });
        return command;
    }

    private static Command CreateClear()
    {
        var command = new Command("clear", "Delete every result and output stored in the build cache");
        var directory = DirectoryOption();
        command.AddOption(directory);
        command.SetHandler(async context =>
        {
            var cache = Open(context.ParseResult.GetValueForOption(directory));
            await cache.ClearAsync(context.GetCancellationToken());
            AnsiConsole.MarkupLine($"[green]Cleared the build cache in {Markup.Escape(cache.Directory)}[/]");
        });
        return command;
    }

    private static Command CreateServe()
    {
        var command = new Command("serve",
            "Serve a shared build cache over HTTP for --remote-cache (Bazel HTTP cache protocol)");
        var port = new Option<int>("--port", () => 8080, "Port to listen on");
        var storage = new Option<string?>("--storage",
            "Directory for the shared cache (default: a 'server' directory in the local cache location)");
        var token = new Option<string?>("--token",
            $"Token clients must send as a bearer token (default: {HttpRemoteCache.TokenEnvironmentVariable})");
        var bind = new Option<string>("--bind", () => IPAddress.Loopback.ToString(),
            "Address to listen on; use 0.0.0.0 to accept other machines");
        var maxSize = new Option<string?>("--max-size",
            "Trim the least recently used outputs above this size, such as 200G");
        command.AddOption(port);
        command.AddOption(storage);
        command.AddOption(token);
        command.AddOption(bind);
        command.AddOption(maxSize);
        command.SetHandler(async context =>
        {
            var parse = context.ParseResult;
            if (!TryCreateServerOptions(
                    parse.GetValueForOption(port),
                    parse.GetValueForOption(storage),
                    parse.GetValueForOption(token) ?? Environment.GetEnvironmentVariable(HttpRemoteCache.TokenEnvironmentVariable),
                    parse.GetValueForOption(bind)!,
                    parse.GetValueForOption(maxSize),
                    out var options,
                    out var error))
            {
                AnsiConsole.MarkupLine($"[red]Error:[/] {Markup.Escape(error!)}");
                context.ExitCode = 1;
                return;
            }

            var ct = context.GetCancellationToken();
            await using var server = await RemoteCacheServer.StartAsync(options!, ct);
            AnsiConsole.MarkupLine(
                $"[green]Serving the build cache at {Markup.Escape(server.Address.ToString())}[/] from {Markup.Escape(options!.StorageDirectory)}");
            if (options.Token == null)
            {
                AnsiConsole.MarkupLine(
                    "[yellow]Warning:[/] no token is set, so anyone who can reach this address can read and write the cache.");
            }

            AnsiConsole.MarkupLine("Press Ctrl+C to stop.");
            await server.WaitForShutdownAsync(ct);
        });
        return command;
    }

    internal static bool TryCreateServerOptions(
        int port,
        string? storage,
        string? token,
        string bind,
        string? maxSize,
        out RemoteCacheServerOptions? options,
        out string? error)
    {
        options = null;
        error = null;
        if (port is < 0 or > 65535)
        {
            error = "--port must be between 0 and 65535.";
            return false;
        }

        if (!IPAddress.TryParse(bind, out var address))
        {
            error = $"--bind '{bind}' is not an IP address.";
            return false;
        }

        long? maxSizeBytes = null;
        if (maxSize != null)
        {
            if (!LocalBuildCache.TryParseSize(maxSize, out var bytes))
            {
                error = $"--max-size '{maxSize}' is not a size such as 200G.";
                return false;
            }

            maxSizeBytes = bytes;
        }

        options = new RemoteCacheServerOptions
        {
            StorageDirectory = Path.GetFullPath(storage ?? Path.Combine(LocalBuildCache.GetDefaultDirectory(), "server")),
            Address = address,
            Port = port,
            Token = string.IsNullOrEmpty(token) ? null : token,
            MaxSizeBytes = maxSizeBytes
        };
        return true;
    }

    private static Option<string?> DirectoryOption() => new(
        "--cache-dir",
        $"Cache directory (default: {LocalBuildCache.DirectoryEnvironmentVariable} or the per-user cache location)");

    internal static LocalBuildCache Open(string? directory) => new(
        directory ?? LocalBuildCache.GetDefaultDirectory(),
        new Sha256DigestCalculator(),
        LocalBuildCache.GetDefaultMaxSize());

    /// <summary>
    /// Sizes and lifetime counters of a local build cache.
    /// </summary>
    internal sealed record CacheReport(
        string Directory,
        long Entries,
        long Blobs,
        long SizeBytes,
        long MaxSizeBytes,
        CacheActivity Activity);

    internal static async Task<CacheReport> ReadReportAsync(LocalBuildCache cache, CancellationToken ct = default)
    {
        var actions = await cache.Actions.GetStatisticsAsync(ct);
        var blobs = await cache.Blobs.GetStatisticsAsync(ct);
        return new CacheReport(
            cache.Directory,
            actions.TotalEntries,
            blobs.TotalBlobs,
            actions.TotalSizeBytes + blobs.TotalSizeBytes,
            cache.MaxSizeBytes,
            cache.ReadActivity());
    }

    internal static string Format(CacheReport report)
    {
        var activity = report.Activity;
        var lines = new[]
        {
            $"Location:       {report.Directory}",
            $"Size:           {FormatBytes(report.SizeBytes)} of {FormatBytes(report.MaxSizeBytes)}",
            $"Action results: {report.Entries.ToString("N0", CultureInfo.InvariantCulture)}",
            $"Output blobs:   {report.Blobs.ToString("N0", CultureInfo.InvariantCulture)}",
            $"Hits:           {activity.Hits.ToString("N0", CultureInfo.InvariantCulture)} " +
                $"({activity.LocalHits.ToString("N0", CultureInfo.InvariantCulture)} local, " +
                $"{activity.RemoteHits.ToString("N0", CultureInfo.InvariantCulture)} remote)",
            $"Misses:         {activity.Misses.ToString("N0", CultureInfo.InvariantCulture)}",
            $"Hit rate:       {(activity.HitRate * 100).ToString("0.0", CultureInfo.InvariantCulture)}%",
            $"Stored:         {activity.Stores.ToString("N0", CultureInfo.InvariantCulture)} results, {FormatBytes(activity.StoredBytes)}",
            $"Restored:       {FormatBytes(activity.RestoredBytes)}",
            $"Errors:         {activity.Errors.ToString("N0", CultureInfo.InvariantCulture)}"
        };
        return string.Join(Environment.NewLine, lines) + Environment.NewLine;
    }

    internal static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KiB", "MiB", "GiB", "TiB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return unit == 0
            ? $"{bytes} B"
            : $"{value.ToString("0.0", CultureInfo.InvariantCulture)} {units[unit]}";
    }
}
