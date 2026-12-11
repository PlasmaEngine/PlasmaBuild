using PlasmaBuild.CLI.Commands;
using PlasmaBuild.Core.Implementations;
using PlasmaBuild.Core.Interfaces;
using PlasmaBuild.Distributed.CAS;
using PlasmaBuild.Distributed.Cache;

namespace PlasmaBuild.CLI.Tests;

public sealed class LocalBuildCacheTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"PlasmaBuildStoreTests-{Guid.NewGuid():N}");
    private readonly Sha256DigestCalculator _calculator = new();

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public void RecordActivity_AddsToTheLifetimeCounters()
    {
        var cache = new LocalBuildCache(_directory, _calculator);

        cache.RecordActivity(new CacheActivity { LocalHits = 2, Misses = 1, StoredBytes = 10 });
        new LocalBuildCache(_directory, _calculator).RecordActivity(new CacheActivity { RemoteHits = 1, Misses = 1 });

        cache.ReadActivity().Should().BeEquivalentTo(new CacheActivity
        {
            LocalHits = 2, RemoteHits = 1, Misses = 2, StoredBytes = 10
        });
        cache.ReadActivity().HitRate.Should().Be(0.6);
    }

    [Fact]
    public async Task Trim_OverTheLimit_EvictsBlobsAndTheResultsNotUsedSinceTheOldestKeptBlob()
    {
        var cache = new LocalBuildCache(_directory, _calculator, maxSizeBytes: 15);
        var oldBlob = await cache.Blobs.UploadFileAsync(WriteFile("old", "0123456789"));
        var newBlob = await cache.Blobs.UploadFileAsync(WriteFile("new", "abcdefghij"));
        SetUseTime(cache.Blobs, oldBlob, DateTime.UtcNow.AddHours(-2));
        var oldKey = _calculator.ComputeDigest("old action");
        await cache.Actions.StoreAsync(oldKey, new CachedActionResult
        {
            Success = true, OutputPaths = ["old"], OutputDigests = [oldBlob]
        });
        var entry = Directory.GetFiles(Path.Combine(_directory, "ac"), "*.json", SearchOption.AllDirectories).Single();
        File.SetLastWriteTimeUtc(entry, DateTime.UtcNow.AddHours(-2));

        var freed = await cache.TrimAsync();

        freed.Should().Be(10);
        (await cache.Blobs.ContainsAsync(newBlob)).Should().BeTrue();
        (await cache.Actions.ContainsAsync(oldKey)).Should().BeFalse();
    }

    [Theory]
    [InlineData("1048576", 1048576L)]
    [InlineData("20G", 20L * 1024 * 1024 * 1024)]
    [InlineData("512MB", 512L * 1024 * 1024)]
    [InlineData("1.5KiB", 1536L)]
    public void TryParseSize_AcceptsBytesAndBinarySuffixes(string text, long expected)
    {
        LocalBuildCache.TryParseSize(text, out var bytes).Should().BeTrue();
        bytes.Should().Be(expected);
    }

    [Theory]
    [InlineData("")]
    [InlineData("-1G")]
    [InlineData("lots")]
    public void TryParseSize_RejectsAnythingElse(string text)
    {
        LocalBuildCache.TryParseSize(text, out _).Should().BeFalse();
    }

    [Fact]
    public async Task CacheCommand_ReportsAndClearsTheCache()
    {
        var cache = CacheCommand.Open(_directory);
        var blob = await cache.Blobs.UploadFileAsync(WriteFile("output", "0123456789"));
        await cache.Actions.StoreAsync(_calculator.ComputeDigest("action"), new CachedActionResult
        {
            Success = true, OutputPaths = ["output"], OutputDigests = [blob]
        });
        cache.RecordActivity(new CacheActivity { LocalHits = 3, Misses = 1 });

        var report = await CacheCommand.ReadReportAsync(cache);
        await cache.ClearAsync();
        var cleared = await CacheCommand.ReadReportAsync(CacheCommand.Open(_directory));

        report.Entries.Should().Be(1);
        report.Blobs.Should().Be(1);
        report.SizeBytes.Should().BeGreaterThan(10);
        CacheCommand.Format(report).Should().Contain("Hit rate:       75.0%").And.Contain(_directory);
        cleared.Should().BeEquivalentTo(new { Entries = 0, Blobs = 0, SizeBytes = 0, Activity = new CacheActivity() });
    }

    [Fact]
    public void CacheCommand_RegistersStatsAndClear()
    {
        CacheCommand.Create().Subcommands.Select(command => command.Name).Should().Contain(["stats", "clear"]);
    }

    private string WriteFile(string name, string content)
    {
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, name);
        File.WriteAllText(path, content);
        return path;
    }

    private static void SetUseTime(LocalContentAddressableStorage storage, ContentDigest digest, DateTime time) =>
        File.SetLastWriteTimeUtc(storage.TryGetBlobPath(digest.Hash)!, time);
}
