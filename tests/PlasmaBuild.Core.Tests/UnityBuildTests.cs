using System.Diagnostics;
using PlasmaBuild.Core.Toolchains;
using PlasmaBuild.Optimizations;

namespace PlasmaBuild.Core.Tests;

public sealed class UnityBuildTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"PlasmaUnityTests-{Guid.NewGuid():N}");

    [Fact]
    public void Build_GroupsLanguagesSeparatelyAndPreservesExclusionsPchAndPlatformFiltering()
    {
        var context = Context();
        var module = Module(context, "A.cpp", "B.cc", "C.cxx", "One.c", "Two.c", "Pch.cpp", "Excluded.cpp", "Platforms/Linux/Wrong.cpp");
        module.PrecompiledHeaderFile = "Pch.h";
        module.UnityBuildExclusions.Add("Excluded.cpp");
        var graph = Build(context, module, new FirstTarget(context));
        var compiles = graph.Actions.Where(action => action.Type == ActionType.Compile).ToList();

        compiles.Should().HaveCount(4);
        compiles.Should().Contain(action => action.Description == "Compile Pch.cpp");
        compiles.Should().Contain(action => action.Description == "Compile Excluded.cpp");
        var cppUnity = compiles.Single(action => action.Description.Contains(".Unity.") && action.Description.EndsWith(".cpp"));
        var cUnity = compiles.Single(action => action.Description.Contains(".Unity.") && action.Description.EndsWith(".c"));
        File.ReadAllText(cppUnity.Inputs[0].Path).Should().Contain("A.cpp").And.Contain("B.cc").And.Contain("C.cxx")
            .And.NotContain("Excluded.cpp").And.NotContain("Pch.cpp").And.NotContain("Wrong.cpp").And.NotContain("One.c");
        File.ReadAllText(cUnity.Inputs[0].Path).Should().Contain("One.c").And.Contain("Two.c").And.NotContain("A.cpp");
        cppUnity.Dependencies.Should().Contain(action => action.Type == ActionType.GeneratePCH);
        cUnity.Dependencies.Should().NotContain(action => action.Type == ActionType.GeneratePCH);
        cppUnity.Outputs[0].Path.Should().StartWith(context.IntermediateDirectory);
    }

    [Theory]
    [InlineData(false, true, null, ModuleType.Runtime, false)]
    [InlineData(true, false, null, ModuleType.Runtime, false)]
    [InlineData(true, true, false, ModuleType.Runtime, false)]
    [InlineData(true, false, true, ModuleType.Runtime, true)]
    [InlineData(true, true, null, ModuleType.ThirdParty, false)]
    [InlineData(true, true, true, ModuleType.ThirdParty, true)]
    public void Build_RespectsUnityConfiguration(bool contextEnabled, bool targetEnabled, bool? moduleEnabled, ModuleType type, bool expected)
    {
        var context = Context(contextEnabled);
        var module = Module(context, "A.cpp", "B.cpp");
        module.UseUnityBuild = moduleEnabled;
        module.Type = type;
        var target = new FirstTarget(context) { UseUnityBuild = targetEnabled };
        var compiles = Build(context, module, target).Actions.Where(action => action.Type == ActionType.Compile);
        compiles.Should().HaveCount(expected ? 1 : 2);
    }

    [Fact]
    public void Generate_StableOrderingAndTimestampsWithBoundedBatches()
    {
        var context = Context();
        var module = Module(context, "D.cpp", "C.cpp", "B.cpp", "A.cpp", "Single.c");
        // No anchors: batches are filled up to the file limit.
        var generator = new UnityBuildGenerator(new UnityBuildOptions { MaxFilesPerUnity = 2, AnchorInterval = int.MaxValue });
        var sources = Directory.GetFiles(Path.Combine(_root, "Source"));
        var first = generator.PrepareSources(module, sources, context, context.IntermediateDirectory, false);
        var timestamps = first.ToDictionary(path => path, File.GetLastWriteTimeUtc);
        var second = generator.PrepareSources(module, sources.Reverse().ToList(), context, context.IntermediateDirectory, false);

        second.Should().Equal(first);
        second.Should().HaveCount(3);
        second.Should().Contain(Path.Combine(_root, "Source", "Single.c"));
        second.Should().OnlyContain(path => File.GetLastWriteTimeUtc(path) == timestamps[path]);
        File.ReadAllText(second.Single(path => Path.GetFileName(path).StartsWith("TestModule.Unity.A."))).Should().Contain("A.cpp").And.Contain("B.cpp").And.NotContain("C.cpp");
        second.Should().Contain(path => Path.GetFileName(path).StartsWith("TestModule.Unity.C."));
    }

    [Fact]
    public void Build_DeclaredGeneratedSourceIsIncludedBeforeItExists()
    {
        var context = Context();
        var module = Module(context, "A.cpp");
        var generated = Path.Combine(_root, "Source", "Generated.cpp");
        var target = new FirstTarget(context);
        target.PreBuildSteps.Add(new BuildStep { Description = "Generate", Command = "generate", Outputs = [generated] });

        var graph = Build(context, module, target);
        var compile = graph.Actions.Single(action => action.Type == ActionType.Compile);
        File.ReadAllText(compile.Inputs[0].Path).Should().Contain("Generated.cpp");
        compile.Dependencies.Should().Contain(action => action.Type == ActionType.Custom);
    }

    [Fact]
    public void Build_TargetsWithDifferentDefinitions_DoNotShareIntermediatesOrActionIds()
    {
        var context = Context();
        var module = Module(context, "A.cpp", "B.cpp");
        module.PrecompiledHeaderFile = "Pch.h";
        var secondTarget = new SecondTarget(context);
        secondTarget.GlobalDefinitions.Add("SECOND_TARGET=1");
        var first = Build(context, module, new FirstTarget(context), isolate: true);
        var second = Build(context, module, secondTarget, isolate: true);
        first.Actions.SelectMany(action => action.Outputs).Select(output => output.Path)
            .Intersect(second.Actions.SelectMany(action => action.Outputs).Select(output => output.Path))
            .Should().BeEmpty();
        first.Actions.Select(action => action.Id).Intersect(second.Actions.Select(action => action.Id)).Should().BeEmpty();
        first.Actions.SelectMany(action => action.Inputs).Where(input => input.Path.EndsWith(".rsp"))
            .Select(input => input.Path).Intersect(second.Actions.SelectMany(action => action.Inputs).Select(input => input.Path))
            .Should().BeEmpty();
    }

    [Fact]
    public void AdaptiveUnity_ExcludesModifiedStagedAndUntrackedFilesButNotFreshCheckoutTimestamps()
    {
        var context = Context();
        var module = Module(context, "CleanA.cpp", "CleanB.cpp", "Modified.cpp", "Staged.cpp");
        Git("init");
        Git("add", ".");
        Git("-c", "user.name=Tests", "-c", "user.email=tests@example.invalid", "commit", "-m", "sources");
        File.AppendAllText(Path.Combine(_root, "Source", "Modified.cpp"), "// modified");
        File.AppendAllText(Path.Combine(_root, "Source", "Staged.cpp"), "// staged");
        File.WriteAllText(Path.Combine(_root, "Source", "Untracked.cpp"), "// untracked");
        Git("add", "Source/Staged.cpp");
        var result = new UnityBuildGenerator().PrepareSources(module,
            Directory.GetFiles(Path.Combine(_root, "Source")), context, context.IntermediateDirectory, true);

        result.Should().HaveCount(4);
        result.Should().Contain(path => path.EndsWith("Modified.cpp"));
        result.Should().Contain(path => path.EndsWith("Staged.cpp"));
        result.Should().Contain(path => path.EndsWith("Untracked.cpp"));
        File.ReadAllText(result.Single(path => path.Contains(".Unity."))).Should().Contain("CleanA.cpp").And.Contain("CleanB.cpp").And.NotContain("Modified.cpp");
    }

    [Fact]
    public void AdaptiveUnity_EditedFileLeavesItsBatchWithoutMovingAnyOtherFile()
    {
        var context = Context();
        var names = Enumerable.Range(0, 40).Select(index => $"File{index:D2}.cpp").ToArray();
        var module = Module(context, names);
        Git("init");
        Git("add", ".");
        Git("-c", "user.name=Tests", "-c", "user.email=tests@example.invalid", "commit", "-m", "sources");
        var sources = Directory.GetFiles(Path.Combine(_root, "Source"));
        var generator = new UnityBuildGenerator(new UnityBuildOptions { MaxFilesPerUnity = 4 });
        var plan = generator.PlanBatches(module, sources);
        var edited = plan.First(batch => batch.Files.Count >= 3).Files[1];
        File.AppendAllText(edited, "// edited\n");

        var result = generator.PrepareSources(module, sources, context, context.IntermediateDirectory, adaptive: true);

        result.Should().Contain(edited);
        var unityFiles = result.Where(path => path.Contains(".Unity.")).ToDictionary(path => Path.GetFileName(path), ReadIncludes);
        foreach (var batch in plan)
        {
            var expected = batch.Files.Where(file => file != edited).ToList();
            if (expected.Count > 1)
            {
                unityFiles[batch.Name].Should().Equal(expected.Select(file => file.Replace('\\', '/')));
            }
        }

        unityFiles.Should().HaveCount(plan.Count(batch => batch.Files.Count(file => file != edited) > 1));
    }

    [Fact]
    public void PlanBatches_DependsOnTheSetOfSourcesNotTheirOrder()
    {
        var context = Context();
        var module = Module(context, Enumerable.Range(0, 30).Select(index => $"Dir{index % 3}/File{index:D2}.cpp").ToArray());
        var sources = Directory.GetFiles(Path.Combine(_root, "Source"), "*", SearchOption.AllDirectories);
        var generator = new UnityBuildGenerator(new UnityBuildOptions { MaxFilesPerUnity = 4 });

        var forward = generator.PlanBatches(module, sources);
        var reversed = generator.PlanBatches(module, sources.Reverse().ToList());

        reversed.Select(batch => (batch.Name, string.Join("|", batch.Files)))
            .Should().Equal(forward.Select(batch => (batch.Name, string.Join("|", batch.Files))));
        forward.SelectMany(batch => batch.Files).Should().BeEquivalentTo(sources);
        forward.Should().OnlyContain(batch => batch.Files.Count <= 4);
        forward.Select(batch => batch.Name).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void PlanBatches_AddingASource_RegroupsOnlyNearbyBatches()
    {
        var context = Context();
        var module = Module(context, Enumerable.Range(0, 200).Select(index => $"File{index:D3}.cpp").ToArray());
        var generator = new UnityBuildGenerator(new UnityBuildOptions { MaxFilesPerUnity = 4 });
        var before = generator.PlanBatches(module, Directory.GetFiles(Path.Combine(_root, "Source")));
        File.WriteAllText(Path.Combine(_root, "Source", "File010a.cpp"), "// new");

        var after = generator.PlanBatches(module, Directory.GetFiles(Path.Combine(_root, "Source")));

        var unchanged = after.Count(batch => before.Any(previous =>
            previous.Name == batch.Name && previous.Files.SequenceEqual(batch.Files)));
        unchanged.Should().BeGreaterThanOrEqualTo(after.Count - 6);
        after[^1].Files.Should().Equal(before[^1].Files);
    }

    [Fact]
    public void Build_UnityBatchWithClashingFileLocalNames_ReportsDiagnosticOnceUntilTheBatchChanges()
    {
        var context = Context();
        var module = Module(context, "A.cpp", "B.cpp");
        File.WriteAllText(Path.Combine(_root, "Source", "A.cpp"), "static int s_count = 0;\n");
        File.WriteAllText(Path.Combine(_root, "Source", "B.cpp"), "static int s_count = 1;\n");

        var first = Build(context, module, new FirstTarget(context));
        var second = Build(context, module, new FirstTarget(context));

        first.Diagnostics.Should().ContainSingle()
            .Which.Should().Match<GraphDiagnostic>(diagnostic =>
                diagnostic.Code == GraphDiagnostic.UnityFileLocalCollision &&
                diagnostic.File == Path.Combine(_root, "Source", "B.cpp") &&
                diagnostic.Line == 1);
        second.Diagnostics.Should().BeEmpty();
    }

    private static List<string> ReadIncludes(string unityFile) =>
        File.ReadAllLines(unityFile)
            .Where(line => line.StartsWith("#include \"", StringComparison.Ordinal))
            .Select(line => line["#include \"".Length..^1])
            .ToList();

    private void Git(params string[] arguments)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = _root, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        Task.WaitAll(stdout, stderr);
        process.ExitCode.Should().Be(0, stderr.Result);
    }

    private BuildContext Context(bool unity = true) => new()
    {
        Platform = TargetPlatform.Windows, Architecture = TargetArchitecture.X64, Configuration = BuildConfiguration.Development,
        ProjectRoot = _root, IntermediateDirectory = Path.Combine(_root, "Intermediate"), OutputDirectory = Path.Combine(_root, "Binaries"),
        UseUnityBuild = unity, ParallelJobs = 2
    };

    private TestModule Module(BuildContext context, params string[] sources)
    {
        foreach (var source in sources)
        {
            var path = Path.Combine(_root, "Source", source);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "// source");
        }
        return new TestModule(context) { SourceDirectory = "Source" };
    }

    private static ActionGraph Build(BuildContext context, ModuleRules module, TargetRules target, bool isolate = false)
    {
        target.UseAdaptiveUnityBuild = false;
        var toolchain = new Mock<IToolchain>();
        toolchain.SetupGet(value => value.CommandBuilder).Returns(new MsvcCommandBuilder());
        toolchain.SetupGet(value => value.CompilerPath).Returns("test-cl.exe");
        toolchain.SetupGet(value => value.LinkerPath).Returns("test-link.exe");
        toolchain.SetupGet(value => value.ObjectFileExtension).Returns(".obj");
        toolchain.SetupGet(value => value.ExecutableExtension).Returns(".exe");
        toolchain.SetupGet(value => value.Environment).Returns(new Dictionary<string, string>());
        return new ActionGraphBuilder(context, toolchain.Object, new Sha256DigestCalculator(), new UnityBuildGenerator(), isolate).Build(target, [module]);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            foreach (var path in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories)) File.SetAttributes(path, FileAttributes.Normal);
            Directory.Delete(_root, recursive: true);
        }
    }

    private sealed class TestModule(BuildContext context) : ModuleRules(context);
    private sealed class FirstTarget(BuildContext context) : TargetRules(context);
    private sealed class SecondTarget(BuildContext context) : TargetRules(context);
}
