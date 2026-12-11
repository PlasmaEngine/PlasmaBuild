using System.Net;
using System.Net.Http.Headers;
using System.Text;
using PlasmaBuild.CLI.Commands;
using PlasmaBuild.Core.Implementations;
using PlasmaBuild.Core.Interfaces;
using PlasmaBuild.Distributed.Cache;
using PlasmaBuild.Distributed.RemoteCache;
using PlasmaBuild.Executors.Caching;
using Proto = PlasmaBuild.Distributed.RemoteCache.Protos;

namespace PlasmaBuild.CLI.Tests;

public sealed class RemoteCacheTests : IAsyncLifetime
{
    private const string Token = "secret-token";
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"PlasmaBuildRemoteTests-{Guid.NewGuid():N}");
    private readonly Sha256DigestCalculator _calculator = new();
    private RemoteCacheServer _server = null!;

    public async Task InitializeAsync()
    {
        _server = await RemoteCacheServer.StartAsync(new RemoteCacheServerOptions
        {
            StorageDirectory = Path.Combine(_directory, "server"),
            Port = 0,
            Token = Token
        });
    }

    public async Task DisposeAsync()
    {
        await _server.DisposeAsync();
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public async Task Client_StoresAndReadsBlobsAndActionResults()
    {
        using var client = new HttpRemoteCache(_server.Address, Token);
        var file = Path.Combine(_directory, "output.obj");
        Directory.CreateDirectory(_directory);
        File.WriteAllText(file, "object");
        var key = _calculator.ComputeDigest("action");

        var digest = await client.Blobs.UploadFileAsync(file);
        await client.Actions.StoreAsync(key, new CachedActionResult
        {
            Success = true, StandardOutput = "warning C4100", OutputPaths = ["Intermediate/output.obj"],
            OutputDigests = [digest]
        });
        var restored = Path.Combine(_directory, "restored", "output.obj");
        await client.Blobs.DownloadToFileAsync(digest, restored);
        var result = await client.Actions.GetAsync(key);

        File.ReadAllText(restored).Should().Be("object");
        (await client.Blobs.ContainsAsync(digest)).Should().BeTrue();
        (await client.Blobs.ContainsAsync(_calculator.ComputeDigest("other"))).Should().BeFalse();
        result.Should().NotBeNull();
        result!.Success.Should().BeTrue();
        result.StandardOutput.Should().Be("warning C4100");
        result.OutputPaths.Should().Equal("Intermediate/output.obj");
        result.OutputDigests.Should().Equal(digest);
        (await client.Actions.GetAsync(_calculator.ComputeDigest("missing"))).Should().BeNull();
    }

    [Fact]
    public async Task Server_StoresActionResultsAsBazelProtocolMessages()
    {
        using var client = new HttpRemoteCache(_server.Address, Token);
        var digest = await client.Blobs.UploadAsync(new MemoryStream(Encoding.UTF8.GetBytes("blob")), 4);
        var key = _calculator.ComputeDigest("action");
        await client.Actions.StoreAsync(key, new CachedActionResult
        {
            Success = true, OutputPaths = ["out.o"], OutputDigests = [digest]
        });

        using var http = Raw();
        var message = Proto.ActionResult.Parser.ParseFrom(await http.GetByteArrayAsync($"ac/{key.Hash}"));
        var blob = await http.GetStringAsync($"cas/{digest.Hash}");

        message.OutputFiles.Should().ContainSingle(file => file.Path == "out.o" && file.Digest.Hash == digest.Hash &&
                                                           file.Digest.SizeBytes == 4);
        message.ExitCode.Should().Be(0);
        blob.Should().Be("blob");
    }

    [Fact]
    public async Task Server_WithoutTheToken_RefusesEveryRequest()
    {
        using var anonymous = new HttpRemoteCache(_server.Address);
        using var wrong = new HttpRemoteCache(_server.Address, "wrong");

        await FluentActions.Awaiting(() => anonymous.Actions.GetAsync(_calculator.ComputeDigest("action")))
            .Should().ThrowAsync<HttpRequestException>().Where(exception => exception.StatusCode == HttpStatusCode.Unauthorized);
        await FluentActions.Awaiting(() => wrong.Blobs.UploadAsync(new MemoryStream([1, 2, 3]), 3))
            .Should().ThrowAsync<HttpRequestException>().WithMessage($"*{HttpRemoteCache.TokenEnvironmentVariable}*");
    }

    [Fact]
    public async Task Server_RejectsBlobsWithTheWrongHashAndResultsWithMissingBlobs()
    {
        using var http = Raw();
        var wrongHash = _calculator.ComputeDigest("something else").Hash;
        using var blob = await http.PutAsync($"cas/{wrongHash}", new ByteArrayContent("content"u8.ToArray()));
        using var client = new HttpRemoteCache(_server.Address, Token);

        blob.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        await FluentActions.Awaiting(() => client.Actions.StoreAsync(_calculator.ComputeDigest("action"),
                new CachedActionResult
                {
                    Success = true, OutputPaths = ["out.o"], OutputDigests = [_calculator.ComputeDigest("never uploaded")]
                }))
            .Should().ThrowAsync<HttpRequestException>().Where(exception => exception.StatusCode == HttpStatusCode.BadRequest);
        (await http.GetAsync("cas/..%2F..%2Fescape")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task OutputCache_ResultStoredByOneMachine_IsRestoredInAnotherCheckoutAndKeptLocally()
    {
        var first = new ActionOutputCacheTests.Checkout(Path.Combine(_directory, "first"));
        var second = new ActionOutputCacheTests.Checkout(Path.Combine(_directory, "second"));
        using var remote = new HttpRemoteCache(_server.Address, Token);
        await first.CompileAndStoreAsync(CreateCache(first.Root, "first-machine", remote));
        var secondMachine = CreateCache(second.Root, "second-machine", remote);

        var remoteHit = await secondMachine.LookupAsync(second.CreateCompile());
        second.DeleteOutputs();
        var localHit = await CreateCache(second.Root, "second-machine", remote: null).LookupAsync(second.CreateCompile());

        remoteHit.Result.Should().NotBeNull();
        remoteHit.Result!.WasRemote.Should().BeTrue();
        remoteHit.Result.WasCached.Should().BeTrue();
        secondMachine.Session.RemoteHits.Should().Be(1);
        localHit.Result.Should().NotBeNull("a remote hit is copied into the local cache");
        localHit.Result!.WasRemote.Should().BeFalse();
        File.ReadAllText(second.Object).Should().Contain("#define VALUE 1");
        second.ReadDependencies().Should().BeEquivalentTo([second.Source, second.Header],
            "the restored dependency file names this checkout's files");
    }

    [Fact]
    public async Task OutputCache_ReadOnlyRemote_IsNeverUploadedTo()
    {
        var first = new ActionOutputCacheTests.Checkout(Path.Combine(_directory, "first"));
        var second = new ActionOutputCacheTests.Checkout(Path.Combine(_directory, "second"));
        using var remote = new HttpRemoteCache(_server.Address, Token);
        await first.CompileAndStoreAsync(CreateCache(first.Root, "first-machine", remote, readOnly: true));

        var lookup = await CreateCache(second.Root, "second-machine", remote).LookupAsync(second.CreateCompile());

        lookup.Result.Should().BeNull();
    }

    [Fact]
    public async Task OutputCache_FailingRemote_IsAMissAndIsDroppedAfterRepeatedFailures()
    {
        var checkout = new ActionOutputCacheTests.Checkout(Path.Combine(_directory, "first"));
        using var remote = new HttpRemoteCache(_server.Address, "wrong");
        var warnings = new List<string>();
        var cache = new ActionOutputCache(new ActionOutputCacheOptions
        {
            ProjectRoot = checkout.Root,
            Local = new LocalBuildCache(Path.Combine(_directory, "machine"), _calculator),
            RemoteActions = remote.Actions,
            RemoteBlobs = remote.Blobs,
            Warning = warnings.Add
        });

        await checkout.CompileAndStoreAsync(cache);
        for (var lookup = 0; lookup < 3; lookup++)
        {
            File.WriteAllText(checkout.Source, $"int main() {{ return {lookup}; }}");
            await cache.LookupAsync(checkout.CreateCompile());
        }

        cache.Session.Stores.Should().Be(1, "the local cache still stores the result");
        cache.Session.Errors.Should().Be(3, "the remote is not contacted after three failures in a row");
        warnings.Should().ContainSingle().Which.Should().Contain("not used for the rest of this build");
    }

    [Theory]
    [InlineData(new string[0], null, false)]
    [InlineData(new[] { "--remote-cache", "http://cache:8080/", "--remote-cache-read-only" }, "http://cache:8080/", true)]
    public void BuildOptions_RemoteCacheOptions_AreBound(string[] arguments, string? expected, bool readOnly)
    {
        var options = BuildExecutionOptionsTests.Read(BuildCommand.Create(), arguments);

        options.RemoteCache?.ToString().Should().Be(expected);
        if (expected == null)
            options.RemoteCache.Should().BeNull();
        options.RemoteCacheReadOnly.Should().Be(readOnly);
    }

    [Fact]
    public void ServeOptions_DefaultToLoopbackAndValidateInput()
    {
        CacheCommand.TryCreateServerOptions(8080, _directory, null, "127.0.0.1", "20G", out var options, out _)
            .Should().BeTrue();
        CacheCommand.TryCreateServerOptions(8080, _directory, null, "cache-host", null, out _, out var bindError)
            .Should().BeFalse();
        CacheCommand.TryCreateServerOptions(8080, _directory, null, "0.0.0.0", "lots", out _, out var sizeError)
            .Should().BeFalse();

        options!.Address.Should().Be(IPAddress.Loopback);
        options.MaxSizeBytes.Should().Be(20L * 1024 * 1024 * 1024);
        options.Token.Should().BeNull();
        bindError.Should().Contain("--bind");
        sizeError.Should().Contain("--max-size");
        CacheCommand.Create().Subcommands.Select(command => command.Name).Should().Contain("serve");
    }

    private ActionOutputCache CreateCache(string root, string machine, HttpRemoteCache? remote, bool readOnly = false) =>
        new(new ActionOutputCacheOptions
        {
            ProjectRoot = root,
            Local = new LocalBuildCache(Path.Combine(_directory, machine), _calculator),
            RemoteActions = remote?.Actions,
            RemoteBlobs = remote?.Blobs,
            RemoteReadOnly = readOnly
        });

    private HttpClient Raw() => new()
    {
        BaseAddress = _server.Address,
        DefaultRequestHeaders = { Authorization = new AuthenticationHeaderValue("Bearer", Token) }
    };
}
