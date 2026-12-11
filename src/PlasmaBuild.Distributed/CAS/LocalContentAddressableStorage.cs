// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Interfaces;

namespace PlasmaBuild.Distributed.CAS;

/// <summary>
/// Local file-based content-addressable storage. Blobs are written to a temporary file, hashed and then moved into
/// place, so a blob is never visible partially written and concurrent writers of the same content cannot corrupt it.
/// A blob's last write time records when it was last stored or read, which drives least-recently-used eviction.
/// </summary>
public sealed class LocalContentAddressableStorage : IContentAddressableStorage
{
    private const string TemporaryDirectoryName = "tmp";
    private static readonly TimeSpan AbandonedTemporaryFileAge = TimeSpan.FromHours(1);

    private readonly string _storageDirectory;
    private readonly string _temporaryDirectory;
    private readonly IDigestCalculator _digestCalculator;
    private long _uploadCount;
    private long _downloadCount;
    private long _deduplicatedBytes;

    public LocalContentAddressableStorage(string storageDirectory, IDigestCalculator digestCalculator)
    {
        _storageDirectory = Path.GetFullPath(storageDirectory);
        _temporaryDirectory = Path.Combine(_storageDirectory, TemporaryDirectoryName);
        _digestCalculator = digestCalculator;
        Directory.CreateDirectory(_storageDirectory);
    }

    /// <summary>
    /// Directory holding the blobs.
    /// </summary>
    public string StorageDirectory => _storageDirectory;

    public Task<bool> ContainsAsync(ContentDigest digest, CancellationToken ct = default)
    {
        var blob = new FileInfo(GetBlobPath(digest));
        return Task.FromResult(blob.Exists && blob.Length == digest.Size);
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
        var temporaryPath = CreateTemporaryPath();
        try
        {
            await using (var file = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write,
                             FileShare.None, 81920, FileOptions.Asynchronous))
            {
                await content.CopyToAsync(file, ct);
            }

            return await CommitAsync(temporaryPath, ct);
        }
        finally
        {
            TryDelete(temporaryPath);
        }
    }

    public async Task<ContentDigest> UploadFileAsync(string filePath, CancellationToken ct = default)
    {
        // Hash a private copy so a file changing during the upload cannot be stored under the wrong digest.
        var temporaryPath = CreateTemporaryPath();
        try
        {
            File.Copy(filePath, temporaryPath);
            return await CommitAsync(temporaryPath, ct);
        }
        finally
        {
            TryDelete(temporaryPath);
        }
    }

    public Task<Stream> DownloadAsync(ContentDigest digest, CancellationToken ct = default)
    {
        var path = GetBlobPath(digest);
        Stream stream;
        try
        {
            stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
                81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new FileNotFoundException($"Blob not found: {digest}", path, exception);
        }

        Touch(path);
        Interlocked.Increment(ref _downloadCount);
        return Task.FromResult(stream);
    }

    /// <summary>
    /// Writes a blob to <paramref name="filePath"/>, replacing any existing file in one step. The file gets the
    /// current time as its last write time, like a file the tool just produced.
    /// </summary>
    public async Task DownloadToFileAsync(ContentDigest digest, string filePath, CancellationToken ct = default)
    {
        var blobPath = GetBlobPath(digest);
        if (!File.Exists(blobPath))
            throw new FileNotFoundException($"Blob not found: {digest}", blobPath);

        var directory = Path.GetDirectoryName(Path.GetFullPath(filePath))!;
        Directory.CreateDirectory(directory);
        var temporaryPath = Path.Combine(directory, $".{Path.GetFileName(filePath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var source = await DownloadAsync(digest, ct))
            await using (var destination = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write,
                             FileShare.None, 81920, FileOptions.Asynchronous))
            {
                await source.CopyToAsync(destination, ct);
            }

            if (new FileInfo(temporaryPath).Length != digest.Size)
                throw new IOException($"Blob {digest} has the wrong size.");
            File.SetLastWriteTimeUtc(temporaryPath, DateTime.UtcNow);
            File.Move(temporaryPath, filePath, overwrite: true);
        }
        finally
        {
            TryDelete(temporaryPath);
        }
    }

    public async Task<IReadOnlyList<ContentDigest>> BatchUploadAsync(
        IEnumerable<(Stream Content, long Size)> blobs,
        CancellationToken ct = default)
    {
        var results = new List<ContentDigest>();
        foreach (var (content, size) in blobs)
            results.Add(await UploadAsync(content, size, ct));

        return results;
    }

    public Task<StorageStatistics> GetStatisticsAsync(CancellationToken ct = default)
    {
        long totalSize = 0;
        long totalBlobs = 0;
        foreach (var blob in EnumerateBlobs())
        {
            totalBlobs++;
            totalSize += blob.Length;
        }

        return Task.FromResult(new StorageStatistics
        {
            TotalBlobs = totalBlobs,
            TotalSizeBytes = totalSize,
            UploadCount = Interlocked.Read(ref _uploadCount),
            DownloadCount = Interlocked.Read(ref _downloadCount),
            DeduplicatedBytes = Interlocked.Read(ref _deduplicatedBytes)
        });
    }

    /// <summary>
    /// Path of the blob with <paramref name="hash"/> when it is stored, otherwise null.
    /// </summary>
    public string? TryGetBlobPath(string hash)
    {
        var path = GetBlobPath(hash);
        return File.Exists(path) ? path : null;
    }

    /// <summary>
    /// Records that a stored blob was used, so eviction keeps it longer.
    /// </summary>
    public void MarkUsed(string hash) => Touch(GetBlobPath(hash));

    /// <summary>
    /// Deletes the least recently used blobs until the storage holds at most <paramref name="maxSizeBytes"/>.
    /// </summary>
    /// <returns>The number of bytes freed.</returns>
    public Task<long> CleanupAsync(long maxSizeBytes, CancellationToken ct = default)
    {
        DeleteAbandonedTemporaryFiles();
        var blobs = EnumerateBlobs().ToList();
        var currentSize = blobs.Sum(blob => blob.Length);
        long freedBytes = 0;
        foreach (var blob in blobs.OrderBy(blob => blob.LastWriteTimeUtc))
        {
            if (currentSize <= maxSizeBytes)
                break;

            ct.ThrowIfCancellationRequested();
            try
            {
                var size = blob.Length;
                blob.Delete();
                freedBytes += size;
                currentSize -= size;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // A blob being read right now is kept; the next cleanup retries.
            }
        }

        return Task.FromResult(freedBytes);
    }

    /// <summary>
    /// Last use time of the least recently used blob still stored, or null when the storage is empty.
    /// </summary>
    public DateTime? GetOldestUseTimeUtc() =>
        EnumerateBlobs().Select(blob => (DateTime?)blob.LastWriteTimeUtc).Min();

    /// <summary>
    /// Deletes every blob.
    /// </summary>
    public Task ClearAsync(CancellationToken ct = default)
    {
        foreach (var directory in Directory.EnumerateDirectories(_storageDirectory))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Files in use by another build are left for a later clear.
            }
        }

        return Task.CompletedTask;
    }

    private async Task<ContentDigest> CommitAsync(string temporaryPath, CancellationToken ct)
    {
        var digest = await _digestCalculator.ComputeFileDigestAsync(temporaryPath, ct);
        var blobPath = GetBlobPath(digest);
        Interlocked.Increment(ref _uploadCount);
        if (File.Exists(blobPath))
        {
            Touch(blobPath);
            Interlocked.Add(ref _deduplicatedBytes, digest.Size);
            return digest;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(blobPath)!);
        try
        {
            File.Move(temporaryPath, blobPath, overwrite: false);
        }
        catch (IOException) when (File.Exists(blobPath))
        {
            // Another writer stored the same content first.
            Interlocked.Add(ref _deduplicatedBytes, digest.Size);
        }

        return digest;
    }

    private IEnumerable<FileInfo> EnumerateBlobs()
    {
        if (!Directory.Exists(_storageDirectory))
            return [];

        return new DirectoryInfo(_storageDirectory)
            .EnumerateDirectories()
            .Where(directory => directory.Name != TemporaryDirectoryName)
            .SelectMany(directory =>
            {
                try
                {
                    return directory.EnumerateFiles().ToList();
                }
                catch (DirectoryNotFoundException)
                {
                    return [];
                }
            });
    }

    private string CreateTemporaryPath()
    {
        Directory.CreateDirectory(_temporaryDirectory);
        return Path.Combine(_temporaryDirectory, Guid.NewGuid().ToString("N"));
    }

    private void DeleteAbandonedTemporaryFiles()
    {
        if (!Directory.Exists(_temporaryDirectory))
            return;

        var cutoff = DateTime.UtcNow - AbandonedTemporaryFileAge;
        foreach (var file in new DirectoryInfo(_temporaryDirectory).EnumerateFiles())
        {
            if (file.LastWriteTimeUtc < cutoff)
                TryDelete(file.FullName);
        }
    }

    private string GetBlobPath(ContentDigest digest) => GetBlobPath(digest.Hash);

    private string GetBlobPath(string hash)
    {
        ValidateHash(hash);
        // The first two characters name a subdirectory so no directory holds too many files.
        return Path.Combine(_storageDirectory, hash[..2], hash);
    }

    /// <summary>
    /// Rejects anything but a lowercase hexadecimal hash, so a digest received over the network cannot name a path
    /// outside the storage directory.
    /// </summary>
    internal static void ValidateHash(string hash)
    {
        if (hash is not { Length: >= 2 and <= 128 } || !hash.All(character => char.IsAsciiHexDigitLower(character) ||
                char.IsAsciiDigit(character)))
            throw new ArgumentException($"Invalid content hash '{hash}'.", nameof(hash));
    }

    private static void Touch(string path)
    {
        try
        {
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Only eviction order depends on this.
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A leftover temporary file is removed by a later cleanup.
        }
    }
}
