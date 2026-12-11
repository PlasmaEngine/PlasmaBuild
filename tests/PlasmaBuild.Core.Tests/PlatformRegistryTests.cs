// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Platforms;

namespace PlasmaBuild.Core.Tests;

/// <summary>
/// Tests that change the process-wide platform registry run sequentially.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class PlatformRegistryCollection
{
    public const string Name = "PlatformRegistry";
}

[Collection(PlatformRegistryCollection.Name)]
public sealed class PlatformRegistryTests : IDisposable
{
    public PlatformRegistryTests()
    {
        PlatformRegistry.ResetForTesting();
    }

    public void Dispose()
    {
        PlatformRegistry.ResetForTesting();
    }

    [Fact]
    public void BuiltInPlatforms_AreRegistered()
    {
        PlatformRegistry.Platforms.Select(descriptor => descriptor.Platform)
            .Should().BeEquivalentTo(TargetPlatform.BuiltIn);
    }

    [Fact]
    public void MacPlatform_IsDesktopAppleUnixWithDylibs()
    {
        TargetPlatform.BuiltIn.Should().Contain(TargetPlatform.Mac);
        var mac = PlatformRegistry.Platforms.Single(descriptor => descriptor.Platform == TargetPlatform.Mac);

        mac.Groups.Should().Contain(["Desktop", "Apple", "Unix"]);
        mac.SharedLibraryExtension.Should().Be(".dylib");
        mac.ExecutableExtension.Should().BeEmpty();
        mac.DefaultArchitecture.Should().Be(TargetArchitecture.ARM64);
        PlatformRegistry.IsInGroup(TargetPlatform.Mac, "Apple").Should().BeTrue();
        PlatformRegistry.IsInGroup(TargetPlatform.Windows, "Apple").Should().BeFalse();
    }

    [Fact]
    public void Register_MakesPlatformParseable()
    {
        PlatformRegistry.Register(new PlatformDescriptor
        {
            Platform = TargetPlatform.FromName("TestConsole"),
            Groups = ["Console"],
            IsSupportedByDefault = false
        });

        TargetPlatform.TryParse("testconsole", out var platform).Should().BeTrue();
        platform.Name.Should().Be("TestConsole");
        PlatformRegistry.IsInGroup(platform, "Console").Should().BeTrue();
        PlatformRegistry.IsInGroup(platform, "TestConsole").Should().BeTrue();
        PlatformRegistry.IsInGroup(platform, "Desktop").Should().BeFalse();
        PlatformRegistry.IsKnownPlatformOrGroup("Console").Should().BeTrue();
    }

    [Fact]
    public void Register_Duplicate_Throws()
    {
        var act = () => PlatformRegistry.Register(new PlatformDescriptor { Platform = TargetPlatform.FromName("WINDOWS") });
        act.Should().Throw<InvalidOperationException>().WithMessage("*already registered*");
    }

    [Fact]
    public void Register_Unknown_Throws()
    {
        var act = () => PlatformRegistry.Register(new PlatformDescriptor { Platform = TargetPlatform.Unknown });
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void TargetRules_DefaultSupportedPlatforms_ExcludeOptInPlatforms()
    {
        var console = TargetPlatform.FromName("TestConsole");
        PlatformRegistry.Register(new PlatformDescriptor { Platform = console, IsSupportedByDefault = false });
        PlatformRegistry.Register(new PlatformDescriptor { Platform = TargetPlatform.FromName("TestDesktop") });

        var target = new SampleTarget(new BuildContext
        {
            Platform = TargetPlatform.Windows,
            Architecture = TargetArchitecture.X64,
            Configuration = BuildConfiguration.Debug,
            ProjectRoot = "/test",
            OutputDirectory = "/test/bin",
            IntermediateDirectory = "/test/obj"
        });

        target.SupportedPlatforms.Should().NotContain(console);
        target.SupportedPlatforms.Should().Contain(TargetPlatform.FromName("TestDesktop"));
        target.SupportedPlatforms.Should().Contain(TargetPlatform.Windows);
    }

    [Theory]
    [InlineData("Source/Core/File.cpp", true)]
    [InlineData("Platforms/Windows/File.cpp", true)]
    [InlineData("Private/Platforms/Microsoft/File.cpp", true)]
    [InlineData("Platforms/Desktop/Sub/File.cpp", true)]
    [InlineData("Platforms/Linux/File.cpp", false)]
    [InlineData("Platforms/SamplePlatform/File.cpp", false)]
    [InlineData("Platforms/Windows/Platforms/Linux/File.cpp", false)]
    [InlineData("Platforms/File.cpp", true)]
    public void PlatformFolders_IsIncludedForPlatform(string relativePath, bool expected)
    {
        PlatformFolders.IsIncludedForPlatform(relativePath, TargetPlatform.Windows).Should().Be(expected);
    }

    [Fact]
    public void PlatformFolders_RuleFilesRequireRegisteredPlatform()
    {
        PlatformFolders.IsRuleFileAvailable(@"Platforms\SamplePlatform\Core.SamplePlatform.module.cs").Should().BeFalse();
        PlatformFolders.IsRuleFileAvailable("Platforms/Linux/Core.Linux.module.cs").Should().BeTrue();
        PlatformFolders.IsRuleFileAvailable("Source/Core/Core.module.cs").Should().BeTrue();

        PlatformRegistry.Register(new PlatformDescriptor
        {
            Platform = TargetPlatform.FromName("SamplePlatform"),
            Groups = ["Console"]
        });

        PlatformFolders.IsRuleFileAvailable(@"Platforms\SamplePlatform\Core.SamplePlatform.module.cs").Should().BeTrue();
        PlatformFolders.IsRuleFileAvailable("Platforms/Console/Shared.module.cs").Should().BeTrue();
    }

    private sealed class SampleTarget : TargetRules
    {
        public SampleTarget(BuildContext context) : base(context) { }
    }
}
