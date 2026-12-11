// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#include "Platform.h"

#include <PlasmaBuildUIModel/Text.h>
#include <UiBase/UiFile.h>
#include <UiBase/UiString.h>
#include <UiBase/UiWindows.h>

#include <algorithm>
#include <cstdio>


namespace PlasmaBuild::Workbench::Platform
{
    bool SystemUsesLightTheme()
    {
        DWORD uiValue = 0;
        DWORD uiSize = sizeof(uiValue);
        const LSTATUS status = RegGetValueW(HKEY_CURRENT_USER, L"Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize", L"AppsUseLightTheme",
            RRF_RT_REG_DWORD, nullptr, &uiValue, &uiSize);
        return status == ERROR_SUCCESS && uiValue != 0;
    }

    plUiString HostName()
    {
        wchar_t szName[MAX_COMPUTERNAME_LENGTH + 1] = {};
        DWORD uiLength = MAX_COMPUTERNAME_LENGTH + 1;
        if (!GetComputerNameW(szName, &uiLength))
        {
            return "This PC";
        }

        return plUiUtf8::FromWide(szName);
    }

    plUiString LocalIsoTime()
    {
        SYSTEMTIME time;
        GetLocalTime(&time);
        return plUiString8::Format("{:04}-{:02}-{:02}T{:02}:{:02}:{:02}", time.wYear, time.wMonth, time.wDay, time.wHour, time.wMinute, time.wSecond);
    }

    double SecondsSince(plUiStringView sIsoLocalTime)
    {
        SYSTEMTIME then = {};
        plUiString text(sIsoLocalTime);
        int iYear = 0, iMonth = 0, iDay = 0, iHour = 0, iMinute = 0, iSecond = 0;
        if (sscanf_s(text.data(), "%d-%d-%dT%d:%d:%d", &iYear, &iMonth, &iDay, &iHour, &iMinute, &iSecond) < 5)
        {
            return -1.0;
        }

        then.wYear = static_cast<WORD>(iYear);
        then.wMonth = static_cast<WORD>(iMonth);
        then.wDay = static_cast<WORD>(iDay);
        then.wHour = static_cast<WORD>(iHour);
        then.wMinute = static_cast<WORD>(iMinute);
        then.wSecond = static_cast<WORD>(iSecond);

        SYSTEMTIME now;
        GetLocalTime(&now);
        FILETIME thenFile, nowFile;
        if (!SystemTimeToFileTime(&then, &thenFile) || !SystemTimeToFileTime(&now, &nowFile))
        {
            return -1.0;
        }

        const std::uint64_t uiThen = (static_cast<std::uint64_t>(thenFile.dwHighDateTime) << 32) | thenFile.dwLowDateTime;
        const std::uint64_t uiNow = (static_cast<std::uint64_t>(nowFile.dwHighDateTime) << 32) | nowFile.dwLowDateTime;
        return uiNow >= uiThen ? static_cast<double>(uiNow - uiThen) / 1.0e7 : 0.0;
    }

    bool LaunchDetached(plUiStringView sCommandLine, plUiStringView sWorkingDirectory)
    {
        // CreateProcessW may write to the command line, so it gets a copy of its own.
        std::wstring buffer = plUiUtf8::ToWide(sCommandLine);
        const std::wstring workingDirectory = plUiUtf8::ToWide(sWorkingDirectory);
        STARTUPINFOW startup = {};
        startup.cb = sizeof(startup);
        PROCESS_INFORMATION process = {};
        if (!CreateProcessW(nullptr, buffer.data(), nullptr, nullptr, FALSE, CREATE_NO_WINDOW | DETACHED_PROCESS, nullptr,
                sWorkingDirectory.empty() ? nullptr : workingDirectory.c_str(), &startup, &process))
        {
            return false;
        }

        CloseHandle(process.hThread);
        CloseHandle(process.hProcess);
        return true;
    }

    void FlashTaskbar(void* pWindowHandle)
    {
        if (pWindowHandle == nullptr)
        {
            return;
        }

        FLASHWINFO info = {};
        info.cbSize = sizeof(info);
        info.hwnd = static_cast<HWND>(pWindowHandle);
        info.dwFlags = FLASHW_TRAY | FLASHW_TIMERNOFG;
        FlashWindowEx(&info);
    }

    std::uint64_t FileWriteTime(plUiStringView sPath)
    {
        WIN32_FILE_ATTRIBUTE_DATA data = {};
        if (!GetFileAttributesExW(plUiUtf8::ToWide(sPath).c_str(), GetFileExInfoStandard, &data))
        {
            return 0;
        }

        return (static_cast<std::uint64_t>(data.ftLastWriteTime.dwHighDateTime) << 32) | data.ftLastWriteTime.dwLowDateTime;
    }

    std::uint64_t NowFileTime()
    {
        FILETIME now = {};
        GetSystemTimeAsFileTime(&now);
        return (static_cast<std::uint64_t>(now.dwHighDateTime) << 32) | now.dwLowDateTime;
    }

    namespace
    {
        void List(plUiStringView sFolder, plUiArray<plUiString>& out_names, plUiArray<bool>& out_isFolder, bool bFoldersOnly)
        {
            out_names.clear();
            out_isFolder.clear();
            const plUiString pattern = plUiString8::Concat(sFolder, "/*");
            WIN32_FIND_DATAW data;
            HANDLE hFind = FindFirstFileW(plUiUtf8::ToWide(pattern).c_str(), &data);
            if (hFind == INVALID_HANDLE_VALUE)
            {
                return;
            }

            plUiArray<plUiString> folders;
            plUiArray<plUiString> files;
            do
            {
                const plUiString sName = plUiUtf8::FromWide(data.cFileName);
                if (sName == "." || sName == ".." || (data.dwFileAttributes & FILE_ATTRIBUTE_HIDDEN) != 0)
                {
                    continue;
                }

                if ((data.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) != 0)
                {
                    folders.push_back(sName);
                }
                else if (!bFoldersOnly)
                {
                    files.push_back(sName);
                }
            } while (FindNextFileW(hFind, &data));

            FindClose(hFind);
            auto byName = [](const plUiString& a, const plUiString& b)
            { return plUiString8::CompareNoCase(a, b) < 0; };
            std::sort(folders.begin(), folders.end(), byName);
            std::sort(files.begin(), files.end(), byName);
            for (const plUiString& sName : folders)
            {
                out_names.push_back(sName);
                out_isFolder.push_back(true);
            }

            for (const plUiString& sName : files)
            {
                out_names.push_back(sName);
                out_isFolder.push_back(false);
            }
        }
    }

    void ListFolders(plUiStringView sFolder, plUiArray<plUiString>& out_names)
    {
        plUiArray<bool> isFolder;
        List(sFolder, out_names, isFolder, true);
    }

    void ListFolder(plUiStringView sFolder, plUiArray<plUiString>& out_names, plUiArray<bool>& out_isFolder)
    {
        List(sFolder, out_names, out_isFolder, false);
    }

    plUiString FindRider()
    {
        wchar_t szFound[MAX_PATH] = {};
        if (SearchPathW(nullptr, L"rider64.exe", nullptr, MAX_PATH, szFound, nullptr) > 0)
        {
            return plUiUtf8::FromWide(szFound);
        }

        // Toolbox and the standalone installer put each version in its own folder; the newest name sorts last.
        plUiArray<plUiString> roots;
        const plUiString sLocal(plUiEnvironment::GetVariable("LOCALAPPDATA"));
        const plUiString sProgramFiles(plUiEnvironment::GetVariable("ProgramFiles"));
        if (!sLocal.empty())
        {
            roots.push_back(plUiString8::Concat(sLocal, "/JetBrains/Installations"));
            roots.push_back(plUiString8::Concat(sLocal, "/JetBrains/Toolbox/apps/Rider"));
        }

        if (!sProgramFiles.empty())
        {
            roots.push_back(plUiString8::Concat(sProgramFiles, "/JetBrains"));
        }

        plUiString sBest;
        for (const plUiString& sRoot : roots)
        {
            plUiArray<plUiString> folders;
            ListFolders(sRoot, folders);
            for (const plUiString& sFolder : folders)
            {
                const plUiString candidate = plUiString8::Concat(sRoot, "/", sFolder, "/bin/rider64.exe");
                if (FileWriteTime(candidate) != 0 && (sBest.empty() || plUiString8::CompareNoCase(candidate, sBest) > 0))
                {
                    sBest = candidate;
                }
            }
        }

        return sBest;
    }
}
