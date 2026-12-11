using System;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.Shell;

namespace PlasmaBuild.VisualStudio;

internal sealed class LaunchCommandFilter : IOleCommandTarget
{
    private readonly LaunchCoordinator _coordinator;

    internal LaunchCommandFilter(LaunchCoordinator coordinator)
    {
        _coordinator = coordinator;
    }

    public int QueryStatus(ref Guid commandGroup, uint commandCount, OLECMD[] commands, IntPtr commandText)
    {
        return (int)Microsoft.VisualStudio.OLE.Interop.Constants.OLECMDERR_E_NOTSUPPORTED;
    }

    public int Exec(ref Guid commandGroup, uint commandId, uint commandExecOption, IntPtr input, IntPtr output)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        if (commandGroup != VSConstants.GUID_VSStandardCommandSet97)
        {
            return (int)Microsoft.VisualStudio.OLE.Interop.Constants.OLECMDERR_E_NOTSUPPORTED;
        }

        if (commandId == (uint)VSConstants.VSStd97CmdID.Start)
        {
            return _coordinator.TryStart(debug: true)
                ? VSConstants.S_OK
                : (int)Microsoft.VisualStudio.OLE.Interop.Constants.OLECMDERR_E_NOTSUPPORTED;
        }

        if (commandId == (uint)VSConstants.VSStd97CmdID.StartNoDebug)
        {
            return _coordinator.TryStart(debug: false)
                ? VSConstants.S_OK
                : (int)Microsoft.VisualStudio.OLE.Interop.Constants.OLECMDERR_E_NOTSUPPORTED;
        }

        return (int)Microsoft.VisualStudio.OLE.Interop.Constants.OLECMDERR_E_NOTSUPPORTED;
    }
}
