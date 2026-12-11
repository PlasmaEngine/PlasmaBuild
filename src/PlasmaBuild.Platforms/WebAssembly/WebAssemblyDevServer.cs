// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Net;
using System.Net.Sockets;
using System.Text;

namespace PlasmaBuild.Platforms.WebAssembly;

/// <summary>
/// A small static file server on the loopback interface for running WebAssembly builds. Every response carries the
/// cross-origin isolation headers threads need (<c>SharedArrayBuffer</c>) and the right media types, and nothing is
/// cached, so a rebuild shows on reload.
/// </summary>
public sealed class WebAssemblyDevServer : IAsyncDisposable
{
    /// <summary>
    /// Headers every response carries, besides its type and length.
    /// </summary>
    public static IReadOnlyList<KeyValuePair<string, string>> IsolationHeaders { get; } =
    [
        new("Cross-Origin-Opener-Policy", "same-origin"),
        new("Cross-Origin-Embedder-Policy", "require-corp"),
        new("Cross-Origin-Resource-Policy", "same-origin")
    ];

    private static readonly Dictionary<string, string> ContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".html"] = "text/html; charset=utf-8",
        [".htm"] = "text/html; charset=utf-8",
        [".js"] = "text/javascript; charset=utf-8",
        [".mjs"] = "text/javascript; charset=utf-8",
        [".wasm"] = "application/wasm",
        [".json"] = "application/json",
        [".map"] = "application/json",
        [".css"] = "text/css; charset=utf-8",
        [".txt"] = "text/plain; charset=utf-8",
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".svg"] = "image/svg+xml",
        [".ico"] = "image/x-icon",
        [".wav"] = "audio/wav",
        [".ogg"] = "audio/ogg",
        [".mp3"] = "audio/mpeg"
    };

    private readonly string _root;
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _acceptLoop;

    private WebAssemblyDevServer(string root, TcpListener listener)
    {
        _root = Path.GetFullPath(root);
        _listener = listener;
        _acceptLoop = AcceptAsync(_stop.Token);
    }

    /// <summary>
    /// The server's address, such as <c>http://localhost:8080/</c>.
    /// </summary>
    public Uri BaseAddress => new($"http://localhost:{Port}/");

    /// <summary>
    /// The port it listens on.
    /// </summary>
    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    /// <summary>
    /// Starts serving <paramref name="root"/> on <paramref name="port"/>, or a free port when it is 0.
    /// </summary>
    public static WebAssemblyDevServer Start(string root, int port = 0)
    {
        var listener = new TcpListener(IPAddress.Loopback, port);
        listener.Start();
        return new WebAssemblyDevServer(root, listener);
    }

    /// <summary>
    /// The media type served for a file.
    /// </summary>
    public static string GetContentType(string path) =>
        ContentTypes.GetValueOrDefault(Path.GetExtension(path), "application/octet-stream");

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Stop();
        try
        {
            await _acceptLoop;
        }
        catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException or SocketException)
        {
        }

        _stop.Dispose();
    }

    private async Task AcceptAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(ct);
            }
            catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException or SocketException)
            {
                return;
            }

            _ = Task.Run(() => ServeAsync(client, ct), CancellationToken.None);
        }
    }

    private async Task ServeAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            try
            {
                var stream = client.GetStream();
                var requestLine = await ReadHeadAsync(stream, ct);
                if (requestLine == null) return;

                var parts = requestLine.Split(' ');
                if (parts.Length < 2 || parts[0] is not ("GET" or "HEAD"))
                {
                    await WriteResponseAsync(stream, 405, "Method Not Allowed", "text/plain; charset=utf-8", "Only GET and HEAD are served."u8.ToArray(), headOnly: false, ct);
                    return;
                }

                var file = ResolvePath(parts[1]);
                if (file == null)
                {
                    await WriteResponseAsync(stream, 404, "Not Found", "text/plain; charset=utf-8", "Not found."u8.ToArray(), parts[0] == "HEAD", ct);
                    return;
                }

                var content = await File.ReadAllBytesAsync(file, ct);
                await WriteResponseAsync(stream, 200, "OK", GetContentType(file), content, parts[0] == "HEAD", ct);
            }
            catch (Exception exception) when (exception is IOException or SocketException or OperationCanceledException or UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>
    /// The file a request path names under the root (<c>/</c> serves <c>index.html</c>), or null when it is missing
    /// or outside the root.
    /// </summary>
    private string? ResolvePath(string target)
    {
        var path = target.Split('?', '#')[0];
        path = Uri.UnescapeDataString(path).TrimStart('/');
        if (path.Length == 0) path = "index.html";

        var full = Path.GetFullPath(Path.Combine(_root, path));
        var rootWithSeparator = _root.EndsWith(Path.DirectorySeparatorChar) ? _root : _root + Path.DirectorySeparatorChar;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!full.StartsWith(rootWithSeparator, comparison)) return null;
        if (Directory.Exists(full)) full = Path.Combine(full, "index.html");
        return File.Exists(full) ? full : null;
    }

    private static async Task<string?> ReadHeadAsync(NetworkStream stream, CancellationToken ct)
    {
        var buffer = new byte[16 * 1024];
        var length = 0;
        while (length < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(length), ct);
            if (read == 0) return null;
            length += read;
            var text = Encoding.ASCII.GetString(buffer, 0, length);
            if (text.Contains("\r\n\r\n", StringComparison.Ordinal)) return text[..text.IndexOf("\r\n", StringComparison.Ordinal)];
        }

        return null;
    }

    private static async Task WriteResponseAsync(
        NetworkStream stream,
        int status,
        string reason,
        string contentType,
        byte[] body,
        bool headOnly,
        CancellationToken ct)
    {
        var head = new StringBuilder()
            .Append("HTTP/1.1 ").Append(status).Append(' ').Append(reason).Append("\r\n")
            .Append("Content-Type: ").Append(contentType).Append("\r\n")
            .Append("Content-Length: ").Append(body.Length).Append("\r\n")
            .Append("Cache-Control: no-store\r\n")
            .Append("Connection: close\r\n");
        foreach (var (name, value) in IsolationHeaders)
            head.Append(name).Append(": ").Append(value).Append("\r\n");
        head.Append("\r\n");

        await stream.WriteAsync(Encoding.ASCII.GetBytes(head.ToString()), ct);
        if (!headOnly) await stream.WriteAsync(body, ct);
        await stream.FlushAsync(ct);
    }
}
