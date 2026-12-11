// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Security.Cryptography;
using System.Text;

namespace PlasmaBuild.Core.Graph;

/// <summary>
/// The settings one target compiles a module's sources with: everything that goes into the module's compile
/// commands except the source and object paths. Targets that compile a module with the same settings share its
/// objects; targets with different settings keep them in different folders, named by <see cref="FolderName"/>.
/// </summary>
public sealed class ModuleCompileSettings
{
    private ModuleCompileSettings(string moduleName, IReadOnlyList<KeyValuePair<string, IReadOnlyList<string>>> entries)
    {
        ModuleName = moduleName;
        Entries = entries;

        var content = new StringBuilder("module-settings-v1\n");
        foreach (var (name, values) in entries)
        {
            content.Append(name).Append('\n');
            foreach (var value in values)
            {
                content.Append('\t').Append(value).Append('\n');
            }
        }

        Hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content.ToString())))[..8];
    }

    /// <summary>
    /// The module these settings compile.
    /// </summary>
    public string ModuleName { get; }

    /// <summary>
    /// Each setting by name, in a fixed order. A setting holds a list of values (include paths, definitions,
    /// flags) or a single value.
    /// </summary>
    public IReadOnlyList<KeyValuePair<string, IReadOnlyList<string>>> Entries { get; }

    /// <summary>
    /// A short hash of <see cref="Entries"/>. Equal settings always have the same hash.
    /// </summary>
    public string Hash { get; }

    /// <summary>
    /// The name of the module's intermediate folder for these settings: the module name and the hash.
    /// </summary>
    public string FolderName => $"{ModuleName}-{Hash}";

    /// <summary>
    /// Creates the settings of <paramref name="moduleName"/> from named setting values.
    /// </summary>
    public static ModuleCompileSettings Create(string moduleName, IEnumerable<(string Name, IEnumerable<string> Values)> entries)
    {
        return new ModuleCompileSettings(
            moduleName,
            entries.Select(entry => new KeyValuePair<string, IReadOnlyList<string>>(entry.Name, entry.Values.ToList())).ToList());
    }

    /// <summary>
    /// Describes each setting that differs from <paramref name="other"/>, one line per setting, naming the
    /// targets as <paramref name="name"/> and <paramref name="otherName"/>.
    /// </summary>
    public IReadOnlyList<string> DescribeDifferences(ModuleCompileSettings other, string name, string otherName)
    {
        var otherEntries = other.Entries.ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal);
        var differences = new List<string>();
        foreach (var (setting, values) in Entries)
        {
            var otherValues = otherEntries.GetValueOrDefault(setting) ?? [];
            if (values.SequenceEqual(otherValues, StringComparer.Ordinal))
            {
                continue;
            }

            if (values.Count <= 1 && otherValues.Count <= 1)
            {
                differences.Add($"{setting}: {Show(values)} in '{name}', {Show(otherValues)} in '{otherName}'");
                continue;
            }

            var onlyHere = values.Except(otherValues, StringComparer.Ordinal).ToList();
            var onlyThere = otherValues.Except(values, StringComparer.Ordinal).ToList();
            var parts = new List<string>();
            if (onlyHere.Count > 0)
            {
                parts.Add($"only '{name}' has {string.Join(", ", onlyHere)}");
            }

            if (onlyThere.Count > 0)
            {
                parts.Add($"only '{otherName}' has {string.Join(", ", onlyThere)}");
            }

            differences.Add($"{setting}: {(parts.Count > 0 ? string.Join("; ", parts) : "same values in a different order")}");
        }

        return differences;

        static string Show(IReadOnlyList<string> values) => values.Count == 0 ? "(none)" : values[0];
    }
}
