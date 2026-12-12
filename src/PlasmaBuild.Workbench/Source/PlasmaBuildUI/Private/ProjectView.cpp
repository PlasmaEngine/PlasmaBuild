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

#include <chrono>
#include <filesystem>

namespace PlasmaBuild::Workbench
{
    namespace
    {
        constexpr float kPad = 26.0f;
        constexpr std::uint32_t kMaxFiles = 20000;

        /// Height of wrapped text, estimated from its width. PlasmaUI has no wrapped-text measure.
        float TextHeight(plUiContext& ref_ui, plUiFontSlot slot, plUiStringView sText, float fSize, float fWidth)
        {
            const float fText = ref_ui.MeasureTextWidth(slot, sText, fSize) * 1.06f;
            const float fLines = plUiMath::Max(1.0f, plUiMath::Ceil(fText / plUiMath::Max(fWidth, 1.0f)));
            return fLines * fSize * 1.45f;
        }

        float Paragraph(plUiContext& ref_ui, float x, float y, float fWidth, plUiStringView sText, float fSize, const plUiColor8& color)
        {
            const float fHeight = TextHeight(ref_ui, plUiFontSlot::Body, sText, fSize, fWidth);
            ref_ui.Label(plUiFontSlot::Body, plUiRect(x, y, fWidth, fHeight + 4.0f), sText, fSize, color, plUiTextHAlign::Left, plUiTextVAlign::Top, true);
            return fHeight;
        }

        float Section(plUiContext& ref_ui, const Palette& p, float x, float y, plUiStringView sText)
        {
            ref_ui.Label(plUiFontSlot::SemiBold, plUiRect(x, y, 600.0f, 22.0f), sText, 14.0f, p.m_Ink);
            return 30.0f;
        }

        /// A tinted note with an icon. Returns its height.
        float Note(plUiContext& ref_ui, const Palette& p, float x, float y, float fWidth, plUiStringView sText, bool bWarning)
        {
            const plUiColor8 color = bWarning ? p.m_Warn : p.m_InkSoft;
            const float fText = TextHeight(ref_ui, plUiFontSlot::Body, sText, 13.0f, fWidth - 44.0f);
            const plUiRect rect(x, y, fWidth, fText + 22.0f);
            ref_ui.GetBuilder().AddRect(rect, Kit::WithAlpha(color, 26), 6.0f);
            ref_ui.GetBuilder().AddRectOutline(rect, Kit::WithAlpha(color, 70), 1.0f, 6.0f);
            Kit::Icon(ref_ui, bWarning ? Icons::kWarning : Icons::kInfo, plUiRect(x + 13.0f, y + 13.0f, 14.0f, 14.0f), color);
            ref_ui.Label(plUiFontSlot::Body, plUiRect(x + 36.0f, y + 11.0f, fWidth - 44.0f, fText + 4.0f), sText, 13.0f, p.m_Ink, plUiTextHAlign::Left,
                plUiTextVAlign::Top, true);
            return rect.height;
        }

        /// Facts in a grid of three columns. A long value spans more columns. Returns the height.
        float FactGrid(plUiContext& ref_ui, const Palette& p, float x, float y, float fWidth, plUiSpan<const plUiStringView> pairs)
        {
            constexpr float kGap = 12.0f;
            const float fColumn = (fWidth - 2.0f * kGap) / 3.0f;
            std::uint32_t uiColumn = 0;
            float fy = y;
            bool bAny = false;
            for (std::uint32_t i = 0; i + 1 < pairs.size(); i += 2)
            {
                if (pairs[i + 1].empty())
                    continue;
                const float fValue = ref_ui.MeasureTextWidth(plUiFontSlot::SemiBold, pairs[i + 1], 13.5f) + 8.0f;
                std::uint32_t uiSpan = 1;
                while (uiSpan < 3 && fValue > uiSpan * fColumn + (uiSpan - 1) * kGap)
                    ++uiSpan;
                if (uiColumn + uiSpan > 3)
                {
                    uiColumn = 0;
                    fy += 52.0f;
                }

                const float fSpanWidth = uiSpan * fColumn + (uiSpan - 1) * kGap - 8.0f;
                const plUiString sValue(Kit::Elide(ref_ui, plUiFontSlot::SemiBold, pairs[i + 1], 13.5f, fSpanWidth));
                Kit::Fact(ref_ui, p, x + uiColumn * (fColumn + kGap), fy, fSpanWidth, pairs[i], sValue);
                uiColumn += uiSpan;
                bAny = true;
            }

            return bAny ? fy - y + 52.0f : 0.0f;
        }

        bool ContainsNoCase(const plUiArray<plUiString>& values, plUiStringView sValue)
        {
            for (const plUiString& value : values)
            {
                if (plUiString8::IsEqualNoCase(value, sValue))
                    return true;
            }

            return false;
        }

        plUiString RelativeTo(plUiStringView sRoot, plUiStringView sPath)
        {
            plUiString path(sPath);
            plUiPath::MakeClean(path);
            plUiString root(sRoot);
            plUiPath::MakeClean(root);
            if (!root.empty() && plUiString8::StartsWithNoCase(path, root))
            {
                path.erase(0, root.size());
                Text::TrimLeft(path, "/");
            }

            return path;
        }

        plUiString Lowered(plUiStringView sText)
        {
            plUiString text(sText);
            Text::ToLower(text);
            return text;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Layered graph

        struct GraphNode
        {
            plUiString m_sName;
            plUiString m_sKind; ///< target or module
            bool m_bDim = false;
            bool m_bFocus = false;
            bool m_bVirtual = false; ///< a lane a long link passes through, not drawn
            std::uint32_t m_uiLayer = 0;
            float m_fOrder = 0.0f;
            plUiArray<std::uint32_t> m_In;
            plUiArray<std::uint32_t> m_Out;
            plUiRect m_Rect;
        };

        struct GraphEdge
        {
            std::uint32_t m_uiFrom = 0; ///< built first
            std::uint32_t m_uiTo = 0;
            bool m_bDashed = false;
            plUiArray<std::uint32_t> m_Route; ///< the lanes it passes through in the columns between its ends
        };

        struct Graph
        {
            plUiArray<GraphNode> m_Nodes;
            plUiArray<GraphEdge> m_Edges;
            std::uint32_t m_uiLayers = 0;
            std::uint32_t m_uiMaxRows = 0;

            std::uint32_t Find(plUiStringView sName) const
            {
                for (std::uint32_t i = 0; i < m_Nodes.size(); ++i)
                {
                    if (plUiString8::IsEqualNoCase(m_Nodes[i].m_sName, sName))
                        return i;
                }

                return plUiInvalidIndex;
            }

            std::uint32_t Add(plUiStringView sName, plUiStringView sKind, bool bDim = false)
            {
                std::uint32_t uiIndex = Find(sName);
                if (uiIndex == plUiInvalidIndex)
                {
                    uiIndex = static_cast<std::uint32_t>(m_Nodes.size());
                    GraphNode& node = m_Nodes.emplace_back();
                    node.m_sName = sName;
                    node.m_sKind = sKind;
                    node.m_bDim = bDim;
                }
                else if (!bDim)
                {
                    m_Nodes[uiIndex].m_bDim = false;
                }

                return uiIndex;
            }

            void Link(std::uint32_t uiFrom, std::uint32_t uiTo, bool bDashed)
            {
                if (uiFrom == uiTo || uiFrom == plUiInvalidIndex || uiTo == plUiInvalidIndex)
                    return;
                for (GraphEdge& edge : m_Edges)
                {
                    if (edge.m_uiFrom == uiFrom && edge.m_uiTo == uiTo)
                    {
                        edge.m_bDashed = edge.m_bDashed && bDashed;
                        return;
                    }
                }

                m_Edges.push_back({uiFrom, uiTo, bDashed});
                m_Nodes[uiFrom].m_Out.push_back(uiTo);
                m_Nodes[uiTo].m_In.push_back(uiFrom);
            }

            /// Drops each link another path already implies (A -> C when A -> B -> C exists). What depends on what is
            /// unchanged, but the picture loses most of its lines.
            void Reduce()
            {
                const std::uint32_t uiCount = static_cast<std::uint32_t>(m_Nodes.size());
                plUiArray<bool> reached;
                plUiArray<std::uint32_t> stack;
                plUiArray<GraphEdge> kept;
                for (const GraphEdge& edge : m_Edges)
                {
                    // Is edge.m_uiTo reachable from edge.m_uiFrom without this edge?
                    reached.clear();
                    reached.resize(uiCount, false);
                    stack.clear();
                    for (std::uint32_t uiNext : m_Nodes[edge.m_uiFrom].m_Out)
                    {
                        if (uiNext != edge.m_uiTo)
                        {
                            reached[uiNext] = true;
                            stack.push_back(uiNext);
                        }
                    }

                    bool bImplied = false;
                    while (!stack.empty() && !bImplied)
                    {
                        const std::uint32_t uiCurrent = stack.back();
                        stack.pop_back();
                        for (std::uint32_t uiNext : m_Nodes[uiCurrent].m_Out)
                        {
                            if (uiNext == edge.m_uiTo)
                            {
                                bImplied = true;
                                break;
                            }

                            if (!reached[uiNext])
                            {
                                reached[uiNext] = true;
                                stack.push_back(uiNext);
                            }
                        }
                    }

                    if (!bImplied)
                        kept.push_back(edge);
                }

                m_Edges = kept;
                for (GraphNode& node : m_Nodes)
                {
                    node.m_In.clear();
                    node.m_Out.clear();
                }
                for (const GraphEdge& edge : m_Edges)
                {
                    m_Nodes[edge.m_uiFrom].m_Out.push_back(edge.m_uiTo);
                    m_Nodes[edge.m_uiTo].m_In.push_back(edge.m_uiFrom);
                }
            }

            /// Longest-path layers, then two barycentre sweeps to reduce crossings.
            void Layout()
            {
                const std::uint32_t uiCount = static_cast<std::uint32_t>(m_Nodes.size());
                for (std::uint32_t uiPass = 0; uiPass < uiCount; ++uiPass)
                {
                    bool bChanged = false;
                    for (const GraphEdge& edge : m_Edges)
                    {
                        if (m_Nodes[edge.m_uiTo].m_uiLayer < m_Nodes[edge.m_uiFrom].m_uiLayer + 1)
                        {
                            m_Nodes[edge.m_uiTo].m_uiLayer = m_Nodes[edge.m_uiFrom].m_uiLayer + 1;
                            bChanged = true;
                        }
                    }

                    if (!bChanged)
                        break;
                }

                m_uiLayers = 0;
                for (const GraphNode& node : m_Nodes)
                    m_uiLayers = plUiMath::Max(m_uiLayers, node.m_uiLayer + 1);

                // A link that skips columns gets a lane in each column it crosses, so it runs between the nodes rather
                // than behind them, and the ordering below keeps those lanes near the nodes they join.
                for (GraphEdge& edge : m_Edges)
                {
                    const std::uint32_t uiFromLayer = m_Nodes[edge.m_uiFrom].m_uiLayer;
                    const std::uint32_t uiToLayer = m_Nodes[edge.m_uiTo].m_uiLayer;
                    if (uiToLayer <= uiFromLayer + 1)
                        continue;

                    plUiRemove(m_Nodes[edge.m_uiFrom].m_Out, edge.m_uiTo);
                    plUiRemove(m_Nodes[edge.m_uiTo].m_In, edge.m_uiFrom);
                    std::uint32_t uiPrevious = edge.m_uiFrom;
                    for (std::uint32_t uiLayer = uiFromLayer + 1; uiLayer < uiToLayer; ++uiLayer)
                    {
                        const std::uint32_t uiLane = static_cast<std::uint32_t>(m_Nodes.size());
                        GraphNode& lane = m_Nodes.emplace_back();
                        lane.m_bVirtual = true;
                        lane.m_uiLayer = uiLayer;
                        lane.m_In.push_back(uiPrevious);
                        m_Nodes[uiPrevious].m_Out.push_back(uiLane);
                        edge.m_Route.push_back(uiLane);
                        uiPrevious = uiLane;
                    }

                    m_Nodes[uiPrevious].m_Out.push_back(edge.m_uiTo);
                    m_Nodes[edge.m_uiTo].m_In.push_back(uiPrevious);
                }

                const std::uint32_t uiAll = static_cast<std::uint32_t>(m_Nodes.size());
                plUiArray<plUiArray<std::uint32_t>> layers;
                layers.resize(m_uiLayers);
                for (std::uint32_t i = 0; i < uiAll; ++i)
                    layers[m_Nodes[i].m_uiLayer].push_back(i);

                auto assign = [&](plUiArray<std::uint32_t>& layer)
                {
                    for (std::uint32_t r = 0; r < layer.size(); ++r)
                        m_Nodes[layer[r]].m_fOrder = static_cast<float>(r);
                };

                for (plUiArray<std::uint32_t>& layer : layers)
                {
                    std::sort(layer.begin(), layer.end(), [&](std::uint32_t a, std::uint32_t b) { return plUiString8::CompareNoCase(m_Nodes[a].m_sName, m_Nodes[b].m_sName) < 0; });
                    assign(layer);
                }

                // Barycentre sweeps, left to right against the column before and right to left against the column after.
                plUiArray<float> centre;
                centre.resize(uiAll);
                auto sweep = [&](plUiArray<std::uint32_t>& layer, bool bForward)
                {
                    for (std::uint32_t uiNode : layer)
                    {
                        const plUiArray<std::uint32_t>& near = bForward ? m_Nodes[uiNode].m_In : m_Nodes[uiNode].m_Out;
                        float fSum = 0.0f;
                        for (std::uint32_t uiNear : near)
                            fSum += m_Nodes[uiNear].m_fOrder;
                        centre[uiNode] = near.empty() ? m_Nodes[uiNode].m_fOrder : fSum / near.size();
                    }

                    std::sort(layer.begin(), layer.end(), [&](std::uint32_t a, std::uint32_t b) { return centre[a] < centre[b]; });
                    assign(layer);
                };

                for (std::uint32_t uiSweep = 0; uiSweep < 4; ++uiSweep)
                {
                    for (std::uint32_t l = 1; l < layers.size(); ++l)
                        sweep(layers[l], true);
                    for (std::uint32_t l = static_cast<std::uint32_t>(layers.size()) - 1; l-- > 0;)
                        sweep(layers[l], false);
                }

                m_uiMaxRows = 0;
                for (const plUiArray<std::uint32_t>& layer : layers)
                    m_uiMaxRows = plUiMath::Max(m_uiMaxRows, static_cast<std::uint32_t>(layer.size()));

                // Centre short layers against the tallest one.
                for (const plUiArray<std::uint32_t>& layer : layers)
                {
                    const float fOffset = (m_uiMaxRows - layer.size()) * 0.5f;
                    for (std::uint32_t uiNode : layer)
                        m_Nodes[uiNode].m_fOrder += fOffset;
                }
            }

            /// Everything upstream and downstream of uiNode.
            void Chain(std::uint32_t uiNode, plUiArray<bool>& out_inChain) const
            {
                out_inChain.clear();
                out_inChain.resize(m_Nodes.size(), false);
                out_inChain[uiNode] = true;
                for (int iDirection = 0; iDirection < 2; ++iDirection)
                {
                    plUiArray<std::uint32_t> stack;
                    stack.push_back(uiNode);
                    plUiArray<bool> seen;
                    seen.resize(m_Nodes.size(), false);
                    while (!stack.empty())
                    {
                        const std::uint32_t uiCurrent = stack.back();
                        stack.pop_back();
                        const plUiArray<std::uint32_t>& next = iDirection == 0 ? m_Nodes[uiCurrent].m_In : m_Nodes[uiCurrent].m_Out;
                        for (std::uint32_t uiNext : next)
                        {
                            if (!seen[uiNext])
                            {
                                seen[uiNext] = true;
                                out_inChain[uiNext] = true;
                                stack.push_back(uiNext);
                            }
                        }
                    }
                }
            }
        };

        void AddTargetEdges(const ProjectModel& model, Graph& ref_graph)
        {
            for (std::uint32_t i = 0; i < ref_graph.m_Nodes.size(); ++i)
            {
                const TargetInfo* pTarget = model.FindTarget(ref_graph.m_Nodes[i].m_sName);
                if (pTarget == nullptr)
                    continue;
                for (const TargetLink& link : pTarget->m_Links)
                {
                    if (link.m_bResolved)
                        ref_graph.Link(ref_graph.Find(link.m_sTarget), i, link.m_sKind == "runtime" || link.m_sKind == "optional");
                }
            }
        }
    }

    // -----------------------------------------------------------------------------------------------------------------

    void Workbench::DrawProject(plUiContext& ref_ui, const plUiRect& rect)
    {
        const Palette& p = m_Palette;
        if (m_bFilesDirty && m_uiExplorerMode == 1)
        {
            RebuildFileTree();
        }

        // The explorer grows with the window until it is dragged to a width of its own.
        const float fAuto = plUiMath::Clamp(rect.width * 0.17f, 240.0f, 340.0f);
        float fExplorer = m_fExplorerWidth > 0.0f ? plUiMath::Min(m_fExplorerWidth, rect.width * 0.5f) : fAuto;
        const plUiSplitterResult explorerSplit =
            ref_ui.Splitter(ref_ui.GetId("project.explorer.split"), rect, fExplorer, {.m_bVertical = true, .m_fMinA = 220.0f, .m_fMinB = 480.0f, .m_fDefaultSplit = fAuto});
        const plUiRect explorer = explorerSplit.m_A;
        const plUiRect rest = explorerSplit.m_B;
        if (explorerSplit.m_bChanged)
            m_fExplorerWidth = plUiMath::Abs(fExplorer - fAuto) < 0.5f ? 0.0f : fExplorer; // a double-click goes back to following the window

        ref_ui.GetBuilder().AddRect(explorer, p.m_Panel);
        ref_ui.VLine(explorer.Right(), explorer.y, explorer.height, p.m_Line);
        DrawExplorer(ref_ui, explorer);

        if (m_sSourcePath.empty())
        {
            DrawDetail(ref_ui, rest);
            return;
        }

        m_fSourceSplit = plUiMath::Min(m_fSourceSplit, rest.width - 380.0f);
        float fDetailWidth = rest.width - m_fSourceSplit;
        const plUiSplitterResult sourceSplit =
            ref_ui.Splitter(ref_ui.GetId("project.split"), rest, fDetailWidth, {.m_bVertical = true, .m_fMinA = 380.0f, .m_fMinB = 280.0f, .m_fDefaultSplit = rest.width - 420.0f});
        m_fSourceSplit = rest.width - fDetailWidth;
        DrawDetail(ref_ui, sourceSplit.m_A);
        DrawSourcePane(ref_ui, sourceSplit.m_B);
    }

    void Workbench::DrawExplorer(plUiContext& ref_ui, const plUiRect& rect)
    {
        const Palette& p = m_Palette;
        const float x = rect.x + 12.0f;
        const float fWidth = rect.width - 24.0f;
        float y = rect.y + 12.0f;

        const plUiStringView modes[] = {"Build model", "Files"};
        if (ref_ui.Segmented(ref_ui.GetId("explorer.mode"), plUiRect(x, y, fWidth, 28.0f), plUiSpan(modes), m_uiExplorerMode) && m_uiExplorerMode == 1)
        {
            m_bFilesDirty = true;
        }

        y += 38.0f;
        plUiTextEditOptions filter;
        filter.m_bSearch = true;
        filter.m_sPlaceholder = m_uiExplorerMode == 0 ? plUiStringView("Filter targets and modules") : plUiStringView("Filter files");
        filter.m_fFontSize = 13.0f;
        plUiTextEdit::Draw(ref_ui, ref_ui.GetId("explorer.filter"), plUiRect(x, y, fWidth, 30.0f), m_ExplorerFilter, filter);
        y += 42.0f;

        const plUiRect footer(rect.x, rect.Bottom() - 56.0f, rect.width, 56.0f);
        const plUiRect list(rect.x, y, rect.width, footer.y - y);
        const plUiStringView sFilter = m_ExplorerFilter.m_sText;

        if (m_uiExplorerMode == 1)
        {
            if (m_Files.empty())
            {
                ref_ui.Label(plUiFontSlot::Body, plUiRect(x, y, fWidth, 20.0f), "No project is open.", 13.0f, p.m_InkMuted);
            }
            else
            {
                DrawFilesTree(ref_ui, list, sFilter);
            }
        }
        else
        {
            DrawModelList(ref_ui, list, sFilter);
        }

        // New module, with the other kinds in a menu
        ref_ui.HLine(footer.x, footer.y, footer.width, p.m_Line);
        const plUiRect button(x, footer.y + 12.0f, fWidth - 36.0f, 32.0f);
        if (ref_ui.Button(ref_ui.GetId("explorer.newmodule"), button, "New module", {.m_sIconPath = plUiIcons::kPlus, .m_bDisabled = m_sProjectPath.empty()}))
            OpenSheet(Sheet::NewModule);
        if (ref_ui.Button(ref_ui.GetId("explorer.newmore"), plUiRect(button.Right() + 4.0f, button.y, 32.0f, 32.0f), "",
                {.m_sIconPath = plUiIcons::kChevronDown, .m_bDisabled = m_sProjectPath.empty()}))
            ref_ui.OpenPopup(ref_ui.GetId("menu.newrule"));
        if (ref_ui.BeginContextMenu(ref_ui.GetId("menu.newrule"), plUiRect()))
        {
            if (ref_ui.MenuItem("New target..."))
                OpenSheet(Sheet::NewTarget);
            if (ref_ui.MenuItem("New workspace..."))
                OpenSheet(Sheet::NewWorkspace);
            ref_ui.MenuSeparator();
            if (ref_ui.MenuItem("New project..."))
                OpenSheet(Sheet::NewProject);
            ref_ui.EndContextMenu();
        }
    }

    void Workbench::DrawModelList(plUiContext& ref_ui, const plUiRect& rect, plUiStringView sFilter)
    {
        const Palette& p = m_Palette;
        if (!m_bModelLoaded)
        {
            ref_ui.Label(plUiFontSlot::Body, plUiRect(rect.x + 14.0f, rect.y, rect.width - 28.0f, 20.0f), m_bModelLoading ? "Reading the rules..." : "No rules read yet.",
                13.0f, p.m_InkMuted);
            return;
        }

        constexpr float kRow = 29.0f;
        constexpr float kGroup = 34.0f;
        const float fTop = Kit::BeginScroll(ref_ui, ref_ui.GetId("scroll.Explorer"), rect, m_fExplorerContent, m_vExplorerScroll);
        float y = fTop + 2.0f;
        const float x = rect.x + 6.0f;
        // Rows stop short of the scrollbar when there is one, so the notes on their right stay readable.
        const bool bScrolls = m_fExplorerContent > rect.height;
        const float fWidth = rect.width - 12.0f - (bScrolls ? ref_ui.GetTheme().m_fScrollbarSize + 4.0f : 0.0f);

        auto matches = [&](plUiStringView sName) { return sFilter.empty() || Text::ContainsNoCase(sName, sFilter); };
        auto group = [&](plUiStringView sTitle)
        {
            ref_ui.Label(plUiFontSlot::SemiBold, plUiRect(x + 8.0f, y + 10.0f, fWidth, 18.0f), sTitle, 12.0f, p.m_InkMuted);
            y += kGroup;
        };
        auto row = [&](plUiStringView sKind, plUiStringView sName, plUiStringView sIcon, plUiStringView sNote, bool bWarning, plUiStringView sTooltip)
        {
            const plUiRect r(x, y, fWidth, kRow - 2.0f);
            const bool bSelected = m_sSelectedKind == sKind && plUiString8::IsEqualNoCase(m_sSelectedName, sName);
            bool bHovered = false;
            plUiString id(plUiString8::Concat(sKind, ":", sName));
            if (ref_ui.ButtonBehavior(ref_ui.GetId(id), r, &bHovered))
                SelectRule(sKind, sName);
            if (!sTooltip.empty())
                ref_ui.SetTooltip(sTooltip);
            if (bSelected)
                ref_ui.GetBuilder().AddRect(r, Kit::WithAlpha(p.m_Ember, 38), 5.0f);
            else if (bHovered)
                ref_ui.GetBuilder().AddRect(r, p.m_Hover, 5.0f);
            Kit::Icon(ref_ui, bWarning ? Icons::kWarning : sIcon, plUiRect(r.x + 9.0f, r.y + 7.0f, 14.0f, 14.0f), bWarning ? p.m_Warn : p.m_InkSoft);
            const float fNote = sNote.empty() ? 0.0f : ref_ui.MeasureTextWidth(plUiFontSlot::Body, sNote, 11.5f) + 10.0f;
            ref_ui.Label(bSelected ? plUiFontSlot::SemiBold : plUiFontSlot::Body, plUiRect(r.x + 31.0f, r.y, r.width - 40.0f - fNote, r.height),
                Kit::Elide(ref_ui, plUiFontSlot::Body, sName, 13.5f, r.width - 40.0f - fNote), 13.5f, p.m_Ink);
            if (!sNote.empty())
                ref_ui.Label(plUiFontSlot::Body, plUiRect(r.Right() - fNote - 2.0f, r.y, fNote, r.height), sNote, 11.5f, p.m_InkMuted, plUiTextHAlign::Right);
            y += kRow;
        };

        const ProjectModel& model = m_Model;
        bool bAny = false;
        auto groupIf = [&](bool bHas, plUiStringView sTitle)
        {
            if (bHas)
            {
                group(sTitle);
                bAny = true;
            }
        };

        // Workspaces
        {
            bool bHas = false;
            for (const WorkspaceInfo& workspace : model.m_Workspaces)
                bHas |= matches(workspace.m_sName);
            groupIf(bHas, model.m_Workspaces.size() == 1 ? "Workspace" : "Workspaces");
            for (const WorkspaceInfo& workspace : model.m_Workspaces)
            {
                if (!matches(workspace.m_sName))
                    continue;
                plUiString note(Format::Count(workspace.m_BuildTargets.size(), "target", "targets"));
                row("workspace", workspace.m_sName, plUiIcons::kFolder, note, !workspace.m_sError.empty(), workspace.m_sError);
            }
        }

        // Targets
        {
            bool bHas = false;
            for (const TargetInfo& target : model.m_Targets)
                bHas |= matches(target.m_sName) && !ContainsNoCase(model.m_UnusedTargets, target.m_sName);
            groupIf(bHas, "Targets");
            for (const TargetInfo& target : model.m_Targets)
            {
                if (!matches(target.m_sName) || ContainsNoCase(model.m_UnusedTargets, target.m_sName))
                    continue;
                plUiStringView sNote;
                if (plUiString8::IsEqualNoCase(target.m_sName, m_sTarget))
                    sNote = IsBusy() && m_sOperation != "Clean" ? plUiStringView("building") : plUiStringView("selected");
                else if (target.IsLibrary())
                    sNote = "library";
                row("target", target.m_sName, Icons::kTarget, sNote, !target.m_sError.empty(), target.m_sError);
            }
        }

        // Modules
        {
            bool bHas = false;
            for (const ModuleInfo& module : model.m_Modules)
                bHas |= matches(module.m_sName) && !ContainsNoCase(model.m_UnusedModules, module.m_sName);
            groupIf(bHas, "Modules");
            for (const ModuleInfo& module : model.m_Modules)
            {
                if (!matches(module.m_sName) || ContainsNoCase(model.m_UnusedModules, module.m_sName))
                    continue;
                plUiString note;
                if (!module.m_bEnabled)
                    note = "off";
                else if (!module.m_sType.empty() && module.m_sType != "Runtime")
                    note = Lowered(module.m_sType);
                else if (!module.m_sLanguage.empty() && module.m_sLanguage != "Cpp" && module.m_sLanguage != "C++")
                    note = Lowered(module.m_sLanguage);
                row("module", module.m_sName, Icons::kModule, note, false, {});
            }
        }

        // Rule files nothing uses
        {
            bool bHas = false;
            for (const plUiString& sName : model.m_UnusedTargets)
                bHas |= matches(sName);
            for (const plUiString& sName : model.m_UnusedModules)
                bHas |= matches(sName);
            groupIf(bHas, "Rule files nothing uses");
            for (const plUiString& sName : model.m_UnusedTargets)
            {
                if (matches(sName))
                    row("target", sName, Icons::kTarget, "target", true, "No workspace builds this target, so generated IDE projects leave it out.");
            }

            for (const plUiString& sName : model.m_UnusedModules)
            {
                if (matches(sName))
                    row("module", sName, Icons::kModule, "module", true, "No target builds this module, so it is never compiled.");
            }
        }

        if (!bAny)
        {
            ref_ui.Label(plUiFontSlot::Body, plUiRect(x + 8.0f, y + 8.0f, fWidth, 20.0f), sFilter.empty() ? "This project has no rules yet." : "Nothing matches.", 13.0f,
                p.m_InkMuted);
            y += 36.0f;
        }

        m_fExplorerContent = y - fTop + 8.0f;
        Kit::EndScroll(ref_ui);
    }

    void Workbench::DrawFilesTree(plUiContext& ref_ui, const plUiRect& rect, plUiStringView sFilter)
    {
        // A filter flattens the tree to the matching files.
        m_FileMatches.clear();
        if (!sFilter.empty())
        {
            for (std::uint32_t i = 1; i < m_Files.size(); ++i)
            {
                if (!m_Files[i].m_bFolder && Text::ContainsNoCase(m_Files[i].m_sPath, sFilter))
                    m_FileMatches.push_back(i);
            }
        }

        const bool bFlat = !sFilter.empty();
        plUiTreeModel model;
        model.m_GetChildCount = [&](std::uint64_t uiParent) -> std::uint32_t
        {
            if (bFlat)
                return uiParent == plUiTreeRoot ? static_cast<std::uint32_t>(m_FileMatches.size()) : 0;
            return static_cast<std::uint32_t>(m_Files[uiParent == plUiTreeRoot ? 0 : static_cast<std::uint32_t>(uiParent)].m_Children.size());
        };
        model.m_GetChild = [&](std::uint64_t uiParent, std::uint32_t uiIndex) -> std::uint64_t
        {
            if (bFlat)
                return m_FileMatches[uiIndex];
            return m_Files[uiParent == plUiTreeRoot ? 0 : static_cast<std::uint32_t>(uiParent)].m_Children[uiIndex];
        };
        model.m_GetIcon = [&](std::uint64_t uiItem) -> plUiStringView { return m_Files[static_cast<std::uint32_t>(uiItem)].m_bFolder ? plUiIcons::kFolder : plUiIcons::kFile; };
        model.m_GetLabel = [&](std::uint64_t uiItem, plUiString& out_sLabel)
        { out_sLabel = bFlat ? m_Files[static_cast<std::uint32_t>(uiItem)].m_sPath : m_Files[static_cast<std::uint32_t>(uiItem)].m_sName; };

        const plUiTableColumn columns[] = {{"Name", 400.0f, 100.0f, plUiTextHAlign::Left, false, true}};
        plUiTableOptions options = Kit::TableOptions();
        options.m_bShowHeader = false;
        const plUiTreeResult result = plUiTree::Draw(ref_ui, ref_ui.GetId("explorer.files"), plUiRect(rect.x + 4.0f, rect.y, rect.width - 8.0f, rect.height),
            plUiSpan(columns), model, m_FilesTree, options);

        auto fileOf = [&](std::uint64_t uiItem) -> const FileNode* { return uiItem != plUiTreeNoItem && uiItem < m_Files.size() ? &m_Files[static_cast<std::uint32_t>(uiItem)] : nullptr; };

        if (result.m_bSelectionChanged)
        {
            if (const FileNode* pNode = fileOf(m_FilesTree.m_uiFocusItem); pNode != nullptr && !pNode->m_bFolder)
                SelectRule("file", pNode->m_sPath);
        }

        if (const FileNode* pNode = fileOf(result.m_uiActivatedItem); pNode != nullptr && !pNode->m_bFolder)
        {
            OpenInEditor(pNode->m_sPath);
        }

        if (result.m_uiContextItem != plUiTreeNoItem)
        {
            m_uiFileContext = result.m_uiContextItem;
            ref_ui.OpenPopup(ref_ui.GetId("menu.files"));
        }

        if (ref_ui.BeginContextMenu(ref_ui.GetId("menu.files"), plUiRect()))
        {
            if (const FileNode* pNode = fileOf(m_uiFileContext))
            {
                const plUiString sPath(pNode->m_sPath);
                plUiString folder(pNode->m_bFolder ? plUiString(sPath) : plUiString(Text::FileDirectory(sPath)));
                Text::Trim(folder, "/");
                auto newHere = [&](Sheet sheet)
                {
                    OpenSheet(sheet);
                    plUiString absolute(ProjectFile(folder));
                    plUiPath::MakeClean(absolute);
                    plUiString8::ReplaceAll(absolute, "/", "\\");
                    m_SheetFolder.SetText(absolute);
                };

                if (!pNode->m_bFolder && ref_ui.MenuItem("Open in editor"))
                    OpenInEditor(sPath);
                if (ref_ui.MenuItem("Show in folder"))
                    ShowFolder(ProjectFile(sPath));
                if (ref_ui.MenuItem("Copy path"))
                    CopyText(ProjectFile(sPath));
                ref_ui.MenuSeparator();
                if (ref_ui.MenuItem("New module here..."))
                    newHere(Sheet::NewModule);
                if (ref_ui.MenuItem("New target here..."))
                    newHere(Sheet::NewTarget);
                if (ref_ui.MenuItem("New workspace here..."))
                    newHere(Sheet::NewWorkspace);
            }

            ref_ui.EndContextMenu();
        }
    }

    void Workbench::RebuildFileTree()
    {
        m_bFilesDirty = false;
        m_Files.clear();
        m_FileMatches.clear();
        if (m_sProjectPath.empty())
        {
            return;
        }

        FileNode& root = m_Files.emplace_back();
        root.m_bFolder = true;
        root.m_sName = Text::FileName(m_sProjectPath);

        // Breadth-first so a huge tree is cut at its deepest levels.
        plUiArray<std::uint32_t> queue;
        queue.push_back(0);
        plUiArray<plUiString> names;
        plUiArray<bool> isFolder;
        for (std::uint32_t uiNext = 0; uiNext < queue.size() && m_Files.size() < kMaxFiles; ++uiNext)
        {
            const std::uint32_t uiParent = queue[uiNext];
            const plUiString sRelative(m_Files[uiParent].m_sPath);
            Platform::ListFolder(ProjectFile(sRelative.empty() ? plUiStringView(".") : plUiStringView(sRelative)), names, isFolder);

            // Folders first, then files, by name.
            plUiArray<std::uint32_t> order;
            for (std::uint32_t i = 0; i < names.size(); ++i)
                order.push_back(i);
            std::sort(order.begin(), order.end(), [&](std::uint32_t a, std::uint32_t b) { return isFolder[a] != isFolder[b] ? isFolder[a] : plUiString8::CompareNoCase(names[a], names[b]) < 0; });

            for (std::uint32_t i : order)
            {
                const plUiStringView sName = names[i];
                if (sName.starts_with(".") || (isFolder[i] && (plUiString8::IsEqualNoCase(sName, "Binaries") || plUiString8::IsEqualNoCase(sName, "Intermediate") ||
                                                                 plUiString8::IsEqualNoCase(sName, "node_modules") || plUiString8::IsEqualNoCase(sName, "bin") || plUiString8::IsEqualNoCase(sName, "obj"))))
                    continue;
                if (m_Files.size() >= kMaxFiles)
                    break;

                const std::uint32_t uiIndex = static_cast<std::uint32_t>(m_Files.size());
                FileNode& node = m_Files.emplace_back();
                node.m_sName = sName;
                node.m_bFolder = isFolder[i];
                plUiString path(sRelative);
                plUiPath::Append(path, sName);
                node.m_sPath = path;
                m_Files[uiParent].m_Children.push_back(uiIndex);
                if (node.m_bFolder)
                    queue.push_back(uiIndex);
            }
        }

        // Keep the top-level folders open, as the Qt tree did.
        for (std::uint32_t uiChild : m_Files[0].m_Children)
        {
            if (m_Files[uiChild].m_bFolder && m_Files[0].m_Children.size() < 12)
                m_FilesTree.SetExpanded(uiChild, true);
        }
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Detail

    void Workbench::DrawDetail(plUiContext& ref_ui, const plUiRect& rect)
    {
        const float fTop = Kit::BeginScroll(ref_ui, ref_ui.GetId("scroll.Detail"), rect, m_fDetailContent, m_vDetailScroll);
        const float x = rect.x + kPad;
        const float fWidth = rect.width - 2.0f * kPad - 10.0f;
        float y = fTop + 22.0f;

        if (m_sSelectedKind == "workspace")
        {
            if (const WorkspaceInfo* pWorkspace = m_Model.FindWorkspace(m_sSelectedName))
                y += DrawWorkspaceDetail(ref_ui, *pWorkspace, x, y, fWidth);
            else
                y += DrawOverview(ref_ui, x, y, fWidth);
        }
        else if (m_sSelectedKind == "target")
        {
            if (const TargetInfo* pTarget = m_Model.FindTarget(m_sSelectedName))
                y += DrawTargetDetail(ref_ui, *pTarget, x, y, fWidth);
            else
                y += DrawOverview(ref_ui, x, y, fWidth);
        }
        else if (m_sSelectedKind == "module")
        {
            if (const ModuleInfo* pModule = m_Model.FindModule(m_sSelectedName))
                y += DrawModuleDetail(ref_ui, *pModule, x, y, fWidth);
            else
                y += DrawOverview(ref_ui, x, y, fWidth);
        }
        else if (m_sSelectedKind == "file")
        {
            y += DrawFileDetail(ref_ui, x, y, fWidth);
        }
        else
        {
            y += DrawOverview(ref_ui, x, y, fWidth);
        }

        m_fDetailContent = y - fTop + 30.0f;
        Kit::EndScroll(ref_ui);
    }

    float Workbench::DrawTitle(plUiContext& ref_ui, float x, float y, float fWidth, plUiStringView sKind, plUiStringView sName)
    {
        const Palette& p = m_Palette;
        ref_ui.Label(plUiFontSlot::Body, plUiRect(x, y, fWidth, 18.0f), sKind, 13.0f, p.m_InkMuted);
        ref_ui.Label(plUiFontSlot::SemiBold, plUiRect(x, y + 18.0f, fWidth, 36.0f), Kit::Elide(ref_ui, plUiFontSlot::SemiBold, sName, 26.0f, fWidth), 26.0f, p.m_Ink);
        return 62.0f;
    }

    float Workbench::DrawChips(plUiContext& ref_ui, plUiStringView sId, float x, float y, float fWidth, const plUiArray<plUiString>& items, plUiStringView sKind,
        plUiStringView sEmpty)
    {
        const Palette& p = m_Palette;
        if (items.empty())
        {
            ref_ui.Label(plUiFontSlot::Body, plUiRect(x, y, fWidth, 20.0f), sEmpty, 13.0f, p.m_InkMuted);
            return 30.0f;
        }

        std::int32_t iClicked = -1;
        plUiStringView sIcon = sKind == "target" ? Icons::kTarget : sKind == "module" ? Icons::kModule : plUiIcons::kFolder;
        const float fHeight = Kit::ChipRow(ref_ui, p, ref_ui.GetId(sId), x, y, fWidth, items, sIcon, iClicked);
        if (iClicked >= 0)
        {
            const plUiString sName(items[iClicked]);
            const bool bKnown = sKind == "target" ? m_Model.FindTarget(sName) != nullptr : sKind == "module" ? m_Model.FindModule(sName) != nullptr : true;
            if (bKnown)
                SelectRule(sKind, sName);
            else
                Toast(plUiString8::Concat("No rule in this project defines ", sName, "."), ToastKind::Warning);
        }

        return fHeight + 18.0f;
    }

    float Workbench::DrawOverview(plUiContext& ref_ui, float x, float y, float fWidth)
    {
        const Palette& p = m_Palette;
        const float fTop = y;
        y += DrawTitle(ref_ui, x, y, fWidth, "Project", m_sProjectPath.empty() ? plUiStringView("No project") : m_Model.m_sName.empty() ? Text::FileName(m_sProjectPath) : plUiStringView(m_Model.m_sName));
        y += 6.0f;

        if (!m_sModelError.empty())
        {
            y += Note(ref_ui, p, x, y, fWidth, m_sModelError, true) + 12.0f;
            if (ref_ui.Button(ref_ui.GetId("overview.reread"), plUiRect(x, y, 180.0f, 32.0f), "Read the rules again", {.m_sIconPath = Icons::kRefresh}))
                RefreshProject();
            return y + 44.0f - fTop;
        }

        if (m_bModelLoaded && m_Model.m_Targets.empty() && m_Model.m_Modules.empty())
        {
            y += Note(ref_ui, p, x, y, fWidth, "This folder has no PlasmaBuild rules yet. Start with a module, then add a target that builds it.", false) + 12.0f;
            if (ref_ui.Button(ref_ui.GetId("overview.newmodule"), plUiRect(x, y, 150.0f, 32.0f), "New module", {.m_Style = plUiButtonStyle::Primary, .m_sIconPath = plUiIcons::kPlus}))
                OpenSheet(Sheet::NewModule);
            return y + 44.0f - fTop;
        }

        y += Paragraph(ref_ui, x, y, fWidth, "Pick a workspace, target or module on the left to see what it builds and what it depends on.", 14.5f, p.m_InkSoft) + 22.0f;

        if (!m_Model.m_Targets.empty())
        {
            plUiString title;
            title = plUiString8::Format("Targets  {}", m_Model.m_Targets.size());
            y += Section(ref_ui, p, x, y, title);
            y += DrawGraph(ref_ui, "overview", {}, x, y, fWidth) + 8.0f;
            y += Paragraph(ref_ui, x, y, fWidth, "Each target builds after the ones to its left. Dashed lines are run-time targets. Point at a target to trace its chain, and click it to open it.",
                     12.5f, p.m_InkMuted) + 22.0f;
        }

        if (!m_Model.m_Workspaces.empty())
        {
            plUiArray<plUiString> names;
            for (const WorkspaceInfo& workspace : m_Model.m_Workspaces)
                names.push_back(workspace.m_sName);
            y += Section(ref_ui, p, x, y, "Workspaces");
            y += DrawChips(ref_ui, "overview.workspaces", x, y, fWidth, names, "workspace", {});
        }

        if (!m_Model.m_UnusedModules.empty())
        {
            y += Section(ref_ui, p, x, y, "Modules no target builds");
            y += DrawChips(ref_ui, "overview.unused", x, y, fWidth, m_Model.m_UnusedModules, "module", {});
        }

        if (!m_Model.m_UnusedTargets.empty())
        {
            y += Section(ref_ui, p, x, y, "Targets no workspace builds");
            y += DrawChips(ref_ui, "overview.unusedtargets", x, y, fWidth, m_Model.m_UnusedTargets, "target", {});
        }

        return y - fTop;
    }

    float Workbench::DrawWorkspaceDetail(plUiContext& ref_ui, const WorkspaceInfo& workspace, float x, float y, float fWidth)
    {
        const Palette& p = m_Palette;
        const float fTop = y;
        y += DrawTitle(ref_ui, x, y, fWidth, "Workspace", workspace.m_sName);
        y += 8.0f;

        if (!workspace.m_sError.empty())
            y += Note(ref_ui, p, x, y, fWidth, workspace.m_sError, true) + 14.0f;

        if (ref_ui.Button(ref_ui.GetId("ws.ide"), plUiRect(x, y, 140.0f, 34.0f), "Open in IDE", {.m_Style = plUiButtonStyle::Primary, .m_sIconPath = Icons::kExternal}))
        {
            m_sGenerateKind = "workspace";
            m_sGenerateName = workspace.m_sName;
            OpenSheet(Sheet::OpenInIde);
        }

        if (Kit::QuietButton(ref_ui, p, ref_ui.GetId("ws.edit"), plUiRect(x + 150.0f, y, 140.0f, 34.0f), "Edit rule file", Icons::kCode))
            OpenInEditor(workspace.m_sRulePath);
        if (Kit::QuietButton(ref_ui, p, ref_ui.GetId("ws.files"), plUiRect(x + 300.0f, y, 140.0f, 34.0f), "Project files", Icons::kFolder))
        {
            m_sGenerateKind = "workspace";
            m_sGenerateName = workspace.m_sName;
            OpenSheet(Sheet::ProjectFiles);
        }

        y += 52.0f;

        plUiString builds;
        builds = plUiString8::Format("{}, {} of them shown in IDE projects", Format::Count(workspace.m_BuildTargets.size(), "target", "targets"), workspace.m_IdeTargets.size());
        const plUiString sRule(RelativeTo(m_sProjectPath, ProjectFile(workspace.m_sRulePath)));
        const plUiStringView facts[] = {"Rule file", sRule, "Builds", builds};
        y += FactGrid(ref_ui, p, x, y, fWidth, plUiSpan(facts)) + 12.0f;

        if (!workspace.m_BuildTargets.empty())
        {
            y += Section(ref_ui, p, x, y, "Dependency graph");
            y += DrawGraph(ref_ui, "workspace", workspace.m_sName, x, y, fWidth) + 8.0f;
            y += Paragraph(ref_ui, x, y, fWidth, "Each target builds after the ones to its left. Dashed lines are run-time targets. Point at a target to trace its chain, and click it to open it.",
                     12.5f, p.m_InkMuted) + 22.0f;
        }

        y += Section(ref_ui, p, x, y, "Shown in IDE projects");
        y += DrawChips(ref_ui, "ws.shown", x, y, fWidth, workspace.m_IdeTargets, "target", "This workspace holds no targets.");

        plUiArray<plUiString> also;
        for (const plUiString& sTarget : workspace.m_BuildTargets)
        {
            if (!ContainsNoCase(workspace.m_IdeTargets, sTarget))
                also.push_back(sTarget);
        }

        if (!also.empty())
        {
            plUiString title;
            title = plUiString8::Format("Also built, because the targets above depend on them  {}", also.size());
            y += Section(ref_ui, p, x, y, title);
            y += DrawChips(ref_ui, "ws.also", x, y, fWidth, also, "target", {});
        }

        return y - fTop;
    }

    float Workbench::DrawTargetDetail(plUiContext& ref_ui, const TargetInfo& target, float x, float y, float fWidth)
    {
        const Palette& p = m_Palette;
        const float fTop = y;
        plUiString kind;
        kind = plUiString8::Format("{} target", target.m_sType.empty() ? plUiStringView("Build") : plUiStringView(target.m_sType));
        y += DrawTitle(ref_ui, x, y, fWidth, kind, target.m_sName);
        y += 8.0f;

        plUiArray<const WorkspaceInfo*> workspaces;
        m_Model.WorkspacesBuilding(target.m_sName, workspaces);
        if (!target.m_sError.empty())
            y += Note(ref_ui, p, x, y, fWidth, target.m_sError, true) + 14.0f;
        else if (workspaces.empty() && !m_Model.m_Workspaces.empty())
            y += Note(ref_ui, p, x, y, fWidth,
                     "No workspace builds this target, so generated IDE projects leave it out. It can still be built from here. A workspace builds the targets it "
                     "lists, their run-time targets and every target those depend on.",
                     true) +
                 14.0f;

        if (ref_ui.Button(ref_ui.GetId("target.build"), plUiRect(x, y, 160.0f, 34.0f), "Build this target",
                {.m_Style = plUiButtonStyle::Primary, .m_sIconPath = Icons::kBolt, .m_bDisabled = IsBusy()}))
        {
            SetTarget(target.m_sName);
            StartOperation("Build");
        }

        if (Kit::QuietButton(ref_ui, p, ref_ui.GetId("target.edit"), plUiRect(x + 170.0f, y, 140.0f, 34.0f), "Edit rule file", Icons::kCode))
            OpenInEditor(target.m_sRulePath);
        y += 52.0f;

        plUiString lastBuild("Not built from the Workbench yet");
        for (const BuildRecord& record : m_History)
        {
            if (plUiString8::IsEqualNoCase(record.m_sTarget, target.m_sName))
            {
                const double fAgo = Platform::SecondsSince(record.m_sWhen);
                lastBuild = plUiString8::Format("{}, {}", record.m_sResult == "succeeded" ? "Succeeded" : record.m_sResult == "cancelled" ? "Cancelled" : "Failed",
                    fAgo >= 0.0 ? Format::Ago(fAgo, 0, 0) : plUiString(record.m_sWhen));
                break;
            }
        }

        plUiString platforms;
        for (const plUiString& sPlatform : target.m_SupportedPlatforms)
            platforms += plUiString8::Concat(platforms.empty() ? "" : ", ", sPlatform);
        if (platforms.empty())
            platforms = "Every platform";

        plUiString output(target.m_sOutputName.empty() ? plUiString(target.m_sName) : plUiString(target.m_sOutputName));
        if (!target.m_sOutputDirectory.empty())
            output = plUiString8::Format("{}/{}", RelativeTo(m_sProjectPath, ProjectFile(target.m_sOutputDirectory)), output);
        const plUiString sRule(RelativeTo(m_sProjectPath, ProjectFile(target.m_sRulePath)));
        auto onOff = [](bool b) { return b ? plUiStringView("On") : plUiStringView("Off"); };
        const plUiStringView facts[] = {
            "Type", target.m_sType, "Last build", lastBuild, "Platforms", platforms,
            "Output", output, "Starts in", target.m_sLaunchModule, "Precompiled headers", onOff(target.m_bUsePch),
            "Unity builds", onOff(target.m_bUseUnityBuild), "Incremental linking", onOff(target.m_bUseIncrementalLinking), "Link-time optimisation", onOff(target.m_bEnableLto),
            "Rule file", sRule,
        };
        y += FactGrid(ref_ui, p, x, y, fWidth, plUiSpan(facts)) + 12.0f;

        // Graph
        plUiArray<const TargetInfo*> dependents;
        m_Model.Dependents(target.m_sName, dependents);
        y += Section(ref_ui, p, x, y, "Dependency graph");
        y += DrawGraph(ref_ui, "target", target.m_sName, x, y, fWidth) + 8.0f;
        {
            plUiString caption;
            const std::uint32_t uiBefore = target.m_BuildOrder.empty() ? 0 : static_cast<std::uint32_t>(target.m_BuildOrder.size()) - 1;
            if (uiBefore > 0)
                caption = plUiString8::Format("Builds after the {} to its left. ", Format::Count(uiBefore, "target", "targets"));
            else
                caption = "Depends on no other target. ";
            if (dependents.empty())
                caption += "No target depends on it.";
            else
                plUiString8::AppendFormat(caption, "{} on it.", Format::Count(dependents.size(), "target depends", "targets depend"));
            y += Paragraph(ref_ui, x, y, fWidth, caption, 12.5f, p.m_InkMuted) + 22.0f;
        }

        y += Section(ref_ui, p, x, y, "Modules it lists");
        y += DrawChips(ref_ui, "target.modules", x, y, fWidth, target.m_Modules, "module", "This target lists no modules.");

        plUiArray<plUiString> inherited;
        for (const plUiString& sModule : target.m_CompiledModules)
        {
            if (!ContainsNoCase(target.m_Modules, sModule))
                inherited.push_back(sModule);
        }

        if (!inherited.empty())
        {
            plUiString title;
            title = plUiString8::Format("Also compiled into it, because the modules above depend on them  {}", inherited.size());
            y += Section(ref_ui, p, x, y, title);
            y += DrawChips(ref_ui, "target.inherited", x, y, fWidth, inherited, "module", {});
        }

        if (!target.m_ImportedModules.empty())
        {
            std::uint32_t uiCount = 0;
            for (const ImportedModules& imported : target.m_ImportedModules)
                uiCount += static_cast<std::uint32_t>(imported.m_Modules.size());
            plUiString title;
            title = plUiString8::Format("Linked from the targets it depends on  {}", uiCount);
            y += Section(ref_ui, p, x, y, title);
            for (const ImportedModules& imported : target.m_ImportedModules)
            {
                plUiString from;
                from = plUiString8::Format("From {}", imported.m_sTarget);
                ref_ui.Label(plUiFontSlot::Body, plUiRect(x, y, fWidth, 18.0f), from, 12.5f, p.m_InkMuted);
                y += 24.0f;
                y += DrawChips(ref_ui, plUiString8::Concat("target.imported.", imported.m_sTarget), x, y, fWidth, imported.m_Modules, "module", {});
            }
        }

        // Why each target dependency is there
        if (!target.m_Links.empty())
        {
            y += Section(ref_ui, p, x, y, "Targets it depends on");
            for (const TargetLink& link : target.m_Links)
            {
                plUiString why;
                if (!link.m_bResolved)
                    why = "No rule defines this target.";
                else if (link.m_sKind == "listed")
                    why = "Listed in its rule.";
                else if (link.m_sKind == "inferred")
                {
                    if (link.m_sDependentModule.empty())
                        why = "Found from module dependencies.";
                    else
                        why = plUiString8::Format("Found from module dependencies: {} uses {}, which {} builds.", link.m_sDependentModule, link.m_sModule, link.m_sTarget);
                }
                else if (link.m_sKind == "optional")
                    why = "Optional. Built first when it is available.";
                else if (link.m_sKind == "runtime")
                    why = "Needed at run time, so it is built with it.";
                else
                    why = plUiString8::Format("{} dependency.", link.m_sKind);

                const plUiRect r(x - 8.0f, y - 4.0f, fWidth + 16.0f, 44.0f);
                bool bHovered = false;
                if (link.m_bResolved && ref_ui.ButtonBehavior(ref_ui.GetId(plUiString8::Concat("link.", link.m_sTarget)), r, &bHovered))
                    SelectRule("target", link.m_sTarget);
                if (bHovered)
                    ref_ui.GetBuilder().AddRect(r, p.m_Hover, 5.0f);
                Kit::Icon(ref_ui, link.m_bResolved ? Icons::kTarget : Icons::kWarning, plUiRect(x, y + 3.0f, 13.0f, 13.0f), link.m_bResolved ? p.m_InkSoft : p.m_Warn);
                ref_ui.Label(plUiFontSlot::SemiBold, plUiRect(x + 20.0f, y, fWidth - 20.0f, 18.0f), link.m_sTarget, 13.5f, p.m_Ink);
                ref_ui.Label(plUiFontSlot::Body, plUiRect(x + 20.0f, y + 19.0f, fWidth - 20.0f, 18.0f), Kit::Elide(ref_ui, plUiFontSlot::Body, why, 12.5f, fWidth - 20.0f), 12.5f,
                    p.m_InkMuted);
                y += 46.0f;
            }

            y += 12.0f;
        }

        y += Section(ref_ui, p, x, y, "In these workspaces");
        if (workspaces.empty())
        {
            ref_ui.Label(plUiFontSlot::Body, plUiRect(x, y, fWidth, 20.0f), "No workspace builds it.", 13.0f, p.m_InkMuted);
            y += 30.0f;
        }

        for (const WorkspaceInfo* pWorkspace : workspaces)
        {
            plUiString why;
            if (ContainsNoCase(pWorkspace->m_IdeTargets, target.m_sName))
            {
                why = "Listed in the workspace, so IDE projects show it.";
            }
            else
            {
                plUiArray<plUiString> needers;
                for (const plUiString& sOther : pWorkspace->m_BuildTargets)
                {
                    const TargetInfo* pOther = m_Model.FindTarget(sOther);
                    if (pOther != nullptr && !plUiString8::IsEqualNoCase(pOther->m_sName, target.m_sName) && ContainsNoCase(pOther->m_BuildOrder, target.m_sName))
                        needers.push_back(pOther->m_sName);
                }

                plUiString names;
                for (std::uint32_t i = 0; i < needers.size() && i < 3; ++i)
                    names += plUiString8::Concat(i == 0 ? "" : ", ", needers[i]);
                if (needers.size() > 3)
                    why = plUiString8::Format("Built because {} and {} more depend on it.", names, needers.size() - 3);
                else if (!needers.empty())
                    why = plUiString8::Format("Built because {} {} on it.", names, needers.size() == 1 ? "depends" : "depend");
                else
                    why = "Built with the workspace.";
            }

            const plUiRect r(x - 8.0f, y - 4.0f, fWidth + 16.0f, 44.0f);
            bool bHovered = false;
            if (ref_ui.ButtonBehavior(ref_ui.GetId(plUiString8::Concat("inws.", pWorkspace->m_sName)), r, &bHovered))
                SelectRule("workspace", pWorkspace->m_sName);
            if (bHovered)
                ref_ui.GetBuilder().AddRect(r, p.m_Hover, 5.0f);
            Kit::Icon(ref_ui, plUiIcons::kFolder, plUiRect(x, y + 3.0f, 13.0f, 13.0f), p.m_InkSoft);
            ref_ui.Label(plUiFontSlot::SemiBold, plUiRect(x + 20.0f, y, fWidth - 20.0f, 18.0f), pWorkspace->m_sName, 13.5f, p.m_Ink);
            ref_ui.Label(plUiFontSlot::Body, plUiRect(x + 20.0f, y + 19.0f, fWidth - 20.0f, 18.0f), why, 12.5f, p.m_InkMuted);
            y += 46.0f;
        }

        return y - fTop;
    }

    float Workbench::DrawModuleDetail(plUiContext& ref_ui, const ModuleInfo& module, float x, float y, float fWidth)
    {
        const Palette& p = m_Palette;
        const float fTop = y;
        plUiString kind;
        kind = plUiString8::Format("{} module", module.m_sType.empty() ? plUiStringView("Build") : plUiStringView(module.m_sType));
        y += DrawTitle(ref_ui, x, y, fWidth, kind, module.m_sName);
        y += 8.0f;

        if (ContainsNoCase(m_Model.m_UnusedModules, module.m_sName))
            y += Note(ref_ui, p, x, y, fWidth, "No target builds this module, so it is never compiled. Add it to a target's module list, or to another module's dependencies.", true) +
                 14.0f;
        else if (!module.m_bEnabled)
        {
            plUiString text("This module is switched off in its rule, so builds leave it out.");
            if (!module.m_sDisabledReason.empty())
                plUiString8::AppendFormat(text, " {}", module.m_sDisabledReason);
            y += Note(ref_ui, p, x, y, fWidth, text, true) + 14.0f;
        }

        if (ref_ui.Button(ref_ui.GetId("module.edit"), plUiRect(x, y, 140.0f, 34.0f), "Edit rule file", {.m_sIconPath = Icons::kExternal}))
            OpenInEditor(module.m_sRulePath);
        if (!module.m_sSourceDirectory.empty() &&
            Kit::QuietButton(ref_ui, p, ref_ui.GetId("module.folder"), plUiRect(x + 150.0f, y, 130.0f, 34.0f), "Show folder", plUiIcons::kFolder))
            ShowFolder(ProjectFile(module.m_sSourceDirectory));
        y += 52.0f;

        const plUiString sRule(RelativeTo(m_sProjectPath, ProjectFile(module.m_sRulePath)));
        const plUiString sSource(module.m_sSourceDirectory.empty() ? plUiString() : RelativeTo(m_sProjectPath, ProjectFile(module.m_sSourceDirectory)));
        const plUiStringView facts[] = {
            "C++ standard", module.m_sCppStandard, "Precompiled header", module.m_sPchUsage, "Language", module.m_sLanguage,
            "Type", module.m_sType, "Rule file", sRule, "Source folder", sSource,
        };
        y += FactGrid(ref_ui, p, x, y, fWidth, plUiSpan(facts)) + 12.0f;

        plUiArray<plUiString> dependsOn;
        for (const plUiArray<plUiString>* pList : {&module.m_PublicDependencies, &module.m_PrivateDependencies, &module.m_RuntimeDependencies})
        {
            for (const plUiString& sName : *pList)
            {
                if (!ContainsNoCase(dependsOn, sName))
                    dependsOn.push_back(sName);
            }
        }

        y += Section(ref_ui, p, x, y, "Depends on");
        y += DrawChips(ref_ui, "module.deps", x, y, fWidth, dependsOn, "module", "It depends on no other module.");

        if (!module.m_Dependents.empty())
        {
            y += Section(ref_ui, p, x, y, "Used by");
            y += DrawChips(ref_ui, "module.dependents", x, y, fWidth, module.m_Dependents, "module", {});
        }

        y += Section(ref_ui, p, x, y, "Compiled into");
        y += DrawChips(ref_ui, "module.into", x, y, fWidth, module.m_CompiledInto, "target", "No target compiles it.");

        plUiArray<plUiString> linkers;
        for (const plUiString& sTarget : module.m_UsedByTargets)
        {
            if (!ContainsNoCase(module.m_CompiledInto, sTarget))
                linkers.push_back(sTarget);
        }

        if (!linkers.empty())
        {
            plUiString title;
            title = plUiString8::Format("Other targets that use it  {}", linkers.size());
            y += Section(ref_ui, p, x, y, title);
            y += Paragraph(ref_ui, x, y, fWidth, "They link it from the targets above instead of compiling it themselves.", 12.5f, p.m_InkMuted) + 8.0f;
            y += DrawChips(ref_ui, "module.linkers", x, y, fWidth, linkers, "target", {});
        }

        y += Section(ref_ui, p, x, y, "Where it sits");
        y += DrawGraph(ref_ui, "module", module.m_sName, x, y, fWidth) + 8.0f;
        y += Paragraph(ref_ui, x, y, fWidth, "Build order runs left to right. Dashed lines are private and run-time dependencies, which modules that use this one do not inherit.",
                 12.5f, p.m_InkMuted) + 12.0f;
        return y - fTop;
    }

    float Workbench::DrawFileDetail(plUiContext& ref_ui, float x, float y, float fWidth)
    {
        const Palette& p = m_Palette;
        const float fTop = y;
        const plUiString sPath(ProjectFile(m_sSelectedName));
        y += DrawTitle(ref_ui, x, y, fWidth, "File", plUiPath::GetFileNameAndExtension(plUiStringView(m_sSelectedName)));
        y += 8.0f;

        if (ref_ui.Button(ref_ui.GetId("file.open"), plUiRect(x, y, 150.0f, 34.0f), "Open in editor", {.m_sIconPath = Icons::kExternal}))
            OpenInEditor(m_sSelectedName);
        if (Kit::QuietButton(ref_ui, p, ref_ui.GetId("file.folder"), plUiRect(x + 160.0f, y, 140.0f, 34.0f), "Show in folder", plUiIcons::kFolder))
            ShowFolder(sPath);
        y += 52.0f;

        std::error_code error;
        const std::filesystem::path path = plUiFile::ToPath(sPath);
        const std::uintmax_t uiFileSize = std::filesystem::file_size(path, error);
        const bool bExists = !error;
        const plUiString size(bExists ? Format::Bytes(uiFileSize) : plUiString("-"));
        plUiString modified("-");
        const std::filesystem::file_time_type modifiedAt = bExists ? std::filesystem::last_write_time(path, error) : std::filesystem::file_time_type();
        if (bExists && !error)
        {
            const double fAgo = std::chrono::duration<double>(std::filesystem::file_time_type::clock::now() - modifiedAt).count();
            modified = Format::Ago(plUiMath::Max(fAgo, 0.0), 0, 0);
        }

        // The module whose source folder holds the file, or whose rule it is.
        plUiString owner;
        std::uint32_t uiLongest = 0;
        for (const ModuleInfo& module : m_Model.m_Modules)
        {
            for (const plUiString* pFolder : {&module.m_sSourceDirectory, &module.m_sRulePath})
            {
                plUiString folder(ProjectFile(*pFolder));
                if (pFolder == &module.m_sRulePath)
                    folder = Text::FileDirectory(folder);
                plUiPath::MakeClean(folder);
                plUiString file(sPath);
                plUiPath::MakeClean(file);
                if (!folder.empty() && plUiString8::StartsWithNoCase(file, folder) && folder.size() > uiLongest)
                {
                    uiLongest = static_cast<std::uint32_t>(folder.size());
                    owner = module.m_sName;
                }
            }
        }

        const plUiString sRelative(RelativeTo(m_sProjectPath, sPath));
        const plUiStringView facts[] = {"Path", sRelative, "Size", size, "Changed", modified, "Module", owner};
        y += FactGrid(ref_ui, p, x, y, fWidth, plUiSpan(facts)) + 8.0f;

        if (!owner.empty())
        {
            if (Kit::QuietButton(ref_ui, p, ref_ui.GetId("file.module"), plUiRect(x - 10.0f, y, 220.0f, 30.0f), plUiString8::Concat("Open module ", owner), Icons::kModule))
                SelectRule("module", owner);
            y += 40.0f;
        }

        return y - fTop;
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Graph

    float Workbench::DrawGraph(plUiContext& ref_ui, plUiStringView sKind, plUiStringView sName, float x, float y, float fWidth)
    {
        const Palette& p = m_Palette;
        Graph graph;

        if (sKind == "overview")
        {
            for (const TargetInfo& target : m_Model.m_Targets)
                graph.Add(target.m_sName, "target");
            AddTargetEdges(m_Model, graph);
        }
        else if (sKind == "workspace")
        {
            if (const WorkspaceInfo* pWorkspace = m_Model.FindWorkspace(sName))
            {
                for (const plUiString& sTarget : pWorkspace->m_BuildTargets)
                    graph.Add(sTarget, "target", !ContainsNoCase(pWorkspace->m_IdeTargets, sTarget));
            }

            AddTargetEdges(m_Model, graph);
        }
        else if (sKind == "target")
        {
            if (const TargetInfo* pTarget = m_Model.FindTarget(sName))
            {
                for (const plUiString& sTarget : pTarget->m_BuildOrder)
                    graph.Add(sTarget, "target");
                graph.m_Nodes[graph.Add(pTarget->m_sName, "target")].m_bFocus = true;
                plUiArray<const TargetInfo*> dependents;
                m_Model.Dependents(pTarget->m_sName, dependents);
                for (const TargetInfo* pDependent : dependents)
                    graph.Add(pDependent->m_sName, "target", true);
            }

            AddTargetEdges(m_Model, graph);
        }
        else if (const ModuleInfo* pModule = m_Model.FindModule(sName))
        {
            // The module's neighbourhood: what it depends on (and their dependencies, faded) and what uses it.
            const std::uint32_t uiSelf = graph.Add(pModule->m_sName, "module");
            graph.m_Nodes[uiSelf].m_bFocus = true;
            auto addDependencies = [&](const ModuleInfo& module, std::uint32_t uiNode, bool bDim)
            {
                for (const plUiString& sDep : module.m_PublicDependencies)
                    graph.Link(graph.Add(sDep, "module", bDim), uiNode, false);
                for (const plUiString& sDep : module.m_PrivateDependencies)
                    graph.Link(graph.Add(sDep, "module", bDim), uiNode, true);
                for (const plUiString& sDep : module.m_RuntimeDependencies)
                    graph.Link(graph.Add(sDep, "module", bDim), uiNode, true);
            };

            addDependencies(*pModule, uiSelf, false);
            const std::uint32_t uiDirect = static_cast<std::uint32_t>(graph.m_Nodes.size());
            for (std::uint32_t i = 1; i < uiDirect; ++i)
            {
                if (const ModuleInfo* pDep = m_Model.FindModule(graph.m_Nodes[i].m_sName))
                    addDependencies(*pDep, i, true);
            }

            for (const plUiString& sDependent : pModule->m_Dependents)
            {
                const ModuleInfo* pDependent = m_Model.FindModule(sDependent);
                const bool bPrivate = pDependent != nullptr && !ContainsNoCase(pDependent->m_PublicDependencies, pModule->m_sName);
                graph.Link(uiSelf, graph.Add(sDependent, "module"), bPrivate);
            }
        }

        if (graph.m_Nodes.empty())
        {
            return 0.0f;
        }

        graph.Reduce();
        graph.Layout();

        constexpr float kNodeHeight = 34.0f;
        constexpr float kRowPitch = 48.0f;
        constexpr float kMargin = 22.0f;
        constexpr float kColumnGap = 56.0f;
        constexpr float kScrollBar = 14.0f;

        // Nodes are as wide as their names (within limits). When the columns don't fit, the graph scrolls sideways
        // rather than squeezing the nodes over each other.
        float fLongest = 0.0f;
        for (const GraphNode& node : graph.m_Nodes)
            fLongest = plUiMath::Max(fLongest, ref_ui.MeasureTextWidth(plUiFontSlot::SemiBold, node.m_sName, 13.0f));
        const float fNodeWidth = plUiMath::Clamp(fLongest + 30.0f, 90.0f, 210.0f);
        const std::uint32_t uiLayers = plUiMath::Max(graph.m_uiLayers, 1u);
        const float fNeeded = 2.0f * kMargin + uiLayers * fNodeWidth + (uiLayers - 1) * kColumnGap;
        const bool bScroll = fNeeded > fWidth;
        const float fCanvasWidth = bScroll ? fNeeded : fWidth;

        // Stack each column: a node takes a row, a lane only a thin slot. Columns are centred against the tallest.
        constexpr float kLanePitch = 8.0f;
        plUiArray<float> rowY; // centre of each node's slot within its column
        rowY.resize(graph.m_Nodes.size());
        float fTallest = 0.0f;
        {
            plUiArray<plUiArray<std::uint32_t>> columns;
            columns.resize(plUiMath::Max(graph.m_uiLayers, 1u));
            for (std::uint32_t i = 0; i < graph.m_Nodes.size(); ++i)
                columns[graph.m_Nodes[i].m_uiLayer].push_back(i);

            plUiArray<float> columnHeight;
            columnHeight.resize(columns.size());
            for (std::uint32_t c = 0; c < columns.size(); ++c)
            {
                std::sort(columns[c].begin(), columns[c].end(), [&](std::uint32_t a, std::uint32_t b) { return graph.m_Nodes[a].m_fOrder < graph.m_Nodes[b].m_fOrder; });
                float fY = 0.0f;
                for (std::uint32_t uiNode : columns[c])
                {
                    const float fSlot = graph.m_Nodes[uiNode].m_bVirtual ? kLanePitch : kRowPitch;
                    rowY[uiNode] = fY + fSlot * 0.5f;
                    fY += fSlot;
                }

                columnHeight[c] = fY;
                fTallest = plUiMath::Max(fTallest, fY);
            }

            for (std::uint32_t c = 0; c < columns.size(); ++c)
            {
                for (std::uint32_t uiNode : columns[c])
                    rowY[uiNode] += (fTallest - columnHeight[c]) * 0.5f;
            }
        }

        const float fGraphHeight = 2.0f * kMargin + fTallest - (kRowPitch - kNodeHeight);
        const float fSpan = graph.m_uiLayers <= 1 ? 0.0f : (fCanvasWidth - 2.0f * kMargin - fNodeWidth) / (graph.m_uiLayers - 1);
        const float fHeight = fGraphHeight + (bScroll ? kScrollBar : 0.0f);
        const plUiRect canvas(x, y, fWidth, fHeight);
        plUiDrawBuilder& builder = ref_ui.GetBuilder();
        builder.AddRect(canvas, p.m_Sunken, 8.0f);
        builder.AddRectOutline(canvas, p.m_Line, 1.0f, 8.0f);

        // A target's or module's graph opens with the selected node in view.
        if (m_bGraphScrollToFocus)
        {
            m_bGraphScrollToFocus = false;
            for (const GraphNode& node : graph.m_Nodes)
            {
                if (node.m_bFocus && bScroll)
                    m_vGraphScroll.x = plUiMath::Clamp(kMargin + node.m_uiLayer * fSpan + fNodeWidth * 0.5f - fWidth * 0.5f, 0.0f, fCanvasWidth - fWidth);
            }
        }

        float ox = x;
        float oy = y;
        if (bScroll)
        {
            const plUiVec2 vOrigin = ref_ui.BeginScrollArea2D(ref_ui.GetId(plUiString8::Concat("graph.scroll.", sKind)), canvas, plUiVec2(fCanvasWidth, fGraphHeight), m_vGraphScroll,
                {.m_bFrame = false});
            ox = vOrigin.x;
            oy = vOrigin.y;
        }
        else
        {
            m_vGraphScroll = {};
        }

        // Spread columns over the width when there are few of them.
        for (std::uint32_t i = 0; i < graph.m_Nodes.size(); ++i)
        {
            GraphNode& node = graph.m_Nodes[i];
            const float fx = graph.m_uiLayers <= 1 ? ox + (fCanvasWidth - fNodeWidth) * 0.5f : ox + kMargin + node.m_uiLayer * fSpan;
            node.m_Rect = plUiRect(fx, oy + kMargin - (kRowPitch - kNodeHeight) * 0.5f + rowY[i] - kNodeHeight * 0.5f, fNodeWidth, kNodeHeight);
        }

        // Hover traces the chain through the node.
        std::uint32_t uiHovered = plUiInvalidIndex;
        const plUiVec2 vMouse = ref_ui.GetInput().m_vMousePos;
        for (std::uint32_t i = 0; i < graph.m_Nodes.size(); ++i)
        {
            if (!graph.m_Nodes[i].m_bVirtual && graph.m_Nodes[i].m_Rect.Contains(vMouse) && ref_ui.IsHot(graph.m_Nodes[i].m_Rect))
                uiHovered = i;
        }

        plUiArray<bool> chain;
        if (uiHovered != plUiInvalidIndex)
            graph.Chain(uiHovered, chain);
        auto inChain = [&](std::uint32_t i) { return uiHovered == plUiInvalidIndex || chain[i]; };

        // Each node's links leave and arrive at their own point along its side, ordered by where the other end is, so
        // they fan out instead of piling onto one pixel.
        plUiArray<float> exitY;
        plUiArray<float> entryY;
        exitY.resize(graph.m_Edges.size());
        entryY.resize(graph.m_Edges.size());
        {
            plUiArray<std::uint32_t> ports;
            for (std::uint32_t n = 0; n < graph.m_Nodes.size(); ++n)
            {
                for (int iSide = 0; iSide < 2; ++iSide)
                {
                    ports.clear();
                    for (std::uint32_t e = 0; e < graph.m_Edges.size(); ++e)
                    {
                        if ((iSide == 0 ? graph.m_Edges[e].m_uiFrom : graph.m_Edges[e].m_uiTo) == n)
                            ports.push_back(e);
                    }

                    auto otherY = [&](std::uint32_t e)
                    {
                        // The next point along the link: its first or last lane, or the node at its other end.
                        const GraphEdge& edge = graph.m_Edges[e];
                        if (!edge.m_Route.empty())
                            return graph.m_Nodes[iSide == 0 ? edge.m_Route[0] : edge.m_Route.back()].m_Rect.y;
                        return graph.m_Nodes[iSide == 0 ? edge.m_uiTo : edge.m_uiFrom].m_Rect.y;
                    };
                    std::sort(ports.begin(), ports.end(), [&](std::uint32_t a, std::uint32_t b) { return otherY(a) < otherY(b); });

                    const float fCentre = graph.m_Nodes[n].m_Rect.y + kNodeHeight * 0.5f;
                    const float fStep = ports.size() <= 1 ? 0.0f : plUiMath::Min(5.0f, (kNodeHeight - 12.0f) / (ports.size() - 1));
                    for (std::uint32_t k = 0; k < ports.size(); ++k)
                    {
                        const float fY = fCentre + (k - (ports.size() - 1) * 0.5f) * fStep;
                        (iSide == 0 ? exitY : entryY)[ports[k]] = fY;
                    }
                }
            }
        }

        // The other links first, then the traced chain on top of them.
        for (int iPass = 0; iPass < 2; ++iPass)
        {
            for (std::uint32_t e = 0; e < graph.m_Edges.size(); ++e)
            {
                const GraphEdge& edge = graph.m_Edges[e];
                const GraphNode& from = graph.m_Nodes[edge.m_uiFrom];
                const GraphNode& to = graph.m_Nodes[edge.m_uiTo];
                const bool bLit = uiHovered != plUiInvalidIndex && chain[edge.m_uiFrom] && chain[edge.m_uiTo];
                if (bLit != (iPass == 1))
                    continue;

                const bool bFaded = (uiHovered != plUiInvalidIndex && !bLit) || from.m_bDim;
                const plUiColor8 color = bLit ? Kit::WithAlpha(p.m_Ember, 220) : bFaded ? Kit::WithAlpha(p.m_LineStrong, uiHovered != plUiInvalidIndex ? 45 : 110) : p.m_LineStrong;
                const float fLine = bLit ? 1.75f : 1.25f;
                if (!edge.m_Route.empty())
                {
                    // Through its lanes: a curve into each one, straight across it, and a curve into the next.
                    plUiVec2 a(from.m_Rect.Right(), exitY[e]);
                    for (std::uint32_t uiLane : edge.m_Route)
                    {
                        const plUiRect& lane = graph.m_Nodes[uiLane].m_Rect;
                        const float fY = lane.y + kNodeHeight * 0.5f;
                        Kit::Curve(ref_ui, a, plUiVec2(lane.x, fY), color, fLine, edge.m_bDashed);
                        Kit::Curve(ref_ui, plUiVec2(lane.x, fY), plUiVec2(lane.Right(), fY), color, fLine, edge.m_bDashed);
                        a = plUiVec2(lane.Right(), fY);
                    }

                    Kit::Curve(ref_ui, a, plUiVec2(to.m_Rect.x, entryY[e]), color, fLine, edge.m_bDashed);
                    continue;
                }

                plUiVec2 a(from.m_Rect.Right(), exitY[e]);
                plUiVec2 b(to.m_Rect.x, entryY[e]);
                if (to.m_uiLayer <= from.m_uiLayer)
                {
                    a.x = from.m_Rect.x + fNodeWidth * 0.5f;
                    b.x = to.m_Rect.x + fNodeWidth * 0.5f;
                }

                Kit::Curve(ref_ui, a, b, color, fLine, edge.m_bDashed);
            }
        }

        for (std::uint32_t i = 0; i < graph.m_Nodes.size(); ++i)
        {
            const GraphNode& node = graph.m_Nodes[i];
            if (node.m_bVirtual)
                continue;

            bool bHovered = false;
            const plUiString id(plUiString8::Concat("graph.", sKind, ".", node.m_sName));
            const bool bKnown = node.m_sKind == "target" ? m_Model.FindTarget(node.m_sName) != nullptr : m_Model.FindModule(node.m_sName) != nullptr;
            if (ref_ui.ButtonBehavior(ref_ui.GetId(id), node.m_Rect, &bHovered) && bKnown && !node.m_bFocus)
                SelectRule(node.m_sKind, node.m_sName);
            if (!bKnown)
                ref_ui.SetTooltip("No rule in this project defines it, so it comes from outside, such as a third-party library.");
            else if (bHovered)
                ref_ui.SetCursor(plUiCursor::Hand);

            const bool bFaded = (node.m_bDim && uiHovered == plUiInvalidIndex) || !inChain(i) || !bKnown;
            const plUiColor8 fill = node.m_bFocus ? Kit::WithAlpha(p.m_Ember, 34) : bFaded ? p.m_Panel : p.m_Raised;
            builder.AddRect(node.m_Rect, fill, 6.0f);
            builder.AddRectOutline(node.m_Rect, node.m_bFocus ? p.m_Ember : bHovered ? p.m_LineStrong : p.m_Line, node.m_bFocus ? 1.5f : 1.0f, 6.0f);
            if (!bKnown)
                builder.AddRectOutline(node.m_Rect, p.m_Line, 1.0f, 6.0f);
            ref_ui.Label(plUiFontSlot::SemiBold, plUiRect(node.m_Rect.x + 12.0f, node.m_Rect.y, node.m_Rect.width - 18.0f, kNodeHeight),
                Kit::Elide(ref_ui, plUiFontSlot::SemiBold, node.m_sName, 13.0f, node.m_Rect.width - 18.0f), 13.0f, bFaded ? p.m_InkMuted : p.m_Ink);
        }

        if (bScroll)
            ref_ui.EndScrollArea2D();

        return fHeight;
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Source pane

    void Workbench::DrawSourcePane(plUiContext& ref_ui, const plUiRect& rect)
    {
        const Palette& p = m_Palette;
        ref_ui.GetBuilder().AddRect(rect, p.m_Sunken);
        ref_ui.VLine(rect.x, rect.y, rect.height, p.m_Line);

        const plUiRect header(rect.x, rect.y, rect.width, 48.0f);
        ref_ui.GetBuilder().AddRect(header, p.m_Panel);
        ref_ui.HLine(header.x, header.Bottom(), header.width, p.m_Line);
        Kit::Icon(ref_ui, Icons::kCode, plUiRect(header.x + 14.0f, header.y + 17.0f, 14.0f, 14.0f), p.m_InkSoft);
        const plUiString sRelative(RelativeTo(m_sProjectPath, m_sSourcePath));
        ref_ui.Label(plUiFontSlot::Mono, plUiRect(header.x + 36.0f, header.y, header.width - 150.0f, header.height),
            Kit::Elide(ref_ui, plUiFontSlot::Mono, sRelative, 12.5f, header.width - 150.0f), 12.5f, p.m_Ink);
        ref_ui.SetTooltip(m_sSourcePath);
        if (ref_ui.Button(ref_ui.GetId("source.edit"), plUiRect(header.Right() - 104.0f, header.y + 10.0f, 60.0f, 28.0f), "Edit"))
            OpenInEditor(m_sSourcePath);
        if (ref_ui.IconButton(ref_ui.GetId("source.close"), plUiRect(header.Right() - 38.0f, header.y + 10.0f, 28.0f, 28.0f), {.m_sIconPath = plUiIcons::kClose}))
        {
            m_sSourcePath.clear();
            m_Source.Clear();
            return;
        }

        const plUiLogPalette code = MakeCodePalette(p, ref_ui.GetTheme());
        plUiLogViewOptions options;
        options.m_pPalette = &code;
        options.m_bLineNumbers = true;
        options.m_bFrame = false;
        options.m_bShowJumpButton = false;
        options.m_bTintProblemLines = false;
        options.m_bUnderlineLinks = false;
        options.m_fFontSize = 12.5f;
        options.m_fLineHeight = 19.5f;
        options.m_fPaddingTop = 12.0f;
        plUiLogView::Draw(ref_ui, ref_ui.GetId("source.view"), plUiRect(rect.x + 1.0f, header.Bottom() + 1.0f, rect.width - 1.0f, rect.height - header.height - 1.0f),
            m_Source, m_SourceView, options);
    }
}
