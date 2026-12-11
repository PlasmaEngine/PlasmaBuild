// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

namespace PlasmaBuild.Core.Graph;

public sealed partial class ActionGraphBuilder
{
    /// <summary>
    /// Keeps the object path of a source outside the module's source directory inside the module's
    /// intermediate folder: parent-directory segments and drive separators of sources outside the
    /// project are replaced.
    /// </summary>
    private static string ContainSourcePath(string sourcePath)
    {
        if (!Path.IsPathRooted(sourcePath) && !sourcePath.Split(Path.DirectorySeparatorChar).Contains(".."))
        {
            return sourcePath;
        }

        var segments = sourcePath
            .Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries)
            .Select(segment => segment == ".." ? "_" : segment.Replace(':', '_'));
        return Path.Combine(["External", .. segments]);
    }
}
