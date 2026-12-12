// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#pragma once

#include "Theme.h"

#include <UiWidgets/UiContext.h>
#include <UiWidgets/UiTable.h>

/// Small drawing helpers the screens share: the pieces PlasmaUI has no widget for (chips, token buttons, curves, facts).
namespace PlasmaBuild::Workbench::Kit
{
    inline plUiColor8 WithAlpha(const plUiColor8& color, std::uint8_t uiAlpha)
    {
        return plUiColor8(color.r, color.g, color.b, uiAlpha);
    }

    /// Mixes a towards b by fT.
    plUiColor8 Mix(const plUiColor8& a, const plUiColor8& b, float fT);

    void Icon(plUiContext& ref_ui, plUiStringView sPath, const plUiRect& rect, const plUiColor8& color);

    /// A pill with text, optionally clickable. Returns its width; out_pClicked is set when it was clicked.
    float Chip(plUiContext& ref_ui, const Palette& palette, plUiId id, float x, float y, plUiStringView sText, plUiStringView sIcon = {},
        bool* out_pClicked = nullptr, bool bStrong = false);
    float ChipWidth(plUiContext& ref_ui, plUiStringView sText, plUiStringView sIcon = {});

    /// Chips flowing left to right and wrapping inside fWidth. Returns the height used; out_iClicked is the clicked index.
    float ChipRow(plUiContext& ref_ui, const Palette& palette, plUiId id, float x, float y, float fWidth, plUiSpan<const plUiString> items,
        plUiStringView sIcon, std::int32_t& out_iClicked);

    /// "Build ExampleGame ▾" in the top bar: a word with an underline, which opens a menu. Returns the width used and
    /// sets out_bClicked.
    float Token(plUiContext& ref_ui, const Palette& palette, plUiId id, float x, const plUiRect& bar, plUiStringView sValue, bool& out_bClicked,
        bool bDisabled = false);

    /// A key hint such as "F7" in a small box.
    float KeyHint(plUiContext& ref_ui, float x, float yCentre, plUiStringView sKey, const plUiColor8& color);

    /// A small upper-case section title.
    void Caption(plUiContext& ref_ui, const Palette& palette, float x, float y, plUiStringView sText);

    /// A label above a value, as in the detail panes. Returns the height used.
    float Fact(plUiContext& ref_ui, const Palette& palette, float x, float y, float fWidth, plUiStringView sLabel, plUiStringView sValue);

    /// A horizontal meter: fill colours stacked left to right with their fractions.
    void Meter(plUiContext& ref_ui, const Palette& palette, const plUiRect& rect, plUiSpan<const float> fractions, plUiSpan<const plUiColor8> colors);

    /// A cubic Bezier from a to b with horizontal tangents (graph edges), flattened into a polyline. bDashed draws it
    /// in dashes.
    void Curve(plUiContext& ref_ui, const plUiVec2& a, const plUiVec2& b, const plUiColor8& color, float fWidth, bool bDashed = false);

    /// A cubic Bezier from a to b with the given control points. Dashes are spaced by length.
    void Bezier(plUiContext& ref_ui, const plUiVec2& a, const plUiVec2& c1, const plUiVec2& c2, const plUiVec2& b, const plUiColor8& color, float fWidth,
        bool bDashed = false);

    /// A vertical scroll area without a frame (BeginScrollArea always draws one). Returns the top of the content.
    inline float BeginScroll(plUiContext& ref_ui, plUiId id, const plUiRect& rect, float fContentHeight, plUiVec2& ref_vScroll)
    {
        ref_vScroll.x = 0.0f;
        return ref_ui.BeginScrollArea2D(id, rect, plUiVec2(rect.width - 14.0f, fContentHeight), ref_vScroll, {.m_bFrame = false}).y;
    }

    inline void EndScroll(plUiContext& ref_ui) { ref_ui.EndScrollArea2D(); }

    /// A flat button in the mockup's quiet look: text (and icon) that highlights on hover.
    bool QuietButton(plUiContext& ref_ui, const Palette& palette, plUiId id, const plUiRect& rect, plUiStringView sLabel, plUiStringView sIcon = {},
        bool bDisabled = false);

    /// The options the Workbench's tables and trees start from: cell text at 12.5 px rather than the theme's body size.
    inline plUiTableOptions TableOptions()
    {
        plUiTableOptions options;
        options.m_fFontSize = 12.5f;
        return options;
    }

    /// Text cut with an ellipsis to fit fWidth.
    plUiString Elide(plUiContext& ref_ui, plUiFontSlot slot, plUiStringView sText, float fSize, float fWidth);
}
