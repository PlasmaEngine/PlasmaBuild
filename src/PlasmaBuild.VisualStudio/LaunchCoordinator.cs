using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using EnvDTE;
using EnvDTE80;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;

namespace PlasmaBuild.VisualStudio;

internal sealed class LaunchCoordinator
{
    private readonly PlasmaBuildPackage _package;
    private readonly DTE2 _dte;
    private readonly IVsSolution _solution;
    private readonly IVsSolutionBuildManager2 _buildManager;
    private readonly IVsDebugger _debugger;
    private readonly PlasmaBuildOutput _output;
    private readonly LaunchProjectResolver _resolver = new();
    private bool _operationActive;

    internal LaunchCoordinator(
        PlasmaBuildPackage package,
        DTE2 dte,
        IVsSolution solution,
        IVsSolutionBuildManager2 buildManager,
        IVsDebugger debugger,
        PlasmaBuildOutput output)
    {
        _package = package;
        _dte = dte;
        _solution = solution;
        _buildManager = buildManager;
        _debugger = debugger;
        _output = output;
    }

    internal bool TryStart(bool debug)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        var options = (PlasmaBuildOptionsPage)_package.GetOptionsPage();
        if (!options.BuildBeforeRun || !IsDesignMode())
        {
            return false;
        }

        var resolution = _resolver.Resolve(_dte);
        if (!resolution.IsPlasmaBuild)
        {
            return false;
        }

        if (!LaunchWorkflowRules.CanBegin(_operationActive, buildManagerBusy: false))
        {
            _output.WriteLine("PlasmaBuild: warning PBVS1002: A build-before-run operation is already active.");
            _output.Activate();
            return true;
        }

        _operationActive = true;
        _package.JoinableTaskFactory.RunAsync(async () =>
        {
            try
            {
                await RunAsync(resolution, debug);
            }
            catch (Exception exception)
            {
                await _package.JoinableTaskFactory.SwitchToMainThreadAsync();
                ReportError("PBVS1008", $"The build-before-run operation failed unexpectedly: {exception.Message}");
            }
            finally
            {
                await _package.JoinableTaskFactory.SwitchToMainThreadAsync();
                _operationActive = false;
                _output.ClearStatus();
            }
        }).FileAndForget("PlasmaBuild/BuildBeforeRun");
        return true;
    }

    private bool IsDesignMode()
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        var modes = new DBGMODE[1];
        ErrorHandler.ThrowOnFailure(_debugger.GetMode(modes));
        return modes[0] == DBGMODE.DBGMODE_Design;
    }

    private async Task RunAsync(LaunchResolution resolution, bool debug)
    {
        await _package.JoinableTaskFactory.SwitchToMainThreadAsync();

        if (resolution.Project is null)
        {
            ReportError(resolution.ErrorCode ?? "PBVS1001", resolution.ErrorMessage ?? "Unable to resolve the PlasmaBuild launcher.");
            return;
        }

        var buildManagerBusy = _buildManager.QueryBuildManagerBusy(out var busy) == VSConstants.S_OK && busy != 0;
        if (!LaunchWorkflowRules.CanBegin(operationActive: false, buildManagerBusy))
        {
            ReportError("PBVS1002", "Visual Studio is already building. Wait for it to finish, then start again.");
            return;
        }

        var project = resolution.Project;
        var buildHierarchy = GetHierarchy(project.BuildProject);
        var buildConfiguration = GetActiveConfiguration(buildHierarchy);
        if (buildHierarchy is null || buildConfiguration is null)
        {
            ReportError("PBVS1001", $"Unable to load the active configuration for '{project.BuildProject.Name}'.");
            return;
        }

        _output.Activate();
        _output.WriteLine($"PlasmaBuild: Building {project.Target} for {project.TargetPlatform} before {(debug ? "debugging" : "running")}.");
        _output.WriteLine("PlasmaBuild: Use Build > Cancel to cancel the operation; cancelled builds are never launched.");
        _output.SetStatus($"PlasmaBuild: Building {project.Target}...");
        var progressTotal = project.DeployWithVisualStudio ? 3u : 2u;
        _output.SetProgress($"PlasmaBuild: Building {project.Target}...", 0, progressTotal);

        try
        {
            ErrorHandler.ThrowOnFailure(_buildManager.SaveDocumentsBeforeBuild(
                buildHierarchy,
                VSConstants.VSITEMID_ROOT,
                0));
        }
        catch (Exception exception)
        {
            ReportError(
                "PBVS1009",
                $"Visual Studio could not save the modified project documents before building '{project.Target}': {exception.Message}");
            return;
        }

        var buildSucceeded = await RunUpdateAsync(
            buildHierarchy,
            buildConfiguration,
            (VSSOLNBUILDUPDATEFLAGS)LaunchWorkflowRules.BuildOperation);
        var buildGate = LaunchWorkflowRules.EvaluateBuild(
            buildSucceeded,
            !string.IsNullOrWhiteSpace(project.OutputPath) && File.Exists(project.OutputPath));
        if (buildGate == BuildCompletionGate.FailedOrCancelled)
        {
            ReportError("PBVS1003", $"The PlasmaBuild build for '{project.Target}' failed or was cancelled. Launch was stopped.");
            return;
        }

        if (buildGate == BuildCompletionGate.MissingOutput)
        {
            ReportError("PBVS1004", $"The build succeeded but did not produce the expected output '{project.OutputPath}'. Launch was stopped.");
            return;
        }

        var launchHierarchy = GetHierarchy(project.LaunchProject);
        var launchConfiguration = GetActiveConfiguration(launchHierarchy);
        if (launchHierarchy is null || launchConfiguration is null)
        {
            ReportError("PBVS1001", $"Unable to load the launch configuration for '{project.LaunchProject.Name}'.");
            return;
        }

        if (project.DeployWithVisualStudio)
        {
            _output.WriteLine($"PlasmaBuild: Deploying {Path.GetFileName(project.OutputPath)} with Visual Studio.");
            _output.SetStatus($"PlasmaBuild: Deploying {project.Target}...");
            _output.SetProgress($"PlasmaBuild: Deploying {project.Target}...", 1, progressTotal);
            var deploySucceeded = await RunUpdateAsync(
                launchHierarchy,
                launchConfiguration,
                VSSOLNBUILDUPDATEFLAGS.SBF_OPERATION_DEPLOY);
            if (!deploySucceeded)
            {
                ReportError("PBVS1005", $"Visual Studio deployment for '{project.Target}' failed or was cancelled. Launch was stopped.");
                return;
            }
        }

        ErrorHandler.ThrowOnFailure(_buildManager.set_StartupProject(launchHierarchy));
        _output.WriteLine($"PlasmaBuild: Launching {project.OutputPath}{(debug ? " with debugging" : " without debugging")}.");
        _output.SetStatus($"PlasmaBuild: Launching {project.Target}...");
        _output.SetProgress($"PlasmaBuild: Launching {project.Target}...", progressTotal - 1, progressTotal);

        var launchFlags = LaunchWorkflowRules.SelectLaunchFlags(
            debug,
            (uint)__VSDBGLAUNCHFLAGS.DBGLAUNCH_NoDebug);
        var launchResult = _buildManager.DebugLaunch(launchFlags);
        if (ErrorHandler.Failed(launchResult))
        {
            ReportError("PBVS1007", $"Visual Studio could not launch '{project.OutputPath}' (HRESULT 0x{launchResult:X8}).");
        }
    }

    private async Task<bool> RunUpdateAsync(
        IVsHierarchy hierarchy,
        IVsProjectCfg configuration,
        VSSOLNBUILDUPDATEFLAGS operation)
    {
        await _package.JoinableTaskFactory.SwitchToMainThreadAsync();

        var updateEvents = new BuildUpdateEvents();
        ErrorHandler.ThrowOnFailure(_buildManager.AdviseUpdateSolutionEvents(updateEvents, out var cookie));
        try
        {
            var result = _buildManager.StartUpdateSpecificProjectConfigurations(
                1,
                new[] { hierarchy },
                new IVsCfg[] { configuration },
                null,
                null,
                null,
                (uint)operation,
                0);
            if (ErrorHandler.Failed(result))
            {
                Marshal.ThrowExceptionForHR(result);
            }

            return await updateEvents.Completion;
        }
        finally
        {
            await _package.JoinableTaskFactory.SwitchToMainThreadAsync();
            _buildManager.UnadviseUpdateSolutionEvents(cookie);
        }
    }

    private IVsHierarchy? GetHierarchy(Project project)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        return ErrorHandler.Succeeded(_solution.GetProjectOfUniqueName(project.UniqueName, out var hierarchy))
            ? hierarchy
            : null;
    }

    private IVsProjectCfg? GetActiveConfiguration(IVsHierarchy? hierarchy)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        if (hierarchy is null)
        {
            return null;
        }

        var configurations = new IVsProjectCfg[1];
        return ErrorHandler.Succeeded(_buildManager.FindActiveProjectCfg(IntPtr.Zero, IntPtr.Zero, hierarchy, configurations))
            ? configurations[0]
            : null;
    }

    private void ReportError(string code, string message)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        _output.WriteLine($"PlasmaBuild: error {code}: {message}");
        _output.SetStatus($"PlasmaBuild: {message}");
        _output.Activate();
    }

    private sealed class BuildUpdateEvents : IVsUpdateSolutionEvents
    {
        private readonly TaskCompletionSource<bool> _completion = new();

        internal Task<bool> Completion => _completion.Task;

        public int UpdateSolution_Begin(ref int cancelUpdate) => VSConstants.S_OK;

        public int UpdateSolution_Done(int succeeded, int modified, int cancelCommand)
        {
            _completion.TrySetResult(LaunchWorkflowRules.IsSuccessfulUpdate(succeeded != 0, cancelCommand != 0));
            return VSConstants.S_OK;
        }

        public int UpdateSolution_StartUpdate(ref int cancelUpdate) => VSConstants.S_OK;

        public int UpdateSolution_Cancel()
        {
            _completion.TrySetResult(false);
            return VSConstants.S_OK;
        }

        public int OnActiveProjectCfgChange(IVsHierarchy hierarchy) => VSConstants.S_OK;
    }
}
