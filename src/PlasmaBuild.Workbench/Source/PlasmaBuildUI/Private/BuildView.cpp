// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#include "Icons.h"

#include "Kit.h"
#include "Platform.h"
#include "Workbench.h"

#include <PlasmaBuildUIModel/Format.h>
#include <PlasmaBuildUIModel/Text.h>
#include <UiBase/UiFile.h>
#include <UiBase/UiMath.h>
#include <UiBase/UiString.h>

#include <filesystem>

namespace PlasmaBuild::Workbench
{
    namespace
    {
        constexpr float kAsideWidth = 340.0f;
        constexpr float kPad = 22.0f;

        plUiStringView StateText(ActionState state)
        {
            switch (state)
            {
                case ActionState::Pending: return "Waiting";
                case ActionState::Running: return "Running";
                case ActionState::Done: return "Ran";
                case ActionState::Cached: return "From cache";
                case ActionState::Failed: return "Failed";
                case ActionState::UpToDate: return "Up to date";
                case ActionState::NotRun: return "Not run";
            }

            return {};
        }

        plUiColor8 StateColor(const Palette& p, ActionState state)
        {
            switch (state)
            {
                case ActionState::Running: return p.m_Ember;
                case ActionState::Done: return p.m_InkMuted;
                case ActionState::Cached: return p.m_Cache;
                case ActionState::Failed: return p.m_Err;
                default: return p.m_Done;
            }
        }

        /// Reads lines [uiFirst, uiLast] (1-based) of a text file.
        void ReadLines(plUiStringView sPath, std::uint32_t uiFirst, std::uint32_t uiLast, plUiArray<plUiString>& out_lines)
        {
            out_lines.clear();
            std::error_code error;
            const std::uintmax_t uiSize = std::filesystem::file_size(plUiFile::ToPath(sPath), error);
            plUiArray<std::uint8_t> bytes;
            if (error || uiSize > 8 * 1024 * 1024 || plUiFile::ReadBytes(sPath, bytes).Failed())
            {
                return;
            }

            bytes.push_back(0);
            const char* p = reinterpret_cast<const char*>(bytes.data());
            std::uint32_t uiLine = 1;
            while (*p != 0 && uiLine <= uiLast)
            {
                const char* pEnd = p;
                while (*pEnd != 0 && *pEnd != '\n')
                    ++pEnd;
                if (uiLine >= uiFirst)
                {
                    plUiString line(plUiStringView(p, pEnd));
                    Text::TrimRight(line, "\r");
                    plUiString8::ReplaceAll(line, "\t", "    ");
                    out_lines.push_back(line);
                }

                ++uiLine;
                p = *pEnd != 0 ? pEnd + 1 : pEnd;
            }
        }

        struct ModuleBar
        {
            plUiString m_sName;
            std::uint32_t m_uiTotal = 0;
            std::uint32_t m_uiRan = 0;
            std::uint32_t m_uiCached = 0;
            std::uint32_t m_uiFailed = 0;
            std::uint32_t m_uiOther = 0; ///< up to date or not run
        };
    }

    void Workbench::SelectAction(plUiStringView sKey)
    {
        m_sSelectedAction = sKey;
        m_vAsideScroll = {};
    }

    // -----------------------------------------------------------------------------------------------------------------

    void Workbench::DrawBuild(plUiContext& ref_ui, const plUiRect& rect)
    {
        const Palette& p = m_Palette;
        const plUiRect aside(rect.Right() - kAsideWidth, rect.y, kAsideWidth, rect.height);
        const plUiRect main(rect.x, rect.y, rect.width - kAsideWidth, rect.height);
        ref_ui.GetBuilder().AddRect(aside, p.m_Panel);
        ref_ui.VLine(aside.x, aside.y, aside.height, p.m_Line);

        const float x = main.x + kPad;
        const float fWidth = main.width - 2.0f * kPad;

        if (!m_sModelError.empty() && !m_bModelLoaded)
        {
            ref_ui.Label(plUiFontSlot::SemiBold, plUiRect(x, main.y + 28.0f, fWidth, 32.0f), "The rules could not be read", 24.0f, p.m_Ink);
            ref_ui.Label(plUiFontSlot::Mono, plUiRect(x, main.y + 72.0f, fWidth, main.height - 160.0f), m_sModelError, 12.5f, p.m_InkSoft, plUiTextHAlign::Left,
                plUiTextVAlign::Top, true);
            if (ref_ui.Button(ref_ui.GetId("build.reread"), plUiRect(x, main.Bottom() - 70.0f, 190.0f, 34.0f), "Read the rules again",
                    {.m_Style = plUiButtonStyle::Primary, .m_sIconPath = Icons::kRefresh}))
                RefreshProject();
            if (ref_ui.Button(ref_ui.GetId("build.settings"), plUiRect(x + 200.0f, main.Bottom() - 70.0f, 120.0f, 34.0f), "Settings"))
                SelectScreen(Screen::Settings);
            DrawBuildAside(ref_ui, aside);
            return;
        }

        if (m_Build.m_Phase == BuildPhase::Never)
        {
            const plUiRect area(x, main.y + 28.0f, fWidth, 200.0f);
            if (!m_bModelLoaded)
            {
                ref_ui.Label(plUiFontSlot::SemiBold, area, m_bModelLoading ? "Reading the rules" : "No rules yet", 24.0f, p.m_InkSoft, plUiTextHAlign::Left,
                    plUiTextVAlign::Top);
                if (m_bModelLoading)
                    ref_ui.ProgressBar(plUiRect(x, main.y + 72.0f, 320.0f, 4.0f), 0.0f, true);
            }
            else
            {
                plUiString title;
                title = plUiString8::Format("{} is not built yet", m_sTarget.empty() ? plUiStringView("This project") : plUiStringView(m_sTarget));
                ref_ui.Label(plUiFontSlot::SemiBold, area, title, 24.0f, p.m_Ink, plUiTextHAlign::Left, plUiTextVAlign::Top);
                ref_ui.Label(plUiFontSlot::Body, plUiRect(x, main.y + 70.0f, fWidth, 22.0f),
                    "Build it to see every action on a timeline: what ran on this PC, what came from the cache and what failed.", 14.0f, p.m_InkSoft);
                if (ref_ui.Button(ref_ui.GetId("build.first"), plUiRect(x, main.y + 110.0f, 130.0f, 36.0f), "Build",
                        {.m_Style = plUiButtonStyle::Primary, .m_sIconPath = Icons::kBolt, .m_bDisabled = m_sTarget.empty() || IsBusy()}))
                    StartOperation("Build");
            }

            if (!m_History.empty())
            {
                DrawHistory(ref_ui, plUiRect(x, main.y + 180.0f, fWidth, main.height - 200.0f));
            }

            if (IsBusy())
            {
                // Clean and generate show their output.
                plUiLogViewOptions options;
                options.m_OnLink = [this](plUiStringView sPath, std::uint32_t uiLine, std::uint32_t) { OpenInEditor(sPath, uiLine); };
                plUiLogView::Draw(ref_ui, ref_ui.GetId("build.idlelog"), plUiRect(x, main.y + 180.0f, fWidth, main.height - 200.0f), m_Log, m_LogView, options);
            }

            DrawBuildAside(ref_ui, aside);
            return;
        }

        // The column scrolls, as in the mockup: the timeline shows every lane and the tabs keep a usable height below it.
        const float fTop = Kit::BeginScroll(ref_ui, ref_ui.GetId("scroll.Build"), main, m_fBuildContent, m_vBuildScroll);
        float y = fTop + 18.0f;
        y += DrawBuildHeader(ref_ui, plUiRect(x, y, fWidth, 0.0f));

        if (m_Build.m_Phase == BuildPhase::Failed && m_Build.ErrorCount() > 0)
        {
            y += DrawErrorCard(ref_ui, plUiRect(x, y, fWidth, 0.0f)) + 14.0f;
        }

        // Legend
        {
            const BuildCounts counts = m_Build.Counts();
            float lx = x;
            auto legend = [&](const plUiColor8& color, std::uint32_t uiCount, plUiStringView sText)
            {
                ref_ui.GetBuilder().AddRect(plUiRect(lx, y + 6.0f, 9.0f, 9.0f), color, 2.0f);
                plUiString number;
                number = plUiString8::Format("{}", uiCount);
                ref_ui.Label(plUiFontSlot::SemiBold, plUiRect(lx + 15.0f, y, 60.0f, 20.0f), number, 12.5f, p.m_Ink);
                const float fNumber = ref_ui.MeasureTextWidth(plUiFontSlot::SemiBold, number, 12.5f);
                ref_ui.Label(plUiFontSlot::Body, plUiRect(lx + 21.0f + fNumber, y, 400.0f, 20.0f), sText, 12.5f, p.m_InkSoft);
                lx += 36.0f + fNumber + ref_ui.MeasureTextWidth(plUiFontSlot::Body, sText, 12.5f);
            };

            plUiString ran;
            if (counts.m_uiRanRemote > 0)
                ran = plUiString8::Format("ran, {} on this PC and {} on agents", counts.m_uiRanLocal, counts.m_uiRanRemote);
            else
                ran = "ran";
            legend(p.m_InkMuted, counts.m_uiRan, ran);
            legend(p.m_Cache, counts.m_uiCached, "restored from cache");
            if (counts.m_uiFailed > 0)
                legend(p.m_Err, counts.m_uiFailed, "failed");
            if (counts.m_uiRunning > 0)
                legend(p.m_Ember, counts.m_uiRunning, "running");
            if (counts.m_uiUpToDate > 0)
                legend(p.m_Done, counts.m_uiUpToDate, "up to date");
            if (counts.m_uiNotRun > 0)
                legend(p.m_Done, counts.m_uiNotRun, "not run");
            if (counts.m_uiPending > 0)
                legend(p.m_Line, counts.m_uiPending, "waiting");
            y += 28.0f;
        }

        const float fTimeline = plUiMath::Clamp(m_fTimelineNatural, 120.0f, 520.0f);
        DrawTimeline(ref_ui, plUiRect(x, y, fWidth, fTimeline));
        y += fTimeline + 14.0f;

        const float fTabs = plUiMath::Max(380.0f, main.height - 120.0f);
        DrawBuildTabs(ref_ui, plUiRect(x, y, fWidth, fTabs));
        y += fTabs + 18.0f;
        m_fBuildContent = y - fTop;
        Kit::EndScroll(ref_ui);
        DrawBuildAside(ref_ui, aside);
    }

    float Workbench::DrawBuildHeader(plUiContext& ref_ui, const plUiRect& rect)
    {
        const Palette& p = m_Palette;
        float y = rect.y;

        // Chips: what was built
        {
            float cx = rect.x;
            plUiString platform(plUiString8::Concat(m_Build.m_sPlatform, " ", m_Build.m_sArchitecture));
            for (plUiStringView sChip : {plUiStringView(m_Build.m_sTarget), plUiStringView(platform), plUiStringView(m_Build.m_sConfiguration)})
            {
                if (!sChip.empty())
                    cx += Kit::Chip(ref_ui, p, 0, cx, y, sChip) + 6.0f;
            }

            plUiString when;
            if (m_Build.m_Phase == BuildPhase::Running)
                when = m_Build.m_sOperation == "Rebuild" ? "Rebuilding from scratch" : "Running";
            else if (!m_History.empty())
            {
                const double fAgo = Platform::SecondsSince(m_History[0].m_sWhen);
                when = fAgo >= 0.0 ? Format::Ago(fAgo, 0, 0) : plUiString(m_History[0].m_sWhen);
            }

            ref_ui.Label(plUiFontSlot::Body, plUiRect(cx + 4.0f, y, 300.0f, 24.0f), when, 12.5f, p.m_InkMuted);
            y += 36.0f;
        }

        const BuildCounts counts = m_Build.Counts();
        const std::uint32_t uiErrors = m_Build.ErrorCount();
        const std::uint32_t uiWarnings = m_Build.WarningCount();

        plUiString title;
        plUiString summary;
        plUiStringView sIcon = Icons::kCheckCircle;
        plUiColor8 iconColor = p.m_Ok;
        switch (m_Build.m_Phase)
        {
            case BuildPhase::Running:
            {
                const float fFraction = counts.m_uiTotal > 0 ? static_cast<float>(counts.Finished()) / counts.m_uiTotal : 0.0f;
                title = plUiString8::Format("{} {}", m_Build.m_sOperation == "Rebuild" ? "Rebuilding" : "Building", m_Build.m_sTarget);
                const double fRemaining = m_Build.EstimateRemainingMs();
                summary = plUiString8::Format("{} of {} actions after {}", counts.Finished(), counts.m_uiTotal, Format::Duration(m_Build.m_fElapsedMs));
                if (fRemaining >= 0.0)
                    plUiString8::AppendFormat(summary, ", about {} left", Format::Duration(fRemaining));
                summary += ".";
                sIcon = {};
                plUiString percent;
                percent = plUiString8::Format("{}%", static_cast<std::uint32_t>(fFraction * 100.0f + 0.5f));
                const float fTitle = ref_ui.MeasureTextWidth(plUiFontSlot::SemiBold, title, 24.0f);
                ref_ui.Label(plUiFontSlot::SemiBold, plUiRect(rect.x + fTitle + 14.0f, y, 80.0f, 34.0f), percent, 24.0f, p.m_Ember);
                ref_ui.GetBuilder().AddRect(plUiRect(rect.x, y + 66.0f, rect.width, 4.0f), p.m_Raised, 2.0f);
                ref_ui.GetBuilder().AddRect(plUiRect(rect.x, y + 66.0f, rect.width * fFraction, 4.0f), p.m_Ember, 2.0f);
                break;
            }

            case BuildPhase::Succeeded:
                title = "Build succeeded";
            {
                plUiSmallArray<plUiString, 3> parts;
                if (counts.m_uiRan > 0)
                    parts.emplace_back() = plUiString8::Format("{} ran", counts.m_uiRan);
                if (counts.m_uiCached > 0)
                    parts.emplace_back() = plUiString8::Format("{} came from the cache", counts.m_uiCached);
                if (counts.m_uiUpToDate > 0)
                    parts.emplace_back() = plUiString8::Format("{} {} up to date", counts.m_uiUpToDate, counts.m_uiUpToDate == 1 ? "was" : "were");
                for (std::uint32_t i = 0; i < parts.size(); ++i)
                    summary += plUiString8::Concat(i == 0 ? "" : i + 1 == parts.size() ? " and " : ", ", parts[i]);
                if (parts.empty())
                    summary = "Everything was up to date";
                plUiString8::AppendFormat(summary, ", in {}.", Format::Duration(m_Build.m_fElapsedMs));
            }
                if (uiWarnings > 0)
                    plUiString8::AppendFormat(summary, " {}.", Format::Count(uiWarnings, "warning", "warnings"));
                break;

            case BuildPhase::Failed:
                title = "Build failed";
                sIcon = Icons::kError;
                iconColor = p.m_Err;
                if (uiErrors > 0)
                    summary = plUiString8::Format("{} stopped the build after {}.", Format::Count(uiErrors, "error", "errors"), Format::Duration(m_Build.m_fElapsedMs));
                else
                    summary = plUiString8::Format("The build stopped after {}. The output has the details.", Format::Duration(m_Build.m_fElapsedMs));
                if (counts.m_uiNotRun > 0)
                    plUiString8::AppendFormat(summary, " {} that depend on it did not run.", Format::Count(counts.m_uiNotRun, "action", "actions"));
                break;

            case BuildPhase::Cancelled:
                title = "Build cancelled";
                sIcon = Icons::kStop;
                iconColor = p.m_Warn;
                summary = plUiString8::Format("Cancelled after {}. {} had finished.", Format::Duration(m_Build.m_fElapsedMs), Format::Count(counts.Finished(), "action", "actions"));
                break;

            case BuildPhase::Never: break;
        }

        float tx = rect.x;
        if (!sIcon.empty())
        {
            ref_ui.GetBuilder().AddRect(plUiRect(rect.x, y + 2.0f, 30.0f, 30.0f), Kit::WithAlpha(iconColor, 40), 15.0f);
            Kit::Icon(ref_ui, sIcon, plUiRect(rect.x + 7.0f, y + 9.0f, 16.0f, 16.0f), iconColor);
            tx += 40.0f;
        }

        ref_ui.Label(plUiFontSlot::SemiBold, plUiRect(tx, y, rect.width, 34.0f), title, 24.0f, p.m_Ink);
        ref_ui.Label(plUiFontSlot::Body, plUiRect(rect.x, y + 38.0f, rect.width, 20.0f), summary, 14.0f, p.m_InkSoft);
        return y + (m_Build.m_Phase == BuildPhase::Running ? 84.0f : 72.0f) - rect.y;
    }

    float Workbench::DrawErrorCard(plUiContext& ref_ui, const plUiRect& rect)
    {
        const Palette& p = m_Palette;
        const Diagnostic* pError = nullptr;
        for (const Diagnostic& problem : m_Build.GetProblems())
        {
            if (problem.m_bError)
            {
                pError = &problem;
                break;
            }
        }

        if (pError == nullptr)
        {
            return 0.0f;
        }

        const plUiString sPath(ProjectFile(pError->m_sFile));
        plUiArray<plUiString> excerpt;
        const std::uint32_t uiFirst = pError->m_uiLine > 2 ? pError->m_uiLine - 2 : 1;
        if (pError->m_uiLine > 0)
        {
            ReadLines(sPath, uiFirst, pError->m_uiLine + 1, excerpt);
        }

        constexpr float kLine = 20.0f;
        const float fHeight = 92.0f + (excerpt.empty() ? 0.0f : excerpt.size() * kLine + 20.0f) + 52.0f;
        const plUiRect card(rect.x, rect.y, rect.width, fHeight);
        plUiDrawBuilder& builder = ref_ui.GetBuilder();
        builder.AddRect(card, p.m_Panel, 8.0f);
        builder.AddRectOutline(card, p.m_Line, 1.0f, 8.0f);
        builder.AddRect(plUiRect(card.x, card.y, 3.0f, card.height), p.m_Err, plUiVec4(8.0f, 0.0f, 0.0f, 8.0f));

        float y = card.y + 14.0f;
        const float x = card.x + 18.0f;
        Kit::Icon(ref_ui, Icons::kError, plUiRect(x, y + 3.0f, 13.0f, 13.0f), p.m_Err);
        plUiString code(plUiString8::Concat("error ", pError->m_sCode));
        ref_ui.Label(plUiFontSlot::SemiBold, plUiRect(x + 20.0f, y, 200.0f, 20.0f), code, 13.0f, p.m_Err);
        const float fCode = ref_ui.MeasureTextWidth(plUiFontSlot::SemiBold, code, 13.0f) + 34.0f;
        plUiString where(pError->m_sFile);
        if (pError->m_uiLine > 0)
            plUiString8::AppendFormat(where, ":{}", pError->m_uiLine);
        ref_ui.Label(plUiFontSlot::Mono, plUiRect(x + fCode, y, card.width - fCode - 36.0f, 20.0f),
            Kit::Elide(ref_ui, plUiFontSlot::Mono, where, 13.0f, card.width - fCode - 36.0f), 13.0f, p.m_Ink);
        y += 28.0f;
        ref_ui.Label(plUiFontSlot::Mono, plUiRect(x, y, card.width - 36.0f, 40.0f), pError->m_sMessage, 14.0f, p.m_Ink, plUiTextHAlign::Left,
            plUiTextVAlign::Top, true);
        y += 46.0f;

        if (!excerpt.empty())
        {
            const plUiRect well(card.x + 1.0f, y, card.width - 2.0f, excerpt.size() * kLine + 16.0f);
            builder.AddRect(well, p.m_Sunken);
            ref_ui.HLine(well.x, well.y, well.width, p.m_Line);
            ref_ui.HLine(well.x, well.Bottom(), well.width, p.m_Line);
            builder.PushClip(well);
            for (std::uint32_t i = 0; i < excerpt.size(); ++i)
            {
                const std::uint32_t uiLine = uiFirst + i;
                const float ly = well.y + 8.0f + i * kLine;
                if (uiLine == pError->m_uiLine)
                {
                    builder.AddRect(plUiRect(well.x, ly, well.width, kLine), Kit::WithAlpha(p.m_Err, 34));
                }

                plUiString number;
                number = plUiString8::Format("{}", uiLine);
                ref_ui.Label(plUiFontSlot::Mono, plUiRect(well.x + 14.0f, ly, 40.0f, kLine), number, 12.5f, p.m_InkMuted);
                ref_ui.Label(plUiFontSlot::Mono, plUiRect(well.x + 64.0f, ly, well.width - 70.0f, kLine), excerpt[i], 12.5f, p.m_Ink);
            }

            builder.PopClip();
            y = well.Bottom() + 12.0f;
        }

        if (ref_ui.Button(ref_ui.GetId("card.open"), plUiRect(x, y, 150.0f, 32.0f), "Open in editor", {.m_Style = plUiButtonStyle::Primary, .m_sIconPath = Icons::kExternal}))
            OpenInEditor(pError->m_sFile, pError->m_uiLine);
        if (ref_ui.Button(ref_ui.GetId("card.copy"), plUiRect(x + 160.0f, y, 130.0f, 32.0f), "Copy error", {.m_sIconPath = Icons::kCopy}))
        {
            plUiString text;
            text = plUiString8::Format("{}({}): error {}: {}", pError->m_sFile, pError->m_uiLine, pError->m_sCode, pError->m_sMessage);
            CopyText(text);
        }

        if (Kit::QuietButton(ref_ui, p, ref_ui.GetId("card.again"), plUiRect(x + 300.0f, y, 110.0f, 32.0f), "Build again", {}, IsBusy()))
            StartOperation("Build");
        Kit::KeyHint(ref_ui, x + 390.0f, y + 16.0f, "F7", p.m_InkMuted);
        return fHeight;
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Timeline

    void Workbench::DrawTimeline(plUiContext& ref_ui, const plUiRect& rect)
    {
        const Palette& p = m_Palette;
        plUiDrawBuilder& builder = ref_ui.GetBuilder();
        builder.AddRect(rect, p.m_Sunken, 8.0f);
        builder.AddRectOutline(rect, p.m_Line, 1.0f, 8.0f);

        constexpr float kLabel = 176.0f;
        constexpr float kAxis = 24.0f;
        constexpr float kBar = 9.0f;
        constexpr float kRowGap = 4.0f;
        const plUiArray<BuildAction>& actions = m_Build.GetActions();

        // Lanes: the cache, this PC, then each agent. Rows inside a lane are packed greedily.
        struct Lane
        {
            plUiString m_sName;
            plUiString m_sNote;
            bool m_bCache = false;
            plUiArray<std::uint32_t> m_Actions;
            plUiArray<std::uint32_t> m_Rows; ///< row of each action
            std::uint32_t m_uiRowCount = 1;
        };

        plUiArray<Lane> lanes;
        lanes.emplace_back().m_sName = "Cache";
        lanes[0].m_sNote = "Restored, not run";
        lanes[0].m_bCache = true;
        lanes.emplace_back().m_sName = "This PC";
        plUiString jobs;
        jobs = plUiString8::Format("{} jobs", m_iJobs);
        lanes[1].m_sNote = jobs;

        double fEnd = plUiMath::Max(m_Build.m_fElapsedMs, 1.0);
        for (std::uint32_t i = 0; i < actions.size(); ++i)
        {
            const BuildAction& action = actions[i];
            if (action.m_fStartMs < 0.0 || action.m_State == ActionState::Pending || action.m_State == ActionState::UpToDate || action.m_State == ActionState::NotRun)
            {
                continue;
            }

            Lane* pLane = &lanes[1];
            if (action.m_State == ActionState::Cached)
            {
                pLane = &lanes[0];
            }
            else if (action.m_bRemote && !action.m_sAgent.empty())
            {
                pLane = nullptr;
                for (Lane& lane : lanes)
                {
                    if (lane.m_sName == action.m_sAgent)
                        pLane = &lane;
                }

                if (pLane == nullptr)
                {
                    pLane = &lanes.emplace_back();
                    pLane->m_sName = action.m_sAgent;
                    pLane->m_sNote = "Agent";
                }
            }

            pLane->m_Actions.push_back(i);
            const double fActionEnd = action.m_State == ActionState::Running ? m_Build.m_fElapsedMs : plUiMath::Max(action.m_fEndMs, action.m_fStartMs + action.m_fDurationMs);
            fEnd = plUiMath::Max(fEnd, fActionEnd);
        }

        if (lanes[0].m_Actions.empty() && lanes.size() > 1)
        {
            lanes.erase(lanes.begin() + 0);
        }

        for (Lane& lane : lanes)
        {
            std::sort(lane.m_Actions.begin(), lane.m_Actions.end(), [&](std::uint32_t a, std::uint32_t b) { return actions[a].m_fStartMs < actions[b].m_fStartMs; });
            plUiArray<double> rowEnds;
            for (std::uint32_t uiAction : lane.m_Actions)
            {
                const BuildAction& action = actions[uiAction];
                const double fActionEnd = action.m_State == ActionState::Running ? m_Build.m_fElapsedMs : action.m_fStartMs + plUiMath::Max(action.m_fDurationMs, 1.0);
                std::uint32_t uiRow = 0;
                if (lane.m_bCache)
                {
                    uiRow = 0; // cache hits are instants; one row of ticks
                }
                else
                {
                    while (uiRow < rowEnds.size() && rowEnds[uiRow] > action.m_fStartMs)
                        ++uiRow;
                    if (uiRow == rowEnds.size())
                        rowEnds.push_back(0.0);
                    rowEnds[uiRow] = fActionEnd;
                }

                lane.m_Rows.push_back(uiRow);
            }

            lane.m_uiRowCount = plUiMath::Max<std::uint32_t>(1, static_cast<std::uint32_t>(rowEnds.size()));
        }

        const plUiRect plot(rect.x + kLabel, rect.y + kAxis, rect.width - kLabel - 12.0f, rect.height - kAxis);
        const double fScale = plot.width / fEnd;

        // Axis
        const double fStep = fEnd <= 4000.0 ? 500.0 : fEnd <= 10000.0 ? 2000.0 : fEnd <= 30000.0 ? 5000.0 : fEnd <= 120000.0 ? 15000.0 : fEnd <= 600000.0 ? 60000.0 : 300000.0;
        for (double t = 0.0; t <= fEnd; t += fStep)
        {
            const float fx = plot.x + static_cast<float>(t * fScale);
            ref_ui.VLine(fx, plot.y, plot.height, Kit::WithAlpha(p.m_Line, 160));
            ref_ui.Label(plUiFontSlot::Body, plUiRect(fx + 3.0f, rect.y, 60.0f, kAxis), Format::Duration(t), 11.0f, p.m_InkMuted);
        }

        ref_ui.HLine(rect.x, plot.y, rect.width, p.m_Line);
        ref_ui.VLine(plot.x - 6.0f, plot.y, plot.height, p.m_Line);

        float fContent = 0.0f;
        for (const Lane& lane : lanes)
            fContent += plUiMath::Max(56.0f, 16.0f + lane.m_uiRowCount * (kBar + kRowGap));
        m_fTimelineNatural = fContent + kAxis + 2.0f;

        const float fTop = Kit::BeginScroll(ref_ui, ref_ui.GetId("scroll.Timeline"), plUiRect(rect.x, plot.y, rect.width, plot.height), fContent, m_vTimelineScroll);
        float y = fTop;
        std::int32_t iHovered = -1;
        const plUiVec2 vMouse = ref_ui.GetInput().m_vMousePos;
        for (std::uint32_t l = 0; l < lanes.size(); ++l)
        {
            const Lane& lane = lanes[l];
            const float fLaneHeight = plUiMath::Max(56.0f, 16.0f + lane.m_uiRowCount * (kBar + kRowGap));
            if (l > 0)
                ref_ui.HLine(rect.x, y, rect.width, p.m_Line);

            plUiStringView sIcon = l == (lanes[0].m_bCache ? 1u : 0u) && !lane.m_bCache ? Icons::kMonitor : plUiStringView();
            float lx = rect.x + 12.0f;
            if (!sIcon.empty())
            {
                Kit::Icon(ref_ui, sIcon, plUiRect(lx, y + 12.0f, 12.0f, 12.0f), p.m_InkSoft);
                lx += 17.0f;
            }

            ref_ui.Label(plUiFontSlot::SemiBold, plUiRect(lx, y + 8.0f, kLabel - 30.0f, 20.0f), Kit::Elide(ref_ui, plUiFontSlot::SemiBold, lane.m_sName, 12.5f, kLabel - 30.0f),
                12.5f, p.m_Ink);
            ref_ui.Label(plUiFontSlot::Body, plUiRect(rect.x + 12.0f, y + 26.0f, kLabel - 20.0f, 18.0f), lane.m_sNote, 11.5f, p.m_InkMuted);

            for (std::uint32_t i = 0; i < lane.m_Actions.size(); ++i)
            {
                const BuildAction& action = actions[lane.m_Actions[i]];
                const double fDuration = action.m_State == ActionState::Running ? m_Build.m_fElapsedMs - action.m_fStartMs : action.m_fDurationMs;
                const float fx = plot.x + static_cast<float>(action.m_fStartMs * fScale);
                const float fw = lane.m_bCache ? 3.0f : plUiMath::Max(3.0f, static_cast<float>(fDuration * fScale));
                const float fy = y + 10.0f + lane.m_Rows[i] * (kBar + kRowGap);
                const plUiRect bar(fx, fy, fw, kBar);
                const bool bSelected = action.m_sKey == m_sSelectedAction;
                builder.AddRect(bar, StateColor(p, action.m_State), 2.0f);
                if (bSelected)
                    builder.AddRectOutline(plUiRect(bar.x - 2.0f, bar.y - 2.0f, bar.width + 4.0f, bar.height + 4.0f), p.m_Focus, 1.5f, 3.0f);

                if (plUiRect(bar.x, bar.y - 2.0f, plUiMath::Max(bar.width, 5.0f), bar.height + 4.0f).Contains(vMouse) && ref_ui.IsHot(bar))
                    iHovered = static_cast<std::int32_t>(lane.m_Actions[i]);
            }

            y += fLaneHeight;
        }

        // The current time while running
        if (m_Build.m_Phase == BuildPhase::Running)
        {
            const float fx = plot.x + static_cast<float>(m_Build.m_fElapsedMs * fScale);
            ref_ui.VLine(fx, fTop, plUiMath::Max(fContent, plot.height), p.m_Ember);
        }

        Kit::EndScroll(ref_ui);

        if (iHovered >= 0)
        {
            const BuildAction& action = actions[iHovered];
            ref_ui.SetCursor(plUiCursor::Hand);
            plUiString tip;
            tip = plUiString8::Format("{}\n{}, {}", action.m_sName, action.m_sModule, StateText(action.m_State));
            if (action.m_State != ActionState::Running)
                plUiString8::AppendFormat(tip, ", {}", Format::Duration(action.m_fDurationMs));
            if (!action.m_sAgent.empty())
                plUiString8::AppendFormat(tip, "\non {}", action.m_sAgent);
            const plUiId tipId = ref_ui.GetId(action.m_sKey);
            ref_ui.Tooltip(tipId, tip);
            if (ref_ui.GetInput().WasButtonPressed(plUiMouseButton::Left))
            {
                SelectAction(action.m_sKey);
            }
        }
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Tabs

    void Workbench::DrawBuildTabs(plUiContext& ref_ui, const plUiRect& rect)
    {
        const BuildCounts counts = m_Build.Counts();
        plUiString problems, actions, history;
        problems = plUiString8::Format("{}", m_Build.GetProblems().size());
        actions = plUiString8::Format("{}", counts.m_uiTotal);
        history = plUiString8::Format("{}", m_History.size());
        const plUiTabItem tabs[] = {
            {"Problems", m_Build.GetProblems().empty() ? plUiStringView() : plUiStringView(problems)},
            {"Actions", counts.m_uiTotal == 0 ? plUiStringView() : plUiStringView(actions)},
            {"Output", {}},
            {"History", m_History.empty() ? plUiStringView() : plUiStringView(history)},
        };

        ref_ui.TabBar(ref_ui.GetId("build.tabs"), plUiRect(rect.x, rect.y, rect.width, 32.0f), plUiSpan(tabs), m_uiBuildTab);
        const plUiRect body(rect.x, rect.y + 38.0f, rect.width, rect.height - 38.0f);
        switch (m_uiBuildTab)
        {
            case 0: DrawProblems(ref_ui, body); break;
            case 1: DrawActions(ref_ui, body); break;
            case 2:
            {
                plUiLogViewOptions options;
                options.m_OnLink = [this](plUiStringView sPath, std::uint32_t uiLine, std::uint32_t) { OpenInEditor(sPath, uiLine); };
                plUiLogView::Draw(ref_ui, ref_ui.GetId("build.output"), body, m_Log, m_LogView, options);
                break;
            }
            default: DrawHistory(ref_ui, body); break;
        }
    }

    void Workbench::DrawProblems(plUiContext& ref_ui, const plUiRect& rect)
    {
        const Palette& p = m_Palette;
        const plUiArray<Diagnostic>& problems = m_Build.GetProblems();
        if (problems.empty())
        {
            ref_ui.Label(plUiFontSlot::Body, plUiRect(rect.x + 4.0f, rect.y + 8.0f, rect.width, 20.0f),
                m_Build.m_Phase == BuildPhase::Running ? "No errors or warnings so far." : "No errors or warnings.", 13.0f, p.m_InkMuted);
            return;
        }

        // Group by file, errors first. Ids: files are 1..n, problems are (file << 32) | (index + 1).
        plUiArray<plUiString> files;
        plUiArray<plUiArray<std::uint32_t>> byFile;
        for (std::uint32_t i = 0; i < problems.size(); ++i)
        {
            std::uint32_t uiFile = plUiInvalidIndex;
            for (std::uint32_t f = 0; f < files.size(); ++f)
            {
                if (plUiString8::IsEqualNoCase(files[f], problems[i].m_sFile))
                    uiFile = f;
            }

            if (uiFile == plUiInvalidIndex)
            {
                uiFile = static_cast<std::uint32_t>(files.size());
                files.push_back(problems[i].m_sFile);
                byFile.emplace_back();
                m_ProblemsTree.SetExpanded(uiFile + 1, true);
            }

            byFile[uiFile].push_back(i);
        }

        plUiTreeModel model;
        model.m_GetChildCount = [&](std::uint64_t uiParent) -> std::uint32_t
        { return uiParent == plUiTreeRoot ? static_cast<std::uint32_t>(files.size()) : (uiParent >> 32) == 0 ? static_cast<std::uint32_t>(byFile[static_cast<std::uint32_t>(uiParent - 1)].size()) : 0; };
        model.m_GetChild = [&](std::uint64_t uiParent, std::uint32_t uiIndex) -> std::uint64_t
        { return uiParent == plUiTreeRoot ? uiIndex + 1 : (uiParent << 32) | (byFile[static_cast<std::uint32_t>(uiParent - 1)][uiIndex] + 1); };
        model.m_GetIcon = [&](std::uint64_t uiItem) -> plUiStringView
        {
            if ((uiItem >> 32) == 0)
                return Icons::kFile;
            return problems[static_cast<std::uint32_t>(uiItem & 0xFFFFFFFF) - 1].m_bError ? Icons::kError : Icons::kWarning;
        };
        model.m_GetLabel = [&](std::uint64_t uiItem, plUiString& out_sLabel)
        {
            if ((uiItem >> 32) == 0)
            {
                const plUiString& sFile = files[static_cast<std::uint32_t>(uiItem - 1)];
                out_sLabel = plUiString8::Format("{}  ({})", sFile.empty() ? plUiStringView("Linker and tools") : plUiStringView(sFile), byFile[static_cast<std::uint32_t>(uiItem - 1)].size());
                return;
            }

            const Diagnostic& problem = problems[static_cast<std::uint32_t>(uiItem & 0xFFFFFFFF) - 1];
            out_sLabel = plUiString8::Format("{}{}{}", problem.m_sCode, problem.m_sCode.empty() ? "" : ": ", problem.m_sMessage);
        };
        model.m_DrawCell = [&](std::uint64_t uiItem, std::uint32_t, const plUiRect&, plUiTableCellContext& ref_ctx)
        {
            if ((uiItem >> 32) != 0)
            {
                const Diagnostic& problem = problems[static_cast<std::uint32_t>(uiItem & 0xFFFFFFFF) - 1];
                plUiString line;
                if (problem.m_uiLine > 0)
                    line = plUiString8::Format("line {}", problem.m_uiLine);
                ref_ctx.TextDim(line);
            }
        };

        const plUiTableColumn columns[] = {{"Problem", 600.0f, 120.0f, plUiTextHAlign::Left, false, true}, {"Where", 90.0f, 60.0f, plUiTextHAlign::Right, false, false}};
        plUiTableOptions options = Kit::TableOptions();
        options.m_bShowHeader = false;
        const plUiTreeResult result = plUiTree::Draw(ref_ui, ref_ui.GetId("build.problems"), rect, plUiSpan(columns), model, m_ProblemsTree, options);

        auto problemOf = [&](std::uint64_t uiItem) -> const Diagnostic*
        { return uiItem != plUiTreeNoItem && (uiItem >> 32) != 0 ? &problems[static_cast<std::uint32_t>(uiItem & 0xFFFFFFFF) - 1] : nullptr; };

        if (result.m_bSelectionChanged && m_ProblemsTree.m_uiFocusItem != plUiTreeNoItem)
        {
            if (const Diagnostic* pProblem = problemOf(m_ProblemsTree.m_uiFocusItem); pProblem != nullptr && !pProblem->m_sActionKey.empty())
                SelectAction(pProblem->m_sActionKey);
        }

        if (const Diagnostic* pProblem = problemOf(result.m_uiActivatedItem))
        {
            OpenInEditor(pProblem->m_sFile, pProblem->m_uiLine);
        }
    }

    void Workbench::DrawActions(plUiContext& ref_ui, const plUiRect& rect)
    {
        const Palette& p = m_Palette;
        const plUiArray<BuildAction>& actions = m_Build.GetActions();
        const BuildCounts counts = m_Build.Counts();

        // Filter chips
        struct Filter
        {
            const char* m_szLabel;
            std::uint32_t m_uiCount;
        };

        const Filter filters[] = {
            {"All", counts.m_uiTotal},
            {"Running", counts.m_uiRunning},
            {"Failed", counts.m_uiFailed},
            {"Ran", counts.m_uiRan},
            {"From cache", counts.m_uiCached},
            {"Not run", counts.m_uiNotRun + counts.m_uiUpToDate + counts.m_uiPending},
        };

        float cx = rect.x;
        for (std::uint32_t i = 0; i < PLUI_ARRAY_SIZE(filters); ++i)
        {
            plUiString label;
            label = plUiString8::Format("{}  {}", filters[i].m_szLabel, filters[i].m_uiCount);
            bool bClicked = false;
            cx += Kit::Chip(ref_ui, p, ref_ui.GetId(filters[i].m_szLabel), cx, rect.y, label, {}, &bClicked, m_uiActionsFilter == i) + 6.0f;
            if (bClicked)
                m_uiActionsFilter = i;
        }

        plUiTextEditOptions search;
        search.m_bSearch = true;
        search.m_sPlaceholder = "Search actions";
        search.m_fFontSize = 12.5f;
        plUiTextEdit::Draw(ref_ui, ref_ui.GetId("build.actionsearch"), plUiRect(rect.Right() - 220.0f, rect.y - 2.0f, 220.0f, 28.0f), m_ActionsSearch, search);

        m_ActionRows.clear();
        for (std::uint32_t i = 0; i < actions.size(); ++i)
        {
            const BuildAction& action = actions[i];
            const ActionState state = action.m_State;
            bool bShow = true;
            switch (m_uiActionsFilter)
            {
                case 1: bShow = state == ActionState::Running; break;
                case 2: bShow = state == ActionState::Failed; break;
                case 3: bShow = state == ActionState::Done; break;
                case 4: bShow = state == ActionState::Cached; break;
                case 5: bShow = state == ActionState::NotRun || state == ActionState::UpToDate || state == ActionState::Pending; break;
                default: break;
            }

            if (bShow && !m_ActionsSearch.m_sText.empty())
            {
                bShow = Text::ContainsNoCase(action.m_sName, m_ActionsSearch.m_sText) || Text::ContainsNoCase(action.m_sModule, m_ActionsSearch.m_sText) ||
                        Text::ContainsNoCase(action.m_sAgent, m_ActionsSearch.m_sText);
            }

            if (bShow)
                m_ActionRows.push_back(i);
        }

        const std::int32_t iSort = m_ActionsTable.m_Header.m_iSortColumn;
        const bool bAscending = m_ActionsTable.m_Header.m_bSortAscending;
        if (iSort >= 0)
        {
            std::sort(m_ActionRows.begin(), m_ActionRows.end(), [&](std::uint32_t a, std::uint32_t b) {
                const BuildAction& x = actions[a];
                const BuildAction& y = actions[b];
                int iOrder = 0;
                switch (iSort)
                {
                    case 0: iOrder = plUiString8::CompareNoCase(x.m_sName, y.m_sName); break;
                    case 1: iOrder = plUiString8::CompareNoCase(x.m_sModule, y.m_sModule); break;
                    case 2: iOrder = x.m_fDurationMs < y.m_fDurationMs ? -1 : x.m_fDurationMs > y.m_fDurationMs ? 1 : 0; break;
                    case 3: iOrder = plUiString8::CompareNoCase(x.m_sAgent, y.m_sAgent); break;
                    default: iOrder = static_cast<int>(x.m_State) - static_cast<int>(y.m_State); break;
                }

                return bAscending ? iOrder < 0 : iOrder > 0;
            });
        }

        const plUiTableColumn columns[] = {
            {"Action", 320.0f, 120.0f, plUiTextHAlign::Left, true, true},
            {"Module", 150.0f, 60.0f},
            {"Took", 80.0f, 50.0f, plUiTextHAlign::Right},
            {"Where", 140.0f, 60.0f},
            {"State", 110.0f, 60.0f},
        };

        const plUiTableResult result = plUiTable::Draw(ref_ui, ref_ui.GetId("build.actions"), plUiRect(rect.x, rect.y + 34.0f, rect.width, rect.height - 34.0f),
            plUiSpan(columns), static_cast<std::uint32_t>(m_ActionRows.size()),
            {.m_DrawCell = [&](std::uint32_t uiRow, std::uint32_t uiColumn, const plUiRect&, plUiTableCellContext& ref_ctx) {
                const BuildAction& action = actions[m_ActionRows[uiRow]];
                switch (uiColumn)
                {
                    case 0: ref_ctx.Text(action.m_sName); break;
                    case 1: ref_ctx.TextDim(action.m_sModule); break;
                    case 2:
                        if (action.IsFinished() && action.m_State != ActionState::UpToDate && action.m_State != ActionState::NotRun)
                            ref_ctx.Text(Format::Duration(action.m_fDurationMs));
                        break;
                    case 3: ref_ctx.TextDim(action.m_sAgent); break;
                    default:
                        ref_ctx.StatusDot(StateColor(p, action.m_State));
                        ref_ctx.Text(StateText(action.m_State));
                        break;
                }
            }},
            m_ActionsTable, Kit::TableOptions());

        if (result.m_bSelectionChanged && m_ActionsTable.m_uiFocusRow < m_ActionRows.size())
        {
            SelectAction(actions[m_ActionRows[m_ActionsTable.m_uiFocusRow]].m_sKey);
        }
    }

    void Workbench::DrawHistory(plUiContext& ref_ui, const plUiRect& rect)
    {
        const Palette& p = m_Palette;
        if (m_History.empty())
        {
            ref_ui.Label(plUiFontSlot::Body, plUiRect(rect.x + 4.0f, rect.y + 8.0f, rect.width, 20.0f), "No builds yet.", 13.0f, p.m_InkMuted);
            return;
        }

        const plUiTableColumn columns[] = {
            {"When", 150.0f, 80.0f, plUiTextHAlign::Left, false},
            {"What", 260.0f, 100.0f, plUiTextHAlign::Left, false, true},
            {"Result", 110.0f, 60.0f, plUiTextHAlign::Left, false},
            {"Took", 80.0f, 50.0f, plUiTextHAlign::Right, false},
            {"Actions", 190.0f, 80.0f, plUiTextHAlign::Left, false},
            {"Problems", 120.0f, 60.0f, plUiTextHAlign::Left, false},
        };

        plUiTable::Draw(ref_ui, ref_ui.GetId("build.history"), rect, plUiSpan(columns), static_cast<std::uint32_t>(m_History.size()),
            {.m_DrawCell = [&](std::uint32_t uiRow, std::uint32_t uiColumn, const plUiRect&, plUiTableCellContext& ref_ctx) {
                const BuildRecord& record = m_History[uiRow];
                plUiString text;
                switch (uiColumn)
                {
                    case 0:
                    {
                        const double fAgo = Platform::SecondsSince(record.m_sWhen);
                        ref_ctx.TextDim(fAgo >= 0.0 ? Format::Ago(fAgo, 0, 0) : plUiString(record.m_sWhen));
                        break;
                    }
                    case 1:
                        text = plUiString8::Format("{} {}, {} {} {}", record.m_sOperation, record.m_sTarget, record.m_sPlatform, record.m_sArchitecture, record.m_sConfiguration);
                        ref_ctx.Text(text);
                        break;
                    case 2:
                        ref_ctx.StatusDot(record.m_sResult == "succeeded" ? p.m_Ok : record.m_sResult == "failed" ? p.m_Err : p.m_Warn);
                        ref_ctx.Text(record.m_sResult);
                        break;
                    case 3: ref_ctx.Text(Format::Duration(record.m_fDurationMs)); break;
                    case 4:
                        text = plUiString8::Format("{} ran, {} cached, {} failed", record.m_uiRan, record.m_uiCached, record.m_uiFailed);
                        ref_ctx.TextDim(text);
                        break;
                    default:
                        text = plUiString8::Format("{} errors, {} warnings", record.m_uiErrors, record.m_uiWarnings);
                        ref_ctx.TextDim(text);
                        break;
                }
            }},
            m_HistoryTable, Kit::TableOptions());
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Side panel

    void Workbench::DrawBuildAside(plUiContext& ref_ui, const plUiRect& rect)
    {
        const Palette& p = m_Palette;
        const plUiArray<BuildAction>& actions = m_Build.GetActions();
        const float x = rect.x + 18.0f;
        const float fWidth = rect.width - 36.0f;

        if (const BuildAction* pAction = m_sSelectedAction.empty() ? nullptr : m_Build.FindAction(m_sSelectedAction))
        {
            DrawActionDetail(ref_ui, rect, *pAction);
            return;
        }

        float y = rect.y + 20.0f;
        if (actions.empty())
        {
            Kit::Caption(ref_ui, p, x, y, "This build");
            ref_ui.Label(plUiFontSlot::Body, plUiRect(x, y + 30.0f, fWidth, 120.0f),
                "Progress by module and the slowest actions show here while a build runs. Select an action to see its command line, what it read and wrote, "
                "and its compiler output.",
                13.0f, p.m_InkMuted, plUiTextHAlign::Left, plUiTextVAlign::Top, true);
            return;
        }

        // Progress by module
        plUiArray<ModuleBar> modules;
        for (const BuildAction& action : actions)
        {
            const plUiStringView sModule = action.m_sModule.empty() ? plUiStringView(action.m_sTarget) : plUiStringView(action.m_sModule);
            ModuleBar* pBar = nullptr;
            for (ModuleBar& bar : modules)
            {
                if (bar.m_sName == sModule)
                    pBar = &bar;
            }

            if (pBar == nullptr)
            {
                pBar = &modules.emplace_back();
                pBar->m_sName = sModule;
            }

            ++pBar->m_uiTotal;
            switch (action.m_State)
            {
                case ActionState::Done: ++pBar->m_uiRan; break;
                case ActionState::Cached: ++pBar->m_uiCached; break;
                case ActionState::Failed: ++pBar->m_uiFailed; break;
                case ActionState::UpToDate:
                case ActionState::NotRun: ++pBar->m_uiOther; break;
                default: break;
            }
        }

        const float fTop = Kit::BeginScroll(ref_ui, ref_ui.GetId("scroll.Aside"), rect, m_fAsideContent, m_vAsideScroll);
        y = fTop + 20.0f;
        Kit::Caption(ref_ui, p, x, y, "Progress by module");
        y += 32.0f;
        for (const ModuleBar& bar : modules)
        {
            ref_ui.Label(plUiFontSlot::Body, plUiRect(x, y, 100.0f, 20.0f), Kit::Elide(ref_ui, plUiFontSlot::Body, bar.m_sName, 13.0f, 96.0f), 13.0f, p.m_Ink);
            const float fTotal = static_cast<float>(plUiMath::Max(bar.m_uiTotal, 1u));
            const float fractions[] = {bar.m_uiCached / fTotal, bar.m_uiRan / fTotal, bar.m_uiFailed / fTotal, bar.m_uiOther / fTotal};
            const plUiColor8 colors[] = {p.m_Cache, p.m_InkMuted, p.m_Err, p.m_Done};
            Kit::Meter(ref_ui, p, plUiRect(x + 104.0f, y + 7.0f, fWidth - 170.0f, 6.0f), plUiSpan(fractions), plUiSpan(colors));
            plUiString text;
            text = plUiString8::Format("{} of {}", bar.m_uiRan + bar.m_uiCached + bar.m_uiFailed + bar.m_uiOther, bar.m_uiTotal);
            ref_ui.Label(plUiFontSlot::Body, plUiRect(x + fWidth - 60.0f, y, 60.0f, 20.0f), text, 12.0f, p.m_InkSoft, plUiTextHAlign::Right);
            y += 25.0f;
        }

        // Slowest actions
        plUiArray<std::uint32_t> slowest;
        m_Build.SlowestActions(6, slowest);
        if (!slowest.empty())
        {
            y += 18.0f;
            Kit::Caption(ref_ui, p, x, y, "Slowest actions");
            y += 32.0f;
            const double fLongest = plUiMath::Max(actions[slowest[0]].m_fDurationMs, 1.0);
            for (std::uint32_t uiIndex : slowest)
            {
                const BuildAction& action = actions[uiIndex];
                const plUiRect row(x - 8.0f, y - 4.0f, fWidth + 16.0f, 50.0f);
                bool bHovered = false;
                if (ref_ui.ButtonBehavior(ref_ui.GetId(action.m_sKey), row, &bHovered))
                    SelectAction(action.m_sKey);
                if (bHovered)
                    ref_ui.GetBuilder().AddRect(row, p.m_Hover, 5.0f);

                ref_ui.Label(plUiFontSlot::Mono, plUiRect(x, y, fWidth - 60.0f, 20.0f), Kit::Elide(ref_ui, plUiFontSlot::Mono, action.m_sName, 12.5f, fWidth - 64.0f), 12.5f, p.m_Ink);
                ref_ui.Label(plUiFontSlot::SemiBold, plUiRect(x + fWidth - 60.0f, y, 60.0f, 20.0f), Format::Duration(action.m_fDurationMs), 12.5f, p.m_Ink,
                    plUiTextHAlign::Right);
                plUiString where;
                where = plUiString8::Format("{}, {}", action.m_sModule, action.m_sAgent.empty() ? plUiStringView("This PC") : plUiStringView(action.m_sAgent));
                ref_ui.Label(plUiFontSlot::Body, plUiRect(x, y + 19.0f, fWidth, 18.0f), where, 11.5f, p.m_InkMuted);
                const float fFraction = static_cast<float>(action.m_fDurationMs / fLongest);
                ref_ui.GetBuilder().AddRect(plUiRect(x, y + 39.0f, fWidth * fFraction, 2.0f), action.m_State == ActionState::Failed ? p.m_Err : p.m_InkMuted);
                y += 52.0f;
            }
        }

        y += 18.0f;
        ref_ui.Label(plUiFontSlot::Body, plUiRect(x, y, fWidth, 60.0f),
            "Select an action in the timeline or the table to see its command line, what it read and wrote, and its compiler output.", 12.5f, p.m_InkMuted,
            plUiTextHAlign::Left, plUiTextVAlign::Top, true);
        y += 70.0f;
        m_fAsideContent = y - fTop;
        Kit::EndScroll(ref_ui);
    }

    void Workbench::DrawActionDetail(plUiContext& ref_ui, const plUiRect& rect, const BuildAction& action)
    {
        const Palette& p = m_Palette;
        const float x = rect.x + 18.0f;
        const float fWidth = rect.width - 36.0f;
        float y = rect.y + 16.0f;

        if (Kit::QuietButton(ref_ui, p, ref_ui.GetId("detail.back"), plUiRect(x - 10.0f, y, 150.0f, 26.0f), "All actions", Icons::kChevronLeft))
        {
            m_sSelectedAction.clear();
            return;
        }

        y += 36.0f;
        ref_ui.Label(plUiFontSlot::Mono, plUiRect(x, y, fWidth, 40.0f), action.m_sName, 14.0f, p.m_Ink, plUiTextHAlign::Left, plUiTextVAlign::Top, true);
        y += ref_ui.MeasureTextWidth(plUiFontSlot::Mono, action.m_sName, 14.0f) > fWidth ? 44.0f : 26.0f;
        {
            const plUiStringView sState = StateText(action.m_State);
            const float fPill = ref_ui.MeasureTextWidth(plUiFontSlot::SemiBold, sState, 12.0f) + 32.0f;
            ref_ui.GetBuilder().AddRect(plUiRect(x, y, fPill, 24.0f), p.m_Raised, 5.0f);
            ref_ui.GetBuilder().AddRect(plUiRect(x + 10.0f, y + 9.0f, 7.0f, 7.0f), StateColor(p, action.m_State), 3.5f);
            ref_ui.Label(plUiFontSlot::SemiBold, plUiRect(x + 23.0f, y, fPill, 24.0f), sState, 12.0f, p.m_Ink);
        }
        y += 36.0f;

        const float fHalf = (fWidth - 12.0f) * 0.5f;
        Kit::Fact(ref_ui, p, x, y, fHalf, "Module", action.m_sModule);
        Kit::Fact(ref_ui, p, x + fHalf + 12.0f, y, fHalf, "Target", action.m_sTarget);
        y += 46.0f;
        Kit::Fact(ref_ui, p, x, y, fHalf, "Took", action.IsFinished() ? Format::Duration(action.m_fDurationMs) : plUiString("-"));
        Kit::Fact(ref_ui, p, x + fHalf + 12.0f, y, fHalf, "Where", action.m_sAgent.empty() ? plUiStringView("-") : plUiStringView(action.m_sAgent));
        y += 50.0f;

        if (!action.m_sCommand.empty())
        {
            Kit::Caption(ref_ui, p, x, y, "Command line");
            if (ref_ui.Link(ref_ui.GetId("detail.copy"), plUiRect(x + fWidth - 40.0f, y, 40.0f, 20.0f), "Copy"))
                CopyText(action.m_sCommand);
            y += 24.0f;
            const plUiRect well(x, y, fWidth, 76.0f);
            ref_ui.GetBuilder().AddRect(well, p.m_Sunken, 5.0f);
            ref_ui.GetBuilder().PushClip(well);
            ref_ui.Label(plUiFontSlot::Mono, plUiRect(well.x + 8.0f, well.y + 6.0f, well.width - 16.0f, well.height - 12.0f), action.m_sCommand, 11.5f, p.m_InkSoft,
                plUiTextHAlign::Left, plUiTextVAlign::Top, true);
            ref_ui.GetBuilder().PopClip();
            y += 88.0f;
        }

        auto files = [&](plUiStringView sTitle, const plUiArray<plUiString>& paths)
        {
            if (paths.empty())
                return;
            plUiString title;
            title = plUiString8::Format("{} ({})", sTitle, paths.size());
            Kit::Caption(ref_ui, p, x, y, title);
            y += 24.0f;
            for (std::uint32_t i = 0; i < paths.size() && i < 4; ++i)
            {
                const plUiString sShown(Kit::Elide(ref_ui, plUiFontSlot::Body, plUiPath::GetFileNameAndExtension(paths[i]), 12.5f, fWidth));
                const float fLinkWidth = ref_ui.MeasureTextWidth(plUiFontSlot::Body, sShown, 12.5f);
                if (ref_ui.Link(ref_ui.GetId(paths[i]), plUiRect(x, y, fLinkWidth, 18.0f), sShown))
                    OpenInEditor(paths[i]);
                ref_ui.SetTooltip(paths[i]);
                y += 20.0f;
            }

            if (paths.size() > 4)
            {
                plUiString more;
                more = plUiString8::Format("and {} more", paths.size() - 4);
                ref_ui.Label(plUiFontSlot::Body, plUiRect(x, y, fWidth, 18.0f), more, 12.0f, p.m_InkMuted);
                y += 20.0f;
            }

            y += 10.0f;
        };

        files("Read", action.m_Inputs);
        files("Wrote", action.m_Outputs);

        // Output of the action
        if (m_sActionOutputKey != action.m_sKey || action.m_State == ActionState::Running)
        {
            m_sActionOutputKey = action.m_sKey;
            m_ActionOutput.Clear();
            m_ActionOutput.SetDefaultRules();
            m_ActionOutputView = plUiLogViewState();
            m_ActionOutput.AppendText(m_uiStdTab == 0 ? action.m_sStandardOutput : action.m_sStandardError);
            m_ActionOutput.Flush();
        }

        const plUiStringView tabs[] = {"Output", "Errors"};
        if (ref_ui.Segmented(ref_ui.GetId("detail.std"), plUiRect(x, y, 160.0f, 26.0f), plUiSpan(tabs), m_uiStdTab))
        {
            m_sActionOutputKey.clear();
        }

        y += 34.0f;
        const plUiRect output(x, y, fWidth, plUiMath::Max(80.0f, rect.Bottom() - y - 14.0f));
        if (m_ActionOutput.GetLineCount() == 0)
        {
            ref_ui.Label(plUiFontSlot::Body, plUiRect(x, y, fWidth, 20.0f), action.IsFinished() ? "Nothing was printed." : "Not finished yet.", 12.5f, p.m_InkMuted);
            return;
        }

        plUiLogViewOptions options;
        options.m_fFontSize = 11.5f;
        options.m_bShowJumpButton = false;
        options.m_OnLink = [this](plUiStringView sPath, std::uint32_t uiLine, std::uint32_t) { OpenInEditor(sPath, uiLine); };
        plUiLogView::Draw(ref_ui, ref_ui.GetId("detail.output"), output, m_ActionOutput, m_ActionOutputView, options);
    }
}
