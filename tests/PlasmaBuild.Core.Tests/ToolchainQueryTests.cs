// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Platforms;
using PlasmaBuild.Platforms.Windows;

namespace PlasmaBuild.Core.Tests;

/// <summary>
/// Rules read the toolchain's paths through <see cref="BuildContext.Toolchain"/>.
/// </summary>
public class ToolchainQueryTests
{
    private static readonly ToolchainInfo Info = new()
    {
        Name = "Test",
        Version = "1.0",
        CompilerPath = "/sdk/bin/cc",
        LinkerPath = "/sdk/bin/ld",
        ArchiverPath = "/sdk/bin/ar"
    };

    [Fact]
    public void Toolchain_IsResolvedOnFirstUseAndOnlyOnce()
    {
        var calls = new List<(TargetPlatform, TargetArchitecture)>();
        var context = CreateContext((platform, architecture) =>
        {
            calls.Add((platform, architecture));
            return Info;
        });

        calls.Should().BeEmpty();
        context.Toolchain.Should().BeSameAs(Info);
        context.Toolchain.Should().BeSameAs(Info);

        calls.Should().Equal((TargetPlatform.Linux, TargetArchitecture.ARM64));
    }

    [Fact]
    public void Toolchain_UnavailableToolchain_IsNull()
    {
        var calls = 0;
        var context = CreateContext((_, _) =>
        {
            calls++;
            return null;
        });

        context.Toolchain.Should().BeNull();
        context.Toolchain.Should().BeNull();
        calls.Should().Be(1);
    }

    [Fact]
    public void Toolchain_UsesTheDefaultResolverUnlessTheContextHasOne()
    {
        var previous = BuildContext.DefaultToolchainResolver;
        try
        {
            BuildContext.DefaultToolchainResolver = (_, _) => Info;
            var other = new ToolchainInfo { Name = "Other", Version = "2", CompilerPath = "cc", LinkerPath = "ld", ArchiverPath = "ar" };

            CreateContext(resolver: null).Toolchain.Should().BeSameAs(Info);
            CreateContext((_, _) => other).Toolchain.Should().BeSameAs(other);

            BuildContext.DefaultToolchainResolver = null;
            CreateContext(resolver: null).Toolchain.Should().BeNull();
        }
        finally
        {
            BuildContext.DefaultToolchainResolver = previous;
        }
    }

    [Fact]
    public void ModuleRules_ReadToolchainPaths()
    {
        var module = new ToolAwareModule(CreateContext((_, _) => Info));

        module.PrivateDefinitions.Should().Equal("COMPILER_PATH=\"/sdk/bin/cc\"");
    }

    [Fact]
    public void FromToolchain_DescribesToolsAndSdk()
    {
        var sdk = new SDKInfo
        {
            Version = "17.0",
            InstallPath = "/vs",
            AdditionalPaths = { ["VCToolsInstallDir"] = "/vs/VC/Tools/MSVC/14.40", ["WindowsSdkDir"] = "/kits/10" }
        };
        var toolchain = new MsvcToolchain(sdk, TargetArchitecture.X64);

        var info = ToolchainInfo.FromToolchain(toolchain, sdk);

        info.Name.Should().Be("MSVC");
        info.Version.Should().Be("17.0");
        info.CompilerPath.Should().Be(toolchain.CompilerPath).And.EndWith("cl.exe");
        info.LinkerPath.Should().EndWith("link.exe");
        info.ArchiverPath.Should().EndWith("lib.exe");
        info.AssemblerPath.Should().EndWith("ml64.exe");
        info.SdkRoot.Should().Be("/vs");
        info.SdkVersion.Should().Be("17.0");
        info.SdkPaths.Should().Contain("WindowsSdkDir", "/kits/10");
        info.Environment.Should().ContainKey("INCLUDE");
    }

    [Fact]
    public void FromToolchain_WithoutSdk_LeavesSdkPathsEmpty()
    {
        var toolchain = Mock.Of<IToolchain>(value =>
            value.Name == "Mock" && value.Version == "1" && value.CompilerPath == "cc" && value.LinkerPath == "ld" &&
            value.ArchiverPath == "ar" && value.Environment == new Dictionary<string, string>());

        var info = ToolchainInfo.FromToolchain(toolchain);

        info.SdkRoot.Should().BeNull();
        info.SdkPaths.Should().BeEmpty();
        info.AssemblerPath.Should().BeNull();
    }

    [Fact]
    public void PlatformFactory_PlatformWithoutSdk_HasNoToolchainInfo()
    {
        PlatformFactory.GetToolchainInfo(TargetPlatform.Unknown, TargetArchitecture.X64).Should().BeNull();
    }

    private static BuildContext CreateContext(Func<TargetPlatform, TargetArchitecture, ToolchainInfo?>? resolver) => new()
    {
        Platform = TargetPlatform.Linux,
        Architecture = TargetArchitecture.ARM64,
        Configuration = BuildConfiguration.Development,
        ProjectRoot = "/test",
        OutputDirectory = "/test/bin",
        IntermediateDirectory = "/test/obj",
        ToolchainResolver = resolver
    };

    private sealed class ToolAwareModule : ModuleRules
    {
        public ToolAwareModule(BuildContext context) : base(context)
        {
            if (Context.Toolchain is { } toolchain)
            {
                PrivateDefinitions.Add($"COMPILER_PATH=\"{toolchain.CompilerPath}\"");
            }
        }
    }
}
