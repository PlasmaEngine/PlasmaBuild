// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#include <PlasmaBuildUIModel/BuildEvents.h>

#include <PlasmaBuildUIModel/Json.h>
#include <PlasmaBuildUIModel/Text.h>
#include <UiBase/UiString.h>

namespace PlasmaBuild::Workbench
{
    const TargetResult* BuildResult::FindTarget(plUiStringView sName) const
    {
        for (const TargetResult& target : m_Targets)
        {
            if (plUiString8::IsEqualNoCase(plUiStringView(target.m_sName), sName))
            {
                return &target;
            }
        }

        return nullptr;
    }

    plUiString BuildEvent::ActionKey() const
    {
        plUiString key;
        key = plUiString8::Format("{}|{}", m_sTarget, m_sActionId);
        return key;
    }

    namespace
    {
        BuildEventType ParseType(plUiStringView sType)
        {
            if (sType == "modulePlan") return BuildEventType::ModulePlan;
            if (sType == "actionPlan") return BuildEventType::ActionPlan;
            if (sType == "actionStarted") return BuildEventType::ActionStarted;
            if (sType == "actionCompleted") return BuildEventType::ActionCompleted;
            if (sType == "targetCompleted") return BuildEventType::TargetCompleted;
            if (sType == "buildResult") return BuildEventType::BuildResult;
            return BuildEventType::Unknown;
        }

        void ReadDiagnostics(const plUiJsonValue& json, plUiStringView sKey, bool bError, plUiArray<Diagnostic>& out_diagnostics)
        {
            const plUiJsonValue::ArrayType* pArray = Json::Array(json, sKey);
            if (pArray == nullptr)
            {
                return;
            }

            for (const plUiJsonValue& value : *pArray)
            {
                if (!value.IsObject())
                {
                    continue;
                }

                const plUiJsonValue& item = value;
                Diagnostic& diagnostic = out_diagnostics.emplace_back();
                diagnostic.m_bError = bError;
                diagnostic.m_sFile = Json::String(item, "file");
                diagnostic.m_uiLine = static_cast<std::uint32_t>(Json::Int(item, "line"));
                diagnostic.m_uiColumn = static_cast<std::uint32_t>(Json::Int(item, "column"));
                diagnostic.m_sCode = Json::String(item, "code");
                diagnostic.m_sMessage = Json::String(item, "message");
            }
        }
    }

    void ReadBuildResult(const plUiJsonValue& json, BuildResult& out_result)
    {
        out_result = BuildResult();
        out_result.m_bValid = true;
        out_result.m_bSuccess = Json::Bool(json, "success");
        out_result.m_iExitCode = static_cast<std::int32_t>(Json::Int(json, "exitCode"));
        out_result.m_fDurationMs = Json::Number(json, "durationMs");

        if (const plUiJsonValue* pCounts = Json::Object(json, "counts"))
        {
            out_result.m_uiTotalActions = static_cast<std::uint32_t>(Json::Int(*pCounts, "totalActions"));
            out_result.m_uiExecuted = static_cast<std::uint32_t>(Json::Int(*pCounts, "executed"));
            out_result.m_uiFailed = static_cast<std::uint32_t>(Json::Int(*pCounts, "failed"));
            out_result.m_uiSkipped = static_cast<std::uint32_t>(Json::Int(*pCounts, "skipped"));
            out_result.m_uiCached = static_cast<std::uint32_t>(Json::Int(*pCounts, "cached"));
        }

        if (const plUiJsonValue::ArrayType* pTargets = Json::Array(json, "targets"))
        {
            for (const plUiJsonValue& value : *pTargets)
            {
                if (value.IsObject())
                {
                    const plUiJsonValue& item = value;
                    TargetResult& target = out_result.m_Targets.emplace_back();
                    target.m_sName = Json::String(item, "name");
                    target.m_sStatus = Json::String(item, "status");
                    target.m_fDurationMs = Json::Number(item, "durationMs");
                }
            }
        }

        ReadDiagnostics(json, "errors", true, out_result.m_Diagnostics);
        ReadDiagnostics(json, "warnings", false, out_result.m_Diagnostics);
    }

    bool ReadBuildResultFile(plUiStringView sJson, BuildResult& out_result)
    {
        plUiJsonValue root;
        if (!Json::ParseObject(sJson, root))
        {
            out_result = BuildResult();
            return false;
        }

        ReadBuildResult(root, out_result);
        return true;
    }

    bool ParseEventLine(plUiStringView sLine, BuildEvent& out_event)
    {
        Text::Trim(sLine, "\r\n");
        if (!sLine.starts_with(kEventPrefix))
        {
            return false;
        }

        plUiJsonValue json;
        if (!Json::ParseObject(plUiStringView(sLine).substr(plUiStringView(kEventPrefix).size()), json))
        {
            return false;
        }

        BuildEvent event;
        event.m_Type = ParseType(Json::String(json, "eventType"));
        event.m_sTarget = Json::String(json, "target");
        event.m_sModule = Json::String(json, "module");
        event.m_sActionId = Json::String(json, "actionId");
        event.m_sAction = Json::String(json, "action");
        event.m_sActionType = Json::String(json, "actionType");
        event.m_sCommand = Json::String(json, "command");
        event.m_sWorkingDirectory = Json::String(json, "workingDirectory");
        Json::StringList(json, "inputs", event.m_Inputs);
        Json::StringList(json, "outputs", event.m_Outputs);
        event.m_bSuccess = Json::Bool(json, "success");
        event.m_bCached = Json::Bool(json, "cached");
        event.m_bRemote = Json::Bool(json, "remote");
        event.m_bUpToDate = Json::Bool(json, "upToDate");
        event.m_sAgent = Json::String(json, "agent");
        event.m_fDurationMs = Json::Number(json, "durationMs");
        event.m_iExitCode = static_cast<std::int32_t>(Json::Int(json, "exitCode", -1));
        event.m_sStandardOutput = Json::String(json, "standardOutput");
        event.m_sStandardError = Json::String(json, "standardError");
        event.m_uiTotalActions = static_cast<std::uint32_t>(Json::Int(json, "totalActions"));

        if (event.m_Type == BuildEventType::BuildResult)
        {
            if (const plUiJsonValue* pResult = Json::Object(json, "result"))
            {
                ReadBuildResult(*pResult, event.m_Result);
            }
        }

        out_event = std::move(event);
        return true;
    }
}
