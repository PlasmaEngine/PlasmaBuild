// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Net;
using System.Security.Cryptography;
using System.Text;
using Google.Protobuf;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PlasmaBuild.Core.Implementations;
using PlasmaBuild.Distributed.CAS;
using Proto = PlasmaBuild.Distributed.RemoteCache.Protos;

namespace PlasmaBuild.Distributed.RemoteCache;

/// <summary>
/// Settings for <see cref="RemoteCacheServer"/>.
/// </summary>
public sealed class RemoteCacheServerOptions
{
    /// <summary>
    /// Directory holding action results (<c>ac</c>) and blobs (<c>cas</c>).
    /// </summary>
    public required string StorageDirectory { get; init; }

    /// <summary>
    /// Address to listen on. Loopback by default, so only this machine can connect until another is chosen.
    /// </summary>
    public IPAddress Address { get; init; } = IPAddress.Loopback;

    /// <summary>
    /// Port to listen on; 0 picks a free port.
    /// </summary>
    public int Port { get; init; } = 8080;

    /// <summary>
    /// Token every request must present as <c>Authorization: Bearer &lt;token&gt;</c> (or as the password of basic
    /// credentials). Null accepts every request.
    /// </summary>
    public string? Token { get; init; }

    /// <summary>
    /// Size the stored blobs are trimmed to, least recently used first. Null keeps everything.
    /// </summary>
    public long? MaxSizeBytes { get; init; }

    /// <summary>
    /// Largest action result accepted.
    /// </summary>
    public int MaxActionResultBytes { get; init; } = 16 * 1024 * 1024;
}

/// <summary>
/// A minimal remote build cache speaking the Bazel HTTP cache protocol: GET, HEAD and PUT of
/// <c>/ac/&lt;sha256&gt;</c> (protobuf <c>ActionResult</c>) and <c>/cas/&lt;sha256&gt;</c> (raw blobs). Uploaded
/// blobs must match their hash, and an action result is accepted only once every blob it names is stored, so
/// clients never receive an entry they cannot restore.
/// </summary>
public sealed class RemoteCacheServer : IAsyncDisposable
{
    private readonly WebApplication _application;
    private readonly RemoteCacheServerOptions _options;
    private readonly LocalContentAddressableStorage _blobs;
    private readonly string _actionDirectory;
    private readonly byte[]? _token;
    private readonly SemaphoreSlim _trimming = new(1, 1);
    private long _storedSinceTrim;

    private RemoteCacheServer(WebApplication application, RemoteCacheServerOptions options)
    {
        _application = application;
        _options = options;
        var storage = Path.GetFullPath(options.StorageDirectory);
        _blobs = new LocalContentAddressableStorage(Path.Combine(storage, "cas"), new Sha256DigestCalculator());
        _actionDirectory = Path.Combine(storage, "ac");
        Directory.CreateDirectory(_actionDirectory);
        _token = string.IsNullOrEmpty(options.Token) ? null : Encoding.UTF8.GetBytes(options.Token);
        application.Run(HandleAsync);
    }

    /// <summary>
    /// Address clients connect to, including the chosen port when <see cref="RemoteCacheServerOptions.Port"/> is 0.
    /// </summary>
    public Uri Address { get; private set; } = null!;

    /// <summary>
    /// Starts listening.
    /// </summary>
    public static async Task<RemoteCacheServer> StartAsync(RemoteCacheServerOptions options, CancellationToken ct = default)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.Listen(options.Address, options.Port);
            // Blobs such as precompiled headers and program databases can be hundreds of megabytes.
            kestrel.Limits.MaxRequestBodySize = null;
        });

        var server = new RemoteCacheServer(builder.Build(), options);
        await server._application.StartAsync(ct);
        var address = server._application.Services.GetRequiredService<IServer>().Features
            .Get<IServerAddressesFeature>()!.Addresses.First();
        server.Address = new Uri(address.Replace("[::]", "localhost", StringComparison.Ordinal)
            .Replace("0.0.0.0", "localhost", StringComparison.Ordinal));
        return server;
    }

    /// <summary>
    /// Completes when the server stops, for example after <paramref name="ct"/> is cancelled.
    /// </summary>
    public async Task WaitForShutdownAsync(CancellationToken ct = default)
    {
        try
        {
            await Task.Delay(Timeout.Infinite, ct);
        }
        catch (OperationCanceledException)
        {
            // Requested shutdown.
        }

        await _application.StopAsync(CancellationToken.None);
    }

    public async ValueTask DisposeAsync()
    {
        await _application.StopAsync(CancellationToken.None);
        await _application.DisposeAsync();
    }

    private async Task HandleAsync(HttpContext context)
    {
        if (!IsAuthorized(context.Request))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            context.Response.Headers.WWWAuthenticate = "Bearer";
            return;
        }

        // Clients may put an instance prefix before the store name, as in /prefix/cas/<hash>.
        var segments = (context.Request.Path.Value ?? string.Empty).Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length < 2 || segments[^2] is not ("ac" or "cas") || !IsHash(segments[^1]))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        var hash = segments[^1];
        var method = context.Request.Method;
        var isRead = HttpMethods.IsGet(method) || HttpMethods.IsHead(method);
        if (!isRead && !HttpMethods.IsPut(method))
        {
            context.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
            return;
        }

        if (segments[^2] == "cas")
        {
            await (isRead ? ReadBlobAsync(context, hash) : WriteBlobAsync(context, hash));
        }
        else
        {
            await (isRead ? ReadActionResultAsync(context, hash) : WriteActionResultAsync(context, hash));
        }
    }

    private bool IsAuthorized(HttpRequest request)
    {
        if (_token == null)
            return true;

        var header = request.Headers.Authorization.ToString();
        string? presented = null;
        if (header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            presented = header["Bearer ".Length..].Trim();
        }
        else if (header.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var credentials = Encoding.UTF8.GetString(Convert.FromBase64String(header["Basic ".Length..].Trim()));
                presented = credentials[(credentials.IndexOf(':') + 1)..];
            }
            catch (FormatException)
            {
                return false;
            }
        }

        return presented != null && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(presented), _token);
    }

    private async Task ReadBlobAsync(HttpContext context, string hash)
    {
        var path = _blobs.TryGetBlobPath(hash);
        if (path == null)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        _blobs.MarkUsed(hash);
        await SendFileAsync(context, path);
    }

    private async Task WriteBlobAsync(HttpContext context, string hash)
    {
        var stored = await _blobs.UploadAsync(context.Request.Body, context.Request.ContentLength ?? -1,
            context.RequestAborted);
        if (stored.Hash != hash)
        {
            // The content is kept under its real hash, which is harmless; the client named the wrong one.
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsync($"Content hashes to {stored.Hash}, not {hash}.");
            return;
        }

        context.Response.StatusCode = StatusCodes.Status200OK;
        if (_options.MaxSizeBytes is { } maxSize &&
            Interlocked.Add(ref _storedSinceTrim, stored.Size) > Math.Max(1, maxSize / 100))
            _ = TrimAsync(maxSize);
    }

    private async Task ReadActionResultAsync(HttpContext context, string hash)
    {
        var path = ActionResultPath(hash);
        if (!File.Exists(path))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        try
        {
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
        }
        catch (IOException)
        {
            // Only eviction order depends on this.
        }

        await SendFileAsync(context, path);
    }

    private async Task WriteActionResultAsync(HttpContext context, string hash)
    {
        using var buffer = new MemoryStream();
        var body = context.Request.Body;
        var chunk = new byte[81920];
        int read;
        while ((read = await body.ReadAsync(chunk, context.RequestAborted)) > 0)
        {
            if (buffer.Length + read > _options.MaxActionResultBytes)
            {
                context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
                return;
            }

            buffer.Write(chunk, 0, read);
        }

        Proto.ActionResult result;
        try
        {
            result = Proto.ActionResult.Parser.ParseFrom(buffer.ToArray());
        }
        catch (InvalidProtocolBufferException)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsync("The body is not an ActionResult message.");
            return;
        }

        var missing = result.OutputFiles
            .Select(file => file.Digest)
            .Append(result.StdoutDigest)
            .Append(result.StderrDigest)
            .Where(digest => digest is { SizeBytes: > 0 })
            .FirstOrDefault(digest => !IsHash(digest!.Hash) || _blobs.TryGetBlobPath(digest.Hash) == null);
        if (missing != null)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsync($"Blob {missing.Hash} must be uploaded before the action result.");
            return;
        }

        var path = ActionResultPath(hash);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporaryPath = $"{path}.{Guid.NewGuid():N}.tmp";
        await File.WriteAllBytesAsync(temporaryPath, buffer.ToArray(), context.RequestAborted);
        File.Move(temporaryPath, path, overwrite: true);
        context.Response.StatusCode = StatusCodes.Status200OK;
    }

    private async Task TrimAsync(long maxSize)
    {
        if (!await _trimming.WaitAsync(0))
            return;

        try
        {
            Interlocked.Exchange(ref _storedSinceTrim, 0);
            await _blobs.CleanupAsync((long)(maxSize * 0.9));
            if (_blobs.GetOldestUseTimeUtc() is { } oldest)
            {
                foreach (var entry in new DirectoryInfo(_actionDirectory).EnumerateFiles("*", SearchOption.AllDirectories)
                             .Where(entry => entry.LastWriteTimeUtc < oldest))
                    entry.Delete();
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The next upload retries.
        }
        finally
        {
            _trimming.Release();
        }
    }

    private static async Task SendFileAsync(HttpContext context, string path)
    {
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
            81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        context.Response.StatusCode = StatusCodes.Status200OK;
        context.Response.ContentType = "application/octet-stream";
        context.Response.ContentLength = file.Length;
        if (!HttpMethods.IsHead(context.Request.Method))
            await file.CopyToAsync(context.Response.Body, context.RequestAborted);
    }

    private string ActionResultPath(string hash) => Path.Combine(_actionDirectory, hash[..2], hash);

    private static bool IsHash(string hash)
    {
        try
        {
            LocalContentAddressableStorage.ValidateHash(hash);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
