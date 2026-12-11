// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#include <PlasmaBuildUIModel/QtSettingsImport.h>

#include <UiBase/UiMath.h>
#include <UiBase/UiString.h>
#include <UiBase/UiWindows.h>

#include <bcrypt.h>

namespace PlasmaBuild::Workbench::QtSettings
{
    namespace
    {
        bool Sha1(plUiStringView sText, std::uint8_t (&out_digest)[20])
        {
            BCRYPT_ALG_HANDLE hAlgorithm = nullptr;
            if (!BCRYPT_SUCCESS(BCryptOpenAlgorithmProvider(&hAlgorithm, BCRYPT_SHA1_ALGORITHM, nullptr, 0)))
            {
                return false;
            }

            const NTSTATUS status = BCryptHash(hAlgorithm, nullptr, 0, reinterpret_cast<PUCHAR>(const_cast<char*>(sText.data())),
                static_cast<ULONG>(sText.size()), out_digest, sizeof(out_digest));
            BCryptCloseAlgorithmProvider(hAlgorithm, 0);
            return BCRYPT_SUCCESS(status);
        }

        plUiString ToUtf8(const wchar_t* szText, size_t uiLength)
        {
            return plUiUtf8::FromWide(std::wstring_view(szText, uiLength));
        }

        void ReadKey(HKEY hKey, plUiStringView sPrefix, plUiArray<Value>& out_values)
        {
            DWORD uiValueCount = 0;
            DWORD uiMaxNameLength = 0;
            DWORD uiMaxDataBytes = 0;
            DWORD uiSubKeyCount = 0;
            DWORD uiMaxSubKeyLength = 0;
            if (RegQueryInfoKeyW(hKey, nullptr, nullptr, nullptr, &uiSubKeyCount, &uiMaxSubKeyLength, nullptr, &uiValueCount, &uiMaxNameLength, &uiMaxDataBytes, nullptr, nullptr) != ERROR_SUCCESS)
            {
                return;
            }

            plUiArray<wchar_t> name;
            name.resize(plUiMath::Max<std::uint32_t>(uiMaxNameLength, uiMaxSubKeyLength) + 2);
            plUiArray<std::uint8_t> data;
            data.resize(uiMaxDataBytes + 4);

            for (DWORD i = 0; i < uiValueCount; ++i)
            {
                DWORD uiNameLength = static_cast<DWORD>(name.size());
                DWORD uiDataBytes = static_cast<DWORD>(data.size()) - 4;
                DWORD uiType = 0;
                if (RegEnumValueW(hKey, i, name.data(), &uiNameLength, nullptr, &uiType, data.data(), &uiDataBytes) != ERROR_SUCCESS)
                {
                    continue;
                }

                // Terminate the data, in case the stored string was not.
                data[uiDataBytes] = 0;
                data[uiDataBytes + 1] = 0;
                data[uiDataBytes + 2] = 0;
                data[uiDataBytes + 3] = 0;

                Value value;
                plUiString key(plUiString8::Concat(sPrefix, ToUtf8(name.data(), uiNameLength)));
                value.m_sKey = key;

                const wchar_t* szData = reinterpret_cast<const wchar_t*>(data.data());
                switch (uiType)
                {
                    case REG_SZ:
                    case REG_EXPAND_SZ:
                        value.m_Values.push_back(Unquote(ToUtf8(szData, wcsnlen(szData, uiDataBytes / sizeof(wchar_t)))));
                        break;

                    case REG_MULTI_SZ:
                    {
                        const size_t uiChars = uiDataBytes / sizeof(wchar_t);
                        size_t uiStart = 0;
                        while (uiStart < uiChars && szData[uiStart] != 0)
                        {
                            const size_t uiLength = wcsnlen(szData + uiStart, uiChars - uiStart);
                            value.m_Values.push_back(Unquote(ToUtf8(szData + uiStart, uiLength)));
                            uiStart += uiLength + 1;
                        }

                        break;
                    }

                    case REG_DWORD:
                    {
                        plUiString number;
                        number = plUiString8::Format("{}", *reinterpret_cast<const std::uint32_t*>(data.data()));
                        value.m_Values.push_back(number);
                        break;
                    }

                    case REG_QWORD:
                    {
                        plUiString number;
                        number = plUiString8::Format("{}", *reinterpret_cast<const std::uint64_t*>(data.data()));
                        value.m_Values.push_back(number);
                        break;
                    }

                    default:
                        // Binary values (the window geometry) are Qt's own format and are not carried over.
                        continue;
                }

                out_values.push_back(std::move(value));
            }

            for (DWORD i = 0; i < uiSubKeyCount; ++i)
            {
                DWORD uiNameLength = static_cast<DWORD>(name.size());
                if (RegEnumKeyExW(hKey, i, name.data(), &uiNameLength, nullptr, nullptr, nullptr, nullptr) != ERROR_SUCCESS)
                {
                    continue;
                }

                HKEY hSubKey = nullptr;
                if (RegOpenKeyExW(hKey, name.data(), 0, KEY_READ, &hSubKey) != ERROR_SUCCESS)
                {
                    continue;
                }

                const plUiString prefix(plUiString8::Concat(sPrefix, ToUtf8(name.data(), uiNameLength), "/"));
                ReadKey(hSubKey, prefix, out_values);
                RegCloseKey(hSubKey);
            }
        }
    }

    plUiString ProjectKey(plUiStringView sProjectPath, plUiStringView sName)
    {
        // Qt lower-cases the path with Unicode rules before hashing it, so non-ASCII capitals must be lowered too.
        std::wstring wide = plUiUtf8::ToWide(sProjectPath);
        if (!wide.empty())
            LCMapStringEx(LOCALE_NAME_INVARIANT, LCMAP_LOWERCASE, wide.data(), static_cast<int>(wide.size()), wide.data(),
                static_cast<int>(wide.size()), nullptr, nullptr, 0);
        const plUiString lower = plUiUtf8::FromWide(wide);

        std::uint8_t digest[20] = {};
        Sha1(lower, digest);

        static constexpr char kHex[] = "0123456789abcdef";
        plUiString key("projects/");
        for (std::uint32_t i = 0; i < 8; ++i)
        {
            const char pair[3] = {kHex[digest[i] >> 4], kHex[digest[i] & 0xF], 0};
            key += pair;
        }

        key += plUiString8::Concat("/", sName);
        return key;
    }

    bool Read(plUiArray<Value>& out_values)
    {
        out_values.clear();
        HKEY hKey = nullptr;
        if (RegOpenKeyExW(HKEY_CURRENT_USER, plUiUtf8::ToWide(kRegistryKey).c_str(), 0, KEY_READ, &hKey) != ERROR_SUCCESS)
        {
            return false;
        }

        ReadKey(hKey, "", out_values);
        RegCloseKey(hKey);
        return true;
    }

    plUiString Unquote(plUiStringView sValue)
    {
        // QSettings writes values it cannot store as plain text with an @Type(...) wrapper, and escapes a leading @ as @@.
        if (sValue == "@Invalid()")
        {
            return {};
        }

        if (sValue.starts_with("@@"))
        {
            return plUiString(sValue.substr(1));
        }

        return plUiString(sValue);
    }
}
