// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#pragma once

#include "Theme.h"

#include <PlasmaBuildUIModel/BuildState.h>
#include <PlasmaBuildUIModel/CliCommands.h>
#include <PlasmaBuildUIModel/Coordinator.h>
#include <PlasmaBuildUIModel/Generators.h>
#include <PlasmaBuildUIModel/Platforms.h>
#include <PlasmaBuildUIModel/ProjectModel.h>
#include <UiApp/UiApp.h>
#include <UiApp/UiDirectoryWatcher.h>
#include <UiApp/UiProcess.h>
#include <UiBase/UiString.h>
#include <UiWidgets/UiLogView.h>
#include <UiWidgets/UiTable.h>
#include <UiWidgets/UiTextEdit.h>
#include <UiWidgets/UiTree.h>

namespace PlasmaBuild::Workbench
{
    enum class Screen
    {
        Start,
        Build,
        Project,
        Coordinator,
        Settings,
    };

    enum class ToastKind
    {
        Info,
        Ok,
        Warning,
        Error,
    };

    enum class Sheet
    {
        None,
        NewModule,
        NewTarget,
        NewWorkspace,
        NewProject,
        OpenInIde,
        ProjectFiles,
    };

    /// The command line of PlasmaBuildUI.exe.
    struct Options
    {
        plUiString m_sProject;
        plUiString m_sSettingsFolder;
        plUiString m_sTheme;
        plUiString m_sScreen;
        plUiString m_sSelect;
        plUiString m_sShow;
        plUiString m_sRun;
        plUiString m_sReplay;
        plUiString m_sCoordinatorStatus; ///< a saved status reply, shown instead of polling
        std::uint32_t m_uiPaceMs = 4;
        plUiString m_sScreenshot;
        std::uint32_t m_uiAfterMs = 0;
        plUiSizeU32 m_Size = plUiSizeU32(1440, 900);
        bool m_bHelp = false;
        plUiString m_sError;
    };

    bool ParseOptions(plUiSpan<const char* const> arguments, Options& out_options);

    /// The whole app: the state of every screen, the CLI runs and the frame. Screens are member functions in their own
    /// files (Shell.cpp, BuildView.cpp, ProjectView.cpp, CoordinatorView.cpp, SettingsView.cpp, Sheets.cpp).
    class Workbench
    {
    public:
        explicit Workbench(plUiApp& ref_app, const Options& options);
        ~Workbench();

        void Draw(plUiContext& ref_ui, const plUiRect& client);

        /// Called once after Startup(): applies the command line.
        void Start();

        /// Time-based work: elapsed time, replay, toasts, coordinator polling. A timer calls it; headless runs call it
        /// every frame.
        void Tick() { OnTick(); }

        /// Nothing is loading or running: the rules are read and no replay or operation is under way. Headless
        /// pictures wait for it.
        bool IsSettled() const
        {
            return !m_bModelLoading && !m_InspectProcess.IsRunning() && !m_PlatformsProcess.IsRunning() && !m_GeneratorsProcess.IsRunning() && !IsBusy() && !m_CreateProcess.IsRunning() &&
                   m_Options.m_sRun.empty();
        }

        const Palette& GetPalette() const { return m_Palette; }

        // --- Shared state, read by the screens ---

        plUiApp& m_App;
        Options m_Options;
        Palette m_Palette;
        plUiString m_sThemeSetting = "dark"; ///< dark, light or system
        Screen m_Screen = Screen::Start;

        // CLI
        plUiString m_sCliPath;
        plUiString m_sDiscoveredCli; ///< beside the Workbench, in this repository or from PLASMABUILD_EXECUTABLE
        plUiString m_sHostName;

        // Project
        plUiString m_sProjectPath;
        ProjectModel m_Model;
        bool m_bModelLoaded = false;
        bool m_bModelLoading = false;
        plUiString m_sModelError;
        plUiArray<PlatformInfo> m_Platforms;
        plUiArray<GeneratorInfo> m_Generators; ///< from the CLI, or the ones every CLI has had

        // Selection
        plUiString m_sTarget;
        plUiString m_sPlatform;
        plUiString m_sArchitecture;
        plUiString m_sConfiguration;
        plUiString m_sExecutor = "Local"; ///< Local, Automatic or Distributed
        std::int32_t m_iJobs = 8;
        bool m_bFollowBuild = true;
        plUiString m_sEditorCommand;

        // Build
        BuildState m_Build;
        plUiString m_sOperation; ///< what is running: Build, Rebuild, Clean or Generate; empty when idle
        bool m_bCancelRequested = false;
        double m_fOperationStartSeconds = 0.0;
        plUiLogBuffer m_Log;
        plUiLogViewState m_LogView;
        plUiArray<BuildRecord> m_History;
        plUiString m_sSelectedAction;
        std::uint32_t m_uiBuildTab = 0; ///< problems, actions, output, history
        plUiString m_sResultPath;
        plUiString m_sTracePath;

        // Coordinator
        plUiString m_sCoordinatorAddress = "127.0.0.1:5051";
        CoordinatorStatus m_Coordinator;
        bool m_bCoordinatorProbe = false;
        bool m_bLocalCoordinatorReady = false;
        plUiArray<float> m_HitHistory;
        plUiLogBuffer m_CoordinatorLog;
        plUiLogViewState m_CoordinatorLogView;

        // Project screen
        plUiString m_sSelectedKind; ///< workspace, target, module, file or empty for the overview
        plUiString m_sSelectedName;
        plUiString m_sSourcePath;   ///< the file in the source pane
        plUiLogBuffer m_Source;
        plUiLogViewState m_SourceView;

        // --- Operations, used by screens and actions ---

        bool IsBusy() const;
        bool IsCoordinatorStarting() const;
        bool WillDistribute() const;

        void OpenProject(plUiStringView sPath);
        void ChooseProject();
        void CloseProject();
        void RefreshProject();
        void SelectScreen(Screen screen);
        void SetTarget(plUiStringView sName);
        void SetPlatform(plUiStringView sName);
        void SetArchitecture(plUiStringView sName);
        void SetConfiguration(plUiStringView sName);
        void SetExecutor(plUiStringView sName);
        void SetJobs(std::int32_t iJobs);
        void SetTheme(plUiStringView sTheme);

        void StartOperation(plUiStringView sOperation);
        void CancelOperation();
        /// Runs generators one after another for a workspace or a target. sOpenAfter names the one whose project is
        /// opened once it is written.
        void Generate(plUiStringView sKind, plUiStringView sName, const plUiArray<plUiString>& generators, plUiStringView sOpenAfter = {});
        /// The same, for the workspace that builds the selected target.
        void GenerateForSelection(const plUiArray<plUiString>& generators);
        void ReplayLog(plUiStringView sFile, std::uint32_t uiPaceMs);

        void StartCoordinator();
        void StopCoordinator();
        void SetCoordinatorAddress(plUiStringView sAddress);
        void ProbeCoordinator();

        void SelectRule(plUiStringView sKind, plUiStringView sName);
        void ShowSource(plUiStringView sPath);
        void OpenInEditor(plUiStringView sFile, std::uint32_t uiLine = 0);
        void ShowFolder(plUiStringView sPath);
        void CopyText(plUiStringView sText);

        void Toast(plUiStringView sText, ToastKind kind = ToastKind::Info, plUiStringView sAction = {}, plUiFunction<void()> onAction = {});
        void OpenPalette();
        void OpenSheet(Sheet sheet);

        /// An absolute path for a path the CLI reported relative to the project.
        plUiString ProjectFile(plUiStringView sPath) const;
        plUiString ProjectSetting(plUiStringView sName) const;

    private:
        struct ToastEntry
        {
            plUiString m_sText;
            ToastKind m_Kind = ToastKind::Info;
            plUiString m_sAction;
            plUiFunction<void()> m_OnAction;
            double m_fExpires = 0.0;
            std::uint32_t m_uiId = 0;
        };

        struct PaletteCommand
        {
            plUiString m_sLabel;
            plUiString m_sKind;
            plUiFunction<void()> m_Run;
        };

        // Workbench.cpp
        void LoadSettings();
        void ImportQtSettings();
        void SaveSelection();
        void LoadProjectSettings();
        void SaveHistory();
        void RememberRecent(plUiStringView sPath);
        void GetRecentProjects(plUiArray<plUiString>& out_projects) const;
        void FindCli();
        void NormalizeSelection();
        void ApplyTheme();
        bool RunCli(plUiProcess& ref_process, const Cli::Arguments& arguments, plUiStringView sWorkingDirectory = {});
        void OnBuildLine(plUiStringView sLine, bool bStdErr);
        void OnBuildFinished(std::int32_t iExitCode, bool bCancelled);
        void CompleteOperation(bool bSuccess);
        void FinishBuild(bool bSuccess);
        void OnInspectFinished(std::int32_t iExitCode, bool bCancelled);
        void OnPlatformsFinished(std::int32_t iExitCode, bool bCancelled);
        void OnGeneratorsFinished(std::int32_t iExitCode, bool bCancelled);
        bool StartNextGenerator();
        void FinishGenerateRun();
        void OnCoordinatorStatusFinished(std::int32_t iExitCode, bool bCancelled);
        void OnCoordinatorFinished(std::int32_t iExitCode, bool bCancelled);
        void OnCreateFinished(std::int32_t iExitCode, bool bCancelled);
        void OnTick();
        void OnReplayTick();
        void OnProjectFilesChanged(plUiSpan<const plUiDirectoryChange> changes);
        void RegisterActions();
        double Now() const;

        // Shell.cpp
        void DrawTopBar(plUiContext& ref_ui, const plUiRect& rect);
        void DrawRail(plUiContext& ref_ui, const plUiRect& rect);
        void DrawStatusBar(plUiContext& ref_ui, const plUiRect& rect);
        void DrawStart(plUiContext& ref_ui, const plUiRect& rect);
        void DrawToasts(plUiContext& ref_ui, const plUiRect& client);
        void DrawPalette(plUiContext& ref_ui, const plUiRect& client);
        void DrawProjectMenu(plUiContext& ref_ui);
        void DrawSelectionMenus(plUiContext& ref_ui);

        // BuildView.cpp
        void DrawBuild(plUiContext& ref_ui, const plUiRect& rect);
        float DrawBuildHeader(plUiContext& ref_ui, const plUiRect& rect);
        float DrawErrorCard(plUiContext& ref_ui, const plUiRect& rect);
        void DrawTimeline(plUiContext& ref_ui, const plUiRect& rect);
        void DrawBuildTabs(plUiContext& ref_ui, const plUiRect& rect);
        void DrawProblems(plUiContext& ref_ui, const plUiRect& rect);
        void DrawActions(plUiContext& ref_ui, const plUiRect& rect);
        void DrawHistory(plUiContext& ref_ui, const plUiRect& rect);
        void DrawBuildAside(plUiContext& ref_ui, const plUiRect& rect);
        void DrawActionDetail(plUiContext& ref_ui, const plUiRect& rect, const BuildAction& action);
        void SelectAction(plUiStringView sKey);

        // ProjectView.cpp
        void DrawProject(plUiContext& ref_ui, const plUiRect& rect);
        void DrawExplorer(plUiContext& ref_ui, const plUiRect& rect);
        void DrawDetail(plUiContext& ref_ui, const plUiRect& rect);
        float DrawOverview(plUiContext& ref_ui, float x, float y, float fWidth);
        float DrawWorkspaceDetail(plUiContext& ref_ui, const WorkspaceInfo& workspace, float x, float y, float fWidth);
        float DrawTargetDetail(plUiContext& ref_ui, const TargetInfo& target, float x, float y, float fWidth);
        float DrawModuleDetail(plUiContext& ref_ui, const ModuleInfo& module, float x, float y, float fWidth);
        float DrawFileDetail(plUiContext& ref_ui, float x, float y, float fWidth);
        float DrawGraph(plUiContext& ref_ui, plUiStringView sKind, plUiStringView sName, float x, float y, float fWidth);
        float DrawTitle(plUiContext& ref_ui, float x, float y, float fWidth, plUiStringView sKind, plUiStringView sName);
        float DrawChips(plUiContext& ref_ui, plUiStringView sId, float x, float y, float fWidth, const plUiArray<plUiString>& items, plUiStringView sKind,
            plUiStringView sEmpty);
        void DrawModelList(plUiContext& ref_ui, const plUiRect& rect, plUiStringView sFilter);
        void DrawFilesTree(plUiContext& ref_ui, const plUiRect& rect, plUiStringView sFilter);
        void DrawSourcePane(plUiContext& ref_ui, const plUiRect& rect);
        void RebuildFileTree();

        // CoordinatorView.cpp / SettingsView.cpp / Sheets.cpp
        void DrawCoordinator(plUiContext& ref_ui, const plUiRect& rect);
        void DrawSettings(plUiContext& ref_ui, const plUiRect& rect);
        void DrawSheet(plUiContext& ref_ui, const plUiRect& client);
        void DrawNewRuleSheet(plUiContext& ref_ui, const plUiRect& rect);
        void DrawNewProjectSheet(plUiContext& ref_ui, const plUiRect& rect);
        void DrawIdeSheet(plUiContext& ref_ui, const plUiRect& rect);
        void DrawProjectFilesSheet(plUiContext& ref_ui, const plUiRect& rect);
        float DrawSheetScope(plUiContext& ref_ui, float x, float y, float fWidth, plUiString& out_sKind, plUiString& out_sName);
        float DrawSheetHeader(plUiContext& ref_ui, const plUiRect& rect, plUiStringView sTitle, plUiStringView sSubtitle);
        std::uint32_t TakeSheetClick();
        void AddSheetButton(plUiStringView sLabel, bool bPrimary, bool bQuiet, bool bDisabled = false, const char* szIcon = nullptr);
        bool BrowseFolder(plUiTextEditState& ref_edit, plUiStringView sTitle);
        /// How current a generator's files are for a workspace or target. out_pReplacedBy names the generator that
        /// wrote the same file afterwards.
        GeneratedState GeneratedStatus(const GeneratorInfo& generator, plUiStringView sKind, plUiStringView sName, plUiString* out_pReplacedBy = nullptr) const;
        std::uint64_t NewestRuleTime() const;
        GeneratorScope MakeGeneratorScope(plUiStringView sKind, plUiStringView sName) const;
        void OpenGeneratedProject(const GeneratorInfo& generator, plUiStringView sName);
        void SaveSheetGenerators();

        // Theme and frame
        plUiActionRegistry m_Actions;
        plUiContext* m_pUi = nullptr;
        bool m_bStarted = false;
        std::uint32_t m_uiTickTimer = 0;
        std::uint32_t m_uiCoordinatorTimer = 0;
        std::uint32_t m_uiReplayTimer = 0;

        // Processes
        plUiProcess m_BuildProcess;
        plUiProcess m_InspectProcess;
        plUiProcess m_PlatformsProcess;
        plUiProcess m_GeneratorsProcess;
        plUiProcess m_CoordinatorStatusProcess;
        plUiProcess m_CoordinatorProcess;
        plUiProcess m_CreateProcess;
        plUiString m_sInspectOutput;
        plUiString m_sInspectError;
        plUiString m_sPlatformsOutput;
        plUiString m_sGeneratorsOutput;
        bool m_bGeneratorsFromCli = false;
        plUiString m_sCoordinatorStatusOutput;
        plUiString m_sCreateOutput;
        double m_fCoordinatorStatusStarted = 0.0;
        bool m_bCoordinatorStopRequested = false;
        bool m_bReinspectPending = false;
        plUiString m_sInspectedSelection; ///< platform|arch|configuration the model was read for

        // Replay
        plUiArray<plUiString> m_ReplayLines;
        std::uint32_t m_uiReplayLine = 0;

        // Generate
        plUiString m_sGenerateKind;
        plUiString m_sGenerateName;
        plUiString m_sGenerateIde;  ///< the id of the IDE generator used last
        plUiString m_sGenerateOpen; ///< the generator whose project opens when the run is over
        GenerateRun m_GenerateRun; ///< the generators running now, or the ones that ran last
        GeneratorScope m_GenerateScope;
        mutable std::uint64_t m_uiNewestRuleTime = 0;
        mutable double m_fNewestRuleTimeRead = -1.0;

        // Toasts and palette
        std::deque<ToastEntry> m_Toasts;
        std::uint32_t m_uiNextToastId = 1;
        bool m_bPaletteOpen = false;
        bool m_bPaletteJustOpened = false;
        plUiTextEditState m_PaletteQuery;
        plUiArray<PaletteCommand> m_PaletteCommands;
        std::uint32_t m_uiPaletteSelection = 0;

        // Menus in the top bar
        plUiId m_uiOpenMenu = 0;
        plUiRect m_MenuAnchor;
        plUiString m_sMenuName;

        // Sheets
        Sheet m_Sheet = Sheet::None;
        plUiTextEditState m_SheetName;
        plUiTextEditState m_SheetFolder;
        std::uint32_t m_uiSheetType = 0;
        plUiArray<bool> m_SheetRelated;
        plUiString m_sSheetError;
        std::uint32_t m_uiSheetIde = 0;
        std::uint32_t m_uiSheetScope = 0;
        bool m_bSheetCompileCommands = false;
        plUiArray<plUiString> m_SheetGenerators; ///< ticked in the Project files sheet
        plUiString m_sCreatedKind;
        plUiString m_sCreatedName;
        struct SheetButton
        {
            plUiString m_sLabel;
            bool m_bPrimary = false;
            bool m_bQuiet = false;
            bool m_bDisabled = false;
            const char* m_szIcon = nullptr;
        };
        plUiArray<SheetButton> m_SheetButtons; ///< the footer, laid out by the sheet each frame
        std::uint32_t m_uiSheetClicked = plUiInvalidIndex;
        bool m_bSheetNeedsOpen = false;
        bool m_bShowSheetPending = false; ///< --show names a sheet that waits for the rules
        bool m_bSheetFocusName = false;
        float m_fSheetContent = 600.0f;
        plUiVec2 m_vSheetScroll = plUiVec2::MakeZero();

        // Build screen widgets
        plUiTreeState m_ProblemsTree;
        plUiTableState m_ActionsTable;
        plUiTextEditState m_ActionsSearch;
        std::uint32_t m_uiActionsFilter = 0;
        plUiArray<std::uint32_t> m_ActionRows;
        plUiTableState m_HistoryTable;
        plUiVec2 m_vTimelineScroll = plUiVec2::MakeZero();
        plUiVec2 m_vBuildScroll = plUiVec2::MakeZero();
        float m_fBuildContent = 1000.0f;    ///< height of the scrolled Build column, from the last frame
        float m_fTimelineNatural = 200.0f;  ///< height the timeline needs for every lane, from the last frame
        plUiVec2 m_vAsideScroll = plUiVec2::MakeZero();
        float m_fAsideContent = 600.0f;
        plUiLogBuffer m_ActionOutput;
        plUiLogViewState m_ActionOutputView;
        plUiString m_sActionOutputKey;
        std::uint32_t m_uiStdTab = 0;

        // Project screen widgets
        std::uint32_t m_uiExplorerMode = 0; ///< build model, files
        plUiTextEditState m_ExplorerFilter;
        plUiVec2 m_vExplorerScroll = plUiVec2::MakeZero();
        float m_fExplorerContent = 400.0f;
        plUiArray<std::uint32_t> m_FileMatches; ///< files matching the filter, shown flat
        std::uint64_t m_uiFileContext = 0xFFFFFFFFFFFFFFFFull;
        plUiTreeState m_FilesTree;
        struct FileNode
        {
            plUiString m_sPath; ///< relative to the project
            plUiString m_sName;
            bool m_bFolder = false;
            plUiArray<std::uint32_t> m_Children;
        };
        plUiArray<FileNode> m_Files;
        bool m_bFilesDirty = true;
        plUiDirectoryWatcher m_Watcher;
        plUiVec2 m_vDetailScroll = plUiVec2::MakeZero();
        plUiVec2 m_vGraphScroll = plUiVec2::MakeZero();
        bool m_bGraphScrollToFocus = false;
        float m_fExplorerWidth = 0.0f; // 0 until the splitter is dragged: then it follows the window
        float m_fDetailContent = 800.0f;
        float m_fSourceSplit = 420.0f;
        plUiString m_sHoveredNode;

        // Coordinator and settings widgets
        plUiTextEditState m_CoordinatorAddressEdit;
        plUiTableState m_AgentsTable;
        plUiTableState m_WorkTable;
        plUiVec2 m_vCoordinatorScroll = plUiVec2::MakeZero();
        float m_fCoordinatorContent = 800.0f;
        plUiTextEditState m_CliPathEdit;
        plUiTextEditState m_EditorEdit;
        plUiTextEditState m_SettingsAddressEdit;
        plUiSpinBoxState m_JobsSpin;
        plUiVec2 m_vSettingsScroll = plUiVec2::MakeZero();
        float m_fSettingsContent = 1200.0f;

        // Headless picture
        std::uint32_t m_uiFrame = 0;

        friend class WorkbenchFriend;
    };
}
