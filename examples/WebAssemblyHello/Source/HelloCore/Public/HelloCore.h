#pragma once

#include <string>
#include <vector>

/// Plugins add themselves to this list from static initializers.
std::vector<std::string>& RegisteredPlugins();

struct PluginRegistrar
{
    explicit PluginRegistrar(const char* name) { RegisteredPlugins().emplace_back(name); }
};
