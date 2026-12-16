// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Platforms;
using PlasmaBuild.Core.Rules;

namespace PlasmaBuild.Core.Generators;

/// <summary>
/// Compiler the C/C++ extension uses for IntelliSense, as detected from the platform SDK.
/// </summary>
public sealed class VSCodeToolchain
{
    /// <summary>
    /// Full path of the compiler, or null when no toolchain was found. The extension then picks a compiler itself.
    /// </summary>
    public string? CompilerPath { get; init; }

    /// <summary>
    /// Windows SDK version MSVC builds use, such as <c>10.0.26100.0</c>.
    /// </summary>
    public string? WindowsSdkVersion { get; init; }
}

/// <summary>
/// A target VS Code builds and launches, with the modules it compiles.
/// </summary>
public sealed class VSCodeTarget
{
    public required TargetRules Target { get; init; }
    public required IReadOnlyList<ModuleRules> Modules { get; init; }
}

/// <summary>
/// Rules evaluated for one build configuration.
/// </summary>
public sealed class VSCodeConfiguration
{
    public required BuildContext Context { get; init; }

    /// <summary>
    /// Targets of the workspace, the one built by default first.
    /// </summary>
    public required IReadOnlyList<VSCodeTarget> Targets { get; init; }
}

/// <summary>
/// Generates VS Code settings: IntelliSense configurations, build tasks and launch configurations.
/// </summary>
/// <remarks>
/// Existing files are merged rather than replaced. Entries PlasmaBuild generates are recognised by name: tasks
/// labelled <c>PlasmaBuild: …</c>, launch configurations whose pre-launch task is one of those, and IntelliSense
/// configurations named <c>PlasmaBuild …</c>. Those are regenerated; every other entry and setting is kept.
/// </remarks>
public sealed class VSCodeGenerator
{
    /// <summary>
    /// Start of the label of every task PlasmaBuild generates.
    /// </summary>
    public const string TaskLabelPrefix = "PlasmaBuild: ";

    /// <summary>
    /// Start of the name of every IntelliSense configuration PlasmaBuild generates.
    /// </summary>
    public const string ConfigurationNamePrefix = "PlasmaBuild ";

    private static readonly JsonDocumentOptions ReadOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        IndentSize = 4,
        NewLine = "\n",
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly string _projectRoot;
    private readonly VSCodeToolchain _toolchain;
    private readonly string _plasmaBuildCommand;

    /// <param name="projectRoot">Folder VS Code opens; settings are written to its <c>.vscode</c> folder.</param>
    /// <param name="toolchain">Compiler for IntelliSense.</param>
    /// <param name="plasmaBuildCommand">Command the tasks run.</param>
    public VSCodeGenerator(string projectRoot, VSCodeToolchain toolchain, string plasmaBuildCommand = "plasmabuild")
    {
        ArgumentNullException.ThrowIfNull(projectRoot);
        ArgumentNullException.ThrowIfNull(toolchain);
        _projectRoot = Path.GetFullPath(projectRoot);
        _toolchain = toolchain;
        _plasmaBuildCommand = plasmaBuildCommand;
    }

    private string VSCodeDirectory => Path.Combine(_projectRoot, ".vscode");

    private bool IsMsvc =>
        _toolchain.CompilerPath != null &&
        Path.GetFileNameWithoutExtension(_toolchain.CompilerPath.Replace('\\', '/')).Equals("cl", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Writes <c>.vscode/c_cpp_properties.json</c>, <c>tasks.json</c> and <c>launch.json</c>, and creates
    /// <c>&lt;name&gt;.code-workspace</c> when it does not exist.
    /// </summary>
    /// <returns>The path of the workspace file.</returns>
    /// <exception cref="InvalidOperationException">An existing settings file is not valid JSON; nothing is written.</exception>
    public async Task<string> GenerateAsync(
        string name,
        IReadOnlyList<VSCodeConfiguration> configurations,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(configurations);
        if (configurations.Count == 0)
        {
            throw new InvalidOperationException("At least one configuration is required to generate VS Code settings.");
        }

        var propertiesPath = Path.Combine(VSCodeDirectory, "c_cpp_properties.json");
        var tasksPath = Path.Combine(VSCodeDirectory, "tasks.json");
        var launchPath = Path.Combine(VSCodeDirectory, "launch.json");

        // Read everything first, so an unreadable file leaves all of them untouched.
        var properties = await ReadObjectAsync(propertiesPath, ct);
        var tasks = await ReadObjectAsync(tasksPath, ct);
        var launch = await ReadObjectAsync(launchPath, ct);

        MergeProperties(properties, configurations);
        MergeTasks(tasks, configurations);
        MergeLaunch(launch, configurations);

        Directory.CreateDirectory(VSCodeDirectory);
        await WriteIfChangedAsync(propertiesPath, properties.ToJsonString(WriteOptions) + "\n", ct);
        await WriteIfChangedAsync(tasksPath, tasks.ToJsonString(WriteOptions) + "\n", ct);
        await WriteIfChangedAsync(launchPath, launch.ToJsonString(WriteOptions) + "\n", ct);

        var workspacePath = Path.Combine(_projectRoot, $"{name}.code-workspace");
        if (!File.Exists(workspacePath))
        {
            var workspace = new JsonObject { ["folders"] = new JsonArray(new JsonObject { ["path"] = "." }) };
            await File.WriteAllTextAsync(workspacePath, workspace.ToJsonString(WriteOptions) + "\n", ct);
        }

        return workspacePath;
    }

    private void MergeProperties(JsonObject properties, IReadOnlyList<VSCodeConfiguration> configurations)
    {
        var generated = configurations.Select(CreateIntelliSenseConfiguration);
        properties["configurations"] = MergeEntries(
            properties["configurations"],
            generated,
            entry => GetString(entry, "name")?.StartsWith(ConfigurationNamePrefix, StringComparison.Ordinal) == true);
        properties["version"] ??= 4;
    }

    private JsonObject CreateIntelliSenseConfiguration(VSCodeConfiguration configuration)
    {
        var context = configuration.Context;
        var includePaths = new List<string>();
        var definitions = new List<string>(ModuleCompileEnvironment.GetBuildDefinitions(context));
        var modules = new List<ModuleRules>();

        foreach (var entry in configuration.Targets)
        {
            var environment = new ModuleCompileEnvironment(_projectRoot, entry.Modules);
            foreach (var module in entry.Modules)
            {
                includePaths.AddRange(environment.GetIncludePaths(module).Select(FormatPath));
                definitions.AddRange(environment.GetRuleDefinitions(module, entry.Target));
                modules.Add(module);
            }
        }

        var result = new JsonObject
        {
            ["name"] = ConfigurationNamePrefix + context.Configuration,
            ["includePath"] = ToArray(includePaths.Distinct(StringComparer.Ordinal)),
            ["defines"] = ToArray(definitions.Distinct(StringComparer.Ordinal)),
            ["cStandard"] = FormatCStandard(modules.Select(module => module.CStandard).DefaultIfEmpty(CStandard.C17).Max()),
            ["cppStandard"] = FormatCppStandard(modules.Select(module => module.CppStandard).DefaultIfEmpty(CppStandard.Cpp20).Max()),
            ["intelliSenseMode"] = GetIntelliSenseMode(context)
        };

        if (_toolchain.CompilerPath != null)
        {
            result["compilerPath"] = _toolchain.CompilerPath.Replace('\\', '/');
        }

        if (context.Platform == TargetPlatform.WebAssembly)
        {
            // Emscripten's own headers and defines come from its target; the sysroot is found from the compiler.
            result["compilerArgs"] = ToArray(["--target=wasm32-unknown-emscripten"]);
        }

        if (IsMsvc && !string.IsNullOrEmpty(_toolchain.WindowsSdkVersion))
        {
            result["windowsSdkVersion"] = _toolchain.WindowsSdkVersion;
        }

        return result;
    }

    private void MergeTasks(JsonObject tasks, IReadOnlyList<VSCodeConfiguration> configurations)
    {
        var existing = tasks["tasks"] as JsonArray;
        // A default build task of the user's stays the default.
        var userHasDefault = existing?.OfType<JsonObject>().Any(task =>
            !IsGeneratedTask(task) &&
            task["group"] is JsonObject group &&
            GetString(group, "kind") == "build" &&
            group["isDefault"]?.GetValueKind() == JsonValueKind.True) == true;

        var generated = new List<JsonObject>();
        var defaultConfiguration = configurations.FirstOrDefault(configuration =>
            configuration.Context.Configuration == BuildConfiguration.Development) ?? configurations[0];
        foreach (var target in configurations[0].Targets.Select(entry => entry.Target.Name))
        {
            foreach (var configuration in configurations)
            {
                var isDefault = !userHasDefault && configuration == defaultConfiguration && target == configurations[0].Targets[0].Target.Name;
                generated.Add(CreateTask(
                    GetBuildTaskLabel(target, configuration.Context.Configuration),
                    ["build", target, "-p", configuration.Context.Platform.Name, "-a", configuration.Context.Architecture.ToString(),
                        "-c", configuration.Context.Configuration.ToString(), "--diagnostics-format", IsMsvc ? "visualstudio" : "clang", "--no-color"],
                    isDefault ? new JsonObject { ["kind"] = "build", ["isDefault"] = true } : "build",
                    problemMatcher: true));
            }

            generated.Add(CreateTask(
                $"{TaskLabelPrefix}Clean {target}",
                ["clean", target, "-p", configurations[0].Context.Platform.Name, "--no-color"],
                group: null,
                problemMatcher: false));
        }

        tasks["version"] ??= "2.0.0";
        tasks["tasks"] = MergeEntries(existing, generated, IsGeneratedTask);
    }

    private JsonObject CreateTask(string label, IReadOnlyList<string> arguments, JsonNode? group, bool problemMatcher)
    {
        var task = new JsonObject
        {
            ["label"] = label,
            ["type"] = "process",
            ["command"] = _plasmaBuildCommand,
            ["args"] = ToArray(arguments),
            ["options"] = new JsonObject { ["cwd"] = "${workspaceFolder}" },
            ["problemMatcher"] = problemMatcher ? new JsonArray(IsMsvc ? "$msCompile" : "$gcc") : new JsonArray()
        };

        if (group != null)
        {
            task["group"] = group;
        }

        return task;
    }

    private void MergeLaunch(JsonObject launch, IReadOnlyList<VSCodeConfiguration> configurations)
    {
        var generated = new List<JsonObject>();
        foreach (var target in configurations[0].Targets.Select(entry => entry.Target).Where(target => target.Type == TargetType.Executable))
        {
            foreach (var configuration in configurations)
            {
                var configurationTarget = configuration.Targets
                    .Select(entry => entry.Target)
                    .FirstOrDefault(candidate => candidate.Name == target.Name) ?? target;
                generated.Add(CreateLaunchConfiguration(configurationTarget, configuration.Context));
            }
        }

        launch["version"] ??= "0.2.0";
        launch["configurations"] = MergeEntries(
            launch["configurations"],
            generated,
            entry => GetString(entry, "preLaunchTask")?.StartsWith(TaskLabelPrefix, StringComparison.Ordinal) == true);
    }

    private JsonObject CreateLaunchConfiguration(TargetRules target, BuildContext context)
    {
        if (context.Platform == TargetPlatform.WebAssembly)
        {
            return CreateWebAssemblyLaunchConfiguration(target, context);
        }

        var outputDirectory = target.OutputDirectory ?? context.OutputDirectory;
        var program = Path.Combine(
            Path.IsPathRooted(outputDirectory) ? outputDirectory : Path.Combine(_projectRoot, outputDirectory),
            TargetOutputFiles.GetFileName(target, context.Platform));

        var entry = new JsonObject
        {
            ["name"] = $"{target.Name} ({context.Configuration})",
            ["type"] = IsMsvc ? "cppvsdbg" : "cppdbg",
            ["request"] = "launch",
            ["program"] = FormatPath(program),
            ["args"] = new JsonArray(),
            ["stopAtEntry"] = false,
            ["cwd"] = "${workspaceFolder}",
            ["environment"] = new JsonArray(),
            ["preLaunchTask"] = GetBuildTaskLabel(target.Name, context.Configuration)
        };

        if (IsMsvc)
        {
            entry["console"] = "integratedTerminal";
        }
        else
        {
            entry["externalConsole"] = false;
            entry["MIMode"] = PlatformRegistry.IsInGroup(context.Platform, "Apple") ? "lldb" : "gdb";
        }

        return entry;
    }

    // A browser program has no native debugger: plasmabuild run serves it and opens the browser.
    private JsonObject CreateWebAssemblyLaunchConfiguration(TargetRules target, BuildContext context)
    {
        var command = string.Join(' ', new[]
        {
            QuoteCommandPart(_plasmaBuildCommand), "run", target.Name, "-c", context.Configuration.ToString(),
            "--platform", context.Platform.Name, "--arch", context.Architecture.ToString()
        });
        return new JsonObject
        {
            ["name"] = $"{target.Name} ({context.Configuration})",
            ["type"] = "node-terminal",
            ["request"] = "launch",
            ["command"] = command,
            ["cwd"] = "${workspaceFolder}",
            ["preLaunchTask"] = GetBuildTaskLabel(target.Name, context.Configuration)
        };
    }

    private static string QuoteCommandPart(string part) => part.Contains(' ') && !part.StartsWith('"') ? $"\"{part}\"" : part;

    private static string GetBuildTaskLabel(string target, BuildConfiguration configuration) =>
        $"{TaskLabelPrefix}Build {target} ({configuration})";

    private static bool IsGeneratedTask(JsonObject task) =>
        GetString(task, "label")?.StartsWith(TaskLabelPrefix, StringComparison.Ordinal) == true;

    // Generated entries first, in the order generated, then every entry of the user's in its original order.
    private static JsonArray MergeEntries(JsonNode? existing, IEnumerable<JsonObject> generated, Func<JsonObject, bool> isGenerated)
    {
        var result = new JsonArray();
        foreach (var entry in generated)
        {
            result.Add(entry);
        }

        if (existing is JsonArray entries)
        {
            foreach (var entry in entries.ToList())
            {
                if (entry is JsonObject entryObject && isGenerated(entryObject))
                {
                    continue;
                }

                result.Add(entry?.DeepClone());
            }
        }

        return result;
    }

    private string GetIntelliSenseMode(BuildContext context)
    {
        if (context.Platform == TargetPlatform.WebAssembly)
        {
            // wasm32 has 32-bit pointers and longs, which clang-x86 models.
            return "clang-x86";
        }

        var system = context.Platform == TargetPlatform.Windows ? "windows"
            : PlatformRegistry.IsInGroup(context.Platform, "Apple") ? "macos"
            : "linux";
        var compilerName = _toolchain.CompilerPath == null ? string.Empty : Path.GetFileNameWithoutExtension(_toolchain.CompilerPath.Replace('\\', '/'));
        var compiler = IsMsvc ? "msvc"
            : compilerName.StartsWith("gcc", StringComparison.OrdinalIgnoreCase) || compilerName.StartsWith("g++", StringComparison.OrdinalIgnoreCase) ? "gcc"
            : "clang";
        var architecture = context.Architecture switch
        {
            TargetArchitecture.ARM64 => "arm64",
            TargetArchitecture.X86 => "x86",
            TargetArchitecture.ARMv7 => "arm",
            _ => "x64"
        };
        return $"{system}-{compiler}-{architecture}";
    }

    private static string FormatCStandard(CStandard standard) => standard switch
    {
        CStandard.C11 => "c11",
        CStandard.C17 => "c17",
        _ => "c23"
    };

    private static string FormatCppStandard(CppStandard standard) => standard switch
    {
        CppStandard.Cpp14 => "c++14",
        CppStandard.Cpp17 => "c++17",
        CppStandard.Cpp20 => "c++20",
        _ => "c++23"
    };

    // Paths inside the project are written relative to ${workspaceFolder}, so the files work in any checkout.
    private string FormatPath(string path)
    {
        var fullPath = Path.GetFullPath(path);
        var relative = Path.GetRelativePath(_projectRoot, fullPath);
        if (relative == ".")
        {
            return "${workspaceFolder}";
        }

        return relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative)
            ? fullPath.Replace('\\', '/')
            : "${workspaceFolder}/" + relative.Replace('\\', '/');
    }

    private static JsonArray ToArray(IEnumerable<string> values) => new(values.Select(value => (JsonNode?)JsonValue.Create(value)).ToArray());

    private static string? GetString(JsonObject entry, string property) =>
        entry[property] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static async Task<JsonObject> ReadObjectAsync(string path, CancellationToken ct)
    {
        if (!File.Exists(path))
        {
            return [];
        }

        var text = await File.ReadAllTextAsync(path, ct);
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        try
        {
            return JsonNode.Parse(text, documentOptions: ReadOptions) as JsonObject
                ?? throw new InvalidOperationException($"{path} does not contain a JSON object.");
        }
        catch (JsonException exception)
        {
            throw new InvalidOperationException(
                $"{path} is not valid JSON ({exception.Message}). Fix or remove it and generate the VS Code files again.",
                exception);
        }
    }

    private static async Task WriteIfChangedAsync(string path, string content, CancellationToken ct)
    {
        if (File.Exists(path) && await File.ReadAllTextAsync(path, ct) == content)
        {
            return;
        }

        await File.WriteAllTextAsync(path, content, ct);
    }
}
