// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Text.Json;
using System.Text.Json.Serialization;

namespace PlasmaBuild.Core.Platforms;

/// <summary>
/// Contents of a plugin's <c>plasmabuild-platform.json</c> manifest.
/// </summary>
public sealed class PlatformPluginManifest
{
    /// <summary>
    /// File name of the manifest inside a plugin folder.
    /// </summary>
    public const string FileName = "plasmabuild-platform.json";

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    /// <summary>
    /// Unique plugin identifier, e.g. <c>Sample.SampleDevice</c>.
    /// </summary>
    [JsonPropertyName("id")]
    public string Id { get; init; } = "";

    /// <summary>
    /// Plugin version.
    /// </summary>
    [JsonPropertyName("version")]
    public string Version { get; init; } = "";

    /// <summary>
    /// Version of <see cref="PlatformPluginApi"/> the plugin was built against, e.g. <c>1.0</c>.
    /// </summary>
    [JsonPropertyName("pluginApiVersion")]
    public string PluginApiVersion { get; init; } = "";

    /// <summary>
    /// Assembly file containing <see cref="IPlatformPlugin"/> implementations, relative to the manifest.
    /// </summary>
    [JsonPropertyName("entryAssembly")]
    public string EntryAssembly { get; init; } = "";

    /// <summary>
    /// Platform identifiers the plugin provides. Used for diagnostics before the plugin is loaded.
    /// </summary>
    [JsonPropertyName("platforms")]
    public List<string> Platforms { get; init; } = [];

    /// <summary>
    /// Reads and validates a manifest file.
    /// </summary>
    /// <exception cref="InvalidDataException">The manifest is malformed or incomplete.</exception>
    public static PlatformPluginManifest Load(string path)
    {
        PlatformPluginManifest? manifest;
        try
        {
            manifest = JsonSerializer.Deserialize<PlatformPluginManifest>(File.ReadAllText(path), SerializerOptions);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"'{path}' is not valid JSON: {exception.Message}", exception);
        }

        if (manifest == null)
        {
            throw new InvalidDataException($"'{path}' is empty.");
        }

        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(manifest.Id)) missing.Add("id");
        if (string.IsNullOrWhiteSpace(manifest.Version)) missing.Add("version");
        if (string.IsNullOrWhiteSpace(manifest.PluginApiVersion)) missing.Add("pluginApiVersion");
        if (string.IsNullOrWhiteSpace(manifest.EntryAssembly)) missing.Add("entryAssembly");
        if (missing.Count > 0)
        {
            throw new InvalidDataException($"'{path}' is missing required fields: {string.Join(", ", missing)}.");
        }

        if (!System.Version.TryParse(manifest.PluginApiVersion, out _))
        {
            throw new InvalidDataException(
                $"'{path}' has an invalid pluginApiVersion '{manifest.PluginApiVersion}'. Use the form 'major.minor'.");
        }

        return manifest;
    }

    /// <summary>
    /// Parsed <see cref="PluginApiVersion"/>.
    /// </summary>
    [JsonIgnore]
    public Version ApiVersion => System.Version.Parse(PluginApiVersion);
}
