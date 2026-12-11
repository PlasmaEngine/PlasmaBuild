// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Text.Json;
using System.Text.Json.Serialization;
using PlasmaBuild.Core.Platforms;

namespace PlasmaBuild.Core.Configuration;

/// <summary>
/// Target platform for compilation.
/// </summary>
/// <remarks>
/// Platforms are open-ended identifiers rather than a closed enum so platform plugins can
/// register additional targets (for example NDA console platforms) without changes to the
/// main codebase. Comparison is case-insensitive.
/// </remarks>
[JsonConverter(typeof(TargetPlatformJsonConverter))]
public readonly struct TargetPlatform : IEquatable<TargetPlatform>, IComparable<TargetPlatform>
{
    private const string UnknownName = "Unknown";
    private readonly string? _name;

    public static readonly TargetPlatform Unknown = new(UnknownName);
    public static readonly TargetPlatform Windows = new("Windows");
    public static readonly TargetPlatform Linux = new("Linux");
    public static readonly TargetPlatform FreeBSD = new("FreeBSD");
    public static readonly TargetPlatform Android = new("Android");
    public static readonly TargetPlatform iOS = new("iOS");
    public static readonly TargetPlatform Mac = new("Mac");
    public static readonly TargetPlatform WebAssembly = new("WebAssembly");

    /// <summary>
    /// Platforms that ship with PlasmaBuild.
    /// </summary>
    public static IReadOnlyList<TargetPlatform> BuiltIn { get; } = [Windows, Linux, FreeBSD, Android, iOS, Mac, WebAssembly];

    private TargetPlatform(string name)
    {
        _name = name;
    }

    /// <summary>
    /// Platform identifier, e.g. <c>Windows</c>.
    /// </summary>
    public string Name => _name ?? UnknownName;

    /// <summary>
    /// Creates a platform identifier from a name. The platform does not need to be registered.
    /// </summary>
    /// <exception cref="ArgumentException">The name is not a valid identifier.</exception>
    public static TargetPlatform FromName(string name)
    {
        if (!IsValidName(name))
        {
            throw new ArgumentException(
                $"'{name}' is not a valid platform name. Use letters, digits and underscores, starting with a letter.",
                nameof(name));
        }

        return PlatformRegistry.TryGet(name, out var descriptor) ? descriptor.Platform : new TargetPlatform(name);
    }

    /// <summary>
    /// Parses a registered platform name (case-insensitive). Unregistered platforms, for example
    /// a console whose plugin is not installed, are rejected.
    /// </summary>
    public static bool TryParse(string? value, out TargetPlatform platform)
    {
        if (value != null && PlatformRegistry.TryGet(value.Trim(), out var descriptor))
        {
            platform = descriptor.Platform;
            return true;
        }

        platform = Unknown;
        return false;
    }

    /// <summary>
    /// Whether a name can be used as a platform identifier.
    /// </summary>
    public static bool IsValidName(string? name)
    {
        return !string.IsNullOrEmpty(name) &&
            char.IsAsciiLetter(name[0]) &&
            name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');
    }

    public bool Equals(TargetPlatform other) =>
        string.Equals(Name, other.Name, StringComparison.OrdinalIgnoreCase);

    public override bool Equals(object? obj) => obj is TargetPlatform other && Equals(other);

    public override int GetHashCode() => StringComparer.OrdinalIgnoreCase.GetHashCode(Name);

    public int CompareTo(TargetPlatform other) =>
        StringComparer.OrdinalIgnoreCase.Compare(Name, other.Name);

    public override string ToString() => Name;

    public static bool operator ==(TargetPlatform left, TargetPlatform right) => left.Equals(right);

    public static bool operator !=(TargetPlatform left, TargetPlatform right) => !left.Equals(right);
}

/// <summary>
/// Serializes <see cref="TargetPlatform"/> as its name.
/// </summary>
public sealed class TargetPlatformJsonConverter : JsonConverter<TargetPlatform>
{
    public override TargetPlatform Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var value = reader.GetString();
        return value != null && TargetPlatform.IsValidName(value)
            ? TargetPlatform.FromName(value)
            : TargetPlatform.Unknown;
    }

    public override void Write(Utf8JsonWriter writer, TargetPlatform value, JsonSerializerOptions options)
    {
        writer.WriteStringValue(value.Name);
    }
}
