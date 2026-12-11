// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Text;
using System.Text.Json;

namespace PlasmaBuild.Core.Graph;

/// <summary>
/// Format of the header dependency file a compiler writes next to an object file.
/// </summary>
public enum CompilerDependencyFormat
{
    MsvcJson,
    Make
}

internal static class CompilerDependencyFile
{
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    /// <summary>
    /// Reads the files a compiler reported for one translation unit. Fails when the report is missing,
    /// unreadable or lists a file that no longer exists.
    /// </summary>
    /// <param name="path">The dependency file the compiler wrote.</param>
    /// <param name="format">The dependency file's format.</param>
    /// <param name="workingDirectory">The directory relative reported paths are resolved against.</param>
    /// <param name="dependencies">The full paths of the reported files.</param>
    /// <param name="fileExists">
    /// Checks whether a reported (full) path exists. A build passes a cached check, because the same headers
    /// are reported by many translation units.
    /// </param>
    public static bool TryRead(
        string path,
        CompilerDependencyFormat format,
        string workingDirectory,
        out IReadOnlyList<string> dependencies,
        Func<string, bool>? fileExists = null)
    {
        fileExists ??= File.Exists;
        dependencies = [];
        if (!File.Exists(path))
        {
            return false;
        }

        try
        {
            var parsed = format switch
            {
                CompilerDependencyFormat.MsvcJson => ReadMsvcJson(path),
                CompilerDependencyFormat.Make => ReadMakeFile(path),
                _ => []
            };

            var normalized = parsed
                .Where(candidate => !string.IsNullOrWhiteSpace(candidate))
                .Select(candidate => Path.IsPathRooted(candidate)
                    ? Path.GetFullPath(candidate)
                    : Path.GetFullPath(candidate, workingDirectory))
                .Distinct(PathComparer)
                .ToList();

            if (normalized.Count == 0 || normalized.Any(candidate => !fileExists(candidate)))
            {
                return false;
            }

            dependencies = normalized;
            return true;
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or JsonException or
            ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>
    /// Writes a dependency file listing <paramref name="dependencies"/>, the first being the source file, in a form
    /// <see cref="TryRead"/> reads back. Used when a cached object is restored without running the compiler.
    /// </summary>
    public static void Write(
        string path,
        CompilerDependencyFormat format,
        string target,
        IReadOnlyList<string> dependencies)
    {
        var content = format switch
        {
            CompilerDependencyFormat.MsvcJson => JsonSerializer.Serialize(new
            {
                Version = "1.2",
                Data = new
                {
                    Source = dependencies.Count > 0 ? dependencies[0] : string.Empty,
                    ProvidedModule = string.Empty,
                    Includes = dependencies.Skip(1).ToArray(),
                    ImportedModules = Array.Empty<string>(),
                    ImportedHeaderUnits = Array.Empty<string>()
                }
            }),
            CompilerDependencyFormat.Make =>
                $"{EscapeMake(target)}:{string.Concat(dependencies.Select(dependency => $" \\\n  {EscapeMake(dependency)}"))}\n",
            _ => throw new ArgumentOutOfRangeException(nameof(format))
        };

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temporaryPath = $"{path}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(temporaryPath, content);
        File.Move(temporaryPath, path, overwrite: true);
    }

    private static string EscapeMake(string path)
    {
        var escaped = new StringBuilder(path.Length);
        for (var index = 0; index < path.Length; index++)
        {
            var character = path[index];
            if (character is ' ' or '\t' or '#')
            {
                escaped.Append('\\');
            }
            else if (character == '\\' && index + 1 < path.Length &&
                     (char.IsWhiteSpace(path[index + 1]) || path[index + 1] is '\\' or '#' or ':'))
            {
                // The reader treats a backslash before these characters as an escape.
                escaped.Append('\\');
            }

            escaped.Append(character);
        }

        return escaped.ToString();
    }

    private static IReadOnlyList<string> ReadMsvcJson(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var dependencies = new List<string>();
        CollectJsonDependencies(document.RootElement, dependencies);
        return dependencies;
    }

    private static void CollectJsonDependencies(JsonElement element, List<string> dependencies)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    if (property.NameEquals("Source") && property.Value.ValueKind == JsonValueKind.String)
                    {
                        dependencies.Add(property.Value.GetString()!);
                    }
                    else if (property.NameEquals("Includes") && property.Value.ValueKind == JsonValueKind.Array)
                    {
                        dependencies.AddRange(property.Value.EnumerateArray()
                            .Where(item => item.ValueKind == JsonValueKind.String)
                            .Select(item => item.GetString()!));
                    }
                    else
                    {
                        CollectJsonDependencies(property.Value, dependencies);
                    }
                }
                break;

            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    CollectJsonDependencies(item, dependencies);
                }
                break;
        }
    }

    private static IReadOnlyList<string> ReadMakeFile(string path)
    {
        var content = File.ReadAllText(path)
            .Replace("\\\r\n", string.Empty, StringComparison.Ordinal)
            .Replace("\\\n", string.Empty, StringComparison.Ordinal);
        var separator = FindDependencySeparator(content);
        if (separator < 0)
        {
            return [];
        }

        var dependencies = new List<string>();
        var token = new StringBuilder();
        var dependencyContent = content.AsSpan(separator + 1);
        for (var index = 0; index < dependencyContent.Length; index++)
        {
            var character = dependencyContent[index];

            if (character == '\\')
            {
                if (index + 1 < dependencyContent.Length &&
                    (char.IsWhiteSpace(dependencyContent[index + 1]) ||
                     dependencyContent[index + 1] is '\\' or '#' or ':'))
                {
                    token.Append(dependencyContent[++index]);
                }
                else
                {
                    token.Append(character);
                }
                continue;
            }

            if (char.IsWhiteSpace(character))
            {
                AddToken(dependencies, token);
                continue;
            }

            token.Append(character);
        }

        AddToken(dependencies, token);
        return dependencies;
    }

    private static int FindDependencySeparator(string content)
    {
        for (var index = 0; index < content.Length; index++)
        {
            if (content[index] == ':' &&
                (index + 1 == content.Length || char.IsWhiteSpace(content[index + 1])))
            {
                return index;
            }
        }

        return -1;
    }

    private static void AddToken(List<string> dependencies, StringBuilder token)
    {
        if (token.Length == 0)
        {
            return;
        }

        dependencies.Add(token.ToString());
        token.Clear();
    }
}
