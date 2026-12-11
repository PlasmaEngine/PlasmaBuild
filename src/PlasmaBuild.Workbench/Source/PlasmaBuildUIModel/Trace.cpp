// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#include <PlasmaBuildUIModel/Containers.h>
#include <PlasmaBuildUIModel/Json.h>
#include <PlasmaBuildUIModel/Trace.h>
#include <UiBase/UiString.h>

namespace PlasmaBuild::Workbench
{
    plUiString TracedAction::ActionKey() const
    {
        plUiString key;
        key = plUiString8::Format("{}|{}", m_sTarget, m_sActionId);
        return key;
    }

    bool ReadTrace(plUiStringView sJson, plUiArray<TracedAction>& out_actions)
    {
        out_actions.clear();

        plUiJsonValue root;
        if (!Json::ParseObject(sJson, root))
        {
            return false;
        }

        const plUiJsonValue::ArrayType* pEvents = Json::Array(root, "traceEvents");
        if (pEvents == nullptr)
        {
            return false;
        }

        // Each target is a process; its name comes from a process_name metadata event.
        plUiHashMap<std::int64_t, plUiString> targetsByProcess;
        for (const plUiJsonValue& value : *pEvents)
        {
            if (!value.IsObject())
            {
                continue;
            }

            const plUiJsonValue& event = value;
            if (Json::String(event, "ph") == "M" && Json::String(event, "name") == "process_name")
            {
                if (const plUiJsonValue* pArgs = Json::Object(event, "args"))
                {
                    targetsByProcess.insert_or_assign(Json::Int(event, "pid"), Json::String(*pArgs, "name"));
                }
            }
        }

        for (const plUiJsonValue& value : *pEvents)
        {
            if (!value.IsObject())
            {
                continue;
            }

            const plUiJsonValue& event = value;
            const plUiJsonValue* pArgs = Json::Object(event, "args");
            if (Json::String(event, "ph") != "X" || pArgs == nullptr || Json::String(*pArgs, "id").empty())
            {
                continue;
            }

            TracedAction& action = out_actions.emplace_back();
            TryGetValue(targetsByProcess, Json::Int(event, "pid"), action.m_sTarget);
            action.m_sActionId = Json::String(*pArgs, "id");
            action.m_fStartMs = Json::Number(event, "ts") / 1000.0;
            action.m_fDurationMs = Json::Number(event, "dur") / 1000.0;
            action.m_uiSlot = static_cast<std::uint32_t>(Json::Int(event, "tid"));
            action.m_bRemote = Json::Bool(*pArgs, "remote");
            action.m_bCached = Json::Bool(*pArgs, "cached");
            action.m_sAgent = Json::String(*pArgs, "agent");
        }

        return true;
    }
}
