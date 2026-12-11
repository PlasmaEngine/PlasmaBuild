// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#include <PlasmaBuildUIModel/BuildState.h>

#include <PlasmaBuildUIModel/Containers.h>
#include <PlasmaBuildUIModel/Json.h>
#include <UiBase/UiMath.h>
#include <UiBase/UiString.h>

namespace PlasmaBuild::Workbench
{
    void BuildState::Begin(plUiStringView sOperation, plUiStringView sTarget, plUiStringView sPlatform, plUiStringView sArchitecture, plUiStringView sConfiguration,
        plUiStringView sExecutor, bool bDistributed, std::int64_t iStartedAtUnixSeconds)
    {
        const plUiString sLocalAgent(m_sLocalAgentName);
        *this = BuildState();
        m_sLocalAgentName = sLocalAgent;
        m_Phase = BuildPhase::Running;
        m_sOperation = sOperation;
        m_sTarget = sTarget;
        m_sPlatform = sPlatform;
        m_sArchitecture = sArchitecture;
        m_sConfiguration = sConfiguration;
        m_sExecutor = sExecutor;
        m_bDistributed = bDistributed;
        m_iStartedAtUnixSeconds = iStartedAtUnixSeconds;
    }

    std::uint32_t BuildState::GetOrAddAction(plUiStringView sKey, plUiStringView sTarget, plUiStringView sId)
    {
        std::uint32_t uiIndex = 0;
        if (TryGetValue(m_ActionIndex, plUiString(sKey), uiIndex))
        {
            return uiIndex;
        }

        uiIndex = static_cast<std::uint32_t>(m_Actions.size());
        BuildAction& action = m_Actions.emplace_back();
        action.m_sKey = sKey;
        action.m_sTarget = sTarget;
        action.m_sId = sId;
        m_ActionIndex.insert_or_assign(plUiString(sKey), uiIndex);
        return uiIndex;
    }

    std::int32_t BuildState::ApplyEvent(const BuildEvent& event, double fNowMs)
    {
        switch (event.m_Type)
        {
            case BuildEventType::TargetCompleted:
            {
                for (BuildAction& action : m_Actions)
                {
                    if (action.m_State == ActionState::Pending && action.m_sTarget == event.m_sTarget)
                    {
                        action.m_State = event.m_bSuccess ? ActionState::UpToDate : ActionState::NotRun;
                    }
                }

                return -1;
            }

            case BuildEventType::BuildResult:
            {
                m_Result = event.m_Result;

                // The result's diagnostics come from the CLI's own parser and replace what the output scan found.
                if (m_Result.m_bValid && !m_Result.m_Diagnostics.empty())
                {
                    plUiArray<Diagnostic> scanned = m_Problems;
                    m_Problems.clear();
                    m_ProblemKeys.clear();
                    for (const Diagnostic& diagnostic : m_Result.m_Diagnostics)
                    {
                        Diagnostic copy = diagnostic;
                        for (const Diagnostic& found : scanned)
                        {
                            if (found.Key() == copy.Key())
                            {
                                copy.m_sActionKey = found.m_sActionKey;
                                break;
                            }
                        }

                        AddProblem(copy);
                    }
                }

                return -1;
            }

            case BuildEventType::ActionPlan:
            case BuildEventType::ActionStarted:
            case BuildEventType::ActionCompleted:
                break;

            default:
                return -1;
        }

        const plUiString sKey(event.ActionKey());
        const std::uint32_t uiIndex = GetOrAddAction(sKey, event.m_sTarget, event.m_sActionId);
        BuildAction& action = m_Actions[uiIndex];

        if (!event.m_sModule.empty())
        {
            action.m_sModule = event.m_sModule == "Target:pre" ? plUiString("Pre-build steps") : event.m_sModule == "Target:post" ? plUiString("Post-build steps") : event.m_sModule;
        }

        if (!event.m_sAction.empty()) action.m_sName = event.m_sAction;
        if (!event.m_sActionType.empty()) action.m_sType = event.m_sActionType;
        if (!event.m_sCommand.empty()) action.m_sCommand = event.m_sCommand;
        if (!event.m_sWorkingDirectory.empty()) action.m_sWorkingDirectory = event.m_sWorkingDirectory;
        if (!event.m_Inputs.empty()) action.m_Inputs = event.m_Inputs;
        if (!event.m_Outputs.empty()) action.m_Outputs = event.m_Outputs;
        if (action.m_sName.empty()) action.m_sName = action.m_sId;

        if (event.m_Type == BuildEventType::ActionStarted)
        {
            action.m_State = ActionState::Running;
            action.m_fStartMs = fNowMs;
        }
        else if (event.m_Type == BuildEventType::ActionCompleted)
        {
            action.m_bRemote = event.m_bRemote;
            action.m_State = !event.m_bSuccess ? ActionState::Failed : event.m_bCached ? ActionState::Cached : ActionState::Done;
            action.m_sAgent = !event.m_sAgent.empty() ? event.m_sAgent : action.m_bRemote ? plUiString() : m_sLocalAgentName;
            action.m_fDurationMs = event.m_fDurationMs;
            action.m_iExitCode = event.m_iExitCode;
            action.m_sStandardOutput = event.m_sStandardOutput;
            action.m_sStandardError = event.m_sStandardError;
            action.m_fEndMs = fNowMs;
            if (action.m_fStartMs < 0.0 || action.m_bRemote)
            {
                action.m_fStartMs = plUiMath::Max(0.0, fNowMs - event.m_fDurationMs);
            }

            ScanOutput(action.m_sStandardOutput, sKey);
            ScanOutput(action.m_sStandardError, sKey);
        }

        return static_cast<std::int32_t>(uiIndex);
    }

    void BuildState::AddProblem(Diagnostic diagnostic)
    {
        const plUiString sKey(diagnostic.Key());
        if (m_ProblemKeys.contains(sKey))
        {
            if (!diagnostic.m_sActionKey.empty())
            {
                for (Diagnostic& existing : m_Problems)
                {
                    if (existing.m_sActionKey.empty() && existing.Key() == sKey)
                    {
                        existing.m_sActionKey = diagnostic.m_sActionKey;
                    }
                }
            }

            return;
        }

        if (m_Problems.size() >= kMaxProblems)
        {
            return;
        }

        m_ProblemKeys.insert(sKey);
        m_Problems.push_back(std::move(diagnostic));
    }

    void BuildState::ScanOutput(plUiStringView sText, plUiStringView sActionKey)
    {
        const char* pLineStart = sText.data();
        const char* const pEnd = (sText.data() + sText.size());
        while (pLineStart < pEnd)
        {
            const char* pLineEnd = pLineStart;
            while (pLineEnd < pEnd && *pLineEnd != '\n')
            {
                ++pLineEnd;
            }

            Diagnostic diagnostic;
            if (ParseDiagnosticLine(plUiStringView(pLineStart, pLineEnd), diagnostic))
            {
                diagnostic.m_sActionKey = sActionKey;
                AddProblem(std::move(diagnostic));
            }

            pLineStart = pLineEnd + 1;
        }
    }

    void BuildState::Finish(bool bSuccess, bool bCancelled, double fElapsedMs)
    {
        m_fElapsedMs = fElapsedMs;
        for (BuildAction& action : m_Actions)
        {
            if (!action.IsFinished())
            {
                action.m_State = bSuccess ? ActionState::UpToDate : ActionState::NotRun;
            }
        }

        m_Phase = bCancelled ? BuildPhase::Cancelled : bSuccess ? BuildPhase::Succeeded : BuildPhase::Failed;
    }

    void BuildState::ApplyTrace(const plUiArray<TracedAction>& trace)
    {
        for (const TracedAction& traced : trace)
        {
            std::uint32_t uiIndex = 0;
            if (!TryGetValue(m_ActionIndex, traced.ActionKey(), uiIndex))
            {
                continue;
            }

            BuildAction& action = m_Actions[uiIndex];
            action.m_fStartMs = traced.m_fStartMs;
            action.m_fEndMs = traced.m_fStartMs + traced.m_fDurationMs;
            action.m_uiSlot = traced.m_uiSlot;
            if (!traced.m_sAgent.empty())
            {
                action.m_sAgent = traced.m_sAgent;
            }
        }
    }

    const BuildAction* BuildState::FindAction(plUiStringView sKey) const
    {
        std::uint32_t uiIndex = 0;
        return TryGetValue(m_ActionIndex, plUiString(sKey), uiIndex) ? &m_Actions[uiIndex] : nullptr;
    }

    BuildCounts BuildState::Counts() const
    {
        BuildCounts counts;
        counts.m_uiTotal = static_cast<std::uint32_t>(m_Actions.size());
        for (const BuildAction& action : m_Actions)
        {
            switch (action.m_State)
            {
                case ActionState::Pending: ++counts.m_uiPending; break;
                case ActionState::Running: ++counts.m_uiRunning; break;
                case ActionState::Done:
                    ++counts.m_uiRan;
                    ++(action.m_bRemote ? counts.m_uiRanRemote : counts.m_uiRanLocal);
                    break;
                case ActionState::Cached: ++counts.m_uiCached; break;
                case ActionState::Failed: ++counts.m_uiFailed; break;
                case ActionState::UpToDate: ++counts.m_uiUpToDate; break;
                case ActionState::NotRun: ++counts.m_uiNotRun; break;
            }
        }

        return counts;
    }

    std::uint32_t BuildState::ErrorCount() const
    {
        std::uint32_t uiErrors = 0;
        for (const Diagnostic& problem : m_Problems)
        {
            uiErrors += problem.m_bError ? 1 : 0;
        }

        return uiErrors;
    }

    std::uint32_t BuildState::WarningCount() const
    {
        return static_cast<std::uint32_t>(m_Problems.size()) - ErrorCount();
    }

    void BuildState::Modules(plUiArray<ModuleProgress>& out_modules) const
    {
        out_modules.clear();
        for (const BuildAction& action : m_Actions)
        {
            const plUiStringView sModule = action.m_sModule.empty() ? plUiStringView(action.m_sTarget) : plUiStringView(action.m_sModule);
            ModuleProgress* pProgress = nullptr;
            for (ModuleProgress& progress : out_modules)
            {
                if (progress.m_sModule == sModule)
                {
                    pProgress = &progress;
                    break;
                }
            }

            if (pProgress == nullptr)
            {
                pProgress = &out_modules.emplace_back();
                pProgress->m_sModule = sModule;
            }

            ++pProgress->m_uiTotal;
            pProgress->m_uiFinished += action.IsFinished() ? 1 : 0;
            pProgress->m_uiFailed += action.m_State == ActionState::Failed ? 1 : 0;
            pProgress->m_uiRunning += action.m_State == ActionState::Running ? 1 : 0;
        }
    }

    void BuildState::SlowestActions(std::uint32_t uiCount, plUiArray<std::uint32_t>& out_indices) const
    {
        out_indices.clear();
        for (std::uint32_t i = 0; i < m_Actions.size(); ++i)
        {
            const ActionState state = m_Actions[i].m_State;
            if (state == ActionState::Done || state == ActionState::Failed)
            {
                out_indices.push_back(i);
            }
        }

        std::sort(out_indices.begin(), out_indices.end(), [this](std::uint32_t a, std::uint32_t b)
            { return m_Actions[a].m_fDurationMs > m_Actions[b].m_fDurationMs; });

        if (out_indices.size() > uiCount)
        {
            out_indices.resize(uiCount);
        }
    }

    double BuildState::EstimateRemainingMs() const
    {
        const BuildCounts counts = Counts();
        if (m_Phase != BuildPhase::Running || counts.Finished() == 0 || counts.m_uiTotal == 0)
        {
            return -1.0;
        }

        return m_fElapsedMs * (counts.m_uiTotal - counts.Finished()) / counts.Finished();
    }

    BuildRecord MakeRecord(const BuildState& build, plUiStringView sWhen)
    {
        const BuildCounts counts = build.Counts();
        BuildRecord record;
        record.m_sWhen = sWhen;
        record.m_sOperation = build.m_sOperation;
        record.m_sTarget = build.m_sTarget;
        record.m_sPlatform = build.m_sPlatform;
        record.m_sArchitecture = build.m_sArchitecture;
        record.m_sConfiguration = build.m_sConfiguration;
        record.m_sExecutor = build.m_sExecutor;
        record.m_sResult = build.m_Phase == BuildPhase::Cancelled ? "cancelled" : build.m_Phase == BuildPhase::Succeeded ? "succeeded" : "failed";
        record.m_fDurationMs = build.m_fElapsedMs;
        record.m_uiRan = counts.m_uiRan;
        record.m_uiCached = counts.m_uiCached;
        record.m_uiSkipped = counts.m_uiUpToDate;
        record.m_uiFailed = counts.m_uiFailed;
        record.m_uiErrors = build.ErrorCount();
        record.m_uiWarnings = build.WarningCount();
        return record;
    }

    void ReadHistory(plUiStringView sJson, plUiArray<BuildRecord>& out_records)
    {
        out_records.clear();

        // The history is a top-level array; wrap it so the object reader can take it.
        plUiString wrapped = plUiString8::Concat("{\"records\":", sJson.empty() ? plUiStringView("[]") : sJson, "}");

        plUiJsonValue root;
        const plUiJsonValue::ArrayType* pRecords = Json::ParseObject(wrapped, root) ? Json::Array(root, "records") : nullptr;
        if (pRecords == nullptr)
        {
            return;
        }

        for (const plUiJsonValue& value : *pRecords)
        {
            if (!value.IsObject())
            {
                continue;
            }

            const plUiJsonValue& json = value;
            BuildRecord& record = out_records.emplace_back();
            record.m_sWhen = Json::String(json, "when");
            record.m_sOperation = Json::String(json, "operation");
            record.m_sTarget = Json::String(json, "target");
            record.m_sPlatform = Json::String(json, "platform");
            record.m_sArchitecture = Json::String(json, "architecture");
            record.m_sConfiguration = Json::String(json, "configuration");
            record.m_sExecutor = Json::String(json, "executor");
            record.m_sResult = Json::String(json, "result");
            record.m_fDurationMs = Json::Number(json, "durationMs");
            record.m_uiRan = static_cast<std::uint32_t>(Json::Int(json, "ran"));
            record.m_uiCached = static_cast<std::uint32_t>(Json::Int(json, "cached"));
            record.m_uiSkipped = static_cast<std::uint32_t>(Json::Int(json, "skipped"));
            record.m_uiFailed = static_cast<std::uint32_t>(Json::Int(json, "failed"));
            record.m_uiErrors = static_cast<std::uint32_t>(Json::Int(json, "errors"));
            record.m_uiWarnings = static_cast<std::uint32_t>(Json::Int(json, "warnings"));
        }
    }

    plUiString WriteHistory(const plUiArray<BuildRecord>& records)
    {
        plUiString json("[");
        for (std::uint32_t i = 0; i < records.size(); ++i)
        {
            const BuildRecord& record = records[i];
            json += i == 0 ? "{" : ",{";

            auto text = [&json](plUiStringView sKey, plUiStringView sValue, bool bFirst = false)
            {
                json += plUiString8::Concat(bFirst ? "\"" : ",\"", sKey, "\":");
                Json::AppendQuoted(json, sValue);
            };

            auto number = [&json](plUiStringView sKey, double fValue)
            {
                plUiString8::AppendFormat(json, ",\"{}\":{}", sKey, static_cast<std::int64_t>(fValue));
            };

            text("when", record.m_sWhen, true);
            text("operation", record.m_sOperation);
            text("target", record.m_sTarget);
            text("platform", record.m_sPlatform);
            text("architecture", record.m_sArchitecture);
            text("configuration", record.m_sConfiguration);
            text("executor", record.m_sExecutor);
            text("result", record.m_sResult);
            number("durationMs", record.m_fDurationMs);
            number("ran", record.m_uiRan);
            number("cached", record.m_uiCached);
            number("skipped", record.m_uiSkipped);
            number("failed", record.m_uiFailed);
            number("errors", record.m_uiErrors);
            number("warnings", record.m_uiWarnings);
            json += "}";
        }

        json += "]";
        return json;
    }

    void AddToHistory(plUiArray<BuildRecord>& ref_records, const BuildRecord& record)
    {
        ref_records.insert(ref_records.begin() + 0, record);
        if (ref_records.size() > kMaxHistory)
        {
            ref_records.resize(kMaxHistory);
        }
    }
}
