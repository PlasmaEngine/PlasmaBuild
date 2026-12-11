// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Diagnostics;
using System.IO.Compression;
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Platforms;

namespace PlasmaBuild.Platforms.WebAssembly;

/// <summary>
/// Runs and deploys WebAssembly builds. <c>run</c> serves the output folder on <c>localhost</c> with the headers
/// threads need and opens the program's page in the default browser (<c>--device browser</c>, the default), only
/// serves it (<c>--device serve</c>), or runs it with Node.js (<c>--device node</c>) and returns its exit code.
/// <c>deploy --output</c> copies the program's files, Brotli-compressed copies and example server configuration.
/// </summary>
public sealed class WebAssemblyDeployer : IPlatformDeployer
{
    /// <summary>
    /// Environment variable with the port <c>run</c> serves on; a free port when unset.
    /// </summary>
    public const string PortVariable = "PLASMABUILD_WASM_PORT";

    private static readonly string[] ProgramExtensions = [".html", ".js", ".wasm", ".data", ".wasm.map", ".aw.js", ".worker.js", ".symbols"];
    private static readonly string[] CompressedExtensions = [".html", ".js", ".wasm", ".data"];

    private readonly Func<string, string?> _getEnvironment;
    private readonly Func<string?> _findNode;
    private readonly Action<Uri> _openBrowser;

    public WebAssemblyDeployer()
        : this(Environment.GetEnvironmentVariable, FindNode, OpenBrowser)
    {
    }

    /// <param name="getEnvironment">Reads environment variables.</param>
    /// <param name="findNode">Finds Node.js for <c>--device node</c>.</param>
    /// <param name="openBrowser">Opens a page in the browser.</param>
    public WebAssemblyDeployer(Func<string, string?> getEnvironment, Func<string?> findNode, Action<Uri> openBrowser)
    {
        _getEnvironment = getEnvironment;
        _findNode = findNode;
        _openBrowser = openBrowser;
    }

    /// <summary>
    /// Called with the server's address once <c>run</c> serves the build, for tests.
    /// </summary>
    public Action<Uri>? Served { get; init; }

    /// <inheritdoc />
    public TargetPlatform Platform => TargetPlatform.WebAssembly;

    /// <summary>
    /// Files of the program that exist in its output folder.
    /// </summary>
    public static IReadOnlyList<string> GetProgramFiles(string outputDirectory, string outputName) => ProgramExtensions
        .Select(extension => Path.Combine(outputDirectory, outputName + extension))
        .Where(File.Exists)
        .ToList();

    /// <inheritdoc />
    public Task<int> DeployAsync(PlatformDeployRequest request, CancellationToken ct = default)
    {
        if (request.DestinationDirectory == null)
        {
            request.Error("error PB3010: Deploying to WebAssembly copies the build to a folder: pass --output <dir>.");
            return Task.FromResult(1);
        }

        var files = GetProgramFiles(request.OutputDirectory, request.OutputName);
        if (!files.Any(file => file.EndsWith(".wasm", StringComparison.OrdinalIgnoreCase)))
        {
            request.Error($"error PB3013: {request.OutputName} has not been built for {request.Context.Configuration}; build it first.");
            return Task.FromResult(1);
        }

        var destination = request.DestinationDirectory;
        Directory.CreateDirectory(destination);
        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            var target = Path.Combine(destination, Path.GetFileName(file));
            File.Copy(file, target, overwrite: true);
            request.Output($"Copied {Path.GetFileName(file)}");
            if (CompressedExtensions.Any(extension => file.EndsWith(extension, StringComparison.OrdinalIgnoreCase)))
            {
                Compress(target, target + ".br");
            }
        }

        File.WriteAllText(Path.Combine(destination, "_headers"), ServerConfiguration.Headers);
        File.WriteAllText(Path.Combine(destination, "nginx.conf.example"), ServerConfiguration.Nginx);
        request.Output($"Deployed {request.OutputName} to {destination}, with Brotli copies (.br) and server configuration (_headers, nginx.conf.example).");
        return Task.FromResult(0);
    }

    /// <inheritdoc />
    public async Task<int> RunAsync(PlatformDeployRequest request, CancellationToken ct = default)
    {
        var device = (request.Device ?? "browser").Trim().ToLowerInvariant();
        return device switch
        {
            "node" => await RunWithNodeAsync(request, ct),
            "browser" or "serve" => await ServeAsync(request, openBrowser: device == "browser", ct),
            _ => Fail(request, $"error PB3014: Unknown WebAssembly device '{request.Device}'. Use browser, serve or node.")
        };
    }

    private async Task<int> ServeAsync(PlatformDeployRequest request, bool openBrowser, CancellationToken ct)
    {
        var page = Path.Combine(request.OutputDirectory, request.OutputName + ".html");
        var script = Path.Combine(request.OutputDirectory, request.OutputName + ".js");
        if (!File.Exists(page) && !File.Exists(script))
        {
            return Fail(request, $"error PB3013: {request.OutputName} has not been built for {request.Context.Configuration}; build it first.");
        }

        var port = int.TryParse(_getEnvironment(PortVariable), out var configuredPort) ? configuredPort : 0;
        await using var server = WebAssemblyDevServer.Start(request.OutputDirectory, port);
        var query = string.Join("&", request.Arguments.Select(argument => "arg=" + Uri.EscapeDataString(argument)));
        var url = new Uri(server.BaseAddress, File.Exists(page)
            ? request.OutputName + ".html" + (query.Length > 0 ? "?" + query : "")
            : "");
        request.Output($"Serving {request.OutputDirectory} at {server.BaseAddress} with cross-origin isolation. Press Ctrl+C to stop.");
        request.Output(url.ToString());
        if (openBrowser) _openBrowser(url);
        Served?.Invoke(url);

        try
        {
            await Task.Delay(Timeout.Infinite, ct);
        }
        catch (OperationCanceledException)
        {
        }

        return 0;
    }

    private async Task<int> RunWithNodeAsync(PlatformDeployRequest request, CancellationToken ct)
    {
        var script = Path.Combine(request.OutputDirectory, request.OutputName + ".js");
        if (!File.Exists(script))
        {
            return Fail(request, $"error PB3013: {request.OutputName} has not been built for {request.Context.Configuration}; build it first.");
        }

        if (request.Context.Configuration == BuildConfiguration.Shipping)
        {
            return Fail(request, $"error PB3016: Shipping WebAssembly builds run only in browsers; use --device browser, or run a Development or Release build with --device node.");
        }

        var node = _findNode();
        if (node == null)
        {
            return Fail(request, "error PB3015: Node.js was not found. Install emsdk (which includes it) or put node on PATH.");
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = node,
            WorkingDirectory = request.OutputDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        startInfo.ArgumentList.Add(script);
        foreach (var argument in request.Arguments) startInfo.ArgumentList.Add(argument);

        using var process = new Process { StartInfo = startInfo };
        process.OutputDataReceived += (_, e) => { if (e.Data != null) request.Output(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data != null) request.Error(e.Data); };
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try
        {
            await process.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        return process.ExitCode;
    }

    private static int Fail(PlatformDeployRequest request, string message)
    {
        request.Error(message);
        return 1;
    }

    private static void Compress(string source, string destination)
    {
        using var input = File.OpenRead(source);
        using var output = File.Create(destination);
        using var brotli = new BrotliStream(output, CompressionLevel.SmallestSize);
        input.CopyTo(brotli);
    }

    private static string? FindNode()
    {
        if (new EmscriptenSDK().Detect()?.AdditionalPaths.GetValueOrDefault(EmscriptenSDK.NodeKey) is { } bundled)
            return bundled;

        var name = OperatingSystem.IsWindows() ? "node.exe" : "node";
        return (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(directory => Path.Combine(directory, name))
            .FirstOrDefault(File.Exists);
    }

    private static void OpenBrowser(Uri url)
    {
        var startInfo = OperatingSystem.IsWindows()
            ? new ProcessStartInfo(url.ToString()) { UseShellExecute = true }
            : new ProcessStartInfo(OperatingSystem.IsMacOS() ? "open" : "xdg-open", url.ToString());
        try
        {
            Process.Start(startInfo)?.Dispose();
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // The URL is printed; the user can open it.
        }
    }

    /// <summary>
    /// Example server configuration written next to a deployed build.
    /// </summary>
    public static class ServerConfiguration
    {
        /// <summary>
        /// <c>_headers</c> file for static hosts that read one (Cloudflare Pages, Netlify).
        /// </summary>
        public const string Headers = """
            /*
              Cross-Origin-Opener-Policy: same-origin
              Cross-Origin-Embedder-Policy: require-corp
              Cross-Origin-Resource-Policy: same-origin
            /*.wasm
              Content-Type: application/wasm

            """;

        /// <summary>
        /// nginx <c>server</c> block fragment serving the build with the isolation headers and Brotli copies.
        /// </summary>
        public const string Nginx = """
            # WebAssembly build served with cross-origin isolation (needed for threads) and precompressed files.
            # Include inside a server { } block; brotli_static needs the ngx_brotli module.
            location / {
                add_header Cross-Origin-Opener-Policy same-origin always;
                add_header Cross-Origin-Embedder-Policy require-corp always;
                add_header Cross-Origin-Resource-Policy same-origin always;
                brotli_static on;
                types { application/wasm wasm; text/javascript js; }
            }

            """;
    }
}
