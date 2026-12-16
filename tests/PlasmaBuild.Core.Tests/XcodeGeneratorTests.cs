// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Xml.Linq;

namespace PlasmaBuild.Core.Tests;

public sealed class XcodeGeneratorTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"PlasmaBuildXcode-{Guid.NewGuid():N}");

    public XcodeGeneratorTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Source", "Game"));
        File.WriteAllText(Path.Combine(_root, "Source", "Game", "Main.cpp"), "int main() { return 0; }\n");
        File.WriteAllText(Path.Combine(_root, "Source", "Game", "Game.h"), "#pragma once\n");
    }

    [Fact]
    public async Task GenerateAsync_WritesWorkspaceAtTheRootThatOpensTheProject()
    {
        var workspace = await GenerateAsync([CreateExecutableTarget("Game")]);

        workspace.Should().Be(Path.Combine(_root, "Game.xcworkspace"));
        File.ReadAllText(Path.Combine(workspace, "contents.xcworkspacedata"))
            .Should().Contain("location = \"group:Intermediate/ProjectFiles/Xcode/Game.xcodeproj\"");
        File.ReadAllText(Path.Combine(workspace, "xcshareddata", "WorkspaceSettings.xcsettings"))
            .Should().Contain("<key>IDEWorkspaceSharedSettings_AutocreateContextsIfNeeded</key>");
        File.ReadAllText(Path.Combine(ProjectPath, "project.xcworkspace", "contents.xcworkspacedata"))
            .Should().Contain("location = \"self:\"");
    }

    [Fact]
    public async Task GenerateAsync_ProjectHasAnExternalBuildTargetPerTargetAndAnIndexTargetPerModule()
    {
        await GenerateAsync([CreateExecutableTarget("Game"), CreateLibraryTarget("Tools")]);

        var project = ReadProject();
        project.Should().StartWith("// !$*UTF8*$!");
        CountOccurrences(project, "isa = PBXLegacyTarget;").Should().Be(2);
        project.Should().Contain("buildToolPath = /bin/sh;")
            .And.Contain("plasmabuild-xcode.sh")
            .And.Contain("'Game'");
        CountOccurrences(project, "isa = PBXNativeTarget;").Should().Be(1);
        project.Should().Contain("name = \"Game (Index)\";")
            .And.Contain("productType = \"com.apple.product-type.library.static\";")
            .And.Contain("/* Main.cpp in Sources */")
            .And.Contain("path = ../../../Source/Game/Game.h;");
        foreach (var configuration in XcodeGenerator.Configurations)
        {
            project.Should().Contain($"name = {configuration};");
        }
    }

    [Fact]
    public async Task GenerateAsync_IndexTargetUsesTheSettingsOfEachConfiguration()
    {
        var development = new XcodeIndexSettings { CppStandard = "c++20", CStandard = "c17" };
        development.IncludePaths.Add("/project/Source/Game/Public");
        development.Definitions.Add("PLASMABUILD_DEVELOPMENT=1");
        development.OtherFlags.Add("-fno-exceptions");
        var shipping = new XcodeIndexSettings();
        shipping.Definitions.Add("PLASMABUILD_SHIPPING=1");

        await GenerateAsync([CreateExecutableTarget("Game")], new Dictionary<BuildConfiguration, XcodeIndexSettings>
        {
            [BuildConfiguration.Development] = development,
            [BuildConfiguration.Shipping] = shipping
        });

        var project = ReadProject();
        project.Should().Contain("/project/Source/Game/Public")
            .And.Contain("PLASMABUILD_DEVELOPMENT=1")
            .And.Contain("PLASMABUILD_SHIPPING=1")
            .And.Contain("-fno-exceptions")
            .And.Contain("CLANG_CXX_LANGUAGE_STANDARD = \"c++20\";")
            .And.Contain("GCC_C_LANGUAGE_STANDARD = c17;");
        CountOccurrences(project, "HEADER_SEARCH_PATHS").Should().Be(2);
    }

    [Fact]
    public async Task GenerateAsync_SchemeRunsDevelopmentAndProfilesReleaseBinary()
    {
        await GenerateAsync([CreateExecutableTarget("Game")]);

        var scheme = XDocument.Load(Path.Combine(ProjectPath, "xcshareddata", "xcschemes", "Game.xcscheme")).Root!;
        var launch = scheme.Element("LaunchAction")!;
        var profile = scheme.Element("ProfileAction")!;

        launch.Attribute("buildConfiguration")!.Value.Should().Be("Development");
        launch.Element("PathRunnable")!.Attribute("FilePath")!.Value.Should().Be(GetOutputPath("Game", BuildConfiguration.Development));
        profile.Attribute("buildConfiguration")!.Value.Should().Be(XcodeGenerator.ProfileConfiguration.ToString());
        profile.Element("PathRunnable")!.Attribute("FilePath")!.Value
            .Should().Be(GetOutputPath("Game", XcodeGenerator.ProfileConfiguration));
        scheme.Descendants("BuildableReference").Select(reference => reference.Attribute("BlueprintName")!.Value)
            .Should().OnlyContain(name => name == "Game");
    }

    [Fact]
    public async Task GenerateAsync_LibrarySchemeHasNothingToLaunch()
    {
        await GenerateAsync([CreateLibraryTarget("Tools")]);

        var scheme = XDocument.Load(Path.Combine(ProjectPath, "xcshareddata", "xcschemes", "Tools.xcscheme")).Root!;

        scheme.Descendants("PathRunnable").Should().BeEmpty();
        scheme.Descendants("BuildableReference").Should().NotBeEmpty();
    }

    [Fact]
    public async Task GenerateAsync_RemovesSchemesOfTargetsThatLeftTheWorkspace()
    {
        await GenerateAsync([CreateExecutableTarget("Game"), CreateLibraryTarget("Tools")]);
        await GenerateAsync([CreateExecutableTarget("Game")]);

        Directory.EnumerateFiles(Path.Combine(ProjectPath, "xcshareddata", "xcschemes")).Select(Path.GetFileName)
            .Should().Equal("Game.xcscheme");
    }

    [Fact]
    public async Task GenerateAsync_BuildScriptCleansTheTargetAndPrintsClangDiagnostics()
    {
        await GenerateAsync([CreateExecutableTarget("Game")]);

        var script = File.ReadAllText(Path.Combine(_root, "Intermediate", "ProjectFiles", "Xcode", "plasmabuild-xcode.sh"));

        script.Should().Contain("action=\"${ACTION:-build}\"").And.Contain("target=\"$1\"");
        script.Should().StartWith("#!/bin/sh")
            .And.Contain("exec \"$plasmabuild\" clean \"$target\" -p Mac -c \"$configuration\"")
            .And.Contain("exec \"$plasmabuild\" build \"$target\" -p Mac -a \"$architecture\" -c \"$configuration\" --diagnostics-format clang")
            .And.Contain("architecture=\"${PLASMA_ARCH:-ARM64}\"")
            .And.Contain("'/usr/local/bin/plasmabuild'");
    }

    [Fact]
    public async Task GenerateAsync_ObjectiveCSources_HaveObjectiveCFileTypesAndAreIndexed()
    {
        var sourceDirectory = Path.Combine(_root, "Source", "Game");
        var bridge = Path.Combine(sourceDirectory, "Bridge.m");
        var view = Path.Combine(sourceDirectory, "View.mm");
        File.WriteAllText(bridge, "#import <Foundation/Foundation.h>\n");
        File.WriteAllText(view, "#import <AppKit/AppKit.h>\n");
        var module = new XcodeModule
        {
            Name = "Game",
            Files = [Path.Combine(sourceDirectory, "Main.cpp"), bridge, view, Path.Combine(sourceDirectory, "Game.h")],
            CompiledSources = [Path.Combine(sourceDirectory, "Main.cpp"), bridge, view],
            IndexSettings = new Dictionary<BuildConfiguration, XcodeIndexSettings>()
        };

        await new XcodeGenerator(_root, "/usr/local/bin/plasmabuild", TargetArchitecture.ARM64, "13.0")
            .GenerateAsync("Game", [CreateExecutableTarget("Game")], [module]);

        var project = ReadProject();
        project.Should().Contain("lastKnownFileType = sourcecode.c.objc;")
            .And.Contain("lastKnownFileType = sourcecode.cpp.objcpp;")
            .And.Contain("lastKnownFileType = sourcecode.cpp.cpp;")
            .And.Contain("/* Bridge.m in Sources */")
            .And.Contain("/* View.mm in Sources */")
            .And.Contain("/* Main.cpp in Sources */")
            .And.NotContain("/* Game.h in Sources */");
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private string ProjectPath => Path.Combine(_root, "Intermediate", "ProjectFiles", "Xcode", "Game.xcodeproj");

    private string ReadProject() => File.ReadAllText(Path.Combine(ProjectPath, "project.pbxproj"));

    private Task<string> GenerateAsync(
        IReadOnlyList<XcodeTarget> targets,
        IReadOnlyDictionary<BuildConfiguration, XcodeIndexSettings>? indexSettings = null)
    {
        var sourceDirectory = Path.Combine(_root, "Source", "Game");
        var main = Path.Combine(sourceDirectory, "Main.cpp");
        var module = new XcodeModule
        {
            Name = "Game",
            Files = [main, Path.Combine(sourceDirectory, "Game.h")],
            CompiledSources = [main],
            IndexSettings = indexSettings ?? new Dictionary<BuildConfiguration, XcodeIndexSettings>()
        };

        return new XcodeGenerator(_root, "/usr/local/bin/plasmabuild", TargetArchitecture.ARM64, "13.0")
            .GenerateAsync("Game", targets, [module]);
    }

    private string GetOutputPath(string name, BuildConfiguration configuration) =>
        Path.Combine(_root, "Binaries", $"Mac_{configuration}", name);

    private XcodeTarget CreateExecutableTarget(string name) => new()
    {
        Name = name,
        Type = TargetType.Executable,
        OutputPaths = XcodeGenerator.Configurations.ToDictionary(configuration => configuration, configuration => GetOutputPath(name, configuration))
    };

    private static XcodeTarget CreateLibraryTarget(string name) => new()
    {
        Name = name,
        Type = TargetType.StaticLibrary,
        OutputPaths = new Dictionary<BuildConfiguration, string>()
    };

    private static int CountOccurrences(string text, string value)
    {
        var count = 0;
        for (var index = text.IndexOf(value, StringComparison.Ordinal); index >= 0; index = text.IndexOf(value, index + value.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }
}
