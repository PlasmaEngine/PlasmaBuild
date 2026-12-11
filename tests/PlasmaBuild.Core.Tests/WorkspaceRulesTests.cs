// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

namespace PlasmaBuild.Core.Tests;

public class WorkspaceRulesTests
{
    [Fact]
    public void Name_StripsWorkspaceSuffix()
    {
        var workspace = new PlasmaEngineWorkspace(CreateContext());

        workspace.Name.Should().Be("PlasmaEngine");
    }

    [Fact]
    public void TargetNames_IsExplicitTargetList()
    {
        var workspace = new PlasmaEngineWorkspace(CreateContext());

        workspace.TargetNames.Add("PlasmaTest");

        workspace.TargetNames.Should().Equal("PlasmaTest");
    }

    private static BuildContext CreateContext() => new()
    {
        Platform = TargetPlatform.Windows,
        Architecture = TargetArchitecture.X64,
        Configuration = BuildConfiguration.Development,
        ProjectRoot = "/test",
        OutputDirectory = "/test/bin",
        IntermediateDirectory = "/test/obj"
    };

    private sealed class PlasmaEngineWorkspace : WorkspaceRules
    {
        public PlasmaEngineWorkspace(BuildContext context) : base(context) { }
    }
}