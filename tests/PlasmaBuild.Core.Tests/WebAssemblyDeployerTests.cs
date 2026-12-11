// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.IO.Compression;
using System.Net;
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Platforms;
using PlasmaBuild.Core.Rules;
using PlasmaBuild.Platforms.WebAssembly;

namespace PlasmaBuild.Core.Tests;

/// <summary>
/// <c>run</c> and <c>deploy</c> for WebAssembly: the loopback dev server, Node.js and copying a build to a folder.
/// </summary>
public sealed class WebAssemblyDeployerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"PlasmaBuildWasmDeploy-{Guid.NewGuid():N}");
    private readonly List<string> _output = [];
    private readonly List<string> _errors = [];
    private readonly List<Uri> _opened = [];

    private string OutputDirectory => Path.Combine(_root, "Binaries", "WebAssembly_Development");

    public WebAssemblyDeployerTests()
    {
        Directory.CreateDirectory(OutputDirectory);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public async Task Deploy_WithoutOutput_ReportsPB3010()
    {
        WriteBuild();

        var exitCode = await CreateDeployer().DeployAsync(CreateRequest());

        exitCode.Should().Be(1);
        _errors.Should().ContainSingle().Which.Should().Contain("PB3010");
    }

    [Fact]
    public async Task Deploy_BeforeBuilding_ReportsPB3013()
    {
        var exitCode = await CreateDeployer().DeployAsync(CreateRequest(destination: Path.Combine(_root, "site")));

        exitCode.Should().Be(1);
        _errors.Should().ContainSingle().Which.Should().Contain("PB3013");
    }

    [Fact]
    public async Task Deploy_CopiesTheProgramWithBrotliCopiesAndServerConfiguration()
    {
        WriteBuild();
        File.WriteAllText(Path.Combine(OutputDirectory, "Other.js"), "other program");
        var site = Path.Combine(_root, "site");

        var exitCode = await CreateDeployer().DeployAsync(CreateRequest(destination: site));

        exitCode.Should().Be(0);
        Directory.GetFiles(site).Select(Path.GetFileName).Should().BeEquivalentTo(
            "Game.html", "Game.html.br", "Game.js", "Game.js.br", "Game.wasm", "Game.wasm.br", "Game.wasm.map",
            "_headers", "nginx.conf.example");
        Decompress(Path.Combine(site, "Game.js.br")).Should().Be(File.ReadAllText(Path.Combine(OutputDirectory, "Game.js")));
        File.ReadAllText(Path.Combine(site, "_headers")).Should()
            .Contain("Cross-Origin-Opener-Policy: same-origin").And.Contain("Cross-Origin-Embedder-Policy: require-corp");
    }

    [Fact]
    public async Task Run_UnknownDevice_ReportsPB3014()
    {
        WriteBuild();

        var exitCode = await CreateDeployer().RunAsync(CreateRequest(device: "phone"));

        exitCode.Should().Be(1);
        _errors.Should().ContainSingle().Which.Should().Contain("PB3014");
    }

    [Fact]
    public async Task Run_OnNodeWithoutNode_ReportsPB3015()
    {
        WriteBuild();

        var exitCode = await CreateDeployer().RunAsync(CreateRequest(device: "node"));

        exitCode.Should().Be(1);
        _errors.Should().ContainSingle().Which.Should().Contain("PB3015");
    }

    [Fact]
    public async Task Run_ShippingOnNode_ReportsPB3016()
    {
        WriteBuild();

        var exitCode = await CreateDeployer().RunAsync(CreateRequest(device: "node", configuration: BuildConfiguration.Shipping));

        exitCode.Should().Be(1);
        _errors.Should().ContainSingle().Which.Should().Contain("PB3016");
    }

    [Fact]
    public async Task Run_InTheBrowser_ServesWithCrossOriginIsolationAndOpensThePage()
    {
        WriteBuild();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var served = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
        var deployer = CreateDeployer(served: url => served.TrySetResult(url));

        var run = deployer.RunAsync(CreateRequest(arguments: ["first", "second arg"]), cancellation.Token);
        var url = await served.Task.WaitAsync(cancellation.Token);

        url.AbsolutePath.Should().Be("/Game.html");
        url.Query.Should().Be("?arg=first&arg=second%20arg");
        _opened.Should().Equal(url);

        using var client = new HttpClient();
        using var wasm = await client.GetAsync(new Uri(url, "Game.wasm"), cancellation.Token);
        wasm.StatusCode.Should().Be(HttpStatusCode.OK);
        wasm.Content.Headers.ContentType!.MediaType.Should().Be("application/wasm");
        wasm.Headers.GetValues("Cross-Origin-Opener-Policy").Should().Equal("same-origin");
        wasm.Headers.GetValues("Cross-Origin-Embedder-Policy").Should().Equal("require-corp");
        (await wasm.Content.ReadAsByteArrayAsync(cancellation.Token)).Should().Equal(0, 0x61, 0x73, 0x6d);

        using var missing = await client.GetAsync(new Uri(url, "Missing.js"), cancellation.Token);
        missing.StatusCode.Should().Be(HttpStatusCode.NotFound);

        await cancellation.CancelAsync();
        (await run).Should().Be(0);
    }

    [Fact]
    public async Task DevServer_RefusesPathsOutsideItsFolder()
    {
        File.WriteAllText(Path.Combine(_root, "secret.txt"), "secret");
        await using var server = WebAssemblyDevServer.Start(OutputDirectory);
        using var client = new HttpClient();

        using var response = await client.GetAsync(new Uri(server.BaseAddress, "..%2F..%2Fsecret.txt"));

        response.StatusCode.Should().NotBe(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("Game.wasm", "application/wasm")]
    [InlineData("Game.js", "text/javascript")]
    [InlineData("Game.html", "text/html")]
    [InlineData("Game.data", "application/octet-stream")]
    public void DevServer_ContentTypes(string file, string expected)
    {
        WebAssemblyDevServer.GetContentType(file).Should().StartWith(expected);
    }

    private WebAssemblyDeployer CreateDeployer(Action<Uri>? served = null) =>
        new(_ => null, () => null, url => _opened.Add(url)) { Served = served };

    private PlatformDeployRequest CreateRequest(
        string? device = null,
        IReadOnlyList<string>? arguments = null,
        string? destination = null,
        BuildConfiguration configuration = BuildConfiguration.Development)
    {
        var target = new WebGameTarget(new BuildContext
        {
            Platform = TargetPlatform.WebAssembly,
            Architecture = TargetArchitecture.Wasm32,
            Configuration = configuration,
            ProjectRoot = _root,
            IntermediateDirectory = Path.Combine(_root, "Intermediate"),
            OutputDirectory = OutputDirectory
        })
        {
            OutputName = "Game"
        };

        return new PlatformDeployRequest
        {
            Target = target,
            Context = target.BuildContext,
            Device = device,
            Arguments = arguments ?? [],
            DestinationDirectory = destination,
            Output = line => { lock (_output) _output.Add(line); },
            Error = line => { lock (_errors) _errors.Add(line); }
        };
    }

    private void WriteBuild()
    {
        File.WriteAllText(Path.Combine(OutputDirectory, "Game.html"), "<!doctype html><canvas id=\"canvas\"></canvas>");
        File.WriteAllText(Path.Combine(OutputDirectory, "Game.js"), string.Concat(Enumerable.Repeat("console.log('loader');\n", 50)));
        File.WriteAllBytes(Path.Combine(OutputDirectory, "Game.wasm"), [0, 0x61, 0x73, 0x6d]);
        File.WriteAllText(Path.Combine(OutputDirectory, "Game.wasm.map"), "{}");
    }

    private static string Decompress(string path)
    {
        using var input = File.OpenRead(path);
        using var brotli = new BrotliStream(input, CompressionMode.Decompress);
        using var reader = new StreamReader(brotli);
        return reader.ReadToEnd();
    }

    private sealed class WebGameTarget(BuildContext context) : TargetRules(context)
    {
        public BuildContext BuildContext => Context;
    }
}
