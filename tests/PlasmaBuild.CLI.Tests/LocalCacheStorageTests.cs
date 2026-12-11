using System.Text;
using PlasmaBuild.Core.Implementations;
using PlasmaBuild.Core.Interfaces;
using PlasmaBuild.Distributed.CAS;
using PlasmaBuild.Distributed.Cache;

namespace PlasmaBuild.CLI.Tests;

public sealed class LocalCacheStorageTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"PlasmaBuildStorageTests-{Guid.NewGuid():N}");
    private readonly Sha256DigestCalculator _calculator = new();

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public async Task Storage_UploadingTheSameContentTwice_StoresOneBlobAndCountsTheDuplicate()
    {
        var storage = new LocalContentAddressableStorage(Path.Combine(_directory, "cas"), _calculator);
        var file = WriteFile("output.obj", "object");

        var first = await storage.UploadFileAsync(file);
        var second = await storage.UploadAsync(new MemoryStream(Encoding.UTF8.GetBytes("object")), 6);

        second.Should().Be(first);
        first.Should().Be(_calculator.ComputeDigest("object"));
        var statistics = await storage.GetStatisticsAsync();
        statistics.TotalBlobs.Should().Be(1);
        statistics.TotalSizeBytes.Should().Be(6);
        statistics.UploadCount.Should().Be(2);
        statistics.DeduplicatedBytes.Should().Be(6);
        Directory.GetFiles(Path.Combine(_directory, "cas", "tmp")).Should().BeEmpty();
    }

    [Fact]
    public async Task Storage_DownloadToFile_ReplacesTheFileWithAFreshTimestamp()
    {
        var storage = new LocalContentAddressableStorage(Path.Combine(_directory, "cas"), _calculator);
        var digest = await storage.UploadFileAsync(WriteFile("source.obj", "new"));
        var destination = WriteFile("restored.obj", "old");
        File.SetLastWriteTimeUtc(destination, DateTime.UtcNow.AddDays(-1));
        var before = DateTime.UtcNow.AddSeconds(-1);

        await storage.DownloadToFileAsync(digest, destination);

        File.ReadAllText(destination).Should().Be("new");
        File.GetLastWriteTimeUtc(destination).Should().BeOnOrAfter(before);
        Directory.GetFiles(_directory).Should().NotContain(path => path.EndsWith(".tmp", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Storage_Cleanup_EvictsTheLeastRecentlyUsedBlobs()
    {
        var storage = new LocalContentAddressableStorage(Path.Combine(_directory, "cas"), _calculator);
        var old = await storage.UploadFileAsync(WriteFile("old", "0123456789"));
        var used = await storage.UploadFileAsync(WriteFile("used", "abcdefghij"));
        var recent = await storage.UploadFileAsync(WriteFile("recent", "ABCDEFGHIJ"));
        SetUseTime(storage, old, DateTime.UtcNow.AddHours(-3));
        SetUseTime(storage, used, DateTime.UtcNow.AddHours(-2));
        SetUseTime(storage, recent, DateTime.UtcNow.AddHours(-1));
        (await storage.DownloadAsync(used)).Dispose();

        var freed = await storage.CleanupAsync(20);

        freed.Should().Be(10);
        (await storage.ContainsAsync(old)).Should().BeFalse();
        (await storage.ContainsAsync(used)).Should().BeTrue("reading a blob marks it as used");
        (await storage.ContainsAsync(recent)).Should().BeTrue();
    }

    [Theory]
    [InlineData("../../escape")]
    [InlineData("ABCDEF")]
    [InlineData("a")]
    public async Task Storage_HashThatIsNotLowercaseHex_IsRejected(string hash)
    {
        var storage = new LocalContentAddressableStorage(Path.Combine(_directory, "cas"), _calculator);

        await FluentActions.Awaiting(() => storage.ContainsAsync(new ContentDigest(hash, 1)))
            .Should().ThrowAsync<ArgumentException>();
        storage.Invoking(value => value.TryGetBlobPath(hash)).Should().Throw<ArgumentException>();
    }

    [Fact]
    public async Task ActionCache_PersistedEntry_IsReadByANewInstance()
    {
        var key = _calculator.ComputeDigest("action");
        var result = new CachedActionResult
        {
            Success = true,
            ExitCode = 0,
            StandardOutput = "warning",
            OutputPaths = ["Intermediate/Main.obj"],
            OutputDigests = [_calculator.ComputeDigest("object")]
        };
        await new LocalActionCache(Path.Combine(_directory, "ac")).StoreAsync(key, result);

        var cache = new LocalActionCache(Path.Combine(_directory, "ac"));
        var read = await cache.GetAsync(key);
        var missing = await cache.GetAsync(_calculator.ComputeDigest("other"));

        read.Should().BeEquivalentTo(result, options => options.Excluding(entry => entry.CachedAt));
        missing.Should().BeNull();
        var statistics = await cache.GetStatisticsAsync();
        statistics.TotalEntries.Should().Be(1);
        statistics.TotalSizeBytes.Should().BePositive();
        statistics.HitCount.Should().Be(1);
        statistics.MissCount.Should().Be(1);
    }

    [Fact]
    public async Task ActionCache_CorruptEntry_IsAMiss()
    {
        var key = _calculator.ComputeDigest("action");
        var cache = new LocalActionCache(Path.Combine(_directory, "ac"));
        await cache.StoreAsync(key, new CachedActionResult { Success = true, OutputPaths = [], OutputDigests = [] });
        var entry = Directory.GetFiles(Path.Combine(_directory, "ac"), "*.json", SearchOption.AllDirectories).Single();
        File.WriteAllText(entry, "{ not json");

        (await cache.GetAsync(key)).Should().BeNull();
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
