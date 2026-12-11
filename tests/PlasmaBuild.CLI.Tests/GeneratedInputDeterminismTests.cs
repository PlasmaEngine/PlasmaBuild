using FluentAssertions;
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Rules;
using PlasmaBuild.Optimizations;

namespace PlasmaBuild.CLI.Tests;

public sealed class GeneratedInputDeterminismTests
{
    [Fact]
    public void GenerateUnityFiles_UnchangedInputs_ProduceIdenticalContent()
    {
        var tempDirectory = CreateTempDirectory();
        try
        {
            var sourceDirectory = Path.Combine(tempDirectory, "Source", "Test");
            Directory.CreateDirectory(sourceDirectory);
            var source = Path.Combine(sourceDirectory, "Test.cpp");
            File.WriteAllText(source, "void Test() {}\n");

            var context = CreateContext(tempDirectory);
            var module = new TestModule(context) { SourceDirectory = "Source/Test" };
            var generator = new UnityBuildGenerator();

            var first = generator.GenerateUnityFiles(module, [source], context.IntermediateDirectory);
            var second = generator.GenerateUnityFiles(module, [source], context.IntermediateDirectory);

            second.Single().Content.Should().Be(first.Single().Content);
        }
        finally
        {
            Directory.Delete(tempDirectory, recursive: true);
        }
    }

    private static BuildContext CreateContext(string root) => new()
    {
        Platform = TargetPlatform.Windows,
        Architecture = TargetArchitecture.X64,
        Configuration = BuildConfiguration.Development,
        ProjectRoot = root,
        IntermediateDirectory = Path.Combine(root, "Intermediate"),
        OutputDirectory = Path.Combine(root, "Binaries")
    };

    private static string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), $"PlasmaBuildTests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private sealed class TestModule(BuildContext context) : ModuleRules(context);
}
