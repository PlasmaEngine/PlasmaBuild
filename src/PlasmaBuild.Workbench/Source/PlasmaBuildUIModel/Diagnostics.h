// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#pragma once

#include <UiBase/UiString.h>

namespace PlasmaBuild::Workbench
{
    /// A compiler or linker message.
    struct Diagnostic
    {
        bool m_bError = true;
        plUiString m_sFile;
        std::uint32_t m_uiLine = 0;
        std::uint32_t m_uiColumn = 0;
        plUiString m_sCode;
        plUiString m_sMessage;
        plUiString m_sActionKey; ///< the action that printed it, when known

        /// Two diagnostics with the same key are the same message, for example a header warning printed once per source.
        plUiString Key() const;
    };

    /// Recognises one line of MSVC ("file(line,col): error C2065: ..."), GNU ("file:line:col: error: ...") or linker
    /// ("Game.obj : error LNK2019: ...") output. Notes and other lines return false.
    bool ParseDiagnosticLine(plUiStringView sLine, Diagnostic& out_diagnostic);
}
