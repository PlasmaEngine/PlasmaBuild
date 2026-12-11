// Sample PlasmaBuild platform plugin.
//
// It adds a "SampleDevice" platform whose device is a local folder, so the sample runs anywhere. A real plugin
// does the same with its platform's SDK: a toolchain, a packager that runs the SDK's packaging tools, and a
// deployer that talks to devices.

using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Interfaces;
using PlasmaBuild.Core.Packaging;
using PlasmaBuild.Core.Platforms;
using PlasmaBuild.Core.Rules;
using PlasmaBuild.Platforms;

namespace SamplePlatformPlugin;

/// <summary>
/// Entry point: PlasmaBuild creates one instance of each public <see cref="IPlatformPlugin"/> in the manifest's
/// entry assembly and uses the optional interfaces it implements.
/// </summary>
public sealed class SampleDevicePlugin :
    IPlatformPlugin,
    IPlatformTargetDefaults,
    IPlatformPackagingProvider,
    IPlatformDeploymentProvider
{
    /// <summary>
    /// The platform, named on the command line with <c>--platform SampleDevice</c>.
    /// </summary>
    public static TargetPlatform Platform { get; } = TargetPlatform.FromName("SampleDevice");

    /// <inheritdoc />
    public IEnumerable<PlatformDescriptor> GetPlatforms()
    {
        var architecture = PlatformFactory.GetHostArchitecture();
        yield return new PlatformDescriptor
        {
            Platform = Platform,
            DisplayName = "Sample Device",
            // Source folders named Platforms/Sample compile for every platform in the group.
            Groups = ["Sample"],
            // Targets opt in with SupportedPlatforms.Add(TargetPlatform.FromName("SampleDevice")).
            IsSupportedByDefault = false,
            DefaultArchitecture = architecture,
            SupportedArchitectures = [architecture],
            ExecutableExtension = OperatingSystem.IsWindows() ? ".exe" : null
        };
    }

    /// <inheritdoc />
    public IEnumerable<IPlatformSDK> CreateSDKs()
    {
        yield return new SampleDeviceSdk();
    }

    /// <summary>
    /// Runs for every target built for the plugin's platforms, after the target's constructor.
    /// </summary>
    public void ConfigureTarget(TargetRules target, BuildContext context)
    {
        target.GlobalDefinitions.Add("SAMPLE_DEVICE=1");
    }

    /// <inheritdoc />
    public IEnumerable<IPlatformPackager> CreatePackagers()
    {
        yield return new SampleDevicePackager();
    }

    /// <inheritdoc />
    public IEnumerable<IPlatformDeployer> CreateDeployers()
    {
        yield return new SampleDeviceDeployer();
    }
}

/// <summary>
/// The platform's SDK. The sample device runs the host's executables, so this reuses the host's toolchain; a real
/// plugin finds its SDK (usually from an environment variable) and creates its own toolchain.
/// </summary>
public sealed class SampleDeviceSdk : IPlatformSDK
{
    private static IPlatformSDK? HostSdk => PlatformFactory.GetSDK(PlatformFactory.GetHostPlatform());

    /// <inheritdoc />
    public TargetPlatform Platform => SampleDevicePlugin.Platform;

    /// <inheritdoc />
    public string Name => "Sample Device (host toolchain)";

    /// <inheritdoc />
    public bool IsAvailable => HostSdk?.IsAvailable == true;

    /// <inheritdoc />
    public IReadOnlyList<TargetArchitecture> SupportedArchitectures => [PlatformFactory.GetHostArchitecture()];

    /// <inheritdoc />
    public SDKInfo? Detect() => HostSdk?.Detect();

    /// <inheritdoc />
    public IToolchain CreateToolchain(TargetArchitecture architecture, SDKInfo sdkInfo) =>
        HostSdk?.CreateToolchain(architecture, sdkInfo) ??
        throw new InvalidOperationException("The sample device needs a C++ toolchain for the host platform.");
}
