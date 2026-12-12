// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#include "Workbench.h"

#include "Platform.h"

#include <PlasmaBuildUIModel/Format.h>
#include <PlasmaBuildUIModel/QtSettingsImport.h>
#include <PlasmaBuildUIModel/SyntaxHighlight.h>
#include <PlasmaBuildUIModel/Text.h>
#include <UiBase/UiFile.h>
#include <UiBase/UiMath.h>
#include <UiBase/UiString.h>
#include <UiPlatformWin32/UiPlatformShell.h>
#include <UiPlatformWin32/UiPlatformWindow.h>

#include <fstream>
#include <thread>

namespace PlasmaBuild::Workbench
{
    namespace
    {
        plUiString CleanPath(plUiStringView sPath)
        {
            plUiString path(sPath);
            Text::Trim(path, " \t\"");
            plUiPath::MakeClean(path);
            Text::TrimRight(path, "/");
            return path;
        }

        bool ReadTextFile(plUiStringView sPath, plUiString& out_sText)
        {
            out_sText.clear();
            if (plUiFile::ReadText(sPath, out_sText).Failed())
            {
                return false;
            }

            // The text ends at the first NUL, as it did when it was read as a C string.
            out_sText.resize(plUiStringView(out_sText.c_str()).size());
            return true;
        }

        constexpr float kTickSeconds = 0.1f;
        constexpr double kCoordinatorPollSeconds = 1.5;
        constexpr double kCoordinatorTimeoutSeconds = 3.5;
        constexpr double kToastSeconds = 6.0;
    }

    Workbench::Workbench(plUiApp& ref_app, const Options& options)
        : m_App(ref_app)
        , m_Options(options)
        , m_BuildProcess(ref_app.GetTaskQueue())
        , m_InspectProcess(ref_app.GetTaskQueue())
        , m_PlatformsProcess(ref_app.GetTaskQueue())
        , m_GeneratorsProcess(ref_app.GetTaskQueue())
        , m_CoordinatorStatusProcess(ref_app.GetTaskQueue())
        , m_CoordinatorProcess(ref_app.GetTaskQueue())
        , m_CreateProcess(ref_app.GetTaskQueue())
        , m_Watcher(ref_app.GetTaskQueue())
    {
        m_Palette = MakePalette(false);
        m_Log.SetDefaultRules();
        m_Log.SetMaxLines(200000);
        m_CoordinatorLog.SetMaxLines(5000);
        // The source pane is coloured by HighlightToAnsi(), which also drops any escapes of the file's own.
        m_Source.SetParseAnsi(true);

        m_BuildProcess.SetLineCallback(std::bind_front(&Workbench::OnBuildLine, this));
        m_BuildProcess.SetFinishedCallback(std::bind_front(&Workbench::OnBuildFinished, this));

        m_InspectProcess.SetLineCallback([this](plUiStringView sLine, bool bStdErr)
        { (bStdErr ? m_sInspectError : m_sInspectOutput) += plUiString8::Concat(sLine, "\n"); });
        m_InspectProcess.SetFinishedCallback(std::bind_front(&Workbench::OnInspectFinished, this));

        m_PlatformsProcess.SetLineCallback([this](plUiStringView sLine, bool bStdErr)
        {
            if (!bStdErr)
                m_sPlatformsOutput += plUiString8::Concat(sLine, "\n");
        });
        m_PlatformsProcess.SetFinishedCallback(std::bind_front(&Workbench::OnPlatformsFinished, this));

        // Until the CLI lists its generators, and for a CLI that cannot, the ones every CLI has had.
        DefaultGenerators(m_Generators);
        m_GeneratorsProcess.SetLineCallback([this](plUiStringView sLine, bool bStdErr)
        {
            if (!bStdErr)
                m_sGeneratorsOutput += plUiString8::Concat(sLine, "\n");
        });
        m_GeneratorsProcess.SetFinishedCallback(std::bind_front(&Workbench::OnGeneratorsFinished, this));

        m_CoordinatorStatusProcess.SetLineCallback([this](plUiStringView sLine, bool bStdErr)
        {
            if (!bStdErr)
                m_sCoordinatorStatusOutput += plUiString8::Concat(sLine, "\n");
        });
        m_CoordinatorStatusProcess.SetFinishedCallback(std::bind_front(&Workbench::OnCoordinatorStatusFinished, this));

        m_CoordinatorProcess.SetLineCallback([this](plUiStringView sLine, bool)
        { m_CoordinatorLog.AddLine(sLine); });
        m_CoordinatorProcess.SetFinishedCallback(std::bind_front(&Workbench::OnCoordinatorFinished, this));

        m_CreateProcess.SetLineCallback([this](plUiStringView sLine, bool)
        { m_sCreateOutput += plUiString8::Concat(sLine, "\n"); });
        m_CreateProcess.SetFinishedCallback(std::bind_front(&Workbench::OnCreateFinished, this));

        m_Watcher.SetChangesCallback(std::bind_front(&Workbench::OnProjectFilesChanged, this));
    }

    Workbench::~Workbench()
    {
        if (m_uiTickTimer != 0)
        {
            m_App.RemoveTimer(m_uiTickTimer);
        }

        m_Watcher.Stop();
        for (plUiProcess* pProcess : {&m_BuildProcess, &m_InspectProcess, &m_PlatformsProcess, &m_GeneratorsProcess, &m_CoordinatorStatusProcess, &m_CoordinatorProcess, &m_CreateProcess})
        {
            pProcess->SetLineCallback({});
            pProcess->SetFinishedCallback({});
            if (pProcess->IsRunning())
            {
                pProcess->Cancel();
            }
        }
    }

    double Workbench::Now() const
    {
        return m_App.GetTimeSeconds();
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Start

    void Workbench::Start()
    {
        m_sHostName = Platform::HostName();
        m_Build.m_sLocalAgentName = m_sHostName;

        if (!m_Options.m_sSettingsFolder.empty())
        {
            plUiString path(plUiString8::Concat(m_Options.m_sSettingsFolder, "/Settings.json"));
            plUiPath::MakeClean(path);
            m_App.GetSettings().Load(path).IgnoreResult();
        }

        LoadSettings();
        if (!m_Options.m_sTheme.empty())
        {
            plUiString theme(m_Options.m_sTheme);
            Text::ToLower(theme);
            m_sThemeSetting = theme;
        }

        ApplyTheme();
        FindCli();
        RegisterActions();

        plUiString sProject(m_Options.m_sProject);
        if (sProject.empty())
        {
            sProject = m_App.GetSettings().GetString("lastProject");
        }

        if (!sProject.empty() && plUiFile::ExistsDirectory(sProject))
        {
            OpenProject(sProject);
        }

        SelectScreen(m_sProjectPath.empty() ? Screen::Start : Screen::Build);

        if (!m_Options.m_sScreen.empty())
        {
            const plUiStringView sScreen = m_Options.m_sScreen;
            SelectScreen(sScreen == "project" ? Screen::Project : sScreen == "coordinator" ? Screen::Coordinator : sScreen == "settings" ? Screen::Settings
                         : sScreen == "start"   ? Screen::Start
                                                 : Screen::Build);
        }

        if (!m_Options.m_sReplay.empty())
        {
            ReplayLog(m_Options.m_sReplay, m_Options.m_uiPaceMs);
        }
        else if (!m_Options.m_sRun.empty())
        {
            // Started once the rules are read (OnInspectFinished).
        }

        if (!m_Options.m_sShow.empty())
        {
            const plUiStringView sShow = m_Options.m_sShow;
            if (sShow == "palette")
                OpenPalette();
            else if (sShow == "ide" || sShow == "generate" || sShow == "generating" || sShow == "newmodule" || sShow == "newtarget" || sShow == "newworkspace")
                m_bShowSheetPending = true; // these need the rules; OnInspectFinished opens them
            else if (sShow == "newproject")
                OpenSheet(Sheet::NewProject);
            else if (sShow == "files")
            {
                m_uiExplorerMode = 1;
                SelectScreen(Screen::Project);
            }
            else if (sShow == "problems")
                m_uiBuildTab = 0;
            else if (sShow == "actions")
                m_uiBuildTab = 1;
            else if (sShow == "output")
                m_uiBuildTab = 2;
            else if (sShow == "history")
                m_uiBuildTab = 3;
        }

        if (!m_Options.m_sCoordinatorStatus.empty())
        {
            plUiString text;
            if (ReadTextFile(m_Options.m_sCoordinatorStatus, text))
            {
                m_Coordinator = ReadCoordinatorStatus(text, true);
                for (std::uint32_t i = 0; i < 24 && m_Coordinator.HitRate() >= 0.0; ++i)
                    m_HitHistory.push_back(static_cast<float>(m_Coordinator.HitRate()) * (0.55f + 0.45f * (i + 1) / 24.0f));
            }
            else
            {
                Toast(plUiString8::Concat("Could not read ", m_Options.m_sCoordinatorStatus, "."), ToastKind::Error);
            }
        }

        m_uiTickTimer = m_App.AddTimer(kTickSeconds, true, std::bind_front(&Workbench::OnTick, this));
        m_bStarted = true;
        OnTick();
    }

    void Workbench::RegisterActions()
    {
        m_Actions.Add("build", "Build", plUiShortcut(plUiKey::F7), [this]() { StartOperation("Build"); });
        m_Actions.Add("rebuild", "Rebuild from scratch", plUiShortcut(plUiKey::B, plUiModifiers::Ctrl() | plUiModifiers::Shift()), [this]() { StartOperation("Rebuild"); });
        m_Actions.Add("cancel", "Cancel", plUiShortcut(plUiKey::F5, plUiModifiers::Shift()), [this]() { CancelOperation(); });
        m_Actions.Add("refresh", "Read the rules again", plUiShortcut(plUiKey::F5), [this]() {
            RefreshProject();
            Toast("Reading the rules again.");
        });
        m_Actions.Add("palette", "Command palette", plUiShortcut(plUiKey::K, plUiModifiers::Ctrl()), [this]() { OpenPalette(); });
        m_Actions.Add("open", "Open a project", plUiShortcut(plUiKey::O, plUiModifiers::Ctrl()), [this]() { ChooseProject(); });
        m_Actions.Add("ide", "Open in IDE", plUiShortcut(plUiKey::O, plUiModifiers::Ctrl() | plUiModifiers::Shift()), [this]() { OpenSheet(Sheet::OpenInIde); });
        m_Actions.Add("generate", "Generate project files", plUiShortcut(plUiKey::G, plUiModifiers::Ctrl() | plUiModifiers::Shift()), [this]() { OpenSheet(Sheet::ProjectFiles); });
        m_Actions.Add("screen.build", "Build screen", plUiShortcut(plUiKey::Key1, plUiModifiers::Ctrl()), [this]() { SelectScreen(Screen::Build); });
        m_Actions.Add("screen.project", "Project screen", plUiShortcut(plUiKey::Key2, plUiModifiers::Ctrl()), [this]() { SelectScreen(Screen::Project); });
        m_Actions.Add("screen.coordinator", "Coordinator screen", plUiShortcut(plUiKey::Key3, plUiModifiers::Ctrl()), [this]() { SelectScreen(Screen::Coordinator); });
        m_Actions.Add("screen.settings", "Settings", plUiShortcut(plUiKey::Comma, plUiModifiers::Ctrl()), [this]() { SelectScreen(Screen::Settings); });
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Settings

    void Workbench::LoadSettings()
    {
        ImportQtSettings();

        plUiAppSettings& settings = m_App.GetSettings();
        m_sThemeSetting = settings.GetString("theme", "dark");
        m_iJobs = static_cast<std::int32_t>(plUiMath::Clamp<std::int64_t>(settings.GetInt("jobs", static_cast<std::int64_t>(plUiMath::Max(1u, std::thread::hardware_concurrency()))), 1, 512));
        m_bFollowBuild = settings.GetBool("followBuild", true);
        m_sExecutor = settings.GetString("executor", "Local");
        m_sEditorCommand = settings.GetString("editorCommand");
        m_sCoordinatorAddress = NormalizeCoordinatorAddress(settings.GetString("coordinatorAddress"));
        m_CoordinatorAddressEdit.SetText(m_sCoordinatorAddress);
        m_SettingsAddressEdit.SetText(m_sCoordinatorAddress);
        m_EditorEdit.SetText(m_sEditorCommand);
    }

    void Workbench::ImportQtSettings()
    {
        plUiAppSettings& settings = m_App.GetSettings();
        if (settings.GetBool("qtSettingsImported"))
        {
            return;
        }

        plUiArray<QtSettings::Value> values;
        if (QtSettings::Read(values))
        {
            for (const QtSettings::Value& value : values)
            {
                if (value.m_sKey == "geometry" || value.m_Values.empty())
                {
                    continue;
                }

                if (value.m_sKey == "recentProjects")
                {
                    plUiString joined;
                    for (const plUiString& sPath : value.m_Values)
                    {
                        joined += plUiString8::Concat(joined.empty() ? "" : "\n", sPath);
                    }

                    settings.SetString("recentProjects", joined);
                }
                else if (value.m_sKey == "jobs")
                {
                    plUiString text(value.Text());
                    settings.SetInt("jobs", atoi(text.data()));
                }
                else if (value.Text() == "true" || value.Text() == "false")
                {
                    settings.SetBool(value.m_sKey, value.Text() == "true");
                }
                else
                {
                    settings.SetString(value.m_sKey, value.Text());
                }
            }
        }

        settings.SetBool("qtSettingsImported", true);
        settings.SaveIfModified().IgnoreResult();
    }

    plUiString Workbench::ProjectSetting(plUiStringView sName) const
    {
        return QtSettings::ProjectKey(m_sProjectPath, sName);
    }

    void Workbench::SaveSelection()
    {
        plUiAppSettings& settings = m_App.GetSettings();
        settings.SetString("executor", m_sExecutor);
        settings.SetInt("jobs", m_iJobs);
        if (!m_sProjectPath.empty())
        {
            settings.SetString(ProjectSetting("target"), m_sTarget);
            settings.SetString(ProjectSetting("platform"), m_sPlatform);
            settings.SetString(ProjectSetting("architecture"), m_sArchitecture);
            settings.SetString(ProjectSetting("configuration"), m_sConfiguration);
        }

        settings.SaveIfModified().IgnoreResult();
    }

    void Workbench::LoadProjectSettings()
    {
        const plUiAppSettings& settings = m_App.GetSettings();
        m_sTarget = settings.GetString(ProjectSetting("target"));
        m_sPlatform = settings.GetString(ProjectSetting("platform"));
        m_sArchitecture = settings.GetString(ProjectSetting("architecture"));
        m_sConfiguration = settings.GetString(ProjectSetting("configuration"));
        m_sGenerateKind = settings.GetString(ProjectSetting("generateKind"));
        m_sGenerateName = settings.GetString(ProjectSetting("generateName"));
        m_sGenerateIde = settings.GetString(ProjectSetting("generateIde"));
        m_SheetGenerators.clear();
        const plUiString sTicked(settings.GetString(ProjectSetting("generateSet")));
        plUiSmallArray<plUiStringView, 8> ticked;
        plUiSplit(plUiStringView(sTicked), ticked, {","});
        for (plUiStringView sId : ticked)
            m_SheetGenerators.emplace_back(sId);
        ReadHistory(settings.GetString(ProjectSetting("history")), m_History);
    }

    void Workbench::SaveHistory()
    {
        if (!m_sProjectPath.empty())
        {
            m_App.GetSettings().SetString(ProjectSetting("history"), WriteHistory(m_History));
            m_App.GetSettings().SaveIfModified().IgnoreResult();
        }
    }

    void Workbench::GetRecentProjects(plUiArray<plUiString>& out_projects) const
    {
        out_projects.clear();
        const plUiString sRecent(m_App.GetSettings().GetString("recentProjects"));
        plUiSmallArray<plUiStringView, 16> parts;
        plUiSplit(sRecent, parts, {"\n"});
        for (plUiStringView sPart : parts)
        {
            out_projects.emplace_back(sPart);
        }
    }

    void Workbench::RememberRecent(plUiStringView sPath)
    {
        plUiArray<plUiString> recent;
        GetRecentProjects(recent);
        for (std::uint32_t i = static_cast<std::uint32_t>(recent.size()); i-- > 0;)
        {
            if (plUiString8::IsEqualNoCase(recent[i], sPath))
            {
                recent.erase(recent.begin() + i);
            }
        }

        recent.insert(recent.begin(), plUiString(sPath));
        if (recent.size() > 10)
        {
            recent.resize(10);
        }

        plUiString joined;
        for (const plUiString& sRecent : recent)
        {
            joined += plUiString8::Concat(joined.empty() ? "" : "\n", sRecent);
        }

        plUiAppSettings& settings = m_App.GetSettings();
        settings.SetString("recentProjects", joined);
        settings.SetString("lastProject", sPath);
        settings.SaveIfModified().IgnoreResult();
    }

    void Workbench::ApplyTheme()
    {
        const bool bLight = m_sThemeSetting == "light" || (m_sThemeSetting == "system" && Platform::SystemUsesLightTheme());
        m_Palette = MakePalette(bLight);
        m_App.SetTheme(MakeTheme(m_Palette));
    }

    void Workbench::SetTheme(plUiStringView sTheme)
    {
        m_sThemeSetting = sTheme;
        m_App.GetSettings().SetString("theme", sTheme);
        m_App.GetSettings().SaveIfModified().IgnoreResult();
        ApplyTheme();
    }

    // -----------------------------------------------------------------------------------------------------------------
    // CLI

    void Workbench::FindCli()
    {
        Cli::SearchContext context;
        context.m_sExplicitExecutable = plUiEnvironment::GetVariable("PLASMABUILD_EXECUTABLE");
        context.m_sApplicationDirectory = plUiFile::GetApplicationDirectory();
        context.m_sInstallDirectory = plUiEnvironment::GetVariable("PLASMA_BUILD_DIR");
        context.m_sHomeDirectory = plUiEnvironment::GetVariable("USERPROFILE");
        context.m_sProgramFiles = plUiEnvironment::GetVariable("ProgramFiles");

        const plUiString sPath(plUiEnvironment::GetVariable("PATH"));
        plUiSmallArray<plUiStringView, 32> directories;
        plUiSplit(sPath, directories, {";"});
        for (plUiStringView sDirectory : directories)
        {
            context.m_PathDirectories.push_back(CleanPath(sDirectory));
        }

        context.m_FileExists = [](plUiStringView sFile)
        { return plUiFile::ExistsFile(sFile); };
        context.m_ListFrameworkFolders = [](plUiStringView sFolder, plUiArray<plUiString>& out_folders)
        {
            plUiArray<plUiString> folders;
            Platform::ListFolders(sFolder, folders);
            out_folders.clear();
            for (const plUiString& sName : folders)
            {
                if (sName.starts_with("net"))
                    out_folders.push_back(sName);
            }
        };

        // PLASMABUILD_EXECUTABLE, then a CLI beside the Workbench or built in this repository, then the one set in
        // Settings, then PATH and the usual install folders.
        plUiString found(Cli::FindCli(context));
        plUiPath::MakeClean(found);
        const bool bExplicit = !context.m_sExplicitExecutable.empty() && plUiFile::ExistsFile(context.m_sExplicitExecutable);
        const bool bBundled = !found.empty() && (plUiString8::StartsWithNoCase(found, context.m_sApplicationDirectory) || Text::ContainsNoCase(found, "PlasmaBuild.CLI/bin/"));
        m_sDiscoveredCli = bExplicit || bBundled ? plUiString(found) : plUiString();

        const plUiString sConfigured(m_App.GetSettings().GetString("cliPath"));
        if (!bExplicit && !bBundled && !sConfigured.empty() && plUiFile::ExistsFile(sConfigured))
        {
            found = sConfigured;
        }

        m_sCliPath = found;
        m_CliPathEdit.SetText(m_sCliPath);
    }

    bool Workbench::RunCli(plUiProcess& ref_process, const Cli::Arguments& arguments, plUiStringView sWorkingDirectory)
    {
        if (m_sCliPath.empty() || ref_process.IsRunning())
        {
            return false;
        }

        plUiString sProgram;
        Cli::Arguments fullArguments;
        Cli::MakeInvocation(m_sCliPath, arguments, sProgram, fullArguments);

        plUiProcessOptions options;
        options.m_sProcess = sProgram;
        for (const plUiString& sArgument : fullArguments)
        {
            options.m_Arguments.push_back(sArgument);
        }

        options.m_sWorkingDirectory = !sWorkingDirectory.empty() ? plUiString(sWorkingDirectory) : !m_sProjectPath.empty() ? m_sProjectPath : plUiFile::GetApplicationDirectory();
        options.m_bHideConsoleWindow = true;
        return ref_process.Start(options).Succeeded();
    }

    bool Workbench::IsBusy() const
    {
        return !m_sOperation.empty();
    }

    bool Workbench::IsCoordinatorStarting() const
    {
        return !m_Coordinator.m_bOnline && m_CoordinatorProcess.IsRunning();
    }

    bool Workbench::WillDistribute() const
    {
        return m_sExecutor == "Distributed" || (m_sExecutor == "Automatic" && m_Coordinator.m_uiActiveAgents > 0);
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Project

    void Workbench::ChooseProject()
    {
        plUiFileDialogDesc desc;
        desc.m_sTitle = "Open a PlasmaBuild project";
        desc.m_sInitialFolder = m_sProjectPath;
        plUiString sFolder;
        if (plUiPlatformShell::PickFolderDialog(m_App.GetWindow().GetNativeHandle(), desc, sFolder))
        {
            OpenProject(sFolder);
        }
    }

    void Workbench::OpenProject(plUiStringView sPath)
    {
        const plUiString sClean(CleanPath(sPath));
        if (!plUiFile::ExistsDirectory(sClean))
        {
            Toast(plUiString8::Concat("The folder ", sClean, " does not exist."), ToastKind::Warning);
            return;
        }

        if (IsBusy())
        {
            CancelOperation();
        }

        m_sProjectPath = sClean;
        m_Model = ProjectModel();
        m_bModelLoaded = false;
        m_sModelError.clear();
        m_Build = BuildState();
        m_Build.m_sLocalAgentName = m_sHostName;
        m_Log.Clear();
        m_sSelectedAction.clear();
        m_sSelectedKind.clear();
        m_sSelectedName.clear();
        m_sSourcePath.clear();
        m_Source.Clear();
        m_bFilesDirty = true;
        m_Platforms.clear();

        RememberRecent(m_sProjectPath);
        LoadProjectSettings();
        RefreshProject();

        m_Watcher.Start(m_sProjectPath, plUiDirectoryWatch::All).IgnoreResult();

        if (m_Screen == Screen::Start)
        {
            SelectScreen(Screen::Build);
        }
    }

    void Workbench::CloseProject()
    {
        if (IsBusy())
        {
            CancelOperation();
        }

        m_Watcher.Stop();
        m_sProjectPath.clear();
        m_Model = ProjectModel();
        m_bModelLoaded = false;
        m_Build = BuildState();
        m_History.clear();
        m_Log.Clear();
        m_App.GetSettings().SetString("lastProject", "");
        SelectScreen(Screen::Start);
    }

    void Workbench::RefreshProject()
    {
        if (m_sProjectPath.empty())
        {
            return;
        }

        if (m_sCliPath.empty())
        {
            FindCli();
        }

        if (m_sCliPath.empty())
        {
            m_sModelError = "The PlasmaBuild CLI was not found, so the rules cannot be read. Set its location in Settings.";
            return;
        }

        if (m_Platforms.empty() && !m_PlatformsProcess.IsRunning())
        {
            m_sPlatformsOutput.clear();
            RunCli(m_PlatformsProcess, Cli::PlatformsList());
        }

        if (!m_bGeneratorsFromCli && !m_GeneratorsProcess.IsRunning())
        {
            m_sGeneratorsOutput.clear();
            RunCli(m_GeneratorsProcess, Cli::GeneratorsList());
        }

        if (m_InspectProcess.IsRunning())
        {
            m_bReinspectPending = true;
            return;
        }

        m_sInspectOutput.clear();
        m_sInspectError.clear();
        m_bModelLoading = RunCli(m_InspectProcess, Cli::Inspect(m_sPlatform, m_sArchitecture, m_sConfiguration));
        m_sInspectedSelection = plUiString8::Format("{}|{}|{}", m_sPlatform, m_sArchitecture, m_sConfiguration);
        if (!m_bModelLoading)
        {
            m_sModelError = "The PlasmaBuild CLI did not start.";
        }
    }

    void Workbench::OnInspectFinished(std::int32_t iExitCode, bool bCancelled)
    {
        m_bModelLoading = false;
        if (bCancelled)
        {
            return;
        }

        if (m_bReinspectPending)
        {
            m_bReinspectPending = false;
            RefreshProject();
            return;
        }

        ProjectModel model;
        const Status status = iExitCode == 0 ? ReadProjectModel(m_sInspectOutput, model) : Status::Failure(m_sInspectError.empty() ? plUiStringView(m_sInspectOutput) : plUiStringView(m_sInspectError));
        if (status.Failed() && !m_sDiscoveredCli.empty() && !plUiString8::IsEqualNoCase(m_sDiscoveredCli, m_sCliPath))
        {
            // An older CLI set in Settings may not know how to inspect a project; the one beside the Workbench or built
            // in this repository does. Try once more with it, for this session only: the saved setting stays as the
            // user set it.
            m_sCliPath = m_sDiscoveredCli;
            m_CliPathEdit.SetText(m_sCliPath);
            Toast("The CLI set in Settings could not read the rules, so the Workbench is using the one it found for now.");
            RefreshProject();
            return;
        }

        if (status.Failed())
        {
            plUiString error(status.m_sMessage);
            Text::Trim(error, " \r\n");
            m_sModelError = error.empty() ? plUiString("The rules could not be read.") : plUiString(error);
            m_bModelLoaded = false;
            return;
        }

        m_Model = std::move(model);
        m_bModelLoaded = true;
        m_sModelError.clear();
        m_bFilesDirty = true;

        const plUiString sBefore(m_sInspectedSelection);
        NormalizeSelection();
        plUiString after;
        after = plUiString8::Format("{}|{}|{}", m_sPlatform, m_sArchitecture, m_sConfiguration);
        if (after != sBefore)
        {
            // The rules depend on the selection; read them again for the one that is now selected.
            RefreshProject();
            return;
        }

        if (m_Screen == Screen::Build && m_Model.m_Targets.empty())
        {
            SelectScreen(Screen::Project);
        }

        if (!m_Options.m_sSelect.empty())
        {
            const plUiString sSelect(m_Options.m_sSelect);
            m_Options.m_sSelect.clear();
            if (m_Model.FindWorkspace(sSelect))
                SelectRule("workspace", sSelect);
            else if (m_Model.FindTarget(sSelect))
                SelectRule("target", sSelect);
            else if (m_Model.FindModule(sSelect))
                SelectRule("module", sSelect);
        }

        if (m_bShowSheetPending)
        {
            m_bShowSheetPending = false;
            const plUiStringView sShow = m_Options.m_sShow;
            if (sShow == "generating")
            {
                // A picture of a run under way: one written, one failed, one running, the rest waiting.
                plUiArray<plUiString> ids;
                for (const GeneratorInfo& generator : m_Generators)
                {
                    if (generator.m_bAvailable && ids.size() < 5)
                        ids.push_back(generator.m_sId);
                }

                m_SheetGenerators = ids;
                m_GenerateRun.Start(ids);
                m_GenerateRun.Finish(true, 1.4);
                m_GenerateRun.AddOutput("Error: Target 'ExampleGame' references unknown module 'Physics'.");
                m_GenerateRun.Finish(false, 0.6);
            }

            OpenSheet(sShow == "ide" ? Sheet::OpenInIde : sShow == "generate" || sShow == "generating" ? Sheet::ProjectFiles : sShow == "newtarget" ? Sheet::NewTarget : sShow == "newworkspace" ? Sheet::NewWorkspace : Sheet::NewModule);
        }

        if (!m_Options.m_sRun.empty())
        {
            const plUiString sRun(m_Options.m_sRun);
            m_Options.m_sRun.clear();
            if (sRun == "generate")
            {
                // What the Project files sheet has ticked, for what it would generate for.
                OpenSheet(Sheet::ProjectFiles);
                GenerateForSelection(m_SheetGenerators);
            }
            else
            {
                StartOperation(sRun == "rebuild" ? "Rebuild" : sRun == "clean" ? "Clean" : "Build");
            }
        }
    }

    void Workbench::OnPlatformsFinished(std::int32_t iExitCode, bool bCancelled)
    {
        if (!bCancelled && iExitCode == 0)
        {
            ReadPlatforms(m_sPlatformsOutput, m_Platforms);
            NormalizeSelection();
        }
    }

    void Workbench::OnGeneratorsFinished(std::int32_t iExitCode, bool bCancelled)
    {
        // A CLI from before `generate list` fails here, and the Workbench keeps the generators every CLI has had.
        plUiArray<GeneratorInfo> generators;
        if (!bCancelled && iExitCode == 0 && ReadGenerators(m_sGeneratorsOutput, generators))
        {
            m_Generators = std::move(generators);
            m_bGeneratorsFromCli = true;
        }
    }

    void Workbench::NormalizeSelection()
    {
        const plUiString sTarget(m_sTarget);
        if (!m_Model.m_Targets.empty() && m_Model.FindTarget(m_sTarget) == nullptr)
        {
            // Prefer something that runs.
            m_sTarget = m_Model.m_Targets[0].m_sName;
            for (const TargetInfo& target : m_Model.m_Targets)
            {
                if (target.m_sType == "Executable")
                {
                    m_sTarget = target.m_sName;
                    break;
                }
            }
        }

        const TargetInfo* pTarget = m_Model.FindTarget(m_sTarget);
        auto usable = [&](plUiStringView sPlatform)
        { return pTarget == nullptr || pTarget->Supports(sPlatform); };

        if (m_sPlatform.empty() || !usable(m_sPlatform))
        {
            plUiString sChoice;
            for (const PlatformInfo& platform : m_Platforms)
            {
                if (platform.m_bIsHost && usable(platform.m_sName))
                    sChoice = platform.m_sName;
            }

            if (sChoice.empty() && usable("Windows"))
                sChoice = "Windows";

            if (sChoice.empty() && pTarget != nullptr && !pTarget->m_SupportedPlatforms.empty())
                sChoice = pTarget->m_SupportedPlatforms[0];

            if (!sChoice.empty())
                m_sPlatform = sChoice;
        }

        if (const PlatformInfo* pPlatform = FindPlatform(m_Platforms, m_sPlatform))
        {
            if (m_sArchitecture.empty() || !Contains(pPlatform->m_Architectures, m_sArchitecture))
            {
                m_sArchitecture = !pPlatform->m_sDefaultArchitecture.empty() ? pPlatform->m_sDefaultArchitecture
                                  : !pPlatform->m_Architectures.empty()      ? pPlatform->m_Architectures[0]
                                                                               : plUiString("X64");
            }
        }
        else if (m_sArchitecture.empty())
        {
            m_sArchitecture = "X64";
        }

        const plUiArray<plUiString>& configurations = m_Model.m_Capabilities.m_Configurations;
        if (m_sConfiguration.empty() || (!configurations.empty() && !Contains(configurations, m_sConfiguration)))
        {
            m_sConfiguration = Contains(configurations, "Development") || configurations.empty() ? plUiString("Development") : configurations[0];
        }

        if (sTarget != m_sTarget || m_bModelLoaded)
        {
            SaveSelection();
        }
    }

    void Workbench::SetTarget(plUiStringView sName)
    {
        m_sTarget = sName;
        NormalizeSelection();
        SaveSelection();
    }

    void Workbench::SetPlatform(plUiStringView sName)
    {
        const bool bChanged = sName != m_sPlatform;
        m_sPlatform = sName;
        m_sArchitecture.clear();
        NormalizeSelection();
        SaveSelection();
        if (bChanged)
        {
            RefreshProject();
        }
    }

    void Workbench::SetArchitecture(plUiStringView sName)
    {
        const bool bChanged = sName != m_sArchitecture;
        m_sArchitecture = sName;
        SaveSelection();
        if (bChanged)
        {
            RefreshProject();
        }
    }

    void Workbench::SetConfiguration(plUiStringView sName)
    {
        const bool bChanged = sName != m_sConfiguration;
        m_sConfiguration = sName;
        SaveSelection();
        if (bChanged)
        {
            RefreshProject();
        }
    }

    void Workbench::SetExecutor(plUiStringView sName)
    {
        m_sExecutor = sName;
        SaveSelection();
    }

    void Workbench::SetJobs(std::int32_t iJobs)
    {
        m_iJobs = plUiMath::Clamp(iJobs, 1, 512);
        SaveSelection();
    }

    void Workbench::SelectScreen(Screen screen)
    {
        if (screen != Screen::Start && screen != Screen::Settings && m_sProjectPath.empty())
        {
            screen = Screen::Start;
        }

        m_Screen = screen;
    }

    void Workbench::OnProjectFilesChanged(plUiSpan<const plUiDirectoryChange> changes)
    {
        bool bRulesChanged = false;
        for (const plUiDirectoryChange& change : changes)
        {
            // Paths are relative to the project with '/' between parts; the leading '/' lets the filters match top-level folders.
            const plUiString sRooted = plUiString8::Concat("/", change.m_sPath);
            const plUiStringView sPath = change.m_sPath;
            if (Text::ContainsNoCase(sRooted, "/Binaries/") || Text::ContainsNoCase(sRooted, "/Intermediate/") ||
                Text::ContainsNoCase(sRooted, "/.plasmabuild/") || Text::ContainsNoCase(sRooted, "/.git/"))
            {
                continue;
            }

            m_bFilesDirty = true;
            if (plUiString8::EndsWithNoCase(sPath, ".cs"))
            {
                bRulesChanged = true;
            }

            if (!m_sSourcePath.empty() && plUiString8::IsEqualNoCase(ProjectFile(sPath), m_sSourcePath))
            {
                ShowSource(m_sSourcePath);
            }
        }

        if (bRulesChanged && !IsBusy())
        {
            RefreshProject();
        }
    }

    plUiString Workbench::ProjectFile(plUiStringView sPath) const
    {
        plUiString path(sPath);
        plUiPath::MakeClean(path);
        if (plUiFile::ToPath(path).is_relative() && !m_sProjectPath.empty())
        {
            path = plUiString8::Concat(m_sProjectPath, "/", path);
            plUiPath::MakeClean(path);
        }

        return path;
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Operations

    void Workbench::StartOperation(plUiStringView sOperation)
    {
        if (IsBusy())
        {
            Toast(plUiString8::Concat(m_sOperation, " is still running. Cancel it first."), ToastKind::Warning);
            return;
        }

        if (m_sProjectPath.empty())
        {
            return;
        }

        if (m_sTarget.empty())
        {
            Toast("This project has no target to build yet. Add one on the Project screen.", ToastKind::Warning);
            return;
        }

        if (m_sCliPath.empty())
        {
            Toast("The PlasmaBuild CLI was not found. Set its location in Settings.", ToastKind::Error, "Settings", [this]() { SelectScreen(Screen::Settings); });
            return;
        }

        Cli::Arguments arguments;
        if (sOperation == "Clean")
        {
            arguments = Cli::Clean(m_sTarget, m_sPlatform, m_sConfiguration);
        }
        else
        {
            if (m_sExecutor == "Distributed" && m_Coordinator.m_uiActiveAgents == 0)
            {
                Toast("No agent is connected, so there is nothing to send the build to. Start a coordinator, or build on this PC.", ToastKind::Warning,
                    "Coordinator", [this]() { SelectScreen(Screen::Coordinator); });
                return;
            }

            const plUiString folder = plUiFile::GetTempFolder("PlasmaBuildUI");
            plUiFile::CreateDirectories(folder).IgnoreResult();
            m_sResultPath = plUiString8::Concat(folder, "/result.json");
            m_sTracePath = plUiString8::Concat(folder, "/trace.json");
            plUiFile::RemoveFile(m_sResultPath).IgnoreResult();
            plUiFile::RemoveFile(m_sTracePath).IgnoreResult();

            Cli::BuildOptions options;
            options.m_bRebuild = sOperation == "Rebuild";
            options.m_sTarget = m_sTarget;
            options.m_sPlatform = m_sPlatform;
            options.m_sArchitecture = m_sArchitecture;
            options.m_sConfiguration = m_sConfiguration;
            options.m_uiJobs = static_cast<std::uint32_t>(m_iJobs);
            options.m_sCoordinator = WillDistribute() ? m_sCoordinatorAddress : plUiString();
            options.m_sResultJsonPath = m_sResultPath;
            options.m_sTracePath = m_sTracePath;
            arguments = Cli::Build(options);
        }

        if (!RunCli(m_BuildProcess, arguments))
        {
            Toast("The PlasmaBuild CLI did not start.", ToastKind::Error);
            return;
        }

        m_sOperation = sOperation;
        m_bCancelRequested = false;
        m_fOperationStartSeconds = Now();
        m_Log.Clear();
        m_LogView = plUiLogViewState();
        m_Log.AddLine(plUiString8::Concat("\x1b[2m> ", Cli::CommandLine("plasmabuild", arguments), "\x1b[0m"));

        if (sOperation == "Build" || sOperation == "Rebuild")
        {
            m_Build.Begin(sOperation, m_sTarget, m_sPlatform, m_sArchitecture, m_sConfiguration, WillDistribute() ? "this PC and agents" : "this PC",
                WillDistribute(), 0);
            m_sSelectedAction.clear();
            if (m_bFollowBuild)
            {
                SelectScreen(Screen::Build);
            }
        }
    }

    void Workbench::CancelOperation()
    {
        if (m_uiReplayTimer != 0 || !m_ReplayLines.empty())
        {
            m_ReplayLines.clear();
            m_bCancelRequested = true;
            CompleteOperation(false);
            return;
        }

        if (m_BuildProcess.IsRunning())
        {
            m_bCancelRequested = true;
            m_BuildProcess.Cancel();
        }
    }

    void Workbench::OnBuildLine(plUiStringView sLine, bool bStdErr)
    {
        const bool bBuilding = m_sOperation == "Build" || m_sOperation == "Rebuild";
        BuildEvent event;
        if (ParseEventLine(sLine, event))
        {
            if (bBuilding)
            {
                m_Build.m_fElapsedMs = (Now() - m_fOperationStartSeconds) * 1000.0;
                m_Build.ApplyEvent(event, m_Build.m_fElapsedMs);
                if (event.m_Type == BuildEventType::ActionCompleted && !event.m_bSuccess)
                {
                    m_Log.AddLine(plUiString8::Concat("\x1b[31m", event.m_sAction.empty() ? plUiStringView(event.m_sActionId) : plUiStringView(event.m_sAction), " failed\x1b[0m"));
                    m_Log.AppendText(event.m_sStandardOutput);
                    m_Log.Flush();
                    m_Log.AppendText(event.m_sStandardError);
                    m_Log.Flush();
                }
            }

            return;
        }

        m_Log.AddLine(bStdErr ? plUiStringView(plUiString8::Concat("\x1b[31m", sLine, "\x1b[0m")) : sLine);
        if (m_sOperation == "Generate")
        {
            m_GenerateRun.AddOutput(sLine);
        }

        if (bBuilding)
        {
            m_Build.ScanOutput(sLine);
        }
    }

    void Workbench::OnBuildFinished(std::int32_t iExitCode, bool bCancelled)
    {
        const bool bSuccess = iExitCode == 0 && !bCancelled;
        if (bSuccess)
            m_Log.AddLine(plUiString8::Concat("\x1b[32m", m_sOperation, " finished.\x1b[0m"));
        else if (bCancelled || m_bCancelRequested)
            m_Log.AddLine(plUiString8::Concat("\x1b[33m", m_sOperation, " was cancelled.\x1b[0m"));
        else
        {
            plUiString line;
            line = plUiString8::Format("\x1b[31m{} failed with exit code {}.\x1b[0m", m_sOperation, iExitCode);
            m_Log.AddLine(line);
        }

        m_bCancelRequested = m_bCancelRequested || bCancelled;
        CompleteOperation(bSuccess);
    }

    void Workbench::CompleteOperation(bool bSuccess)
    {
        const plUiString sOperation(m_sOperation);
        m_sOperation.clear();
        m_ReplayLines.clear();

        auto showOutput = [this]()
        {
            SelectScreen(Screen::Build);
            m_uiBuildTab = 2;
        };

        if (sOperation == "Build" || sOperation == "Rebuild")
        {
            FinishBuild(bSuccess);
        }
        else if (sOperation == "Clean")
        {
            const plUiString sTarget(m_Build.m_sTarget.empty() ? m_sTarget : m_Build.m_sTarget);
            m_Build = BuildState();
            m_Build.m_sLocalAgentName = m_sHostName;
            if (bSuccess)
                Toast(plUiString8::Concat("Cleaned ", sTarget, "."), ToastKind::Ok);
            else if (!m_bCancelRequested)
                Toast("Could not clean. The output has the details.", ToastKind::Error, "Show output", showOutput);
        }
        else if (sOperation == "Generate")
        {
            if (m_bCancelRequested)
            {
                m_GenerateRun.Cancel();
            }
            else
            {
                if (bSuccess && m_GenerateRun.IsRunning())
                {
                    // Remembered for the status: see GeneratedStatus.
                    const plUiString sId(m_GenerateRun.Current()->m_sGenerator);
                    plUiAppSettings& settings = m_App.GetSettings();
                    settings.SetInt(ProjectSetting(plUiString8::Concat("generated/", sId)), static_cast<std::int64_t>(Platform::NowFileTime()));
                    settings.SetString(ProjectSetting(plUiString8::Concat("generated/", sId, "/scope")), plUiString8::Concat(m_GenerateScope.m_sKind, ":", m_GenerateScope.m_sName));
                    settings.SaveIfModified().IgnoreResult();
                }

                if (m_GenerateRun.Finish(bSuccess, Now() - m_fOperationStartSeconds) && StartNextGenerator())
                {
                    return;
                }
            }

            FinishGenerateRun();
        }

        m_bCancelRequested = false;
    }

    void Workbench::FinishBuild(bool bSuccess)
    {
        const double fElapsedMs = (Now() - m_fOperationStartSeconds) * 1000.0;

        // The result document and the trace are exact; the events were only as good as their arrival times.
        plUiString text;
        if (!m_Build.m_Result.m_bValid && !m_sResultPath.empty() && ReadTextFile(m_sResultPath, text))
        {
            BuildResult result;
            if (ReadBuildResultFile(text, result))
            {
                BuildEvent event;
                event.m_Type = BuildEventType::BuildResult;
                event.m_Result = result;
                m_Build.ApplyEvent(event, fElapsedMs);
            }
        }

        if (!m_sTracePath.empty() && ReadTextFile(m_sTracePath, text))
        {
            plUiArray<TracedAction> trace;
            if (ReadTrace(text, trace))
            {
                m_Build.ApplyTrace(trace);
            }
        }

        if (m_Build.m_Result.m_bValid)
        {
            bSuccess = m_Build.m_Result.m_bSuccess && !m_bCancelRequested;
        }

        m_Build.Finish(bSuccess, m_bCancelRequested, m_Build.m_Result.m_bValid && m_Build.m_Result.m_fDurationMs > 0.0 ? m_Build.m_Result.m_fDurationMs : fElapsedMs);
        AddToHistory(m_History, MakeRecord(m_Build, Platform::LocalIsoTime()));
        SaveHistory();

        if (m_Build.m_Phase == BuildPhase::Succeeded)
        {
            Toast(plUiString8::Concat("Built ", m_Build.m_sTarget, " in ", Format::Duration(m_Build.m_fElapsedMs), "."), ToastKind::Ok);
        }
        else if (m_Build.m_Phase == BuildPhase::Failed)
        {
            const std::uint32_t uiErrors = m_Build.ErrorCount();
            m_uiBuildTab = uiErrors > 0 ? 0 : 2;
            Toast(uiErrors > 0 ? plUiString8::Concat(m_Build.m_sTarget, " failed with ", Format::Count(uiErrors, "error", "errors"), ".")
                               : plUiString8::Concat(m_Build.m_sTarget, " failed. The output has the details."),
                ToastKind::Error, "Show", [this]() { SelectScreen(Screen::Build); });
        }

        const bool bHeadless = !m_Options.m_sScreenshot.empty();
        if (m_pUi != nullptr && !bHeadless && !m_pUi->GetInput().m_bWindowFocused)
        {
            Platform::FlashTaskbar(m_App.GetWindow().GetNativeHandle());
        }

        // --show picks the tab for pictures, over the one a failed build would pick.
        const plUiStringView sShow = m_Options.m_sShow;
        if (sShow == "actions")
            m_uiBuildTab = 1;
        else if (sShow == "output")
            m_uiBuildTab = 2;
        else if (sShow == "history")
            m_uiBuildTab = 3;

        // --show detail: pictures of the action detail open the slowest action.
        if (m_Options.m_sShow == "detail")
        {
            plUiArray<std::uint32_t> slowest;
            m_Build.SlowestActions(1, slowest);
            if (!slowest.empty())
                SelectAction(m_Build.GetActions()[slowest[0]].m_sKey);
        }
    }

    void Workbench::ReplayLog(plUiStringView sFile, std::uint32_t uiPaceMs)
    {
        plUiString text;
        if (!ReadTextFile(sFile, text))
        {
            Toast(plUiString8::Concat("Could not read ", sFile, "."), ToastKind::Error);
            return;
        }

        m_ReplayLines.clear();
        plUiSmallArray<plUiStringView, 64> lines;
        plUiSplit(text, lines, {"\n"}, true);
        for (plUiStringView sLine : lines)
        {
            plUiString line(sLine);
            Text::TrimRight(line, "\r");
            m_ReplayLines.push_back(line);
        }

        m_Options.m_uiPaceMs = plUiMath::Max<std::uint32_t>(uiPaceMs, 1);
        m_uiReplayLine = 0;
        m_sOperation = "Build";
        m_bCancelRequested = false;
        m_fOperationStartSeconds = Now();
        m_sResultPath.clear();
        m_sTracePath.clear();
        m_Log.Clear();
        m_Build.Begin("Build", m_sTarget.empty() ? plUiString("Replay") : m_sTarget, m_sPlatform, m_sArchitecture, m_sConfiguration, "this PC", false, 0);
        SelectScreen(Screen::Build);
    }

    void Workbench::OnReplayTick()
    {
        if (m_ReplayLines.empty())
        {
            return;
        }

        const double fElapsedMs = (Now() - m_fOperationStartSeconds) * 1000.0;
        const std::uint32_t uiDue = plUiMath::Min<std::uint32_t>(static_cast<std::uint32_t>(m_ReplayLines.size()), static_cast<std::uint32_t>(fElapsedMs / m_Options.m_uiPaceMs) + 1);
        while (m_uiReplayLine < uiDue)
        {
            OnBuildLine(m_ReplayLines[m_uiReplayLine++], false);
        }

        if (m_uiReplayLine >= m_ReplayLines.size())
        {
            m_ReplayLines.clear();
            const bool bSuccess = !m_Build.m_Result.m_bValid || m_Build.m_Result.m_bSuccess;
            CompleteOperation(bSuccess);
        }
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Generate

    std::uint64_t Workbench::NewestRuleTime() const
    {
        // Every rule file is looked at, so the answer is kept for a moment rather than read for each row of a frame.
        const double fNow = Now();
        if (m_fNewestRuleTimeRead >= 0.0 && fNow - m_fNewestRuleTimeRead < 1.0)
        {
            return m_uiNewestRuleTime;
        }

        std::uint64_t uiNewest = 0;
        auto look = [&](plUiStringView sRule)
        {
            if (!sRule.empty())
                uiNewest = plUiMath::Max(uiNewest, Platform::FileWriteTime(ProjectFile(sRule)));
        };
        for (const WorkspaceInfo& workspace : m_Model.m_Workspaces)
            look(workspace.m_sRulePath);
        for (const TargetInfo& target : m_Model.m_Targets)
            look(target.m_sRulePath);
        for (const ModuleInfo& module : m_Model.m_Modules)
            look(module.m_sRulePath);

        m_uiNewestRuleTime = uiNewest;
        m_fNewestRuleTimeRead = fNow;
        return uiNewest;
    }

    GeneratorScope Workbench::MakeGeneratorScope(plUiStringView sKind, plUiStringView sName) const
    {
        GeneratorScope scope;
        scope.m_sKind = sKind;
        scope.m_sName = sName;
        scope.m_sPlatform = m_sPlatform;
        scope.m_sArchitecture = m_sArchitecture;
        scope.m_sConfiguration = m_sConfiguration;
        return scope;
    }

    GeneratedState Workbench::GeneratedStatus(const GeneratorInfo& generator, plUiStringView sKind, plUiStringView sName, plUiString* out_pReplacedBy) const
    {
        const plUiString sFile(GeneratorPath(generator.m_sStatusFile, sName));
        const std::uint64_t uiFileTime = sFile.empty() ? 0 : Platform::FileWriteTime(ProjectFile(sFile));
        if (uiFileTime == 0)
        {
            return GeneratedState::Missing;
        }

        // The Workbench remembers when it ran each generator and what for: generators leave a file alone when its
        // content did not change, and some write the same file as another (Rider and CMake, the Visual Studio solutions).
        const plUiAppSettings& settings = m_App.GetSettings();
        const plUiString scope(plUiString8::Concat(sKind, ":", sName));
        std::uint64_t uiOwnRun = 0;
        std::uint64_t uiOtherRun = 0;
        for (const GeneratorInfo& other : m_Generators)
        {
            const std::uint64_t uiRun = static_cast<std::uint64_t>(settings.GetInt(ProjectSetting(plUiString8::Concat("generated/", other.m_sId)), 0));
            if (uiRun == 0)
            {
                continue;
            }

            const plUiString sRunScope(settings.GetString(ProjectSetting(plUiString8::Concat("generated/", other.m_sId, "/scope"))));
            const std::size_t uiColon = sRunScope.find(':');
            const plUiString sRunName(uiColon != plUiString::npos ? sRunScope.substr(uiColon + 1) : plUiString());
            if (other.m_sId == generator.m_sId && sRunScope == scope)
            {
                uiOwnRun = uiRun;
            }
            else if (plUiString8::IsEqualNoCase(GeneratorPath(other.m_sStatusFile, sRunName), sFile) && uiRun > uiOtherRun)
            {
                uiOtherRun = uiRun;
                if (out_pReplacedBy != nullptr)
                    *out_pReplacedBy = other.m_sId == generator.m_sId ? plUiString(sRunName) : other.m_sName;
            }
        }

        return GetGeneratedState(uiFileTime, uiOwnRun, uiOtherRun, NewestRuleTime());
    }

    void Workbench::SaveSheetGenerators()
    {
        plUiString ticked;
        for (const plUiString& sId : m_SheetGenerators)
            ticked += plUiString8::Concat(ticked.empty() ? "" : ",", sId);
        m_App.GetSettings().SetString(ProjectSetting("generateSet"), ticked);
        m_App.GetSettings().SaveIfModified().IgnoreResult();
    }

    void Workbench::OpenGeneratedProject(const GeneratorInfo& generator, plUiStringView sName)
    {
        const plUiString sFile(GeneratorPath(generator.m_sOpenFile, sName));
        const plUiString sPath(ProjectFile(sFile));
        if (sFile.empty() || (!plUiFile::ExistsFile(sPath) && !plUiFile::ExistsDirectory(sPath)))
        {
            Toast(plUiString8::Concat(sFile.empty() ? plUiStringView(generator.m_sName) : plUiStringView(sFile), " was not written, so there is nothing to open."), ToastKind::Warning);
            return;
        }

        if (generator.m_sId == "rider")
        {
            const plUiString sRider(Platform::FindRider());
            if (sRider.empty())
            {
                Toast("Rider was not found. Install it through JetBrains Toolbox, or add it to PATH.", ToastKind::Warning);
                return;
            }

            plUiString nativePath(m_sProjectPath);
            plUiString8::ReplaceAll(nativePath, "/", "\\");
            if (!Platform::LaunchDetached(plUiString8::Concat("\"", sRider, "\" \"", nativePath, "\""), m_sProjectPath))
            {
                Toast("Rider did not start.", ToastKind::Error);
            }

            return;
        }

        if (!generator.IsIde())
        {
            // Not a project: show it in the editor the Workbench opens source files in.
            OpenInEditor(sFile);
            return;
        }

        if (plUiPlatformShell::OpenUrl(sPath).Failed())
        {
            Toast(plUiString8::Concat("No application is set up to open ", sFile, "."), ToastKind::Warning);
        }
    }

    void Workbench::Generate(plUiStringView sKind, plUiStringView sName, const plUiArray<plUiString>& generators, plUiStringView sOpenAfter)
    {
        if (IsBusy())
        {
            Toast(plUiString8::Concat(m_sOperation, " is still running. Wait for it, or cancel it first."), ToastKind::Warning);
            return;
        }

        // Only what this machine can run, in the order the CLI lists them.
        plUiArray<plUiString> ids;
        for (const GeneratorInfo& generator : m_Generators)
        {
            if (plUiContains(generators, generator.m_sId) && generator.m_bAvailable)
                ids.push_back(generator.m_sId);
        }

        if (ids.empty() || sName.empty())
        {
            Toast("There is nothing to generate.", ToastKind::Warning);
            return;
        }

        m_sGenerateKind = sKind;
        m_sGenerateName = sName;
        m_sGenerateOpen = sOpenAfter;
        m_GenerateScope = MakeGeneratorScope(sKind, sName);
        plUiAppSettings& settings = m_App.GetSettings();
        settings.SetString(ProjectSetting("generateKind"), sKind);
        settings.SetString(ProjectSetting("generateName"), sName);
        for (const plUiString& sId : ids)
        {
            const GeneratorInfo* pGenerator = FindGenerator(m_Generators, sId);
            if (pGenerator->IsIde() && (sOpenAfter.empty() || sOpenAfter == sId))
            {
                m_sGenerateIde = sId;
                settings.SetString(ProjectSetting("generateIde"), sId);
                break;
            }
        }

        settings.SaveIfModified().IgnoreResult();

        m_bCancelRequested = false;
        m_Log.Clear();
        m_GenerateRun.Start(ids);
        if (!StartNextGenerator())
        {
            FinishGenerateRun();
        }
    }

    void Workbench::GenerateForSelection(const plUiArray<plUiString>& generators)
    {
        // The workspace that builds the selected target, as the sheets offer first; the target alone without one.
        plUiArray<const WorkspaceInfo*> workspaces;
        m_Model.WorkspacesBuilding(m_sTarget, workspaces);
        if (!workspaces.empty())
            Generate("workspace", workspaces[0]->m_sName, generators);
        else if (!m_Model.m_Workspaces.empty())
            Generate("workspace", m_Model.m_Workspaces[0].m_sName, generators);
        else
            Generate("target", m_sTarget, generators);
    }

    bool Workbench::StartNextGenerator()
    {
        while (const GenerateRun::Item* pItem = m_GenerateRun.Current())
        {
            const GeneratorInfo* pGenerator = FindGenerator(m_Generators, pItem->m_sGenerator);
            const Cli::Arguments arguments = pGenerator != nullptr ? GeneratorArguments(*pGenerator, m_GenerateScope) : Cli::Arguments();
            if (arguments.empty())
            {
                m_GenerateRun.AddOutput("The CLI did not say how to run this generator.");
            }
            else if (RunCli(m_BuildProcess, arguments))
            {
                m_sOperation = "Generate";
                m_fOperationStartSeconds = Now();
                m_Log.AddLine(plUiString8::Concat("\x1b[2m> ", Cli::CommandLine("plasmabuild", arguments), "\x1b[0m"));
                return true;
            }
            else
            {
                m_GenerateRun.AddOutput("The PlasmaBuild CLI did not start.");
            }

            m_GenerateRun.Finish(false, 0.0);
        }

        return false;
    }

    void Workbench::FinishGenerateRun()
    {
        const std::uint32_t uiDone = m_GenerateRun.Count(GenerateStep::Done);
        const std::uint32_t uiFailed = m_GenerateRun.Count(GenerateStep::Failed);
        const plUiString sOpen(m_sGenerateOpen);
        m_sGenerateOpen.clear();

        // What was written, by name when it is one thing.
        plUiString what;
        const GenerateRun::Item* pOnly = m_GenerateRun.GetItems().size() == 1 ? &m_GenerateRun.GetItems()[0] : nullptr;
        const GeneratorInfo* pOnlyGenerator = pOnly != nullptr ? FindGenerator(m_Generators, pOnly->m_sGenerator) : nullptr;
        if (pOnlyGenerator != nullptr)
            what = pOnlyGenerator->IsIde() ? plUiString8::Concat("the ", pOnlyGenerator->m_sName, " project") : plUiString(pOnlyGenerator->m_sName);
        else
            what = plUiString8::Format("{} sets of project files", uiDone);

        const GenerateRun::Item* pOpened = sOpen.empty() ? nullptr : m_GenerateRun.Find(sOpen);
        const GeneratorInfo* pOpenGenerator = pOpened != nullptr && pOpened->m_Step == GenerateStep::Done ? FindGenerator(m_Generators, sOpen) : nullptr;
        if (pOpenGenerator != nullptr)
        {
            OpenGeneratedProject(*pOpenGenerator, m_sGenerateName);
        }

        if (m_bCancelRequested)
        {
            return;
        }

        if (uiFailed == 0)
        {
            if (pOpenGenerator != nullptr)
                Toast(plUiString8::Concat("Generated ", what, " and opened it."), ToastKind::Ok);
            else
                Toast(plUiString8::Concat("Generated ", what, " for ", m_sGenerateName, "."), ToastKind::Ok);
            return;
        }

        plUiString text;
        if (pOnlyGenerator != nullptr)
            text = plUiString8::Format("Could not generate {}.", what);
        else
            text = plUiString8::Format("{}.", m_GenerateRun.Summary());

        // The Project files sheet has what each one said; the output has all of it.
        if (m_Sheet == Sheet::ProjectFiles)
        {
            Toast(text, ToastKind::Error, "Show output", [this]() {
                m_Sheet = Sheet::None;
                SelectScreen(Screen::Build);
                m_uiBuildTab = 2;
            });
        }
        else
        {
            Toast(text, ToastKind::Error, "Show what failed", [this]() { OpenSheet(Sheet::ProjectFiles); });
        }
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Coordinator

    void Workbench::SetCoordinatorAddress(plUiStringView sAddress)
    {
        m_sCoordinatorAddress = NormalizeCoordinatorAddress(sAddress);
        m_App.GetSettings().SetString("coordinatorAddress", m_sCoordinatorAddress);
        m_App.GetSettings().SaveIfModified().IgnoreResult();
        m_CoordinatorAddressEdit.SetText(m_sCoordinatorAddress);
        m_SettingsAddressEdit.SetText(m_sCoordinatorAddress);
    }

    void Workbench::ProbeCoordinator()
    {
        m_bCoordinatorProbe = true;
        if (m_CoordinatorStatusProcess.IsRunning())
        {
            m_CoordinatorStatusProcess.Cancel();
        }

        m_fCoordinatorStatusStarted = -100.0; // poll on the next tick
    }

    void Workbench::StartCoordinator()
    {
        if (m_sCliPath.empty())
        {
            Toast("The PlasmaBuild CLI was not found, and it is what runs the coordinator. Set its location in Settings.", ToastKind::Warning, "Settings",
                [this]() { SelectScreen(Screen::Settings); });
            return;
        }

        if (m_CoordinatorProcess.IsRunning())
        {
            return;
        }

        const std::uint16_t uiPort = CoordinatorPort(m_sCoordinatorAddress);
        plUiString address;
        address = plUiString8::Format("127.0.0.1:{}", uiPort);
        SetCoordinatorAddress(address);

        plUiString cache(m_sProjectPath.empty() ? plUiFile::GetTempFolder() : m_sProjectPath);
        plUiPath::Append(cache, ".plasmabuild/coordinator-cache");
        plUiPath::MakeClean(cache);

        m_CoordinatorLog.Clear();
        m_bLocalCoordinatorReady = false;
        m_bCoordinatorStopRequested = false;
        if (!RunCli(m_CoordinatorProcess, Cli::CoordinatorStart(uiPort, cache), m_sProjectPath.empty() ? plUiEnvironment::GetVariable("USERPROFILE") : m_sProjectPath))
        {
            Toast("The coordinator did not start.", ToastKind::Error);
            return;
        }

        plUiString line;
        line = plUiString8::Format("Starting a coordinator on port {}.", uiPort);
        m_CoordinatorLog.AddLine(line);
    }

    void Workbench::StopCoordinator()
    {
        if (m_CoordinatorProcess.IsRunning())
        {
            m_bCoordinatorStopRequested = true;
            m_CoordinatorProcess.Cancel();
        }
    }

    void Workbench::OnCoordinatorFinished(std::int32_t iExitCode, bool bCancelled)
    {
        plUiString line("Stopped.");
        if (!bCancelled && !m_bCoordinatorStopRequested)
            line = plUiString8::Format("The coordinator stopped with exit code {}.", iExitCode);
        m_CoordinatorLog.AddLine(line);
        if (!bCancelled && !m_bCoordinatorStopRequested)
        {
            Toast("The coordinator on this PC stopped.", ToastKind::Warning, "Show", [this]() { SelectScreen(Screen::Coordinator); });
        }

        m_bLocalCoordinatorReady = false;
        m_Coordinator = CoordinatorStatus();
        ProbeCoordinator();
        m_bCoordinatorProbe = false;
    }

    void Workbench::OnCoordinatorStatusFinished(std::int32_t iExitCode, bool bCancelled)
    {
        const bool bWasOnline = m_Coordinator.m_bOnline;
        m_Coordinator = ReadCoordinatorStatus(m_sCoordinatorStatusOutput, iExitCode == 0 && !bCancelled);

        if (m_Coordinator.m_bOnline)
        {
            if (m_CoordinatorProcess.IsRunning() && !m_bLocalCoordinatorReady)
            {
                m_bLocalCoordinatorReady = true;
                const plUiString agents(Format::Count(m_Coordinator.m_uiActiveAgents, "agent", "agents"));
                m_CoordinatorLog.AddLine(plUiString8::Concat("Ready, with ", agents, "."));
                Toast(plUiString8::Concat("The coordinator on this PC is ready, with ", agents, "."), ToastKind::Ok);
            }

            const double fRate = m_Coordinator.HitRate();
            m_HitHistory.push_back(fRate < 0.0 ? 0.0f : static_cast<float>(fRate));
            if (m_HitHistory.size() > 120)
            {
                m_HitHistory.erase(m_HitHistory.begin() + 0);
            }
        }
        else if (!IsCoordinatorStarting())
        {
            m_HitHistory.clear();
        }

        if (m_bCoordinatorProbe)
        {
            m_bCoordinatorProbe = false;
            if (m_Coordinator.m_bOnline)
                Toast(plUiString8::Concat("Connected to the coordinator at ", m_sCoordinatorAddress, "."), ToastKind::Ok);
            else
                Toast(plUiString8::Concat("No coordinator answered at ", m_sCoordinatorAddress, "."), ToastKind::Warning);
        }

        PLUI_IGNORE_UNUSED(bWasOnline);
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Ticks

    void Workbench::OnTick()
    {
        const double fNow = Now();
        if (IsBusy() && (m_sOperation == "Build" || m_sOperation == "Rebuild") && m_Build.m_Phase == BuildPhase::Running)
        {
            m_Build.m_fElapsedMs = (fNow - m_fOperationStartSeconds) * 1000.0;
        }

        OnReplayTick();

        while (!m_Toasts.empty() && m_Toasts.front().m_fExpires < fNow)
        {
            m_Toasts.pop_front();
        }

        // Coordinator status: poll, and give up on a status call that hangs.
        if (m_CoordinatorStatusProcess.IsRunning())
        {
            if (fNow - m_fCoordinatorStatusStarted > kCoordinatorTimeoutSeconds)
            {
                m_CoordinatorStatusProcess.Cancel();
            }
        }
        else if (!m_sCliPath.empty() && m_Options.m_sScreenshot.empty() && m_Options.m_sCoordinatorStatus.empty() &&
                 fNow - m_fCoordinatorStatusStarted > kCoordinatorPollSeconds)
        {
            m_sCoordinatorStatusOutput.clear();
            m_fCoordinatorStatusStarted = fNow;
            RunCli(m_CoordinatorStatusProcess, Cli::CoordinatorStatus(m_sCoordinatorAddress));
        }
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Files, editor, clipboard

    void Workbench::ShowSource(plUiStringView sPath)
    {
        m_sSourcePath = sPath;
        m_Source.Clear();
        m_SourceView = plUiLogViewState();
        m_SourceView.m_bFollowTail = false;

        std::ifstream file(plUiFile::ToPath(sPath), std::ios::binary | std::ios::ate);
        if (!file)
        {
            m_Source.AddLine("This file could not be read.");
            return;
        }

        constexpr std::uint64_t kMaxBytes = 400 * 1024;
        const std::uint64_t uiFileSize = static_cast<std::uint64_t>(file.tellg());
        file.seekg(0);
        plUiArray<std::uint8_t> bytes;
        bytes.resize(static_cast<std::size_t>(plUiMath::Min<std::uint64_t>(uiFileSize, kMaxBytes)));
        file.read(reinterpret_cast<char*>(bytes.data()), static_cast<std::streamsize>(bytes.size()));
        bytes.resize(static_cast<std::size_t>(file.gcount()));
        const bool bTruncated = uiFileSize > kMaxBytes;
        file.close();

        for (std::uint8_t uiByte : bytes)
        {
            if (uiByte == 0)
            {
                m_Source.AddLine("This is a binary file.");
                return;
            }
        }

        bytes.push_back(0);
        plUiString text(reinterpret_cast<const char*>(bytes.data()));
        plUiString8::ReplaceAll(text, "\r\n", "\n");
        plUiString8::ReplaceAll(text, "\t", "    ");
        m_Source.AppendText(HighlightToAnsi(LanguageForFile(sPath), text));
        m_Source.Flush();
        if (bTruncated)
        {
            m_Source.AddLine("...");
            m_Source.AddLine("The file is longer than 400 KB; the rest is not shown.");
        }
    }

    void Workbench::OpenInEditor(plUiStringView sFile, std::uint32_t uiLine)
    {
        const plUiString sPath(ProjectFile(sFile));
        if (!m_sEditorCommand.empty())
        {
            plUiString nativePath(sPath);
            plUiString8::ReplaceAll(nativePath, "/", "\\");
            plUiString command(m_sEditorCommand);
            plUiString8::ReplaceAll(command, "{file}", nativePath);
            plUiString line;
            line = plUiString8::Format("{}", plUiMath::Max(uiLine, 1u));
            plUiString8::ReplaceAll(command, "{line}", line);
            if (!Text::Contains(m_sEditorCommand, "{file}"))
            {
                command += plUiString8::Concat(" \"", nativePath, "\"");
            }

            if (!Platform::LaunchDetached(command, m_sProjectPath))
            {
                Toast("The editor command did not start. Check it in Settings.", ToastKind::Error, "Settings", [this]() { SelectScreen(Screen::Settings); });
            }

            return;
        }

        if (plUiPlatformShell::OpenUrl(sPath).Failed())
        {
            Toast("No application is set up to open this file. Set an editor command in Settings.", ToastKind::Warning, "Settings",
                [this]() { SelectScreen(Screen::Settings); });
        }
    }

    void Workbench::ShowFolder(plUiStringView sPath)
    {
        const plUiString sAbsolute(ProjectFile(sPath));
        if (plUiFile::ExistsFile(sAbsolute))
            plUiPlatformShell::RevealInExplorer(sAbsolute).IgnoreResult();
        else
            plUiPlatformShell::OpenFolder(sAbsolute).IgnoreResult();
    }

    void Workbench::CopyText(plUiStringView sText)
    {
        m_App.SetClipboardText(sText);
        Toast("Copied.", ToastKind::Ok);
    }

    void Workbench::SelectRule(plUiStringView sKind, plUiStringView sName)
    {
        m_sSelectedKind = sKind;
        m_sSelectedName = sName;
        m_vDetailScroll = {};
        m_vGraphScroll = {};
        m_bGraphScrollToFocus = true;
        SelectScreen(Screen::Project);

        plUiString sRule;
        if (sKind == "workspace")
        {
            if (const WorkspaceInfo* p = m_Model.FindWorkspace(sName))
                sRule = p->m_sRulePath;
        }
        else if (sKind == "target")
        {
            if (const TargetInfo* p = m_Model.FindTarget(sName))
                sRule = p->m_sRulePath;
        }
        else if (sKind == "module")
        {
            if (const ModuleInfo* p = m_Model.FindModule(sName))
                sRule = p->m_sRulePath;
        }
        else if (sKind == "file")
        {
            sRule = sName;
        }

        if (!sRule.empty())
        {
            ShowSource(ProjectFile(sRule));
        }
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Toasts, palette, sheets

    void Workbench::Toast(plUiStringView sText, ToastKind kind, plUiStringView sAction, plUiFunction<void()> onAction)
    {
        ToastEntry& toast = m_Toasts.emplace_back();
        toast.m_sText = sText;
        toast.m_Kind = kind;
        toast.m_sAction = sAction;
        toast.m_OnAction = onAction;
        toast.m_fExpires = Now() + kToastSeconds + (kind == ToastKind::Error ? 4.0 : 0.0);
        toast.m_uiId = m_uiNextToastId++;
        while (m_Toasts.size() > 4)
        {
            m_Toasts.pop_front();
        }
    }

    void Workbench::OpenPalette()
    {
        m_PaletteCommands.clear();
        auto add = [this](plUiStringView sLabel, plUiStringView sKind, plUiFunction<void()> run)
        {
            PaletteCommand& command = m_PaletteCommands.emplace_back();
            command.m_sLabel = sLabel;
            command.m_sKind = sKind;
            command.m_Run = run;
        };

        if (!m_sProjectPath.empty())
        {
            add("Build", "F7", [this]() { StartOperation("Build"); });
            add("Rebuild from scratch", "Ctrl+Shift+B", [this]() { StartOperation("Rebuild"); });
            add("Clean", "Command", [this]() { StartOperation("Clean"); });
            add("Open in IDE", "Ctrl+Shift+O", [this]() { OpenSheet(Sheet::OpenInIde); });
            add("Generate project files", "Ctrl+Shift+G", [this]() { OpenSheet(Sheet::ProjectFiles); });
            for (const GeneratorInfo& generator : m_Generators)
            {
                if (!generator.m_bAvailable)
                    continue;
                const plUiString sId(generator.m_sId);
                add(plUiString8::Concat("Generate ", generator.m_sName, generator.IsIde() ? " project files" : ""), "Generate", [this, sId]() {
                    plUiArray<plUiString> ids;
                    ids.push_back(sId);
                    GenerateForSelection(ids);
                });
            }
            add("Read the rules again", "F5", [this]() { RefreshProject(); });
            add("New module", "Command", [this]() { OpenSheet(Sheet::NewModule); });
            add("New target", "Command", [this]() { OpenSheet(Sheet::NewTarget); });
            add("New workspace", "Command", [this]() { OpenSheet(Sheet::NewWorkspace); });
        }

        add("Open a project", "Ctrl+O", [this]() { ChooseProject(); });
        add("New project", "Command", [this]() { OpenSheet(Sheet::NewProject); });
        add("Build screen", "Ctrl+1", [this]() { SelectScreen(Screen::Build); });
        add("Project screen", "Ctrl+2", [this]() { SelectScreen(Screen::Project); });
        add("Coordinator", "Ctrl+3", [this]() { SelectScreen(Screen::Coordinator); });
        add("Settings", "Ctrl+,", [this]() { SelectScreen(Screen::Settings); });

        for (const TargetInfo& target : m_Model.m_Targets)
        {
            const plUiString sName(target.m_sName);
            if (!target.IsLibrary())
            {
                add(plUiString8::Concat("Build ", sName), "Target", [this, sName]() {
                    SetTarget(sName);
                    StartOperation("Build");
                });
            }

            add(sName, "Show target", [this, sName]() { SelectRule("target", sName); });
        }

        for (const ModuleInfo& module : m_Model.m_Modules)
        {
            const plUiString sName(module.m_sName);
            add(sName, "Show module", [this, sName]() { SelectRule("module", sName); });
        }

        for (const WorkspaceInfo& workspace : m_Model.m_Workspaces)
        {
            const plUiString sName(workspace.m_sName);
            add(sName, "Show workspace", [this, sName]() { SelectRule("workspace", sName); });
        }

        m_PaletteQuery.SetText("");
        m_uiPaletteSelection = 0;
        m_bPaletteOpen = true;
        m_bPaletteJustOpened = true;
    }

    void Workbench::OpenSheet(Sheet sheet)
    {
        if (sheet == Sheet::NewProject)
        {
            if (m_sCliPath.empty())
            {
                Toast("The PlasmaBuild CLI was not found. Set its location in Settings.", ToastKind::Warning);
                return;
            }
        }
        else if (m_sProjectPath.empty())
        {
            return;
        }

        if (sheet == Sheet::OpenInIde || sheet == Sheet::ProjectFiles)
        {
            if (m_Model.m_Workspaces.empty() && m_Model.m_Targets.empty())
            {
                Toast("There is nothing to generate yet. The project needs a workspace or a target.", ToastKind::Warning);
                return;
            }

            // The Project files sheet shows a run under way, so it opens during one; Open in IDE starts one.
            if (sheet == Sheet::OpenInIde && IsBusy())
            {
                Toast(plUiString8::Concat(m_sOperation, " is still running. Wait for it, or cancel it first."), ToastKind::Warning);
                return;
            }

            m_bSheetCompileCommands = m_App.GetSettings().GetBool("generateCompileCommands", true);

            // The IDE used last, by id; older settings hold its display name.
            const GeneratorInfo* pLast = FindGenerator(m_Generators, m_sGenerateIde);
            m_uiSheetIde = plUiInvalidIndex;
            for (std::uint32_t i = 0; i < m_Generators.size(); ++i)
            {
                const GeneratorInfo& generator = m_Generators[i];
                if (generator.IsIde() && generator.m_bAvailable && (m_uiSheetIde == plUiInvalidIndex || &generator == pLast))
                    m_uiSheetIde = i;
            }

            // Nothing ticked yet: what Open in IDE would write.
            if (m_SheetGenerators.empty())
            {
                if (m_uiSheetIde != plUiInvalidIndex)
                    m_SheetGenerators.push_back(m_Generators[m_uiSheetIde].m_sId);
                const GeneratorInfo* pDatabase = FindGenerator(m_Generators, "compile-commands");
                if (m_bSheetCompileCommands && pDatabase != nullptr && pDatabase->m_bAvailable)
                    m_SheetGenerators.push_back(pDatabase->m_sId);
            }

            m_uiSheetScope = m_sGenerateKind == "target" && m_sGenerateName == m_sTarget && sheet == Sheet::ProjectFiles ? 1 : 0;
        }

        m_SheetName.SetText("");
        m_sSheetError.clear();
        m_uiSheetType = 0;
        m_SheetRelated.clear();

        plUiString folder(m_sProjectPath);
        if (sheet == Sheet::NewModule)
        {
            folder += "/Source";
        }
        else if (sheet == Sheet::NewProject)
        {
            folder = m_App.GetSettings().GetString("newProjectFolder", plUiEnvironment::GetVariable("USERPROFILE"));
        }

        plUiPath::MakeClean(folder);
        plUiString8::ReplaceAll(folder, "/", "\\");
        m_SheetFolder.SetText(folder);
        m_Sheet = sheet;
        m_bSheetNeedsOpen = true;
        m_bSheetFocusName = true;
        m_SheetButtons.clear();
        m_uiSheetClicked = plUiInvalidIndex;
    }

    void Workbench::OnCreateFinished(std::int32_t iExitCode, bool bCancelled)
    {
        if (bCancelled)
        {
            return;
        }

        if (iExitCode != 0)
        {
            plUiString error(m_sCreateOutput);
            Text::Trim(error, " \r\n");
            Text::KeepCharacters(error, 600);

            m_sSheetError = error.empty() ? plUiString("The rule could not be created.") : plUiString(error);
            return;
        }

        const Sheet sheet = m_Sheet;
        m_Sheet = Sheet::None;
        if (sheet == Sheet::NewProject)
        {
            OpenProject(m_sCreatedName);
            Toast(plUiString8::Concat("Created the project ", Text::FileName(m_sProjectPath), "."), ToastKind::Ok);
            return;
        }

        RefreshProject();
        SelectRule(m_sCreatedKind, m_sCreatedName);
        Toast(plUiString8::Concat("Created the ", m_sCreatedKind, " ", m_sCreatedName, "."), ToastKind::Ok);
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Frame

    void Workbench::Draw(plUiContext& ref_ui, const plUiRect& client)
    {
        m_pUi = &ref_ui;
        ++m_uiFrame;

        if (!m_bPaletteOpen && m_Sheet == Sheet::None)
        {
            plUiAction* pBuild = m_Actions.Find("build");
            plUiAction* pRebuild = m_Actions.Find("rebuild");
            pBuild->m_bEnabled = pRebuild->m_bEnabled = !IsBusy() && !m_sProjectPath.empty();
            m_Actions.Find("cancel")->m_bEnabled = IsBusy();
            ref_ui.ProcessShortcuts(m_Actions);
        }

        // Antialias every icon and line: without a feather the draw builder fills paths with hard, stair-stepped edges.
        ref_ui.GetBuilder().SetGeometryFeather(1.0f);
        ref_ui.GetBuilder().AddRect(client, m_Palette.m_Background);

        constexpr float kTopBar = 52.0f;
        constexpr float kRail = 68.0f;
        constexpr float kStatus = 26.0f;
        const plUiRect top(client.x, client.y, client.width, kTopBar);
        const plUiRect rail(client.x, client.y + kTopBar, kRail, client.height - kTopBar - kStatus);
        const plUiRect status(client.x, client.Bottom() - kStatus, client.width, kStatus);
        const plUiRect main(rail.Right(), rail.y, client.Right() - rail.Right(), rail.height);

        switch (m_Screen)
        {
            case Screen::Start: DrawStart(ref_ui, main); break;
            case Screen::Build: DrawBuild(ref_ui, main); break;
            case Screen::Project: DrawProject(ref_ui, main); break;
            case Screen::Coordinator: DrawCoordinator(ref_ui, main); break;
            case Screen::Settings: DrawSettings(ref_ui, main); break;
        }

        DrawRail(ref_ui, rail);
        DrawStatusBar(ref_ui, status);
        DrawTopBar(ref_ui, top);
        DrawSheet(ref_ui, client);
        DrawPalette(ref_ui, client);
        DrawToasts(ref_ui, client);

        if (IsBusy() || m_bModelLoading || !m_Toasts.empty())
        {
            ref_ui.RequestRedraw(0.1f);
        }
    }
}
