// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Collections.Concurrent;
using System.Diagnostics;
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Graph;
using PlasmaBuild.Core.Interfaces;
using PlasmaBuild.Core.Rules;

namespace PlasmaBuild.Optimizations;

/// <summary>
/// Generates unity build source files that #include multiple source files.
/// This reduces compile times by decreasing the number of translation units.
/// </summary>
/// <remarks>
/// Batches are stable. They are planned from every eligible source of the module, including the ones adaptive
/// unity builds compile on their own, so taking an edited file out of its batch never moves any other file.
/// Batches end at a size limit or after an "anchor" file chosen from a hash of the file's path within the
/// module, so adding, removing or resizing a file can only regroup the files up to the next anchor instead of
/// every later batch. A batch is named after its first file, so batches that keep their files keep their names
/// (and objects) when an earlier batch changes.
/// </remarks>
public sealed class UnityBuildGenerator : IUnityBuildProvider
{
    private readonly UnityBuildOptions _options;
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private readonly ConcurrentDictionary<string, Lazy<HashSet<string>>> _workingSets = new(PathComparer);
    private readonly UnityCollisionChecker _collisionChecker = new();

    public UnityBuildGenerator(UnityBuildOptions? options = null)
    {
        _options = options ?? new UnityBuildOptions();
    }

    /// <summary>
    /// Generates stable unity files while retaining excluded and dirty sources as standalone compilations.
    /// Git working-tree changes define the adaptive set; checkout timestamps do not disable unity in CI.
    /// </summary>
    public IReadOnlyList<string> PrepareSources(ModuleRules module, IReadOnlyList<string> sources,
        BuildContext context, string intermediateDirectory, bool adaptive) =>
        PrepareSources(module, sources, context, intermediateDirectory, adaptive, report: null);

    /// <summary>
    /// Generates stable unity files while retaining excluded and dirty sources as standalone compilations, and
    /// reports names that clash within each unity file whose contents changed.
    /// </summary>
    public IReadOnlyList<string> PrepareSources(ModuleRules module, IReadOnlyList<string> sources,
        BuildContext context, string intermediateDirectory, bool adaptive, Action<GraphDiagnostic>? report)
    {
        var dirty = adaptive
            ? _workingSets.GetOrAdd(context.ProjectRoot, root => new Lazy<HashSet<string>>(() => ReadWorkingSet(root))).Value
            : new HashSet<string>(PathComparer);

        // Plan from every source, then take the dirty ones out without moving any other file.
        var unityFiles = new List<UnityFileInfo>();
        foreach (var batch in PlanBatches(module, sources))
        {
            var members = batch.Files.Where(path => !dirty.Contains(Path.GetFullPath(path))).ToList();
            // Single-source batches gain nothing and can interfere with per-file assumptions.
            if (members.Count > 1)
            {
                unityFiles.Add(CreateUnityFile(members, intermediateDirectory, module.Name, batch.Name));
            }
        }

        var written = WriteUnityFiles(unityFiles);
        if (report != null)
        {
            // Check a batch when its contents change: that is when a hidden clash can appear.
            foreach (var unity in written)
            {
                foreach (var diagnostic in _collisionChecker.Check(Path.GetFileName(unity.UnityFilePath), unity.IncludedFiles))
                {
                    report(diagnostic);
                }
            }
        }

        var grouped = unityFiles.SelectMany(unity => unity.IncludedFiles).ToHashSet(PathComparer);
        return sources.Where(path => !grouped.Contains(path))
            .Concat(unityFiles.Select(unity => unity.UnityFilePath)).OrderBy(path => path, PathComparer).ToList();
    }

    /// <summary>
    /// Plans the unity batches of a module from all of its eligible sources (C++ and C separately), without
    /// writing anything. The plan depends only on the set of sources, their paths within the module and their
    /// sizes, not on their order.
    /// </summary>
    public IReadOnlyList<UnityBatch> PlanBatches(ModuleRules module, IReadOnlyList<string> sourceFiles)
    {
        var cppFiles = sourceFiles
            .Where(f => IsCppFile(f) && !IsExcluded(f, module))
            .Distinct(PathComparer)
            .OrderBy(f => f, PathComparer)
            .ToList();

        var cFiles = sourceFiles
            .Where(f => IsCFile(f) && !IsExcluded(f, module))
            .Distinct(PathComparer)
            .OrderBy(f => f, PathComparer)
            .ToList();

        return PartitionGroup(module, cppFiles, ".cpp").Concat(PartitionGroup(module, cFiles, ".c")).ToList();
    }

    private static HashSet<string> ReadWorkingSet(string root)
    {
        var result = new HashSet<string>(PathComparer);
        try
        {
            // Porcelain paths are always relative to the repository root, even
            // when the project itself lives in a subdirectory or a worktree.
            var repository = new DirectoryInfo(root);
            while (repository.Parent != null && !Directory.Exists(Path.Combine(repository.FullName, ".git")) &&
                !File.Exists(Path.Combine(repository.FullName, ".git")))
                repository = repository.Parent;
            var gitRoot = Directory.Exists(Path.Combine(repository.FullName, ".git")) || File.Exists(Path.Combine(repository.FullName, ".git"))
                ? repository.FullName : root;
            var start = new ProcessStartInfo("git")
            {
                WorkingDirectory = gitRoot,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8
            };
            foreach (var argument in new[] { "--no-optional-locks", "status", "--porcelain=v1", "-z", "--untracked-files=all" })
                start.ArgumentList.Add(argument);
            using var process = Process.Start(start)!;
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(10000))
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit();
            }
            Task.WaitAll(output, error);
            if (process.ExitCode != 0) return result;
            var records = output.Result.Split('\0');
            for (var index = 0; index < records.Length; index++)
            {
                var record = records[index];
                if (record.Length < 4) continue;
                result.Add(Path.GetFullPath(record[3..], gitRoot));
                if (record[0] is 'R' or 'C' || record[1] is 'R' or 'C') index++;
            }
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or IOException)
        {
            // A non-Git source distribution still supports ordinary unity builds.
        }
        return result;
    }

    /// <summary>
    /// Generates unity files for the given source files, one per planned batch with all of its files.
    /// </summary>
    public List<UnityFileInfo> GenerateUnityFiles(
        ModuleRules module,
        IReadOnlyList<string> sourceFiles,
        string intermediateDirectory)
    {
        return PlanBatches(module, sourceFiles)
            .Select(batch => CreateUnityFile(batch.Files.ToList(), intermediateDirectory, module.Name, batch.Name))
            .ToList();
    }

    private List<UnityBatch> PartitionGroup(ModuleRules module, List<string> sourceFiles, string extension)
    {
        var result = new List<UnityBatch>();
        var anchorInterval = _options.AnchorInterval > 0
            ? _options.AnchorInterval
            : Math.Max(2, _options.MaxFilesPerUnity * 4);
        var currentBatch = new List<string>();
        var currentEstimatedSize = 0L;

        void CloseBatch()
        {
            if (currentBatch.Count == 0)
            {
                return;
            }

            result.Add(new UnityBatch
            {
                Name = GetBatchName(module, currentBatch[0], extension),
                Files = currentBatch
            });
            currentBatch = [];
            currentEstimatedSize = 0;
        }

        foreach (var file in GroupFilesByDirectory(sourceFiles).SelectMany(files => files))
        {
            var fileSize = GetFileSize(file);
            if (currentBatch.Count >= _options.MaxFilesPerUnity ||
                (currentBatch.Count > 0 && currentEstimatedSize + fileSize > _options.MaxBytesPerUnity))
            {
                CloseBatch();
            }

            currentBatch.Add(file);
            currentEstimatedSize += fileSize;

            // Anchors end batches at the same files whatever comes before them, which stops a change from
            // regrouping the rest of the module.
            if (StableHash(GetPathWithinModule(module, file)) % (uint)anchorInterval == 0)
            {
                CloseBatch();
            }
        }

        CloseBatch();
        return result;
    }

    /// <summary>
    /// <c>Module.Unity.FirstFile.hash.cpp</c>: the hash of the first file's path within the module keeps names
    /// unique when two directories have files with the same name.
    /// </summary>
    private static string GetBatchName(ModuleRules module, string firstFile, string extension)
    {
        var stem = new string(Path.GetFileNameWithoutExtension(firstFile)
            .Select(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-' ? character : '_')
            .ToArray());
        return $"{module.Name}.Unity.{stem}.{StableHash(GetPathWithinModule(module, firstFile)) & 0xFFFFFF:x6}{extension}";
    }

    /// <summary>
    /// The file's path below the module's source directory, lower case with forward slashes, so plans are the
    /// same on every machine and checkout location.
    /// </summary>
    private static string GetPathWithinModule(ModuleRules module, string file)
    {
        var normalized = Path.GetFullPath(file).Replace('\\', '/').ToLowerInvariant();
        var sourceDirectory = (module.SourceDirectory ?? $"Source/{module.Name}").Replace('\\', '/').Trim('/').ToLowerInvariant();
        var marker = "/" + sourceDirectory + "/";
        var index = normalized.LastIndexOf(marker, StringComparison.Ordinal);
        return index >= 0 ? normalized[(index + marker.Length)..] : Path.GetFileName(normalized);
    }

    /// <summary>
    /// FNV-1a: unlike <see cref="string.GetHashCode()"/>, the same in every process.
    /// </summary>
    private static uint StableHash(string text)
    {
        var hash = 2166136261u;
        foreach (var character in text)
        {
            hash = (hash ^ character) * 16777619u;
        }

        return hash;
    }

    private UnityFileInfo CreateUnityFile(
        List<string> sourceFiles,
        string intermediateDirectory,
        string moduleName,
        string unityFileName)
    {
        var unityFilePath = Path.Combine(intermediateDirectory, "Unity", unityFileName);

        var content = GenerateUnityFileContent(sourceFiles, moduleName, unityFileName);

        return new UnityFileInfo
        {
            UnityFilePath = unityFilePath,
            IncludedFiles = sourceFiles.ToList(),
            Content = content
        };
    }

    private string GenerateUnityFileContent(
        List<string> sourceFiles,
        string moduleName,
        string unityFileName)
    {
        var sb = new System.Text.StringBuilder();

        sb.AppendLine("// Auto-generated Unity Build File");
        sb.AppendLine($"// Module: {moduleName}");
        sb.AppendLine($"// Unity File: {unityFileName}");
        sb.AppendLine($"// Files: {sourceFiles.Count}");
        sb.AppendLine();

        // Disable warnings that commonly occur in unity builds
        if (_options.DisableWarnings)
        {
            sb.AppendLine("#if defined(_MSC_VER)");
            sb.AppendLine("#pragma warning(push)");
            sb.AppendLine("#pragma warning(disable: 4005) // macro redefinition");
            sb.AppendLine("#pragma warning(disable: 4244) // conversion warning");
            sb.AppendLine("#endif");
            sb.AppendLine();
        }

        foreach (var file in sourceFiles)
        {
            // Use relative paths when possible for cleaner output
            var includePath = file.Replace('\\', '/');
            sb.AppendLine($"#include \"{includePath}\"");
        }

        if (_options.DisableWarnings)
        {
            sb.AppendLine();
            sb.AppendLine("#if defined(_MSC_VER)");
            sb.AppendLine("#pragma warning(pop)");
            sb.AppendLine("#endif");
        }

        return sb.ToString();
    }

    private IEnumerable<IEnumerable<string>> GroupFilesByDirectory(List<string> files)
    {
        if (!_options.GroupByDirectory)
        {
            return [files];
        }

        return files
            .GroupBy(f => Path.GetDirectoryName(f))
            .Select(g => g.AsEnumerable());
    }

    private bool IsExcluded(string file, ModuleRules module)
    {
        var fileName = Path.GetFileName(file);
        var normalizedPath = file.Replace('\\', '/');

        // Check explicit exclusions
        if (module.UnityBuildExclusions.Any(e =>
            fileName.Equals(e, StringComparison.OrdinalIgnoreCase) ||
            normalizedPath.Contains(e.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        // Exclude PCH source files
        var header = module.PrecompiledHeaderFile ?? module.SharedPCHHeaderFile;
        if (!string.IsNullOrEmpty(header))
        {
            var pchSource = Path.ChangeExtension(header, ".cpp");
            if (fileName.Equals(Path.GetFileName(pchSource), StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsCppFile(string file)
    {
        var ext = Path.GetExtension(file).ToLowerInvariant();
        return ext is ".cpp" or ".cc" or ".cxx";
    }

    private static bool IsCFile(string file)
    {
        var ext = Path.GetExtension(file).ToLowerInvariant();
        return ext == ".c";
    }

    private static long GetFileSize(string file)
    {
        try
        {
            return new FileInfo(file).Length;
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>
    /// Writes unity files whose content changed to disk.
    /// </summary>
    /// <returns>The unity files that were written (new or changed).</returns>
    public IReadOnlyList<UnityFileInfo> WriteUnityFiles(IEnumerable<UnityFileInfo> unityFiles)
    {
        var written = new List<UnityFileInfo>();
        foreach (var unity in unityFiles)
        {
            var dir = Path.GetDirectoryName(unity.UnityFilePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            // Check if content changed before writing
            if (File.Exists(unity.UnityFilePath))
            {
                var existing = File.ReadAllText(unity.UnityFilePath);
                if (existing == unity.Content)
                    continue;
            }

            File.WriteAllText(unity.UnityFilePath, unity.Content);
            written.Add(unity);
        }

        return written;
    }
}

/// <summary>
/// One planned unity batch: the sources one unity file includes when none of them is left out.
/// </summary>
public sealed class UnityBatch
{
    /// <summary>
    /// The unity file name, such as <c>Core.Unity.Allocator.3fa2c1.cpp</c>.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// The batch's sources, in include order.
    /// </summary>
    public required IReadOnlyList<string> Files { get; init; }
}

/// <summary>
/// Information about a generated unity file.
/// </summary>
public sealed class UnityFileInfo
{
    public required string UnityFilePath { get; init; }
    public required List<string> IncludedFiles { get; init; }
    public required string Content { get; init; }
}

/// <summary>
/// Options for unity build generation.
/// </summary>
public sealed class UnityBuildOptions
{
    /// <summary>
    /// Maximum number of source files per unity file.
    /// </summary>
    public int MaxFilesPerUnity { get; init; } = 16;

    /// <summary>
    /// Maximum total bytes of source files per unity file.
    /// </summary>
    public long MaxBytesPerUnity { get; init; } = 256 * 1024; // 256 KB

    /// <summary>
    /// On average one file in this many ends its batch whatever precedes it, which limits how far adding or
    /// removing a file regroups other files. 0 uses four times <see cref="MaxFilesPerUnity"/>.
    /// </summary>
    public int AnchorInterval { get; init; }

    /// <summary>
    /// Whether to group files by directory for better locality.
    /// </summary>
    public bool GroupByDirectory { get; init; } = true;

    /// <summary>
    /// Whether to disable common warnings in unity builds.
    /// </summary>
    public bool DisableWarnings { get; init; } = true;
}
