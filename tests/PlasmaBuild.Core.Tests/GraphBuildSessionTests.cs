// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Collections.Concurrent;
using System.Security.Cryptography;
using PlasmaBuild.Core.Toolchains;

namespace PlasmaBuild.Core.Tests;

/// <summary>
/// Graph construction speed: one file snapshot per build, sources hashed once, modules built in parallel.
/// </summary>
public sealed class GraphBuildSessionTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"PlasmaBuildSessionTests-{Guid.NewGuid():N}");

    [Fact]
    public void SharedSession_HashesFilesSharedByTargetsOnce()
    {
        var context = CreateContext();
        var shared = WriteFile("Source/Shared/Shared.h", "#pragma once\n");
        var firstTarget = new FirstTarget(context);
        var firstModule = PrepareModule(context, firstTarget, new FirstModule(context), shared);
        var secondTarget = new SecondTarget(context);
        var secondModule = PrepareModule(context, secondTarget, new SecondModule(context), shared);

        var calculator = new CountingDigestCalculator();
        var session = new GraphBuildSession(calculator, maxParallelism: 2);
        CreateBuilder(context, calculator, session).Build(firstTarget, [firstModule]);
        CreateBuilder(context, calculator, session).Build(secondTarget, [secondModule]);

        var separateCalculator = new CountingDigestCalculator();
        CreateBuilder(context, separateCalculator, session: null).Build(firstTarget, [firstModule]);
        CreateBuilder(context, separateCalculator, session: null).Build(secondTarget, [secondModule]);

        calculator.CountFor(shared).Should().Be(1);
        separateCalculator.CountFor(shared).Should().Be(2);
    }

    [Fact]
    public void ComputeDigest_DoesNotHashCompileSourcesOrResponseFilesAgain()
    {
        var context = CreateContext();
        var target = new FirstTarget(context);
        var module = PrepareModule(context, target, new FirstModule(context));
        var calculator = new CountingDigestCalculator();

        var graph = CreateBuilder(context, calculator, session: null).Build(target, [module]);
        var compile = graph.Actions.Single(action => action.Type == ActionType.Compile);
        var source = compile.Inputs[0].Path;
        var responseFile = compile.Inputs.Single(input => input.Path.EndsWith(".rsp", StringComparison.Ordinal)).Path;
        var before = (calculator.CountFor(source), calculator.CountFor(responseFile));

        foreach (var action in graph.GetTopologicalOrder())
        {
            action.ComputeDigest(calculator);
        }

        (calculator.CountFor(source), calculator.CountFor(responseFile)).Should().Be(before);
        before.Should().Be((1, 1));
    }

    [Fact]
    public void Build_ModulesBuiltInParallel_HaveStableModuleQualifiedActionIds()
    {
        var context = CreateContext();
        var target = new FirstTarget(context);
        var modules = new ModuleRules[]
        {
            new FirstModule(context), new SecondModule(context), new ThirdModule(context), new FourthModule(context)
        };
        foreach (var module in modules)
        {
            module.SourceDirectory = $"Source/{module.Name}";
            module.UseUnityBuild = false;
            for (var file = 0; file < 4; file++)
            {
                WriteFile($"Source/{module.Name}/File{file}.cpp", $"int {module.Name}{file}() {{ return {file}; }}\n");
            }
        }

        var first = CreateBuilder(context, new CountingDigestCalculator(), session: null).Build(target, modules);
        var second = CreateBuilder(context, new CountingDigestCalculator(), session: null).Build(target, modules);

        Describe(second).Should().Equal(Describe(first));
        first.Actions.Where(action => action.Type == ActionType.Compile)
            .Should().OnlyContain(action => action.Id.Contains(action.ModuleName + ":", StringComparison.Ordinal));
        first.Actions.Select(action => action.Id).Should().OnlyHaveUniqueItems();
        var link = first.Actions.Single(action => action.Type == ActionType.Link);
        link.Dependencies.Should().HaveCount(16);
        var linkArguments = File.ReadAllText(
            link.Inputs.Single(input => input.Path.EndsWith(".link.rsp", StringComparison.Ordinal)).Path);
        linkArguments.IndexOf("FirstModule", StringComparison.Ordinal).Should()
            .BeLessThan(linkArguments.IndexOf("FourthModule", StringComparison.Ordinal));
    }

    private static List<string> Describe(ActionGraph graph) =>
        graph.Actions.Select(action => $"{action.Id}|{action.Description}|{action.CommandLine}")
            .Order(StringComparer.Ordinal)
            .ToList();

    /// <summary>
    /// Writes the module's source and reports <paramref name="includes"/> as a compiler would have after the
    /// previous build.
    /// </summary>
    private ModuleRules PrepareModule(BuildContext context, TargetRules target, ModuleRules module, params string[] includes)
    {
        var source = WriteFile($"Source/{module.Name}/{module.Name}.cpp", $"int {module.Name}() {{ return 0; }}\n");
        module.SourceDirectory = $"Source/{module.Name}";
        module.UseUnityBuild = false;

        var bootstrap = CreateBuilder(context, new CountingDigestCalculator(), session: null).Build(target, [module]);
        var compile = bootstrap.Actions.Single(action => action.Type == ActionType.Compile);
        File.WriteAllText($"{compile.Outputs.Single().Path}.deps.json", System.Text.Json.JsonSerializer.Serialize(new
        {
            Version = "1.2",
            Data = new { Source = source, Includes = includes }
        }));
        return module;
    }

    private string WriteFile(string relativePath, string content)
    {
        var path = Path.Combine(_root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private BuildContext CreateContext() => new()
    {
        Platform = TargetPlatform.Windows,
        Architecture = TargetArchitecture.X64,
        Configuration = BuildConfiguration.Development,
        ProjectRoot = _root,
        IntermediateDirectory = Path.Combine(_root, "Intermediate"),
        OutputDirectory = Path.Combine(_root, "Binaries"),
        UseUnityBuild = false,
        ParallelJobs = 4
    };

    private static ActionGraphBuilder CreateBuilder(BuildContext context, IDigestCalculator calculator, GraphBuildSession? session)
    {
        var toolchain = new Mock<IToolchain>();
        toolchain.SetupGet(value => value.CommandBuilder).Returns(new MsvcCommandBuilder());
        toolchain.SetupGet(value => value.CompilerPath).Returns("test-cl.exe");
        toolchain.SetupGet(value => value.LinkerPath).Returns("test-link.exe");
        toolchain.SetupGet(value => value.ObjectFileExtension).Returns(".obj");
        toolchain.SetupGet(value => value.ExecutableExtension).Returns(".exe");
        toolchain.SetupGet(value => value.Environment).Returns(new Dictionary<string, string>());
        return new ActionGraphBuilder(context, toolchain.Object, calculator, isolateTargetIntermediates: true) { Session = session };
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private sealed class FirstModule(BuildContext context) : ModuleRules(context);

    private sealed class SecondModule(BuildContext context) : ModuleRules(context);

    private sealed class ThirdModule(BuildContext context) : ModuleRules(context);

    private sealed class FourthModule(BuildContext context) : ModuleRules(context);

    private sealed class FirstTarget(BuildContext context) : TargetRules(context);

    private sealed class SecondTarget(BuildContext context) : TargetRules(context);

    private sealed class CountingDigestCalculator : IDigestCalculator
    {
        private readonly ConcurrentDictionary<string, int> _counts = new(StringComparer.OrdinalIgnoreCase);

        public string AlgorithmName => "SHA256";

        public int CountFor(string path) => _counts.GetValueOrDefault(Path.GetFullPath(path));

        public Task<ContentDigest> ComputeFileDigestAsync(string filePath, CancellationToken ct = default)
        {
            using var stream = File.OpenRead(filePath);
            return Task.FromResult(ComputeDigest(stream));
        }

        public ContentDigest ComputeDigest(ReadOnlySpan<byte> content) =>
            new(Convert.ToHexString(SHA256.HashData(content)), content.Length);

        public ContentDigest ComputeDigest(Stream stream)
        {
            if (stream is FileStream file)
            {
                _counts.AddOrUpdate(Path.GetFullPath(file.Name), 1, (_, count) => count + 1);
            }

            return new ContentDigest(Convert.ToHexString(SHA256.HashData(stream)), stream.Length);
        }

        public ContentDigest ComputeDigest(string content) => ComputeDigest(System.Text.Encoding.UTF8.GetBytes(content));
    }
}
