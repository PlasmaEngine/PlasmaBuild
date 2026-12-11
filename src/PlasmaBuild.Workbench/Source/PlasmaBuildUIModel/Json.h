// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#pragma once

#include <UiBase/UiJson.h>
#include <UiBase/UiString.h>

/// Small helpers over PlasmaUI's JSON reader. Missing keys and values of another type read as the fallback, so
/// readers stay short and tolerate fields an older or newer CLI leaves out.
namespace PlasmaBuild::Workbench::Json
{
    /// Parses a JSON document whose top level is an object. Text before the first '{' (such as a log line) is skipped.
    bool ParseObject(plUiStringView sText, plUiJsonValue& out_root);

    plUiString String(const plUiJsonValue& object, plUiStringView sKey, plUiStringView sFallback = {});
    double Number(const plUiJsonValue& object, plUiStringView sKey, double fFallback = 0.0);
    std::int64_t Int(const plUiJsonValue& object, plUiStringView sKey, std::int64_t iFallback = 0);
    bool Bool(const plUiJsonValue& object, plUiStringView sKey, bool bFallback = false);

    /// The nested object or array, or nullptr.
    const plUiJsonValue* Object(const plUiJsonValue& object, plUiStringView sKey);
    const plUiJsonValue::ArrayType* Array(const plUiJsonValue& object, plUiStringView sKey);

    /// The strings of an array; other elements are skipped.
    void StringList(const plUiJsonValue& object, plUiStringView sKey, plUiArray<plUiString>& out_values);

    /// Writes text as a JSON string literal, quotes included.
    void AppendQuoted(plUiString& ref_sOut, plUiStringView sText);
}
