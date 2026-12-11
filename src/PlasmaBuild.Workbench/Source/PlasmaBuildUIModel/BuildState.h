// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#pragma once

#include <PlasmaBuildUIModel/BuildEvents.h>
#include <PlasmaBuildUIModel/Diagnostics.h>
#include <PlasmaBuildUIModel/Trace.h>
#include <UiBase/UiString.h>

namespace PlasmaBuild::Workbench
{
    enum class ActionState
    {
        Pending,   ///< planned, not started
        Running,
        Done,      ///< ran and succeeded
        Cached,    ///< restored from the cache
        Failed,
        UpToDate,  ///< not needed: its target finished without it
        NotRun,    ///< not run because something failed or the build was cancelled
    };

    /// One action of a build, filled in from the build events.
    struct BuildAction
    {
        plUiString m_sKey; ///< "target|actionId"
        plUiString m_sId;
        plUiString m_sTarget;
        plUiString m_sModule;
        plUiString m_sName;
        plUiString m_sType;
        plUiString m_sCommand;
        plUiString m_sWorkingDirectory;
        plUiArray<plUiString> m_Inputs;
        plUiArray<plUiString> m_Outputs;
        ActionState m_State = ActionState::Pending;
        bool m_bRemote = false;
        plUiString m_sAgent;
        double m_fStartMs = -1.0; ///< since the build started; -1 until known
        double m_fEndMs = -1.0;
        double m_fDurationMs = 0.0;
        std::int32_t m_iExitCode = 0;
        std::uint32_t m_uiSlot = 0; ///< worker slot on this PC, from the trace
        plUiString m_sStandardOutput;
        plUiString m_sStandardError;

        bool IsFinished() const { return m_State != ActionState::Pending && m_State != ActionState::Running; }
    };

    struct BuildCounts
    {
        std::uint32_t m_uiTotal = 0;
        std::uint32_t m_uiPending = 0;
        std::uint32_t m_uiRunning = 0;
        std::uint32_t m_uiRan = 0;
        std::uint32_t m_uiRanLocal = 0;
        std::uint32_t m_uiRanRemote = 0;
        std::uint32_t m_uiCached = 0;
        std::uint32_t m_uiFailed = 0;
        std::uint32_t m_uiUpToDate = 0;
        std::uint32_t m_uiNotRun = 0;

        std::uint32_t Finished() const { return m_uiRan + m_uiCached + m_uiFailed + m_uiUpToDate + m_uiNotRun; }
    };

    /// Progress of the actions of one module.
    struct ModuleProgress
    {
        plUiString m_sModule;
        std::uint32_t m_uiTotal = 0;
        std::uint32_t m_uiFinished = 0;
        std::uint32_t m_uiFailed = 0;
        std::uint32_t m_uiRunning = 0;
    };

    enum class BuildPhase
    {
        Never,
        Running,
        Succeeded,
        Failed,
        Cancelled,
    };

    /// The build the Build screen shows: the one running now, or the last one.
    class BuildState
    {
    public:
        static constexpr std::uint32_t kMaxProblems = 2000;

        BuildPhase m_Phase = BuildPhase::Never;
        plUiString m_sOperation; ///< Build or Rebuild
        plUiString m_sTarget;
        plUiString m_sPlatform;
        plUiString m_sArchitecture;
        plUiString m_sConfiguration;
        plUiString m_sExecutor; ///< how it ran, in words: "this PC" or "this PC and agents"
        bool m_bDistributed = false;
        std::int64_t m_iStartedAtUnixSeconds = 0;
        double m_fElapsedMs = 0.0;
        plUiString m_sLocalAgentName; ///< the machine name shown for actions that ran here
        BuildResult m_Result;       ///< the CLI's final result, when it sent one

        void Begin(plUiStringView sOperation, plUiStringView sTarget, plUiStringView sPlatform, plUiStringView sArchitecture, plUiStringView sConfiguration,
            plUiStringView sExecutor, bool bDistributed, std::int64_t iStartedAtUnixSeconds);

        /// Applies an event. fNowMs is the time since the build started. Returns the index of the action that changed,
        /// or -1.
        std::int32_t ApplyEvent(const BuildEvent& event, double fNowMs);

        /// Scans a line of ordinary output for compiler and linker messages.
        void ScanOutput(plUiStringView sText, plUiStringView sActionKey = {});

        /// Ends the build. Actions still pending or running become up to date (success) or not run.
        void Finish(bool bSuccess, bool bCancelled, double fElapsedMs);

        /// Replaces the start and end times and worker slots with the trace's exact ones.
        void ApplyTrace(const plUiArray<TracedAction>& trace);

        const plUiArray<BuildAction>& GetActions() const { return m_Actions; }
        const BuildAction* FindAction(plUiStringView sKey) const;
        const plUiArray<Diagnostic>& GetProblems() const { return m_Problems; }

        BuildCounts Counts() const;
        std::uint32_t ErrorCount() const;
        std::uint32_t WarningCount() const;

        /// Per-module progress, in the order modules first appeared.
        void Modules(plUiArray<ModuleProgress>& out_modules) const;

        /// Indices of the finished actions that took longest, slowest first.
        void SlowestActions(std::uint32_t uiCount, plUiArray<std::uint32_t>& out_indices) const;

        /// Estimated milliseconds left, from the pace so far. Negative when there is no estimate yet.
        double EstimateRemainingMs() const;

    private:
        std::uint32_t GetOrAddAction(plUiStringView sKey, plUiStringView sTarget, plUiStringView sId);
        void AddProblem(Diagnostic diagnostic);

        plUiArray<BuildAction> m_Actions;
        plUiHashMap<plUiString, std::uint32_t> m_ActionIndex;
        plUiArray<Diagnostic> m_Problems;
        plUiHashSet<plUiString> m_ProblemKeys;
    };

    /// A finished build, kept in the history.
    struct BuildRecord
    {
        plUiString m_sWhen; ///< ISO 8601 local time, as the Qt Workbench stored it
        plUiString m_sOperation;
        plUiString m_sTarget;
        plUiString m_sPlatform;
        plUiString m_sArchitecture;
        plUiString m_sConfiguration;
        plUiString m_sExecutor;
        plUiString m_sResult; ///< succeeded, failed or cancelled
        double m_fDurationMs = 0.0;
        std::uint32_t m_uiRan = 0;
        std::uint32_t m_uiCached = 0;
        std::uint32_t m_uiSkipped = 0;
        std::uint32_t m_uiFailed = 0;
        std::uint32_t m_uiErrors = 0;
        std::uint32_t m_uiWarnings = 0;
    };

    inline constexpr std::uint32_t kMaxHistory = 30;

    BuildRecord MakeRecord(const BuildState& build, plUiStringView sWhen);

    /// Reads and writes the history as a compact JSON array, the format the Qt Workbench used.
    void ReadHistory(plUiStringView sJson, plUiArray<BuildRecord>& out_records);
    plUiString WriteHistory(const plUiArray<BuildRecord>& records);

    /// Adds a record to the front and keeps at most kMaxHistory.
    void AddToHistory(plUiArray<BuildRecord>& ref_records, const BuildRecord& record);
}
