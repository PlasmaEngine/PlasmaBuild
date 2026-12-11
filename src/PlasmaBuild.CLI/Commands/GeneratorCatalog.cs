// PlasmaBuild Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Text.Json;
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Platforms;
using PlasmaBuild.Platforms.Apple;

namespace PlasmaBuild.CLI.Commands;

/// <summary>
/// One thing <c>plasmabuild generate</c> can write for a workspace or a target: the project files of an IDE, or a
/// compilation database.
/// </summary>
/// <param name="Id">Name the command line takes, such as <c>vs2026</c>.</param>
/// <param name="DisplayName">Name shown to people.</param>
/// <param name="Kind"><c>ide</c> for project files an IDE opens, <c>compilationDatabase</c> for compile_commands.json.</param>
/// <param name="Description">What it writes, in a few words.</param>
/// <param name="OpenFile">File or bundle an IDE opens, relative to the project root. <c>{name}</c> is the workspace or target name.</param>
/// <param name="StatusFile">File written by every generation, used to tell how old the generated files are.</param>
/// <param name="Outputs">Everything it writes, relative to the project root; folders end with a slash.</param>
internal sealed record GeneratorDescriptor(
    string Id,
    string DisplayName,
    string Kind,
    string Description,
    string OpenFile,
    string StatusFile,
    IReadOnlyList<string> Outputs)
{
    public const string IdeKind = "ide";
    public const string CompilationDatabaseKind = "compilationDatabase";

    public bool IsIde => Kind == IdeKind;

    /// <summary>
    /// Arguments that run this generator for a workspace or a target. <c>{name}</c>, <c>{platform}</c>,
    /// <c>{arch}</c> and <c>{configuration}</c> stand for the caller's selection.
    /// </summary>
    public IReadOnlyList<string> GetArguments(bool workspace) => IsIde
        ? ["generate", workspace ? "workspace" : "project", "--ide", Id, workspace ? "--workspace" : "--target", "{name}"]
        :
        [
            "generate", "compile-commands", workspace ? "--workspace" : "--target", "{name}",
            "--platform", "{platform}", "--configuration", "{configuration}", "--arch", "{arch}",
            "--output", "compile_commands.json"
        ];
}

/// <summary>
/// The generators of <c>plasmabuild generate</c>, and the <c>generate list</c> output that describes them to tools.
/// </summary>
internal static class GeneratorCatalog
{
    private const string XcodeUnavailable =
        "Xcode projects are generated on macOS with Xcode or the Command Line Tools installed (xcode-select --install).";

    /// <summary>
    /// Every generator, in the order tools show them.
    /// </summary>
    public static readonly IReadOnlyList<GeneratorDescriptor> Generators =
    [
        new("vs2026", "Visual Studio 2026", GeneratorDescriptor.IdeKind, "SLNX solution and MSBuild projects",
            "{name}.slnx", "{name}.slnx", ["{name}.slnx", "Intermediate/ProjectFiles/"]),
        new("vs2022", "Visual Studio 2022", GeneratorDescriptor.IdeKind, "Solution and MSBuild projects",
            "{name}.sln", "{name}.sln", ["{name}.sln", "Intermediate/ProjectFiles/"]),
        new("vs2019", "Visual Studio 2019", GeneratorDescriptor.IdeKind, "Solution and MSBuild projects",
            "{name}.sln", "{name}.sln", ["{name}.sln", "Intermediate/ProjectFiles/"]),
        new("vscode", "VS Code", GeneratorDescriptor.IdeKind, "Tasks, launch configurations and IntelliSense",
            "{name}.code-workspace", ".vscode/tasks.json", ["{name}.code-workspace", ".vscode/"]),
        new("rider", "Rider", GeneratorDescriptor.IdeKind, "CMake model that builds through PlasmaBuild",
            "CMakeLists.txt", "CMakeLists.txt", ["CMakeLists.txt"]),
        new("cmake", "CMake", GeneratorDescriptor.IdeKind, "CMakeLists.txt that builds with CMake itself",
            "CMakeLists.txt", "CMakeLists.txt", ["CMakeLists.txt"]),
        new("xcode", "Xcode", GeneratorDescriptor.IdeKind, "Workspace with a scheme per target",
            "{name}.xcworkspace", "{name}.xcworkspace/contents.xcworkspacedata",
            ["{name}.xcworkspace", "Intermediate/ProjectFiles/Xcode/"]),
        new("compile-commands", "compile_commands.json", GeneratorDescriptor.CompilationDatabaseKind,
            "Compilation database for clangd and other tools",
            "compile_commands.json", "compile_commands.json", ["compile_commands.json"])
    ];

    /// <summary>
    /// Why a generator cannot run on this machine, or null when it can.
    /// </summary>
    public static string? GetUnavailableReason(GeneratorDescriptor generator)
    {
        if (generator.Id != "xcode")
        {
            return null;
        }

        try
        {
            return PlatformFactory.GetSDK(TargetPlatform.Mac)?.Detect() != null ? null : MacSDK.LastError ?? XcodeUnavailable;
        }
        catch (Exception exception)
        {
            return exception.Message;
        }
    }

    /// <summary>
    /// Writes <c>generate list --json</c>: every generator with what it writes, the arguments that run it and
    /// whether it can run on this machine.
    /// </summary>
    public static void WriteListJson(
        TextWriter writer,
        IEnumerable<GeneratorDescriptor> generators,
        Func<GeneratorDescriptor, string?> getUnavailableReason,
        TargetPlatform hostPlatform,
        TargetArchitecture hostArchitecture)
    {
        var payload = new
        {
            generators = generators.Select(generator =>
            {
                var unavailableReason = getUnavailableReason(generator);
                return new
                {
                    id = generator.Id,
                    displayName = generator.DisplayName,
                    kind = generator.Kind,
                    description = generator.Description,
                    // The platform an IDE generator evaluates the rules for. A compilation database takes it from
                    // its arguments instead.
                    platform = generator.IsIde ? GenerateCommand.GetGenerationPlatform(generator.Id, hostPlatform).ToString() : null,
                    architecture = generator.IsIde ? GenerateCommand.GetGenerationArchitecture(generator.Id, hostArchitecture).ToString() : null,
                    available = unavailableReason == null,
                    unavailableReason,
                    openFile = generator.OpenFile,
                    statusFile = generator.StatusFile,
                    outputs = generator.Outputs,
                    workspaceArguments = generator.GetArguments(workspace: true),
                    targetArguments = generator.GetArguments(workspace: false)
                };
            })
        };

        writer.WriteLine(JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }));
    }
}
