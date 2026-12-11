// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Rules;

namespace PlasmaBuild.Core.Tests;

public class TargetModuleResolverTests
{
    [Fact]
    public void Resolve_IncludesExtraModulesAndTransitiveDependencies()
    {
        var context = CreateContext();
        var core = new CoreModule(context);
        var foundation = new FoundationModule(context);
        var util = new UtilModule(context);
        var unrelated = new RmlModule(context);

        core.PublicDependencies.Add("FoundationModule");
        foundation.PrivateDependencies.Add("UtilModule");

        var target = new SmokeTarget(context);
        target.ExtraModules.Add("CoreModule");

        var allModules = new ModuleRules[] { core, foundation, util, unrelated };
        var resolved = TargetModuleResolver.Resolve(target, allModules);

        resolved.Select(m => m.Name).Should().Equal("UtilModule", "FoundationModule", "CoreModule");
    }

    [Fact]
    public void Resolve_IncludesLaunchModuleName()
    {
        var context = CreateContext();
        var app = new AppModule(context);
        var core = new CoreModule(context);
        app.PublicDependencies.Add("CoreModule");

        var target = new GameTarget(context);
        target.LaunchModuleName = "AppModule";

        var resolved = TargetModuleResolver.Resolve(target, new ModuleRules[] { app, core });

        resolved.Select(m => m.Name).Should().Equal("CoreModule", "AppModule");
    }

    [Fact]
    public void Resolve_IncludesRuntimeDependenciesWithoutPublicOrPrivateDependency()
    {
        var context = CreateContext();
        var app = new AppModule(context);
        var rendererCore = new RendererCoreModule(context);
        var rendererVulkan = new RendererVulkanModule(context);
        var vulkanHeaders = new VulkanHeadersModule(context);

        app.PublicDependencies.Add("RendererCoreModule");
        rendererCore.RuntimeDependencies.Add("RendererVulkanModule");
        rendererVulkan.PublicDependencies.Add("VulkanHeadersModule");

        var target = new GameTarget(context);
        target.ExtraModules.Add("AppModule");

        var resolved = TargetModuleResolver.Resolve(
            target,
            new ModuleRules[] { app, rendererCore, rendererVulkan, vulkanHeaders });

        resolved.Select(m => m.Name).Should().Equal(
            "VulkanHeadersModule",
            "RendererVulkanModule",
            "RendererCoreModule",
            "AppModule");
    }

    [Fact]
    public void Resolve_IncludesTargetRuntimeDependencies()
    {
        var context = CreateContext();
        var app = new AppModule(context);
        var rendererVulkan = new RendererVulkanModule(context);

        var target = new GameTarget(context);
        target.ExtraModules.Add("AppModule");
        target.RuntimeDependencies.Add("RendererVulkanModule");

        var resolved = TargetModuleResolver.Resolve(
            target,
            new ModuleRules[] { app, rendererVulkan });

        resolved.Select(m => m.Name).Should().Equal("AppModule", "RendererVulkanModule");
    }

    [Fact]
    public void Resolve_EmptyExtraModules_Throws()
    {
        var context = CreateContext();
        var target = new EmptyTarget(context);

        var act = () => TargetModuleResolver.Resolve(target, Array.Empty<ModuleRules>());

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*no modules*");
    }

    [Fact]
    public void Resolve_UnknownSeed_Throws()
    {
        var context = CreateContext();
        var target = new SmokeTarget(context);
        target.ExtraModules.Add("MissingModule");

        var act = () => TargetModuleResolver.Resolve(target, Array.Empty<ModuleRules>());

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*unknown module*");
    }

    [Fact]
    public void Resolve_UnknownDependency_Throws()
    {
        var context = CreateContext();
        var core = new CoreModule(context);
        core.PrivateDependencies.Add("GhostModule");

        var target = new SmokeTarget(context);
        target.ExtraModules.Add("CoreModule");

        var act = () => TargetModuleResolver.Resolve(target, new ModuleRules[] { core });

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*unknown module 'GhostModule'*");
    }

    [Fact]
    public void Resolve_UnknownRuntimeDependency_Throws()
    {
        var context = CreateContext();
        var rendererCore = new RendererCoreModule(context);
        rendererCore.RuntimeDependencies.Add("GhostRendererModule");

        var target = new SmokeTarget(context);
        target.ExtraModules.Add("RendererCoreModule");

        var act = () => TargetModuleResolver.Resolve(target, new ModuleRules[] { rendererCore });

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*unknown module 'GhostRendererModule'*");
    }

    [Fact]
    public void Resolve_IgnoresDisabledUnrelatedModules()
    {
        var context = CreateContext();
        var app = new AppModule(context);
        var disabledAudio = new DisabledAudioModule(context)
        {
            Enabled = false,
            DisabledReason = "Amplitude SDK not found."
        };

        var target = new GameTarget(context);
        target.ExtraModules.Add("AppModule");

        var resolved = TargetModuleResolver.Resolve(target, new ModuleRules[] { app, disabledAudio });

        resolved.Select(m => m.Name).Should().Equal("AppModule");
    }

    [Fact]
    public void Resolve_DisabledSeedModule_Throws()
    {
        var context = CreateContext();
        var disabledAudio = new DisabledAudioModule(context)
        {
            Enabled = false,
            DisabledReason = "Amplitude SDK not found."
        };

        var target = new GameTarget(context);
        target.ExtraModules.Add("DisabledAudioModule");

        var act = () => TargetModuleResolver.Resolve(target, new ModuleRules[] { disabledAudio });

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*Module 'DisabledAudioModule' is disabled. Amplitude SDK not found.*");
    }

    [Fact]
    public void Resolve_DisabledDependencyModule_Throws()
    {
        var context = CreateContext();
        var app = new AppModule(context);
        app.PublicDependencies.Add("DisabledAudioModule");
        var disabledAudio = new DisabledAudioModule(context)
        {
            Enabled = false,
            DisabledReason = "Amplitude SDK not found."
        };

        var target = new GameTarget(context);
        target.ExtraModules.Add("AppModule");

        var act = () => TargetModuleResolver.Resolve(target, new ModuleRules[] { app, disabledAudio });

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*Module 'DisabledAudioModule' is disabled. Amplitude SDK not found.*");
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

    private sealed class CoreModule : ModuleRules
    {
        public CoreModule(BuildContext context) : base(context) { }
    }

    private sealed class FoundationModule : ModuleRules
    {
        public FoundationModule(BuildContext context) : base(context) { }
    }

    private sealed class UtilModule : ModuleRules
    {
        public UtilModule(BuildContext context) : base(context) { }
    }

    private sealed class RmlModule : ModuleRules
    {
        public RmlModule(BuildContext context) : base(context) { }
    }

    private sealed class AppModule : ModuleRules
    {
        public AppModule(BuildContext context) : base(context) { }
    }

    private sealed class RendererCoreModule : ModuleRules
    {
        public RendererCoreModule(BuildContext context) : base(context) { }
    }

    private sealed class RendererVulkanModule : ModuleRules
    {
        public RendererVulkanModule(BuildContext context) : base(context) { }
    }

    private sealed class VulkanHeadersModule : ModuleRules
    {
        public VulkanHeadersModule(BuildContext context) : base(context) { }
    }

    private sealed class DisabledAudioModule : ModuleRules
    {
        public DisabledAudioModule(BuildContext context) : base(context) { }
    }

    private sealed class SmokeTarget : TargetRules
    {
        public SmokeTarget(BuildContext context) : base(context) { }
    }

    private sealed class GameTarget : TargetRules
    {
        public GameTarget(BuildContext context) : base(context) { }
    }

    private sealed class EmptyTarget : TargetRules
    {
        public EmptyTarget(BuildContext context) : base(context) { }
    }
}
