// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Configuration;

namespace PlasmaBuild.Core.Toolchains;

/// <summary>
/// Arguments for the Windows resource compiler (<c>rc.exe</c>), which turns a <c>.rc</c> script into a <c>.res</c>
/// file that the linker embeds. rc.exe takes no response files, so include folders go through the <c>INCLUDE</c>
/// environment variable and the command line holds only the target's and module's own definitions.
/// </summary>
public static class WindowsResourceCompiler
{
    /// <summary>
    /// Arguments that compile <paramref name="resourceFile"/> into <paramref name="outputFile"/>. Paths inside the
    /// script are resolved from the action's working folder, the script's own folder.
    /// </summary>
    public static IReadOnlyList<string> GetArguments(string resourceFile, string outputFile, IEnumerable<string> definitions) =>
    [
        "/nologo",
        $"/fo \"{outputFile}\"",
        .. definitions.Select(definition => $"/d{definition}"),
        $"\"{resourceFile}\""
    ];

    /// <summary>
    /// Definitions every resource script gets for a configuration: <c>_DEBUG</c> in Debug and <c>NDEBUG</c> in
    /// Release and Shipping, as resource scripts written for Visual Studio expect.
    /// </summary>
    public static IEnumerable<string> GetConfigurationDefinitions(BuildConfiguration configuration) =>
        configuration == BuildConfiguration.Debug ? ["_DEBUG"] : ConfigurationFlags.GetDefinitions(configuration);

    /// <summary>
    /// The <c>INCLUDE</c> search path: the module's include folders, then the toolchain's (the Windows SDK headers
    /// such as <c>winres.h</c>).
    /// </summary>
    public static string GetIncludePath(IEnumerable<string> includePaths, string? toolchainInclude) =>
        string.Join(";", includePaths.Concat(string.IsNullOrEmpty(toolchainInclude) ? [] : [toolchainInclude]));
}
