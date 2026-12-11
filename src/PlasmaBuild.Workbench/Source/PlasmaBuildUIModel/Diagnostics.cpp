// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#include <PlasmaBuildUIModel/Diagnostics.h>

#include <PlasmaBuildUIModel/Text.h>
#include <UiBase/UiString.h>

#include <regex>
#include <string>

namespace PlasmaBuild::Workbench
{
    plUiString Diagnostic::Key() const
    {
        plUiString file(m_sFile);
        Text::ToLower(file);

        plUiString key;
        key = plUiString8::Format("{}|{}|{}|{}", file, m_uiLine, m_sCode, m_sMessage);
        return key;
    }

    namespace
    {
        plUiString Trimmed(const std::string& text)
        {
            plUiString result(plUiStringView(text.data(), static_cast<std::uint32_t>(text.size())));
            Text::Trim(result, " \t\r\n");
            return result;
        }

        std::uint32_t ToNumber(const std::ssub_match& match)
        {
            return match.matched ? static_cast<std::uint32_t>(std::stoul(match.str())) : 0;
        }
    }

    bool ParseDiagnosticLine(plUiStringView sLine, Diagnostic& out_diagnostic)
    {
        if (!Text::ContainsNoCase(sLine, "error") && !Text::ContainsNoCase(sLine, "warning"))
        {
            return false;
        }

        // file(line,column): error C2065: message
        static const std::regex visualStudio(
            R"(^\s*(.+?)\((\d+)(?:,(\d+))?(?:,\d+,\d+)?\)\s*:\s*(?:fatal\s+)?(error|warning)\s*([A-Za-z]+\d+)?\s*:\s*(.+)$)");
        // file:line:column: error: message
        static const std::regex gnu(R"(^\s*(.+?):(\d+):(?:(\d+):)?\s*(?:fatal\s+)?(error|warning):\s*(.+)$)");
        // Game.obj : error LNK2019: message
        static const std::regex linker(R"(^\s*(.*?)\s*:\s*(?:fatal\s+)?(error|warning)\s+([A-Za-z]+\d+)\s*:\s*(.+)$)");

        const std::string line(sLine.data(), sLine.size());
        std::smatch match;
        Diagnostic diagnostic;

        if (std::regex_match(line, match, visualStudio))
        {
            diagnostic.m_sFile = Trimmed(match[1].str());
            diagnostic.m_uiLine = ToNumber(match[2]);
            diagnostic.m_uiColumn = ToNumber(match[3]);
            diagnostic.m_bError = match[4].str() == "error";
            diagnostic.m_sCode = Trimmed(match[5].str());
            diagnostic.m_sMessage = Trimmed(match[6].str());
        }
        else if (std::regex_match(line, match, gnu))
        {
            diagnostic.m_sFile = Trimmed(match[1].str());
            diagnostic.m_uiLine = ToNumber(match[2]);
            diagnostic.m_uiColumn = ToNumber(match[3]);
            diagnostic.m_bError = match[4].str() == "error";
            diagnostic.m_sMessage = Trimmed(match[5].str());
        }
        else if (std::regex_match(line, match, linker))
        {
            diagnostic.m_sFile = Trimmed(match[1].str());
            diagnostic.m_bError = match[2].str() == "error";
            diagnostic.m_sCode = Trimmed(match[3].str());
            diagnostic.m_sMessage = Trimmed(match[4].str());
        }
        else
        {
            return false;
        }

        out_diagnostic = diagnostic;
        return true;
    }
}
