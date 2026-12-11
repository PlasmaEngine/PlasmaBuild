// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#pragma once

#include <UiBase/UiString.h>

/// The Qt Workbench kept its settings in the registry under HKCU\Software\PlasmaBuild\PlasmaBuildUI. The PlasmaUI
/// Workbench reads them once, so recent projects, the selection and the build history carry over.
namespace PlasmaBuild::Workbench::QtSettings
{
    inline constexpr const char* kRegistryKey = "Software\\PlasmaBuild\\PlasmaBuildUI";

    /// One setting, keyed the way QSettings keyed it ("theme", "projects/<hash>/history"). Lists (recent projects)
    /// have several values; other settings have one.
    struct Value
    {
        plUiString m_sKey;
        plUiArray<plUiString> m_Values;

        plUiStringView Text() const { return m_Values.empty() ? plUiStringView() : plUiStringView(m_Values[0]); }
    };

    /// The key the Qt Workbench used for a project's settings: "projects/" plus the first 16 hex digits of the SHA-1 of
    /// the lower-case project path, then "/name". The PlasmaUI Workbench keeps the same keys.
    plUiString ProjectKey(plUiStringView sProjectPath, plUiStringView sName);

    /// Reads every value under the Qt Workbench's registry key. Returns false when there is none.
    bool Read(plUiArray<Value>& out_values);

    /// Reads a QSettings text value: "true"/"false" and numbers come back as their text, and "@Invalid()" as empty.
    plUiString Unquote(plUiStringView sValue);
}
