// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Text.RegularExpressions;

namespace PlasmaBuild.Platforms.Unix;

/// <summary>
/// The host C++ compiler and archiver chosen for a Linux or FreeBSD build.
/// </summary>
/// <param name="CompilerPath">The C++ compiler driver, which also links.</param>
/// <param name="IsClang">Whether the driver is Clang (otherwise it is treated as GCC).</param>
/// <param name="Version">The compiler version, or null when it could not be read.</param>
/// <param name="ArchiverPath">The static library archiver.</param>
public sealed record HostCompiler(string CompilerPath, bool IsClang, string? Version, string ArchiverPath);

/// <summary>
/// Picks the host C++ compiler and archiver on Linux and FreeBSD. The <c>CXX</c>, <c>CC</c> and <c>AR</c> environment
/// variables win over detection, as they do for make and CMake.
/// </summary>
public static partial class HostCompilerSelection
{
    // Compiler launchers that may precede the compiler in CXX or CC; the build runs the compiler itself.
    private static readonly HashSet<string> Launchers = new(StringComparer.Ordinal) { "ccache", "sccache", "distcc", "icecc" };

    /// <summary>
    /// Chooses the compiler: the one <c>CXX</c> names, else the C++ driver matching <c>CC</c>, else the first of
    /// <paramref name="defaultCompilers"/> that is installed. A compiler the environment names but that cannot be
    /// found is still used, so the build reports it missing instead of quietly building with another one.
    /// </summary>
    /// <param name="getVariable">Reads an environment variable.</param>
    /// <param name="findTool">Resolves a program name through PATH, or checks a path; null when it does not exist.</param>
    /// <param name="getVersionLine">Runs the compiler with <c>--version</c> and returns the first line, or null.</param>
    /// <param name="defaultCompilers">Program names or paths to try, in order of preference, when the environment names none.</param>
    /// <returns>The selected compiler, or null when none is named and none of the defaults is installed.</returns>
    public static HostCompiler? Select(
        Func<string, string?> getVariable,
        Func<string, string?> findTool,
        Func<string, string?> getVersionLine,
        IEnumerable<string> defaultCompilers)
    {
        var requested = GetRequestedCompiler(getVariable);
        var compiler = requested != null
            ? findTool(requested) ?? requested
            : defaultCompilers.Select(findTool).FirstOrDefault(path => path != null);
        if (compiler == null) return null;

        var versionLine = getVersionLine(compiler);
        var isClang = IsClang(compiler, versionLine);
        var archiver = GetCommand(getVariable("AR")) is { } ar
            ? findTool(ar) ?? ar
            : GetArchiverCandidates(compiler, isClang).Select(findTool).FirstOrDefault(path => path != null) ?? "ar";

        return new HostCompiler(compiler, isClang, ParseVersion(versionLine), archiver);
    }

    /// <summary>
    /// The C++ compiler the environment asks for: <c>CXX</c>, or the C++ driver matching <c>CC</c>; null when neither is set.
    /// </summary>
    public static string? GetRequestedCompiler(Func<string, string?> getVariable) =>
        GetCommand(getVariable("CXX")) ?? (GetCommand(getVariable("CC")) is { } cc ? GetCxxDriver(cc) : null);

    /// <summary>
    /// The C++ driver that matches a C compiler, such as <c>clang++-18</c> for <c>clang-18</c>, <c>g++-13</c> for
    /// <c>gcc-13</c> or <c>c++</c> for <c>cc</c>. A C driver does not link the C++ standard library, so C++ targets
    /// need its C++ counterpart. Names without a known counterpart are returned unchanged.
    /// </summary>
    public static string GetCxxDriver(string cCompiler)
    {
        var nameStart = cCompiler.LastIndexOf('/') + 1;
        var directory = cCompiler[..nameStart];
        var name = cCompiler[nameStart..];
        if (CxxDriverName().IsMatch(name)) return cCompiler;

        var match = CDriverName().Match(name);
        if (!match.Success) return cCompiler;

        var cxx = match.Groups["driver"].Value switch
        {
            "clang" => "clang++",
            "gcc" => "g++",
            _ => "c++"
        };
        return directory + match.Groups["prefix"].Value + cxx + match.Groups["suffix"].Value;
    }

    /// <summary>
    /// Whether a compiler is Clang, from its <c>--version</c> banner when available and otherwise from its name.
    /// Generic names such as <c>c++</c> may be either compiler, so the banner decides.
    /// </summary>
    public static bool IsClang(string compiler, string? versionLine) =>
        versionLine != null
            ? versionLine.Contains("clang", StringComparison.OrdinalIgnoreCase)
            : compiler[(compiler.LastIndexOf('/') + 1)..].Contains("clang", StringComparison.Ordinal);

    /// <summary>
    /// Archivers to try for a compiler, best first. GCC uses <c>gcc-ar</c>, which loads the LTO plugin so archives
    /// of link-time optimized objects get a symbol table; Clang uses <c>llvm-ar</c>. Versioned compilers prefer the
    /// archiver with the same version suffix.
    /// </summary>
    public static IReadOnlyList<string> GetArchiverCandidates(string compiler, bool isClang)
    {
        var name = compiler[(compiler.LastIndexOf('/') + 1)..];
        var match = CxxDriverName().Match(name);
        var prefix = match.Success ? match.Groups["prefix"].Value : "";
        var suffix = match.Success ? match.Groups["suffix"].Value : "";
        string[] candidates = isClang
            ? [$"llvm-ar{suffix}", "llvm-ar", "ar"]
            : [$"{prefix}gcc-ar{suffix}", $"{prefix}gcc-ar", $"{prefix}ar", "gcc-ar", "ar"];
        return candidates.Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// The version number in a compiler's <c>--version</c> banner, such as <c>17.0.6</c>.
    /// </summary>
    public static string? ParseVersion(string? versionLine) =>
        versionLine != null && VersionNumber().Match(versionLine) is { Success: true } match ? match.Value : null;

    // CXX and CC may hold a launcher such as ccache and options after the compiler; only the compiler is kept.
    private static string? GetCommand(string? value) =>
        value?.Split(' ', '\t').FirstOrDefault(word =>
            word.Length > 0 && !word.StartsWith('-') && !Launchers.Contains(word[(word.LastIndexOf('/') + 1)..]));

    [GeneratedRegex(@"^(?<prefix>(?:.*-)?)(?<driver>clang|gcc|cc)(?<suffix>(?:-[0-9][0-9.]*)?)$")]
    private static partial Regex CDriverName();

    [GeneratedRegex(@"^(?<prefix>(?:.*-)?)(?<driver>clang\+\+|g\+\+|c\+\+)(?<suffix>(?:-[0-9][0-9.]*)?)$")]
    private static partial Regex CxxDriverName();

    [GeneratedRegex(@"\d+\.\d+(\.\d+)?")]
    private static partial Regex VersionNumber();
}
