// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#pragma once

#include <UiBase/UiString.h>

namespace PlasmaBuild::Workbench::Format
{
    /// "850 ms", "12.4 s", "2 min 5 s" or "1 h 3 min".
    plUiString Duration(double fMilliseconds);

    /// "512 B", "3.4 KB", "21 GB": binary units, one decimal below 10.
    plUiString Bytes(std::uint64_t uiBytes);

    /// "1 action", "3 actions": the count followed by the singular or plural noun.
    plUiString Count(std::uint64_t uiCount, plUiStringView sSingular, plUiStringView sPlural);

    /// "just now", "4 minutes ago", "yesterday" or "12 Mar": how long ago a time was, given the seconds since it.
    plUiString Ago(double fSecondsAgo, std::uint32_t uiDay, std::uint32_t uiMonth);
}
