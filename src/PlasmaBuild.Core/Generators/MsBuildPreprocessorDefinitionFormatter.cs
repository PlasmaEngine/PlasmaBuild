// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

namespace PlasmaBuild.Core.Generators;

/// <summary>
/// Formats preprocessor definitions for MSBuild &lt;PreprocessorDefinitions&gt; so string
/// macros survive MSBuild quoting and reach the compiler correctly.
/// </summary>
public static class MsBuildPreprocessorDefinitionFormatter
{
    /// <summary>
    /// Formats a list of definitions for emission in a vcxproj PreprocessorDefinitions element.
    /// </summary>
    public static string FormatDefinitions(IEnumerable<string> definitions)
    {
        return string.Join(";", definitions.Select(FormatDefinition));
    }

    /// <summary>
    /// Formats a single preprocessor definition for MSBuild.
    /// </summary>
    public static string FormatDefinition(string definition)
    {
        if (string.IsNullOrEmpty(definition))
            return definition;

        // MSBuild metacharacters used in definition lists
        if (definition is "%(PreprocessorDefinitions)")
            return definition;

        var equalsIndex = definition.IndexOf('=');
        if (equalsIndex < 0)
            return definition;

        var name = definition[..equalsIndex];
        var value = NormalizeCppEscapes(definition[(equalsIndex + 1)..]);

        if (value.Contains('"'))
        {
            value = value.Replace("\"", "%22");
        }

        return $"{name}={value}";
    }

    private static string NormalizeCppEscapes(string value)
    {
        return value.Replace("\\\"", "\"", StringComparison.Ordinal);
    }
}
