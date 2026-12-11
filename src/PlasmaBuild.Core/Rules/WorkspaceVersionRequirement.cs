// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Reflection;
using System.Text.Json;

namespace PlasmaBuild.Core.Rules;

/// <summary>
/// The PlasmaBuild version that a workspace declares it needs, read from <c>plasmabuild.json</c> before any rule
/// file is compiled, so that an older PlasmaBuild reports the version it lacks instead of failing to compile
/// rules that use newer APIs.
/// </summary>
/// <remarks>
/// <code>
/// { "minimumVersion": "0.1.0-preview.31" }
/// </code>
/// The file is looked up in the rules directory and then in each parent directory; the nearest one applies.
/// </remarks>
public static class WorkspaceVersionRequirement
{
    /// <summary>
    /// Name of the workspace settings file.
    /// </summary>
    public const string FileName = "plasmabuild.json";

    /// <summary>
    /// Finds the nearest <see cref="FileName"/> at or above <paramref name="directory"/>, or null.
    /// </summary>
    public static string? FindFile(string directory)
    {
        for (var current = new DirectoryInfo(Path.GetFullPath(directory)); current != null; current = current.Parent)
        {
            var candidate = Path.Combine(current.FullName, FileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>
    /// Reads the minimum version from a settings file. Returns null when the file does not declare one.
    /// </summary>
    /// <exception cref="RuleCompilationException">The file is not valid JSON, or the version is not a semantic version.</exception>
    public static SemanticVersion? ReadMinimumVersion(string settingsFile)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(File.ReadAllText(settingsFile), new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true
            });
        }
        catch (JsonException exception)
        {
            throw new RuleCompilationException($"{settingsFile}({exception.LineNumber + 1},{exception.BytePositionInLine + 1}): error PB1012: {exception.Message}", []);
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object ||
                !document.RootElement.TryGetProperty("minimumVersion", out var property) ||
                property.ValueKind == JsonValueKind.Null)
            {
                return null;
            }

            var text = property.ValueKind == JsonValueKind.String ? property.GetString() : property.GetRawText();
            return SemanticVersion.TryParse(text, out var version)
                ? version
                : throw new RuleCompilationException(
                    $"{settingsFile}: error PB1012: minimumVersion '{text}' is not a semantic version such as 0.1.0 or 0.1.0-preview.31.", []);
        }
    }

    /// <summary>
    /// Throws when the workspace at <paramref name="directory"/> needs a newer PlasmaBuild than <paramref name="currentVersion"/>.
    /// </summary>
    /// <exception cref="RuleCompilationException">The requirement is not met or the settings file is invalid.</exception>
    public static void EnsureSatisfied(string directory, string? currentVersion = null)
    {
        if (FindFile(directory) is not { } settingsFile || ReadMinimumVersion(settingsFile) is not { } minimum)
        {
            return;
        }

        currentVersion ??= PlasmaBuildVersion.Current;
        if (SemanticVersion.TryParse(currentVersion, out var current) && current.CompareTo(minimum) < 0)
        {
            throw new RuleCompilationException(
                $"This workspace requires PlasmaBuild {minimum} or newer ({settingsFile}), but this is PlasmaBuild {current}. " +
                "Update PlasmaBuild, for example with 'dotnet tool update --global PlasmaBuild.CLI --prerelease'.", []);
        }
    }

    /// <summary>
    /// Text appended to a rule compilation failure whose errors suggest the rules use APIs this PlasmaBuild
    /// does not have. Empty when the errors do not look like that.
    /// </summary>
    public static string DescribeCompileFailure(string directory, IEnumerable<string> errorIds, string? currentVersion = null)
    {
        // Unknown types, members, namespaces, names or overloads: what using a newer API looks like.
        string[] missingApiErrors = ["CS0103", "CS0117", "CS0234", "CS0246", "CS1061", "CS1501", "CS1739", "CS7036"];
        if (!errorIds.Any(missingApiErrors.Contains))
        {
            return string.Empty;
        }

        currentVersion ??= PlasmaBuildVersion.Current;
        var settingsFile = FindFile(directory);
        var minimum = settingsFile == null ? null : ReadMinimumVersion(settingsFile);
        return minimum == null
            ? $"\nThe rules may use APIs that PlasmaBuild {currentVersion} lacks. If they need a newer PlasmaBuild, update it, " +
              $"and declare the version in {FileName} ({{ \"minimumVersion\": \"x.y.z\" }}) so older versions say so."
            : $"\nThis workspace requires PlasmaBuild {minimum} or newer; this is PlasmaBuild {currentVersion}.";
    }
}

/// <summary>
/// The running PlasmaBuild version, used for workspace version requirements.
/// </summary>
public static class PlasmaBuildVersion
{
    private static string? _current;

    /// <summary>
    /// The PlasmaBuild version. The command-line tool sets it to its own version; otherwise it is the version of
    /// the PlasmaBuild.Core assembly.
    /// </summary>
    public static string Current
    {
        get => _current ??= FromAssembly(typeof(PlasmaBuildVersion).Assembly);
        set => _current = value;
    }

    /// <summary>
    /// The informational version of an assembly without build metadata.
    /// </summary>
    public static string FromAssembly(Assembly assembly)
    {
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString(3)
            ?? "0.0.0";
        var metadata = version.IndexOf('+');
        return metadata < 0 ? version : version[..metadata];
    }
}

/// <summary>
/// A semantic version (https://semver.org): <c>major.minor.patch[-prerelease][+build]</c>.
/// Build metadata is ignored when comparing.
/// </summary>
public sealed record SemanticVersion(int Major, int Minor, int Patch, IReadOnlyList<string> Prerelease) : IComparable<SemanticVersion>
{
    /// <summary>
    /// Parses a version. A missing minor or patch number is read as 0.
    /// </summary>
    public static bool TryParse(string? text, out SemanticVersion version)
    {
        version = new SemanticVersion(0, 0, 0, []);
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var value = text.Trim().TrimStart('v', 'V');
        var metadata = value.IndexOf('+');
        if (metadata >= 0)
        {
            value = value[..metadata];
        }

        var prereleaseStart = value.IndexOf('-');
        var core = prereleaseStart < 0 ? value : value[..prereleaseStart];
        var prerelease = prereleaseStart < 0 ? [] : value[(prereleaseStart + 1)..].Split('.');
        if (prerelease.Any(identifier => identifier.Length == 0 || !identifier.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')))
        {
            return false;
        }

        var numbers = core.Split('.');
        if (numbers.Length is < 1 or > 3)
        {
            return false;
        }

        var parsed = new int[3];
        for (var i = 0; i < numbers.Length; i++)
        {
            if (numbers[i].Length == 0 || !numbers[i].All(char.IsAsciiDigit) || !int.TryParse(numbers[i], out parsed[i]))
            {
                return false;
            }
        }

        version = new SemanticVersion(parsed[0], parsed[1], parsed[2], prerelease);
        return true;
    }

    /// <summary>
    /// Semantic version precedence: numbers compare numerically, a prerelease is lower than its release, and
    /// prerelease identifiers compare numerically when both are numbers and by ordinal text otherwise, with
    /// numbers lower than text and a shorter list lower when all shared identifiers are equal.
    /// </summary>
    public int CompareTo(SemanticVersion? other)
    {
        if (other is null) return 1;

        var result = Major.CompareTo(other.Major);
        if (result == 0) result = Minor.CompareTo(other.Minor);
        if (result == 0) result = Patch.CompareTo(other.Patch);
        if (result != 0) return result;

        // A prerelease is lower than the release with the same numbers.
        if (Prerelease.Count == 0 || other.Prerelease.Count == 0)
        {
            return (Prerelease.Count == 0, other.Prerelease.Count == 0) switch
            {
                (true, true) => 0,
                (true, false) => 1,
                _ => -1
            };
        }

        for (var i = 0; i < Math.Min(Prerelease.Count, other.Prerelease.Count); i++)
        {
            var left = Prerelease[i];
            var right = other.Prerelease[i];
            var leftIsNumber = left.All(char.IsAsciiDigit);
            var rightIsNumber = right.All(char.IsAsciiDigit);
            result = (leftIsNumber, rightIsNumber) switch
            {
                (true, true) => CompareNumbers(left, right),
                (true, false) => -1,
                (false, true) => 1,
                _ => string.CompareOrdinal(left, right)
            };
            if (result != 0) return Math.Sign(result);
        }

        return Prerelease.Count.CompareTo(other.Prerelease.Count);
    }

    private static int CompareNumbers(string left, string right)
    {
        left = left.TrimStart('0');
        right = right.TrimStart('0');
        return left.Length != right.Length ? left.Length.CompareTo(right.Length) : string.CompareOrdinal(left, right);
    }

    public override string ToString() =>
        Prerelease.Count == 0 ? $"{Major}.{Minor}.{Patch}" : $"{Major}.{Minor}.{Patch}-{string.Join('.', Prerelease)}";

    public bool Equals(SemanticVersion? other) => other is not null && CompareTo(other) == 0;

    public override int GetHashCode() => HashCode.Combine(Major, Minor, Patch, string.Join('.', Prerelease));
}
