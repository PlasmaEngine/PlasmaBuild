using System;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;

namespace PlasmaBuild.VisualStudio;

internal sealed class PlasmaBuildOutput
{
    private static readonly Guid PaneGuid = new("F9206631-0FDB-40DA-B043-0EC8D5994D28");
    private readonly IVsOutputWindowPane _pane;
    private readonly IVsStatusbar _statusbar;
    private uint _progressCookie;

    internal PlasmaBuildOutput(IVsOutputWindow outputWindow, IVsStatusbar statusbar)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        var paneGuid = PaneGuid;
        ErrorHandler.ThrowOnFailure(outputWindow.CreatePane(ref paneGuid, "PlasmaBuild", 1, 1));
        ErrorHandler.ThrowOnFailure(outputWindow.GetPane(ref paneGuid, out _pane));
        _statusbar = statusbar;
    }

    internal void Activate()
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        _pane.Activate();
    }

    internal void WriteLine(string message)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        _pane.OutputStringThreadSafe(message + Environment.NewLine);
    }

    internal void SetStatus(string message)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        _statusbar.SetText(message);
    }

    internal void SetProgress(string message, uint completed, uint total)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        _statusbar.Progress(ref _progressCookie, 1, message, completed, total);
    }

    internal void ClearStatus()
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        if (_progressCookie != 0)
        {
            _statusbar.Progress(ref _progressCookie, 0, string.Empty, 0, 0);
            _progressCookie = 0;
        }
        _statusbar.SetText(string.Empty);
    }
}
