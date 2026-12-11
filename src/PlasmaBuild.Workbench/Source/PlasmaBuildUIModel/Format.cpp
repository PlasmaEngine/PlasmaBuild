// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#include <PlasmaBuildUIModel/Format.h>

#include <UiBase/UiMath.h>
#include <UiBase/UiString.h>

namespace PlasmaBuild::Workbench::Format
{
    plUiString Duration(double fMilliseconds)
    {
        plUiString result;
        if (fMilliseconds < 0.0)
        {
            fMilliseconds = 0.0;
        }

        if (fMilliseconds < 1000.0)
        {
            result = plUiString8::Format("{} ms", static_cast<std::int64_t>(fMilliseconds + 0.5));
            return result;
        }

        const double fSeconds = fMilliseconds / 1000.0;
        if (fSeconds < 60.0)
        {
            result = plUiString8::Format("{:.1f} s", fSeconds);
            return result;
        }

        const std::int64_t iTotalSeconds = static_cast<std::int64_t>(fSeconds + 0.5);
        if (iTotalSeconds < 3600)
        {
            result = plUiString8::Format("{} min {} s", iTotalSeconds / 60, iTotalSeconds % 60);
            return result;
        }

        result = plUiString8::Format("{} h {} min", iTotalSeconds / 3600, (iTotalSeconds % 3600) / 60);
        return result;
    }

    plUiString Bytes(std::uint64_t uiBytes)
    {
        static constexpr const char* kUnits[] = {"B", "KB", "MB", "GB", "TB"};

        plUiString result;
        double fValue = static_cast<double>(uiBytes);
        std::uint32_t uiUnit = 0;
        while (fValue >= 1024.0 && uiUnit + 1 < PLUI_ARRAY_SIZE(kUnits))
        {
            fValue /= 1024.0;
            ++uiUnit;
        }

        if (uiUnit == 0)
        {
            result = plUiString8::Format("{} B", uiBytes);
        }
        else if (fValue < 10.0)
        {
            result = plUiString8::Format("{:.1f} {}", fValue, kUnits[uiUnit]);
        }
        else
        {
            result = plUiString8::Format("{} {}", static_cast<std::int64_t>(fValue + 0.5), kUnits[uiUnit]);
        }

        return result;
    }

    plUiString Count(std::uint64_t uiCount, plUiStringView sSingular, plUiStringView sPlural)
    {
        plUiString result;
        result = plUiString8::Format("{} {}", uiCount, uiCount == 1 ? sSingular : sPlural);
        return result;
    }

    plUiString Ago(double fSecondsAgo, std::uint32_t uiDay, std::uint32_t uiMonth)
    {
        static constexpr const char* kMonths[] = {"Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"};

        plUiString result;
        if (fSecondsAgo < 45.0)
        {
            result = "just now";
        }
        else if (fSecondsAgo < 3600.0)
        {
            const std::uint64_t uiMinutes = plUiMath::Max<std::uint64_t>(1, static_cast<std::uint64_t>(fSecondsAgo / 60.0 + 0.5));
            result = plUiString8::Format("{} ago", Count(uiMinutes, "minute", "minutes"));
        }
        else if (fSecondsAgo < 86400.0)
        {
            const std::uint64_t uiHours = static_cast<std::uint64_t>(fSecondsAgo / 3600.0 + 0.5);
            result = plUiString8::Format("{} ago", Count(uiHours, "hour", "hours"));
        }
        else if (fSecondsAgo < 2.0 * 86400.0)
        {
            result = "yesterday";
        }
        else
        {
            result = plUiString8::Format("{} {}", uiDay, kMonths[(uiMonth + 11) % 12]);
        }

        return result;
    }
}
