// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#include <PlasmaBuildUIModel/Json.h>
#include <PlasmaBuildUIModel/Platforms.h>
#include <UiBase/UiString.h>

namespace PlasmaBuild::Workbench
{
    plUiString PlatformInfo::SdkNote() const
    {
        if (!HasSdk())
        {
            return "SDK not found";
        }

        if (m_sSdkVersion.empty())
        {
            return "SDK found";
        }

        plUiString note;
        note = plUiString8::Format("SDK {}", m_sSdkVersion);
        return note;
    }

    bool ReadPlatforms(plUiStringView sJson, plUiArray<PlatformInfo>& out_platforms)
    {
        out_platforms.clear();

        plUiJsonValue root;
        if (!Json::ParseObject(sJson, root))
        {
            return false;
        }

        const plUiJsonValue::ArrayType* pPlatforms = Json::Array(root, "platforms");
        if (pPlatforms == nullptr)
        {
            return false;
        }

        for (const plUiJsonValue& value : *pPlatforms)
        {
            if (!value.IsObject())
            {
                continue;
            }

            const plUiJsonValue& json = value;
            PlatformInfo& platform = out_platforms.emplace_back();
            platform.m_sName = Json::String(json, "name");
            platform.m_sDisplayName = Json::String(json, "displayName", platform.m_sName);
            platform.m_sDefaultArchitecture = Json::String(json, "defaultArchitecture");
            Json::StringList(json, "architectures", platform.m_Architectures);
            platform.m_bIsHost = Json::Bool(json, "isHost");

            if (const plUiJsonValue* pSdk = Json::Object(json, "sdk"))
            {
                platform.m_sSdkStatus = Json::String(*pSdk, "status");
                platform.m_sSdkVersion = Json::String(*pSdk, "version");
                platform.m_sSdkMessage = Json::String(*pSdk, "message");
            }
        }

        return true;
    }

    const PlatformInfo* FindPlatform(const plUiArray<PlatformInfo>& platforms, plUiStringView sName)
    {
        for (const PlatformInfo& platform : platforms)
        {
            if (plUiString8::IsEqualNoCase(plUiStringView(platform.m_sName), sName))
            {
                return &platform;
            }
        }

        return nullptr;
    }
}
