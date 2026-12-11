// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#pragma once

#include <PlasmaBuildUIModel/Diagnostics.h>
#include <UiBase/UiJson.h>
#include <UiBase/UiString.h>

namespace PlasmaBuild::Workbench
{
    /// The prefix of the JSON event lines `plasmabuild build --emit-events` prints on stdout.
    inline constexpr const char* kEventPrefix = "@@PB_EVENT@@";

    enum class BuildEventType
    {
        Unknown,
        ModulePlan,
        ActionPlan,
        ActionStarted,
        ActionCompleted,
        TargetCompleted,
        BuildResult,
    };

    /// The outcome of one target, from the final build result.
    struct TargetResult
    {
        plUiString m_sName;
        plUiString m_sStatus; ///< succeeded, upToDate, failed, notBuilt or wouldRun
        double m_fDurationMs = 0.0;
    };

    /// The final build result (`BuildResultDocument`), sent as the last event and also written by --result-json.
    struct BuildResult
    {
        bool m_bValid = false;
        bool m_bSuccess = false;
        std::int32_t m_iExitCode = 0;
        double m_fDurationMs = 0.0;
        std::uint32_t m_uiTotalActions = 0;
        std::uint32_t m_uiExecuted = 0;
        std::uint32_t m_uiFailed = 0;
        std::uint32_t m_uiSkipped = 0;
        std::uint32_t m_uiCached = 0;
        plUiArray<TargetResult> m_Targets;
        plUiArray<Diagnostic> m_Diagnostics; ///< errors first, then warnings

        const TargetResult* FindTarget(plUiStringView sName) const;
    };

    /// One build event.
    struct BuildEvent
    {
        BuildEventType m_Type = BuildEventType::Unknown;
        plUiString m_sTarget;
        plUiString m_sModule;
        plUiString m_sActionId;
        plUiString m_sAction;
        plUiString m_sActionType;
        plUiString m_sCommand;
        plUiString m_sWorkingDirectory;
        plUiArray<plUiString> m_Inputs;
        plUiArray<plUiString> m_Outputs;
        bool m_bSuccess = false;
        bool m_bCached = false;
        bool m_bRemote = false;
        bool m_bUpToDate = false;
        plUiString m_sAgent;
        double m_fDurationMs = 0.0;
        std::int32_t m_iExitCode = -1;
        plUiString m_sStandardOutput;
        plUiString m_sStandardError;
        std::uint32_t m_uiTotalActions = 0;
        BuildResult m_Result; ///< for BuildResult events

        /// "target|actionId": actions are keyed by both, since action ids repeat between targets.
        plUiString ActionKey() const;
    };

    /// Reads an event line. Returns false for lines that are not events, which are ordinary output.
    bool ParseEventLine(plUiStringView sLine, BuildEvent& out_event);

    /// Reads a result document, from the buildResult event or a --result-json file.
    void ReadBuildResult(const plUiJsonValue& json, BuildResult& out_result);
    bool ReadBuildResultFile(plUiStringView sJson, BuildResult& out_result);
}
