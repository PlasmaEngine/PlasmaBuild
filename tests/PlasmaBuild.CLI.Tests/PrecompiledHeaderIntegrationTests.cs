using System.Diagnostics;
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Graph;
using PlasmaBuild.Core.Implementations;
using PlasmaBuild.Core.Interfaces;
using PlasmaBuild.Core.Rules;
using PlasmaBuild.Executors;
using PlasmaBuild.Platforms;

namespace PlasmaBuild.CLI.Tests;

public sealed class PrecompiledHeaderIntegrationTests
{
    [MsvcFact]
    public async Task Build_SharedPch_LinksAndRebuildsAfterNestedHeaderChanges()
    {
        var root = Path.Combine(Path.GetTempPath(), $"PlasmaBuildPchIntegration-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(root, "Source"));
        try
        {
            var context = new BuildContext
            {
                Platform = TargetPlatform.Windows,
                Architecture = TargetArchitecture.X64,
                Configuration = BuildConfiguration.Development,
                ProjectRoot = root,
                IntermediateDirectory = Path.Combine(root, "Intermediate"),
                OutputDirectory = Path.Combine(root, "Binaries"),
                ParallelJobs = 2
            };
            var source = Path.Combine(root, "Source");
            var nestedHeader = Path.Combine(source, "Nested.h");
            File.WriteAllText(nestedHeader, "#pragma once\ninline int Value() { return 7; }\n");
            File.WriteAllText(Path.Combine(source, "Pch.h"), "#pragma once\n#include <vector>\n#include \"Nested.h\"\n");
            File.WriteAllText(Path.Combine(source, "Main.cpp"), "#include \"Pch.h\"\nextern \"C\" int helper(void);\nint main() { std::vector<int> values{Value()}; return values[0] + helper(); }\n");
            File.WriteAllText(Path.Combine(source, "Helper.c"), "int helper(void) { return 0; }\n");
            var module = new PchModule(context)
            {
                SourceDirectory = "Source",
                SharedPCHHeaderFile = "Pch.h",
                PCHUsage = PCHUsage.UseExplicitOrShared
            };
            var target = new PchTarget(context);
            var toolchain = PlatformFactory.CreateToolchain(TargetPlatform.Windows, TargetArchitecture.X64)!;

            var first = await BuildAsync(context, toolchain, target, module);
            AssertSuccess(first);
            first.SuccessfulActions.Should().Be(4);
            (await RunAsync(Path.Combine(context.OutputDirectory, "Pch.exe"))).Should().Be(7);

            var second = await BuildAsync(context, toolchain, target, module);
            AssertSuccess(second);
            second.SkippedActions.Should().Be(4);
            second.SuccessfulActions.Should().Be(0);

            // Fingerprints must detect transitive header changes even when timestamps stay unchanged.
            var timestamp = File.GetLastWriteTimeUtc(nestedHeader);
            File.WriteAllText(nestedHeader, "#pragma once\ninline int Value() { return 9; }\n");
            File.SetLastWriteTimeUtc(nestedHeader, timestamp);
            var changed = await BuildAsync(context, toolchain, target, module);
            AssertSuccess(changed);
            changed.ActionResults.Should().Contain(result => result.Action.Type == ActionType.GeneratePCH);
            changed.ActionResults.Should().Contain(result => result.Action.Description == "Compile Main.cpp");
            changed.SkippedActions.Should().Be(1, "the unrelated C source does not use the PCH");
            (await RunAsync(Path.Combine(context.OutputDirectory, "Pch.exe"))).Should().Be(9);

            var unchanged = await BuildAsync(context, toolchain, target, module);
            AssertSuccess(unchanged);
            unchanged.SkippedActions.Should().Be(4);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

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

    private sealed class PchModule(BuildContext context) : ModuleRules(context);
    private sealed class PchTarget(BuildContext context) : TargetRules(context);
}

public sealed class MsvcFactAttribute : FactAttribute
{
    public MsvcFactAttribute()
    {
        if (!OperatingSystem.IsWindows() || PlatformFactory.GetSDK(TargetPlatform.Windows) == null)
            Skip = "Requires the Windows MSVC toolchain.";
    }
}
