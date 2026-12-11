// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Rules;

namespace PlasmaBuild.Core.Tests;

public class RuleFileSearchTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"PlasmaBuildRuleSearch-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void GetFiles_SkipsTopLevelOutputFolder()
    {
        var kept = CreateFile("Code/A/A.module.cs");
        CreateFile("Output/Release/A.module.cs");
        var nestedOutput = CreateFile("Code/Output/B.module.cs");

        var found = RuleFileSearch.GetFiles(_root, "*.module.cs");

        found.Should().BeEquivalentTo([kept, nestedOutput]);
    }

    [Fact]
    public void FindRuleFiles_ClassifiesEveryRuleKindInOneWalk()
    {
        var module = CreateFile("Code/Core/Core.module.cs");
        var target = CreateFile("Code/Targets/Game.target.cs");
        var workspace = CreateFile("Game.workspace.cs");
        var helper = CreateFile("Code/BuildSystem/Helpers.pb.cs");
        CreateFile("Code/Core/Other.cs");

        var found = RuleFileSearch.FindRuleFiles(_root);

        found.ModuleFiles.Should().Equal(module);
        found.TargetFiles.Should().Equal(target);
        found.WorkspaceFiles.Should().Equal(workspace);
        found.HelperFiles.Should().Equal(helper);
        found.AllFiles.Should().Equal(module, target, workspace, helper);
    }

    [Theory]
    [InlineData("Intermediate")]
    [InlineData("Binaries")]
    [InlineData(".git")]
    [InlineData(".vs")]
    [InlineData("node_modules")]
    public void FindRuleFiles_SkipsBuildOutputFoldersAtAnyDepth(string folder)
    {
        var kept = CreateFile("Code/A/A.module.cs");
        CreateFile($"{folder}/Stale.module.cs");
        CreateFile($"Code/Plugin/{folder}/Nested.module.cs");

        RuleFileSearch.FindRuleFiles(_root).ModuleFiles.Should().Equal(kept);
    }

    [Fact]
    public void FindRuleFiles_ListsFilesBreadthFirst()
    {
        var deep = CreateFile("A/B/Deep.target.cs");
        var top = CreateFile("Top.target.cs");
        var middle = CreateFile("A/Middle.target.cs");

        RuleFileSearch.FindRuleFiles(_root).TargetFiles.Should().Equal(top, middle, deep);
    }

    [Fact]
    public void FindRuleFiles_RootIgnoreFileSkipsFoldersAndFiles()
    {
        var kept = CreateFile("Code/Core/Core.module.cs");
        CreateFile("Data/Templates/Template.pb.cs");
        CreateFile("Code/Samples/Sample.module.cs");
        CreateFile("Code/Core/Experimental.module.cs");
        CreateFile("Docs/Docs.module.cs");
        WriteIgnoreFile("", "# templates are copied into new projects", "Data/", "/Code/Samples/", "Experimental.*", "Docs");

        var found = RuleFileSearch.FindRuleFiles(_root);

        found.AllFiles.Should().Equal(kept);
    }

    [Fact]
    public void FindRuleFiles_NestedIgnoreFileAppliesBelowItsFolderOnly()
    {
        var outside = CreateFile("Tests/Unit.module.cs");
        CreateFile("Code/Tests/Unit.module.cs");
        var otherCode = CreateFile("Code/Core/Core.module.cs");
        WriteIgnoreFile("Code", "Tests/");

        RuleFileSearch.FindRuleFiles(_root).ModuleFiles.Should().BeEquivalentTo([outside, otherCode]);
    }

    [Fact]
    public void FindRuleFiles_NegationReincludesFilesAndDefaultFolders()
    {
        var staged = CreateFile("Binaries/Staged.module.cs");
        var reincluded = CreateFile("Code/Keep.module.cs");
        CreateFile("Code/Drop.module.cs");
        WriteIgnoreFile("", "!Binaries/", "Code/*.module.cs", "!Code/Keep.module.cs");

        RuleFileSearch.FindRuleFiles(_root).ModuleFiles.Should().BeEquivalentTo([staged, reincluded]);
    }

    [Fact]
    public void FindRuleFiles_FilesInsideIgnoredFolderCannotBeReincluded()
    {
        CreateFile("Vendor/Lib/Lib.module.cs");
        WriteIgnoreFile("", "Vendor/", "!Vendor/Lib/Lib.module.cs");

        RuleFileSearch.FindRuleFiles(_root).ModuleFiles.Should().BeEmpty();
    }

    [Fact]
    public void GetFiles_HonoursIgnoreFiles()
    {
        CreateFile("Old/Game.target.cs");
        var current = CreateFile("Code/Game.target.cs");
        WriteIgnoreFile("", "Old/");

        RuleFileSearch.GetFiles(_root, "Game.target.cs").Should().Equal(current);
    }

    [Theory]
    [InlineData("Intermediate/Rules/A.module.cs", true)]
    [InlineData("Code/Binaries/A.module.cs", true)]
    [InlineData("Output/A.module.cs", true)]
    [InlineData("Code/Output/A.module.cs", false)]
    [InlineData("Code/A.module.cs", false)]
    [InlineData("A.module.cs", false)]
    public void IsExcluded_CoversRootOutputAndDefaultFolders(string relativePath, bool excluded)
    {
        RuleFileSearch.IsExcluded(_root, Path.Combine(_root, relativePath)).Should().Be(excluded);
    }

    [Theory]
    [InlineData("*.pb.cs", "Data/Tools/Template.pb.cs", false, true)]
    [InlineData("/Data", "Data", true, true)]
    [InlineData("/Data", "Code/Data", true, false)]
    [InlineData("Data/", "Code/Data", true, true)]
    [InlineData("Data/", "Code/Data", false, false)]
    [InlineData("Code/**/Tests", "Code/Tests", true, true)]
    [InlineData("Code/**/Tests", "Code/A/B/Tests", true, true)]
    [InlineData("Code/**/Tests", "Other/Code/Tests", true, false)]
    [InlineData("**/Generated", "A/B/Generated", true, true)]
    [InlineData("Vendor/**", "Vendor/A/B.module.cs", false, true)]
    [InlineData("Vendor/**", "Vendor", true, false)]
    [InlineData("Module?.module.cs", "X/Module1.module.cs", false, true)]
    [InlineData("Module[0-9].module.cs", "Module7.module.cs", false, true)]
    [InlineData("Module[!0-9].module.cs", "Module7.module.cs", false, false)]
    [InlineData("Code\\Samples", "Code/Samples", true, true)]
    public void IgnorePattern_MatchesGitignoreSyntax(string pattern, string path, bool isDirectory, bool matches)
    {
        var parsed = RuleIgnorePattern.Parse(pattern, _root);

        parsed.Should().NotBeNull();
        parsed!.Matches(path, isDirectory).Should().Be(matches);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("# comment")]
    [InlineData("/")]
    public void IgnorePattern_SkipsBlankLinesAndComments(string line)
    {
        RuleIgnorePattern.Parse(line, _root).Should().BeNull();
    }

    [Fact]
    public void IgnorePattern_EscapedHashIsALiteralName()
    {
        var parsed = RuleIgnorePattern.Parse("\\#Draft", _root);

        parsed!.Matches("#Draft", isDirectory: true).Should().BeTrue();
        parsed.Negated.Should().BeFalse();
    }

    [Fact]
    public void PlasmaBuildSources_AreNotNamedLikeRuleFiles()
    {
        // Engines keep a copy of PlasmaBuild's source in their tree (Utilities/PlasmaBuild), where the rule search
        // would compile a source file named like a rule file. Windows and macOS match the suffixes in any case.
        // Only the .NET projects are checked: C++ projects under src (the Workbench) have real rule files.
        var sources = FindRepositoryDirectory("src");
        if (sources == null) return;

        string[] ruleSuffixes = [".module.cs", ".target.cs", ".workspace.cs", ".pb.cs"];
        var ruleNamed = Directory.EnumerateDirectories(sources)
            .Where(project => Directory.EnumerateFiles(project, "*.csproj").Any())
            .SelectMany(project => Directory.EnumerateFiles(project, "*.cs", SearchOption.AllDirectories))
            .Select(file => Path.GetRelativePath(sources, file))
            .Where(relative => !relative.Split(Path.DirectorySeparatorChar).Any(segment => segment is "bin" or "obj"))
            .Where(relative => ruleSuffixes.Any(suffix => relative.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)));

        ruleNamed.Should().BeEmpty();
    }

    private static string? FindRepositoryDirectory(string name)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "PlasmaBuild.sln")))
            {
                return Path.Combine(directory.FullName, name);
            }
        }

        return null;
    }

    private string CreateFile(string relativePath)
    {
        var path = Path.Combine(_root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "");
        return path;
    }

    private void WriteIgnoreFile(string relativeDirectory, params string[] lines)
    {
        var directory = Path.Combine(_root, relativeDirectory);
        Directory.CreateDirectory(directory);
        File.WriteAllLines(Path.Combine(directory, RuleFileSearch.IgnoreFileName), lines);
    }
}
