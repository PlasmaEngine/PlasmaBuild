#include "HelloCore.h"

std::vector<std::string>& RegisteredPlugins()
{
    static std::vector<std::string> plugins;
    return plugins;
}
