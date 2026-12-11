// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#include "Kit.h"

#include "Icons.h"

namespace PlasmaBuild::Workbench::Kit
{
    plUiColor8 Mix(const plUiColor8& a, const plUiColor8& b, float fT)
    {
        auto lerp = [fT](std::uint8_t x, std::uint8_t y)
        { return static_cast<std::uint8_t>(plUiMath::Clamp(x + (y - x) * fT + 0.5f, 0.0f, 255.0f)); };
        return plUiColor8(lerp(a.r, b.r), lerp(a.g, b.g), lerp(a.b, b.b), lerp(a.a, b.a));
    }

    void Icon(plUiContext& ref_ui, const char* szPath, const plUiRect& rect, const plUiColor8& color)
    {
        if (szPath != nullptr)
        {
            // Whole-pixel placement keeps small icons crisp; a fractional offset smears their strokes over two pixels.
            const plUiRect snapped(plUiMath::Round(rect.x), plUiMath::Round(rect.y), plUiMath::Round(rect.width), plUiMath::Round(rect.height));
            ref_ui.GetBuilder().AddPath(szPath, snapped, color, plUiPathFillRule::EvenOdd);
        }
    }

    float ChipWidth(plUiContext& ref_ui, plUiStringView sText, const char* szIcon)
    {
        return ref_ui.MeasureTextWidth(plUiFontSlot::SemiBold, sText, 12.0f) + 20.0f + (szIcon != nullptr ? 18.0f : 0.0f);
    }

    float Chip(plUiContext& ref_ui, const Palette& palette, plUiId id, float x, float y, plUiStringView sText, const char* szIcon, bool* out_pClicked, bool bStrong)
    {
        const float fWidth = ChipWidth(ref_ui, sText, szIcon);
        const plUiRect rect(x, y, fWidth, 24.0f);
        bool bHovered = false;
        bool bClicked = false;
        if (out_pClicked != nullptr)
        {
            bClicked = ref_ui.ButtonBehavior(id, rect, &bHovered);
            if (bHovered)
            {
                ref_ui.SetCursor(plUiCursor::Hand);
            }

            *out_pClicked = bClicked;
        }

        plUiDrawBuilder& builder = ref_ui.GetBuilder();
        builder.AddRect(rect, bHovered ? palette.m_Hover : palette.m_Raised, 4.0f);
        if (bStrong)
        {
            builder.AddRectOutline(rect, palette.m_Ember, 1.0f, 4.0f);
        }

        float fTextX = x + 10.0f;
        if (szIcon != nullptr)
        {
            Icon(ref_ui, szIcon, plUiRect(fTextX, y + 6.0f, 12.0f, 12.0f), palette.m_InkSoft);
            fTextX += 18.0f;
        }

        ref_ui.Label(plUiFontSlot::SemiBold, plUiRect(fTextX, y, fWidth, 24.0f), sText, 12.0f, palette.m_Ink);
        return fWidth;
    }

    float ChipRow(plUiContext& ref_ui, const Palette& palette, plUiId id, float x, float y, float fWidth, plUiSpan<const plUiString> items,
        const char* szIcon, std::int32_t& out_iClicked)
    {
        out_iClicked = -1;
        if (items.empty())
        {
            ref_ui.Label(plUiFontSlot::Body, plUiRect(x, y, fWidth, 24.0f), "None", 12.5f, palette.m_InkMuted);
            return 24.0f;
        }

        float fX = x;
        float fY = y;
        for (std::uint32_t i = 0; i < items.size(); ++i)
        {
            const float fChip = ChipWidth(ref_ui, items[i], szIcon);
            if (fX > x && fX + fChip > x + fWidth)
            {
                fX = x;
                fY += 30.0f;
            }

            bool bClicked = false;
            fX += Chip(ref_ui, palette, plUiContext::MakeSubId(id, items[i]), fX, fY, items[i], szIcon, &bClicked) + 6.0f;
            if (bClicked)
            {
                out_iClicked = static_cast<std::int32_t>(i);
            }
        }

        return fY - y + 24.0f;
    }

    float Token(plUiContext& ref_ui, const Palette& palette, plUiId id, float x, const plUiRect& bar, plUiStringView sValue, bool& out_bClicked, bool bDisabled)
    {
        const float fTextWidth = ref_ui.MeasureTextWidth(plUiFontSlot::SemiBold, sValue, 14.0f);
        const float fWidth = fTextWidth + 18.0f;
        const plUiRect rect(x, bar.y + 10.0f, fWidth, bar.height - 20.0f);
        bool bHovered = false;
        out_bClicked = !bDisabled && ref_ui.ButtonBehavior(id, rect, &bHovered);
        if (bHovered && !bDisabled)
        {
            ref_ui.SetCursor(plUiCursor::Hand);
        }

        const plUiColor8 ink = bDisabled ? palette.m_InkMuted : palette.m_Ink;
        ref_ui.Label(plUiFontSlot::SemiBold, plUiRect(x, bar.y, fTextWidth + 4.0f, bar.height), sValue, 14.0f, ink);
        Icon(ref_ui, Icons::kChevronDown, plUiRect(x + fTextWidth + 5.0f, bar.y + bar.height * 0.5f - 3.0f, 8.0f, 8.0f), palette.m_InkMuted);
        ref_ui.HLine(x, rect.Bottom() - 1.0f, fWidth, bHovered ? palette.m_Ember : palette.m_LineStrong);
        return fWidth;
    }

    float KeyHint(plUiContext& ref_ui, float x, float yCentre, plUiStringView sKey, const plUiColor8& color)
    {
        const float fWidth = ref_ui.MeasureTextWidth(plUiFontSlot::Mono, sKey, 10.5f) + 10.0f;
        const plUiRect rect(x, yCentre - 9.0f, fWidth, 18.0f);
        ref_ui.GetBuilder().AddRectOutline(rect, WithAlpha(color, 120), 1.0f, 3.0f);
        ref_ui.Label(plUiFontSlot::Mono, rect, sKey, 10.5f, color, plUiTextHAlign::Center);
        return fWidth;
    }

    void Caption(plUiContext& ref_ui, const Palette& palette, float x, float y, plUiStringView sText)
    {
        ref_ui.Label(plUiFontSlot::SemiBold, plUiRect(x, y, 600.0f, 20.0f), sText, 13.0f, palette.m_Ink);
    }

    float Fact(plUiContext& ref_ui, const Palette& palette, float x, float y, float fWidth, plUiStringView sLabel, plUiStringView sValue)
    {
        ref_ui.Label(plUiFontSlot::Body, plUiRect(x, y, fWidth, 18.0f), sLabel, 12.0f, palette.m_InkMuted);
        ref_ui.Label(plUiFontSlot::SemiBold, plUiRect(x, y + 18.0f, fWidth, 20.0f), Elide(ref_ui, plUiFontSlot::SemiBold, sValue, 13.0f, fWidth), 13.0f,
            palette.m_Ink);
        return 48.0f;
    }

    void Meter(plUiContext& ref_ui, const Palette& palette, const plUiRect& rect, plUiSpan<const float> fractions, plUiSpan<const plUiColor8> colors)
    {
        plUiDrawBuilder& builder = ref_ui.GetBuilder();
        builder.AddRect(rect, palette.m_Raised, rect.height * 0.5f);
        float fX = rect.x;
        for (std::uint32_t i = 0; i < fractions.size() && i < colors.size(); ++i)
        {
            const float fWidth = rect.width * plUiMath::Clamp(fractions[i], 0.0f, 1.0f);
            if (fWidth >= 0.5f)
            {
                builder.AddRect(plUiRect(fX, rect.y, plUiMath::Min(fWidth, rect.Right() - fX), rect.height), colors[i], 0.0f);
                fX += fWidth;
            }
        }
    }

    void Curve(plUiContext& ref_ui, const plUiVec2& a, const plUiVec2& b, const plUiColor8& color, float fWidth, bool bDashed)
    {
        const float fBend = plUiMath::Max(24.0f, (b.x - a.x) * 0.5f);
        Bezier(ref_ui, a, plUiVec2(a.x + fBend, a.y), plUiVec2(b.x - fBend, b.y), b, color, fWidth, bDashed);
    }

    void Bezier(plUiContext& ref_ui, const plUiVec2& a, const plUiVec2& c1, const plUiVec2& c2, const plUiVec2& b, const plUiColor8& color, float fWidth, bool bDashed)
    {
        // About one segment every 4 px of the control polygon, so long curves stay round and short ones stay cheap.
        const float fLength = (c1 - a).GetLength() + (c2 - c1).GetLength() + (b - c2).GetLength();
        const std::uint32_t uiSegments = plUiMath::Clamp(static_cast<std::uint32_t>(fLength / 4.0f), 6u, 128u);
        plUiSmallArray<plUiVec2, 129> points;
        points.resize(uiSegments + 1);
        for (std::uint32_t i = 0; i <= uiSegments; ++i)
        {
            const float t = static_cast<float>(i) / uiSegments;
            const float u = 1.0f - t;
            points[i] = a * (u * u * u) + c1 * (3.0f * u * u * t) + c2 * (3.0f * u * t * t) + b * (t * t * t);
        }

        // Without a feather the draw builder emits hard-edged quads with no joins: lines alias, and curves show cracks
        // where their segments meet. A 1 px feather antialiases them and miters the joins.
        plUiDrawBuilder& builder = ref_ui.GetBuilder();
        const float fFeather = builder.GetGeometryFeather();
        builder.SetGeometryFeather(1.0f);
        struct RestoreFeather
        {
            plUiDrawBuilder& m_Builder;
            float m_fFeather;
            ~RestoreFeather() { m_Builder.SetGeometryFeather(m_fFeather); }
        } restore{builder, fFeather};

        if (!bDashed)
        {
            builder.AddPolyline(plUiSpan<const plUiVec2>(points.data(), points.size()), color, fWidth);
            return;
        }

        // Walk the flattened curve and emit 6 px dashes with 5 px gaps.
        constexpr float kDash = 6.0f;
        constexpr float kGap = 5.0f;
        plUiSmallArray<plUiVec2, 16> dash;
        bool bOn = true;
        float fLeft = kDash;
        dash.push_back(points[0]);
        for (std::uint32_t i = 0; i < uiSegments; ++i)
        {
            plUiVec2 from = points[i];
            const plUiVec2 to = points[i + 1];
            float fSegment = (to - from).GetLength();
            while (fSegment > fLeft)
            {
                const plUiVec2 split = from + (to - from) * (fLeft / fSegment);
                if (bOn)
                {
                    dash.push_back(split);
                    builder.AddPolyline(plUiSpan<const plUiVec2>(dash.data(), dash.size()), color, fWidth);
                }

                dash.clear();
                dash.push_back(split);
                fSegment -= fLeft;
                from = split;
                bOn = !bOn;
                fLeft = bOn ? kDash : kGap;
            }

            fLeft -= fSegment;
            if (bOn)
                dash.push_back(to);
        }

        if (bOn && dash.size() > 1)
            builder.AddPolyline(plUiSpan<const plUiVec2>(dash.data(), dash.size()), color, fWidth);
    }

    bool QuietButton(plUiContext& ref_ui, const Palette& palette, plUiId id, const plUiRect& rect, plUiStringView sLabel, const char* szIcon, bool bDisabled)
    {
        bool bHovered = false;
        const bool bClicked = !bDisabled && ref_ui.ButtonBehavior(id, rect, &bHovered);
        if (bHovered && !bDisabled)
        {
            ref_ui.GetBuilder().AddRect(rect, palette.m_Hover, 5.0f);
            ref_ui.SetCursor(plUiCursor::Hand);
        }

        const plUiColor8 ink = bDisabled ? palette.m_InkMuted : palette.m_InkSoft;
        float fX = rect.x + 10.0f;
        if (szIcon != nullptr)
        {
            Icon(ref_ui, szIcon, plUiRect(fX, rect.y + rect.height * 0.5f - 7.0f, 14.0f, 14.0f), ink);
            fX += 20.0f;
        }

        ref_ui.Label(plUiFontSlot::SemiBold, plUiRect(fX, rect.y, rect.Right() - fX, rect.height), sLabel, 13.0f, ink);
        return bClicked;
    }

    plUiString Elide(plUiContext& ref_ui, plUiFontSlot slot, plUiStringView sText, float fSize, float fWidth)
    {
        if (ref_ui.MeasureTextWidth(slot, sText, fSize) <= fWidth)
        {
            return plUiString(sText);
        }

        plUiString text(sText);
        while (!text.empty())
        {
            plUiUtf8::PopBack(text);
            plUiString candidate(plUiString8::Concat(text, "..."));
            if (ref_ui.MeasureTextWidth(slot, candidate, fSize) <= fWidth)
            {
                return candidate;
            }
        }

        return "...";
    }
}
