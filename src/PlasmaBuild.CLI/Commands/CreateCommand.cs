// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.CommandLine;
using System.Text.Json;
using System.Text.RegularExpressions;
using PlasmaBuild.Core.Configuration;

namespace PlasmaBuild.CLI.Commands;

/// <summary>
/// Creates source-controlled PlasmaBuild projects and rule files.
/// </summary>
public static partial class CreateCommand
{
    public static Command Create()
    {
        var command = new Command("create", "Create PlasmaBuild projects and rules");
        command.AddCommand(CreateModuleCommand());
        command.AddCommand(CreateTargetCommand());
        command.AddCommand(CreateWorkspaceCommand());
        command.AddCommand(CreateProjectCommand());
        return command;
    }

    private static Command CreateModuleCommand()
    {
        var command = new Command("module", "Create a module in a selected folder");
        var name = new Argument<string>("name");
        var path = new Option<string?>(["--path", "-p"], "Destination folder");
        var type = new Option<string>(["--type", "-t"], () => ModuleType.Runtime.ToString(), "Module type");
        var language = new Option<string>("--language", () => ModuleLanguage.Cpp.ToString(), "Module language");
        var targets = new Option<string[]>("--target", () => Array.Empty<string>(), "Targets to update");
        var json = new Option<bool>("--json", "Emit a JSON result");
        command.AddArgument(name);
        command.AddOption(path);
        command.AddOption(type);
        command.AddOption(language);
        command.AddOption(targets);
        command.AddOption(json);
        command.SetHandler(async context =>
        {
            context.ExitCode = await CreateModuleAsync(
                context.ParseResult.GetValueForArgument(name),
                context.ParseResult.GetValueForOption(path),
                context.ParseResult.GetValueForOption(type)!,
                context.ParseResult.GetValueForOption(language)!,
                context.ParseResult.GetValueForOption(targets) ?? [],
                context.ParseResult.GetValueForOption(json));
        });
        return command;
    }

    private static Command CreateTargetCommand()
    {
        var command = new Command("target", "Create a target in a selected folder");
        var name = new Argument<string>("name");
        var path = new Option<string?>(["--path", "-p"], "Destination folder");
        var type = new Option<string>(["--type", "-t"], () => TargetType.Executable.ToString(), "Target type");
        var modules = new Option<string[]>("--module", () => Array.Empty<string>(), "Modules included by the target");
        var json = new Option<bool>("--json", "Emit a JSON result");
        command.AddArgument(name);
        command.AddOption(path);
        command.AddOption(type);
        command.AddOption(modules);
        command.AddOption(json);
        command.SetHandler(async context =>
        {
            context.ExitCode = await CreateTargetAsync(
                context.ParseResult.GetValueForArgument(name),
                context.ParseResult.GetValueForOption(path),
                context.ParseResult.GetValueForOption(type)!,
                context.ParseResult.GetValueForOption(modules) ?? [],
                context.ParseResult.GetValueForOption(json));
        });
        return command;
    }

    private static Command CreateWorkspaceCommand()
    {
        var command = new Command("workspace", "Create a workspace in a selected folder");
        var name = new Argument<string>("name");
        var path = new Option<string?>(["--path", "-p"], "Destination folder");
        var targets = new Option<string[]>("--target", () => Array.Empty<string>(), "Targets included by the workspace");
        var json = new Option<bool>("--json", "Emit a JSON result");
        command.AddArgument(name);
        command.AddOption(path);
        command.AddOption(targets);
        command.AddOption(json);
        command.SetHandler(async context =>
        {
            context.ExitCode = await CreateWorkspaceAsync(
                context.ParseResult.GetValueForArgument(name),
                context.ParseResult.GetValueForOption(path),
                context.ParseResult.GetValueForOption(targets) ?? [],
                context.ParseResult.GetValueForOption(json));
        });
        return command;
    }

    private static Command CreateProjectCommand()
    {
        var command = new Command("project", "Create a project skeleton (add main to game projects before building)");
        var name = new Argument<string>("name");
        var path = new Option<string?>(["--path", "-p"], "Parent directory");
        var template = new Option<string>("--template", () => "console", "Project template (empty, console, game, library)");
        var json = new Option<bool>("--json", "Emit a JSON result");
        command.AddArgument(name);
        command.AddOption(path);
        command.AddOption(template);
        command.AddOption(json);
        command.SetHandler(async context =>
        {
            context.ExitCode = await CreateProjectAsync(
                context.ParseResult.GetValueForArgument(name),
                context.ParseResult.GetValueForOption(path),
                context.ParseResult.GetValueForOption(template)!,
                context.ParseResult.GetValueForOption(json));
        });
        return command;
    }

    private static async Task<int> CreateModuleAsync(
        string name,
        string? destination,
        string type,
        string language,
        IReadOnlyList<string> targets,
        bool json,
        string? projectRoot = null)
    {
        if (!ValidateName(name, out var error) ||
            !Enum.TryParse<ModuleType>(type, true, out var moduleType) ||
            !Enum.TryParse<ModuleLanguage>(language, true, out var moduleLanguage))
        {
            return Fail(error ?? "Invalid module type or language.", json);
        }

        var root = projectRoot ?? Path.GetFullPath(Environment.CurrentDirectory);
        var folder = ResolveDestination(root, destination ?? Path.Combine("Source", name));
        var rulePath = Path.Combine(folder, $"{name}.module.cs");
        var publicPath = Path.Combine(folder, "Public", $"{name}.h");
        var privatePath = Path.Combine(folder, "Private", $"{name}.cpp");
        if (File.Exists(rulePath) || File.Exists(publicPath) || File.Exists(privatePath))
        {
            return Fail("One or more module files already exist.", json);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(publicPath)!);
        Directory.CreateDirectory(Path.GetDirectoryName(privatePath)!);
        var sourceDirectory = Path.GetRelativePath(root, folder).Replace('\\', '/');
        var rule = $$"""
            // {{name}} Module Build Rules

            using PlasmaBuild.Core.Configuration;
            using PlasmaBuild.Core.Rules;

            public class {{name}}Module : ModuleRules
            {
                public {{name}}Module(BuildContext context) : base(context)
                {
                    Type = ModuleType.{{moduleType}};
                    Language = ModuleLanguage.{{moduleLanguage}};
                    SourceDirectory = "{{sourceDirectory}}";

                    PublicIncludePaths.Add("Public");
                    PrivateIncludePaths.Add("Private");

                    CppStandard = CppStandard.Cpp20;
                }
            }
            """;
        await File.WriteAllTextAsync(rulePath, rule);
        await File.WriteAllTextAsync(publicPath, $"// {name} Module\n\n#pragma once\n");
        await File.WriteAllTextAsync(privatePath, $"// {name} Module\n\n#include \"{name}.h\"\n");

        var warnings = new List<string>();
        foreach (var target in targets)
        {
            if (!TryAddListEntry(root, "*.target.cs", target, "ExtraModules", $"{name}Module", out var warning))
            {
                warnings.Add(warning);
            }
        }

        return Succeed("module", name, root, [rulePath, publicPath, privatePath], warnings, json, silent: projectRoot != null);
    }

    private static async Task<int> CreateTargetAsync(
        string name,
        string? destination,
        string type,
        IReadOnlyList<string> modules,
        bool json,
        string? projectRoot = null)
    {
        if (!ValidateName(name, out var error) || !Enum.TryParse<TargetType>(type, true, out var targetType))
        {
            return Fail(error ?? "Invalid target type.", json);
        }

        var root = projectRoot ?? Path.GetFullPath(Environment.CurrentDirectory);
        var folder = ResolveDestination(root, destination ?? ".");
        Directory.CreateDirectory(folder);
        var rulePath = Path.Combine(folder, $"{name}.target.cs");
        if (File.Exists(rulePath))
        {
            return Fail($"Target rule already exists at '{rulePath}'.", json);
        }

        var moduleLines = string.Join(
            Environment.NewLine,
            modules.Select(module => $"        ExtraModules.Add(\"{NormalizeModuleName(module)}\");"));
        if (moduleLines.Length == 0)
        {
            moduleLines = "        // ExtraModules.Add(\"CoreModule\");";
        }

        var rule = $$"""
            // {{name}} Target Build Rules

            using PlasmaBuild.Core.Configuration;
            using PlasmaBuild.Core.Rules;

            public class {{name}}Target : TargetRules
            {
                public {{name}}Target(BuildContext context) : base(context)
                {
                    Type = TargetType.{{targetType}};
                    SupportedPlatforms.Clear();
                    SupportedPlatforms.Add(TargetPlatform.Windows);
                    SupportedPlatforms.Add(TargetPlatform.Mac);

                    UsePCHFiles = true;
                    UseUnityBuild = true;

            {{moduleLines}}
                }
            }
            """;
        await File.WriteAllTextAsync(rulePath, rule);
        return Succeed("target", name, root, [rulePath], [], json, silent: projectRoot != null);
    }

    private static async Task<int> CreateWorkspaceAsync(
        string name,
        string? destination,
        IReadOnlyList<string> targets,
        bool json,
        string? projectRoot = null)
    {
        if (!ValidateName(name, out var error))
        {
            return Fail(error!, json);
        }

        var root = projectRoot ?? Path.GetFullPath(Environment.CurrentDirectory);
        var folder = ResolveDestination(root, destination ?? ".");
        Directory.CreateDirectory(folder);
        var rulePath = Path.Combine(folder, $"{name}.workspace.cs");
        if (File.Exists(rulePath))
        {
            return Fail($"Workspace rule already exists at '{rulePath}'.", json);
        }

        var targetLines = string.Join(
            Environment.NewLine,
            targets.Select(target => $"        TargetNames.Add(\"{NormalizeTargetName(target)}\");"));
        if (targetLines.Length == 0)
        {
            targetLines = "        // TargetNames.Add(\"GameTarget\");";
        }

        var rule = $$"""
            // {{name}} Workspace Build Rules

            using PlasmaBuild.Core.Configuration;
            using PlasmaBuild.Core.Rules;

            public class {{name}}Workspace : WorkspaceRules
            {
                public {{name}}Workspace(BuildContext context) : base(context)
                {
            {{targetLines}}
                }
            }
            """;
        await File.WriteAllTextAsync(rulePath, rule);
        return Succeed("workspace", name, root, [rulePath], [], json, silent: projectRoot != null);
    }

    private static async Task<int> CreateProjectAsync(
        string name,
        string? parentDirectory,
        string template,
        bool json)
    {
        if (!ValidateName(name, out var error))
        {
            return Fail(error!, json);
        }

        var parent = Path.GetFullPath(parentDirectory ?? Environment.CurrentDirectory);
        var projectRoot = Path.Combine(parent, name);
        if (Directory.Exists(projectRoot) && Directory.EnumerateFileSystemEntries(projectRoot).Any())
        {
            return Fail($"Project folder '{projectRoot}' is not empty.", json);
        }

        Directory.CreateDirectory(projectRoot);
        if (!string.Equals(template, "empty", StringComparison.OrdinalIgnoreCase))
        {
            var moduleResult = await CreateModuleAsync(name, null, ModuleType.Runtime.ToString(), ModuleLanguage.Cpp.ToString(), [], true, projectRoot: projectRoot);
            if (moduleResult != 0)
            {
                return moduleResult;
            }

            if (string.Equals(template, "console", StringComparison.OrdinalIgnoreCase))
            {
                var source = Path.Combine(projectRoot, "Source", name, "Private", $"{name}.cpp");
                await File.AppendAllTextAsync(source, "\n#include <cstdio>\n\nint main()\n{\n    std::puts(\"Hello from PlasmaBuild\");\n    return 0;\n}\n");
            }

            var targetType = string.Equals(template, "library", StringComparison.OrdinalIgnoreCase)
                ? TargetType.StaticLibrary.ToString()
                : TargetType.Executable.ToString();
            var targetResult = await CreateTargetAsync(name, null, targetType, [$"{name}Module"], true, projectRoot: projectRoot);
            if (targetResult != 0)
            {
                return targetResult;
            }

            var workspaceResult = await CreateWorkspaceAsync(name, null, [$"{name}Target"], true, projectRoot: projectRoot);
            if (workspaceResult != 0)
            {
                return workspaceResult;
            }
        }

        return Succeed(
            "project",
            name,
            parent,
            Directory.EnumerateFiles(projectRoot, "*", SearchOption.AllDirectories).ToList(),
            [],
            json,
            projectRoot);
    }

    private static string ResolveDestination(string root, string destination)
    {
        var fullPath = Path.GetFullPath(Path.IsPathRooted(destination)
            ? destination
            : Path.Combine(root, destination));
        var relative = Path.GetRelativePath(root, fullPath);
        if (relative == ".." || relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The destination must be inside the active project.");
        }
        return fullPath;
    }

    private static bool TryAddListEntry(
        string root,
        string pattern,
        string ruleName,
        string property,
        string value,
        out string warning)
    {
        var normalizedRuleName = NormalizeTargetName(ruleName);
        foreach (var path in Directory.EnumerateFiles(root, pattern, SearchOption.AllDirectories))
        {
            var content = File.ReadAllText(path);
            if (!content.Contains($"class {normalizedRuleName}", StringComparison.Ordinal) ||
                content.Contains($"{property}.Add(\"{value}\")", StringComparison.Ordinal))
            {
                continue;
            }

            var constructor = content.IndexOf(" : base(context)", StringComparison.Ordinal);
            var body = constructor < 0 ? -1 : content.IndexOf('{', constructor);
            if (body < 0)
            {
                break;
            }

            content = content.Insert(body + 1, $"{Environment.NewLine}        {property}.Add(\"{value}\");");
            File.WriteAllText(path, content);
            warning = string.Empty;
            return true;
        }

        warning = $"Could not safely update target '{ruleName}'. Add '{value}' manually.";
        return false;
    }

    private static string NormalizeModuleName(string name) => name.EndsWith("Module", StringComparison.Ordinal) ? name : $"{name}Module";
    private static string NormalizeTargetName(string name) => name.EndsWith("Target", StringComparison.Ordinal) ? name : $"{name}Target";

    private static bool ValidateName(string name, out string? error)
    {
        if (string.IsNullOrWhiteSpace(name) || !IdentifierRegex().IsMatch(name))
        {
            error = "Names must be valid C# identifiers containing letters, digits, or underscores.";
            return false;
        }
        error = null;
        return true;
    }

    private static int Succeed(
        string kind,
        string name,
        string root,
        IReadOnlyList<string> files,
        IReadOnlyList<string> warnings,
        bool json,
        string? explicitPath = null,
        bool silent = false)
    {
        var result = new
        {
            success = true,
            kind,
            name,
            path = explicitPath ?? files.FirstOrDefault(),
            files = files.Select(file => Path.GetRelativePath(root, file).Replace('\\', '/')),
            warnings
        };
        if (silent)
        {
            return 0;
        }
        if (json)
        {
            Console.WriteLine(JsonSerializer.Serialize(result));
        }
        else
        {
            Console.WriteLine($"Created {kind} '{name}'.");
            foreach (var file in result.files)
            {
                Console.WriteLine($"  {file}");
            }
            foreach (var warning in warnings)
            {
                Console.Error.WriteLine($"Warning: {warning}");
            }
        }
        return 0;
    }

    private static int Fail(string message, bool json)
    {
        if (json)
        {
            Console.WriteLine(JsonSerializer.Serialize(new { success = false, error = message }));
        }
        else
        {
            Console.Error.WriteLine(message);
        }
        return 1;
    }

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex IdentifierRegex();
}
