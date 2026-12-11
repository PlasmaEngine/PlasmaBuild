using PlasmaBuild.Core.Toolchains;

namespace PlasmaBuild.Core.Tests;

// The Objective-C rule asks the process-wide platform registry whether the platform is in the Apple group.
[Collection(PlatformRegistryCollection.Name)]
public sealed class ActionGraphBuilderSourceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"PlasmaBuildSourceTests-{Guid.NewGuid():N}");

    [Fact]
    public void Build_ApplePlatform_CompilesObjectiveCSourcesWithoutCppPch()
    {
        var context = CreateContext(TargetPlatform.Mac, BuildConfiguration.Development);
        var module = CreateModule(context);

        var graph = Build(context, module, new ClangCommandBuilder());

        var compiles = graph.Actions.Where(action => action.Type == ActionType.Compile).ToList();
        compiles.Select(action => action.Description).Should()
            .Contain(["Compile Main.cpp", "Compile Bridge.m", "Compile View.mm"]);
        graph.Actions.Should().Contain(action => action.Type == ActionType.GeneratePCH);
        foreach (var objectiveC in compiles.Where(action => action.Description is "Compile Bridge.m" or "Compile View.mm"))
        {
            ReadArguments(objectiveC).Should().NotContain("-include-pch");
            objectiveC.Dependencies.Should().NotContain(action => action.Type == ActionType.GeneratePCH);
        }
    }

    [Fact]
    public void Build_NonApplePlatform_IgnoresObjectiveCSources()
    {
        var context = CreateContext(TargetPlatform.Windows, BuildConfiguration.Development);
        var module = CreateModule(context);

        var graph = Build(context, module, new MsvcCommandBuilder());

        graph.Actions.Where(action => action.Type == ActionType.Compile).Select(action => action.Description)
            .Should().Contain("Compile Main.cpp")
            .And.NotContain("Compile Bridge.m")
            .And.NotContain("Compile View.mm");
    }

    [Theory]
    [InlineData(BuildConfiguration.Debug, "/Od")]
    [InlineData(BuildConfiguration.Development, "/O2")]
    [InlineData(BuildConfiguration.Shipping, "/O2")]
    public void Build_DefaultOptimization_FollowsConfiguration(BuildConfiguration configuration, string expectedFlag)
    {
        var context = CreateContext(TargetPlatform.Windows, configuration);
        var module = CreateModule(context);
        module.PCHUsage = PCHUsage.NoPCHs;

        var graph = Build(context, module, new MsvcCommandBuilder());

        ReadArguments(graph.Actions.Single(action => action.Description == "Compile Main.cpp"))
            .Should().Contain(expectedFlag);
    }

    [Fact]
    public void Build_DevelopmentModuleOverride_KeepsRequestedOptimization()
    {
        var context = CreateContext(TargetPlatform.Windows, BuildConfiguration.Development);
        var module = CreateModule(context);
        module.PCHUsage = PCHUsage.NoPCHs;
        module.OptimizeCode = OptimizationLevel.Disabled;

        var graph = Build(context, module, new MsvcCommandBuilder());

        ReadArguments(graph.Actions.Single(action => action.Description == "Compile Main.cpp"))
            .Should().Contain("/Od").And.NotContain("/O2");
    }

    [Fact]
    public void Build_AdditionalSourceDirectories_CompileWithModuleAndFilterPlatformFolders()
    {
        var context = CreateContext(TargetPlatform.Windows, BuildConfiguration.Development);
        var module = CreateModule(context);
        module.PCHUsage = PCHUsage.NoPCHs;
        WriteSource("Extra/Code/Shared.cpp");
        WriteSource("Extra/Code/Platforms/Windows/WindowsOnly.cpp");
        WriteSource("Extra/Code/Platforms/Linux/LinuxOnly.cpp");
        WriteSource("Extra/Code/Notes.txt");
        module.AdditionalSourceDirectories.Add("Extra/Code");

        var graph = Build(context, module, new MsvcCommandBuilder());

        var compiles = graph.Actions.Where(action => action.Type == ActionType.Compile).ToList();
        compiles.Select(action => action.Description).Should()
            .Contain(["Compile Main.cpp", "Compile Shared.cpp", "Compile WindowsOnly.cpp"])
            .And.NotContain("Compile LinuxOnly.cpp");
        compiles.Single(action => action.Description == "Compile Shared.cpp").Outputs.Single().Path.Should()
            .Be(Path.Combine(_root, "Intermediate", "TestModule", "Extra", "Code", "Shared.cpp.obj"));
        graph.Actions.Single(action => action.Type == ActionType.Link).Inputs.Select(input => input.Path)
            .Should().Contain(Path.Combine(_root, "Intermediate", "TestModule", "Extra", "Code", "Shared.cpp.obj"));
    }

    [Theory]
    [InlineData("Linux", true)]
    [InlineData("Windows", false)]
    public void Build_AdditionalSourceDirectoryInsidePlatformFolder_BuildsOnlyForThatPlatform(string platformName, bool expected)
    {
        var platform = TargetPlatform.FromName(platformName);
        var context = CreateContext(platform, BuildConfiguration.Development);
        var module = CreateModule(context);
        module.PCHUsage = PCHUsage.NoPCHs;
        WriteSource("Platforms/Linux/Source/Core/LinuxCore.cpp");
        module.AdditionalSourceDirectories.Add("Platforms/Linux/Source/Core");

        IToolCommandBuilder commands = platform == TargetPlatform.Windows ? new MsvcCommandBuilder() : new ClangCommandBuilder();
        var graph = Build(context, module, commands);

        graph.Actions.Any(action => action.Description == "Compile LinuxCore.cpp").Should().Be(expected);
    }

    [Fact]
    public void Build_AdditionalSourceDirectoryOutsideProject_KeepsObjectsInModuleIntermediateFolder()
    {
        var external = _root + "-external";
        try
        {
            Directory.CreateDirectory(Path.Combine(external, "Platforms", "Linux"));
            File.WriteAllText(Path.Combine(external, "External.cpp"), "int external() { return 0; }\n");
            File.WriteAllText(Path.Combine(external, "Platforms", "Linux", "ExternalLinux.cpp"), "int linux() { return 0; }\n");
            var context = CreateContext(TargetPlatform.Windows, BuildConfiguration.Development);
            var module = CreateModule(context);
            module.PCHUsage = PCHUsage.NoPCHs;
            module.AdditionalSourceDirectories.Add(external);

            var graph = Build(context, module, new MsvcCommandBuilder());

            graph.Actions.Should().NotContain(action => action.Description == "Compile ExternalLinux.cpp");
            var objectFile = graph.Actions.Single(action => action.Description == "Compile External.cpp").Outputs.Single().Path;
            Path.GetRelativePath(Path.Combine(_root, "Intermediate", "TestModule"), objectFile).Should()
                .StartWith("External").And.NotContain("..");
        }
        finally
        {
            if (Directory.Exists(external)) Directory.Delete(external, recursive: true);
        }
    }

    private void WriteSource(string relativePath)
    {
        var path = Path.Combine(_root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "int value() { return 0; }\n");
    }

    private BuildContext CreateContext(TargetPlatform platform, BuildConfiguration configuration) => new()
    {
        Platform = platform,
        Architecture = platform == TargetPlatform.Mac ? TargetArchitecture.ARM64 : TargetArchitecture.X64,
        Configuration = configuration,
        ProjectRoot = _root,
        IntermediateDirectory = Path.Combine(_root, "Intermediate"),
        OutputDirectory = Path.Combine(_root, "Binaries"),
        UsePCH = true
    };

    private TestModule CreateModule(BuildContext context)
    {
        var source = Path.Combine(_root, "Source");
        Directory.CreateDirectory(source);
        File.WriteAllText(Path.Combine(source, "Pch.h"), "#pragma once\n");
        File.WriteAllText(Path.Combine(source, "Main.cpp"), "int main() { return 0; }\n");
        File.WriteAllText(Path.Combine(source, "Bridge.m"), "int bridge(void) { return 0; }\n");
        File.WriteAllText(Path.Combine(source, "View.mm"), "int view() { return 0; }\n");
        return new TestModule(context)
        {
            SourceDirectory = "Source",
            PCHUsage = PCHUsage.UseExplicitOrShared,
            SharedPCHHeaderFile = "Pch.h",
            UseUnityBuild = false
        };
    }

    private static ActionGraph Build(BuildContext context, ModuleRules module, IToolCommandBuilder commands)
    {
        var target = new TestTarget(context) { UseUnityBuild = false };
        var toolchain = new Mock<IToolchain>();
        toolchain.SetupGet(value => value.CommandBuilder).Returns(commands);
        toolchain.SetupGet(value => value.CompilerPath).Returns("test-compiler");
        toolchain.SetupGet(value => value.LinkerPath).Returns("test-linker");
        toolchain.SetupGet(value => value.ObjectFileExtension).Returns(commands is MsvcCommandBuilder ? ".obj" : ".o");
        toolchain.SetupGet(value => value.ExecutableExtension).Returns(commands is MsvcCommandBuilder ? ".exe" : "");
        toolchain.SetupGet(value => value.Environment).Returns(new Dictionary<string, string>());
        return new ActionGraphBuilder(context, toolchain.Object, new Sha256DigestCalculator()).Build(target, [module]);
    }

    private static string ReadArguments(BuildAction action) =>
        File.ReadAllText(action.Inputs.Single(input => input.Path.EndsWith(".rsp")).Path);

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private sealed class TestModule(BuildContext context) : ModuleRules(context);
    private sealed class TestTarget(BuildContext context) : TargetRules(context);
}
