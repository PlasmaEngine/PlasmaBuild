// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Text.Json;

namespace PlasmaBuild.Executors.Caching;

/// <summary>
/// Header sets seen for one compile action key. A compile's headers are only known after it ran, so the action
/// key selects this manifest; a lookup checks each recorded header set against the local files and uses the result
/// stored for the first set that matches.
/// </summary>
internal sealed class DependencyManifest
{
    /// <summary>
    /// Header sets kept per action key, most recent first.
    /// </summary>
    public const int MaxEntries = 8;

    private const int FormatVersion = 1;

    public int Version { get; init; } = FormatVersion;

    public List<Entry> Entries { get; init; } = [];

    /// <summary>
    /// A file the compiler read, by cache path key and content digest.
    /// </summary>
    public sealed record Dependency(string Path, string Hash, long Size);

    /// <summary>
    /// One header set. Its result is stored under <see cref="ActionCacheKey.DependencyKey"/>.
    /// </summary>
    public sealed record Entry(List<Dependency> Dependencies)
    {
        internal string Signature => string.Join('\n', Dependencies
            .Select(dependency => $"{dependency.Path}|{dependency.Hash}|{dependency.Size}")
            .Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// This manifest with <paramref name="entry"/> first, replacing an entry for the same result.
    /// </summary>
    public DependencyManifest With(Entry entry) => new()
    {
        Entries = Entries
            .Where(existing => existing.Signature != entry.Signature)
            .Prepend(entry)
            .Take(MaxEntries)
            .ToList()
    };

    public byte[] Serialize() => JsonSerializer.SerializeToUtf8Bytes(this);

    /// <summary>
    /// Reads a manifest, or returns null when the content is not a manifest this version understands.
    /// </summary>
    public static DependencyManifest? TryDeserialize(Stream content)
    {
        try
        {
            var manifest = JsonSerializer.Deserialize<DependencyManifest>(content);
            return manifest is { Version: FormatVersion, Entries: not null } &&
                   manifest.Entries.All(entry => entry is { Dependencies: not null })
                ? manifest
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
