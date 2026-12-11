// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Collections.Concurrent;
using System.Text;
using PlasmaBuild.Core.Interfaces;

namespace PlasmaBuild.Executors.Caching;

/// <summary>
/// Content digests of files, remembered while a file keeps its size and last write time, so a header shared by
/// many translation units is hashed once per build.
/// </summary>
internal sealed class FileDigestCache(IDigestCalculator calculator)
{
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    private readonly ConcurrentDictionary<string, Entry> _digests = new(PathComparer);
    private readonly ConcurrentDictionary<string, Entry> _textDigests = new(PathComparer);

    /// <summary>
    /// Digest of the file's bytes, or null when it does not exist.
    /// </summary>
    public ContentDigest? TryGetDigest(string path) => TryGet(_digests, path, stream => calculator.ComputeDigest(stream));

    /// <summary>
    /// Digest of the file's text after <paramref name="normalize"/>, or null when it does not exist. Used for
    /// response files, whose text names paths under the project root.
    /// </summary>
    public ContentDigest? TryGetTextDigest(string path, Func<string, string> normalize) =>
        TryGet(_textDigests, path, stream =>
        {
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return calculator.ComputeDigest(normalize(reader.ReadToEnd()));
        });

    private static ContentDigest? TryGet(
        ConcurrentDictionary<string, Entry> entries,
        string path,
        Func<Stream, ContentDigest> compute)
    {
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists)
                return null;

            if (entries.TryGetValue(file.FullName, out var known) &&
                known.Length == file.Length && known.LastWriteTimeUtc == file.LastWriteTimeUtc)
                return known.Digest;

            ContentDigest digest;
            using (var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read,
                       FileShare.ReadWrite | FileShare.Delete, 81920, FileOptions.SequentialScan))
            {
                digest = compute(stream);
            }

            entries[file.FullName] = new Entry(file.Length, file.LastWriteTimeUtc, digest);
            return digest;
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException or
                                              UnauthorizedAccessException)
        {
            return null;
        }
    }

    private sealed record Entry(long Length, DateTime LastWriteTimeUtc, ContentDigest Digest);
}
