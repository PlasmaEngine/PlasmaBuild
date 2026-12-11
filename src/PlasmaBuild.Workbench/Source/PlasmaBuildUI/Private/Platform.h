// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#pragma once

#include <UiBase/UiString.h>

/// The few Windows calls the Workbench makes itself, kept out of the other files so windows.h stays here.
namespace PlasmaBuild::Workbench::Platform
{
    /// Whether Windows is set to light app colours.
    bool SystemUsesLightTheme();

    plUiString HostName();

    /// The local time as "2026-12-09T10:00:00", the format the Qt Workbench stored in the history.
    plUiString LocalIsoTime();

    /// Seconds since a time in that format, or a negative value when it cannot be read.
    double SecondsSince(plUiStringView sIsoLocalTime);

    /// Starts a command line without waiting for it and without a console window.
    bool LaunchDetached(plUiStringView sCommandLine, plUiStringView sWorkingDirectory);

    /// Flashes the taskbar button until the window comes to the front.
    void FlashTaskbar(void* pWindowHandle);

    /// Last write time in 100 ns units, or 0 when the file does not exist.
    std::uint64_t FileWriteTime(plUiStringView sPath);

    /// The time now, in the units of FileWriteTime.
    std::uint64_t NowFileTime();

    /// Subfolders of a folder.
    void ListFolders(plUiStringView sFolder, plUiArray<plUiString>& out_names);

    /// Files and folders of a folder, sorted, folders first.
    void ListFolder(plUiStringView sFolder, plUiArray<plUiString>& out_names, plUiArray<bool>& out_isFolder);

    /// The newest rider64.exe in the usual places, or empty.
    plUiString FindRider();
}
