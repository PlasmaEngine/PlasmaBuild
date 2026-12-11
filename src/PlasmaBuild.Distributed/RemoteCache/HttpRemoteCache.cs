// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Google.Protobuf;
using PlasmaBuild.Core.Implementations;
using PlasmaBuild.Core.Interfaces;
using Proto = PlasmaBuild.Distributed.RemoteCache.Protos;

namespace PlasmaBuild.Distributed.RemoteCache;

/// <summary>
/// Client for an HTTP remote cache using the Bazel protocol: action results are protobuf
/// <c>ActionResult</c> messages at <c>/ac/&lt;sha256&gt;</c> and blobs are raw bytes at <c>/cas/&lt;sha256&gt;</c>,
/// read with GET and written with PUT. Works with <c>plasmabuild cache serve</c> and with Bazel caches such as
/// bazel-remote. Requests carry a bearer token when one is given, or basic credentials from the URL.
/// </summary>
public sealed class HttpRemoteCache : IDisposable
{
    /// <summary>
    /// Environment variable holding the token for <c>--remote-cache</c> and <c>cache serve</c>.
    /// </summary>
    public const string TokenEnvironmentVariable = "PLASMABUILD_CACHE_TOKEN";

    private readonly HttpClient _client;
    private readonly IDigestCalculator _calculator;

    public HttpRemoteCache(
        Uri address,
        string? token = null,
        IDigestCalculator? digestCalculator = null,
        HttpMessageHandler? handler = null)
    {
        if (address.Scheme != Uri.UriSchemeHttp && address.Scheme != Uri.UriSchemeHttps)
            throw new ArgumentException($"Remote cache address '{address}' must be an http or https URL.", nameof(address));

        _calculator = digestCalculator ?? new Sha256DigestCalculator();
        _client = handler == null
            ? new HttpClient(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(10) })
            : new HttpClient(handler, disposeHandler: false);
        _client.Timeout = TimeSpan.FromMinutes(10);
        var builder = new UriBuilder(address) { UserName = string.Empty, Password = string.Empty };
        if (!builder.Path.EndsWith('/'))
            builder.Path += "/";
        _client.BaseAddress = builder.Uri;
        if (!string.IsNullOrEmpty(token))
        {
            _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
        else if (!string.IsNullOrEmpty(address.UserInfo))
        {
            _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic",
                Convert.ToBase64String(Encoding.UTF8.GetBytes(Uri.UnescapeDataString(address.UserInfo))));
        }

        Actions = new ActionStore(this);
        Blobs = new BlobStore(this);
    }

    /// <summary>
    /// Address requests are sent to, without credentials.
    /// </summary>
    public Uri Address => _client.BaseAddress!;

    /// <summary>
    /// Action results under <c>/ac/</c>.
    /// </summary>
    public IActionCache Actions { get; }

    /// <summary>
    /// Blobs under <c>/cas/</c>.
    /// </summary>
    public IContentAddressableStorage Blobs { get; }

    public void Dispose() => _client.Dispose();

    private async Task<HttpResponseMessage> SendAsync(
        HttpMethod method,
        string path,
        HttpContent? content,
        HttpCompletionOption completion,
        CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, path) { Content = content };
        var response = await _client.SendAsync(request, completion, ct);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            response.Dispose();
            throw new HttpRequestException(
                $"The remote cache at {Address} refused the credentials ({(int)response.StatusCode}). " +
                $"Set {TokenEnvironmentVariable} to its token.", null, response.StatusCode);
        }

        return response;
    }

    private static void EnsureSuccess(HttpResponseMessage response, string what)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException(
                $"The remote cache failed to {what}: {(int)response.StatusCode} {response.ReasonPhrase}",
                null,
                response.StatusCode);
        }
    }

    private static string BlobPath(ContentDigest digest) => $"cas/{digest.Hash}";

    private static Proto.Digest ToProto(ContentDigest digest) => new() { Hash = digest.Hash, SizeBytes = digest.Size };

    private static ContentDigest FromProto(Proto.Digest digest) => new(digest.Hash, digest.SizeBytes);

    /// <summary>
    /// Action results stored as Bazel <c>ActionResult</c> messages.
    /// </summary>
    private sealed class ActionStore(HttpRemoteCache owner) : IActionCache
    {
        private long _hits;
        private long _misses;

        public async Task<CachedActionResult?> GetAsync(ContentDigest actionDigest, CancellationToken ct = default)
        {
            using var response = await owner.SendAsync(HttpMethod.Get, $"ac/{actionDigest.Hash}", null,
                HttpCompletionOption.ResponseContentRead, ct);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                Interlocked.Increment(ref _misses);
                return null;
            }

            EnsureSuccess(response, "read an action result");
            var message = Proto.ActionResult.Parser.ParseFrom(await response.Content.ReadAsByteArrayAsync(ct));
            Interlocked.Increment(ref _hits);
            return new CachedActionResult
            {
                Success = message.ExitCode == 0,
                ExitCode = message.ExitCode,
                StandardOutput = await ReadTextAsync(message.StdoutRaw, message.StdoutDigest, ct),
                StandardError = await ReadTextAsync(message.StderrRaw, message.StderrDigest, ct),
                OutputPaths = message.OutputFiles.Select(file => file.Path).ToList(),
                OutputDigests = message.OutputFiles.Select(file => FromProto(file.Digest ?? new Proto.Digest())).ToList()
            };
        }

        public async Task StoreAsync(ContentDigest actionDigest, CachedActionResult result, CancellationToken ct = default)
        {
            var message = new Proto.ActionResult
            {
                ExitCode = result.ExitCode,
                StdoutRaw = ByteString.CopyFromUtf8(result.StandardOutput),
                StderrRaw = ByteString.CopyFromUtf8(result.StandardError)
            };
            for (var index = 0; index < result.OutputPaths.Count; index++)
            {
                message.OutputFiles.Add(new Proto.OutputFile
                {
                    Path = result.OutputPaths[index],
                    Digest = ToProto(result.OutputDigests[index])
                });
            }

            using var content = new ByteArrayContent(message.ToByteArray());
            content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            using var response = await owner.SendAsync(HttpMethod.Put, $"ac/{actionDigest.Hash}", content,
                HttpCompletionOption.ResponseContentRead, ct);
            EnsureSuccess(response, "store an action result");
        }

        public async Task<bool> ContainsAsync(ContentDigest actionDigest, CancellationToken ct = default)
        {
            using var response = await owner.SendAsync(HttpMethod.Head, $"ac/{actionDigest.Hash}", null,
                HttpCompletionOption.ResponseHeadersRead, ct);
            if (response.StatusCode == HttpStatusCode.NotFound)
                return false;
            EnsureSuccess(response, "check an action result");
            return true;
        }

        public Task RemoveAsync(ContentDigest actionDigest, CancellationToken ct = default) =>
            throw new NotSupportedException("A remote cache cannot remove entries over HTTP.");

        public Task ClearAsync(CancellationToken ct = default) =>
            throw new NotSupportedException("A remote cache cannot be cleared over HTTP.");

        public Task<CacheStatistics> GetStatisticsAsync(CancellationToken ct = default) =>
            Task.FromResult(new CacheStatistics
            {
                HitCount = Interlocked.Read(ref _hits),
                MissCount = Interlocked.Read(ref _misses)
            });

        private async Task<string> ReadTextAsync(ByteString raw, Proto.Digest? digest, CancellationToken ct)
        {
            if (!raw.IsEmpty || digest == null || digest.SizeBytes == 0)
                return raw.ToStringUtf8();

            await using var stream = await owner.Blobs.DownloadAsync(FromProto(digest), ct);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            return await reader.ReadToEndAsync(ct);
        }
    }

    /// <summary>
    /// Blobs addressed by their SHA-256. Downloads are verified against the digest before use.
    /// </summary>
    private sealed class BlobStore(HttpRemoteCache owner) : IContentAddressableStorage
    {
        private long _uploads;
        private long _downloads;
        private long _deduplicatedBytes;

        public async Task<bool> ContainsAsync(ContentDigest digest, CancellationToken ct = default)
        {
            using var response = await owner.SendAsync(HttpMethod.Head, BlobPath(digest), null,
                HttpCompletionOption.ResponseHeadersRead, ct);
            if (response.StatusCode == HttpStatusCode.NotFound)
                return false;
            EnsureSuccess(response, "check a blob");
            return response.Content.Headers.ContentLength is not { } length || length == digest.Size;
        }

        public async Task<IReadOnlyList<ContentDigest>> FindMissingAsync(
            IEnumerable<ContentDigest> digests,
            CancellationToken ct = default)
        {
            var missing = new List<ContentDigest>();
            foreach (var digest in digests)
            {
                if (!await ContainsAsync(digest, ct))
                    missing.Add(digest);
            }

            return missing;
        }

        public async Task<ContentDigest> UploadAsync(Stream content, long size, CancellationToken ct = default)
        {
            var temporaryPath = Path.Combine(Path.GetTempPath(), $"plasmabuild-upload-{Guid.NewGuid():N}");
            try
            {
                await using (var file = File.Create(temporaryPath))
                {
                    await content.CopyToAsync(file, ct);
                }

                return await UploadFileAsync(temporaryPath, ct);
            }
            finally
            {
                File.Delete(temporaryPath);
            }
        }

        public async Task<ContentDigest> UploadFileAsync(string filePath, CancellationToken ct = default)
        {
            var digest = await owner._calculator.ComputeFileDigestAsync(filePath, ct);
            if (await ContainsAsync(digest, ct))
            {
                Interlocked.Add(ref _deduplicatedBytes, digest.Size);
                return digest;
            }

            await using var file = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read,
                81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
            if (file.Length != digest.Size)
                throw new IOException($"{filePath} changed while it was uploaded.");

            using var content = new StreamContent(file);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            content.Headers.ContentLength = digest.Size;
            using var response = await owner.SendAsync(HttpMethod.Put, BlobPath(digest), content,
                HttpCompletionOption.ResponseContentRead, ct);
            EnsureSuccess(response, "store a blob");
            Interlocked.Increment(ref _uploads);
            return digest;
        }

        /// <summary>
        /// Downloads and verifies the blob into a temporary file, returned as a stream that deletes it on close.
        /// </summary>
        public async Task<Stream> DownloadAsync(ContentDigest digest, CancellationToken ct = default)
        {
            var temporaryPath = Path.Combine(Path.GetTempPath(), $"plasmabuild-download-{Guid.NewGuid():N}");
            await DownloadVerifiedAsync(digest, temporaryPath, ct);
            return new FileStream(temporaryPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
                81920, FileOptions.DeleteOnClose | FileOptions.SequentialScan);
        }

        public async Task DownloadToFileAsync(ContentDigest digest, string filePath, CancellationToken ct = default)
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(filePath))!;
            Directory.CreateDirectory(directory);
            var temporaryPath = Path.Combine(directory, $".{Path.GetFileName(filePath)}.{Guid.NewGuid():N}.tmp");
            try
            {
                await DownloadVerifiedAsync(digest, temporaryPath, ct);
                File.SetLastWriteTimeUtc(temporaryPath, DateTime.UtcNow);
                File.Move(temporaryPath, filePath, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporaryPath))
                    File.Delete(temporaryPath);
            }
        }

        public async Task<IReadOnlyList<ContentDigest>> BatchUploadAsync(
            IEnumerable<(Stream Content, long Size)> blobs,
            CancellationToken ct = default)
        {
            var digests = new List<ContentDigest>();
            foreach (var (content, size) in blobs)
                digests.Add(await UploadAsync(content, size, ct));

            return digests;
        }

        public Task<StorageStatistics> GetStatisticsAsync(CancellationToken ct = default) =>
            Task.FromResult(new StorageStatistics
            {
                UploadCount = Interlocked.Read(ref _uploads),
                DownloadCount = Interlocked.Read(ref _downloads),
                DeduplicatedBytes = Interlocked.Read(ref _deduplicatedBytes)
            });

        private async Task DownloadVerifiedAsync(ContentDigest digest, string path, CancellationToken ct)
        {
            using (var response = await owner.SendAsync(HttpMethod.Get, BlobPath(digest), null,
                       HttpCompletionOption.ResponseHeadersRead, ct))
            {
                if (response.StatusCode == HttpStatusCode.NotFound)
                    throw new FileNotFoundException($"Blob not found in the remote cache: {digest}");
                EnsureSuccess(response, "read a blob");
                await using var source = await response.Content.ReadAsStreamAsync(ct);
                await using var destination = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None,
                    81920, FileOptions.Asynchronous);
                await source.CopyToAsync(destination, ct);
            }

            var actual = await owner._calculator.ComputeFileDigestAsync(path, ct);
            if (actual != digest)
            {
                File.Delete(path);
                throw new IOException($"The remote cache returned the wrong content for blob {digest}.");
            }

            Interlocked.Increment(ref _downloads);
        }
    }
}
