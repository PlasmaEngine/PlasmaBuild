using System.Diagnostics;
using System.Runtime.InteropServices;
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Graph;
using PlasmaBuild.Core.Implementations;
using PlasmaBuild.Core.Interfaces;
using PlasmaBuild.Core.Rules;
using PlasmaBuild.Executors;
using PlasmaBuild.Platforms;
using PlasmaBuild.Platforms.Windows;

namespace PlasmaBuild.CLI.Tests;

public sealed class ClangClIntegrationTests
{
    [ClangClFact]
    public async Task Build_WithClangCl_CompilesLinksAndTracksHeaders()
    {
        var root = Path.Combine(Path.GetTempPath(), $"PlasmaBuildClangClIntegration-{Guid.NewGuid():N}");
        var source = Path.Combine(root, "Source");
        Directory.CreateDirectory(source);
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
            var header = Path.Combine(source, "Value.h");
            File.WriteAllText(header, "#pragma once\ninline int Value() { return 3; }\n");
            File.WriteAllText(Path.Combine(source, "Pch.h"), "#pragma once\n#include <vector>\n");
            File.WriteAllText(Path.Combine(source, "Main.cpp"),
                "#include \"Pch.h\"\n#include \"Value.h\"\nextern \"C\" int Helper(void);\n" +
                "int main() { std::vector<int> values{Value()}; return values[0] + Helper(); }\n");
            File.WriteAllText(Path.Combine(source, "Helper.c"), "int Helper(void) { return 1; }\n");
            var module = new ClangClModule(context)
            {
                SourceDirectory = "Source",
                SharedPCHHeaderFile = "Pch.h",
                PCHUsage = PCHUsage.UseExplicitOrShared
            };
            var target = new ClangClTarget(context) { OutputName = "Game" };
            var toolchain = ClangClFactAttribute.CreateToolchain()!;
            var executable = Path.Combine(context.OutputDirectory, "Game.exe");

            var first = await BuildAsync(context, toolchain, target, module);
            AssertSuccess(first);
            (await RunAsync(executable)).Should().Be(4);

            var unchanged = await BuildAsync(context, toolchain, target, module);
            AssertSuccess(unchanged);
            unchanged.SuccessfulActions.Should().Be(0);

            // The Make dependency file clang-cl writes must bring in the header.
            File.WriteAllText(header, "#pragma once\ninline int Value() { return 5; }\n");
            var changed = await BuildAsync(context, toolchain, target, module);
            AssertSuccess(changed);
            changed.ActionResults.Should().Contain(result => result.Action.Description == "Compile Main.cpp");
            (await RunAsync(executable)).Should().Be(6);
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

    private sealed class ClangClModule(BuildContext context) : ModuleRules(context);
    private sealed class ClangClTarget(BuildContext context) : TargetRules(context);
}

public sealed class ClangClFactAttribute : FactAttribute
{
    public ClangClFactAttribute()
    {
        if (CreateToolchain() == null)
            Skip = "Requires MSVC and clang-cl with lld-link and llvm-lib.";
    }

    /// <summary>
    /// The x64 clang-cl toolchain, or null when MSVC or the LLVM tools are not installed.
    /// </summary>
    public static IToolchain? CreateToolchain()
    {
        if (!OperatingSystem.IsWindows() || PlatformFactory.GetSDK(TargetPlatform.Windows)?.Detect() is not { } sdk)
            return null;

        var tools = ClangClToolchain.FindTools(
            "clang-cl",
            WindowsSDK.FindVisualStudioInstallations().Prepend(sdk.InstallPath),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            MsvcToolchain.GetHostArchitecture(RuntimeInformation.OSArchitecture, _ => true),
            File.Exists,
            _ => null);
        return tools == null ? null : new ClangClToolchain(sdk, TargetArchitecture.X64, tools);
    }
}
