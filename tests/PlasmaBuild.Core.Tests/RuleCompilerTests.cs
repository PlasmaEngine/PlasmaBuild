using PlasmaBuild.Core.Rules;

namespace PlasmaBuild.Core.Tests;

public class RuleCompilerTests
{
    [Fact]
    public async Task CompileRulesAsync_CacheHit_DoesNotInitializeMetadataReferences()
    {
        var projectRoot = Path.Combine(Path.GetTempPath(), $"PlasmaBuildRuleCompilerTests-{Guid.NewGuid():N}");
        var cacheDir = Path.Combine(projectRoot, "RuleCache");
        Directory.CreateDirectory(projectRoot);

        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(projectRoot, "Cache.module.cs"),
                "using PlasmaBuild.Core.Configuration;\nusing PlasmaBuild.Core.Rules;\npublic class CacheModule : ModuleRules { public CacheModule(BuildContext context) : base(context) { } }\n");

            var cacheMissCompiler = new RuleCompiler(cacheDir);
            await cacheMissCompiler.CompileRulesAsync(projectRoot);
            cacheMissCompiler.MetadataReferencesInitialized.Should().BeTrue();

            var cacheHitCompiler = new RuleCompiler(cacheDir);
            await cacheHitCompiler.CompileRulesAsync(projectRoot);
            cacheHitCompiler.MetadataReferencesInitialized.Should().BeFalse();
        }
        finally
        {
            Directory.Delete(projectRoot, recursive: true);
        }
    }

    [Fact]
    public async Task ComputeCacheKey_InvalidatesRulesWhenCoreRuntimeChanges()
    {
        var projectRoot = Path.Combine(Path.GetTempPath(), $"PlasmaBuildRuleCompilerTests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(projectRoot);

        try
        {
            var ruleFile = Path.Combine(projectRoot, "Cache.module.cs");
            await File.WriteAllTextAsync(ruleFile, "public sealed class CacheRule { }\n");

            var initial = RuleCompiler.ComputeCacheKey([ruleFile], "PlasmaBuild.Core|build-a");
            var unchanged = RuleCompiler.ComputeCacheKey([ruleFile], "PlasmaBuild.Core|build-a");
            var upgraded = RuleCompiler.ComputeCacheKey([ruleFile], "PlasmaBuild.Core|build-b");

            unchanged.Should().Be(initial);
            upgraded.Should().NotBe(initial);
        }
        finally
        {
            Directory.Delete(projectRoot, recursive: true);
        }
    }

    [Fact]
    public async Task CompileRulesAsync_CompilesPbCsHelperFiles()
    {
        var projectRoot = Path.Combine(Path.GetTempPath(), $"PlasmaBuildRuleCompilerTests-{Guid.NewGuid():N}");
        var cacheDir = Path.Combine(projectRoot, "RuleCache");
        Directory.CreateDirectory(projectRoot);

        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(projectRoot, "Helper.pb.cs"),
                "public static class TestRuleHelper { public const string ModuleName = \"CompiledFromHelper\"; }\n");

            await File.WriteAllTextAsync(
                Path.Combine(projectRoot, "CompiledFromHelper.module.cs"),
                "using PlasmaBuild.Core.Configuration;\nusing PlasmaBuild.Core.Rules;\npublic class CompiledFromHelperModule : ModuleRules { public CompiledFromHelperModule(BuildContext context) : base(context) { SourceDirectory = TestRuleHelper.ModuleName; } }\n");

            var compiler = new RuleCompiler(cacheDir);
            var rules = await compiler.CompileRulesAsync(projectRoot);

            rules.HelperFiles.Should().ContainSingle(file => file.EndsWith("Helper.pb.cs", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            Directory.Delete(projectRoot, recursive: true);
        }
    }

    [Fact]
    public async Task CompileRulesAsync_RecompilesChangedModuleAndTargetRules()
    {
        var projectRoot = Path.Combine(Path.GetTempPath(), $"PlasmaBuildRuleCompilerTests-{Guid.NewGuid():N}");
        var cacheDir = Path.Combine(projectRoot, "RuleCache");
        Directory.CreateDirectory(projectRoot);

        try
        {
            var moduleFile = Path.Combine(projectRoot, "Child.module.cs");
            var targetFile = Path.Combine(projectRoot, "Child.target.cs");
            await WriteRulesAsync("OLD_MODULE", "OLD_TARGET");

            var context = new BuildContext
            {
                Platform = TargetPlatform.Windows,
                Architecture = TargetArchitecture.X64,
                Configuration = BuildConfiguration.Development,
                ProjectRoot = projectRoot,
                IntermediateDirectory = Path.Combine(projectRoot, "Intermediate"),
                OutputDirectory = Path.Combine(projectRoot, "Binaries")
            };
            var compiler = new RuleCompiler(cacheDir);

            var initial = await compiler.CompileRulesAsync(projectRoot);
            initial.CreateModuleRules(context).Single().PublicDefinitions.Should().Contain("OLD_MODULE");
            initial.CreateTargetRules(context).Single().GlobalDefinitions.Should().Contain("OLD_TARGET");

            await WriteRulesAsync("NEW_MODULE", "NEW_TARGET");

            var updated = await compiler.CompileRulesAsync(projectRoot);
            updated.CreateModuleRules(context).Single().PublicDefinitions.Should().Contain("NEW_MODULE");
            updated.CreateTargetRules(context).Single().GlobalDefinitions.Should().Contain("NEW_TARGET");

            async Task WriteRulesAsync(string moduleDefinition, string targetDefinition)
            {
                await File.WriteAllTextAsync(moduleFile,
                    $$"""
                    using PlasmaBuild.Core.Configuration;
                    using PlasmaBuild.Core.Rules;
                    public class ChildModule : ModuleRules
                    {
                        public ChildModule(BuildContext context) : base(context)
                        {
                            PublicDefinitions.Add("{{moduleDefinition}}");
                        }
                    }
                    """);
                await File.WriteAllTextAsync(targetFile,
                    $$"""
                    using PlasmaBuild.Core.Configuration;
                    using PlasmaBuild.Core.Rules;
                    public class ChildTarget : TargetRules
                    {
                        public ChildTarget(BuildContext context) : base(context)
                        {
                            GlobalDefinitions.Add("{{targetDefinition}}");
                            ExtraModules.Add("ChildModule");
                        }
                    }
                    """);
            }
        }
        finally
        {
            Directory.Delete(projectRoot, recursive: true);
        }
    }

    [Fact]
    public async Task CreateModuleRules_ReportsRuleFileAndOriginalConstructorFailure()
    {
        var projectRoot = Path.Combine(Path.GetTempPath(), $"PlasmaBuildRuleCompilerTests-{Guid.NewGuid():N}");
        var cacheDir = Path.Combine(projectRoot, "RuleCache");
        Directory.CreateDirectory(projectRoot);

        try
        {
            var ruleFile = Path.Combine(projectRoot, "Broken.module.cs");
            await File.WriteAllTextAsync(
                ruleFile,
                """
                using PlasmaBuild.Core.Configuration;
                using PlasmaBuild.Core.Rules;
                public class BrokenModule : ModuleRules
                {
                    public BrokenModule(BuildContext context) : base(context)
                    {
                        throw new System.InvalidOperationException("Required SDK [PLASMA_SDK] was not found.");
                    }
                }
                """);

            var context = new BuildContext
            {
                Platform = TargetPlatform.Windows,
                Architecture = TargetArchitecture.X64,
                Configuration = BuildConfiguration.Development,
                ProjectRoot = projectRoot,
                IntermediateDirectory = Path.Combine(projectRoot, "Intermediate"),
                OutputDirectory = Path.Combine(projectRoot, "Binaries")
            };
            var rules = await new RuleCompiler(cacheDir).CompileRulesAsync(projectRoot);

            var action = () => rules.CreateModuleRules(context);

            var exception = action.Should().Throw<RuleInstantiationException>().Which;
            exception.RuleKind.Should().Be("module");
            exception.RuleTypeName.Should().Be("BrokenModule");
            exception.RuleFilePath.Should().Be(ruleFile);
            exception.Message.Should().Contain("Required SDK [PLASMA_SDK] was not found.");
            exception.InnerException.Should().BeOfType<InvalidOperationException>();
        }
        finally
        {
            Directory.Delete(projectRoot, recursive: true);
        }
    }

    [Fact]
    public async Task CompileRulesAsync_CacheHit_ReadsTypeMapInsteadOfParsingRuleFiles()
    {
        var projectRoot = Path.Combine(Path.GetTempPath(), $"PlasmaBuildRuleCompilerTests-{Guid.NewGuid():N}");
        var cacheDir = Path.Combine(projectRoot, "RuleCache");
        Directory.CreateDirectory(projectRoot);

        try
        {
            var ruleFile = Path.Combine(projectRoot, "Mapped.module.cs");
            await File.WriteAllTextAsync(ruleFile, ModuleSource("MappedModule", "Game.Rules"));

            var cacheMissCompiler = new RuleCompiler(cacheDir);
            await cacheMissCompiler.CompileRulesAsync(projectRoot);
            cacheMissCompiler.ParsedRuleFilesForTypeMap.Should().BeTrue();

            var cacheHitCompiler = new RuleCompiler(cacheDir);
            var rules = await cacheHitCompiler.CompileRulesAsync(projectRoot);

            cacheHitCompiler.ParsedRuleFilesForTypeMap.Should().BeFalse();
            rules.CreateModuleRules(CreateContext(projectRoot)).Single().RuleFilePath.Should().Be(ruleFile);
        }
        finally
        {
            Directory.Delete(projectRoot, recursive: true);
        }
    }

    [Fact]
    public async Task CompileRulesAsync_ReportsErrorsAsPathLineColumnLikeCompilers()
    {
        var projectRoot = Path.Combine(Path.GetTempPath(), $"PlasmaBuildRuleCompilerTests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(projectRoot);

        try
        {
            var ruleFile = Path.Combine(projectRoot, "Broken.module.cs");
            await File.WriteAllTextAsync(
                ruleFile,
                "using PlasmaBuild.Core.Configuration;\nusing PlasmaBuild.Core.Rules;\npublic class BrokenModule : ModuleRules\n{\n    public BrokenModule(BuildContext context) : base(context) { MissingApi(); }\n}\n");

            var action = () => new RuleCompiler(Path.Combine(projectRoot, "RuleCache")).CompileRulesAsync(projectRoot);

            (await action.Should().ThrowAsync<RuleCompilationException>()).Which.Message.Should().Contain(
                $"{ruleFile}(5,65): error CS0103: The name 'MissingApi' does not exist in the current context");
        }
        finally
        {
            Directory.Delete(projectRoot, recursive: true);
        }
    }

    [Fact]
    public async Task CompileRulesAsync_CacheHitWithoutTypeMap_ParsesAndStoresTheMap()
    {
        var projectRoot = Path.Combine(Path.GetTempPath(), $"PlasmaBuildRuleCompilerTests-{Guid.NewGuid():N}");
        var cacheDir = Path.Combine(projectRoot, "RuleCache");
        Directory.CreateDirectory(projectRoot);

        try
        {
            var ruleFile = Path.Combine(projectRoot, "Cache.module.cs");
            await File.WriteAllTextAsync(ruleFile, ModuleSource("CacheModule"));
            await new RuleCompiler(cacheDir).CompileRulesAsync(projectRoot);
            var typeMap = Directory.GetFiles(cacheDir, "*.types").Single();
            File.Delete(typeMap);

            var compiler = new RuleCompiler(cacheDir);
            var rules = await compiler.CompileRulesAsync(projectRoot);

            compiler.MetadataReferencesInitialized.Should().BeFalse();
            compiler.ParsedRuleFilesForTypeMap.Should().BeTrue();
            File.Exists(typeMap).Should().BeTrue();
            rules.CreateModuleRules(CreateContext(projectRoot)).Single().RuleFilePath.Should().Be(ruleFile);
        }
        finally
        {
            Directory.Delete(projectRoot, recursive: true);
        }
    }

    [Fact]
    public async Task CompileRulesAsync_WritesCacheWithoutTemporaryFilesAndPrunesOldEntries()
    {
        var projectRoot = Path.Combine(Path.GetTempPath(), $"PlasmaBuildRuleCompilerTests-{Guid.NewGuid():N}");
        var cacheDir = Path.Combine(projectRoot, "RuleCache");
        Directory.CreateDirectory(cacheDir);

        try
        {
            await File.WriteAllTextAsync(Path.Combine(projectRoot, "Cache.module.cs"), ModuleSource("CacheModule"));
            var staleEntries = Enumerable.Range(0, RuleCacheStore.MaxEntries + 4)
                .Select(index => Path.Combine(cacheDir, $"OLD{index:D13}.dll"))
                .ToList();
            for (var index = 0; index < staleEntries.Count; index++)
            {
                await File.WriteAllTextAsync(staleEntries[index], "stale");
                File.SetLastWriteTimeUtc(staleEntries[index], DateTime.UtcNow.AddDays(-30 + index));
            }

            var leftOverTemporary = Path.Combine(cacheDir, "OLD.dll.abc.tmp");
            await File.WriteAllTextAsync(leftOverTemporary, "partial");
            File.SetLastWriteTimeUtc(leftOverTemporary, DateTime.UtcNow.AddDays(-1));

            await new RuleCompiler(cacheDir).CompileRulesAsync(projectRoot);

            var assemblies = Directory.GetFiles(cacheDir, "*.dll");
            assemblies.Should().HaveCount(RuleCacheStore.MaxEntries);
            assemblies.Should().Contain(staleEntries[^1], "the most recently used entries are kept");
            assemblies.Should().NotContain(staleEntries[0]);
            Directory.GetFiles(cacheDir, "*.tmp").Should().BeEmpty();
        }
        finally
        {
            Directory.Delete(projectRoot, recursive: true);
        }
    }

    [Fact]
    public async Task CompileRulesAsync_SkipsRuleFilesMatchedByIgnoreFile()
    {
        var projectRoot = Path.Combine(Path.GetTempPath(), $"PlasmaBuildRuleCompilerTests-{Guid.NewGuid():N}");
        var cacheDir = Path.Combine(projectRoot, "Intermediate", "RuleCache");
        Directory.CreateDirectory(Path.Combine(projectRoot, "Templates"));

        try
        {
            await File.WriteAllTextAsync(Path.Combine(projectRoot, "Kept.module.cs"), ModuleSource("KeptModule"));
            await File.WriteAllTextAsync(Path.Combine(projectRoot, "Templates", "Broken.pb.cs"), "this does not compile");
            await File.WriteAllLinesAsync(Path.Combine(projectRoot, RuleFileSearch.IgnoreFileName), ["Templates/"]);

            var rules = await new RuleCompiler(cacheDir).CompileRulesAsync(projectRoot);

            rules.HelperFiles.Should().BeEmpty();
            rules.CreateModuleRules(CreateContext(projectRoot)).Should().ContainSingle(module => module.Name == "KeptModule");
        }
        finally
        {
            Directory.Delete(projectRoot, recursive: true);
        }
    }

    private static string ModuleSource(string className, string? namespaceName = null)
    {
        var declaration =
            $"public class {className} : ModuleRules {{ public {className}(BuildContext context) : base(context) {{ }} }}";
        return string.Join(
            Environment.NewLine,
            "using PlasmaBuild.Core.Configuration;",
            "using PlasmaBuild.Core.Rules;",
            namespaceName == null ? declaration : $"namespace {namespaceName} {{ {declaration} }}");
    }

    private static BuildContext CreateContext(string projectRoot) => new()
    {
        Platform = TargetPlatform.Windows,
        Architecture = TargetArchitecture.X64,
        Configuration = BuildConfiguration.Development,
        ProjectRoot = projectRoot,
        IntermediateDirectory = Path.Combine(projectRoot, "Intermediate"),
        OutputDirectory = Path.Combine(projectRoot, "Binaries")
    };
}
