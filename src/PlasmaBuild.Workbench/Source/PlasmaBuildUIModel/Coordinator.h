// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#pragma once

#include <UiBase/UiString.h>

namespace PlasmaBuild::Workbench
{
    inline constexpr std::uint16_t kDefaultCoordinatorPort = 5051;

    struct CoordinatorAgent
    {
        plUiString m_sId;
        plUiString m_sOs;
        plUiString m_sArchitecture;
        std::uint32_t m_uiActiveActions = 0;
        std::uint32_t m_uiMaxConcurrency = 0;
        std::uint32_t m_uiQueuedActions = 0;
        double m_fCpuUsage = 0.0; ///< percent
        std::uint64_t m_uiAvailableMemoryBytes = 0;
        plUiArray<plUiString> m_Toolchains;
    };

    struct CoordinatorOperation
    {
        plUiString m_sName;
        plUiString m_sState; ///< Queued, Executing, Completed or Failed
        plUiString m_sAgentId;
        std::int64_t m_iQueuedMs = 0; ///< Unix milliseconds
        std::int64_t m_iStartedMs = 0;
        std::int64_t m_iCompletedMs = 0;
        std::int32_t m_iExitCode = 0;
        plUiString m_sErrorMessage;
    };

    /// What `plasmabuild coordinator status --json` reports.
    struct CoordinatorStatus
    {
        bool m_bOnline = false;
        plUiString m_sVersion;
        std::int64_t m_iStartTimeMs = 0;
        std::uint32_t m_uiActiveAgents = 0;
        std::uint32_t m_uiRegisteredAgents = 0;
        std::uint32_t m_uiQueuedOperations = 0;
        std::uint32_t m_uiExecutingOperations = 0;
        std::uint64_t m_uiFailedOperations = 0;
        std::uint64_t m_uiCacheHits = 0;
        std::uint64_t m_uiCacheMisses = 0;
        std::uint64_t m_uiCasSizeBytes = 0;
        std::uint64_t m_uiActionCacheEntries = 0;
        plUiArray<CoordinatorAgent> m_Agents;
        plUiArray<CoordinatorOperation> m_Operations; ///< newest first

        /// Percent of cache lookups that hit, or a negative value when there were none.
        double HitRate() const;
        std::uint32_t SlotsInUse() const;
        std::uint32_t SlotCapacity() const;
    };

    /// Reads the status. An unreadable reply, or a failed command, reads as offline.
    CoordinatorStatus ReadCoordinatorStatus(plUiStringView sJson, bool bCommandSucceeded);

    /// "http://localhost:6000" becomes "127.0.0.1:6000"; an empty address becomes the default one.
    plUiString NormalizeCoordinatorAddress(plUiStringView sAddress);

    /// The port of an address, or the default port.
    std::uint16_t CoordinatorPort(plUiStringView sAddress);
}
