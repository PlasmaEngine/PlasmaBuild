// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#include <PlasmaBuildUIModel/SyntaxHighlight.h>

#include <PlasmaBuildUIModel/Text.h>
#include <UiBase/UiMath.h>
#include <UiBase/UiString.h>

namespace PlasmaBuild::Workbench
{
    namespace
    {
        constexpr const char* kCppKeywords[] = {"alignas", "alignof", "asm", "auto", "bool", "break", "case", "catch", "char", "char8_t", "char16_t",
            "char32_t", "class", "co_await", "co_return", "co_yield", "concept", "const", "const_cast", "consteval", "constexpr", "constinit", "continue",
            "decltype", "default", "delete", "do", "double", "dynamic_cast", "else", "enum", "explicit", "export", "extern", "false", "final", "float",
            "for", "friend", "goto", "if", "inline", "int", "long", "mutable", "namespace", "new", "noexcept", "nullptr", "operator", "override", "private",
            "protected", "public", "register", "reinterpret_cast", "requires", "return", "short", "signed", "sizeof", "static", "static_assert",
            "static_cast", "struct", "switch", "template", "this", "thread_local", "throw", "true", "try", "typedef", "typeid", "typename", "union",
            "unsigned", "using", "virtual", "void", "volatile", "wchar_t", "while", "NULL", "self", "nil", "YES", "NO"};

        constexpr const char* kCSharpKeywords[] = {"abstract", "as", "async", "await", "base", "bool", "break", "byte", "case", "catch", "char",
            "checked", "class", "const", "continue", "decimal", "default", "delegate", "do", "double", "else", "enum", "event", "explicit", "extern",
            "false", "file", "finally", "fixed", "float", "for", "foreach", "get", "global", "goto", "if", "implicit", "in", "init", "int", "interface",
            "internal", "is", "lock", "long", "nameof", "namespace", "new", "not", "null", "object", "operator", "or", "and", "out", "override", "params",
            "partial", "private", "protected", "public", "readonly", "record", "ref", "required", "return", "sbyte", "sealed", "set", "short", "sizeof",
            "stackalloc", "static", "string", "struct", "switch", "this", "throw", "true", "try", "typeof", "uint", "ulong", "unchecked", "unsafe",
            "ushort", "using", "value", "var", "virtual", "void", "volatile", "when", "where", "while", "with", "yield"};

        constexpr const char* kJsonKeywords[] = {"true", "false", "null"};

        // Words after which a PascalCase name is a type.
        constexpr const char* kTypeIntroducers[] = {"class", "struct", "enum", "interface", "record", "new", "typename", "namespace", "is", "as",
            "typeof", "sizeof", "nameof", "union", "concept"};

        // Words that follow a value rather than a type's name in a declaration.
        constexpr const char* kValueFollowers[] = {"is", "as", "in", "and", "or", "not", "when", "with", "switch"};

        template <std::uint32_t N>
        bool Contains(const char* const (&list)[N], plUiStringView sWord)
        {
            for (const char* szEntry : list)
            {
                if ((sWord == szEntry))
                    return true;
            }
            return false;
        }

        bool IsIdentifierStart(char c)
        {
            return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '_' || static_cast<unsigned char>(c) >= 0x80;
        }

        bool IsDigit(char c) { return c >= '0' && c <= '9'; }

        bool IsIdentifierChar(char c) { return IsIdentifierStart(c) || IsDigit(c); }

        // PascalCase: an upper-case first letter and a lower-case letter somewhere, so MACRO_NAMES stay plain.
        bool LooksLikeTypeName(plUiStringView sWord)
        {
            const char* p = sWord.data();
            if (sWord.empty() || p[0] < 'A' || p[0] > 'Z')
                return false;
            for (std::uint32_t i = 1; i < sWord.size(); ++i)
            {
                if (p[i] >= 'a' && p[i] <= 'z')
                    return true;
            }
            return false;
        }

        // String prefixes of C++: L"", u"", U"", u8"" and their raw forms.
        bool IsCppStringPrefix(plUiStringView sWord)
        {
            return (sWord == "L") || (sWord == "u") || (sWord == "U") || (sWord == "u8") || (sWord == "R") || (sWord == "LR") ||
                   (sWord == "uR") || (sWord == "UR") || (sWord == "u8R");
        }

        const char* AnsiFor(TokenKind kind)
        {
            switch (kind)
            {
                case TokenKind::Keyword:
                    return "\x1b[34m";
                case TokenKind::Type:
                    return "\x1b[36m";
                case TokenKind::String:
                    return "\x1b[32m";
                case TokenKind::Number:
                    return "\x1b[33m";
                case TokenKind::Comment:
                    return "\x1b[2m";
                case TokenKind::Preprocessor:
                    return "\x1b[35m";
            }
            return "\x1b[0m";
        }

        class LineHighlighter
        {
        public:
            LineHighlighter(SourceLanguage language, plUiStringView sLine, HighlightState& ref_state, plUiArray<SourceToken>& out_tokens)
                : m_Language(language)
                , m_s(sLine.data())
                , m_n(static_cast<std::uint32_t>(sLine.size()))
                , m_State(ref_state)
                , m_Tokens(out_tokens)
            {
            }

            void Run()
            {
                std::uint32_t i = 0;
                if (m_State.m_Open != HighlightState::Open::None)
                    i = ContinueOpen(0, 0);
                else
                    i = Preprocessor();

                while (i < m_n)
                    i = Next(i);
            }

        private:
            void Add(std::uint32_t uiStart, std::uint32_t uiEnd, TokenKind kind)
            {
                if (uiEnd > uiStart)
                    m_Tokens.push_back({uiStart, uiEnd - uiStart, kind});
            }

            bool StartsWith(std::uint32_t uiAt, plUiStringView sText) const
            {
                const std::uint32_t uiLength = static_cast<std::uint32_t>(sText.size());
                return uiAt + uiLength <= m_n && (plUiStringView(m_s + uiAt, uiLength) == sText);
            }

            std::uint32_t SkipSpaces(std::uint32_t i) const
            {
                while (i < m_n && (m_s[i] == ' ' || m_s[i] == '\t'))
                    ++i;
                return i;
            }

            // The first non-space character before uiAt, or 0.
            char PreviousChar(std::uint32_t uiAt, char* out_pBefore = nullptr) const
            {
                while (uiAt > 0 && (m_s[uiAt - 1] == ' ' || m_s[uiAt - 1] == '\t'))
                    --uiAt;
                if (out_pBefore != nullptr)
                    *out_pBefore = uiAt > 1 ? m_s[uiAt - 2] : 0;
                return uiAt > 0 ? m_s[uiAt - 1] : 0;
            }

            // Ends a quoted literal that started before uiFrom; backslash escapes the next character. Unclosed: the line end.
            std::uint32_t EndQuoted(std::uint32_t uiFrom, char quote) const
            {
                for (std::uint32_t j = uiFrom; j < m_n; ++j)
                {
                    if (m_s[j] == '\\')
                        ++j;
                    else if (m_s[j] == quote)
                        return j + 1;
                }
                return m_n;
            }

            // Colours the open comment or string from uiTokenStart, looking for its end from uiFrom.
            std::uint32_t ContinueOpen(std::uint32_t uiTokenStart, std::uint32_t uiFrom)
            {
                std::uint32_t uiEnd = plUiInvalidIndex;
                switch (m_State.m_Open)
                {
                    case HighlightState::Open::BlockComment:
                        for (std::uint32_t j = uiFrom; j + 1 < m_n; ++j)
                        {
                            if (m_s[j] == '*' && m_s[j + 1] == '/')
                            {
                                uiEnd = j + 2;
                                break;
                            }
                        }
                        break;

                    case HighlightState::Open::VerbatimString:
                        for (std::uint32_t j = uiFrom; j < m_n; ++j)
                        {
                            if (m_s[j] != '"')
                                continue;
                            if (j + 1 < m_n && m_s[j + 1] == '"')
                            {
                                ++j;
                                continue;
                            }
                            uiEnd = j + 1;
                            break;
                        }
                        break;

                    case HighlightState::Open::RawString:
                        for (std::uint32_t j = uiFrom; j < m_n; ++j)
                        {
                            if (StartsWith(j, m_State.m_sRawDelimiter))
                            {
                                uiEnd = j + static_cast<std::uint32_t>(m_State.m_sRawDelimiter.size());
                                break;
                            }
                        }
                        break;

                    case HighlightState::Open::None:
                        return uiFrom;
                }

                const TokenKind kind = m_State.m_Open == HighlightState::Open::BlockComment ? TokenKind::Comment : TokenKind::String;
                if (uiEnd == plUiInvalidIndex)
                {
                    Add(uiTokenStart, m_n, kind);
                    return m_n;
                }

                Add(uiTokenStart, uiEnd, kind);
                m_State.m_Open = HighlightState::Open::None;
                m_State.m_sRawDelimiter.clear();
                return uiEnd;
            }

            // A directive at the start of the line. C# colours the whole line; C++ the directive and an include's <path>.
            std::uint32_t Preprocessor()
            {
                const std::uint32_t uiHash = SkipSpaces(0);
                if (uiHash >= m_n || m_s[uiHash] != '#' || (m_Language != SourceLanguage::Cpp && m_Language != SourceLanguage::CSharp))
                    return 0;

                if (m_Language == SourceLanguage::CSharp)
                {
                    Add(uiHash, m_n, TokenKind::Preprocessor);
                    return m_n;
                }

                std::uint32_t i = SkipSpaces(uiHash + 1);
                const std::uint32_t uiWord = i;
                while (i < m_n && IsIdentifierChar(m_s[i]))
                    ++i;
                Add(uiHash, i, TokenKind::Preprocessor);

                const plUiStringView sDirective(m_s + uiWord, i - uiWord);
                if ((sDirective == "include") || (sDirective == "include_next") || (sDirective == "import"))
                {
                    const std::uint32_t uiOpen = SkipSpaces(i);
                    if (uiOpen < m_n && m_s[uiOpen] == '<')
                    {
                        std::uint32_t uiClose = uiOpen + 1;
                        while (uiClose < m_n && m_s[uiClose] != '>')
                            ++uiClose;
                        uiClose = plUiMath::Min(uiClose + 1, m_n);
                        Add(uiOpen, uiClose, TokenKind::String);
                        return uiClose;
                    }
                }
                return i;
            }

            bool IsTypeContext(std::uint32_t uiStart, std::uint32_t uiEnd) const
            {
                if (m_uiPreviousWordEnd != plUiInvalidIndex && SkipSpaces(m_uiPreviousWordEnd) == uiStart && Contains(kTypeIntroducers, m_sPreviousWord))
                    return true;

                char before = 0;
                const char previous = PreviousChar(uiStart, &before);
                if (previous == '<')
                    return true;
                if (m_Language == SourceLanguage::CSharp && previous == ':' && before != ':')
                    return true; // base types: class Game : TargetRules

                const std::uint32_t k = SkipSpaces(uiEnd);
                if (k >= m_n)
                    return false;

                const char next = m_s[k];
                const char after = k + 1 < m_n ? m_s[k + 1] : 0;
                if (IsIdentifierStart(next))
                {
                    std::uint32_t uiWordEnd = k;
                    while (uiWordEnd < m_n && IsIdentifierChar(m_s[uiWordEnd]))
                        ++uiWordEnd;
                    return !Contains(kValueFollowers, plUiStringView(m_s + k, uiWordEnd - k)); // TargetRules rules, not Count is 0
                }
                if (next == '.' && !IsDigit(after))
                    return true;
                if (next == '<' || next == '>')
                    return true;
                if (next == ':' && after == ':')
                    return true;
                if (next == '[' && (after == ']' || after == ','))
                    return true;
                if (m_Language == SourceLanguage::Cpp && (next == '*' || next == '&') && after != '&' && after != '=')
                    return true;
                return false;
            }

            std::uint32_t Next(std::uint32_t i)
            {
                const char c = m_s[i];
                const char next = i + 1 < m_n ? m_s[i + 1] : 0;

                if (c == ' ' || c == '\t')
                    return i + 1;

                // Comments
                if (c == '/' && next == '/')
                {
                    Add(i, m_n, TokenKind::Comment);
                    return m_n;
                }
                if (c == '/' && next == '*' && m_Language != SourceLanguage::PlainText)
                {
                    m_State.m_Open = HighlightState::Open::BlockComment;
                    return ContinueOpen(i, i + 2);
                }

                // C# raw, verbatim and interpolated strings
                if (m_Language == SourceLanguage::CSharp)
                {
                    std::uint32_t uiQuote = i;
                    while (uiQuote < m_n && (m_s[uiQuote] == '$' || m_s[uiQuote] == '@') && uiQuote - i < 3)
                        ++uiQuote;
                    if (uiQuote < m_n && m_s[uiQuote] == '"')
                    {
                        const plUiStringView sPrefix(m_s + i, uiQuote - i);
                        if (StartsWith(uiQuote, "\"\"\""))
                        {
                            std::uint32_t uiQuotes = uiQuote;
                            while (uiQuotes < m_n && m_s[uiQuotes] == '"')
                                ++uiQuotes;
                            m_State.m_Open = HighlightState::Open::RawString;
                            m_State.m_sRawDelimiter = plUiStringView(m_s + uiQuote, uiQuotes - uiQuote);
                            return ContinueOpen(i, uiQuotes);
                        }
                        if (Text::Contains(sPrefix, "@"))
                        {
                            m_State.m_Open = HighlightState::Open::VerbatimString;
                            return ContinueOpen(i, uiQuote + 1);
                        }
                        const std::uint32_t uiEnd = EndQuoted(uiQuote + 1, '"');
                        Add(i, uiEnd, TokenKind::String);
                        return uiEnd;
                    }
                }

                if (c == '"')
                {
                    const std::uint32_t uiEnd = EndQuoted(i + 1, '"');
                    Add(i, uiEnd, TokenKind::String);
                    return uiEnd;
                }
                if (c == '\'' && m_Language != SourceLanguage::Json)
                {
                    const std::uint32_t uiEnd = EndQuoted(i + 1, '\'');
                    Add(i, uiEnd, TokenKind::String);
                    return uiEnd;
                }

                // Numbers: 42, 0x1F, 1.5e-3f, 1'000'000
                if (IsDigit(c) || (c == '.' && IsDigit(next)))
                {
                    const bool bHex = c == '0' && (next == 'x' || next == 'X');
                    std::uint32_t j = i + 1;
                    while (j < m_n)
                    {
                        const char d = m_s[j];
                        if (IsIdentifierChar(d) || d == '.' || (d == '\'' && m_Language == SourceLanguage::Cpp))
                            ++j;
                        else if ((d == '+' || d == '-') && !bHex && (m_s[j - 1] == 'e' || m_s[j - 1] == 'E'))
                            ++j;
                        else
                            break;
                    }
                    Add(i, j, TokenKind::Number);
                    return j;
                }

                if (IsIdentifierStart(c))
                {
                    std::uint32_t j = i;
                    while (j < m_n && IsIdentifierChar(m_s[j]))
                        ++j;
                    const plUiStringView sWord(m_s + i, j - i);

                    // C++ prefixed and raw strings
                    if (m_Language == SourceLanguage::Cpp && j < m_n && m_s[j] == '"' && IsCppStringPrefix(sWord))
                    {
                        if (sWord.ends_with("R"))
                        {
                            std::uint32_t uiParen = j + 1;
                            while (uiParen < m_n && m_s[uiParen] != '(' && uiParen - j <= 17)
                                ++uiParen;
                            if (uiParen < m_n && m_s[uiParen] == '(')
                            {
                                plUiString delimiter(plUiString8::Concat(")", plUiStringView(m_s + j + 1, uiParen - j - 1), "\""));
                                m_State.m_Open = HighlightState::Open::RawString;
                                m_State.m_sRawDelimiter = delimiter;
                                return ContinueOpen(i, uiParen + 1);
                            }
                        }
                        const std::uint32_t uiEnd = EndQuoted(j + 1, '"');
                        Add(i, uiEnd, TokenKind::String);
                        return uiEnd;
                    }

                    bool bKeyword = false;
                    switch (m_Language)
                    {
                        case SourceLanguage::Cpp:
                            bKeyword = Contains(kCppKeywords, sWord);
                            break;
                        case SourceLanguage::CSharp:
                            bKeyword = Contains(kCSharpKeywords, sWord);
                            break;
                        case SourceLanguage::Json:
                            bKeyword = Contains(kJsonKeywords, sWord);
                            break;
                        case SourceLanguage::PlainText:
                            break;
                    }

                    if (bKeyword)
                        Add(i, j, TokenKind::Keyword);
                    else if (m_Language != SourceLanguage::Json && LooksLikeTypeName(sWord) && IsTypeContext(i, j))
                        Add(i, j, TokenKind::Type);

                    m_sPreviousWord = sWord;
                    m_uiPreviousWordEnd = j;
                    return j;
                }

                return i + 1;
            }

            SourceLanguage m_Language;
            const char* m_s;
            std::uint32_t m_n;
            HighlightState& m_State;
            plUiArray<SourceToken>& m_Tokens;
            plUiStringView m_sPreviousWord;
            std::uint32_t m_uiPreviousWordEnd = plUiInvalidIndex;
        };
    }

    SourceLanguage LanguageForFile(plUiStringView sPath)
    {
        const plUiStringView sExtension = plUiPath::GetFileExtension(sPath);
        constexpr const char* kCpp[] = {"c", "cc", "cpp", "cxx", "c++", "h", "hh", "hpp", "hxx", "h++", "inl", "ipp", "tpp", "m", "mm", "rc", "hlsl",
            "hlsli", "glsl", "vert", "frag", "comp", "fx", "fxh", "usf", "ush", "metal", "cu", "cuh"};
        for (const char* szExtension : kCpp)
        {
            if (plUiString8::IsEqualNoCase(sExtension, szExtension))
                return SourceLanguage::Cpp;
        }
        if (plUiString8::IsEqualNoCase(sExtension, "cs") || plUiString8::IsEqualNoCase(sExtension, "csx"))
            return SourceLanguage::CSharp;
        if (plUiString8::IsEqualNoCase(sExtension, "json") || plUiString8::IsEqualNoCase(sExtension, "jsonc"))
            return SourceLanguage::Json;
        return SourceLanguage::PlainText;
    }

    void HighlightLine(SourceLanguage language, plUiStringView sLine, HighlightState& ref_state, plUiArray<SourceToken>& out_tokens)
    {
        out_tokens.clear();
        if (language == SourceLanguage::PlainText)
        {
            ref_state = HighlightState();
            return;
        }

        LineHighlighter(language, sLine, ref_state, out_tokens).Run();
    }

    plUiString HighlightToAnsi(SourceLanguage language, plUiStringView sText)
    {
        plUiString clean(sText);
        plUiString8::ReplaceAll(clean, "\x1b", "");
        if (language == SourceLanguage::PlainText)
            return clean;

        plUiString out;
        out.reserve(clean.size() + clean.size() / 2);

        HighlightState state;
        plUiArray<SourceToken> tokens;
        const char* pLine = clean.data();
        const char* pEnd = pLine + clean.size();
        while (true)
        {
            const char* pNewline = pLine;
            while (pNewline < pEnd && *pNewline != '\n')
                ++pNewline;

            HighlightLine(language, plUiStringView(pLine, pNewline), state, tokens);
            std::uint32_t uiAt = 0;
            for (const SourceToken& token : tokens)
            {
                out += plUiStringView(pLine + uiAt, pLine + token.m_uiStart);
                out += AnsiFor(token.m_Kind);
                out += plUiStringView(pLine + token.m_uiStart, token.m_uiLength);
                out += "\x1b[0m";
                uiAt = token.m_uiStart + token.m_uiLength;
            }
            out += plUiStringView(pLine + uiAt, pNewline);

            if (pNewline >= pEnd)
                break;
            out += "\n";
            pLine = pNewline + 1;
        }
        return out;
    }
}
