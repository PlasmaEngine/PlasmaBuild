using System.Diagnostics;
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Graph;
using PlasmaBuild.Core.Implementations;
using PlasmaBuild.Core.Interfaces;
using PlasmaBuild.Core.Rules;
using PlasmaBuild.Executors;
using PlasmaBuild.Platforms;

namespace PlasmaBuild.CLI.Tests;

/// <summary>
/// Compiles, links and runs real executables with the host Clang toolchain (Linux, FreeBSD or macOS).
/// </summary>
public sealed class ClangToolchainIntegrationTests
{
    [ClangFact]
    public async Task Build_MixedCAndCpp_RunsAndRebuildsOnlyTheChangedSource()
    {
        var root = CreateRoot("Mixed");
        try
        {
            var context = Context(root);
            var source = Path.Combine(root, "Source");
            File.WriteAllText(Path.Combine(source, "Main.cpp"),
                "#include <vector>\nextern \"C\" int helper(void);\nint main() { std::vector<int> values{3, helper()}; return values[0] + values[1]; }\n");
            // 'new' is an identifier in C but a keyword in C++, so this source only compiles as C.
            var helper = Path.Combine(source, "Helper.c");
            File.WriteAllText(helper, "int helper(void) { int new = 4; return new; }\n");
            var module = new MixedModule(context) { SourceDirectory = "Source" };
            var target = new MixedTarget(context);
            var toolchain = ClangHost.CreateToolchain()!;
            var executable = Path.Combine(context.OutputDirectory, "Mixed" + toolchain.ExecutableExtension);

            var first = await BuildAsync(context, toolchain, target, module);
            AssertSuccess(first);
            var expectedActions = 3 + (context.Platform == TargetPlatform.Mac ? 1 : 0);
            if (context.Platform == TargetPlatform.Mac)
                first.ActionResults.Should().ContainSingle(result => result.Action.Description == "Generate Mixed.dSYM");
            first.SuccessfulActions.Should().Be(expectedActions);
            (await RunAsync(executable)).Should().Be(7);

            var unchanged = await BuildAsync(context, toolchain, target, module);
            AssertSuccess(unchanged);
            unchanged.SuccessfulActions.Should().Be(0);
            unchanged.SkippedActions.Should().Be(expectedActions);

            File.WriteAllText(helper, "int helper(void) { int new = 6; return new; }\n");
            var changed = await BuildAsync(context, toolchain, target, module);
            AssertSuccess(changed);
            changed.ActionResults.Should().Contain(result => result.Action.Description == "Compile Helper.c");
            changed.SkippedActions.Should().Be(1, "the C++ source did not change");
            (await RunAsync(executable)).Should().Be(9);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [ClangFact]
    public async Task Build_SharedPch_LinksAndRebuildsAfterNestedHeaderChanges()
    {
        var root = CreateRoot("Pch");
        try
        {
            var context = Context(root);
            var source = Path.Combine(root, "Source");
            var nestedHeader = Path.Combine(source, "Nested.h");
            File.WriteAllText(nestedHeader, "#pragma once\ninline int Value() { return 7; }\n");
            File.WriteAllText(Path.Combine(source, "Pch.h"), "#pragma once\n#include <vector>\n#include \"Nested.h\"\n");
            File.WriteAllText(Path.Combine(source, "Main.cpp"),
                "#include \"Pch.h\"\nextern \"C\" int helper(void);\nint main() { std::vector<int> values{Value()}; return values[0] + helper(); }\n");
            File.WriteAllText(Path.Combine(source, "Helper.c"), "int helper(void) { return 0; }\n");
            var module = new MixedModule(context)
            {
                SourceDirectory = "Source",
                SharedPCHHeaderFile = "Pch.h",
                PCHUsage = PCHUsage.UseExplicitOrShared
            };
            var target = new MixedTarget(context);
            var toolchain = ClangHost.CreateToolchain()!;
            var executable = Path.Combine(context.OutputDirectory, "Mixed" + toolchain.ExecutableExtension);

            var first = await BuildAsync(context, toolchain, target, module);
            AssertSuccess(first);
            first.ActionResults.Should().Contain(result => result.Action.Type == ActionType.GeneratePCH);
            var expectedActions = 4 + (context.Platform == TargetPlatform.Mac ? 1 : 0);
            if (context.Platform == TargetPlatform.Mac)
                first.ActionResults.Should().ContainSingle(result => result.Action.Description == "Generate Mixed.dSYM");
            first.SuccessfulActions.Should().Be(expectedActions);
            (await RunAsync(executable)).Should().Be(7);

            var unchanged = await BuildAsync(context, toolchain, target, module);
            AssertSuccess(unchanged);
            unchanged.SkippedActions.Should().Be(expectedActions);

            // Fingerprints must detect transitive header changes even when timestamps stay unchanged.
            var timestamp = File.GetLastWriteTimeUtc(nestedHeader);
            File.WriteAllText(nestedHeader, "#pragma once\ninline int Value() { return 9; }\n");
            File.SetLastWriteTimeUtc(nestedHeader, timestamp);
            var changed = await BuildAsync(context, toolchain, target, module);
            AssertSuccess(changed);
            changed.ActionResults.Should().Contain(result => result.Action.Type == ActionType.GeneratePCH);
            changed.ActionResults.Should().Contain(result => result.Action.Description == "Compile Main.cpp");
            changed.SkippedActions.Should().Be(1, "the C source does not use the PCH");
            (await RunAsync(executable)).Should().Be(9);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static string CreateRoot(string name)
    {
        var root = Path.Combine(Path.GetTempPath(), $"PlasmaBuildClang{name}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(root, "Source"));
        return root;
    }

    private static BuildContext Context(string root) => new()
    {
        Platform = PlatformFactory.GetHostPlatform(),
        Architecture = PlatformFactory.GetHostArchitecture(),
        Configuration = BuildConfiguration.Development,
        ProjectRoot = root,
        IntermediateDirectory = Path.Combine(root, "Intermediate"),
        OutputDirectory = Path.Combine(root, "Binaries"),
        ParallelJobs = 2
    };

    private static Task<BuildResult> BuildAsync(BuildContext context, IToolchain toolchain, TargetRules target, ModuleRules module)
    {
        var graph = new ActionGraphBuilder(context, toolchain, new Sha256DigestCalculator()).Build(target, [module]);
        return new ParallelExecutor(maxParallelism: 2).ExecuteAsync(graph);
    }

    private static void AssertSuccess(BuildResult result) => result.Success.Should().BeTrue(string.Join("\n",
        result.ActionResults.Where(action => !action.Success).Select(action => action.StandardOutput + action.StandardError)));

    private static async Task<int> RunAsync(string executable)
    {
        using var process = Process.Start(new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true })!;
        await process.WaitForExitAsync();
        return process.ExitCode;
    }

    private sealed class MixedModule(BuildContext context) : ModuleRules(context);
    private sealed class MixedTarget(BuildContext context) : TargetRules(context);
}

/// <summary>
/// The host's Clang toolchain: Clang on Linux and FreeBSD, Apple Clang on macOS.
/// </summary>
internal static class ClangHost
{
    private static readonly Lazy<IToolchain?> Toolchain = new(Detect);

    public static IToolchain? CreateToolchain() => Toolchain.Value;

    private static IToolchain? Detect()
    {
        var platform = PlatformFactory.GetHostPlatform();
        if (platform != TargetPlatform.Linux && platform != TargetPlatform.FreeBSD && platform != TargetPlatform.Mac)
            return null;

        // The Linux SDK falls back to GCC when Clang is missing; these tests are about Clang.
        var toolchain = PlatformFactory.CreateToolchain(platform, PlatformFactory.GetHostArchitecture());
        return toolchain != null && toolchain.Name.Contains("Clang", StringComparison.Ordinal) ? toolchain : null;
    }
}

public sealed class ClangFactAttribute : FactAttribute
{
    public ClangFactAttribute()
    {
        if (ClangHost.CreateToolchain() == null)
            Skip = "Requires Clang on a Linux, FreeBSD or macOS host.";
    }
}
