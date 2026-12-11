namespace PlasmaBuild.VisualStudio;

internal enum BuildCompletionGate
{
    Continue,
    FailedOrCancelled,
    MissingOutput
}

internal static class LaunchWorkflowRules
{
    // VSSOLNBUILDUPDATEFLAGS.SBF_OPERATION_BUILD. Keep the VS SDK type out of
    // this policy class so the workflow rules remain independently testable.
    internal const uint BuildOperation = 65_536;

    internal static bool IsSuccessfulUpdate(bool succeeded, bool cancelled) =>
        succeeded && !cancelled;

    internal static bool CanBegin(bool operationActive, bool buildManagerBusy) =>
        !operationActive && !buildManagerBusy;

    internal static BuildCompletionGate EvaluateBuild(bool succeeded, bool outputExists)
    {
        if (!succeeded)
        {
            return BuildCompletionGate.FailedOrCancelled;
        }

        return outputExists
            ? BuildCompletionGate.Continue
            : BuildCompletionGate.MissingOutput;
    }

    internal static uint SelectLaunchFlags(bool debug, uint noDebugFlag) =>
        debug ? 0u : noDebugFlag;
}
