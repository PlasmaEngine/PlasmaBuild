// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#include "Resource.h"
#include "Workbench.h"

#include <PlasmaBuildUIModel/Text.h>
#include <UiApp/UiApp.h>
#include <UiBackendDX12/UiBackendDX12.h>
#include <UiBase/UiFile.h>
#include <UiBase/UiMath.h>
#include <UiBase/UiString.h>
#include <UiBase/UiTime.h>

#include <thread>

using namespace PlasmaBuild::Workbench;

namespace PlasmaBuild::Workbench
{
    bool ParseOptions(plUiSpan<const char* const> arguments, Options& out_options)
    {
        for (std::uint32_t i = 0; i < arguments.size(); ++i)
        {
            const plUiStringView sArgument = arguments[i];
            auto value = [&](plUiString& out_sValue) -> bool
            {
                if (i + 1 >= arguments.size())
                {
                    out_options.m_sError = plUiString8::Format("{} needs a value.", sArgument);
                    return false;
                }

                out_sValue = arguments[++i];
                return true;
            };

            auto number = [&](std::uint32_t& out_uiValue) -> bool
            {
                plUiString sValue;
                if (!value(sValue))
                    return false;
                if (!Text::ParseUInt(sValue, out_uiValue))
                {
                    out_options.m_sError = plUiString8::Format("{} needs a number.", sArgument);
                    return false;
                }

                return true;
            };

            bool bOk = true;
            if (sArgument == "--settings")
                bOk = value(out_options.m_sSettingsFolder);
            else if (sArgument == "--theme")
                bOk = value(out_options.m_sTheme);
            else if (sArgument == "--screen")
                bOk = value(out_options.m_sScreen);
            else if (sArgument == "--select")
                bOk = value(out_options.m_sSelect);
            else if (sArgument == "--show")
                bOk = value(out_options.m_sShow);
            else if (sArgument == "--run")
                bOk = value(out_options.m_sRun);
            else if (sArgument == "--replay")
                bOk = value(out_options.m_sReplay);
            else if (sArgument == "--coordinator-status")
                bOk = value(out_options.m_sCoordinatorStatus);
            else if (sArgument == "--pace")
                bOk = number(out_options.m_uiPaceMs);
            else if (sArgument == "--screenshot")
                bOk = value(out_options.m_sScreenshot);
            else if (sArgument == "--after")
                bOk = number(out_options.m_uiAfterMs);
            else if (sArgument == "--size")
            {
                plUiString sSize;
                bOk = value(sSize);
                std::uint32_t uiWidth = 0, uiHeight = 0;
                const plUiStringView sSizeView(sSize);
                const std::size_t uiX = sSizeView.find('x');
                const char* pWidthEnd = nullptr;
                const char* pHeightEnd = nullptr;
                if (bOk && (uiX == plUiStringView::npos || !Text::ParseUInt(sSizeView.substr(0, uiX), uiWidth, &pWidthEnd) ||
                               pWidthEnd != sSizeView.data() + uiX || !Text::ParseUInt(sSizeView.substr(uiX + 1), uiHeight, &pHeightEnd) ||
                               pHeightEnd != sSizeView.data() + sSizeView.size() || uiWidth < 320 || uiHeight < 240))
                {
                    out_options.m_sError = "--size needs WIDTHxHEIGHT, for example 1440x900.";
                    bOk = false;
                }

                out_options.m_Size = plUiSizeU32(uiWidth, uiHeight);
            }
            else if (sArgument == "--help" || sArgument == "-h" || sArgument == "/?")
                out_options.m_bHelp = true;
            else if (sArgument.starts_with("-"))
            {
                out_options.m_sError = plUiString8::Format("Unknown option {}.", sArgument);
                bOk = false;
            }
            else
                out_options.m_sProject = sArgument;

            if (!bOk)
            {
                return false;
            }
        }

        return true;
    }
}

namespace
{
    constexpr const char* kUsage =
        "PlasmaBuildUI [project folder] [options]\n\n"
        "  --settings <folder>   Keep settings in this folder instead of the usual place.\n"
        "  --theme <name>        dark, light or system.\n"
        "  --screen <name>       build, project, coordinator, settings or start.\n"
        "  --select <name>       Select this workspace, target or module on the Project screen.\n"
        "  --show <name>         ide, generate, generating, newmodule, newtarget, newworkspace, newproject, palette, problems, actions, output or history.\n"
        "  --run <operation>     build, rebuild, clean or generate (what the Project files sheet has ticked).\n"
        "  --replay <file>       Show a saved build log as if it were running.\n"
        "  --pace <ms>           Milliseconds between the lines of a replayed log (4).\n"
        "  --screenshot <file>   Save a PNG picture of the window without showing it, then quit.\n"
        "  --after <ms>          Take the picture this long after the rules are read.\n"
        "  --size <WxH>          The picture size (1440x900).\n";

    std::uint32_t Crc32(const std::uint8_t* pData, std::uint32_t uiSize, std::uint32_t uiCrc = 0)
    {
        static std::uint32_t s_Table[256] = {};
        if (s_Table[1] == 0)
        {
            for (std::uint32_t n = 0; n < 256; ++n)
            {
                std::uint32_t c = n;
                for (int k = 0; k < 8; ++k)
                    c = (c & 1) ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                s_Table[n] = c;
            }
        }

        uiCrc = ~uiCrc;
        for (std::uint32_t i = 0; i < uiSize; ++i)
            uiCrc = s_Table[(uiCrc ^ pData[i]) & 0xFF] ^ (uiCrc >> 8);
        return ~uiCrc;
    }

    void PutBigEndian(plUiArray<std::uint8_t>& ref_out, std::uint32_t uiValue)
    {
        ref_out.push_back(static_cast<std::uint8_t>(uiValue >> 24));
        ref_out.push_back(static_cast<std::uint8_t>(uiValue >> 16));
        ref_out.push_back(static_cast<std::uint8_t>(uiValue >> 8));
        ref_out.push_back(static_cast<std::uint8_t>(uiValue));
    }

    void PutChunk(plUiArray<std::uint8_t>& ref_out, const char* szType, const plUiArray<std::uint8_t>& data)
    {
        PutBigEndian(ref_out, static_cast<std::uint32_t>(data.size()));
        const std::size_t uiStart = ref_out.size();
        for (int i = 0; i < 4; ++i)
            ref_out.push_back(static_cast<std::uint8_t>(szType[i]));
        plUiAppend(ref_out, data);
        PutBigEndian(ref_out, Crc32(ref_out.data() + uiStart, static_cast<std::uint32_t>(ref_out.size() - uiStart)));
    }

    /// Writes an RGB PNG with stored (uncompressed) deflate blocks: no compression library needed, and the files are
    /// only CI artefacts.
    bool WritePng(plUiStringView sPath, const plUiReadbackImage& image)
    {
        if (!image.IsValid())
            return false;

        plUiArray<std::uint8_t> raw;
        raw.reserve(image.m_uiHeight * (image.m_uiWidth * 3 + 1));
        for (std::uint32_t y = 0; y < image.m_uiHeight; ++y)
        {
            raw.push_back(0);
            for (std::uint32_t x = 0; x < image.m_uiWidth; ++x)
            {
                const std::uint8_t* pPixel = &image.m_Pixels[(y * image.m_uiWidth + x) * 4];
                raw.push_back(pPixel[0]);
                raw.push_back(pPixel[1]);
                raw.push_back(pPixel[2]);
            }
        }

        plUiArray<std::uint8_t> zlib;
        zlib.push_back(0x78);
        zlib.push_back(0x01);
        std::uint32_t a = 1, b = 0;
        for (std::uint8_t uiByte : raw)
        {
            a = (a + uiByte) % 65521;
            b = (b + a) % 65521;
        }

        for (std::uint32_t uiOffset = 0; uiOffset < raw.size();)
        {
            const std::uint32_t uiBlock = plUiMath::Min<std::uint32_t>(65535, static_cast<std::uint32_t>(raw.size()) - uiOffset);
            const bool bLast = uiOffset + uiBlock == raw.size();
            zlib.push_back(bLast ? 1 : 0);
            zlib.push_back(static_cast<std::uint8_t>(uiBlock));
            zlib.push_back(static_cast<std::uint8_t>(uiBlock >> 8));
            zlib.push_back(static_cast<std::uint8_t>(~uiBlock));
            zlib.push_back(static_cast<std::uint8_t>(~uiBlock >> 8));
            plUiAppend(zlib, plUiSpan<const std::uint8_t>(raw.data() + uiOffset, uiBlock));
            uiOffset += uiBlock;
        }

        PutBigEndian(zlib, (b << 16) | a);

        plUiArray<std::uint8_t> png;
        for (std::uint8_t uiByte : {std::uint8_t(0x89), std::uint8_t(0x50), std::uint8_t(0x4E), std::uint8_t(0x47), std::uint8_t(0x0D), std::uint8_t(0x0A), std::uint8_t(0x1A), std::uint8_t(0x0A)})
            png.push_back(uiByte);

        plUiArray<std::uint8_t> header;
        PutBigEndian(header, image.m_uiWidth);
        PutBigEndian(header, image.m_uiHeight);
        for (std::uint8_t uiByte : {std::uint8_t(8), std::uint8_t(2), std::uint8_t(0), std::uint8_t(0), std::uint8_t(0)})
            header.push_back(uiByte);

        PutChunk(png, "IHDR", header);
        PutChunk(png, "IDAT", zlib);
        PutChunk(png, "IEND", plUiArray<std::uint8_t>());

        return plUiFile::WriteBytes(sPath, png.data(), png.size()).Succeeded();
    }

    /// Renders without a window until the Workbench has settled (rules read, replay done), waits --after, and saves the
    /// picture. Returns the exit code.
    int TakeScreenshot(plUiApp& ref_app, Workbench& ref_workbench, const Options& options)
    {
        const plUiSwapChainId swapChain = ref_app.GetBackend().CreateSwapChain(nullptr, options.m_Size, false);
        if (swapChain == plUiInvalidSwapChainId)
        {
            return 3;
        }

        plUiInputState input;
        input.m_bWindowFocused = true;
        const plUiApp::FrameCallback onFrame = std::bind_front(&Workbench::Draw, &ref_workbench);

        const plUiTimePoint start = plUiTime::Now();
        std::optional<plUiTimePoint> settled;
        while (plUiTime::ToSeconds(plUiTime::Now() - start) < 60.0)
        {
            ref_app.GetTaskQueue().RunPending();
            ref_workbench.Tick();
            ref_app.RenderFrame(swapChain, options.m_Size, 1.0f, input, onFrame).IgnoreResult();

            if (ref_workbench.IsSettled())
            {
                if (!settled)
                    settled = plUiTime::Now();
                if (plUiTime::ToMilliseconds(plUiTime::Now() - *settled) >= options.m_uiAfterMs + 100.0)
                    break;
            }
            else
            {
                settled.reset();
            }

            std::this_thread::sleep_for(std::chrono::milliseconds(15));
        }

        // Two more frames, so popups opened during the last one are laid out.
        ref_app.RenderFrame(swapChain, options.m_Size, 1.0f, input, onFrame).IgnoreResult();
        ref_app.RenderFrame(swapChain, options.m_Size, 1.0f, input, onFrame).IgnoreResult();

        plUiReadbackImage image;
        if (ref_app.GetBackend().ReadbackSwapChain(swapChain, image).Failed() || !WritePng(options.m_sScreenshot, image))
        {
            return 4;
        }

        return 0;
    }
}

int main(int iArgs, const char** pArgs)
{
    Options options;
    if (!ParseOptions(plUiSpan<const char* const>(pArgs + 1, static_cast<std::uint32_t>(iArgs - 1)), options) || options.m_bHelp)
    {
        if (!options.m_sError.empty())
        {
            fprintf(stderr, "%s\n\n", options.m_sError.data());
        }

        fprintf(options.m_bHelp ? stdout : stderr, "%s", kUsage);
        return options.m_bHelp ? 0 : 2;
    }

    int iExitCode = 1;
    {
        const bool bHeadless = !options.m_sScreenshot.empty();

        plUiAppDesc desc;
        desc.m_sTitle = "PlasmaBuild Workbench";
        desc.m_sAppName = "PlasmaBuildUI";
        desc.m_Size = bHeadless ? options.m_Size : plUiSizeU32(1500, 920);
        desc.m_MinSize = plUiSizeU32(1120, 700);
        desc.m_uiIconResourceId = IDI_PLASMABUILD;
        desc.m_bHeadless = bHeadless;
        desc.m_bRestoreWindowPlacement = !bHeadless;

        plUiApp app;
        if (app.Startup(desc).Succeeded())
        {
            Workbench workbench(app, options);
            workbench.Start();
            iExitCode = bHeadless ? TakeScreenshot(app, workbench, options) : app.Run(std::bind_front(&Workbench::Draw, &workbench));
        }

        app.Shutdown();
    }
    return iExitCode;
}
