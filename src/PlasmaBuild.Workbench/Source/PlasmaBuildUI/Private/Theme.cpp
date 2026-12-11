// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#include "Theme.h"

namespace PlasmaBuild::Workbench
{
    namespace
    {
        plUiColor8 Hex(std::uint32_t uiRgb, std::uint8_t uiAlpha = 255)
        {
            return plUiColor8(static_cast<std::uint8_t>(uiRgb >> 16), static_cast<std::uint8_t>(uiRgb >> 8), static_cast<std::uint8_t>(uiRgb), uiAlpha);
        }
    }

    Palette MakePalette(bool bLight)
    {
        Palette p;
        p.m_bLight = bLight;
        p.m_Ember = Hex(0xff5a36);
        p.m_EmberHover = Hex(0xff7554);
        p.m_OnEmber = Hex(0x1c0903);

        if (bLight)
        {
            p.m_Chrome = Hex(0xededed);
            p.m_Background = Hex(0xf6f6f6);
            p.m_Panel = Hex(0xffffff);
            p.m_Raised = Hex(0xffffff);
            p.m_Sunken = Hex(0xf0f0f0);
            p.m_Hover = Hex(0xe6e6e6);
            p.m_Line = Hex(0xdedede);
            p.m_LineStrong = Hex(0xc2c2c2);
            p.m_Ink = Hex(0x161616);
            p.m_InkSoft = Hex(0x484848);
            p.m_InkMuted = Hex(0x6e6e6e);
            p.m_EmberText = Hex(0xc5371b);
            p.m_Ok = Hex(0x0f7d57);
            p.m_Warn = Hex(0x946200);
            p.m_Err = Hex(0xc4234f);
            p.m_Cache = Hex(0x5a45c8);
            p.m_Done = Hex(0xa6a6a6);
            p.m_Focus = Hex(0x161616);
        }
        else
        {
            p.m_Chrome = Hex(0x0d0d0d);
            p.m_Background = Hex(0x141414);
            p.m_Panel = Hex(0x191919);
            p.m_Raised = Hex(0x232323);
            p.m_Sunken = Hex(0x0b0b0b);
            p.m_Hover = Hex(0x2b2b2b);
            p.m_Line = Hex(0x272727);
            p.m_LineStrong = Hex(0x3c3c3c);
            p.m_Ink = Hex(0xededed);
            p.m_InkSoft = Hex(0xb5b5b5);
            p.m_InkMuted = Hex(0x868686);
            p.m_EmberText = Hex(0xff7d5e);
            p.m_Ok = Hex(0x3ccb8a);
            p.m_Warn = Hex(0xffb000);
            p.m_Err = Hex(0xff5c8a);
            p.m_Cache = Hex(0xa497ff);
            p.m_Done = Hex(0x6f6f6f);
            p.m_Focus = Hex(0xffffff);
        }

        return p;
    }

    plUiTheme MakeTheme(const Palette& p)
    {
        plUiTheme t = plUiTheme::Resolve(p.m_bLight);
        t.m_Field = p.m_Background;
        t.m_Surface = p.m_Panel;
        t.m_Raised = p.m_Raised;
        t.m_Line = p.m_Line;
        t.m_LineStrong = p.m_LineStrong;
        t.m_Text = p.m_Ink;
        t.m_TextDim = p.m_InkSoft;
        t.m_TextFaint = p.m_InkMuted;
        t.m_Accent = p.m_Ember;
        t.m_AccentInk = p.m_EmberText;
        t.m_OnAccent = p.m_OnEmber;
        t.m_FocusRing = p.m_Focus;
        t.m_Success = p.m_Ok;
        t.m_Warning = p.m_Warn;
        t.m_Error = p.m_Err;
        t.m_OnError = p.m_bLight ? plUiColor8(255, 255, 255, 255) : p.m_Chrome;
        t.m_RowHover = p.m_Hover;
        t.m_RowAlt = p.m_Panel;
        t.m_SelectionInactive = plUiTheme::Mix(p.m_Panel, p.m_Ember, 0.12f);
        return t;
    }

    plUiLogPalette MakeCodePalette(const Palette& p, const plUiTheme& theme)
    {
        plUiLogPalette code = plUiLogPalette::FromTheme(theme);
        code.m_Colors[(int)plUiLogColor::Blue] = p.m_bLight ? Hex(0x3a4fc4) : Hex(0x8fa6ff);    // keywords
        code.m_Colors[(int)plUiLogColor::Cyan] = p.m_bLight ? Hex(0x0e7c72) : Hex(0x5cc8b4);    // types
        code.m_Colors[(int)plUiLogColor::Success] = p.m_bLight ? Hex(0x9a4a12) : Hex(0xe0b27a); // strings
        code.m_Colors[(int)plUiLogColor::Warning] = p.m_bLight ? Hex(0x2f7a32) : Hex(0xb6d29a); // numbers
        code.m_Colors[(int)plUiLogColor::Muted] = p.m_InkMuted;                                 // comments
        code.m_Colors[(int)plUiLogColor::Accent] = p.m_EmberText;                               // preprocessor
        return code;
    }
}
