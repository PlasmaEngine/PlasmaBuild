// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#pragma once

#include <UiWidgets/UiLogView.h>
#include <UiWidgets/UiTheme.h>

namespace PlasmaBuild::Workbench
{
    /// The Workbench's colours: neutral grey surfaces with the Ember accent. The widget theme (plUiTheme) is derived
    /// from it; views use the extra tokens (cache, done, chrome) for build states and the app frame.
    struct Palette
    {
        bool m_bLight = false;

        plUiColor8 m_Chrome;     ///< top bar, rail and status bar
        plUiColor8 m_Background; ///< behind the panels
        plUiColor8 m_Panel;
        plUiColor8 m_Raised;     ///< controls and floating panels
        plUiColor8 m_Sunken;     ///< code, output and timeline wells
        plUiColor8 m_Hover;
        plUiColor8 m_Line;
        plUiColor8 m_LineStrong;
        plUiColor8 m_Ink;
        plUiColor8 m_InkSoft;
        plUiColor8 m_InkMuted;
        plUiColor8 m_Ember;
        plUiColor8 m_EmberHover;
        plUiColor8 m_EmberText;  ///< Ember readable as text on the panels
        plUiColor8 m_OnEmber;    ///< text on an Ember fill
        plUiColor8 m_Ok;
        plUiColor8 m_Warn;
        plUiColor8 m_Err;
        plUiColor8 m_Cache;      ///< actions restored from the cache
        plUiColor8 m_Done;       ///< actions that ran
        plUiColor8 m_Focus;
    };

    Palette MakePalette(bool bLight);

    /// The PlasmaUI widget theme for a palette.
    plUiTheme MakeTheme(const Palette& palette);

    /// Colours of the source pane. HighlightToAnsi() writes keywords, types, strings, numbers, comments and
    /// preprocessor lines as the log colours Blue, Cyan, Success, Warning, Muted and Accent; this maps them to code
    /// colours that read on the palette's sunken well.
    plUiLogPalette MakeCodePalette(const Palette& palette, const plUiTheme& theme);
}
