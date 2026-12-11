// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#pragma once

#include <UiBase/UiString.h>

#include <charconv>

/// String helpers the standard library and UiBase leave out: trimming, ASCII lower case, searching and number parsing.
namespace PlasmaBuild::Workbench::Text
{
    inline constexpr plUiStringView kWhitespace = " \t\r\n";

    /// Removes the given characters from the start of the text.
    template <typename S>
    void TrimLeft(S& ref_s, plUiStringView sCharacters = kWhitespace)
    {
        const std::size_t uiStart = plUiStringView(ref_s).find_first_not_of(sCharacters);
        if constexpr (std::is_same_v<S, plUiStringView>)
            ref_s = uiStart == plUiStringView::npos ? plUiStringView() : ref_s.substr(uiStart);
        else
            ref_s.erase(0, uiStart == plUiStringView::npos ? ref_s.size() : uiStart);
    }

    /// Removes the given characters from the end of the text.
    template <typename S>
    void TrimRight(S& ref_s, plUiStringView sCharacters = kWhitespace)
    {
        const std::size_t uiLast = plUiStringView(ref_s).find_last_not_of(sCharacters);
        const std::size_t uiLength = uiLast == plUiStringView::npos ? 0 : uiLast + 1;
        if constexpr (std::is_same_v<S, plUiStringView>)
            ref_s = ref_s.substr(0, uiLength);
        else
            ref_s.resize(uiLength);
    }

    /// Removes the given characters from both ends of the text.
    template <typename S>
    void Trim(S& ref_s, plUiStringView sCharacters = kWhitespace)
    {
        TrimRight(ref_s, sCharacters);
        TrimLeft(ref_s, sCharacters);
    }

    inline plUiStringView Trimmed(plUiStringView s, plUiStringView sCharacters = kWhitespace)
    {
        Trim(s, sCharacters);
        return s;
    }

    /// Lower-cases ASCII letters; other characters stay as they are.
    inline void ToLower(plUiString& ref_s)
    {
        for (char& c : ref_s)
            c = plUiString8::ToLowerAscii(c);
    }

    inline plUiString ToLowerCopy(plUiStringView s)
    {
        plUiString result(s);
        ToLower(result);
        return result;
    }

    inline bool Contains(plUiStringView s, plUiStringView sNeedle) { return s.find(sNeedle) != plUiStringView::npos; }
    inline bool ContainsNoCase(plUiStringView s, plUiStringView sNeedle) { return plUiString8::FindNoCase(s, sNeedle) != plUiStringView::npos; }

    /// Reads the decimal number at the start of the text. out_pEnd (optional) points after its last digit.
    inline bool ParseUInt(plUiStringView s, std::uint32_t& out_uiValue, const char** out_pEnd = nullptr)
    {
        // Leading spaces and a '+' are accepted, as typed addresses and sizes may have them.
        TrimLeft(s, " \t");
        if (!s.empty() && s.front() == '+')
            s.remove_prefix(1);
        const std::from_chars_result result = std::from_chars(s.data(), s.data() + s.size(), out_uiValue);
        if (out_pEnd != nullptr)
            *out_pEnd = result.ec == std::errc() ? result.ptr : nullptr;
        return result.ec == std::errc();
    }

    /// The parts between the separator, empty ones left out.
    inline plUiArray<plUiStringView> Split(plUiStringView s, plUiStringView sSeparator)
    {
        plUiArray<plUiStringView> parts;
        plUiSplit(s, parts, {sSeparator});
        return parts;
    }

    /// The file name without folder and extension.
    inline plUiStringView FileName(plUiStringView sPath)
    {
        const plUiStringView sName = plUiPath::GetFileNameAndExtension(sPath);
        const std::size_t uiDot = sName.find_last_of('.');
        return uiDot == plUiStringView::npos ? sName : sName.substr(0, uiDot);
    }

    /// The folder of a path, with a trailing '/' unless it is empty.
    inline plUiString FileDirectory(plUiStringView sPath)
    {
        const std::size_t uiSlash = sPath.find_last_of("/\\");
        return uiSlash == plUiStringView::npos ? plUiString() : plUiString(sPath.substr(0, uiSlash + 1));
    }

    /// Cuts the text after its first uiCount characters.
    inline void KeepCharacters(plUiString& ref_s, std::size_t uiCount)
    {
        for (plUiUtf8::Characters::Iterator it = plUiUtf8::Characters(ref_s).begin(); it.GetOffset() < ref_s.size(); ++it, --uiCount)
        {
            if (uiCount == 0)
            {
                ref_s.resize(it.GetOffset());
                return;
            }
        }
    }
}
