// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Text.Json;
using System.Text.Json.Serialization;
using PlasmaBuild.Core.Graph;

namespace PlasmaBuild.Core.Generators;

/// <summary>
/// Generates a Clang JSON compilation database from resolved PlasmaBuild compile actions.
/// </summary>
public sealed class CompileCommandsGenerator
{
    private static readonly HashSet<string> SourceExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".c",
        ".cc",
        ".cpp",
        ".cxx",
        ".m",
        ".mm"
    };

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>
    /// Writes <c>compile_commands.json</c> entries for the supplied actions.
    /// </summary>
    /// <returns>The number of unique compilation entries written.</returns>
    public async Task<int> GenerateAsync(
        IEnumerable<BuildAction> actions,
        string outputPath,
        CancellationToken ct = default)
    {
        var entries = actions
            .Where(action => action.Type == ActionType.Compile)
            .Select(CreateEntry)
            .Where(entry => entry != null)
            .Cast<CompileCommandEntry>()
            .GroupBy(CreateEntryKey, StringComparer.Ordinal)
            .Select(group => group.First())
            .OrderBy(entry => entry.File, StringComparer.Ordinal)
            .ThenBy(entry => entry.Directory, StringComparer.Ordinal)
            .ThenBy(entry => string.Join('\0', entry.Arguments), StringComparer.Ordinal)
            .ToList();

        var fullOutputPath = Path.GetFullPath(outputPath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullOutputPath)!);

        var json = JsonSerializer.Serialize(entries, SerializerOptions) + Environment.NewLine;
        if (!File.Exists(fullOutputPath) || await File.ReadAllTextAsync(fullOutputPath, ct) != json)
        {
            await File.WriteAllTextAsync(fullOutputPath, json, ct);
        }

        return entries.Count;
    }

    /// <summary>
    /// The source file and fully expanded compiler arguments (response files inlined) of a compile action,
    /// or null for actions without a C-family source, such as PCH generation from a header.
    /// </summary>
    public static (string SourceFile, IReadOnlyList<string> Arguments)? ReadCompileCommand(BuildAction action)
    {
        var entry = action.Type == ActionType.Compile ? CreateEntry(action) : null;
        return entry == null ? null : (entry.File, entry.Arguments);
    }

    private static CompileCommandEntry? CreateEntry(BuildAction action)
    {
        var sourceFile = action.Inputs
            .Select(input => input.Path)
            .FirstOrDefault(path => SourceExtensions.Contains(Path.GetExtension(path)));

        if (sourceFile == null)
        {
            return null;
        }

        var directory = Path.GetFullPath(action.WorkingDirectory);
        var arguments = ExpandCommandArguments(action.CommandLine, directory);
        if (arguments.Count == 0)
        {
            return null;
        }

        var output = action.Outputs.FirstOrDefault()?.Path;
        return new CompileCommandEntry
        {
            Directory = directory,
            File = GetFullPath(sourceFile, directory),
            Arguments = arguments,
            Output = output == null ? null : GetFullPath(output, directory)
        };
    }

    private static IReadOnlyList<string> ExpandCommandArguments(string commandLine, string workingDirectory)
    {
        var commandArguments = SplitArguments(commandLine);
        var expanded = new List<string>();

        foreach (var argument in commandArguments)
        {
            if (!argument.StartsWith('@') || argument.Length == 1)
            {
                expanded.Add(argument);
                continue;
            }

            var responseFile = argument[1..];
            if (!Path.IsPathRooted(responseFile))
            {
                responseFile = Path.Combine(workingDirectory, responseFile);
            }

            if (!File.Exists(responseFile))
            {
                expanded.Add(argument);
                continue;
            }

            foreach (var line in File.ReadLines(responseFile))
            {
                expanded.AddRange(SplitArguments(line));
            }
        }

        return expanded;
    }

    internal static IReadOnlyList<string> SplitArguments(string commandLine)
    {
        var result = new List<string>();
        var current = new System.Text.StringBuilder();
        var inQuotes = false;

        for (var index = 0; index < commandLine.Length; index++)
        {
            var ch = commandLine[index];

            if (ch == '\\')
            {
                var slashStart = index;
                while (index < commandLine.Length && commandLine[index] == '\\')
                {
                    index++;
                }

                var slashCount = index - slashStart;
                if (index < commandLine.Length && commandLine[index] == '"')
                {
                    current.Append('\\', slashCount / 2);
                    if (slashCount % 2 == 0)
                    {
                        inQuotes = !inQuotes;
                    }
                    else
                    {
                        current.Append('"');
                    }
                }
                else
                {
                    current.Append('\\', slashCount);
                    index--;
                }

                continue;
            }

            if (ch == '"')
            {
                inQuotes = !inQuotes;
                continue;
            }

            if (char.IsWhiteSpace(ch) && !inQuotes)
            {
                AddCurrentArgument(result, current);
                continue;
            }

            current.Append(ch);
        }

        AddCurrentArgument(result, current);
        return result;
    }

    private static void AddCurrentArgument(List<string> result, System.Text.StringBuilder current)
    {
        if (current.Length == 0)
        {
            return;
        }

        result.Add(current.ToString());
        current.Clear();
    }

    private static string GetFullPath(string path, string workingDirectory)
    {
        return Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(workingDirectory, path));
    }

    private static string CreateEntryKey(CompileCommandEntry entry)
    {
        return $"{entry.Directory}\0{entry.File}\0{string.Join('\0', entry.Arguments)}";
    }

    private sealed class CompileCommandEntry
    {
        [JsonPropertyName("directory")]
        public required string Directory { get; init; }

        [JsonPropertyName("file")]
        public required string File { get; init; }

        [JsonPropertyName("arguments")]
        public required IReadOnlyList<string> Arguments { get; init; }

        [JsonPropertyName("output")]
        public string? Output { get; init; }
    }
}
