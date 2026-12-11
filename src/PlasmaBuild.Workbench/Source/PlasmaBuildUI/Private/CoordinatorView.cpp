// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#include "Icons.h"

#include "Kit.h"
#include "Platform.h"
#include "Workbench.h"

#include <PlasmaBuildUIModel/Format.h>
#include <UiBase/UiMath.h>
#include <UiBase/UiString.h>

#include <chrono>

namespace PlasmaBuild::Workbench
{
    namespace
    {
        constexpr float kPad = 26.0f;

        std::int64_t NowUnixMs()
        {
            return std::chrono::duration_cast<std::chrono::milliseconds>(std::chrono::system_clock::now().time_since_epoch()).count();
        }

        plUiString AgoMs(std::int64_t iUnixMs)
        {
            if (iUnixMs <= 0)
                return "-";
            return Format::Ago(plUiMath::Max(0.0, (NowUnixMs() - iUnixMs) / 1000.0), 0, 0);
        }

        /// One figure: a caption, a big number and a small unit.
        void Figure(plUiContext& ref_ui, const Palette& p, float x, float y, plUiStringView sCaption, plUiStringView sNumber, plUiStringView sUnit)
        {
            ref_ui.Label(plUiFontSlot::Body, plUiRect(x, y, 300.0f, 20.0f), sCaption, 13.0f, p.m_InkSoft);
            ref_ui.Label(plUiFontSlot::SemiBold, plUiRect(x, y + 22.0f, 300.0f, 34.0f), sNumber, 26.0f, p.m_Ink);
            const float fNumber = ref_ui.MeasureTextWidth(plUiFontSlot::SemiBold, sNumber, 26.0f);
            ref_ui.Label(plUiFontSlot::Body, plUiRect(x + fNumber + 6.0f, y + 31.0f, 200.0f, 22.0f), sUnit, 13.5f, p.m_InkSoft);
        }
    }

    void Workbench::DrawCoordinator(plUiContext& ref_ui, const plUiRect& rect)
    {
        const Palette& p = m_Palette;
        const float fTop = Kit::BeginScroll(ref_ui, ref_ui.GetId("scroll.coordinator"), rect, m_fCoordinatorContent, m_vCoordinatorScroll);
        const float x = rect.x + kPad;
        const float fWidth = rect.width - 2.0f * kPad - 10.0f;
        float y = fTop + 24.0f;

        if (!m_Coordinator.m_bOnline)
        {
            const float fColumn = plUiMath::Min(fWidth, 720.0f);
            if (IsCoordinatorStarting())
            {
                ref_ui.Label(plUiFontSlot::SemiBold, plUiRect(x, y, fColumn, 34.0f), "Starting a coordinator on this PC", 24.0f, p.m_Ink);
                y += 44.0f;
                ref_ui.Label(plUiFontSlot::Body, plUiRect(x, y, fColumn, 20.0f), "It takes a few seconds to come up. This page fills in when it answers.", 14.0f,
                    p.m_InkSoft);
                y += 34.0f;
                ref_ui.ProgressBar(plUiRect(x, y, 320.0f, 4.0f), 0.0f, true);
                y += 26.0f;
            }
            else
            {
                ref_ui.Label(plUiFontSlot::SemiBold, plUiRect(x, y, fColumn, 34.0f), "No coordinator is running", 24.0f, p.m_Ink);
                y += 44.0f;
                const plUiStringView sLead = m_sCliPath.empty()
                                               ? plUiStringView("The PlasmaBuild CLI was not found, and it is what runs the coordinator. Set its location in Settings.")
                                               : plUiStringView("A coordinator shares compile work between PCs and keeps a cache of finished actions, so nobody compiles the same file "
                                                              "twice. Builds work without one, on this PC alone.");
                ref_ui.Label(plUiFontSlot::Body, plUiRect(x, y, fColumn, 44.0f), sLead, 14.0f, p.m_InkSoft, plUiTextHAlign::Left, plUiTextVAlign::Top, true);
                y += 58.0f;

                if (ref_ui.Button(ref_ui.GetId("coord.start"), plUiRect(x, y, 250.0f, 36.0f), "Start a coordinator on this PC", plUiButtonStyle::Primary,
                        plUiIcons::kPlay, m_sCliPath.empty()))
                    StartCoordinator();
                if (m_sCliPath.empty() && ref_ui.Button(ref_ui.GetId("coord.settings"), plUiRect(x + 260.0f, y, 110.0f, 36.0f), "Settings",
                                                plUiButtonStyle::Secondary))
                    SelectScreen(Screen::Settings);
                y += 64.0f;

                ref_ui.HLine(x, y, fColumn, p.m_Line);
                y += 22.0f;
                ref_ui.Label(plUiFontSlot::SemiBold, plUiRect(x, y, fColumn, 22.0f), "Or use one that is already running", 14.0f, p.m_Ink);
                y += 32.0f;
                plUiTextEditOptions options;
                options.m_sPlaceholder = "127.0.0.1:5051";
                options.m_bEnterCommits = true;
                bool bCommitted = false;
                plUiTextEdit::Draw(ref_ui, ref_ui.GetId("coord.address"), plUiRect(x, y, 320.0f, 34.0f), m_CoordinatorAddressEdit, options, &bCommitted);
                const bool bEnter = bCommitted && ref_ui.GetInput().WasKeyPressed(plUiKey::Enter);
                if (ref_ui.Button(ref_ui.GetId("coord.connect"), plUiRect(x + 330.0f, y, 100.0f, 34.0f), "Connect", plUiButtonStyle::Secondary) || bEnter)
                {
                    SetCoordinatorAddress(m_CoordinatorAddressEdit.m_sText);
                    ProbeCoordinator();
                }

                y += 42.0f;
                ref_ui.Label(plUiFontSlot::Body, plUiRect(x, y, fColumn, 20.0f), "The address of the coordinator, for example buildserver:5051.", 12.5f,
                    p.m_InkMuted);
                y += 30.0f;
            }

            if (m_CoordinatorLog.GetLineCount() > 0)
            {
                y += 16.0f;
                ref_ui.Label(plUiFontSlot::SemiBold, plUiRect(x, y, fColumn, 22.0f), "Log", 14.0f, p.m_Ink);
                y += 30.0f;
                plUiLogViewOptions options;
                plUiLogView::Draw(ref_ui, ref_ui.GetId("coord.log"), plUiRect(x, y, fWidth, 220.0f), m_CoordinatorLog, m_CoordinatorLogView, options);
                y += 230.0f;
            }

            m_fCoordinatorContent = y - fTop + 20.0f;
            Kit::EndScroll(ref_ui);
            return;
        }

        const CoordinatorStatus& status = m_Coordinator;
        const bool bOurs = m_CoordinatorProcess.IsRunning();

        // Header
        {
            ref_ui.GetBuilder().AddRect(plUiRect(x, y + 2.0f, 30.0f, 30.0f), Kit::WithAlpha(p.m_Ok, 40), 15.0f);
            Kit::Icon(ref_ui, Icons::kCheckCircle, plUiRect(x + 7.0f, y + 9.0f, 16.0f, 16.0f), p.m_Ok);
            ref_ui.Label(plUiFontSlot::SemiBold, plUiRect(x + 40.0f, y, fWidth, 34.0f), "Coordinator is running", 24.0f, p.m_Ink);

            plUiString sub;
            if (bOurs)
                sub = plUiString8::Format("Running on this PC at {}", m_sCoordinatorAddress);
            else
                sub = plUiString8::Format("Connected to {}, which was started outside the Workbench", m_sCoordinatorAddress);
            if (status.m_iStartTimeMs > 0)
                plUiString8::AppendFormat(sub, ", started {}", AgoMs(status.m_iStartTimeMs));
            sub += ".";
            if (!status.m_sVersion.empty())
                plUiString8::AppendFormat(sub, " Version {}.", status.m_sVersion);
            ref_ui.Label(plUiFontSlot::Body, plUiRect(x, y + 40.0f, fWidth - 300.0f, 20.0f), sub, 14.0f, p.m_InkSoft);

            const float fRight = x + fWidth;
            if (ref_ui.Button(ref_ui.GetId("coord.stop"), plUiRect(fRight - 150.0f, y, 150.0f, 32.0f), "Stop coordinator", plUiButtonStyle::Secondary,
                    plUiIcons::kStop, !bOurs))
                StopCoordinator();
            if (!bOurs)
                ref_ui.SetTooltip("This Workbench did not start a coordinator, so there is none to stop.");
            if (ref_ui.Button(ref_ui.GetId("coord.refresh"), plUiRect(fRight - 254.0f, y, 94.0f, 32.0f), "Refresh", plUiButtonStyle::Secondary, Icons::kRefresh))
                ProbeCoordinator();
            y += 80.0f;
        }

        // Figures
        {
            const float fCell = fWidth / 4.0f;
            ref_ui.HLine(x, y, fWidth, p.m_Line);
            ref_ui.HLine(x, y + 116.0f, fWidth, p.m_Line);
            for (std::uint32_t i = 1; i < 4; ++i)
                ref_ui.VLine(x + i * fCell, y, 116.0f, p.m_Line);

            plUiString number, unit;
            number = plUiString8::Format("{}", status.m_uiActiveAgents);
            unit = plUiString8::Format("of {}", plUiMath::Max(status.m_uiRegisteredAgents, status.m_uiActiveAgents));
            Figure(ref_ui, p, x, y + 20.0f, "Agents online", number, unit);

            const std::uint32_t uiCapacity = status.SlotCapacity();
            number = plUiString8::Format("{}", status.SlotsInUse());
            unit = plUiString8::Format("of {}", uiCapacity);
            Figure(ref_ui, p, x + fCell + 18.0f, y + 20.0f, "Slots in use", number, unit);
            const plUiRect bar(x + fCell + 18.0f, y + 78.0f, fCell - 40.0f, 5.0f);
            ref_ui.GetBuilder().AddRect(bar, p.m_Raised, 2.5f);
            if (uiCapacity > 0)
                ref_ui.GetBuilder().AddRect(plUiRect(bar.x, bar.y, bar.width * status.SlotsInUse() / uiCapacity, bar.height), p.m_Ember, 2.5f);

            number = plUiString8::Format("{}", status.m_uiQueuedOperations);
            Figure(ref_ui, p, x + 2.0f * fCell + 18.0f, y + 20.0f, "Waiting for a slot", number, status.m_uiQueuedOperations == 1 ? "action" : "actions");

            const double fRate = status.HitRate();
            if (fRate >= 0.0)
                number = plUiString8::Format("{}", static_cast<std::uint32_t>(fRate + 0.5));
            else
                number = "-";
            const float fx = x + 3.0f * fCell + 18.0f;
            Figure(ref_ui, p, fx, y + 20.0f, "Cache hits this session", number, fRate >= 0.0 ? "%" : "");

            // Sparkline of the hit rate since the Workbench connected
            const std::uint32_t uiBars = plUiMath::Min<std::uint32_t>(static_cast<std::uint32_t>(m_HitHistory.size()), 24);
            const float fBarWidth = (fCell - 40.0f) / 24.0f;
            for (std::uint32_t i = 0; i < uiBars; ++i)
            {
                const float fValue = m_HitHistory[m_HitHistory.size() - uiBars + i] / 100.0f;
                const float fHeight = plUiMath::Max(2.0f, 26.0f * fValue);
                ref_ui.GetBuilder().AddRect(plUiRect(fx + i * fBarWidth, y + 100.0f - fHeight, fBarWidth - 2.0f, fHeight), p.m_Cache, 1.0f);
            }

            ref_ui.Tooltip(ref_ui.GetId("coord.spark"), "The share of actions the cache answered, over the last few minutes");
            y += 140.0f;
        }

        const float fLeft = plUiMath::Max(fWidth * 0.6f, fWidth - 460.0f);
        const float fRightX = x + fLeft + 28.0f;
        const float fRightWidth = fWidth - fLeft - 28.0f;
        const float fSectionTop = y;

        // Agents
        {
            ref_ui.Label(plUiFontSlot::SemiBold, plUiRect(x, y, fLeft, 24.0f), "Agents", 16.0f, p.m_Ink);
            y += 36.0f;
            if (status.m_Agents.empty())
            {
                ref_ui.Label(plUiFontSlot::Body, plUiRect(x, y, fLeft, 40.0f),
                    "No agent is connected. Start the agent service on another PC and point it at this coordinator.", 13.0f, p.m_InkMuted, plUiTextHAlign::Left,
                    plUiTextVAlign::Top, true);
                y += 50.0f;
            }
            else
            {
                const plUiTableColumn columns[] = {
                    {"Agent", 170.0f, 90.0f, plUiTextHAlign::Left, true, true},
                    {"Toolchains", 170.0f, 80.0f, plUiTextHAlign::Left, false, true},
                    {"Slots", 160.0f, 90.0f, plUiTextHAlign::Left, true},
                    {"Processor", 80.0f, 50.0f, plUiTextHAlign::Right, true},
                    {"Free memory", 100.0f, 60.0f, plUiTextHAlign::Right, true},
                };

                plUiTableStyle style;
                style.m_fRowHeight = 40.0f;
                const float fTable = style.m_fHeaderHeight + style.m_fRowHeight * status.m_Agents.size() + 4.0f;
                plUiTable::Draw(ref_ui, ref_ui.GetId("coord.agents"), plUiRect(x, y, fLeft, fTable), plUiSpan(columns), static_cast<std::uint32_t>(status.m_Agents.size()), m_AgentsTable,
                    [&](std::uint32_t uiRow, std::uint32_t uiColumn, const plUiRect& cell, plUiTableCellContext& ref_ctx)
                    {
                        const CoordinatorAgent& agent = status.m_Agents[uiRow];
                        plUiString text;
                        switch (uiColumn)
                        {
                            case 0:
                                ref_ui.Label(plUiFontSlot::SemiBold, plUiRect(cell.x + 8.0f, cell.y + 3.0f, cell.width - 10.0f, 18.0f),
                                    Kit::Elide(ref_ui, plUiFontSlot::SemiBold, agent.m_sId, 13.0f, cell.width - 12.0f), 13.0f, p.m_Ink);
                                text = plUiString8::Format("{}, {}", agent.m_sOs, agent.m_sArchitecture);
                                ref_ui.Label(plUiFontSlot::Body, plUiRect(cell.x + 8.0f, cell.y + 20.0f, cell.width - 10.0f, 16.0f), text, 11.5f, p.m_InkMuted);
                                break;
                            case 1:
                                for (const plUiString& sToolchain : agent.m_Toolchains)
                                    text += plUiString8::Concat(text.empty() ? "" : ", ", sToolchain);
                                ref_ctx.Text(text);
                                break;
                            case 2:
                            {
                                const float fFraction = agent.m_uiMaxConcurrency > 0 ? static_cast<float>(agent.m_uiActiveActions) / agent.m_uiMaxConcurrency : 0.0f;
                                const plUiRect track(cell.x + 8.0f, cell.y + 10.0f, cell.width - 20.0f, 4.0f);
                                ref_ui.GetBuilder().AddRect(track, p.m_Raised, 2.0f);
                                ref_ui.GetBuilder().AddRect(plUiRect(track.x, track.y, track.width * fFraction, 4.0f), fFraction > 0.85f ? p.m_Ember : p.m_InkMuted, 2.0f);
                                text = plUiString8::Format("{} of {}", agent.m_uiActiveActions, agent.m_uiMaxConcurrency);
                                ref_ui.Label(plUiFontSlot::Body, plUiRect(cell.x + 8.0f, cell.y + 18.0f, cell.width, 18.0f), text, 12.0f, p.m_InkSoft);
                                break;
                            }
                            case 3:
                                text = plUiString8::Format("{}%", static_cast<std::uint32_t>(agent.m_fCpuUsage + 0.5));
                                ref_ctx.Text(text);
                                break;
                            default: ref_ctx.Text(Format::Bytes(agent.m_uiAvailableMemoryBytes)); break;
                        }
                    },
                    style);
                y += fTable + 12.0f;
            }
        }

        const float fLeftBottom = y;
        y = fSectionTop;

        // Running and waiting
        {
            ref_ui.Label(plUiFontSlot::SemiBold, plUiRect(fRightX, y, fRightWidth, 24.0f), "Running and waiting", 16.0f, p.m_Ink);
            y += 36.0f;

            plUiArray<const CoordinatorOperation*> shown;
            for (const CoordinatorOperation& operation : status.m_Operations)
            {
                if (operation.m_sState == "Executing")
                    shown.push_back(&operation);
            }
            for (const CoordinatorOperation& operation : status.m_Operations)
            {
                if (operation.m_sState == "Queued")
                    shown.push_back(&operation);
            }
            for (const CoordinatorOperation& operation : status.m_Operations)
            {
                if (shown.size() >= 10)
                    break;
                if (operation.m_sState != "Executing" && operation.m_sState != "Queued")
                    shown.push_back(&operation);
            }

            if (shown.empty())
            {
                ref_ui.Label(plUiFontSlot::Body, plUiRect(fRightX, y, fRightWidth, 20.0f), "Nothing is running or waiting.", 13.0f, p.m_InkMuted);
                y += 34.0f;
            }

            for (const CoordinatorOperation* pOperation : shown)
            {
                const CoordinatorOperation& operation = *pOperation;
                const bool bRunning = operation.m_sState == "Executing";
                const bool bQueued = operation.m_sState == "Queued";
                const bool bFailed = operation.m_sState == "Failed";
                const char* szIcon = bRunning ? plUiIcons::kRefresh : bQueued ? plUiIcons::kTail : bFailed ? Icons::kError : Icons::kCheckCircle;
                const plUiColor8 iconColor = bRunning ? p.m_Ember : bFailed ? p.m_Err : bQueued ? p.m_InkMuted : p.m_Ok;
                Kit::Icon(ref_ui, szIcon, plUiRect(fRightX, y + 3.0f, 12.0f, 12.0f), iconColor);

                const float fAgent = operation.m_sAgentId.empty() ? 0.0f : ref_ui.MeasureTextWidth(plUiFontSlot::Mono, operation.m_sAgentId, 12.0f) + 8.0f;
                ref_ui.Label(plUiFontSlot::Mono, plUiRect(fRightX + 24.0f, y, fRightWidth - 24.0f - fAgent, 18.0f),
                    Kit::Elide(ref_ui, plUiFontSlot::Mono, operation.m_sName, 13.0f, fRightWidth - 28.0f - fAgent), 13.0f, p.m_Ink);
                if (fAgent > 0.0f)
                    ref_ui.Label(plUiFontSlot::Mono, plUiRect(fRightX + fRightWidth - fAgent, y, fAgent, 18.0f), operation.m_sAgentId, 12.0f, p.m_InkMuted,
                        plUiTextHAlign::Right);

                plUiString sub;
                if (bRunning)
                    sub = plUiString8::Format("Running, started {}", AgoMs(operation.m_iStartedMs));
                else if (bQueued)
                    sub = plUiString8::Format("Waiting for a slot since {}", AgoMs(operation.m_iQueuedMs));
                else if (bFailed)
                    sub = plUiString8::Format("Failed{}{}", operation.m_sErrorMessage.empty() ? "" : ": ", operation.m_sErrorMessage);
                else
                    sub = plUiString8::Format("Completed {}", AgoMs(operation.m_iCompletedMs));
                if (!bRunning && !bQueued && operation.m_iExitCode != 0)
                    plUiString8::AppendFormat(sub, ", exit {}", operation.m_iExitCode);
                ref_ui.Label(plUiFontSlot::Body, plUiRect(fRightX + 24.0f, y + 20.0f, fRightWidth - 24.0f, 18.0f),
                    Kit::Elide(ref_ui, plUiFontSlot::Body, sub, 12.0f, fRightWidth - 24.0f), 12.0f, p.m_InkMuted);
                ref_ui.HLine(fRightX, y + 46.0f, fRightWidth, p.m_Line);
                y += 56.0f;
            }

            // Cache
            y += 18.0f;
            ref_ui.Label(plUiFontSlot::SemiBold, plUiRect(fRightX, y, fRightWidth, 24.0f), "Cache", 16.0f, p.m_Ink);
            y += 34.0f;
            auto row = [&](plUiStringView sLabel, plUiStringView sValue)
            {
                ref_ui.Label(plUiFontSlot::Body, plUiRect(fRightX, y, 120.0f, 20.0f), sLabel, 13.0f, p.m_InkSoft);
                ref_ui.Label(plUiFontSlot::Body, plUiRect(fRightX + 120.0f, y, fRightWidth - 120.0f, 20.0f), sValue, 13.0f, p.m_Ink);
                y += 26.0f;
            };

            plUiString storage(plUiString8::Concat(Format::Bytes(status.m_uiCasSizeBytes), " in .plasmabuild/coordinator-cache"));
            if (!bOurs)
                storage = Format::Bytes(status.m_uiCasSizeBytes);
            row("Storage", storage);
            plUiString entries;
            entries = plUiString8::Format("{}", status.m_uiActionCacheEntries);
            row("Stored results", entries);
            plUiString hits;
            hits = plUiString8::Format("{} hits, {} misses", status.m_uiCacheHits, status.m_uiCacheMisses);
            row("Hits and misses", hits);

            const std::uint64_t uiLookups = status.m_uiCacheHits + status.m_uiCacheMisses;
            plUiString summary;
            if (uiLookups == 0)
                summary = "Nothing has asked the cache yet. The first build fills it, and later builds reuse what is there.";
            else
                summary = plUiString8::Format("The cache answered {} of {} since the coordinator started, so those actions did not run again.", status.m_uiCacheHits, uiLookups);
            ref_ui.Label(plUiFontSlot::Body, plUiRect(fRightX, y + 4.0f, fRightWidth, 40.0f), summary, 12.5f, p.m_InkMuted, plUiTextHAlign::Left, plUiTextVAlign::Top, true);
            y += 54.0f;
        }

        y = plUiMath::Max(y, fLeftBottom);
        if (m_CoordinatorLog.GetLineCount() > 0)
        {
            y += 10.0f;
            ref_ui.Label(plUiFontSlot::SemiBold, plUiRect(x, y, fWidth, 24.0f), "Log", 16.0f, p.m_Ink);
            y += 34.0f;
            plUiLogViewOptions options;
            plUiLogView::Draw(ref_ui, ref_ui.GetId("coord.log"), plUiRect(x, y, fWidth, 200.0f), m_CoordinatorLog, m_CoordinatorLogView, options);
            y += 210.0f;
        }

        m_fCoordinatorContent = y - fTop + 20.0f;
        Kit::EndScroll(ref_ui);
    }
}
