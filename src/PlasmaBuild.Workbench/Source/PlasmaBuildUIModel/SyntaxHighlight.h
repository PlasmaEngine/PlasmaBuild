// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#pragma once

#include <UiBase/UiString.h>

namespace PlasmaBuild::Workbench
{
    /// The languages the source pane colours. Everything else is shown as plain text.
    enum class SourceLanguage : std::uint8_t
    {
        PlainText,
        Cpp,    ///< C, C++, Objective-C, resource scripts and C-like shaders
        CSharp, ///< C#, including rule files
        Json,
    };

    /// The language of a file, from its extension.
    SourceLanguage LanguageForFile(plUiStringView sPath);

    enum class TokenKind : std::uint8_t
    {
        Keyword,
        Type,
        String,
        Number,
        Comment,
        Preprocessor,
    };

    /// A coloured stretch of one line: m_uiLength bytes from m_uiStart. Text between tokens is plain.
    struct SourceToken
    {
        std::uint32_t m_uiStart = 0;
        std::uint32_t m_uiLength = 0;
        TokenKind m_Kind = TokenKind::Keyword;
    };

    /// What one line leaves open for the next: a block comment, a verbatim string or a raw string.
    struct HighlightState
    {
        enum class Open : std::uint8_t
        {
            None,
            BlockComment,
            VerbatimString, ///< C# @"...", where "" is a quote
            RawString,      ///< C++ R"x(...)x" or C# """...""", closed by m_sRawDelimiter
        };

        Open m_Open = Open::None;
        plUiString m_sRawDelimiter;
    };

    /// Splits one line (without its '\n') into coloured tokens, in order. Types are a guess from the shape of the line:
    /// a PascalCase name after class, struct, new and the like, or before a name, '.', '::', '<' or (in C++) '*'/'&'.
    void HighlightLine(SourceLanguage language, plUiStringView sLine, HighlightState& ref_state, plUiArray<SourceToken>& out_tokens);

    /// The text with ANSI colour escapes around each token, for the source pane's log buffer: keywords blue (34), types
    /// cyan (36), strings green (32), numbers yellow (33), comments faint (2) and preprocessor lines magenta (35). Escape
    /// characters already in the text are dropped, so the file cannot colour itself.
    plUiString HighlightToAnsi(SourceLanguage language, plUiStringView sText);
}
