// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#pragma once

#include <UiWidgets/UiTheme.h>

/// The Workbench's icons, as filled SVG paths in a 100 x 100 box (the plUiIcons convention). PlasmaUI has no SVG file
/// loader, so they live in code.
namespace PlasmaBuild::Workbench::Icons
{
    using namespace plUiIcons;

    /// The brand mark: a rounded square frame with a bolt.
    inline constexpr plUiStringView kBrand = "M 10 10 L 90 10 L 90 90 L 10 90 Z M 22 22 L 22 78 L 78 78 L 78 22 Z "
                                          "M 54 26 L 34 54 L 48 54 L 42 74 L 66 44 L 52 44 L 58 26 Z";
    inline constexpr plUiStringView kBolt = "M 58 4 L 20 58 L 46 58 L 38 96 L 82 38 L 56 38 L 66 4 Z";
    inline constexpr plUiStringView kProject = "M 8 8 L 40 8 L 40 40 L 8 40 Z M 16 16 L 16 32 L 32 32 L 32 16 Z "
                                            "M 60 60 L 92 60 L 92 92 L 60 92 Z M 68 68 L 68 84 L 84 84 L 84 68 Z "
                                            "M 40 20 L 70 20 L 70 60 L 62 60 L 62 28 L 40 28 Z";
    inline constexpr plUiStringView kServer = "M 8 10 L 92 10 L 92 44 L 8 44 Z M 16 18 L 16 36 L 84 36 L 84 18 Z "
                                           "M 8 56 L 92 56 L 92 90 L 8 90 Z M 16 64 L 16 82 L 84 82 L 84 64 Z "
                                           "M 24 24 L 32 24 L 32 30 L 24 30 Z M 24 70 L 32 70 L 32 76 L 24 76 Z";
    inline constexpr plUiStringView kSliders = "M 8 18 L 92 18 L 92 26 L 8 26 Z M 8 46 L 92 46 L 92 54 L 8 54 Z M 8 74 L 92 74 L 92 82 L 8 82 Z "
                                            "M 26 8 L 40 8 L 40 36 L 26 36 Z M 60 36 L 74 36 L 74 64 L 60 64 Z M 36 64 L 50 64 L 50 92 L 36 92 Z";
    inline constexpr plUiStringView kCode = "M 34 20 L 42 28 L 20 50 L 42 72 L 34 80 L 4 50 Z M 66 20 L 96 50 L 66 80 L 58 72 L 80 50 L 58 28 Z";
    inline constexpr plUiStringView kExternal = "M 56 8 L 92 8 L 92 44 L 80 32 L 52 60 L 40 48 L 68 20 Z M 8 20 L 44 20 L 44 32 L 20 32 L 20 80 L 68 80 "
                                             "L 68 56 L 80 56 L 80 92 L 8 92 Z";
    inline constexpr plUiStringView kModule = "M 50 4 L 92 26 L 92 74 L 50 96 L 8 74 L 8 26 Z M 50 16 L 22 30 L 50 44 L 78 30 Z "
                                           "M 18 38 L 18 68 L 44 82 L 44 52 Z M 56 52 L 56 82 L 82 68 L 82 38 Z";
    inline constexpr plUiStringView kTarget =
        "M 50 4 C 75 4 96 25 96 50 C 96 75 75 96 50 96 C 25 96 4 75 4 50 C 4 25 25 4 50 4 Z "
        "M 50 16 C 31 16 16 31 16 50 C 16 69 31 84 50 84 C 69 84 84 69 84 50 C 84 31 69 16 50 16 Z "
        "M 50 34 C 59 34 66 41 66 50 C 66 59 59 66 50 66 C 41 66 34 59 34 50 C 34 41 41 34 50 34 Z";
    inline constexpr plUiStringView kMonitor = "M 6 12 L 94 12 L 94 70 L 6 70 Z M 16 22 L 16 60 L 84 60 L 84 22 Z M 40 70 L 60 70 L 64 84 L 76 84 L 76 92 "
                                            "L 24 92 L 24 84 L 36 84 Z";
    inline constexpr plUiStringView kDot = "M 50 20 C 67 20 80 33 80 50 C 80 67 67 80 50 80 C 33 80 20 67 20 50 C 20 33 33 20 50 20 Z";
    inline constexpr plUiStringView kCheckCircle =
        "M 50 6 C 74 6 94 26 94 50 C 94 74 74 94 50 94 C 26 94 6 74 6 50 C 6 26 26 6 50 6 Z "
        "M 28 50 L 44 66 L 74 36 L 67 29 L 44 52 L 35 43 Z";
    inline constexpr plUiStringView kInfo =
        "M 50 6 C 74 6 94 26 94 50 C 94 74 74 94 50 94 C 26 94 6 74 6 50 C 6 26 26 6 50 6 Z "
        "M 45 42 L 55 42 L 55 74 L 45 74 Z M 45 26 L 55 26 L 55 36 L 45 36 Z";
}
