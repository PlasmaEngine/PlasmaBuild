// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#pragma once

#include <UiBase/UiString.h>

/// Where the Workbench finds the PlasmaBuild CLI, and the command lines it runs. Nothing here starts a process, so it
/// is tested without one.
namespace PlasmaBuild::Workbench::Cli
{
    using Arguments = plUiArray<plUiString>;

    /// What the CLI search looks at. Tests fill it with made-up paths.
    struct SearchContext
    {
        plUiString m_sExplicitExecutable;     ///< PLASMABUILD_EXECUTABLE
        plUiString m_sApplicationDirectory;   ///< the folder PlasmaBuildUI.exe is in
        plUiString m_sInstallDirectory;       ///< PLASMA_BUILD_DIR
        plUiArray<plUiString> m_PathDirectories;
        plUiString m_sHomeDirectory;
        plUiString m_sProgramFiles;           ///< usually C:/Program Files
        plUiFunction<bool(plUiStringView)> m_FileExists;
        /// The subfolders of a folder whose names start with "net", for the CLI built in a development checkout.
        plUiFunction<void(plUiStringView, plUiArray<plUiString>&)> m_ListFrameworkFolders;
    };

    /// The order the CLI is looked for in:
    /// 1. PLASMABUILD_EXECUTABLE
    /// 2. beside the Workbench (the installed layout)
    /// 3. a CLI built in this repository, newest .NET first, Debug before Release
    /// 4. PLASMA_BUILD_DIR, then PATH, then the dotnet tool folder and Program Files
    /// Returns an empty string when there is none.
    plUiString FindCli(const SearchContext& context);

    /// The program and arguments that run the CLI: a .dll runs through dotnet.
    void MakeInvocation(plUiStringView sCliPath, const Arguments& arguments, plUiString& out_sProgram, Arguments& out_arguments);

    /// One command line as a user would type it, quoting arguments with spaces.
    plUiString CommandLine(plUiStringView sProgram, const Arguments& arguments);

    Arguments Inspect(plUiStringView sPlatform, plUiStringView sArchitecture, plUiStringView sConfiguration);
    Arguments PlatformsList();

    struct BuildOptions
    {
        bool m_bRebuild = false;
        plUiString m_sTarget;
        plUiString m_sPlatform;
        plUiString m_sArchitecture;
        plUiString m_sConfiguration;
        std::uint32_t m_uiJobs = 0;          ///< 0 lets the CLI choose
        plUiString m_sCoordinator;        ///< distribute to this coordinator when set
        plUiString m_sResultJsonPath;     ///< --result-json, when set
        plUiString m_sTracePath;          ///< --trace, when set
    };

    Arguments Build(const BuildOptions& options);
    Arguments Clean(plUiStringView sTarget, plUiStringView sPlatform, plUiStringView sConfiguration);

    /// Lists the generators; see Generators.h for running one.
    Arguments GeneratorsList();

    /// kind is "module", "target" or "workspace"; type is a module or target type, or empty. related lists the
    /// targets a module joins, or the modules a target lists.
    Arguments Create(plUiStringView sKind, plUiStringView sName, plUiStringView sFolder, plUiStringView sType, const plUiArray<plUiString>& related, bool bJson);

    Arguments CoordinatorStatus(plUiStringView sAddress);
    Arguments CoordinatorStart(std::uint16_t uiPort, plUiStringView sCachePath);

    /// Letters, digits and underscores, not starting with a digit: the name becomes a C# class.
    bool IsValidIdentifier(plUiStringView sName);
}
