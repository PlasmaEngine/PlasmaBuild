// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#include <PlasmaBuildUIModel/Json.h>

namespace PlasmaBuild::Workbench::Json
{
    namespace
    {
        const plUiJsonValue* Find(const plUiJsonValue& object, plUiStringView sKey)
        {
            return object.IsObject() ? object.Find(sKey) : nullptr;
        }
    }

    bool ParseObject(plUiStringView sText, plUiJsonValue& out_root)
    {
        out_root = plUiJsonValue();
        const std::size_t uiStart = sText.find('{');
        if (uiStart == plUiStringView::npos)
        {
            return false;
        }

        // The object ends at its matching '}'; text after it (a trailing log line) is skipped, as the parser takes only
        // a whole document.
        std::size_t uiEnd = plUiStringView::npos;
        std::uint32_t uiDepth = 0;
        bool bInString = false;
        for (std::size_t i = uiStart; i < sText.size() && uiEnd == plUiStringView::npos; ++i)
        {
            const char c = sText[i];
            if (bInString)
            {
                if (c == '\\')
                    ++i;
                else if (c == '"')
                    bInString = false;
            }
            else if (c == '"')
                bInString = true;
            else if (c == '{' || c == '[')
                ++uiDepth;
            else if ((c == '}' || c == ']') && --uiDepth == 0)
                uiEnd = i;
        }

        if (uiEnd == plUiStringView::npos)
        {
            return false;
        }

        plUiJsonValue root;
        if (plUiJsonValue::Parse(sText.substr(uiStart, uiEnd + 1 - uiStart), root).Failed() || !root.IsObject())
        {
            return false;
        }

        out_root = std::move(root);
        return true;
    }

    plUiString String(const plUiJsonValue& object, plUiStringView sKey, plUiStringView sFallback)
    {
        const plUiJsonValue* pValue = Find(object, sKey);
        return plUiString(pValue != nullptr && pValue->IsString() ? pValue->GetString() : sFallback);
    }

    double Number(const plUiJsonValue& object, plUiStringView sKey, double fFallback)
    {
        const plUiJsonValue* pValue = Find(object, sKey);
        return pValue != nullptr ? pValue->GetNumber(fFallback) : fFallback;
    }

    std::int64_t Int(const plUiJsonValue& object, plUiStringView sKey, std::int64_t iFallback)
    {
        const plUiJsonValue* pValue = Find(object, sKey);
        return pValue != nullptr && pValue->IsNumber() ? static_cast<std::int64_t>(pValue->GetNumber()) : iFallback;
    }

    bool Bool(const plUiJsonValue& object, plUiStringView sKey, bool bFallback)
    {
        const plUiJsonValue* pValue = Find(object, sKey);
        return pValue != nullptr ? pValue->GetBool(bFallback) : bFallback;
    }

    const plUiJsonValue* Object(const plUiJsonValue& object, plUiStringView sKey)
    {
        const plUiJsonValue* pValue = Find(object, sKey);
        return pValue != nullptr && pValue->IsObject() ? pValue : nullptr;
    }

    const plUiJsonValue::ArrayType* Array(const plUiJsonValue& object, plUiStringView sKey)
    {
        const plUiJsonValue* pValue = Find(object, sKey);
        return pValue != nullptr && pValue->IsArray() ? &pValue->GetArray() : nullptr;
    }

    void StringList(const plUiJsonValue& object, plUiStringView sKey, plUiArray<plUiString>& out_values)
    {
        out_values.clear();
        if (const plUiJsonValue::ArrayType* pArray = Array(object, sKey))
        {
            for (const plUiJsonValue& value : *pArray)
            {
                if (value.IsString())
                {
                    out_values.emplace_back(value.GetString());
                }
            }
        }
    }

    void AppendQuoted(plUiString& ref_sOut, plUiStringView sText)
    {
        ref_sOut += '"';
        for (const char c : sText)
        {
            switch (c)
            {
                case '"': ref_sOut += "\\\""; break;
                case '\\': ref_sOut += "\\\\"; break;
                case '\n': ref_sOut += "\\n"; break;
                case '\r': ref_sOut += "\\r"; break;
                case '\t': ref_sOut += "\\t"; break;
                default:
                    if (static_cast<unsigned char>(c) < 0x20)
                    {
                        plUiString8::AppendFormat(ref_sOut, "\\u{:04x}", static_cast<unsigned int>(static_cast<unsigned char>(c)));
                    }
                    else
                    {
                        ref_sOut += c;
                    }
                    break;
            }
        }
        ref_sOut += '"';
    }
}
