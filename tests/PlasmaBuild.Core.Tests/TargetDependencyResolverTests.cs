// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

namespace PlasmaBuild.Core.Tests;

public class TargetDependencyResolverTests
{
    [Fact]
    public void ResolveBuildOrder_ReturnsDependenciesBeforeTarget()
    {
        var context = CreateContext();
        var editor = new EditorTarget(context);
        var processor = new EditorProcessorTarget(context);
        var engineProcess = new EditorEngineProcessTarget(context);

        editor.TargetDependencies.Add("EditorProcessor");
        editor.TargetDependencies.Add("EditorEngineProcess");

        var resolved = TargetDependencyResolver.ResolveBuildOrder(
            editor,
            new TargetRules[] { editor, processor, engineProcess });

        resolved.Select(t => t.Name).Should().Equal(
            "EditorProcessor",
            "EditorEngineProcess",
            "Editor");
    }

    [Fact]
    public void ResolveBuildOrder_AcceptsTargetClassNameDependency()
    {
        var context = CreateContext();
        var editor = new EditorTarget(context);
        var processor = new EditorProcessorTarget(context);

        editor.TargetDependencies.Add("EditorProcessorTarget");

        var resolved = TargetDependencyResolver.ResolveBuildOrder(
            editor,
            new TargetRules[] { editor, processor });

        resolved.Select(t => t.Name).Should().Equal("EditorProcessor", "Editor");
    }

    [Fact]
    public void ResolveBuildOrder_UnknownTargetDependencyThrows()
    {
        var context = CreateContext();
        var editor = new EditorTarget(context);

        editor.TargetDependencies.Add("MissingTarget");

        var act = () => TargetDependencyResolver.ResolveBuildOrder(editor, new TargetRules[] { editor });

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*unknown target dependency 'MissingTarget'*");
    }

    [Fact]
    public void ResolveBuildOrder_IncludesEnabledOptionalDependencies()
    {
        var context = CreateContext();
        var editor = new EditorTarget(context);
        var amplitude = new AmplitudePluginTarget(context);

        editor.OptionalTargetDependencies.Add("AmplitudePlugin");

        var resolved = TargetDependencyResolver.ResolveBuildOrder(
            editor,
            new TargetRules[] { editor, amplitude });

        resolved.Select(t => t.Name).Should().Equal("AmplitudePlugin", "Editor");
    }

    [Fact]
    public void ResolveBuildOrder_SkipsMissingOptionalDependencies()
    {
        var context = CreateContext();
        var editor = new EditorTarget(context);

        editor.OptionalTargetDependencies.Add("AmplitudePlugin");

        var resolved = TargetDependencyResolver.ResolveBuildOrder(editor, new TargetRules[] { editor });

        resolved.Select(t => t.Name).Should().Equal("Editor");
    }

    [Fact]
    public void ResolveBuildOrder_SkipsDisabledOptionalDependencies()
    {
        var context = CreateContext();
        var editor = new EditorTarget(context);
        var amplitude = new AmplitudePluginTarget(context)
        {
            Enabled = false,
            DisabledReason = "Amplitude SDK not found."
        };

        editor.OptionalTargetDependencies.Add("AmplitudePlugin");

        var resolved = TargetDependencyResolver.ResolveBuildOrder(
            editor,
            new TargetRules[] { editor, amplitude });

        resolved.Select(t => t.Name).Should().Equal("Editor");
    }

    [Fact]
    public void ResolveBuildOrder_DisabledRequiredDependencyThrows()
    {
        var context = CreateContext();
        var editor = new EditorTarget(context);
        var amplitude = new AmplitudePluginTarget(context)
        {
            Enabled = false,
            DisabledReason = "Amplitude SDK not found."
        };

        editor.TargetDependencies.Add("AmplitudePlugin");

        var act = () => TargetDependencyResolver.ResolveBuildOrder(
            editor,
            new TargetRules[] { editor, amplitude });

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*Target 'AmplitudePlugin' is disabled. Amplitude SDK not found.*");
    }

    [Fact]
    public void ResolveBuildOrder_IncludesRuntimeTargetsBeforeParent()
    {
        var context = CreateContext();
        var editor = new EditorTarget(context);
        var player = new PlayerTarget(context);

        editor.RuntimeTargets.Add("Player");

        var resolved = TargetDependencyResolver.ResolveBuildOrder(
            editor,
            new TargetRules[] { editor, player });

        resolved.Select(t => t.Name).Should().Equal("Player", "Editor");
    }

    [Fact]
    public void ResolveBuildOrder_SkipsRuntimeTargetsThatDoNotSupportActivePlatform()
    {
        var context = CreateContext();
        var editor = new EditorTarget(context);
        var androidOnlyPlayer = new PlayerTarget(context);
        androidOnlyPlayer.SupportedPlatforms.Clear();
        androidOnlyPlayer.SupportedPlatforms.Add(TargetPlatform.Android);

        editor.RuntimeTargets.Add("Player");

        var resolved = TargetDependencyResolver.ResolveBuildOrder(
            editor,
            new TargetRules[] { editor, androidOnlyPlayer });

        resolved.Select(t => t.Name).Should().Equal("Editor");
    }

    [Fact]
    public void ResolveBuildOrder_UnknownRuntimeTargetThrows()
    {
        var context = CreateContext();
        var editor = new EditorTarget(context);

        editor.RuntimeTargets.Add("MissingPlayer");

        var act = () => TargetDependencyResolver.ResolveBuildOrder(editor, new TargetRules[] { editor });

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*unknown runtime target 'MissingPlayer'*");
    }

    [Fact]
    public void ResolveBuildOrder_CircularTargetDependencyThrows()
    {
        var context = CreateContext();
        var editor = new EditorTarget(context);
        var processor = new EditorProcessorTarget(context);

        editor.TargetDependencies.Add("EditorProcessor");
        processor.TargetDependencies.Add("Editor");

        var act = () => TargetDependencyResolver.ResolveBuildOrder(
            editor,
            new TargetRules[] { editor, processor });

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*Circular target dependency detected*");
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

    private sealed class EditorTarget : TargetRules
    {
        public EditorTarget(BuildContext context) : base(context) { }
    }

    private sealed class EditorProcessorTarget : TargetRules
    {
        public EditorProcessorTarget(BuildContext context) : base(context) { }
    }

    private sealed class EditorEngineProcessTarget : TargetRules
    {
        public EditorEngineProcessTarget(BuildContext context) : base(context) { }
    }

    private sealed class PlayerTarget : TargetRules
    {
        public PlayerTarget(BuildContext context) : base(context) { }
    }

    private sealed class AmplitudePluginTarget : TargetRules
    {
        public AmplitudePluginTarget(BuildContext context) : base(context) { }
    }
}
