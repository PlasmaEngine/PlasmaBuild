using System.Diagnostics;
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Graph;
using PlasmaBuild.Core.Implementations;
using PlasmaBuild.Core.Interfaces;
using PlasmaBuild.Core.Rules;
using PlasmaBuild.Executors;
using PlasmaBuild.Optimizations;
using PlasmaBuild.Platforms;

namespace PlasmaBuild.CLI.Tests;

public sealed class UnityBuildIntegrationTests
{
    [MsvcFact]
    public async Task ConcurrentTargets_SharedModuleKeepsDefinitionsSeparateAndTracksUnityInputs()
    {
        var root = Path.Combine(Path.GetTempPath(), $"PlasmaUnityIntegration-{Guid.NewGuid():N}");
        var source = Path.Combine(root, "Source");
        Directory.CreateDirectory(source);
        try
        {
            var context = Context(root);
            File.WriteAllText(Path.Combine(source, "Nested.h"), "#pragma once\ninline int Value() { return 1; }\n");
            File.WriteAllText(Path.Combine(source, "Pch.h"), "#pragma once\n#include <vector>\n#include \"Nested.h\"\n");
            File.WriteAllText(Path.Combine(source, "Main.cpp"), "#include \"Pch.h\"\nextern \"C\" int first(void);\nextern \"C\" int second(void);\nint helper(); int excluded();\nint main() { std::vector<int> v{TARGET_VALUE + Value() + helper() + excluded() + first() + second()}; return v[0]; }\n");
            var helper = Path.Combine(source, "Helper.cpp");
            File.WriteAllText(helper, "static int privateValue() { return 0; }\nint helper() { return privateValue(); }\n");
            File.WriteAllText(Path.Combine(source, "Excluded.cpp"), "static int privateValue() { return 0; }\nint excluded() { return privateValue(); }\n");
            File.WriteAllText(Path.Combine(source, "First.c"), "int first(void) { return 0; }\n");
            File.WriteAllText(Path.Combine(source, "Second.c"), "int second(void) { return 0; }\n");
            var removable = Path.Combine(source, "Removed.cpp");
            File.WriteAllText(removable, "int unused() { return 0; }\n");
            var module = new SharedModule(context) { SourceDirectory = "Source", SharedPCHHeaderFile = "Pch.h", PCHUsage = PCHUsage.UseExplicitOrShared };
            module.UnityBuildExclusions.Add("Excluded.cpp");
            TargetRules[] targets = [new FirstTarget(context), new SecondTarget(context)];
            targets[0].GlobalDefinitions.Add("TARGET_VALUE=7");
            targets[1].GlobalDefinitions.Add("TARGET_VALUE=11");
            foreach (var target in targets) target.UseAdaptiveUnityBuild = false;
            var toolchain = PlatformFactory.CreateToolchain(TargetPlatform.Windows, TargetArchitecture.X64)!;
            var executor = new ParallelExecutor(2);
            var graphs = new ActionGraph[targets.Length];

            async Task<BuildResult[]> BuildBoth()
            {
                return await Task.WhenAll(targets.Select(async (target, index) =>
                {
                    graphs[index] = await new ActionGraphBuilder(context, toolchain, new Sha256DigestCalculator(), new UnityBuildGenerator(), true)
                        .BuildAsync(target, [module]);
                    return await executor.ExecuteAsync(graphs[index]);
                }));
            }

            // A failed step reports every action's status and write times, and the output of failed tools, so an
            // unexpected rebuild, skip or tool failure can be attributed.
            string Report(BuildResult[] results) => Describe(targets, graphs, results);

            void AssertActions(BuildResult[] results, int successful, int skipped) =>
                results.Should().OnlyContain(result => result.Success && result.SuccessfulActions == successful && result.SkippedActions == skipped, Report(results));

            var first = await BuildBoth();
            AssertActions(first, successful: 5, skipped: 0);
            (await Run(Path.Combine(context.OutputDirectory, "First.exe"))).Should().Be(8, Report(first));
            (await Run(Path.Combine(context.OutputDirectory, "Second.exe"))).Should().Be(12, Report(first));

            var unchanged = await BuildBoth();
            AssertActions(unchanged, successful: 0, skipped: 5);

            // MSVC dependencies must include the .cpp files #included by unity.
            var timestamp = File.GetLastWriteTimeUtc(helper);
            File.WriteAllText(helper, "static int privateValue() { return 2; }\nint helper() { return privateValue(); }\n");
            File.SetLastWriteTimeUtc(helper, timestamp);
            var changed = await BuildBoth();
            AssertActions(changed, successful: 2, skipped: 3);
            (await Run(Path.Combine(context.OutputDirectory, "First.exe"))).Should().Be(10, Report(changed));
            (await Run(Path.Combine(context.OutputDirectory, "Second.exe"))).Should().Be(14, Report(changed));

            var final = await BuildBoth();
            AssertActions(final, successful: 0, skipped: 5);

            File.Delete(removable);
            var removed = await BuildBoth();
            AssertActions(removed, successful: 2, skipped: 3);
            (await Run(Path.Combine(context.OutputDirectory, "First.exe"))).Should().Be(10, Report(removed));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [MsvcFact]
    public async Task UnityBuild_CompilesDeclaredGeneratedSourceOnFirstBuild()
    {
        var root = Path.Combine(Path.GetTempPath(), $"PlasmaUnityGenerated-{Guid.NewGuid():N}");
        var source = Path.Combine(root, "Source");
        Directory.CreateDirectory(source);
        try
        {
            var context = Context(root);
            File.WriteAllText(Path.Combine(source, "Main.cpp"), "int generated(); int main() { return generated(); }\n");
            var generated = Path.Combine(source, "Generated.cpp");
            var target = new FirstTarget(context) { UseAdaptiveUnityBuild = false };
            target.PreBuildSteps.Add(new BuildStep
            {
                Description = "Generate source", Command = "managed", Outputs = [generated],
                ManagedAction = (_, _) =>
                {
                    File.WriteAllText(generated, "int generated() { return 17; }\n");
                    return Task.FromResult(BuildStepResult.Succeeded());
                }
            });
            var module = new SharedModule(context) { SourceDirectory = "Source" };
            var toolchain = PlatformFactory.CreateToolchain(TargetPlatform.Windows, TargetArchitecture.X64)!;
            for (var iteration = 0; iteration < 2; iteration++)
            {
                var graph = new ActionGraphBuilder(context, toolchain, new Sha256DigestCalculator(), new UnityBuildGenerator(), true).Build(target, [module]);
                graph.Actions.Count(action => action.Type == ActionType.Compile).Should().Be(1);
                var result = await new ParallelExecutor(2).ExecuteAsync(graph);
                AssertSuccess([result]);
                result.SkippedActions.Should().Be(iteration == 0 ? 0 : 3);
                (await Run(Path.Combine(context.OutputDirectory, "First.exe"))).Should().Be(17);
            }
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static BuildContext Context(string root) => new()
    {
        Platform = TargetPlatform.Windows, Architecture = TargetArchitecture.X64, Configuration = BuildConfiguration.Development,
        ProjectRoot = root, IntermediateDirectory = Path.Combine(root, "Intermediate"), OutputDirectory = Path.Combine(root, "Binaries"), ParallelJobs = 2
    };

    private static void AssertSuccess(IEnumerable<BuildResult> results)
    {
        foreach (var result in results)
            result.Success.Should().BeTrue(string.Join("\n", result.ActionResults.Where(action => !action.Success).Select(action => action.StandardOutput + action.StandardError)));
    }

    private static string Describe(IReadOnlyList<TargetRules> targets, IReadOnlyList<ActionGraph> graphs, IReadOnlyList<BuildResult> results)
    {
        var lines = targets.Zip(graphs).SelectMany(entry => entry.Second.Actions.Select(action =>
            $"{entry.First.Name} {action.Description}: {action.Status}, newest input {Stamp(NewestInput(action))}, oldest output {Stamp(OldestOutput(action))}"));
        var failures = results.SelectMany(result => result.ActionResults).Where(action => !action.Success)
            .Select(action => $"{action.Action.Description} failed with exit code {action.ExitCode}:\n{action.StandardOutput}{action.StandardError}");
        // FluentAssertions formats the reason text, so braces from tool output must not reach it.
        return string.Join("\n", lines.Concat(failures)).Replace('{', '(').Replace('}', ')');
    }

    private static FileItem? NewestInput(BuildAction action) =>
        action.Inputs.Where(file => !file.IgnoreTimestamp && File.Exists(file.Path)).MaxBy(file => File.GetLastWriteTimeUtc(file.Path));

    private static FileItem? OldestOutput(BuildAction action) =>
        action.Outputs.Where(file => File.Exists(file.Path)).MinBy(file => File.GetLastWriteTimeUtc(file.Path));

    private static string Stamp(FileItem? file) =>
        file is null ? "none" : $"{Path.GetFileName(file.Path)} {File.GetLastWriteTimeUtc(file.Path):HH:mm:ss.fffffff}";

    private static async Task<int> Run(string path)
    {
        using var process = Process.Start(new ProcessStartInfo(path) { UseShellExecute = false, CreateNoWindow = true })!;
        await process.WaitForExitAsync();
        return process.ExitCode;
    }

    private sealed class SharedModule(BuildContext context) : ModuleRules(context);
    private sealed class FirstTarget(BuildContext context) : TargetRules(context);
    private sealed class SecondTarget(BuildContext context) : TargetRules(context);
}
