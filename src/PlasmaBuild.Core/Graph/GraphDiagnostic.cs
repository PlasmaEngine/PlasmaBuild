// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

namespace PlasmaBuild.Core.Graph;

/// <summary>
/// A warning found while building an action graph (before anything is compiled), such as a file-local name that
/// two sources of one unity batch both define.
/// </summary>
/// <param name="Code">The stable warning code, such as <c>PB5101</c>.</param>
/// <param name="Message">What is wrong and how to fix it.</param>
/// <param name="File">The file the warning points at, if any.</param>
/// <param name="Line">The 1-based line in <paramref name="File"/>, or 0 when the warning has no line.</param>
public sealed record GraphDiagnostic(string Code, string Message, string? File = null, int Line = 0)
{
    /// <summary>
    /// A file-local name (static, constant or anonymous-namespace definition) defined by two sources of one unity batch.
    /// </summary>
    public const string UnityFileLocalCollision = "PB5101";

    /// <summary>
    /// A macro that one source of a unity batch defines without <c>#undef</c> and a later source defines differently.
    /// </summary>
    public const string UnityMacroRedefinition = "PB5102";

    /// <summary>
    /// One build compiles the same module with different compile settings for different targets.
    /// </summary>
    public const string ModuleSettingsDiffer = "PB5201";

    /// <summary>
    /// Formats the warning in the canonical <c>file(line): warning CODE: message</c> form that IDEs link to the file.
    /// </summary>
    public override string ToString()
    {
        var location = File == null ? "PlasmaBuild" : Line > 0 ? $"{File}({Line})" : File;
        return $"{location}: warning {Code}: {Message}";
    }
}
