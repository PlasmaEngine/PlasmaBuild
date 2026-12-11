// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

namespace PlasmaBuild.Core.Tests;

public class ConfigureForConfigurationTests
{
    [Fact]
    public void ConfigureForConfiguration_OnlyAppliesMatchingConfiguration()
    {
        var debugContext = CreateContext(BuildConfiguration.Debug);
        var shippingContext = CreateContext(BuildConfiguration.Shipping);

        var debugModule = new ConfigSensitiveModule(debugContext);
        var shippingModule = new ConfigSensitiveModule(shippingContext);

        debugModule.PublicDefinitions.Should().Contain("CONFIG_DEBUG");
        debugModule.PublicDefinitions.Should().NotContain("CONFIG_SHIPPING");

        shippingModule.PublicDefinitions.Should().Contain("CONFIG_SHIPPING");
        shippingModule.PublicDefinitions.Should().NotContain("CONFIG_DEBUG");
    }

    [Fact]
    public void ConfigureForConfiguration_StringMacroDiffersPerConfiguration()
    {
        var devContext = CreateContext(BuildConfiguration.Development);
        var shippingContext = CreateContext(BuildConfiguration.Shipping);

        var devModule = new BuildTypeModule(devContext);
        var shippingModule = new BuildTypeModule(shippingContext);

        devModule.PublicDefinitions.Should().Contain("BUILDSYSTEM_BUILDTYPE=\\\"Dev\\\"");
        shippingModule.PublicDefinitions.Should().Contain("BUILDSYSTEM_BUILDTYPE=\\\"Shipping\\\"");
    }

    private static BuildContext CreateContext(BuildConfiguration configuration) => new()
    {
        Platform = TargetPlatform.Windows,
        Architecture = TargetArchitecture.X64,
        Configuration = configuration,
        ProjectRoot = "/test",
        OutputDirectory = "/test/bin",
        IntermediateDirectory = "/test/obj"
    };

    private sealed class ConfigSensitiveModule : ModuleRules
    {
        public ConfigSensitiveModule(BuildContext context) : base(context)
        {
            ConfigureForConfiguration(BuildConfiguration.Debug, () =>
            {
                PublicDefinitions.Add("CONFIG_DEBUG");
            });

            ConfigureForConfiguration(BuildConfiguration.Shipping, () =>
            {
                PublicDefinitions.Add("CONFIG_SHIPPING");
            });
        }
    }

    private sealed class BuildTypeModule : ModuleRules
    {
        public BuildTypeModule(BuildContext context) : base(context)
        {
            ConfigureForConfiguration(BuildConfiguration.Development, () =>
            {
                PublicDefinitions.Add("BUILDSYSTEM_BUILDTYPE=\\\"Dev\\\"");
            });

            ConfigureForConfiguration(BuildConfiguration.Shipping, () =>
            {
                PublicDefinitions.Add("BUILDSYSTEM_BUILDTYPE=\\\"Shipping\\\"");
            });
        }
    }
}
