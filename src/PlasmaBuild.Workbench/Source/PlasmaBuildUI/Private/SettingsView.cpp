// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#include "Icons.h"

#include "Kit.h"
#include "Platform.h"
#include "Workbench.h"

#include <PlasmaBuildUIModel/Text.h>
#include <UiBase/UiFile.h>
#include <UiBase/UiMath.h>
#include <UiBase/UiString.h>
#include <UiPlatformWin32/UiPlatformShell.h>

#include <thread>

namespace PlasmaBuild::Workbench
{
    namespace
    {
        constexpr float kPad = 40.0f;
        constexpr float kColumn = 720.0f;

        float Heading(plUiContext& ref_ui, const Palette& p, float x, float y, float fWidth, plUiStringView sText)
        {
            ref_ui.Label(plUiFontSlot::SemiBold, plUiRect(x, y, fWidth, 24.0f), sText, 16.0f, p.m_Ink);
            ref_ui.HLine(x, y + 32.0f, fWidth, p.m_Line);
            return 48.0f;
        }

        float Help(plUiContext& ref_ui, const Palette& p, float x, float y, float fWidth, plUiStringView sText, const plUiColor8* pColor = nullptr)
        {
            ref_ui.Label(plUiFontSlot::Body, plUiRect(x, y, fWidth, 36.0f), sText, 12.5f, pColor != nullptr ? *pColor : p.m_InkMuted, plUiTextHAlign::Left,
                plUiTextVAlign::Top, true);
            return ref_ui.MeasureTextWidth(plUiFontSlot::Body, sText, 12.5f) > fWidth ? 38.0f : 22.0f;
        }
    }

    void Workbench::DrawSettings(plUiContext& ref_ui, const plUiRect& rect)
    {
        const Palette& p = m_Palette;
        const float fTop = Kit::BeginScroll(ref_ui, ref_ui.GetId("scroll.settings"), rect, m_fSettingsContent, m_vSettingsScroll);
        const float x = rect.x + kPad;
        const float fWidth = plUiMath::Min(kColumn, rect.width - 2.0f * kPad);
        float y = fTop + 28.0f;

        ref_ui.Label(plUiFontSlot::SemiBold, plUiRect(x, y, fWidth, 36.0f), "Settings", 26.0f, p.m_Ink);
        y += 40.0f;
        ref_ui.Label(plUiFontSlot::Body, plUiRect(x, y, fWidth, 20.0f), "Changes are saved as you make them.", 14.0f, p.m_InkSoft);
        y += 46.0f;

        plUiAppSettings& settings = m_App.GetSettings();

        // Appearance
        y += Heading(ref_ui, p, x, y, fWidth, "Appearance");
        {
            const char* themes[] = {"Dark", "Light", "Match the system"};
            std::uint32_t uiTheme = m_sThemeSetting == "light" ? 1u : m_sThemeSetting == "system" ? 2u : 0u;
            if (ref_ui.Segmented(ref_ui.GetId("settings.theme"), plUiRect(x, y, 360.0f, 32.0f), plUiSpan(themes), uiTheme))
                SetTheme(uiTheme == 1 ? "light" : uiTheme == 2 ? "system" : "dark");
            y += 58.0f;
        }

        // Building
        y += Heading(ref_ui, p, x, y, fWidth, "Building");
        {
            ref_ui.Label(plUiFontSlot::Body, plUiRect(x, y + 6.0f, 260.0f, 20.0f), "Actions at once on this PC", 14.0f, p.m_Ink);
            double fJobs = m_iJobs;
            plUiSpinBoxOptions options;
            options.m_fMin = 1.0;
            options.m_fMax = 256.0;
            options.m_uiDecimals = 0;
            if (plUiSpinBox::Draw(ref_ui, ref_ui.GetId("settings.jobs"), plUiRect(x + fWidth - 120.0f, y, 120.0f, 32.0f), m_JobsSpin, fJobs, options))
                SetJobs(static_cast<std::int32_t>(fJobs));
            y += 38.0f;
            plUiString help;
            help = plUiString8::Format("How many compile and link actions run at the same time. This PC has {} logical processors.",
                std::thread::hardware_concurrency());
            y += Help(ref_ui, p, x, y, fWidth - 140.0f, help) + 14.0f;

            bool bFollow = m_bFollowBuild;
            if (ref_ui.Checkbox(ref_ui.GetId("settings.follow"), x, y, "Show the Build screen when a build starts", bFollow))
            {
                m_bFollowBuild = bFollow;
                settings.SetBool("followBuild", bFollow);
                settings.SaveIfModified().IgnoreResult();
            }

            y += 28.0f;
            y += Help(ref_ui, p, x + 28.0f, y, fWidth - 28.0f, "Switch it off to stay where you are and watch the progress on the Build button.") + 26.0f;
        }

        // PlasmaBuild CLI
        y += Heading(ref_ui, p, x, y, fWidth, "PlasmaBuild CLI");
        {
            y += Help(ref_ui, p, x, y, fWidth, "The Workbench runs this program to read rules, build and generate project files.") + 8.0f;
            plUiTextEditOptions options;
            options.m_sPlaceholder = "plasmabuild.exe";
            options.m_fFontSize = 13.0f;
            bool bCommitted = false;
            plUiTextEdit::Draw(ref_ui, ref_ui.GetId("settings.cli"), plUiRect(x, y, fWidth - 230.0f, 32.0f), m_CliPathEdit, options, &bCommitted);
            auto useCli = [&](plUiStringView sPath)
            {
                plUiString path(sPath);
                Text::Trim(path, " \"");
                m_sCliPath = path;
                m_CliPathEdit.SetText(path);
                settings.SetString("cliPath", path);
                settings.SaveIfModified().IgnoreResult();
                if (!m_sProjectPath.empty() && plUiFile::ExistsFile(path))
                    RefreshProject();
            };

            if (bCommitted && plUiStringView(m_CliPathEdit.m_sText) != plUiStringView(m_sCliPath))
                useCli(m_CliPathEdit.m_sText);

            if (ref_ui.Button(ref_ui.GetId("settings.browse"), plUiRect(x + fWidth - 220.0f, y, 90.0f, 32.0f), "Browse", plUiButtonStyle::Secondary))
            {
                const plUiFileFilter filters[] = {{"PlasmaBuild CLI", "*.exe;*.dll"}, {"All files", "*.*"}};
                plUiFileDialogDesc desc;
                desc.m_sTitle = "Choose the PlasmaBuild CLI";
                desc.m_Filters = plUiSpan(filters);
                plUiString folder(Text::FileDirectory(m_sCliPath));
                desc.m_sInitialFolder = folder;
                plUiArray<plUiString> paths;
                if (plUiPlatformShell::OpenFileDialog(m_App.GetWindow().GetNativeHandle(), desc, paths) && !paths.empty())
                    useCli(paths[0]);
            }

            if (ref_ui.Button(ref_ui.GetId("settings.find"), plUiRect(x + fWidth - 122.0f, y, 122.0f, 32.0f), "Find it for me", plUiButtonStyle::Secondary))
            {
                settings.SetString("cliPath", "");
                FindCli();
                if (m_sCliPath.empty())
                {
                    Toast("No PlasmaBuild CLI was found beside the Workbench, on PATH or in the usual install folders.", ToastKind::Warning);
                }
                else
                {
                    useCli(plUiString(m_sCliPath));
                    Toast("Found the PlasmaBuild CLI.", ToastKind::Ok);
                }
            }

            y += 40.0f;
            if (m_sCliPath.empty())
                y += Help(ref_ui, p, x, y, fWidth, "Not set. Builds cannot start without it.", &p.m_Warn);
            else if (!plUiFile::ExistsFile(m_sCliPath))
                y += Help(ref_ui, p, x, y, fWidth, "There is no file at this path.", &p.m_Err);
            y += 26.0f;
        }

        // Editor
        y += Heading(ref_ui, p, x, y, fWidth, "Editor command");
        {
            plUiTextEditOptions options;
            options.m_sPlaceholder = "code --goto \"{file}:{line}\"";
            options.m_fFontSize = 13.0f;
            bool bCommitted = false;
            plUiTextEdit::Draw(ref_ui, ref_ui.GetId("settings.editor"), plUiRect(x, y, fWidth, 32.0f), m_EditorEdit, options, &bCommitted);
            if (bCommitted && plUiStringView(m_EditorEdit.m_sText) != plUiStringView(m_sEditorCommand))
            {
                m_sEditorCommand = m_EditorEdit.m_sText;
                settings.SetString("editorCommand", m_sEditorCommand);
                settings.SaveIfModified().IgnoreResult();
            }

            y += 40.0f;
            y += Help(ref_ui, p, x, y, fWidth,
                     "Runs when you open a file or jump to an error. {file} and {line} are filled in. Leave it empty to use whatever Windows opens the file with.") +
                 26.0f;
        }

        // Coordinator
        y += Heading(ref_ui, p, x, y, fWidth, "Coordinator");
        {
            ref_ui.Label(plUiFontSlot::Body, plUiRect(x, y + 6.0f, 120.0f, 20.0f), "Address", 14.0f, p.m_Ink);
            plUiTextEditOptions options;
            options.m_sPlaceholder = "127.0.0.1:5051";
            options.m_fFontSize = 13.0f;
            bool bCommitted = false;
            plUiTextEdit::Draw(ref_ui, ref_ui.GetId("settings.address"), plUiRect(x + 120.0f, y, 280.0f, 32.0f), m_SettingsAddressEdit, options, &bCommitted);
            if (bCommitted && plUiStringView(m_SettingsAddressEdit.m_sText) != plUiStringView(m_sCoordinatorAddress))
            {
                SetCoordinatorAddress(m_SettingsAddressEdit.m_sText);
                ProbeCoordinator();
            }

            y += 40.0f;
            y += Help(ref_ui, p, x, y, fWidth, "Where the Workbench looks for a coordinator, and where distributed builds are sent.") + 26.0f;
        }

        // Keyboard
        y += Heading(ref_ui, p, x, y, fWidth, "Keyboard");
        {
            const char* keys[][2] = {
                {"F7", "Build"},
                {"Ctrl+Shift+B", "Rebuild from scratch"},
                {"Shift+F5", "Cancel what is running"},
                {"F5", "Read the rules again"},
                {"Ctrl+K", "Search targets, modules and commands"},
                {"Ctrl+O", "Open a project"},
                {"Ctrl+Shift+O", "Open in IDE"},
                {"Ctrl+1, Ctrl+2, Ctrl+3", "Go to Build, Project or Coordinator"},
                {"Ctrl+,", "Settings"},
            };

            for (const auto& key : keys)
            {
                ref_ui.Label(plUiFontSlot::Body, plUiRect(x, y, fWidth - 220.0f, 24.0f), key[1], 13.5f, p.m_Ink);
                float kx = x + fWidth;
                plUiString chord(key[0]);
                plUiSmallArray<plUiStringView, 4> parts;
                plUiSplit(chord, parts, {", "});
                for (std::uint32_t i = static_cast<std::uint32_t>(parts.size()); i-- > 0;)
                {
                    const float fKey = ref_ui.MeasureTextWidth(plUiFontSlot::Mono, parts[i], 10.5f) + 10.0f;
                    kx -= fKey;
                    Kit::KeyHint(ref_ui, kx, y + 12.0f, parts[i], p.m_InkSoft);
                    kx -= 8.0f;
                }

                y += 30.0f;
            }

            y += 20.0f;
        }

        plUiString version;
        version = plUiString8::Format("PlasmaBuild Workbench, built with PlasmaUI. CLI: {}", m_sCliPath.empty() ? plUiStringView("not found") : plUiStringView(m_sCliPath));
        y += Help(ref_ui, p, x, y, fWidth, version) + 30.0f;

        m_fSettingsContent = y - fTop;
        Kit::EndScroll(ref_ui);
    }
}
