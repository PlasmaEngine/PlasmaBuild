// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#pragma once

#include <UiBase/UiString.h>

namespace PlasmaBuild::Workbench
{
    /// When and where one action ran, from the Chrome trace that `plasmabuild build --trace` writes.
    struct TracedAction
    {
        plUiString m_sTarget;
        plUiString m_sActionId;
        double m_fStartMs = 0.0; ///< since the build started
        double m_fDurationMs = 0.0;
        std::uint32_t m_uiSlot = 0;   ///< worker slot on this PC
        bool m_bRemote = false;
        bool m_bCached = false;
        plUiString m_sAgent;

        plUiString ActionKey() const;
    };

    /// Reads the action spans of a trace. Returns false when the text is not a trace.
    bool ReadTrace(plUiStringView sJson, plUiArray<TracedAction>& out_actions);
}
