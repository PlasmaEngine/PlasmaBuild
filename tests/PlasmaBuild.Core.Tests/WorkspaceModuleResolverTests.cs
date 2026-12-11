// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

namespace PlasmaBuild.Core.Tests;

public class WorkspaceModuleResolverTests
{
    [Fact]
    public void Resolve_ExplicitTargets_UnionsModuleClosures()
    {
        var context = CreateContext();
        var workspace = new GameWorkspace(context);
        workspace.TargetNames.Add("Editor");
        workspace.TargetNames.Add("Player");

        var editor = new EditorTarget(context);
        editor.ExtraModules.Add("EditorModule");
        var player = new PlayerTarget(context);
        player.ExtraModules.Add("PlayerModule");

        var editorModule = new EditorModule(context);
        editorModule.PublicDependencies.Add("CoreModule");
        var playerModule = new PlayerModule(context);
        playerModule.PublicDependencies.Add("CoreModule");
        var coreModule = new CoreModule(context);

        var resolution = WorkspaceModuleResolver.Resolve(
            workspace,
            new TargetRules[] { editor, player },
            new ModuleRules[] { editorModule, playerModule, coreModule });

        resolution.Targets.Select(t => t.Name).Should().Equal("Editor", "Player");
        resolution.Modules.Select(m => m.Name).Should().Equal("CoreModule", "EditorModule", "PlayerModule");
        resolution.ModulesByTargetName["Editor"].Select(m => m.Name).Should().Equal("CoreModule", "EditorModule");
        resolution.ModulesByTargetName["Player"].Select(m => m.Name).Should().Equal("CoreModule", "PlayerModule");
    }

    [Fact]
    public void Resolve_IncludesRuntimeDependencies()
    {
        var context = CreateContext();
        var workspace = new GameWorkspace(context);
        workspace.TargetNames.Add("Player");

        var player = new PlayerTarget(context);
        player.ExtraModules.Add("PlayerModule");

        var playerModule = new PlayerModule(context);
        playerModule.RuntimeDependencies.Add("RendererModule");
        var rendererModule = new RendererModule(context);

        var resolution = WorkspaceModuleResolver.Resolve(
            workspace,
            new TargetRules[] { player },
            new ModuleRules[] { playerModule, rendererModule });

        resolution.Modules.Select(m => m.Name).Should().Equal("RendererModule", "PlayerModule");
    }

    [Fact]
    public void Resolve_IncludesTargetDependencyModulesWithoutAddingWorkspaceTarget()
    {
        var context = CreateContext();
        var workspace = new GameWorkspace(context);
        workspace.TargetNames.Add("Editor");

        var editor = new EditorTarget(context);
        editor.ExtraModules.Add("EditorModule");
        editor.TargetDependencies.Add("EditorProcessor");

        var processor = new EditorProcessorTarget(context);
        processor.ExtraModules.Add("EditorProcessorModule");

        var editorModule = new EditorModule(context);
        var processorModule = new EditorProcessorModule(context);

        var resolution = WorkspaceModuleResolver.Resolve(
            workspace,
            new TargetRules[] { editor, processor },
            new ModuleRules[] { editorModule, processorModule });

        resolution.Targets.Select(t => t.Name).Should().Equal("Editor");
        resolution.Modules.Select(m => m.Name).Should().Equal("EditorProcessorModule", "EditorModule");
        resolution.ModulesByTargetName["Editor"].Select(m => m.Name).Should().Equal("EditorProcessorModule", "EditorModule");
    }

    [Fact]
    public void Resolve_AddsRuntimeTargetsAsVisibleWorkspaceTargets()
    {
        var context = CreateContext();
        var workspace = new GameWorkspace(context);
        workspace.TargetNames.Add("Editor");

        var editor = new EditorTarget(context);
        editor.ExtraModules.Add("EditorModule");
        editor.RuntimeTargets.Add("Player");

        var player = new PlayerTarget(context);
        player.ExtraModules.Add("PlayerModule");

        var editorModule = new EditorModule(context);
        var playerModule = new PlayerModule(context);

        var resolution = WorkspaceModuleResolver.Resolve(
            workspace,
            new TargetRules[] { editor, player },
            new ModuleRules[] { editorModule, playerModule });

        resolution.Targets.Select(t => t.Name).Should().Equal("Editor", "Player");
        resolution.Modules.Select(m => m.Name).Should().Equal("PlayerModule", "EditorModule");
        resolution.ModulesByTargetName["Editor"].Select(m => m.Name).Should().Equal("PlayerModule", "EditorModule");
        resolution.ModulesByTargetName["Player"].Select(m => m.Name).Should().Equal("PlayerModule");
    }

    [Fact]
    public void Resolve_EmptyTargetNames_Throws()
    {
        var context = CreateContext();
        var workspace = new GameWorkspace(context);

        var act = () => WorkspaceModuleResolver.Resolve(workspace, Array.Empty<TargetRules>(), Array.Empty<ModuleRules>());

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*does not list any targets*");
    }

    [Fact]
    public void Resolve_UnknownTarget_Throws()
    {
        var context = CreateContext();
        var workspace = new GameWorkspace(context);
        workspace.TargetNames.Add("Missing");

        var act = () => WorkspaceModuleResolver.Resolve(workspace, Array.Empty<TargetRules>(), Array.Empty<ModuleRules>());

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*unknown target 'Missing'*");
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

    private sealed class GameWorkspace : WorkspaceRules
    {
        public GameWorkspace(BuildContext context) : base(context) { }
    }

    private sealed class EditorTarget : TargetRules
    {
        public EditorTarget(BuildContext context) : base(context) { }
    }

    private sealed class PlayerTarget : TargetRules
    {
        public PlayerTarget(BuildContext context) : base(context) { }
    }

    private sealed class EditorProcessorTarget : TargetRules
    {
        public EditorProcessorTarget(BuildContext context) : base(context) { }
    }

    private sealed class EditorModule : ModuleRules
    {
        public EditorModule(BuildContext context) : base(context) { }
    }

    private sealed class PlayerModule : ModuleRules
    {
        public PlayerModule(BuildContext context) : base(context) { }
    }

    private sealed class EditorProcessorModule : ModuleRules
    {
        public EditorProcessorModule(BuildContext context) : base(context) { }
    }

    private sealed class CoreModule : ModuleRules
    {
        public CoreModule(BuildContext context) : base(context) { }
    }

    private sealed class RendererModule : ModuleRules
    {
        public RendererModule(BuildContext context) : base(context) { }
    }
}
