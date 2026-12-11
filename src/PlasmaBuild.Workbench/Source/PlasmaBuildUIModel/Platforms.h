// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#pragma once

#include <UiBase/UiString.h>

namespace PlasmaBuild::Workbench
{
    /// One platform as `plasmabuild platforms list --json` reports it.
    struct PlatformInfo
    {
        plUiString m_sName;
        plUiString m_sDisplayName;
        plUiString m_sDefaultArchitecture;
        plUiArray<plUiString> m_Architectures;
        bool m_bIsHost = false;
        plUiString m_sSdkStatus; ///< "found" when the SDK is installed
        plUiString m_sSdkVersion;
        plUiString m_sSdkMessage;

        bool HasSdk() const { return m_sSdkStatus == "found"; }

        /// "SDK 10.0.26100", "SDK found" or "SDK not found", for the platform menu.
        plUiString SdkNote() const;
    };

    /// Reads the platform list. Returns false when the text holds no platform list.
    bool ReadPlatforms(plUiStringView sJson, plUiArray<PlatformInfo>& out_platforms);

    const PlatformInfo* FindPlatform(const plUiArray<PlatformInfo>& platforms, plUiStringView sName);
}
