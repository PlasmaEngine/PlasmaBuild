// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

namespace PlasmaBuild.Platforms.WebAssembly;

/// <summary>
/// PlasmaBuild's HTML page for WebAssembly programs: a full-window canvas, a status line and a console panel for the
/// program's output. Arguments come from the page's query string (<c>?arg=-level&amp;arg=Test</c>), which
/// <c>plasmabuild run</c> fills from the arguments after <c>--</c>.
/// </summary>
public static class WebAssemblyShell
{
    /// <summary>
    /// The template, with Emscripten's <c>{{{ SCRIPT }}}</c> placeholder for the loader.
    /// </summary>
    public const string Template = """
        <!doctype html>
        <html lang="en">
        <head>
        <meta charset="utf-8">
        <meta name="viewport" content="width=device-width, initial-scale=1">
        <title>PlasmaBuild</title>
        <style>
        html, body { margin: 0; height: 100%; background: #101214; color: #d6dade; font: 13px/1.4 system-ui, sans-serif; }
        body { display: grid; grid-template-rows: 1fr auto; }
        #canvas { width: 100%; height: 100%; display: block; background: #000; outline: none; }
        #panel { max-height: 30vh; display: grid; grid-template-rows: auto 1fr; border-top: 1px solid #2a2e33; }
        #status { padding: 6px 10px; color: #9aa3ad; }
        #output { margin: 0; padding: 6px 10px; overflow: auto; font: 12px/1.45 ui-monospace, monospace; white-space: pre-wrap; }
        .error { color: #ff8a80; }
        </style>
        </head>
        <body>
        <canvas id="canvas" tabindex="-1" oncontextmenu="event.preventDefault()"></canvas>
        <div id="panel"><div id="status">Downloading...</div><pre id="output"></pre></div>
        <script>
        (function () {
          var output = document.getElementById("output");
          var status = document.getElementById("status");
          function append(text, isError) {
            var line = document.createElement("span");
            if (isError) line.className = "error";
            line.textContent = text + "\n";
            output.appendChild(line);
            output.scrollTop = output.scrollHeight;
          }
          var canvas = document.getElementById("canvas");
          function resize() {
            var ratio = window.devicePixelRatio || 1;
            canvas.width = Math.max(1, Math.floor(canvas.clientWidth * ratio));
            canvas.height = Math.max(1, Math.floor(canvas.clientHeight * ratio));
          }
          resize();
          window.Module = {
            canvas: canvas,
            arguments: new URLSearchParams(window.location.search).getAll("arg"),
            print: function (text) { console.log(text); append(text, false); },
            printErr: function (text) { console.error(text); append(text, true); },
            setStatus: function (text) { status.textContent = text || "Running"; },
            onAbort: function (reason) { status.textContent = "Stopped: " + reason; },
            onExit: function (code) { status.textContent = "Exited with code " + code; }
          };
          if (!window.crossOriginIsolated) {
            append("This page is not cross-origin isolated, so threads are unavailable. Serve it with the headers 'Cross-Origin-Opener-Policy: same-origin' and 'Cross-Origin-Embedder-Policy: require-corp' (plasmabuild run does).", true);
          }
          window.addEventListener("error", function (event) { append(String(event.message), true); });
        })();
        </script>
        {{{ SCRIPT }}}
        </body>
        </html>
        """;
}
