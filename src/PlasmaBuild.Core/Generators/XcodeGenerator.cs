// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Security.Cryptography;
using System.Text;
using PlasmaBuild.Core.Configuration;

namespace PlasmaBuild.Core.Generators;

/// <summary>
/// A workspace target as an Xcode External Build System target that runs PlasmaBuild.
/// </summary>
public sealed class XcodeTarget
{
    public required string Name { get; init; }
    public required TargetType Type { get; init; }

    /// <summary>
    /// Absolute output path per configuration. Executables get a scheme that launches this file.
    /// </summary>
    public required IReadOnlyDictionary<BuildConfiguration, string> OutputPaths { get; init; }
}

/// <summary>
/// Compiler settings Xcode's indexer uses for the sources of one module.
/// </summary>
public sealed class XcodeIndexSettings
{
    public List<string> IncludePaths { get; } = [];
    public List<string> Definitions { get; } = [];
    public List<string> OtherFlags { get; } = [];
    public string? CppStandard { get; set; }
    public string? CStandard { get; set; }
}

/// <summary>
/// A module shown in the Xcode project: its files, and the sources the build compiles with their settings.
/// </summary>
public sealed class XcodeModule
{
    public required string Name { get; init; }

    /// <summary>
    /// Every file shown for the module, as absolute paths.
    /// </summary>
    public required IReadOnlyList<string> Files { get; init; }

    /// <summary>
    /// Sources the build compiles, as absolute paths. Only these join the module's index target.
    /// </summary>
    public required IReadOnlyList<string> CompiledSources { get; init; }

    public required IReadOnlyDictionary<BuildConfiguration, XcodeIndexSettings> IndexSettings { get; init; }
}

/// <summary>
/// Generates an Xcode workspace and project for PlasmaBuild targets.
/// </summary>
/// <remarks>
/// Xcode does not compile anything itself. Each target is an External Build System target that runs
/// <c>plasmabuild build</c>, so builds, clean and incremental state stay identical to the command line.
/// Code navigation comes from one never-built static-library target per module, which carries the module's
/// include paths, definitions and language standard so the indexer parses its sources as the build does.
/// </remarks>
public sealed class XcodeGenerator
{
    public static readonly IReadOnlyList<BuildConfiguration> Configurations =
        [BuildConfiguration.Debug, BuildConfiguration.Development, BuildConfiguration.Release, BuildConfiguration.Shipping];

    /// <summary>
    /// Configuration schemes launch and that is selected when the project opens.
    /// </summary>
    public const BuildConfiguration DefaultConfiguration = BuildConfiguration.Development;

    /// <summary>
    /// Configuration the Profile action builds and launches in Instruments.
    /// </summary>
    public const BuildConfiguration ProfileConfiguration = BuildConfiguration.Release;

    private const string IndexTargetSuffix = " (Index)";

    private readonly string _projectRoot;
    private readonly string _plasmaBuildPath;
    private readonly TargetArchitecture _architecture;
    private readonly string _deploymentTarget;

    /// <param name="projectRoot">Repository root (where <c>.target.cs</c> files are discovered).</param>
    /// <param name="plasmaBuildPath">Absolute path of the PlasmaBuild executable to run when no override is set.</param>
    /// <param name="architecture">Architecture the External Build System targets build by default.</param>
    /// <param name="deploymentTarget">Minimum macOS version, matching the toolchain.</param>
    public XcodeGenerator(string projectRoot, string plasmaBuildPath, TargetArchitecture architecture, string deploymentTarget)
    {
        _projectRoot = Path.GetFullPath(projectRoot);
        _plasmaBuildPath = plasmaBuildPath;
        _architecture = architecture;
        _deploymentTarget = deploymentTarget;
    }

    /// <summary>
    /// Directory holding the generated <c>.xcodeproj</c> and its build script.
    /// </summary>
    public string ProjectFilesDirectory => Path.Combine(_projectRoot, "Intermediate", "ProjectFiles", "Xcode");

    /// <summary>
    /// Writes <c>&lt;name&gt;.xcworkspace</c> at the project root and the project it opens.
    /// </summary>
    /// <returns>The path of the generated workspace.</returns>
    public async Task<string> GenerateAsync(
        string name,
        IReadOnlyList<XcodeTarget> targets,
        IReadOnlyList<XcodeModule> modules,
        CancellationToken ct = default)
    {
        Directory.CreateDirectory(ProjectFilesDirectory);
        var projectPath = Path.Combine(ProjectFilesDirectory, $"{name}.xcodeproj");
        var workspacePath = Path.Combine(_projectRoot, $"{name}.xcworkspace");
        var scriptPath = Path.Combine(ProjectFilesDirectory, "plasmabuild-xcode.sh");

        await WriteIfChangedAsync(scriptPath, CreateBuildScript(), ct);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(scriptPath,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }

        var project = new ProjectWriter(this, name, targets, modules, scriptPath);
        await WriteIfChangedAsync(Path.Combine(projectPath, "project.pbxproj"), project.Write(), ct);

        // Schemes are generated for the build targets only. Without this setting Xcode would also create a
        // scheme for every index target.
        var noAutomaticSchemes = CreateWorkspaceSettings();
        await WriteIfChangedAsync(Path.Combine(projectPath, "project.xcworkspace", "contents.xcworkspacedata"),
            CreateWorkspaceContents("self:"), ct);
        await WriteIfChangedAsync(Path.Combine(projectPath, "project.xcworkspace", "xcshareddata", "WorkspaceSettings.xcsettings"),
            noAutomaticSchemes, ct);

        var schemesDirectory = Path.Combine(projectPath, "xcshareddata", "xcschemes");
        Directory.CreateDirectory(schemesDirectory);
        var expectedSchemes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var target in targets)
        {
            var schemeFile = $"{target.Name}.xcscheme";
            expectedSchemes.Add(schemeFile);
            await WriteIfChangedAsync(Path.Combine(schemesDirectory, schemeFile),
                CreateScheme(target, project.GetLegacyTargetId(target), name), ct);
        }

        // Remove schemes of targets that left the workspace.
        foreach (var stale in Directory.EnumerateFiles(schemesDirectory, "*.xcscheme"))
        {
            if (!expectedSchemes.Contains(Path.GetFileName(stale)))
            {
                File.Delete(stale);
            }
        }

        var projectReference = "group:" + Path.GetRelativePath(_projectRoot, projectPath).Replace('\\', '/');
        await WriteIfChangedAsync(Path.Combine(workspacePath, "contents.xcworkspacedata"),
            CreateWorkspaceContents(projectReference), ct);
        await WriteIfChangedAsync(Path.Combine(workspacePath, "xcshareddata", "WorkspaceSettings.xcsettings"),
            noAutomaticSchemes, ct);

        return workspacePath;
    }

    private string CreateBuildScript()
    {
        // Placeholders instead of interpolation: the script is full of shell braces.
        const string template = """
        #!/bin/sh
        # Generated by PlasmaBuild. Xcode runs this for its External Build System targets.
        # Usage: plasmabuild-xcode.sh <target>
        # Reads CONFIGURATION and PLASMA_ARCH from the build settings Xcode passes in the environment.
        set -eu

        action="${ACTION:-build}"
        target="$1"
        configuration="${CONFIGURATION:-@CONFIGURATION@}"
        architecture="${PLASMA_ARCH:-@ARCHITECTURE@}"

        # Xcode starts builds without the login shell's PATH, so look in the usual places explicitly.
        plasmabuild="${PLASMABUILD_EXECUTABLE:-}"
        if [ -z "$plasmabuild" ] && [ -n "${PLASMA_BUILD_DIR:-}" ] && [ -x "$PLASMA_BUILD_DIR/plasmabuild" ]; then
          plasmabuild="$PLASMA_BUILD_DIR/plasmabuild"
        fi
        if [ -z "$plasmabuild" ] && [ -x @PLASMABUILD@ ]; then
          plasmabuild=@PLASMABUILD@
        fi
        if [ -z "$plasmabuild" ]; then
          plasmabuild="$(PATH="$PATH:$HOME/.local/bin:/usr/local/bin:/opt/homebrew/bin" command -v plasmabuild || true)"
        fi
        if [ -z "$plasmabuild" ]; then
          echo "error: PlasmaBuild not found. Set PLASMABUILD_EXECUTABLE or PLASMA_BUILD_DIR, or regenerate the project." >&2
          exit 1
        fi

        cd @PROJECT_ROOT@
        case "$action" in
          clean)
            # Cleans this target only, not every target of the configuration.
            exec "$plasmabuild" clean "$target" -p Mac -c "$configuration" --no-color ;;
          *)
            # Xcode's issue navigator reads clang-style "file:line:column: error:" lines from the output, so the build
            # prints the compiler's own diagnostics (warnings included) unprefixed.
            exec "$plasmabuild" build "$target" -p Mac -a "$architecture" -c "$configuration" --diagnostics-format clang --no-color ;;
        esac

        """;

        return template
            .Replace("@CONFIGURATION@", DefaultConfiguration.ToString(), StringComparison.Ordinal)
            .Replace("@ARCHITECTURE@", _architecture.ToString(), StringComparison.Ordinal)
            .Replace("@PLASMABUILD@", ShellQuote(_plasmaBuildPath), StringComparison.Ordinal)
            .Replace("@PROJECT_ROOT@", ShellQuote(_projectRoot), StringComparison.Ordinal);
    }

    private string CreateScheme(XcodeTarget target, string targetId, string projectName)
    {
        var buildable = $"""
                     <BuildableReference
                        BuildableIdentifier = "primary"
                        BlueprintIdentifier = "{targetId}"
                        BuildableName = "{Xml(target.Name)}"
                        BlueprintName = "{Xml(target.Name)}"
                        ReferencedContainer = "container:{Xml(projectName)}.xcodeproj">
                     </BuildableReference>
        """;

        // External Build System targets have no product, so the scheme names the binary directly. Scheme paths are
        // not macro-expanded, so each action launches the binary of the configuration it builds.
        var runnable = CreateRunnable(target, DefaultConfiguration);
        var profileRunnable = CreateRunnable(target, ProfileConfiguration);

        return $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <Scheme
           LastUpgradeVersion = "1600"
           version = "1.7">
           <BuildAction
              parallelizeBuildables = "YES"
              buildImplicitDependencies = "NO">
              <BuildActionEntries>
                 <BuildActionEntry
                    buildForTesting = "YES"
                    buildForRunning = "YES"
                    buildForProfiling = "YES"
                    buildForArchiving = "YES"
                    buildForAnalyzing = "YES">
        {buildable}
                 </BuildActionEntry>
              </BuildActionEntries>
           </BuildAction>
           <TestAction
              buildConfiguration = "{DefaultConfiguration}"
              selectedDebuggerIdentifier = "Xcode.DebuggerFoundation.Debugger.LLDB"
              selectedLauncherIdentifier = "Xcode.DebuggerFoundation.Launcher.LLDB"
              shouldUseLaunchSchemeArgsEnv = "YES">
           </TestAction>
           <LaunchAction
              buildConfiguration = "{DefaultConfiguration}"
              selectedDebuggerIdentifier = "Xcode.DebuggerFoundation.Debugger.LLDB"
              selectedLauncherIdentifier = "Xcode.DebuggerFoundation.Launcher.LLDB"
              launchStyle = "0"
              useCustomWorkingDirectory = "YES"
              customWorkingDirectory = "{Xml(_projectRoot)}"
              ignoresPersistentStateOnLaunch = "NO"
              debugDocumentVersioning = "NO"
              debugServiceExtension = "internal"
              allowLocationSimulation = "NO">
        {runnable}
              <MacroExpansion>
        {buildable}
              </MacroExpansion>
           </LaunchAction>
           <ProfileAction
              buildConfiguration = "{ProfileConfiguration}"
              shouldUseLaunchSchemeArgsEnv = "YES"
              useCustomWorkingDirectory = "YES"
              customWorkingDirectory = "{Xml(_projectRoot)}"
              debugDocumentVersioning = "NO">
        {profileRunnable}
           </ProfileAction>
           <AnalyzeAction
              buildConfiguration = "{DefaultConfiguration}">
           </AnalyzeAction>
           <ArchiveAction
              buildConfiguration = "{BuildConfiguration.Shipping}"
              revealArchiveInOrganizer = "YES">
           </ArchiveAction>
        </Scheme>

        """;
    }

    private static string CreateRunnable(XcodeTarget target, BuildConfiguration configuration)
    {
        if (target.Type != TargetType.Executable || !target.OutputPaths.TryGetValue(configuration, out var output))
        {
            return string.Empty;
        }

        return $"""
                  <PathRunnable
                     runnableDebuggingMode = "0"
                     FilePath = "{Xml(output)}">
                  </PathRunnable>
            """;
    }

    private static string CreateWorkspaceContents(string location) => $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <Workspace
           version = "1.0">
           <FileRef
              location = "{Xml(location)}">
           </FileRef>
        </Workspace>

        """;

    private static string CreateWorkspaceSettings() => """
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0">
        <dict>
        	<key>IDEWorkspaceSharedSettings_AutocreateContextsIfNeeded</key>
        	<false/>
        </dict>
        </plist>

        """;

    private static async Task WriteIfChangedAsync(string path, string content, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // Rewriting an unchanged project makes an open Xcode reload it and drop its index state.
        if (File.Exists(path) && await File.ReadAllTextAsync(path, ct) == content)
        {
            return;
        }

        await File.WriteAllTextAsync(path, content, ct);
    }

    private static string Xml(string value) => System.Security.SecurityElement.Escape(value) ?? string.Empty;

    private static string ShellQuote(string value) => "'" + value.Replace("'", "'\\''") + "'";

    /// <summary>
    /// Writes <c>project.pbxproj</c> in Xcode's ASCII property-list format.
    /// </summary>
    private sealed class ProjectWriter
    {
        private readonly XcodeGenerator _generator;
        private readonly string _name;
        private readonly IReadOnlyList<XcodeTarget> _targets;
        private readonly IReadOnlyList<XcodeModule> _modules;
        private readonly string _scriptPath;

        // Objects by section, as Xcode orders them. Each entry is (id, comment, body).
        private readonly SortedDictionary<string, List<(string Id, string Comment, string Body)>> _sections = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _fileIds = new(StringComparer.Ordinal);

        public ProjectWriter(XcodeGenerator generator, string name, IReadOnlyList<XcodeTarget> targets,
            IReadOnlyList<XcodeModule> modules, string scriptPath)
        {
            _generator = generator;
            _name = name;
            _targets = targets;
            _modules = modules;
            _scriptPath = scriptPath;
        }

        public string GetLegacyTargetId(XcodeTarget target) => Id("legacy-target", target.Name);

        public string Write()
        {
            var root = _generator._projectRoot;
            var projectId = Id("project", _name);
            var mainGroupId = Id("group", "<main>");
            var productsGroupId = Id("group", "<products>");

            // Files and the directory groups that contain them, mirroring the source tree.
            var groupChildren = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal) { [""] = new(StringComparer.Ordinal) };
            foreach (var file in _modules.SelectMany(module => module.Files).Distinct(StringComparer.Ordinal))
            {
                var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (relative.StartsWith("../", StringComparison.Ordinal) || Path.IsPathRooted(relative))
                {
                    continue; // Files outside the project root have no place in the tree.
                }

                _fileIds[file] = Id("file", relative);
                // Keep projectDirPath empty so Xcode resolves shared schemes relative to the .xcodeproj.
                AddFile(file, Path.GetRelativePath(_generator.ProjectFilesDirectory, file).Replace('\\', '/'));

                var parent = "";
                var segments = relative.Split('/');
                for (var i = 0; i < segments.Length - 1; i++)
                {
                    var directory = string.Join('/', segments.Take(i + 1));
                    groupChildren[parent].Add(directory);
                    groupChildren.TryAdd(directory, new SortedSet<string>(StringComparer.Ordinal));
                    parent = directory;
                }

                groupChildren[parent].Add(relative);
            }

            foreach (var (directory, children) in groupChildren.Where(entry => entry.Key.Length > 0))
            {
                AddObject("PBXGroup", Id("group", directory), Path.GetFileName(directory), $$"""
                    isa = PBXGroup;
                    children = (
                {{FormatChildren(children, groupChildren)}}
                    );
                    name = {{Quote(Path.GetFileName(directory))}};
                    sourceTree = "<group>";
                """);
            }

            // Targets: one External Build System target per PlasmaBuild target, one index target per module.
            var targetIds = new List<(string Id, string Name)>();
            foreach (var target in _targets)
            {
                var targetId = GetLegacyTargetId(target);
                var configurationListId = AddConfigurationList($"legacy-target:{target.Name}", target.Name, "PBXLegacyTarget",
                    _ => new SortedDictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["PRODUCT_NAME"] = Quote(target.Name)
                    });

                AddObject("PBXLegacyTarget", targetId, target.Name, $$"""
                    isa = PBXLegacyTarget;
                    buildArgumentsString = {{Quote($"{ShellQuote(_scriptPath)} {ShellQuote(target.Name)}")}};
                    buildConfigurationList = {{configurationListId}} /* Build configuration list for PBXLegacyTarget "{{Comment(target.Name)}}" */;
                    buildPhases = (
                    );
                    buildToolPath = /bin/sh;
                    buildWorkingDirectory = {{Quote(root)}};
                    dependencies = (
                    );
                    name = {{Quote(target.Name)}};
                    passBuildSettingsInEnvironment = 1;
                    productName = {{Quote(target.Name)}};
                """);
                targetIds.Add((targetId, target.Name));
            }

            var productIds = new List<(string Id, string Name)>();
            foreach (var module in _modules.Where(module => module.CompiledSources.Any(_fileIds.ContainsKey)))
            {
                var indexName = module.Name + IndexTargetSuffix;
                var targetId = Id("index-target", module.Name);
                var productId = Id("index-product", module.Name);
                var phaseId = Id("index-sources", module.Name);
                var productFile = $"lib{SanitizeProductName(module.Name)}.a";

                AddObject("PBXFileReference", productId, productFile, $$"""
                    isa = PBXFileReference;
                    explicitFileType = archive.ar;
                    includeInIndex = 0;
                    path = {{Quote(productFile)}};
                    sourceTree = BUILT_PRODUCTS_DIR;
                """);
                productIds.Add((productId, productFile));

                var buildFiles = new List<string>();
                foreach (var source in module.CompiledSources.Where(_fileIds.ContainsKey).Distinct(StringComparer.Ordinal).OrderBy(path => path, StringComparer.Ordinal))
                {
                    var fileName = Path.GetFileName(source);
                    var buildFileId = Id("build-file", module.Name + "\0" + source);
                    AddObject("PBXBuildFile", buildFileId, $"{fileName} in Sources",
                        $"isa = PBXBuildFile; fileRef = {_fileIds[source]} /* {Comment(fileName)} */; ", inline: true);
                    buildFiles.Add($"\t\t\t\t{buildFileId} /* {Comment(fileName)} in Sources */,");
                }

                AddObject("PBXSourcesBuildPhase", phaseId, "Sources", $$"""
                    isa = PBXSourcesBuildPhase;
                    buildActionMask = 2147483647;
                    files = (
                {{string.Join('\n', buildFiles)}}
                    );
                    runOnlyForDeploymentPostprocessing = 0;
                """);

                var configurationListId = AddConfigurationList($"index-target:{module.Name}", indexName, "PBXNativeTarget",
                    configuration => CreateIndexSettings(module, configuration));

                AddObject("PBXNativeTarget", targetId, indexName, $$"""
                    isa = PBXNativeTarget;
                    buildConfigurationList = {{configurationListId}} /* Build configuration list for PBXNativeTarget "{{Comment(indexName)}}" */;
                    buildPhases = (
                        {{phaseId}} /* Sources */,
                    );
                    buildRules = (
                    );
                    dependencies = (
                    );
                    name = {{Quote(indexName)}};
                    productName = {{Quote(SanitizeProductName(module.Name))}};
                    productReference = {{productId}} /* {{Comment(productFile)}} */;
                    productType = "com.apple.product-type.library.static";
                """);
                targetIds.Add((targetId, indexName));
            }

            AddObject("PBXGroup", productsGroupId, "Products", $$"""
                isa = PBXGroup;
                children = (
            {{string.Join('\n', productIds.Select(product => $"\t\t\t\t{product.Id} /* {Comment(product.Name)} */,"))}}
                );
                name = Products;
                sourceTree = "<group>";
            """);

            AddObject("PBXGroup", mainGroupId, "", $$"""
                isa = PBXGroup;
                children = (
            {{FormatChildren(groupChildren[""], groupChildren)}}
                    {{productsGroupId}} /* Products */,
                );
                sourceTree = "<group>";
            """);

            var projectConfigurationListId = AddConfigurationList("project", _name, "PBXProject", CreateProjectSettings);
            var targetAttributes = string.Join('\n', targetIds.Select(target =>
                $"\t\t\t\t\t{target.Id} = {{\n\t\t\t\t\t\tCreatedOnToolsVersion = 16.0;\n\t\t\t\t\t}};"));

            AddObject("PBXProject", projectId, "Project object", $$"""
                isa = PBXProject;
                attributes = {
                    BuildIndependentTargetsInParallel = 1;
                    LastUpgradeCheck = 1600;
                    TargetAttributes = {
            {{targetAttributes}}
                    };
                };
                buildConfigurationList = {{projectConfigurationListId}} /* Build configuration list for PBXProject "{{Comment(_name)}}" */;
                compatibilityVersion = "Xcode 14.0";
                developmentRegion = en;
                hasScannedForEncodings = 0;
                knownRegions = (
                    en,
                    Base,
                );
                mainGroup = {{mainGroupId}};
                productRefGroup = {{productsGroupId}} /* Products */;
                projectDirPath = "";
                projectRoot = "";
                targets = (
            {{string.Join('\n', targetIds.Select(target => $"\t\t\t\t{target.Id} /* {Comment(target.Name)} */,"))}}
                );
            """);

            var builder = new StringBuilder();
            builder.Append("// !$*UTF8*$!\n{\n\tarchiveVersion = 1;\n\tclasses = {\n\t};\n\tobjectVersion = 56;\n\tobjects = {\n");
            foreach (var (section, objects) in _sections)
            {
                builder.Append($"\n/* Begin {section} section */\n");
                foreach (var (id, comment, body) in objects.OrderBy(entry => entry.Id, StringComparer.Ordinal))
                {
                    var label = comment.Length > 0 ? $" /* {Comment(comment)} */" : string.Empty;
                    builder.Append(body.StartsWith("isa = PBXBuildFile", StringComparison.Ordinal)
                        ? $"\t\t{id}{label} = {{{body}}};\n"
                        : $"\t\t{id}{label} = {{\n{Indent(body, 3)}\t\t}};\n");
                }

                builder.Append($"/* End {section} section */\n");
            }

            builder.Append($"\t}};\n\trootObject = {projectId} /* Project object */;\n}}\n");
            return builder.ToString();
        }

        private void AddFile(string file, string relative)
        {
            var name = Path.GetFileName(file);
            AddObject("PBXFileReference", _fileIds[file], name, $$"""
                isa = PBXFileReference;
                fileEncoding = 4;
                lastKnownFileType = {{GetFileType(name)}};
                name = {{Quote(name)}};
                path = {{Quote(relative)}};
                sourceTree = SOURCE_ROOT;
            """);
        }

        private string FormatChildren(SortedSet<string> children, Dictionary<string, SortedSet<string>> groups)
        {
            // Folders first, then files, each alphabetical, as in Finder and Xcode's own projects.
            var ordered = children.Where(groups.ContainsKey).OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                .Concat(children.Where(child => !groups.ContainsKey(child)).OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase));
            return string.Join('\n', ordered.Select(child =>
                $"\t\t\t\t{(groups.ContainsKey(child) ? Id("group", child) : Id("file", child))} /* {Comment(Path.GetFileName(child))} */,"));
        }

        private string AddConfigurationList(string key, string ownerName, string ownerKind,
            Func<BuildConfiguration, SortedDictionary<string, string>> createSettings)
        {
            var listId = Id("configuration-list", key);
            var entries = new List<string>();
            foreach (var configuration in Configurations)
            {
                var configurationId = Id("configuration", key + "\0" + configuration);
                var settings = string.Join('\n', createSettings(configuration).Select(setting => $"\t\t\t\t{setting.Key} = {setting.Value};"));
                AddObject("XCBuildConfiguration", configurationId, configuration.ToString(), $$"""
                    isa = XCBuildConfiguration;
                    buildSettings = {
                {{settings}}
                    };
                    name = {{configuration}};
                """);
                entries.Add($"\t\t\t\t{configurationId} /* {configuration} */,");
            }

            AddObject("XCConfigurationList", listId, $"Build configuration list for {ownerKind} \"{ownerName}\"", $$"""
                isa = XCConfigurationList;
                buildConfigurations = (
            {{string.Join('\n', entries)}}
                );
                defaultConfigurationIsVisible = 0;
                defaultConfigurationName = {{DefaultConfiguration}};
            """);
            return listId;
        }

        private SortedDictionary<string, string> CreateProjectSettings(BuildConfiguration configuration) => new(StringComparer.Ordinal)
        {
            ["ALWAYS_SEARCH_USER_PATHS"] = "NO",
            ["ARCHS"] = _generator._architecture == TargetArchitecture.X64 ? "x86_64" : "arm64",
            ["CLANG_ENABLE_OBJC_ARC"] = "YES",
            ["COMPILER_INDEX_STORE_ENABLE"] = "YES",
            ["DEBUG_INFORMATION_FORMAT"] = "dwarf",
            ["MACOSX_DEPLOYMENT_TARGET"] = Quote(_generator._deploymentTarget),
            ["ONLY_ACTIVE_ARCH"] = "YES",
            ["PLASMA_ARCH"] = _generator._architecture.ToString(),
            ["SDKROOT"] = "macosx",
            // Header maps would let the indexer resolve includes the real build cannot.
            ["USE_HEADERMAP"] = "NO"
        };

        private static SortedDictionary<string, string> CreateIndexSettings(XcodeModule module, BuildConfiguration configuration)
        {
            var settings = new SortedDictionary<string, string>(StringComparer.Ordinal)
            {
                ["PRODUCT_NAME"] = Quote(SanitizeProductName(module.Name)),
                ["SKIP_INSTALL"] = "YES"
            };

            if (!module.IndexSettings.TryGetValue(configuration, out var index))
            {
                return settings;
            }

            settings["HEADER_SEARCH_PATHS"] = FormatList(index.IncludePaths);
            settings["GCC_PREPROCESSOR_DEFINITIONS"] = FormatList(index.Definitions);
            settings["OTHER_CFLAGS"] = FormatList(index.OtherFlags);
            if (index.CppStandard != null) settings["CLANG_CXX_LANGUAGE_STANDARD"] = Quote(index.CppStandard);
            if (index.CStandard != null) settings["GCC_C_LANGUAGE_STANDARD"] = Quote(index.CStandard);
            return settings;
        }

        private void AddObject(string section, string id, string comment, string body, bool inline = false)
        {
            if (!_sections.TryGetValue(section, out var objects))
            {
                _sections[section] = objects = [];
            }

            if (objects.Any(entry => entry.Id == id))
            {
                return; // Shared objects, such as a file listed by two modules, are written once.
            }

            objects.Add((id, comment, inline ? body : Unindent(body)));
        }

        private static string GetFileType(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() switch
        {
            ".cpp" or ".cc" or ".cxx" => "sourcecode.cpp.cpp",
            ".c" => "sourcecode.c.c",
            ".mm" => "sourcecode.cpp.objcpp",
            ".m" => "sourcecode.c.objc",
            ".h" => "sourcecode.c.h",
            ".hpp" or ".hxx" or ".inl" or ".ipp" => "sourcecode.cpp.h",
            ".cs" => "sourcecode.csharp",
            ".json" => "text.json",
            ".md" => "net.daringfireball.markdown",
            ".sh" => "text.script.sh",
            ".py" => "text.script.python",
            _ => "text"
        };

        // Xcode tokenizes list settings like a shell: escape whitespace, quotes and backslashes in each value.
        private static string FormatList(IEnumerable<string> values)
        {
            var tokens = values.Select(value => Quote(EscapeSettingToken(value))).ToList();
            return tokens.Count == 0
                ? "\"\""
                : "(\n" + string.Join('\n', tokens.Select(token => $"\t\t\t\t\t{token},")) + "\n\t\t\t\t)";
        }

        private static string EscapeSettingToken(string value)
        {
            var builder = new StringBuilder(value.Length);
            foreach (var character in value)
            {
                if (character is '\\' or '"' or '\'' or ' ' or '\t')
                {
                    builder.Append('\\');
                }

                builder.Append(character);
            }

            return builder.ToString();
        }

        private static string SanitizeProductName(string name) =>
            new(name.Select(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-' ? character : '_').ToArray());

        private static string Id(string kind, string key)
        {
            // Stable identifiers keep regenerated projects identical, so Xcode keeps its index and breakpoints.
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(kind + "\0" + key));
            return Convert.ToHexString(hash, 0, 12);
        }

        private static string Quote(string value)
        {
            if (value.Length > 0 && value.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '.' or '/' or '$'))
            {
                return value.Contains("//", StringComparison.Ordinal) ? $"\"{value}\"" : value;
            }

            var builder = new StringBuilder("\"");
            foreach (var character in value)
            {
                builder.Append(character switch
                {
                    '\\' => "\\\\",
                    '"' => "\\\"",
                    '\n' => "\\n",
                    '\t' => "\\t",
                    _ => character.ToString()
                });
            }

            return builder.Append('"').ToString();
        }

        private static string Comment(string value) => value.Replace("*/", "* /", StringComparison.Ordinal);

        // Bodies are written as indented raw strings; normalize them to tab indentation under their object.
        private static string Unindent(string body)
        {
            var lines = body.Replace("\r\n", "\n").Split('\n').Select(line => line.TrimEnd()).Where(line => line.Length > 0).ToList();
            var indent = lines.Select(line => line.TakeWhile(char.IsWhiteSpace).Count()).DefaultIfEmpty(0).Min();
            return string.Join('\n', lines.Select(line =>
            {
                var leading = line.TakeWhile(char.IsWhiteSpace).ToArray();
                var tabs = leading.Count(c => c == '\t');
                var spaces = leading.Length - tabs;
                // Template lines use four spaces per level; lines spliced in from lists already use tabs.
                var level = tabs > 0 ? Math.Max(0, tabs - 3) : Math.Max(0, (spaces - indent) / 4);
                return new string('\t', level) + line.TrimStart();
            }));
        }

        private static string Indent(string body, int tabs) =>
            string.Concat(body.Split('\n').Select(line => new string('\t', tabs) + line + "\n"));
    }
}
