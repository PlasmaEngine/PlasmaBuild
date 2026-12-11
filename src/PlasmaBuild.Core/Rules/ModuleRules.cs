// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Platforms;

namespace PlasmaBuild.Core.Rules;

/// <summary>
/// Base class for module definitions. Inherit from this class in your .module.cs files.
/// Inspired by Unreal Engine's ModuleRules pattern.
/// </summary>
public abstract partial class ModuleRules
{
    /// <summary>
    /// The build context for this module.
    /// </summary>
    protected BuildContext Context { get; }

    /// <summary>
    /// Name of the module (derived from class name by convention).
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Path to the .module.cs rule file that created this module.
    /// </summary>
    public string? RuleFilePath { get; internal set; }

    /// <summary>
    /// Type of module.
    /// </summary>
    public ModuleType Type { get; set; } = ModuleType.Runtime;

    /// <summary>
    /// Whether this module can be used by targets for the current build context.
    /// Disabled modules may exist in the rule set, but targets that require them fail with the reason below.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Optional explanation shown when a target requires a disabled module.
    /// </summary>
    public string? DisabledReason { get; set; }

    /// <summary>
    /// Output type to use when this module is generated as its own IDE project.
    /// Default preserves the generator's existing target-driven behavior.
    /// </summary>
    public ModuleOutputType GeneratedOutputType { get; set; } = ModuleOutputType.Default;

    /// <summary>
    /// Whether the symbols this module contributes are exported by the engine DLL that
    /// compiles or links them, and can therefore be imported by dependent targets instead
    /// of being recompiled.
    /// <para>
    /// PlasmaBuild DLLs export only <c>__declspec(dllexport)</c>-annotated symbols. Engine
    /// modules (via their <c>PL_*_DLL</c> macros) and third-party libraries built with an
    /// export macro (Ozz, Zstd, Assimp) export their symbols and are owned by a single
    /// library, then imported elsewhere. Modules whose symbols are <em>not</em> exported —
    /// a third-party static library without an export macro (zlib) or a module that only
    /// provides import libraries for an external DLL (Qt) — cannot be imported across a DLL
    /// boundary. Setting this to <c>false</c> keeps the module out of the import boundary so
    /// every referencing target compiles or links it directly, exactly like a system library.
    /// </para>
    /// </summary>
    public bool ExportsSymbols { get; set; } = true;

    /// <summary>
    /// Programming language for the module.
    /// </summary>
    public ModuleLanguage Language { get; set; } = ModuleLanguage.Cpp;

    /// <summary>
    /// Precompiled header usage mode.
    /// </summary>
    public PCHUsage PCHUsage { get; set; } = PCHUsage.UseExplicitOrShared;

    /// <summary>
    /// Public dependencies - modules that are required both for compilation and linking.
    /// These are propagated to dependent modules.
    /// </summary>
    public List<string> PublicDependencies { get; } = [];

    /// <summary>
    /// Private dependencies - modules required only by this module's implementation.
    /// Not propagated to dependent modules.
    /// </summary>
    public List<string> PrivateDependencies { get; } = [];

    /// <summary>
    /// Runtime-only dependencies - modules that must be built and available at runtime,
    /// but are not used for compilation, include propagation, or linker inputs - and files
    /// staged next to the output of the target that builds this module (<see cref="RuntimeDependencyList.AddFile"/>).
    /// </summary>
    public RuntimeDependencyList RuntimeDependencies { get; } = [];

    /// <summary>
    /// Public include paths exposed to dependent modules.
    /// </summary>
    public List<string> PublicIncludePaths { get; } = [];

    /// <summary>
    /// Private include paths used only by this module.
    /// </summary>
    public List<string> PrivateIncludePaths { get; } = [];

    /// <summary>
    /// Public preprocessor definitions exposed to dependent modules.
    /// </summary>
    public List<string> PublicDefinitions { get; } = [];

    /// <summary>
    /// Private preprocessor definitions used only by this module.
    /// </summary>
    public List<string> PrivateDefinitions { get; } = [];

    /// <summary>
    /// Additional public libraries to link against.
    /// </summary>
    public List<string> PublicLibraries { get; } = [];

    /// <summary>
    /// Additional private libraries to link against.
    /// </summary>
    public List<string> PrivateLibraries { get; } = [];

    /// <summary>
    /// System/framework libraries (e.g., "user32" on Windows, "pthread" on Linux).
    /// </summary>
    public List<string> PublicSystemLibraries { get; } = [];

    /// <summary>
    /// Public framework dependencies (macOS/iOS).
    /// </summary>
    public List<string> PublicFrameworks { get; } = [];

    /// <summary>
    /// Additional compiler flags.
    /// </summary>
    public List<string> AdditionalCompilerFlags { get; } = [];

    /// <summary>
    /// Additional linker flags.
    /// </summary>
    public List<string> AdditionalLinkerFlags { get; } = [];

    /// <summary>
    /// What the module adds to the link of a WebAssembly program that contains it: JavaScript libraries, pre- and
    /// post-JS and exported functions. Ignored on other platforms.
    /// </summary>
    public ModuleWebAssemblySettings WebAssemblySettings { get; } = new();

    /// <summary>
    /// Whether to enable RTTI.
    /// </summary>
    public bool EnableRTTI { get; set; } = true;

    /// <summary>
    /// Whether to enable exceptions.
    /// </summary>
    public bool EnableExceptions { get; set; } = true;

    /// <summary>
    /// Optimization level override for this module.
    /// </summary>
    public OptimizationLevel? OptimizeCode { get; set; }

    /// <summary>
    /// Warning level for this module. Unless set, the module is built with the target's
    /// <see cref="TargetRules.DefaultWarningLevel"/>.
    /// </summary>
    public WarningLevel WarningLevel { get => _warningLevel ?? WarningLevel.Level4; set => _warningLevel = value; }

    /// <summary>
    /// Whether to treat warnings as errors. Unless set, the module is built with the target's
    /// <see cref="TargetRules.DefaultTreatWarningsAsErrors"/>.
    /// </summary>
    public bool TreatWarningsAsErrors { get => _treatWarningsAsErrors ?? false; set => _treatWarningsAsErrors = value; }

    /// <summary>
    /// C++ standard to use. Unless set, the module is built with the target's
    /// <see cref="TargetRules.DefaultCppStandard"/>.
    /// </summary>
    public CppStandard CppStandard { get => _cppStandard ?? CppStandard.Cpp20; set => _cppStandard = value; }

    /// <summary>
    /// C standard to use.
    /// </summary>
    public CStandard CStandard { get; set; } = CStandard.C17;

    /// <summary>
    /// Whether this module should be built as a unity build. Null inherits the target
    /// setting for engine modules; third-party modules require an explicit true opt-in
    /// in direct builds. BuildContext.UseUnityBuild remains the global override.
    /// </summary>
    public bool? UseUnityBuild { get; set; }

    /// <summary>
    /// Source filenames or path fragments to compile separately from unity batches.
    /// Both slash styles are accepted for path fragments.
    /// </summary>
    public List<string> UnityBuildExclusions { get; } = [];

    /// <summary>
    /// Precompiled header file to use (relative to module source).
    /// </summary>
    public string? PrecompiledHeaderFile { get; set; }

    /// <summary>
    /// Shared PCH header file (for cross-module PCH sharing).
    /// </summary>
    public string? SharedPCHHeaderFile { get; set; }

    /// <summary>
    /// Force-included headers.
    /// </summary>
    public List<string> ForcedIncludes { get; } = [];

    /// <summary>
    /// All include paths (public + private).
    /// </summary>
    public IReadOnlyList<string> IncludePaths =>
        PublicIncludePaths.Concat(PrivateIncludePaths).ToList();

    /// <summary>
    /// Directory containing the module's source files (relative to project root).
    /// </summary>
    public string? SourceDirectory { get; set; }

    /// <summary>
    /// Extra source roots compiled with the module, relative to the project root or absolute, for example
    /// platform code kept in a separate <c>Platforms/&lt;Name&gt;/</c> folder. Every C, C++ (and on Apple
    /// platforms Objective-C) file under a root is compiled. Files under <c>Platforms/&lt;Name&gt;/</c>
    /// folders build only for that platform or group; for a root inside the project the root's own path
    /// counts too, so a root inside a platform folder builds only for that platform.
    /// </summary>
    public List<string> AdditionalSourceDirectories { get; } = [];

    // ============== C# Specific Properties ==============

    /// <summary>
    /// C# language version (for C# modules).
    /// </summary>
    public CSharpVersion CSharpVersion { get; set; } = CSharpVersion.Latest;

    /// <summary>
    /// Target .NET framework (for C# modules).
    /// </summary>
    public DotNetFramework TargetFramework { get; set; } = DotNetFramework.Net100;

    /// <summary>
    /// NuGet package references (for C# modules).
    /// Format: "PackageName" or "PackageName/Version"
    /// </summary>
    public List<string> PackageReferences { get; } = [];

    /// <summary>
    /// Whether to enable nullable reference types (for C# modules).
    /// </summary>
    public bool EnableNullable { get; set; } = true;

    /// <summary>
    /// Whether to enable implicit usings (for C# modules).
    /// </summary>
    public bool ImplicitUsings { get; set; } = true;

    /// <summary>
    /// Assembly references (for C# modules).
    /// </summary>
    public List<string> AssemblyReferences { get; } = [];

    // ============== Qt Specific Properties ==============

    /// <summary>
    /// Qt version to use.
    /// </summary>
    public QtVersion QtVersion { get; set; } = QtVersion.None;

    /// <summary>
    /// Qt modules to link (e.g., "Core", "Widgets", "Gui", "Network").
    /// </summary>
    public List<string> QtModules { get; } = [];

    /// <summary>
    /// Qt installation path (if not using environment variable).
    /// </summary>
    public string? QtPath { get; set; }

    /// <summary>
    /// Whether to run MOC (Meta-Object Compiler).
    /// </summary>
    public bool EnableMoc { get; set; } = true;

    /// <summary>
    /// Whether to run UIC (User Interface Compiler).
    /// </summary>
    public bool EnableUic { get; set; } = true;

    /// <summary>
    /// Whether to run RCC (Resource Compiler).
    /// </summary>
    public bool EnableRcc { get; set; } = true;

    /// <summary>
    /// Whether this is a Qt project (convenience property).
    /// </summary>
    public bool IsQtProject => QtVersion != QtVersion.None;

    /// <summary>
    /// Whether this is a C# project (convenience property).
    /// </summary>
    public bool IsCSharpProject => Language == ModuleLanguage.CSharp;

    protected ModuleRules(BuildContext context)
    {
        Context = context;
        Name = GetType().Name;
    }

    /// <summary>
    /// Override to add platform-specific configuration.
    /// </summary>
    protected void ConfigureForPlatform(TargetPlatform platform, Action configuration)
    {
        if (Context.Platform == platform)
        {
            configuration();
        }
    }

    /// <summary>
    /// Whether the platform being built is the named platform or belongs to the named platform
    /// group (for example <c>Console</c>).
    /// </summary>
    protected bool IsPlatformInGroup(string platformOrGroup) =>
        PlatformRegistry.IsInGroup(Context.Platform, platformOrGroup);

    /// <summary>
    /// Runs <paramref name="configuration"/> when the platform being built belongs to a platform group.
    /// </summary>
    protected void ConfigureForPlatformGroup(string platformOrGroup, Action configuration)
    {
        if (IsPlatformInGroup(platformOrGroup))
        {
            configuration();
        }
    }

    /// <summary>
    /// Override to add configuration-specific settings.
    /// </summary>
    protected void ConfigureForConfiguration(BuildConfiguration config, Action configuration)
    {
        if (Context.Configuration == config)
        {
            configuration();
        }
    }

    /// <summary>
    /// Configure Qt modules for this project.
    /// </summary>
    protected void UseQt(QtVersion version, params string[] modules)
    {
        QtVersion = version;
        QtModules.AddRange(modules);
    }
}
