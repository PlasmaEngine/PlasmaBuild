// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

namespace PlasmaBuild.Core.Rules;

/// <summary>
/// The runtime dependencies of a target or module: the names of modules that must be built with it (the list
/// itself) and the files staged next to the target's output (<see cref="Files"/>).
/// </summary>
/// <remarks>
/// Sources are relative to the project root (or absolute); destinations are relative to the output directory of the
/// target that builds the module. Each staged file becomes a copy action that runs only when the source changes or
/// the copy is missing.
/// </remarks>
public sealed class RuntimeDependencyList : List<string>
{
    private readonly List<RuntimeFile> _files = [];

    /// <summary>
    /// Files, directories and globs staged next to the target's output.
    /// </summary>
    public IReadOnlyList<RuntimeFile> Files => _files;

    /// <summary>
    /// Stages one file. <paramref name="destination"/> is a path relative to the output directory; by default the
    /// file keeps its name at the top of the output directory.
    /// </summary>
    public RuntimeDependencyList AddFile(string source, string? destination = null) =>
        Add(RuntimeFileKind.File, source, destination);

    /// <summary>
    /// Stages every file below a directory, keeping their layout. <paramref name="destinationDirectory"/> is relative
    /// to the output directory and defaults to the source directory's name; use <c>"."</c> for the output directory.
    /// </summary>
    public RuntimeDependencyList AddDirectory(string sourceDirectory, string? destinationDirectory = null) =>
        Add(RuntimeFileKind.Directory, sourceDirectory, destinationDirectory);

    /// <summary>
    /// Stages the files matching a pattern, where <c>*</c> and <c>?</c> match within a folder and <c>**</c> matches
    /// any number of folders (for example <c>ThirdParty/Lib/bin/*.dll</c> or <c>Content/**/*.json</c>). Each file
    /// keeps its path below the pattern's first wildcard folder, under <paramref name="destinationDirectory"/>
    /// (relative to the output directory, which is the default).
    /// </summary>
    public RuntimeDependencyList AddGlob(string pattern, string? destinationDirectory = null) =>
        Add(RuntimeFileKind.Glob, pattern, destinationDirectory);

    private RuntimeDependencyList Add(RuntimeFileKind kind, string source, string? destination)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        if (destination != null && (destination.Length == 0 || Path.IsPathRooted(destination)))
        {
            throw new ArgumentException(
                $"The destination of runtime file '{source}' must be a path relative to the output directory.",
                nameof(destination));
        }

        _files.Add(new RuntimeFile(kind, source, destination));
        return this;
    }
}

/// <summary>
/// What a <see cref="RuntimeFile"/> names.
/// </summary>
public enum RuntimeFileKind
{
    File,
    Directory,
    Glob
}

/// <summary>
/// A file, directory or glob staged next to a target's output.
/// </summary>
/// <param name="Kind">What <paramref name="Source"/> names.</param>
/// <param name="Source">Path or pattern, relative to the project root or absolute.</param>
/// <param name="Destination">Path relative to the output directory, or null for the default.</param>
public sealed record RuntimeFile(RuntimeFileKind Kind, string Source, string? Destination);
