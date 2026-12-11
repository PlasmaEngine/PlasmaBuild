using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using EnvDTE80;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;

namespace PlasmaBuild.VisualStudio;

[PackageRegistration(UseManagedResourcesOnly = true, AllowsBackgroundLoading = true)]
[InstalledProductRegistration("PlasmaBuild for Visual Studio", "Build-before-run integration for PlasmaBuild", "0.1")]
[ProvideAutoLoad(UIContextGuids80.SolutionExists, PackageAutoLoadFlags.BackgroundLoad)]
[ProvideOptionPage(typeof(PlasmaBuildOptionsPage), "PlasmaBuild", "General", 0, 0, true)]
[Guid(PackageGuidString)]
public sealed class PlasmaBuildPackage : AsyncPackage
{
    public const string PackageGuidString = "2B315D14-5C8F-4D7E-BD89-A8A76926EC1F";
    private IVsRegisterPriorityCommandTarget? _commandTargetRegistry;
    private uint _commandTargetCookie;

    internal object GetOptionsPage() => GetDialogPage(typeof(PlasmaBuildOptionsPage));

    protected override async Task InitializeAsync(CancellationToken cancellationToken, IProgress<ServiceProgressData> progress)
    {
        await JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);

        var dte = await GetRequiredServiceAsync<DTE2>(typeof(SDTE));
        var solution = await GetRequiredServiceAsync<IVsSolution>(typeof(SVsSolution));
        var buildManager = await GetRequiredServiceAsync<IVsSolutionBuildManager2>(typeof(SVsSolutionBuildManager));
        var debugger = await GetRequiredServiceAsync<IVsDebugger>(typeof(SVsShellDebugger));
        var outputWindow = await GetRequiredServiceAsync<IVsOutputWindow>(typeof(SVsOutputWindow));
        var statusbar = await GetRequiredServiceAsync<IVsStatusbar>(typeof(SVsStatusbar));
        _commandTargetRegistry = await GetRequiredServiceAsync<IVsRegisterPriorityCommandTarget>(typeof(SVsRegisterPriorityCommandTarget));

        var output = new PlasmaBuildOutput(outputWindow, statusbar);
        var coordinator = new LaunchCoordinator(this, dte, solution, buildManager, debugger, output);
        var filter = new LaunchCommandFilter(coordinator);
        Microsoft.VisualStudio.ErrorHandler.ThrowOnFailure(
            _commandTargetRegistry.RegisterPriorityCommandTarget(0, filter, out _commandTargetCookie));
    }

    private async Task<T> GetRequiredServiceAsync<T>(Type serviceType) where T : class
    {
        var service = await GetServiceAsync(serviceType) as T;
        return service ?? throw new InvalidOperationException($"Visual Studio service '{serviceType.Name}' is unavailable.");
    }

    protected override void Dispose(bool disposing)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        if (_commandTargetRegistry is not null && _commandTargetCookie != 0)
        {
            _commandTargetRegistry.UnregisterPriorityCommandTarget(_commandTargetCookie);
            _commandTargetCookie = 0;
        }

        base.Dispose(disposing);
    }
}
