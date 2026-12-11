// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#include <PlasmaBuildUIModel/Coordinator.h>

#include <PlasmaBuildUIModel/Json.h>
#include <PlasmaBuildUIModel/Text.h>
#include <UiBase/UiString.h>

namespace PlasmaBuild::Workbench
{
    double CoordinatorStatus::HitRate() const
    {
        const std::uint64_t uiLookups = m_uiCacheHits + m_uiCacheMisses;
        return uiLookups > 0 ? 100.0 * static_cast<double>(m_uiCacheHits) / static_cast<double>(uiLookups) : -1.0;
    }

    std::uint32_t CoordinatorStatus::SlotsInUse() const
    {
        std::uint32_t uiActive = 0;
        for (const CoordinatorAgent& agent : m_Agents)
        {
            uiActive += agent.m_uiActiveActions;
        }

        return uiActive;
    }

    std::uint32_t CoordinatorStatus::SlotCapacity() const
    {
        std::uint32_t uiCapacity = 0;
        for (const CoordinatorAgent& agent : m_Agents)
        {
            uiCapacity += agent.m_uiMaxConcurrency;
        }

        return uiCapacity;
    }

    CoordinatorStatus ReadCoordinatorStatus(plUiStringView sJson, bool bCommandSucceeded)
    {
        CoordinatorStatus status;
        plUiJsonValue root;
        if (!Json::ParseObject(sJson, root))
        {
            return status;
        }

        status.m_bOnline = bCommandSucceeded && Json::Bool(root, "online");
        if (!status.m_bOnline)
        {
            return status;
        }

        status.m_sVersion = Json::String(root, "version");
        status.m_iStartTimeMs = static_cast<std::int64_t>(Json::Number(root, "startTime"));
        status.m_uiActiveAgents = static_cast<std::uint32_t>(Json::Int(root, "activeAgents"));
        status.m_uiRegisteredAgents = static_cast<std::uint32_t>(Json::Int(root, "registeredAgents"));
        status.m_uiQueuedOperations = static_cast<std::uint32_t>(Json::Int(root, "queuedOperations"));
        status.m_uiExecutingOperations = static_cast<std::uint32_t>(Json::Int(root, "executingOperations"));
        status.m_uiFailedOperations = static_cast<std::uint64_t>(Json::Number(root, "failedOperations"));
        status.m_uiCacheHits = static_cast<std::uint64_t>(Json::Number(root, "cacheHits"));
        status.m_uiCacheMisses = static_cast<std::uint64_t>(Json::Number(root, "cacheMisses"));
        status.m_uiCasSizeBytes = static_cast<std::uint64_t>(Json::Number(root, "casSizeBytes"));
        status.m_uiActionCacheEntries = static_cast<std::uint64_t>(Json::Number(root, "actionCacheEntries"));

        if (const plUiJsonValue::ArrayType* pAgents = Json::Array(root, "agents"))
        {
            for (const plUiJsonValue& value : *pAgents)
            {
                if (!value.IsObject())
                {
                    continue;
                }

                const plUiJsonValue& json = value;
                CoordinatorAgent& agent = status.m_Agents.emplace_back();
                agent.m_sId = Json::String(json, "agentId");
                agent.m_sOs = Json::String(json, "os");
                agent.m_sArchitecture = Json::String(json, "architecture");
                agent.m_uiActiveActions = static_cast<std::uint32_t>(Json::Int(json, "activeActions"));
                agent.m_uiMaxConcurrency = static_cast<std::uint32_t>(Json::Int(json, "maxConcurrency"));
                agent.m_uiQueuedActions = static_cast<std::uint32_t>(Json::Int(json, "queuedActions"));
                agent.m_fCpuUsage = Json::Number(json, "cpuUsage");
                agent.m_uiAvailableMemoryBytes = static_cast<std::uint64_t>(Json::Number(json, "availableMemoryBytes"));

                // Toolchains are names, or objects with a name.
                if (const plUiJsonValue::ArrayType* pToolchains = Json::Array(json, "toolchains"))
                {
                    for (const plUiJsonValue& toolchain : *pToolchains)
                    {
                        plUiString sName = toolchain.IsObject() ? Json::String(toolchain, "name")
                                         : toolchain.IsString()          ? plUiString(toolchain.GetString())
                                                                              : plUiString();
                        if (!sName.empty())
                        {
                            agent.m_Toolchains.push_back(std::move(sName));
                        }
                    }
                }
            }
        }

        if (const plUiJsonValue::ArrayType* pOperations = Json::Array(root, "operations"))
        {
            for (const plUiJsonValue& value : *pOperations)
            {
                if (!value.IsObject())
                {
                    continue;
                }

                const plUiJsonValue& json = value;
                CoordinatorOperation& operation = status.m_Operations.emplace_back();
                operation.m_sName = Json::String(json, "operationName");
                operation.m_sState = Json::String(json, "state");
                operation.m_sAgentId = Json::String(json, "assignedAgentId");
                operation.m_iQueuedMs = static_cast<std::int64_t>(Json::Number(json, "queuedTimestamp"));
                operation.m_iStartedMs = static_cast<std::int64_t>(Json::Number(json, "startedTimestamp"));
                operation.m_iCompletedMs = static_cast<std::int64_t>(Json::Number(json, "completedTimestamp"));
                operation.m_iExitCode = static_cast<std::int32_t>(Json::Int(json, "exitCode"));
                operation.m_sErrorMessage = Json::String(json, "errorMessage");
            }

            std::sort(status.m_Operations.begin(), status.m_Operations.end(), [](const CoordinatorOperation& a, const CoordinatorOperation& b)
                { return a.m_iQueuedMs > b.m_iQueuedMs; });
        }

        return status;
    }

    plUiString NormalizeCoordinatorAddress(plUiStringView sAddress)
    {
        plUiString value(sAddress);
        Text::Trim(value, " \t\r\n");
        if (plUiString8::StartsWithNoCase(value, "http://"))
        {
            value.erase(0, 7);
        }
        else if (plUiString8::StartsWithNoCase(value, "https://"))
        {
            value.erase(0, 8);
        }

        Text::TrimRight(value, "/");
        if (plUiString8::StartsWithNoCase(value, "localhost:"))
        {
            value.replace(0, 9, "127.0.0.1");
        }

        if (value.empty())
        {
            value = plUiString8::Format("127.0.0.1:{}", kDefaultCoordinatorPort);
        }

        return value;
    }

    std::uint16_t CoordinatorPort(plUiStringView sAddress)
    {
        const std::size_t uiColon = sAddress.rfind(':');
        if (uiColon == plUiStringView::npos)
        {
            return kDefaultCoordinatorPort;
        }

        std::uint32_t uiPort = 0;
        if (!Text::ParseUInt(sAddress.substr(uiColon + 1), uiPort) || uiPort == 0 || uiPort > 65535)
        {
            return kDefaultCoordinatorPort;
        }

        return static_cast<std::uint16_t>(uiPort);
    }
}
