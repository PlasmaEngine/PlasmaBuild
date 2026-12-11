using System.Diagnostics;
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Graph;
using PlasmaBuild.Core.Implementations;
using PlasmaBuild.Core.Interfaces;
using PlasmaBuild.Core.Rules;
using PlasmaBuild.Executors;
using PlasmaBuild.Platforms;

namespace PlasmaBuild.CLI.Tests;

public sealed class WindowsResourceIntegrationTests
{
    [MsvcFact]
    public async Task Build_ResourceScript_IsCompiledLinkedAndUpToDateAfterwards()
    {
        var root = Path.Combine(Path.GetTempPath(), $"PlasmaBuildResourceIntegration-{Guid.NewGuid():N}");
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
            File.WriteAllText(Path.Combine(source, "Main.cpp"),
                "#include <windows.h>\n#include \"Resource.h\"\n" +
                "int main() { char text[32]; return LoadStringA(GetModuleHandleA(nullptr), IDS_GREETING, text, sizeof(text)); }\n");
            File.WriteAllText(Path.Combine(source, "Resource.h"), "#define IDS_GREETING 7\n");
            // winres.h comes from the SDK through INCLUDE, Resource.h from the script's folder, GREETING from the module.
            File.WriteAllText(Path.Combine(source, "Game.rc"),
                "#include <winres.h>\n#include \"Resource.h\"\nSTRINGTABLE\nBEGIN\n    IDS_GREETING GREETING\nEND\n");
            var module = new ResourceModule(context) { SourceDirectory = "Source" };
            module.PrivateDefinitions.Add("GREETING=\\\"Hello\\\"");
            module.PublicSystemLibraries.Add("user32");
            var target = new ResourceTarget(context) { OutputName = "Game" };
            target.WindowsSettings.Subsystem = WindowsSubsystem.Console;
            target.WindowsSettings.StaticRuntimeLibrary = true;
            var toolchain = PlatformFactory.CreateToolchain(TargetPlatform.Windows, TargetArchitecture.X64)!;

            var first = await BuildAsync(context, toolchain, target, module);
            AssertSuccess(first);
            first.ActionResults.Should().Contain(result => result.Action.Description == "Compile Game.rc");
            (await RunAsync(Path.Combine(context.OutputDirectory, "Game.exe"))).Should().Be("Hello".Length);

            var second = await BuildAsync(context, toolchain, target, module);
            AssertSuccess(second);
            second.SuccessfulActions.Should().Be(0);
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

    private sealed class ResourceModule(BuildContext context) : ModuleRules(context);
    private sealed class ResourceTarget(BuildContext context) : TargetRules(context);
}
