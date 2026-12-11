// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Graph;
using PlasmaBuild.Core.Interfaces;
using PlasmaBuild.Core.Toolchains;

namespace PlasmaBuild.Platforms.Apple;

/// <summary>
/// Host toolchain for macOS, driven by Apple Clang from Xcode or the Command Line Tools.
/// </summary>
public sealed class MacToolchain : ClangToolchainBase
{
    public MacToolchain(SDKInfo sdkInfo, TargetArchitecture architecture)
        : base(CreateSettings(sdkInfo, architecture))
    {
    }

    // Like ELF platforms there is no import library: dependents link against the dylib itself.
    public override string GetImportLibraryFileName(string outputName, TargetType targetType) =>
        targetType == TargetType.SharedLibrary ? outputName + SharedLibraryExtension : base.GetImportLibraryFileName(outputName, targetType);

    private static ClangToolchainSettings CreateSettings(SDKInfo sdkInfo, TargetArchitecture architecture)
    {
        var paths = sdkInfo.AdditionalPaths;
        var compiler = paths.GetValueOrDefault("ClangPath", "clang++");
        var deploymentTarget = paths.GetValueOrDefault("DeploymentTarget", MacSDK.DefaultDeploymentTarget);
        var arch = architecture == TargetArchitecture.X64 ? "x86_64" : "arm64";

        return new ClangToolchainSettings
        {
            Platform = TargetPlatform.Mac,
            Architecture = architecture,
            Name = "Apple Clang",
            Version = sdkInfo.Version,
            CompilerPath = compiler,
            LinkerPath = compiler,
            // libtool replaces ar and ranlib on macOS, and unlike them it archives universal objects.
            ArchiverPath = paths.GetValueOrDefault("LibtoolPath", "libtool"),
            SysrootPath = paths.GetValueOrDefault("Sysroot"),
            SharedLibraryExtension = ".dylib",
            CommandBuilder = new MacCommandBuilder
            {
                TargetTriple = $"{arch}-apple-macos{deploymentTarget}",
                ArchitectureName = arch,
                DeploymentTarget = deploymentTarget,
                DsymutilPath = paths.GetValueOrDefault("DsymutilPath", "dsymutil"),
                Sysroot = paths.GetValueOrDefault("Sysroot"),
                PositionIndependentCode = true
            }
        };
    }
}

/// <summary>
/// Command builder for Apple Clang, ld64, libtool and dsymutil.
/// </summary>
public sealed class MacCommandBuilder : ClangCommandBuilder
{
    /// <summary>
    /// The architectures of a universal binary.
    /// </summary>
    public static IReadOnlyList<string> UniversalArchitectures { get; } = ["arm64", "x86_64"];

    /// <summary>
    /// The architecture being built, <c>arm64</c> or <c>x86_64</c>. Universal builds compile the precompiled header
    /// for this architecture only.
    /// </summary>
    public string ArchitectureName { get; init; } = "arm64";

    /// <summary>
    /// The oldest macOS release the binaries run on.
    /// </summary>
    public string DeploymentTarget { get; init; } = MacSDK.DefaultDeploymentTarget;

    /// <summary>
    /// The dsymutil that collects debug information into a <c>.dSYM</c> bundle after a link.
    /// </summary>
    public string DsymutilPath { get; init; } = "dsymutil";

    public override IReadOnlyList<string> BuildCompileArguments(CompileRequest request, string dependencyFile)
    {
        var args = base.BuildCompileArguments(request, dependencyFile).ToList();

        // Objective-C(++) sources talk to AppKit. Engine code is Objective-C++ (.mm) and uses ARC. Plain
        // Objective-C (.m) is vendored code such as GLFW's Cocoa backend, which manages references manually.
        var extension = Path.GetExtension(request.SourceFile).ToLowerInvariant();
        if (extension is ".m" or ".mm")
        {
            var sourceIndex = args.FindIndex(arg => arg == $"\"{request.SourceFile}\"");
            args.Insert(sourceIndex < 0 ? 0 : sourceIndex, extension == ".m" ? "-x objective-c" : "-x objective-c++");
            if (extension == ".mm") args.Add("-fobjc-arc");

            // The base builder treats every non-.c source as C++; Objective-C takes the C standard instead.
            if (extension == ".m")
            {
                var standardIndex = args.FindIndex(arg => arg.StartsWith("-std=c++", StringComparison.Ordinal) || arg.StartsWith("-std=gnu++", StringComparison.Ordinal));
                if (standardIndex >= 0) args[standardIndex] = GetCLanguageStandardFlag();
            }
        }

        // Clang cannot write one precompiled header for two architectures, so it is built for the target architecture.
        if (request.CodeGeneration.UniversalBinary)
            SetArchitectures(args, request.CreatePrecompiledHeader ? [ArchitectureName] : UniversalArchitectures);

        return args;
    }

    public override IReadOnlyList<string> BuildLinkArguments(LinkRequest request)
    {
        var args = base.BuildLinkArguments(request).ToList();

        if (request.OutputType == TargetType.SharedLibrary)
        {
            // ld64 spells -shared as -dynamiclib. The install name lets dependents find the dylib through their rpath.
            var sharedIndex = args.IndexOf("-shared");
            if (sharedIndex >= 0) args[sharedIndex] = "-dynamiclib";
            args.Add($"-Wl,-install_name,@rpath/{Path.GetFileName(request.OutputFile)}");
        }

        if (request.CodeGeneration.UniversalBinary)
            SetArchitectures(args, UniversalArchitectures);

        // The ld64 counterpart of --as-needed: runtime-loaded plugins stay out of a target's load commands.
        args.Add("-Wl,-dead_strip_dylibs");
        // Shared libraries the target links against are found next to it at run time.
        args.Add("-Wl,-rpath,@loader_path");
        // Inside an application bundle they are in Contents/Frameworks.
        if (request.CodeGeneration.AppBundle && request.OutputType == TargetType.Executable)
            args.Add("-Wl,-rpath,@executable_path/../Frameworks");
        // Leaves room to rewrite install names and rpaths after the link (install_name_tool).
        args.Add("-Wl,-headerpad_max_install_names");
        if (ConfigurationFlags.IsRelease(request.Configuration))
        {
            // Removes unreferenced code and data, and strips local symbols with -x; -s would also remove the exports
            // plugins are loaded through. Debug information stays in the object files for dsymutil.
            args.Add("-Wl,-dead_strip");
            args.Add("-Wl,-x");
        }

        return args;
    }

    // libtool -static builds the archive afresh from its objects, thin or universal, with a table of contents.
    public override IReadOnlyList<string> BuildArchiveArguments(ArchiveRequest request)
    {
        var args = new List<string> { "-static", "-no_warning_for_no_symbols", $"-o \"{request.OutputFile}\"" };
        args.AddRange(request.ObjectFiles.Select(objectFile => $"\"{objectFile}\""));
        return args;
    }

    // The debug information stays in the object files until dsymutil collects it next to the binary, where debuggers,
    // profilers and crash reporters find it.
    public override IReadOnlyList<PostLinkCommand> GetPostLinkCommands(LinkRequest request)
    {
        if (!request.GenerateDebugInfo) return [];

        var name = Path.GetFileName(request.OutputFile);
        var dsym = request.OutputFile + ".dSYM";
        return
        [
            new PostLinkCommand(
                $"Generate {name}.dSYM",
                DsymutilPath,
                [$"\"{request.OutputFile}\"", $"-o \"{dsym}\""],
                [Path.Combine(dsym, "Contents", "Resources", "DWARF", name)])
        ];
    }

    // Named <header>.pch so that, in universal builds, Clang finds it from an -include of <folder>/<header>.
    public override string GetPrecompiledHeaderFileName(string header) => Path.GetFileName(header) + ".pch";

    // A universal compile runs one compiler job per architecture, but -include-pch cannot be limited to one of them.
    // The target architecture's job includes <pch folder>/<header>, which Clang replaces with the <header>.pch next to
    // it; the other architecture includes the real header.
    protected override string GetPrecompiledHeaderUseArgument(CompileRequest request)
    {
        if (!request.CodeGeneration.UniversalBinary) return base.GetPrecompiledHeaderUseArgument(request);

        var otherArchitecture = UniversalArchitectures.First(architecture => architecture != ArchitectureName);
        var probe = Path.ChangeExtension(request.PrecompiledHeader!, null);
        var header = request.PrecompiledHeaderInclude ?? probe;
        return $"-Xarch_{ArchitectureName} -include\"{probe}\" -Xarch_{otherArchitecture} -include\"{header}\"";
    }

    // Apple Clang takes the SDK through -isysroot; --sysroot does not set the framework search path.
    protected override void AddTargetArguments(List<string> args)
    {
        if (!string.IsNullOrEmpty(TargetTriple))
            args.Add($"--target={TargetTriple}");

        if (!string.IsNullOrEmpty(Sysroot))
            args.Add($"-isysroot \"{Sysroot}\"");
    }

    // A target triple names one architecture; -arch can be repeated, with the deployment target given separately.
    private void SetArchitectures(List<string> args, IReadOnlyList<string> architectures)
    {
        var index = args.FindIndex(arg => arg.StartsWith("--target=", StringComparison.Ordinal));
        if (index >= 0) args.RemoveAt(index);
        else index = 0;

        args.InsertRange(index, architectures.Select(architecture => $"-arch {architecture}").Append($"-mmacosx-version-min={DeploymentTarget}"));
    }
}
