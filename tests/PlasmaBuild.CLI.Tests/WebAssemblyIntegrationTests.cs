using System.Diagnostics;

namespace PlasmaBuild.CLI.Tests;

/// <summary>
/// Builds and runs <c>examples/WebAssemblyHello</c> with a real Emscripten. Runs when <c>PLASMABUILD_TEST_EMSDK</c>
/// names an emsdk folder; the first build of each configuration fills Emscripten's library cache and takes minutes.
/// </summary>
public sealed class WebAssemblyIntegrationTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"PlasmaBuildWasm-{Guid.NewGuid():N}");

    public WebAssemblyIntegrationTests()
    {
        if (EmsdkFactAttribute.Emsdk == null) return;

        var sample = Path.Combine(FindRepositoryRoot(), "examples", "WebAssemblyHello");
        foreach (var file in Directory.EnumerateFiles(sample, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(sample, file);
            if (relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0] is "Binaries" or "Intermediate" or "site")
                continue;

            var destination = Path.Combine(_root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination);
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    [EmsdkTheory]
    [InlineData("Debug")]
    [InlineData("Development")]
    [InlineData("Release")]
    public async Task Hello_BuildsAndRunsOnNode(string configuration)
    {
        var build = await RunAsync(["build", "WebAssemblyHello", "--platform", "WebAssembly", "--configuration", configuration]);
        build.ExitCode.Should().Be(0, build.Output);
        File.Exists(Path.Combine(_root, "Binaries", $"WebAssembly_{configuration}", "WebAssemblyHello.wasm")).Should().BeTrue();

        var run = await RunAsync(["run", "WebAssemblyHello", "--platform", "WebAssembly", "--configuration", configuration,
            "--device", "node", "--", "first", "second arg"]);

        run.ExitCode.Should().Be(0, run.Output);
        run.Output.Should().Contain("argument 2: second arg").And.Contain("threads: 10").And.Contain("simd: 14")
            .And.Contain("plugin: HelloPlugin");
    }

    [EmsdkFact]
    public async Task Hello_CompiledThroughEmxx_BehavesLikeTheDirectClangBuild()
    {
        var environment = new Dictionary<string, string> { ["PLASMABUILD_EMSCRIPTEN_COMPILER"] = "emcc" };
        var build = await RunAsync(["build", "WebAssemblyHello", "--platform", "WebAssembly", "--configuration", "Development"], environment);
        build.ExitCode.Should().Be(0, build.Output);

        var run = await RunAsync(["run", "WebAssemblyHello", "--platform", "WebAssembly", "--configuration", "Development",
            "--device", "node"], environment);

        run.ExitCode.Should().Be(0, run.Output);
        run.Output.Should().Contain("threads: 10").And.Contain("simd: 14").And.Contain("plugin: HelloPlugin");
    }

    [EmsdkFact]
    public async Task Triangle_ShippingBuildsAndDeploysForHosting()
    {
        var build = await RunAsync(["build", "WebAssemblyTriangle", "--platform", "WebAssembly", "--configuration", "Shipping"]);
        build.ExitCode.Should().Be(0, build.Output);

        var deploy = await RunAsync(["deploy", "WebAssemblyTriangle", "--platform", "WebAssembly", "--configuration", "Shipping",
            "--output", "site"]);

        deploy.ExitCode.Should().Be(0, deploy.Output);
        Directory.GetFiles(Path.Combine(_root, "site")).Select(Path.GetFileName).Should().Contain([
            "WebAssemblyTriangle.html", "WebAssemblyTriangle.js", "WebAssemblyTriangle.wasm", "WebAssemblyTriangle.wasm.br",
            "_headers", "nginx.conf.example"
        ]);
    }

    private async Task<(int ExitCode, string Output)> RunAsync(IReadOnlyList<string> args, IReadOnlyDictionary<string, string>? environment = null)
    {
        var startInfo = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            WorkingDirectory = _root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "plasmabuild.dll"));
        foreach (var argument in args) startInfo.ArgumentList.Add(argument);
        startInfo.Environment["NO_COLOR"] = "1";
        startInfo.Environment["EMSDK"] = EmsdkFactAttribute.Emsdk;
        foreach (var (name, value) in environment ?? new Dictionary<string, string>()) startInfo.Environment[name] = value;

        using var process = Process.Start(startInfo)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(20));
        await process.WaitForExitAsync(timeout.Token);
        return (process.ExitCode, await output + await error);
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "PlasmaBuild.sln"))) return directory.FullName;
        }

        throw new InvalidOperationException("The repository root was not found.");
    }
}

/// <summary>
/// Runs a test only when <c>PLASMABUILD_TEST_EMSDK</c> names an existing emsdk folder.
/// </summary>
public sealed class EmsdkFactAttribute : FactAttribute
{
    public static string? Emsdk { get; } =
        Environment.GetEnvironmentVariable("PLASMABUILD_TEST_EMSDK") is { Length: > 0 } path && Directory.Exists(path) ? path : null;

    public EmsdkFactAttribute()
    {
        if (Emsdk == null) Skip = "Set PLASMABUILD_TEST_EMSDK to an emsdk folder to run the WebAssembly integration tests.";
    }
}

/// <inheritdoc cref="EmsdkFactAttribute"/>
public sealed class EmsdkTheoryAttribute : TheoryAttribute
{
    public EmsdkTheoryAttribute()
    {
        if (EmsdkFactAttribute.Emsdk == null) Skip = "Set PLASMABUILD_TEST_EMSDK to an emsdk folder to run the WebAssembly integration tests.";
    }
}
