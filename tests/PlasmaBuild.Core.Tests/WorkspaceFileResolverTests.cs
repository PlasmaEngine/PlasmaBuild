// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

namespace PlasmaBuild.Core.Tests;

public class WorkspaceFileResolverTests
{
    [Fact]
    public void SelectWorkspace_ByName_MatchesWorkspaceRulesName()
    {
        var context = CreateContext();
        var workspaces = new WorkspaceRules[]
        {
            new AlphaWorkspace(context),
            new BetaWorkspace(context)
        };

        var selected = WorkspaceFileResolver.SelectWorkspace(workspaces, "Alpha", null);

        selected.Should().NotBeNull();
        selected!.Name.Should().Be("Alpha");
    }

    [Fact]
    public void SelectWorkspace_ByFileName_MatchesTypeName()
    {
        var context = CreateContext();
        var workspaces = new WorkspaceRules[]
        {
            new AlphaWorkspace(context),
            new BetaWorkspace(context)
        };

        var selected = WorkspaceFileResolver.SelectWorkspace(workspaces, null, "BetaWorkspace.workspace.cs");

        selected.Should().NotBeNull();
        selected!.Name.Should().Be("Beta");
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

    private sealed class AlphaWorkspace : WorkspaceRules
    {
        public AlphaWorkspace(BuildContext context) : base(context) { }
    }

    private sealed class BetaWorkspace : WorkspaceRules
    {
        public BetaWorkspace(BuildContext context) : base(context) { }
    }
}