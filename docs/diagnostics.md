# Diagnostic codes

Start with `plasmabuild --version`, `plasmabuild info` and `plasmabuild platforms list`. Run from the project root. For parseable errors, try `plasmabuild build Hello --diagnostics-format visualstudio --result-json result.json`. The normal console can show the message without the numeric code. Fix the first rule or compiler error before investigating subsequent failures.

## Build and graph

| Code | What to check |
|---|---|
| PB0001 | Generic tool failure. Read the failing command and its output with `--verbose`. |
| PB1000, PB3007 | No target file. Check the working directory, spelling and ignore patterns. |
| PB1001, PB3001 | Unknown platform. Check `platforms list` and plugin loading. |
| PB1002, PB3008 | Rules failed to compile. Start at the reported C# file, line and column. |
| PB1003 | SDK missing. Check SDK discovery and the environment of the terminal running the build. |
| PB1004 | Toolchain creation failed. Check compiler installation and architecture support. |
| PB1005, PB3009 | No matching target after evaluation. Check `inspect` with the same platform, architecture and configuration. |
| PB1006 | Build or graph exception. Inspect the underlying message and rerun with `--verbose`. |
| PB1007 | Dependency resolution failed. Correct missing or disabled dependencies and break cycles. |
| PB1008 | Coordinator unavailable or no active agent. Check `coordinator status` and the loopback address, or build locally. |
| PB1009, PB3005 | Invalid architecture. Check `--arch` for this platform. |
| PB1010 | Read the message. For a job count error set `--jobs` to at least 1. For a plugin warning check its manifest, dependencies and API compatibility. |
| PB1011 | Check the configuration name or remove unsupported instrumentation, PGO or LTO combinations. |
| PB1012 | Correct invalid JSON or the semantic `minimumVersion` in the nearest `plasmabuild.json`. |
| PB1013 | Cannot write a report. Check the destination and permissions for the JSON or trace file. |
| PB1014 | Unsupported target. WebAssembly needs an executable or static library and cannot use modular linking. |
| PB1015 | Update Emscripten to at least 4.0.10 for WebGPU. |
| PB5101 | Duplicate file-local names in a unity batch. Rename a symbol or exclude a file. |
| PB5102 | Macro leaks across unity sources. Undefine or isolate it and run `unity check` again. |
| PB5201 | Targets compile a module differently. Align the reported settings to share objects or allow separate compilations. |

## Run and deploy

| Code | What to check |
|---|---|
| PB3004 | Platform has no deployer for this host. Check the plugin or use the platform's own deployment tools. |
| PB3006 | Use Debug, Development, Release or Shipping. |
| PB3010 | Provide `deploy --output DIR` on the host or WebAssembly. |
| PB3011 | Create or correct the host `--working-directory`. |
| PB3012 | Select an executable target to launch on the host. |
| PB3013 | Build first with matching platform, architecture, configuration and monolithic setting. |
| PB3014 | Choose WebAssembly device browser, serve or node. |
| PB3015 | Install Node.js or make the emsdk Node executable discoverable. |
| PB3016 | Run Shipping in the browser. Use Development or Release for Node.js. |

## Visual Studio and plugin SDK

| Code | What to check |
|---|---|
| PBVS1001 | Check the active launcher, platform and configuration. Regenerate the solution. |
| PBVS1002 | A build or launch is already in progress. Wait before pressing F5 again. |
| PBVS1003 | Build failed or was cancelled. Fix the first build error and retry. |
| PBVS1004 | The expected output is missing. Compare the actual artifact with the generated launch path. |
| PBVS1005 | Deployment failed or was cancelled. Check the package and selected device. |
| PBVS1006 | Update the extension for newer integration metadata or regenerate a legacy launcher with missing output information. |
| PBVS1007 | Launch failed. Inspect the HRESULT and test the executable from a terminal. |
| PBVS1008 | Unexpected build-before-run error. Collect the PlasmaBuild output and extension version. |
| PBVS1009 | Save modified project documents and resolve write failures before retrying. |
| PBSDK001, PBSDK002 | The manifest's `pluginApiVersion` is missing or mismatched respectively. Match `PlasmaBuildPluginApiVersion` from the SDK. |

A fresh console project with **LNK1561** or an undefined reference to `main` needs an entry point in its generated C++ source. When reporting a problem, remove sensitive paths, tokens and signing details from logs and reports.
