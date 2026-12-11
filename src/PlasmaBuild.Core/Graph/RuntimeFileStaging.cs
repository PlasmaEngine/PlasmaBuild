// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Text;
using System.Text.RegularExpressions;
using PlasmaBuild.Core.Rules;

namespace PlasmaBuild.Core.Graph;

/// <summary>
/// A file copied next to a target's output.
/// </summary>
/// <param name="Source">Absolute source path.</param>
/// <param name="Destination">Absolute destination path.</param>
/// <param name="Owner">The module or target whose rule staged it.</param>
public sealed record StagedFile(string Source, string Destination, string Owner);

/// <summary>
/// Expands runtime files (<see cref="RuntimeDependencyList.Files"/>) into the files a target stages, and copies them.
/// </summary>
public static class RuntimeFileStaging
{
    private static readonly bool IgnoreCase = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();
    private static readonly StringComparer PathComparer = IgnoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>
    /// Expands <paramref name="files"/> into the files to stage below <paramref name="outputDirectory"/>. The same
    /// source staged twice to one destination is staged once.
    /// </summary>
    /// <exception cref="InvalidOperationException">A staged directory is missing, or two different sources are staged
    /// to the same destination.</exception>
    public static IReadOnlyList<StagedFile> Resolve(
        IEnumerable<(string Owner, RuntimeFile File)> files,
        string projectRoot,
        string outputDirectory)
    {
        var staged = new Dictionary<string, StagedFile>(PathComparer);
        foreach (var (owner, file) in files)
        {
            foreach (var (source, relativeDestination) in Expand(file, owner, projectRoot))
            {
                var destination = Path.GetFullPath(relativeDestination, outputDirectory);
                if (staged.TryGetValue(destination, out var existing))
                {
                    if (!PathComparer.Equals(existing.Source, source))
                    {
                        throw new InvalidOperationException(
                            $"'{existing.Owner}' and '{owner}' both stage '{destination}', from '{existing.Source}' and '{source}'.");
                    }

                    continue;
                }

                staged.Add(destination, new StagedFile(source, destination, owner));
            }
        }

        return staged.Values.OrderBy(file => file.Destination, PathComparer).ToList();
    }

    /// <summary>
    /// Copies <paramref name="file"/> to its destination unless an identical copy is already there, then marks the
    /// copy as newer than its source. Copies go through a temporary file, and a destination that is locked (for
    /// example a DLL in use) is accepted when it already has the source's contents.
    /// </summary>
    public static BuildStepResult Copy(StagedFile file)
    {
        if (!File.Exists(file.Source))
        {
            return BuildStepResult.Failed(
                $"Runtime file '{file.Source}' staged by '{file.Owner}' to '{file.Destination}' does not exist.");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(file.Destination)!);
        if (!HasSameContents(file.Source, file.Destination))
        {
            var temporaryPath = $"{file.Destination}.{Guid.NewGuid():N}.tmp";
            try
            {
                File.Copy(file.Source, temporaryPath, overwrite: true);
                File.Move(temporaryPath, file.Destination, overwrite: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                if (!HasSameContents(file.Source, file.Destination))
                {
                    return BuildStepResult.Failed($"Could not stage '{file.Source}' to '{file.Destination}': {exception.Message}");
                }
            }
            finally
            {
                TryDelete(temporaryPath);
            }
        }

        try
        {
            File.SetLastWriteTimeUtc(file.Destination, DateTime.UtcNow);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A locked copy that is already current is staged again (as a no-op) on the next build.
        }

        return BuildStepResult.Succeeded();
    }

    private static IEnumerable<(string Source, string Destination)> Expand(RuntimeFile file, string owner, string projectRoot)
    {
        switch (file.Kind)
        {
            case RuntimeFileKind.File:
            {
                var source = Path.GetFullPath(file.Source, projectRoot);
                yield return (source, file.Destination ?? Path.GetFileName(source));
                break;
            }
            case RuntimeFileKind.Directory:
            {
                var directory = Path.GetFullPath(file.Source, projectRoot);
                if (!Directory.Exists(directory))
                {
                    throw new InvalidOperationException($"'{owner}' stages the directory '{directory}', which does not exist.");
                }

                var destination = file.Destination ?? Path.GetFileName(Path.TrimEndingDirectorySeparator(directory));
                foreach (var source in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
                {
                    yield return (source, Path.Combine(destination, Path.GetRelativePath(directory, source)));
                }

                break;
            }
            case RuntimeFileKind.Glob:
            {
                var (baseDirectory, pattern) = SplitGlob(Path.GetFullPath(file.Source, projectRoot));
                if (!Directory.Exists(baseDirectory))
                {
                    break;
                }

                var matcher = new Regex(GlobToRegex(pattern), IgnoreCase ? RegexOptions.IgnoreCase : RegexOptions.None);
                var recursive = pattern.Contains('/');
                foreach (var source in Directory.EnumerateFiles(baseDirectory, "*",
                             recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly))
                {
                    var relative = Path.GetRelativePath(baseDirectory, source);
                    if (matcher.IsMatch(relative.Replace('\\', '/')))
                    {
                        yield return (source, Path.Combine(file.Destination ?? ".", relative));
                    }
                }

                break;
            }
        }
    }

    /// <summary>
    /// Splits an absolute glob into the folder before its first wildcard and the pattern below it, with '/' separators.
    /// </summary>
    internal static (string BaseDirectory, string Pattern) SplitGlob(string glob)
    {
        var segments = glob.Replace('\\', '/').Split('/');
        var firstWildcard = Array.FindIndex(segments, segment => segment.IndexOfAny(['*', '?']) >= 0);
        if (firstWildcard < 0)
        {
            firstWildcard = segments.Length - 1;
        }

        var baseDirectory = string.Join('/', segments[..firstWildcard]);
        if (baseDirectory.Length == 0 || baseDirectory.EndsWith(':'))
        {
            baseDirectory += "/";
        }

        return (Path.GetFullPath(baseDirectory), string.Join('/', segments[firstWildcard..]));
    }

    internal static string GlobToRegex(string pattern)
    {
        var regex = new StringBuilder("^");
        for (var i = 0; i < pattern.Length; i++)
        {
            var character = pattern[i];
            if (character == '*' && i + 1 < pattern.Length && pattern[i + 1] == '*')
            {
                var followedBySlash = i + 2 < pattern.Length && pattern[i + 2] == '/';
                regex.Append(followedBySlash ? "(?:.*/)?" : ".*");
                i += followedBySlash ? 2 : 1;
            }
            else
            {
                regex.Append(character switch
                {
                    '*' => "[^/]*",
                    '?' => "[^/]",
                    _ => Regex.Escape(character.ToString())
                });
            }
        }

        return regex.Append('$').ToString();
    }

    private static bool HasSameContents(string first, string second)
    {
        try
        {
            var firstInfo = new FileInfo(first);
            var secondInfo = new FileInfo(second);
            if (!secondInfo.Exists || firstInfo.Length != secondInfo.Length)
            {
                return false;
            }

            using var firstStream = new FileStream(first, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var secondStream = new FileStream(second, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var firstBuffer = new byte[81920];
            var secondBuffer = new byte[81920];
            while (true)
            {
                var read = firstStream.ReadAtLeast(firstBuffer, firstBuffer.Length, throwOnEndOfStream: false);
                if (read == 0)
                {
                    return true;
                }

                if (secondStream.ReadAtLeast(secondBuffer, read, throwOnEndOfStream: false) != read ||
                    !firstBuffer.AsSpan(0, read).SequenceEqual(secondBuffer.AsSpan(0, read)))
                {
                    return false;
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A leftover temporary file is harmless; the next copy uses a new name.
        }
    }
}
