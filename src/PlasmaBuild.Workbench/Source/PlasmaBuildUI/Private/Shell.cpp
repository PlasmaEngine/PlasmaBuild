// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#include "Icons.h"

#include "Kit.h"
#include "Platform.h"
#include "Workbench.h"

#include <PlasmaBuildUIModel/Format.h>
#include <PlasmaBuildUIModel/Text.h>
#include <UiBase/UiMath.h>
#include <UiBase/UiString.h>

#include <thread>

namespace PlasmaBuild::Workbench
{
    namespace
    {
        plUiString ExecutorText(plUiStringView sExecutor, std::uint32_t uiAgents)
        {
            if (sExecutor == "Distributed")
            {
                return uiAgents > 0 ? Format::Count(uiAgents, "agent", "agents") : plUiString("agents (none online)");
            }

            if (sExecutor == "Automatic" && uiAgents > 0)
            {
                return plUiString8::Concat("this PC and ", Format::Count(uiAgents, "agent", "agents"));
            }

            return plUiString("this PC");
        }

        bool Matches(plUiStringView sText, plUiStringView sQuery)
        {
            plUiSmallArray<plUiStringView, 8> words;
            plUiString query(sQuery);
            plUiSplit(query, words, {" "});
            for (plUiStringView sWord : words)
            {
                if (!Text::ContainsNoCase(sText, sWord))
                {
                    return false;
                }
            }

            return true;
        }
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Top bar

    void Workbench::DrawTopBar(plUiContext& ref_ui, const plUiRect& rect)
    {
        const Palette& p = m_Palette;
        plUiDrawBuilder& builder = ref_ui.GetBuilder();
        builder.AddRect(rect, p.m_Chrome);
        ref_ui.HLine(rect.x, rect.Bottom() - 1.0f, rect.width, p.m_Line);
        ref_ui.VLine(rect.x + 68.0f, rect.y, rect.height, p.m_Line);
        Kit::Icon(ref_ui, Icons::kBrand, plUiRect(rect.x + 22.0f, rect.y + 14.0f, 24.0f, 24.0f), p.m_Ember);

        // Project
        float x = rect.x + 84.0f;
        {
            const plUiString sName(m_sProjectPath.empty() ? plUiString("Open a project") : plUiString(Text::FileName(m_sProjectPath)));
            const float fWidth = ref_ui.MeasureTextWidth(plUiFontSlot::SemiBold, sName, 14.0f) + 50.0f;
            const plUiRect button(x - 6.0f, rect.y + 10.0f, fWidth, rect.height - 20.0f);
            bool bHovered = false;
            if (ref_ui.ButtonBehavior(ref_ui.GetId("top.project"), button, &bHovered))
            {
                ref_ui.OpenPopup(ref_ui.GetId("menu.project"));
            }

            if (bHovered)
            {
                builder.AddRect(button, p.m_Hover, 5.0f);
            }

            Kit::Icon(ref_ui, Icons::kFolder, plUiRect(x, rect.y + 19.0f, 14.0f, 14.0f), p.m_InkSoft);
            ref_ui.Label(plUiFontSlot::SemiBold, plUiRect(x + 22.0f, rect.y, fWidth, rect.height), sName, 14.0f, p.m_Ink);
            Kit::Icon(ref_ui, Icons::kChevronDown, plUiRect(button.Right() - 18.0f, rect.y + 23.0f, 8.0f, 8.0f), p.m_InkMuted);
            x = button.Right() + 16.0f;
        }

        // The sentence: Build <target> for <platform> <arch> in <configuration> on <executor>
        if (!m_sProjectPath.empty() && !m_Model.m_Targets.empty())
        {
            ref_ui.VLine(x - 8.0f, rect.y + 14.0f, rect.height - 28.0f, p.m_Line);
            auto word = [&](plUiStringView sWord)
            {
                ref_ui.Label(plUiFontSlot::Body, plUiRect(x + 4.0f, rect.y, 60.0f, rect.height), sWord, 14.0f, p.m_InkMuted);
                x += ref_ui.MeasureTextWidth(plUiFontSlot::Body, sWord, 14.0f) + 12.0f;
            };

            auto token = [&](plUiStringView sName, plUiStringView sValue)
            {
                bool bClicked = false;
                const plUiId id = ref_ui.GetId(plUiString8::Concat("token.", sName));
                x += Kit::Token(ref_ui, p, id, x, rect, sValue.empty() ? plUiStringView("-") : sValue, bClicked, IsBusy()) + 8.0f;
                if (bClicked)
                {
                    ref_ui.OpenPopup(ref_ui.GetId(plUiString8::Concat("menu.", sName)));
                }
            };

            word("Build");
            token("target", m_sTarget);
            word("for");
            token("platform", m_sPlatform);
            token("arch", m_sArchitecture);
            word("in");
            token("configuration", m_sConfiguration);
            word("on");
            token("executor", ExecutorText(m_sExecutor, m_Coordinator.m_uiActiveAgents));
        }

        // Right: palette, Open in IDE, Build
        float right = rect.Right() - 16.0f;
        if (!m_sProjectPath.empty())
        {
            const bool bBusy = IsBusy();
            const plUiStringView sLabel = bBusy ? "Cancel" : "Build";
            const plUiStringView sKey = bBusy ? "Shift+F5" : "F7";

            // Icon, label, key hint: sized for the wider of the Build and Cancel states, so the button keeps its width
            // (and the buttons to its left keep their places) when a build starts.
            const auto contentWidth = [&](plUiStringView sText, plUiStringView sHint)
            {
                return ref_ui.MeasureTextWidth(plUiFontSlot::SemiBold, sText, 14.0f) + ref_ui.MeasureTextWidth(plUiFontSlot::Mono, sHint, 10.5f) + 10.0f;
            };
            const float fMainWidth = plUiMath::Max(112.0f, 34.0f + plUiMath::Max(contentWidth("Build", "F7"), contentWidth("Cancel", "Shift+F5")) + 10.0f + 12.0f);
            const float fHintWidth = ref_ui.MeasureTextWidth(plUiFontSlot::Mono, sKey, 10.5f) + 10.0f;

            const plUiRect chevron(right - 32.0f, rect.y + 9.0f, 32.0f, rect.height - 18.0f);
            const plUiRect main(chevron.x - fMainWidth, chevron.y, fMainWidth, chevron.height);
            const plUiColor8 fill = bBusy ? p.m_Raised : p.m_Ember;
            const plUiColor8 ink = bBusy ? p.m_Ink : p.m_OnEmber;

            bool bHovered = false;
            if (ref_ui.ButtonBehavior(ref_ui.GetId("top.build"), main, &bHovered))
            {
                bBusy ? CancelOperation() : StartOperation("Build");
            }

            builder.AddRect(main, bHovered ? (bBusy ? p.m_Hover : p.m_EmberHover) : fill, plUiVec4(6.0f, 0.0f, 0.0f, 6.0f));
            Kit::Icon(ref_ui, bBusy ? Icons::kStop : Icons::kBolt, plUiRect(main.x + 14.0f, main.y + 10.0f, 14.0f, 14.0f), bBusy ? p.m_Err : ink);
            const float fHintX = main.Right() - 12.0f - fHintWidth;
            ref_ui.Label(plUiFontSlot::SemiBold, plUiRect(main.x + 34.0f, main.y, fHintX - main.x - 44.0f, main.height), sLabel, 14.0f, ink);
            Kit::KeyHint(ref_ui, fHintX, main.y + main.height * 0.5f, sKey, ink);
            ref_ui.SetTooltip(bBusy ? "Cancel the build and every compiler it started" : "Build the selected target");

            bool bChevronHovered = false;
            if (ref_ui.ButtonBehavior(ref_ui.GetId("top.buildmenu"), chevron, &bChevronHovered))
            {
                ref_ui.OpenPopup(ref_ui.GetId("menu.build"));
            }

            builder.AddRect(chevron, bChevronHovered ? (bBusy ? p.m_Hover : p.m_EmberHover) : fill, plUiVec4(0.0f, 6.0f, 6.0f, 0.0f));
            ref_ui.VLine(chevron.x, chevron.y, chevron.height, Kit::WithAlpha(p.m_OnEmber, 60));
            Kit::Icon(ref_ui, Icons::kChevronDown, plUiRect(chevron.x + 11.0f, chevron.y + 13.0f, 10.0f, 10.0f), ink);
            right = main.x - 10.0f;

            const plUiRect ide(right - 126.0f, chevron.y, 126.0f, chevron.height);
            if (ref_ui.Button(ref_ui.GetId("top.ide"), ide, "Open in IDE", {.m_sIconPath = Icons::kCode}))
            {
                OpenSheet(Sheet::OpenInIde);
            }

            ref_ui.SetTooltip("Generate the project files for your editor and open them (Ctrl+Shift+O)");
            right = ide.x - 10.0f;
        }

        if (ref_ui.IconButton(ref_ui.GetId("top.palette"), plUiRect(right - 34.0f, rect.y + 9.0f, 34.0f, 34.0f),
                {.m_sIconPath = Icons::kSearch, .m_sTooltip = "Search commands and rules (Ctrl+K)"}))
        {
            OpenPalette();
        }

        DrawProjectMenu(ref_ui);
        DrawSelectionMenus(ref_ui);
    }

    void Workbench::DrawProjectMenu(plUiContext& ref_ui)
    {
        ref_ui.SetNextMenuWidth(320.0f);
        if (!ref_ui.BeginContextMenu(ref_ui.GetId("menu.project"), plUiRect()))
        {
            return;
        }

        plUiArray<plUiString> recent;
        GetRecentProjects(recent);
        for (const plUiString& sPath : recent)
        {
            const bool bCurrent = plUiString8::IsEqualNoCase(sPath, m_sProjectPath);
            if (ref_ui.MenuItem(Text::FileName(sPath), {.m_sShortcut = sPath, .m_bChecked = bCurrent}) && !bCurrent)
            {
                OpenProject(sPath);
            }
        }

        if (!recent.empty())
        {
            ref_ui.MenuSeparator();
        }

        if (ref_ui.MenuItem("Open a project...", {.m_sShortcut = "Ctrl+O", .m_sIconPath = Icons::kFolder}))
            ChooseProject();
        if (ref_ui.MenuItem("New project...", {.m_sIconPath = Icons::kPlus}))
            OpenSheet(Sheet::NewProject);

        if (!m_sProjectPath.empty())
        {
            ref_ui.MenuSeparator();
            if (ref_ui.MenuItem("Read the rules again", {.m_sShortcut = "F5", .m_sIconPath = Icons::kRefresh}))
                RefreshProject();
            if (ref_ui.MenuItem("Generate project files...", {.m_sShortcut = "Ctrl+Shift+G", .m_sIconPath = Icons::kCode}))
                OpenSheet(Sheet::ProjectFiles);
            if (ref_ui.MenuItem("Show the project folder"))
                ShowFolder(m_sProjectPath);
            if (ref_ui.MenuItem("Close the project"))
                CloseProject();
        }

        ref_ui.EndContextMenu();
    }

    void Workbench::DrawSelectionMenus(plUiContext& ref_ui)
    {
        // Target
        if (ref_ui.BeginContextMenu(ref_ui.GetId("menu.target"), plUiRect()))
        {
            for (const TargetInfo& target : m_Model.m_Targets)
            {
                if (ref_ui.MenuItem(target.m_sName, {.m_sShortcut = target.m_sType, .m_bChecked = target.m_sName == m_sTarget}))
                    SetTarget(target.m_sName);
            }

            ref_ui.MenuSeparator();
            if (ref_ui.MenuItem("New target...", {.m_sIconPath = Icons::kPlus}))
                OpenSheet(Sheet::NewTarget);
            ref_ui.EndContextMenu();
        }

        // Platform
        ref_ui.SetNextMenuWidth(300.0f);
        if (ref_ui.BeginContextMenu(ref_ui.GetId("menu.platform"), plUiRect()))
        {
            const TargetInfo* pTarget = m_Model.FindTarget(m_sTarget);
            plUiArray<plUiString> names;
            if (!m_Platforms.empty())
            {
                for (const PlatformInfo& platform : m_Platforms)
                    names.push_back(platform.m_sName);
            }
            else
            {
                names = m_Model.m_Capabilities.m_Platforms;
            }

            for (const plUiString& sName : names)
            {
                const PlatformInfo* pPlatform = FindPlatform(m_Platforms, sName);
                plUiString sNote(pPlatform != nullptr ? pPlatform->SdkNote() : plUiString());
                bool bUsable = pPlatform == nullptr || pPlatform->HasSdk() || pPlatform->m_sSdkStatus.empty();
                if (pTarget != nullptr && !pTarget->Supports(sName))
                {
                    sNote = plUiString8::Concat(pTarget->m_sName, " does not support it");
                    bUsable = false;
                }

                const plUiStringView sLabel = pPlatform != nullptr && !pPlatform->m_sDisplayName.empty() ? plUiStringView(pPlatform->m_sDisplayName) : plUiStringView(sName);
                if (ref_ui.MenuItem(sLabel, {.m_sShortcut = sNote, .m_bEnabled = bUsable, .m_bChecked = sName == m_sPlatform}))
                    SetPlatform(sName);
            }

            ref_ui.EndContextMenu();
        }

        // Architecture
        if (ref_ui.BeginContextMenu(ref_ui.GetId("menu.arch"), plUiRect()))
        {
            const PlatformInfo* pPlatform = FindPlatform(m_Platforms, m_sPlatform);
            const plUiArray<plUiString>& architectures = pPlatform != nullptr ? pPlatform->m_Architectures : m_Model.m_Capabilities.m_Architectures;
            for (const plUiString& sArchitecture : architectures)
            {
                if (ref_ui.MenuItem(sArchitecture, {.m_bChecked = sArchitecture == m_sArchitecture}))
                    SetArchitecture(sArchitecture);
            }

            ref_ui.EndContextMenu();
        }

        // Configuration
        if (ref_ui.BeginContextMenu(ref_ui.GetId("menu.configuration"), plUiRect()))
        {
            plUiArray<plUiString> configurations = m_Model.m_Capabilities.m_Configurations;
            if (configurations.empty())
            {
                for (const char* szName : {"Debug", "Development", "Shipping"})
                    configurations.push_back(szName);
            }

            for (const plUiString& sConfiguration : configurations)
            {
                if (ref_ui.MenuItem(sConfiguration, {.m_bChecked = sConfiguration == m_sConfiguration}))
                    SetConfiguration(sConfiguration);
            }

            ref_ui.EndContextMenu();
        }

        // Executor
        ref_ui.SetNextMenuWidth(360.0f);
        if (ref_ui.BeginContextMenu(ref_ui.GetId("menu.executor"), plUiRect()))
        {
            const plUiString agents(Format::Count(m_Coordinator.m_uiActiveAgents, "agent online", "agents online"));
            if (ref_ui.MenuItem("This PC only", {.m_bChecked = m_sExecutor == "Local"}))
                SetExecutor("Local");
            if (ref_ui.MenuItem("This PC, plus agents when there are any", {.m_sShortcut = agents, .m_bChecked = m_sExecutor == "Automatic"}))
                SetExecutor("Automatic");
            if (ref_ui.MenuItem("Agents through the coordinator", {.m_sShortcut = agents, .m_bChecked = m_sExecutor == "Distributed"}))
                SetExecutor("Distributed");

            ref_ui.MenuSeparator();
            plUiString jobsLabel;
            jobsLabel = plUiString8::Format("Parallel jobs on this PC: {}", m_iJobs);
            if (ref_ui.BeginMenu(jobsLabel))
            {
                const std::int32_t iCores = static_cast<std::int32_t>(plUiMath::Max(1u, std::thread::hardware_concurrency()));
                plUiString label;
                for (std::int32_t iJobs : {1, 2, 4, 8, 12, 16, 24, 32, 48, 64})
                {
                    if (iJobs > iCores * 2)
                        break;
                    label = plUiString8::Format("{}", iJobs);
                    if (ref_ui.MenuItem(label, {.m_sShortcut = iJobs == iCores ? plUiStringView("one per core") : plUiStringView(), .m_bChecked = iJobs == m_iJobs}))
                        SetJobs(iJobs);
                }

                label = plUiString8::Format("{} (one per core)", iCores);
                if (ref_ui.MenuItem(label, {.m_bChecked = iCores == m_iJobs}))
                    SetJobs(iCores);
                ref_ui.EndMenu();
            }

            ref_ui.MenuSeparator();
            if (m_CoordinatorProcess.IsRunning())
            {
                if (ref_ui.MenuItem("Stop the coordinator on this PC"))
                    StopCoordinator();
            }
            else if (!m_Coordinator.m_bOnline)
            {
                if (ref_ui.MenuItem("Start a coordinator on this PC"))
                    StartCoordinator();
            }

            if (ref_ui.MenuItem("Show the coordinator", {.m_sShortcut = "Ctrl+3"}))
                SelectScreen(Screen::Coordinator);
            ref_ui.EndContextMenu();
        }

        // Build
        if (ref_ui.BeginContextMenu(ref_ui.GetId("menu.build"), plUiRect()))
        {
            const bool bIdle = !IsBusy();
            if (ref_ui.MenuItem("Build", {.m_sShortcut = "F7", .m_bEnabled = bIdle, .m_sIconPath = Icons::kBolt}))
                StartOperation("Build");
            if (ref_ui.MenuItem("Rebuild from scratch", {.m_sShortcut = "Ctrl+Shift+B", .m_bEnabled = bIdle, .m_sIconPath = Icons::kRefresh}))
                StartOperation("Rebuild");
            if (ref_ui.MenuItem("Clean", {.m_bEnabled = bIdle, .m_sIconPath = Icons::kTrash}))
                StartOperation("Clean");
            ref_ui.MenuSeparator();
            if (ref_ui.MenuItem("Cancel", {.m_sShortcut = "Shift+F5", .m_bEnabled = !bIdle, .m_sIconPath = Icons::kStop}))
                CancelOperation();
            ref_ui.MenuSeparator();
            if (ref_ui.MenuItem("Open in IDE...", {.m_sShortcut = "Ctrl+Shift+O", .m_bEnabled = bIdle, .m_sIconPath = Icons::kExternal}))
                OpenSheet(Sheet::OpenInIde);
            if (ref_ui.MenuItem("Generate project files...", {.m_sShortcut = "Ctrl+Shift+G", .m_sIconPath = Icons::kCode}))
                OpenSheet(Sheet::ProjectFiles);
            ref_ui.EndContextMenu();
        }
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Rail and status bar

    void Workbench::DrawRail(plUiContext& ref_ui, const plUiRect& rect)
    {
        const Palette& p = m_Palette;
        plUiDrawBuilder& builder = ref_ui.GetBuilder();
        builder.AddRect(rect, p.m_Chrome);
        ref_ui.VLine(rect.Right() - 1.0f, rect.y, rect.height, p.m_Line);

        auto item = [&](Screen screen, float y, plUiStringView sIcon, plUiStringView sLabel, plUiStringView sTooltip, std::uint32_t uiBadge)
        {
            const plUiRect button(rect.x, y, rect.width, 58.0f);
            const bool bSelected = m_Screen == screen;
            const bool bEnabled = screen == Screen::Settings || !m_sProjectPath.empty();
            bool bHovered = false;
            if (ref_ui.ButtonBehavior(ref_ui.GetId(sLabel), button, &bHovered) && bEnabled)
            {
                SelectScreen(screen);
            }

            ref_ui.SetTooltip(sTooltip);
            if (bSelected)
            {
                builder.AddRect(plUiRect(button.x, button.y + 8.0f, 2.0f, button.height - 16.0f), p.m_Ember);
            }

            const plUiColor8 ink = !bEnabled ? Kit::WithAlpha(p.m_InkMuted, 120) : bSelected ? p.m_Ember : bHovered ? p.m_Ink : p.m_InkMuted;
            Kit::Icon(ref_ui, sIcon, plUiRect(button.x + rect.width * 0.5f - 9.0f, button.y + 10.0f, 18.0f, 18.0f), ink);
            ref_ui.Label(plUiFontSlot::Body, plUiRect(button.x, button.y + 32.0f, rect.width, 16.0f), sLabel, 11.0f, bSelected ? p.m_Ink : ink,
                plUiTextHAlign::Center);
            if (uiBadge > 0)
            {
                const plUiRect badge(button.x + rect.width * 0.5f + 5.0f, button.y + 4.0f, 16.0f, 16.0f);
                builder.AddRect(badge, p.m_Err, 8.0f);
                plUiString count;
                count = plUiString8::Format("{}", uiBadge);
                ref_ui.Label(plUiFontSlot::SemiBold, badge, uiBadge > 9 ? plUiStringView("9+") : plUiStringView(count), 10.0f, p.m_OnEmber, plUiTextHAlign::Center);
            }
        };

        const std::uint32_t uiErrors = m_Build.m_Phase == BuildPhase::Failed || m_Build.m_Phase == BuildPhase::Running ? m_Build.ErrorCount() : 0;
        item(Screen::Build, rect.y + 6.0f, Icons::kBolt, "Build", "Build (Ctrl+1)", uiErrors);
        item(Screen::Project, rect.y + 64.0f, Icons::kProject, "Project", "Project (Ctrl+2)", 0);
        item(Screen::Coordinator, rect.y + 122.0f, Icons::kServer, "Coordinator", "Coordinator (Ctrl+3)", 0);
        item(Screen::Settings, rect.Bottom() - 64.0f, Icons::kSliders, "Settings", "Settings (Ctrl+,)", 0);
    }

    void Workbench::DrawStatusBar(plUiContext& ref_ui, const plUiRect& rect)
    {
        const Palette& p = m_Palette;
        plUiDrawBuilder& builder = ref_ui.GetBuilder();
        builder.AddRect(rect, p.m_Chrome);
        ref_ui.HLine(rect.x, rect.y, rect.width, p.m_Line);

        auto segment = [&](float x, const plUiColor8& dot, plUiStringView sText) -> float
        {
            if (dot.a != 0)
            {
                builder.AddRect(plUiRect(x, rect.y + rect.height * 0.5f - 3.0f, 6.0f, 6.0f), dot, 3.0f);
                x += 12.0f;
            }

            ref_ui.Label(plUiFontSlot::Body, plUiRect(x, rect.y, 600.0f, rect.height), sText, 12.0f, p.m_InkSoft);
            return x + ref_ui.MeasureTextWidth(plUiFontSlot::Body, sText, 12.0f) + 20.0f;
        };

        float x = rect.x + 16.0f;
        plUiString text;
        plUiColor8 dot = p.m_Done;
        if (IsBusy())
        {
            const BuildCounts counts = m_Build.Counts();
            if (m_sOperation == "Build" || m_sOperation == "Rebuild")
            {
                text = plUiString8::Format("{} {}: {} of {} actions", m_sOperation == "Rebuild" ? "Rebuilding" : "Building", m_Build.m_sTarget, counts.Finished(), counts.m_uiTotal);
            }
            else if (const GenerateRun::Item* pItem = m_sOperation == "Generate" ? m_GenerateRun.Current() : nullptr)
            {
                const GeneratorInfo* pGenerator = FindGenerator(m_Generators, pItem->m_sGenerator);
                const std::uint32_t uiTotal = static_cast<std::uint32_t>(m_GenerateRun.GetItems().size());
                text = plUiString8::Format("Generating {}", pGenerator != nullptr ? plUiStringView(pGenerator->m_sName) : plUiStringView(pItem->m_sGenerator));
                if (uiTotal > 1)
                    plUiString8::AppendFormat(text, ", {} of {}", uiTotal - m_GenerateRun.Count(GenerateStep::Waiting), uiTotal);
            }
            else
            {
                text = plUiString8::Format("{} is running", m_sOperation);
            }

            dot = p.m_Ember;
        }
        else if (!m_History.empty())
        {
            const BuildRecord& last = m_History[0];
            const double fAgo = Platform::SecondsSince(last.m_sWhen);
            const plUiString ago(fAgo >= 0.0 ? Format::Ago(fAgo, 0, 0) : plUiString(last.m_sWhen));
            text = plUiString8::Format("Last build {} {}, {}", last.m_sResult, ago, Format::Duration(last.m_fDurationMs));
            dot = last.m_sResult == "succeeded" ? p.m_Ok : last.m_sResult == "failed" ? p.m_Err : p.m_Warn;
        }
        else if (m_sProjectPath.empty())
        {
            text = "No project open";
        }
        else if (m_bModelLoading)
        {
            text = "Reading the rules";
            dot = p.m_Ember;
        }
        else
        {
            text = "Not built yet";
        }

        x = segment(x, dot, text);

        if (m_Build.m_Phase != BuildPhase::Never)
        {
            Kit::Icon(ref_ui, Icons::kError, plUiRect(x, rect.y + 7.0f, 12.0f, 12.0f), p.m_Err);
            plUiString counts;
            counts = plUiString8::Format("{}", m_Build.ErrorCount());
            ref_ui.Label(plUiFontSlot::Body, plUiRect(x + 16.0f, rect.y, 40.0f, rect.height), counts, 12.0f, p.m_InkSoft);
            x += 16.0f + ref_ui.MeasureTextWidth(plUiFontSlot::Body, counts, 12.0f) + 8.0f;
            Kit::Icon(ref_ui, Icons::kWarning, plUiRect(x, rect.y + 7.0f, 12.0f, 12.0f), p.m_Warn);
            counts = plUiString8::Format("{}", m_Build.WarningCount());
            ref_ui.Label(plUiFontSlot::Body, plUiRect(x + 16.0f, rect.y, 40.0f, rect.height), counts, 12.0f, p.m_InkSoft);
        }

        // Right: coordinator
        plUiString coordinator;
        plUiColor8 coordinatorDot = p.m_Done;
        if (m_Coordinator.m_bOnline)
        {
            coordinator = plUiString8::Format("Coordinator on, {}", Format::Count(m_Coordinator.m_uiActiveAgents, "agent online", "agents online"));
            coordinatorDot = m_Coordinator.m_uiActiveAgents > 0 ? p.m_Ok : p.m_Warn;
        }
        else if (IsCoordinatorStarting())
        {
            coordinator = "Coordinator starting";
            coordinatorDot = p.m_Warn;
        }
        else
        {
            coordinator = "Coordinator off";
        }

        const float fRightText = ref_ui.MeasureTextWidth(plUiFontSlot::Body, coordinator, 12.0f) + 12.0f;
        const plUiRect coordinatorRect(rect.Right() - 16.0f - fRightText, rect.y, fRightText, rect.height);
        bool bHovered = false;
        if (ref_ui.ButtonBehavior(ref_ui.GetId("status.coordinator"), coordinatorRect, &bHovered) && !m_sProjectPath.empty())
        {
            SelectScreen(Screen::Coordinator);
        }

        segment(coordinatorRect.x, coordinatorDot, coordinator);
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Start screen

    void Workbench::DrawStart(plUiContext& ref_ui, const plUiRect& rect)
    {
        const Palette& p = m_Palette;
        const float fWidth = plUiMath::Min(640.0f, rect.width - 64.0f);
        const float x = rect.x + (rect.width - fWidth) * 0.5f;
        float y = rect.y + plUiMath::Max(48.0f, rect.height * 0.14f);

        Kit::Icon(ref_ui, Icons::kBrand, plUiRect(x, y, 40.0f, 40.0f), p.m_Ember);
        ref_ui.Label(plUiFontSlot::SemiBold, plUiRect(x, y + 56.0f, fWidth, 36.0f), "PlasmaBuild Workbench", 28.0f, p.m_Ink);
        ref_ui.Label(plUiFontSlot::Body, plUiRect(x, y + 96.0f, fWidth, 22.0f), "Open a folder with PlasmaBuild rules, or start a new project.", 14.0f,
            p.m_InkSoft);
        y += 140.0f;

        if (ref_ui.Button(ref_ui.GetId("start.open"), plUiRect(x, y, 180.0f, 36.0f), "Open a project", {.m_Style = plUiButtonStyle::Primary, .m_sIconPath = Icons::kFolder}))
            ChooseProject();
        if (ref_ui.Button(ref_ui.GetId("start.new"), plUiRect(x + 192.0f, y, 160.0f, 36.0f), "New project", {.m_sIconPath = Icons::kPlus}))
            OpenSheet(Sheet::NewProject);
        y += 64.0f;

        if (m_sCliPath.empty())
        {
            if (ref_ui.Callout(ref_ui.GetId("start.cli"), plUiRect(x, y, fWidth, 76.0f), "The PlasmaBuild CLI was not found",
                    "The Workbench runs it to read rules and build. Install PlasmaBuild, or set its location in Settings.", false))
            {
            }

            y += 92.0f;
        }

        plUiArray<plUiString> recent;
        GetRecentProjects(recent);
        if (!recent.empty())
        {
            Kit::Caption(ref_ui, p, x, y, "Recent projects");
            y += 30.0f;
            for (const plUiString& sPath : recent)
            {
                const plUiRect row(x - 10.0f, y, fWidth + 20.0f, 48.0f);
                bool bHovered = false;
                if (ref_ui.ButtonBehavior(ref_ui.GetId(sPath), row, &bHovered))
                {
                    OpenProject(sPath);
                }

                if (bHovered)
                {
                    ref_ui.GetBuilder().AddRect(row, p.m_Hover, 6.0f);
                    ref_ui.SetCursor(plUiCursor::Hand);
                }

                Kit::Icon(ref_ui, Icons::kFolder, plUiRect(x, y + 16.0f, 16.0f, 16.0f), p.m_InkMuted);
                ref_ui.Label(plUiFontSlot::SemiBold, plUiRect(x + 28.0f, y + 6.0f, fWidth - 28.0f, 20.0f), Text::FileName(sPath), 14.0f, p.m_Ink);
                ref_ui.Label(plUiFontSlot::Body, plUiRect(x + 28.0f, y + 25.0f, fWidth - 28.0f, 18.0f),
                    Kit::Elide(ref_ui, plUiFontSlot::Body, sPath, 12.0f, fWidth - 28.0f), 12.0f, p.m_InkMuted);
                y += 50.0f;
                if (y > rect.Bottom() - 50.0f)
                {
                    break;
                }
            }
        }
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Toasts and the command palette

    void Workbench::DrawToasts(plUiContext& ref_ui, const plUiRect& client)
    {
        const Palette& p = m_Palette;
        plUiDrawBuilder& builder = ref_ui.GetBuilder();
        constexpr float kWidth = 380.0f;
        float y = client.Bottom() - 40.0f;

        std::int32_t iDismiss = -1;
        for (std::uint32_t i = static_cast<std::uint32_t>(m_Toasts.size()); i-- > 0;)
        {
            ToastEntry& toast = m_Toasts[i];
            const float fTextWidth = kWidth - 86.0f - (toast.m_sAction.empty() ? 0.0f : ref_ui.MeasureTextWidth(plUiFontSlot::SemiBold, toast.m_sAction, 13.0f) + 12.0f);
            const float fLines = plUiMath::Ceil(ref_ui.MeasureTextWidth(plUiFontSlot::Body, toast.m_sText, 13.0f) / fTextWidth);
            const float fHeight = plUiMath::Max(48.0f, 18.0f * plUiMath::Clamp(fLines, 1.0f, 4.0f) + 26.0f);
            const plUiRect card(client.Right() - kWidth - 20.0f, y - fHeight, kWidth, fHeight);
            y = card.y - 8.0f;

            const plUiColor8 accent = toast.m_Kind == ToastKind::Ok ? p.m_Ok : toast.m_Kind == ToastKind::Warning ? p.m_Warn : toast.m_Kind == ToastKind::Error ? p.m_Err : p.m_InkSoft;
            plUiStringView sIcon = toast.m_Kind == ToastKind::Ok ? Icons::kCheckCircle : toast.m_Kind == ToastKind::Warning ? Icons::kWarning : toast.m_Kind == ToastKind::Error ? Icons::kError : Icons::kInfo;

            builder.AddShadow(card, p.m_bLight ? plUiColor8(0, 0, 0, 40) : plUiColor8(0, 0, 0, 140), 16.0f, plUiVec2(0.0f, 4.0f), plUiVec4(8.0f));
            builder.AddRect(card, p.m_Raised, 8.0f);
            builder.AddRectOutline(card, p.m_LineStrong, 1.0f, 8.0f);
            Kit::Icon(ref_ui, sIcon, plUiRect(card.x + 14.0f, card.y + 15.0f, 16.0f, 16.0f), accent);
            ref_ui.Label(plUiFontSlot::Body, plUiRect(card.x + 40.0f, card.y + 13.0f, fTextWidth, fHeight - 22.0f), toast.m_sText, 13.0f, p.m_Ink,
                plUiTextHAlign::Left, plUiTextVAlign::Top, true);

            ref_ui.PushId(toast.m_uiId);
            float fRight = card.Right() - 36.0f;
            if (!toast.m_sAction.empty())
            {
                const float fActionWidth = ref_ui.MeasureTextWidth(plUiFontSlot::SemiBold, toast.m_sAction, 13.0f);
                if (ref_ui.Link(ref_ui.GetId("action"), plUiRect(fRight - fActionWidth, card.y + 13.0f, fActionWidth, 20.0f), toast.m_sAction))
                {
                    if ((toast.m_OnAction != nullptr))
                        toast.m_OnAction();
                    iDismiss = static_cast<std::int32_t>(i);
                }
            }

            if (ref_ui.IconButton(ref_ui.GetId("close"), plUiRect(card.Right() - 30.0f, card.y + 11.0f, 22.0f, 22.0f), {.m_sIconPath = Icons::kClose}))
            {
                iDismiss = static_cast<std::int32_t>(i);
            }

            ref_ui.PopId();
        }

        if (iDismiss >= 0 && static_cast<std::uint32_t>(iDismiss) < m_Toasts.size())
        {
            m_Toasts.erase(m_Toasts.begin() + static_cast<std::uint32_t>(iDismiss));
        }
    }

    void Workbench::DrawPalette(plUiContext& ref_ui, const plUiRect& client)
    {
        if (!m_bPaletteOpen)
        {
            return;
        }

        const Palette& p = m_Palette;
        const plUiId modalId = ref_ui.GetId("palette");
        if (!ref_ui.BeginModal(modalId, {}, plUiVec2(620.0f, 420.0f), &m_bPaletteOpen))
        {
            return;
        }

        const plUiRect area = ref_ui.GetPopupContentRect();
        const plUiId editId = ref_ui.GetId("palette.query");
        if (m_bPaletteJustOpened)
        {
            ref_ui.SetFocus(editId);
            m_bPaletteJustOpened = false;
        }

        plUiTextEditOptions options;
        options.m_sPlaceholder = "Type a command, target or module";
        options.m_bSearch = true;
        options.m_bEnterCommits = false;
        if (plUiTextEdit::Draw(ref_ui, editId, plUiRect(area.x + 12.0f, area.y + 12.0f, area.width - 24.0f, 36.0f), m_PaletteQuery, options).m_bChanged)
        {
            m_uiPaletteSelection = 0;
        }

        plUiArray<std::uint32_t> matches;
        for (std::uint32_t i = 0; i < m_PaletteCommands.size(); ++i)
        {
            if (Matches(m_PaletteCommands[i].m_sLabel, m_PaletteQuery.m_sText) || Matches(m_PaletteCommands[i].m_sKind, m_PaletteQuery.m_sText))
            {
                matches.push_back(i);
            }
        }

        const plUiInputState& input = ref_ui.GetInput();
        if (input.WasKeyPressed(plUiKey::Down) && m_uiPaletteSelection + 1 < matches.size())
            ++m_uiPaletteSelection;
        if (input.WasKeyPressed(plUiKey::Up) && m_uiPaletteSelection > 0)
            --m_uiPaletteSelection;
        m_uiPaletteSelection = plUiMath::Min(m_uiPaletteSelection, matches.empty() ? 0u : static_cast<std::uint32_t>(matches.size()) - 1);

        std::int32_t iRun = input.WasKeyPressed(plUiKey::Enter) && !matches.empty() ? static_cast<std::int32_t>(matches[m_uiPaletteSelection]) : -1;

        const plUiRect list(area.x + 6.0f, area.y + 58.0f, area.width - 12.0f, area.height - 64.0f);
        constexpr float kRow = 34.0f;
        float fScroll = plUiMath::Max(0.0f, (m_uiPaletteSelection + 1) * kRow - list.height);
        ref_ui.GetBuilder().PushClip(list);
        for (std::uint32_t i = 0; i < matches.size(); ++i)
        {
            const plUiRect row(list.x, list.y + i * kRow - fScroll, list.width, kRow);
            if (row.Bottom() < list.y || row.y > list.Bottom())
            {
                continue;
            }

            const PaletteCommand& command = m_PaletteCommands[matches[i]];
            bool bHovered = false;
            if (ref_ui.ButtonBehavior(ref_ui.GetId(i + 1000), row, &bHovered))
            {
                iRun = static_cast<std::int32_t>(matches[i]);
            }

            if (bHovered)
            {
                m_uiPaletteSelection = i;
            }

            if (i == m_uiPaletteSelection)
            {
                ref_ui.GetBuilder().AddRect(row, p.m_Hover, 6.0f);
            }

            ref_ui.Label(plUiFontSlot::Body, plUiRect(row.x + 12.0f, row.y, row.width - 200.0f, row.height), command.m_sLabel, 14.0f, p.m_Ink);
            ref_ui.Label(plUiFontSlot::Body, plUiRect(row.Right() - 190.0f, row.y, 178.0f, row.height), command.m_sKind, 12.0f, p.m_InkMuted, plUiTextHAlign::Right);
        }

        if (matches.empty())
        {
            ref_ui.Label(plUiFontSlot::Body, plUiRect(list.x + 12.0f, list.y, list.width, kRow), "Nothing matches.", 13.0f, p.m_InkMuted);
        }

        ref_ui.GetBuilder().PopClip();
        ref_ui.EndModal();

        if (iRun >= 0)
        {
            m_bPaletteOpen = false;
            ref_ui.ClosePopup(modalId);
            const plUiFunction<void()> run = m_PaletteCommands[iRun].m_Run;
            run();
        }

        PLUI_IGNORE_UNUSED(client);
    }
}
