using FluentAssertions;
using PlasmaBuild.CLI.Commands;
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Graph;
using PlasmaBuild.Core.Rules;

namespace PlasmaBuild.CLI.Tests;

public sealed class UnityCheckCommandTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"PlasmaUnityCheck-{Guid.NewGuid():N}");

    [Fact]
    public async Task ExecuteCheckAsync_ModuleWithUnityOff_ReportsClashesAndFails()
    {
        WriteFile("Checked.target.cs", """
            using PlasmaBuild.Core.Configuration;
            using PlasmaBuild.Core.Rules;
            public class CheckedTarget : TargetRules
            {
                public CheckedTarget(BuildContext context) : base(context)
                {
                    ExtraModules.Add("ClashingModule");
                    ExtraModules.Add("CleanModule");
                }
            }
            """);
        WriteFile("Source/Clashing/Clashing.module.cs", """
            using PlasmaBuild.Core.Configuration;
            using PlasmaBuild.Core.Rules;
            public class ClashingModule : ModuleRules
            {
                public ClashingModule(BuildContext context) : base(context)
                {
                    SourceDirectory = "Source/Clashing";
                    UseUnityBuild = false; // file-local names clash
                }
            }
            """);
        WriteFile("Source/Clean/Clean.module.cs", """
            using PlasmaBuild.Core.Configuration;
            using PlasmaBuild.Core.Rules;
            public class CleanModule : ModuleRules
            {
                public CleanModule(BuildContext context) : base(context) { SourceDirectory = "Source/Clean"; }
            }
            """);
        WriteFile("Source/Clashing/A.cpp", "namespace { int s_counter = 0; }\n");
        WriteFile("Source/Clashing/B.cpp", "static int s_counter = 1;\n");
        WriteFile("Source/Clean/A.cpp", "static int s_first = 0;\n");
        WriteFile("Source/Clean/B.cpp", "static int s_second = 1;\n");

        var exitCode = await UnityCommand.ExecuteCheckAsync(
            "Checked", "Windows", "Development", "x64", [], includeThirdParty: false, _root);

        exitCode.Should().Be(1);

        // Fixing the clash makes the check pass.
        WriteFile("Source/Clashing/B.cpp", "static int s_otherCounter = 1;\n");
        (await UnityCommand.ExecuteCheckAsync("Checked", "Windows", "Development", "x64", [], false, _root))
            .Should().Be(0);
    }

    [Fact]
    public void CheckModules_SelectsUnityAndUnityOffModules_AndThirdPartyOnlyOnRequest()
    {
        var context = new BuildContext
        {
            Platform = TargetPlatform.Windows,
            Architecture = TargetArchitecture.X64,
            Configuration = BuildConfiguration.Development,
            ProjectRoot = _root,
            IntermediateDirectory = Path.Combine(_root, "Intermediate"),
            OutputDirectory = Path.Combine(_root, "Binaries")
        };
        var target = new CheckTarget(context);
        var unity = new UnityModule(context) { SourceDirectory = "Source/Unity" };
        var off = new OffModule(context) { SourceDirectory = "Source/Off", UseUnityBuild = false };
        var vendor = new VendorModule(context) { SourceDirectory = "Source/Vendor", Type = ModuleType.ThirdParty };
        foreach (var directory in new[] { "Unity", "Off", "Vendor" })
        {
            WriteFile($"Source/{directory}/One.cpp", "#define LEVEL 1\n");
            WriteFile($"Source/{directory}/Two.cpp", "#define LEVEL 2\n");
        }

        var modules = new (ModuleRules, TargetRules)[] { (unity, target), (off, target), (vendor, target) };

        var defaults = UnityCommand.CheckModules(modules, context, [], includeThirdParty: false);
        var all = UnityCommand.CheckModules(modules, context, [], includeThirdParty: true);
        var named = UnityCommand.CheckModules(modules, context, ["VendorModule"], includeThirdParty: false);

        defaults.Select(result => result.ModuleName).Should().Equal("OffModule", "UnityModule");
        defaults.Should().OnlyContain(result => result.BatchCount == 1 && result.Diagnostics.Count == 1);
        defaults.Single(result => result.ModuleName == "OffModule").UnityEnabled.Should().BeFalse();
        defaults[0].Diagnostics[0].Code.Should().Be(GraphDiagnostic.UnityMacroRedefinition);
        all.Select(result => result.ModuleName).Should().Contain("VendorModule");
        named.Select(result => result.ModuleName).Should().Equal("VendorModule");
        UnityCommand.CheckModules(modules, context, ["vendor"], includeThirdParty: false)
            .Select(result => result.ModuleName).Should().Equal("VendorModule");
    }

    [Fact]
    public async Task ExecuteCheckAsync_ModuleNames_MayOmitTheSuffix_AndUnknownNamesFail()
    {
        WriteFile("Checked.target.cs", """
            using PlasmaBuild.Core.Configuration;
            using PlasmaBuild.Core.Rules;
            public class CheckedTarget : TargetRules
            {
                public CheckedTarget(BuildContext context) : base(context) { ExtraModules.Add("CleanModule"); }
            }
            """);
        WriteFile("Source/Clean/Clean.module.cs", """
            using PlasmaBuild.Core.Configuration;
            using PlasmaBuild.Core.Rules;
            public class CleanModule : ModuleRules
            {
                public CleanModule(BuildContext context) : base(context) { SourceDirectory = "Source/Clean"; }
            }
            """);
        WriteFile("Source/Clean/A.cpp", "static int s_first = 0;\n");
        WriteFile("Source/Clean/B.cpp", "static int s_second = 1;\n");

        (await UnityCommand.ExecuteCheckAsync("Checked", "Windows", "Development", "x64", ["Clean"], false, _root))
            .Should().Be(0);
        (await UnityCommand.ExecuteCheckAsync("Checked", "Windows", "Development", "x64", ["CleanModule"], false, _root))
            .Should().Be(0);
        (await UnityCommand.ExecuteCheckAsync("Checked", "Windows", "Development", "x64", ["Missing"], false, _root))
            .Should().Be(1, "a name that matches no module checks nothing, which must not pass as clean");
    }

    private void WriteFile(string relativePath, string content)
    {
        var path = Path.Combine(_root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private sealed class CheckTarget(BuildContext context) : TargetRules(context);

    private sealed class UnityModule(BuildContext context) : ModuleRules(context);

    private sealed class OffModule(BuildContext context) : ModuleRules(context);

    private sealed class VendorModule(BuildContext context) : ModuleRules(context);
}
