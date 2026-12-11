// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Packaging;
using PlasmaBuild.Core.Toolchains;

namespace PlasmaBuild.Core.Tests;

[Collection(PlatformRegistryCollection.Name)]
public sealed class PackagingTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"PlasmaBuildPackagingTests-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void PackagingSettings_Get_CreatesPlatformSettingsOnce()
    {
        var settings = new PackagingSettings();

        settings.TryGet<TestPlatformSettings>(out _).Should().BeFalse();
        var created = settings.Get<TestPlatformSettings>();
        created.Value = "set";

        settings.Get<TestPlatformSettings>().Should().BeSameAs(created);
        settings.TryGet<TestPlatformSettings>(out var found).Should().BeTrue();
        found.Value.Should().Be("set");
    }

    [Fact]
    public void Build_WithPackager_RunsPackageStepsInOrderAfterLinkAndPostBuildSteps()
    {
        var context = CreateContext(TargetPlatform.Linux);
        var target = CreateTarget(context);
        target.PostBuildSteps.Add(new BuildStep { Description = "Post", Command = "post" });
        var packager = new RecordingPackager(TargetPlatform.Linux);

        var graph = Build(context, target, packager);

        var link = graph.Actions.Single(action => action.Type == ActionType.Link);
        var post = graph.Actions.Single(action => action.Description == "Post");
        var stage = graph.Actions.Single(action => action.Description == "Stage Game");
        var package = graph.Actions.Single(action => action.Description == "Package Game");
        stage.ModuleName.Should().Be("Target:package");
        stage.Dependencies.Should().Contain([link, post]);
        package.Dependencies.Should().Contain([link, post, stage]);
        package.Outputs.Select(output => output.Path).Should().ContainSingle()
            .Which.Should().Be(Path.Combine(_root, "Binaries", "Game.pkg"));
    }

    [Fact]
    public void Build_WithPackager_DescribesTheTargetToPackage()
    {
        var context = CreateContext(TargetPlatform.Linux);
        var target = CreateTarget(context);
        var prebuilt = Path.Combine(_root, "ThirdParty", "libVendor.so");
        Directory.CreateDirectory(Path.GetDirectoryName(prebuilt)!);
        File.WriteAllText(prebuilt, "vendor");
        target.Packaging.DataDirectories.Add("Data");
        target.Packaging.RuntimeFiles.Add("ThirdParty/libVendor.so");
        var packager = new RecordingPackager(TargetPlatform.Linux);

        Build(context, target, packager, moduleLibraries: ["ThirdParty/libVendor.so", "ThirdParty/missing.so"]);

        var request = packager.Requests.Should().ContainSingle().Subject;
        request.PrimaryOutput.Should().Be(Path.Combine(_root, "Binaries", "Game.so"));
        request.LinkedLibraries.Should().Equal(prebuilt);
        request.DataDirectories.Should().Equal(Path.Combine(_root, "Data"));
        request.RuntimeFiles.Should().Equal(prebuilt);
        request.PackageDirectory.Should().Be(Path.Combine(_root, "Binaries"));
    }

    [Fact]
    public void Build_PackagerForAnotherPlatform_IsIgnored()
    {
        var context = CreateContext(TargetPlatform.Linux);
        var packager = new RecordingPackager(TargetPlatform.Android);

        var graph = Build(context, CreateTarget(context), packager);

        packager.Requests.Should().BeEmpty();
        graph.Actions.Should().NotContain(action => action.ModuleName == "Target:package");
    }

    [Fact]
    public void Build_PackagerWithoutSteps_AddsNoActions()
    {
        var context = CreateContext(TargetPlatform.Linux);
        var packager = new RecordingPackager(TargetPlatform.Linux) { Enabled = false };

        var graph = Build(context, CreateTarget(context), packager);

        packager.Requests.Should().ContainSingle();
        graph.Actions.Should().NotContain(action => action.ModuleName == "Target:package");
    }

    [Fact]
    public void Build_DataFileAddedOrChanged_MakesPackagingStale_ButARelinkedBinaryOnlyByTimestamp()
    {
        var context = CreateContext(TargetPlatform.Linux);
        var data = Path.Combine(_root, "Data");
        Directory.CreateDirectory(data);
        File.WriteAllText(Path.Combine(data, "level.bin"), "one");
        Directory.CreateDirectory(Path.Combine(_root, "Binaries"));
        File.WriteAllText(Path.Combine(_root, "Binaries", "Game.so"), "binary v1");

        PersistPackageState(BuildPackageAction(context));
        PackageState(BuildPackageAction(context)).ForceOutOfDate.Should().BeFalse("nothing changed");

        // The linked binary is produced by the graph: its timestamp, not its content, decides.
        File.WriteAllText(Path.Combine(_root, "Binaries", "Game.so"), "binary v2, relinked");
        PackageState(BuildPackageAction(context)).ForceOutOfDate.Should().BeFalse();

        File.WriteAllText(Path.Combine(data, "new.bin"), "added");
        var afterAdd = BuildPackageAction(context);
        PackageState(afterAdd).ForceOutOfDate.Should().BeTrue("a new data file must be packaged");
        afterAdd.Inputs.Select(input => input.Path).Should().Contain(Path.Combine(data, "new.bin"));
        PersistPackageState(afterAdd);

        File.WriteAllText(Path.Combine(data, "level.bin"), "changed level");
        PackageState(BuildPackageAction(context)).ForceOutOfDate.Should().BeTrue("a changed data file must be packaged");
    }

    [Fact]
    public void PackageInputs_EnumerateFiles_ListsSortedFilesAndSkipsMissingDirectories()
    {
        var data = Path.Combine(_root, "Data");
        Directory.CreateDirectory(Path.Combine(data, "Sub"));
        File.WriteAllText(Path.Combine(data, "b.txt"), "b");
        File.WriteAllText(Path.Combine(data, "Sub", "a.txt"), "a");

        var files = PackageInputs.EnumerateFiles([data, Path.Combine(_root, "Missing")]);

        files.Should().BeEquivalentTo([Path.Combine(data, "b.txt"), Path.Combine(data, "Sub", "a.txt")]);
        files.Should().BeInAscendingOrder(StringComparer.Ordinal);
    }

    [Fact]
    public void PackageInputs_Fingerprint_IsStableAndChangesWithValues()
    {
        PackageInputs.Fingerprint(["a", null, "c"]).Should().Be(PackageInputs.Fingerprint(["a", null, "c"]));
        PackageInputs.Fingerprint(["a", "b"]).Should().NotBe(PackageInputs.Fingerprint(["a", "c"]));
        PackageInputs.Fingerprint(["a"]).Should().HaveLength(16);
    }

    private BuildAction BuildPackageAction(BuildContext context)
    {
        var target = CreateTarget(context);
        target.Packaging.DataDirectories.Add("Data");
        var graph = Build(context, target, new RecordingPackager(TargetPlatform.Linux));
        return graph.Actions.Single(action => action.Description == "Stage Game");
    }

    private static FileItem PackageState(BuildAction action) =>
        action.Inputs.Single(input => input.Path.EndsWith(".inputs.state", StringComparison.Ordinal));

    private static void PersistPackageState(BuildAction action)
    {
        var state = PackageState(action);
        Directory.CreateDirectory(Path.GetDirectoryName(state.Path)!);
        File.WriteAllText(state.Path, state.PendingContentState ?? File.ReadAllText(state.Path));
    }

    private BuildContext CreateContext(TargetPlatform platform) => new()
    {
        Platform = platform,
        Architecture = TargetArchitecture.X64,
        Configuration = BuildConfiguration.Development,
        ProjectRoot = _root,
        IntermediateDirectory = Path.Combine(_root, "Intermediate"),
        OutputDirectory = Path.Combine(_root, "Binaries"),
        UsePCH = false
    };

    private GameTarget CreateTarget(BuildContext context)
    {
        var source = Path.Combine(_root, "Source", "Game");
        Directory.CreateDirectory(source);
        File.WriteAllText(Path.Combine(source, "Game.cpp"), "int game() { return 0; }\n");
        return new GameTarget(context) { Type = TargetType.SharedLibrary, UseUnityBuild = false };
    }

    private static ActionGraph Build(
        BuildContext context,
        TargetRules target,
        IPlatformPackager packager,
        IReadOnlyList<string>? moduleLibraries = null)
    {
        var module = new GameModule(context) { SourceDirectory = "Source/Game", UseUnityBuild = false };
        module.PrivateLibraries.AddRange(moduleLibraries ?? []);
        var commands = new ClangCommandBuilder();
        var toolchain = new Mock<IToolchain>();
        toolchain.SetupGet(value => value.CommandBuilder).Returns(commands);
        toolchain.SetupGet(value => value.CompilerPath).Returns("test-compiler");
        toolchain.SetupGet(value => value.LinkerPath).Returns("test-linker");
        toolchain.SetupGet(value => value.ObjectFileExtension).Returns(".o");
        toolchain.SetupGet(value => value.ExecutableExtension).Returns("");
        toolchain.SetupGet(value => value.SharedLibraryExtension).Returns(".so");
        toolchain.SetupGet(value => value.StaticLibraryExtension).Returns(".a");
        toolchain.SetupGet(value => value.Environment).Returns(new Dictionary<string, string>());
        return new ActionGraphBuilder(context, toolchain.Object, new Sha256DigestCalculator())
        {
            Packagers = [packager]
        }.Build(target, [module]);
    }

    private sealed class RecordingPackager(TargetPlatform platform) : IPlatformPackager
    {
        public TargetPlatform Platform { get; } = platform;
        public bool Enabled { get; init; } = true;
        public List<PackageRequest> Requests { get; } = [];

        public IEnumerable<BuildStep> CreatePackageSteps(PackageRequest request)
        {
            Requests.Add(request);
            if (!Enabled)
            {
                return [];
            }

            var staged = Path.Combine(request.Context.IntermediateDirectory, "Package", "staged.zip");
            var package = Path.Combine(request.PackageDirectory, request.OutputName + ".pkg");
            return
            [
                new BuildStep
                {
                    Description = $"Stage {request.OutputName}",
                    Command = $"managed:stage:{PackageInputs.Fingerprint([request.OutputName])}",
                    Inputs = [request.PrimaryOutput, .. PackageInputs.EnumerateFiles(request.DataDirectories)],
                    Outputs = [staged]
                },
                new BuildStep
                {
                    Description = $"Package {request.OutputName}",
                    Command = "managed:package",
                    Inputs = [staged],
                    Outputs = [package]
                }
            ];
        }
    }

    private sealed class TestPlatformSettings
    {
        public string? Value { get; set; }
    }

    private sealed class GameModule(BuildContext context) : ModuleRules(context);

    private sealed class GameTarget(BuildContext context) : TargetRules(context);
}
