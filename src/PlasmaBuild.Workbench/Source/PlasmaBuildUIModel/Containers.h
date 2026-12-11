// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#pragma once

#include <UiBase/UiTypes.h>

namespace PlasmaBuild::Workbench
{
    /// Copies the value stored under the key into out_value. False, with out_value untouched, when the key is missing.
    template <typename Map, typename Key, typename Value>
    bool TryGetValue(const Map& map, const Key& key, Value& out_value)
    {
        const auto it = map.find(key);
        if (it == map.end())
            return false;
        out_value = it->second;
        return true;
    }

    /// The index of the first element equal to the value, or plUiInvalidIndex.
    template <typename Container, typename Value>
    std::uint32_t IndexOf(const Container& container, const Value& value)
    {
        const auto it = std::find(std::begin(container), std::end(container), value);
        return it == std::end(container) ? plUiInvalidIndex : static_cast<std::uint32_t>(it - std::begin(container));
    }
}
