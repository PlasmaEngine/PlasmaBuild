// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#include "Icons.h"

#include "Kit.h"
#include "Platform.h"
#include "Workbench.h"

#include <PlasmaBuildUIModel/Format.h>
#include <PlasmaBuildUIModel/Text.h>
#include <UiBase/UiFile.h>
#include <UiBase/UiMath.h>
#include <UiBase/UiString.h>
#include <UiPlatformWin32/UiPlatformShell.h>

namespace PlasmaBuild::Workbench
{
    namespace
    {
        constexpr float kSheetWidth = 452.0f;
        constexpr float kWideSheetWidth = 540.0f; // Project files: a name, its files and a status on one row
        constexpr float kPad = 20.0f;
        constexpr float kFooter = 64.0f;
        constexpr float kRow = 50.0f; // a generator in the Project files sheet

        const plUiStringView kModuleTypes[] = {"Runtime", "Editor", "ThirdParty", "Plugin", "Test"};
        const plUiStringView kTargetTypes[] = {"Executable", "SharedLibrary", "StaticLibrary", "HeaderOnly"};

        struct Template
        {
            const char* m_szLabel;
            const char* m_szName;
        };

        const Template kTemplates[] = {
            {"A console application", "console"},
            {"A game", "game"},
            {"A static library", "library"},
            {"Nothing, an empty project", "empty"},
        };

        /// How many lines text takes when wrapped to fWidth: every line of it wraps on its own.
        std::uint32_t WrappedLines(plUiContext& ref_ui, plUiFontSlot slot, plUiStringView sText, float fSize, float fWidth)
        {
            std::uint32_t uiLines = 0;
            const char* szLine = sText.data();
            for (const char* c = szLine; c <= (sText.data() + sText.size()); ++c)
            {
                if (c == (sText.data() + sText.size()) || *c == '\n')
                {
                    const float fLine = ref_ui.MeasureTextWidth(slot, plUiStringView(szLine, c), fSize);
                    uiLines += plUiMath::Max(1u, static_cast<std::uint32_t>(plUiMath::Ceil(fLine / fWidth)));
                    szLine = c + 1;
                }
            }

            return plUiMath::Max(1u, uiLines);
        }

        float Caption(plUiContext& ref_ui, const Palette& p, float x, float y, plUiStringView sText)
        {
            ref_ui.Label(plUiFontSlot::SemiBold, plUiRect(x, y, 400.0f, 20.0f), sText, 13.5f, p.m_Ink);
            return 26.0f;
        }

        /// A mono block of text in a sunken well. Returns its height.
        float CodeBlock(plUiContext& ref_ui, const Palette& p, float x, float y, float fWidth, plUiStringView sText)
        {
            const std::uint32_t uiLines = WrappedLines(ref_ui, plUiFontSlot::Mono, sText, 12.5f, fWidth - 24.0f);
            const float fHeight = uiLines * 19.0f + 20.0f;
            const plUiRect well(x, y, fWidth, fHeight);
            ref_ui.GetBuilder().AddRect(well, p.m_Sunken, 6.0f);
            ref_ui.GetBuilder().AddRectOutline(well, p.m_Line, 1.0f, 6.0f);
            ref_ui.Label(plUiFontSlot::Mono, plUiRect(x + 12.0f, y + 10.0f, fWidth - 24.0f, fHeight - 16.0f), sText, 12.5f, p.m_Ink, plUiTextHAlign::Left,
                plUiTextVAlign::Top, true);
            return fHeight;
        }

        /// A generator this PC can run for the scope.
        bool IsUsable(const GeneratorInfo& generator, const GeneratorScope& scope)
        {
            return generator.m_bAvailable && !GeneratorArguments(generator, scope).empty();
        }

        plUiString WhyUnusable(const GeneratorInfo& generator)
        {
            if (!generator.m_bAvailable)
                return generator.m_sUnavailableReason.empty() ? plUiString("The CLI cannot generate this on this PC.") : generator.m_sUnavailableReason;
            return "The CLI did not say how to run this generator.";
        }

        /// How current a generator's files are, in words, with the colour for them.
        plUiString StatusText(const Palette& p, bool bUsable, GeneratedState state, plUiStringView sReplacedBy, plUiColor8& out_color)
        {
            out_color = p.m_InkMuted;
            if (!bUsable)
                return "Not on this PC";

            switch (state)
            {
                case GeneratedState::Fresh:
                    out_color = p.m_Ok;
                    return "Up to date";
                case GeneratedState::Stale:
                    out_color = p.m_Warn;
                    return "Rules changed";
                case GeneratedState::Replaced:
                    out_color = p.m_Warn;
                    return sReplacedBy.empty() ? plUiString("Replaced since") : plUiString(plUiString8::Concat("Replaced by ", sReplacedBy));
                case GeneratedState::Missing:
                    break;
            }

            return "Not generated";
        }

        plUiString Relative(plUiStringView sRoot, plUiStringView sPath)
        {
            plUiString path(sPath);
            plUiPath::MakeClean(path);
            plUiString root(sRoot);
            plUiPath::MakeClean(root);
            if (!root.empty() && plUiString8::StartsWithNoCase(path, root))
            {
                path.erase(0, root.size());
                Text::TrimLeft(path, "/");
            }

            return path.empty() ? plUiString(".") : plUiString(path);
        }
    }

    void Workbench::DrawSheet(plUiContext& ref_ui, const plUiRect& client)
    {
        if (m_Sheet == Sheet::None)
        {
            return;
        }

        const Palette& p = m_Palette;
        const plUiId id = ref_ui.GetId("sheet");
        if (m_bSheetNeedsOpen)
        {
            m_bSheetNeedsOpen = false;
            m_vSheetScroll = {};
            ref_ui.OpenPopup(id);
        }

        // A dimmed backdrop; a click on it or Escape closes the sheet (the popup closes on an outside click).
        ref_ui.GetBuilder().AddRect(client, plUiColor8(0, 0, 0, p.m_bLight ? 70 : 120));
        const float fSheetWidth = plUiMath::Min(m_Sheet == Sheet::ProjectFiles ? kWideSheetWidth : kSheetWidth, client.width);
        const plUiRect sheet(client.Right() - fSheetWidth, client.y, fSheetWidth, client.height);
        if (!ref_ui.BeginPopup(id, sheet))
        {
            m_Sheet = Sheet::None;
            return;
        }

        ref_ui.GetBuilder().AddRect(sheet, p.m_Panel);
        ref_ui.VLine(sheet.x, sheet.y, sheet.height, p.m_LineStrong);
        const plUiRect body(sheet.x, sheet.y, sheet.width, sheet.height - kFooter);
        const plUiRect footer(sheet.x, sheet.Bottom() - kFooter, sheet.width, kFooter);
        ref_ui.HLine(footer.x, footer.y, footer.width, p.m_Line);

        switch (m_Sheet)
        {
            case Sheet::NewModule:
            case Sheet::NewTarget:
            case Sheet::NewWorkspace: DrawNewRuleSheet(ref_ui, body); break;
            case Sheet::NewProject: DrawNewProjectSheet(ref_ui, body); break;
            case Sheet::OpenInIde: DrawIdeSheet(ref_ui, body); break;
            case Sheet::ProjectFiles: DrawProjectFilesSheet(ref_ui, body); break;
            case Sheet::None: break;
        }

        // The footer buttons were laid out by the sheet; draw them here so they stay on top of the scrolled body.
        float bx = footer.Right() - kPad;
        for (std::uint32_t i = static_cast<std::uint32_t>(m_SheetButtons.size()); i-- > 0;)
        {
            const SheetButton& button = m_SheetButtons[i];
            const float fButton = ref_ui.MeasureTextWidth(plUiFontSlot::SemiBold, button.m_sLabel, 13.0f) + (!button.m_sIcon.empty() ? 52.0f : 32.0f);
            bx -= fButton;
            const plUiRect r(bx, footer.y + 14.0f, fButton, 36.0f);
            bool bClicked = false;
            if (button.m_bQuiet)
                bClicked = Kit::QuietButton(ref_ui, p, ref_ui.GetId(button.m_sLabel), r, button.m_sLabel, button.m_sIcon, button.m_bDisabled);
            else
                bClicked = ref_ui.Button(ref_ui.GetId(button.m_sLabel), r, button.m_sLabel,
                    {.m_Style = button.m_bPrimary ? plUiButtonStyle::Primary : plUiButtonStyle::Secondary, .m_sIconPath = button.m_sIcon, .m_bDisabled = button.m_bDisabled});
            if (bClicked)
                m_uiSheetClicked = i;
            bx -= 8.0f;
        }

        if (m_Sheet == Sheet::None)
        {
            ref_ui.ClosePopup(id);
        }

        ref_ui.EndPopup();
    }

    float Workbench::DrawSheetHeader(plUiContext& ref_ui, const plUiRect& rect, plUiStringView sTitle, plUiStringView sSubtitle)
    {
        const Palette& p = m_Palette;
        ref_ui.Label(plUiFontSlot::SemiBold, plUiRect(rect.x + kPad, rect.y + 18.0f, rect.width - 80.0f, 28.0f), sTitle, 19.0f, p.m_Ink);
        if (ref_ui.IconButton(ref_ui.GetId("sheet.close"), plUiRect(rect.Right() - 44.0f, rect.y + 16.0f, 28.0f, 28.0f), {.m_sIconPath = plUiIcons::kClose, .m_sTooltip = "Close"}))
            m_Sheet = Sheet::None;
        float y = rect.y + 52.0f;
        if (!sSubtitle.empty())
        {
            ref_ui.Label(plUiFontSlot::Body, plUiRect(rect.x + kPad, y, rect.width - 2.0f * kPad, 40.0f), sSubtitle, 13.0f, p.m_InkSoft, plUiTextHAlign::Left,
                plUiTextVAlign::Top, true);
            y += ref_ui.MeasureTextWidth(plUiFontSlot::Body, sSubtitle, 13.0f) > rect.width - 2.0f * kPad ? 44.0f : 26.0f;
        }

        return y - rect.y + 8.0f;
    }

    /// Runs the button the user clicked in the footer last frame: index into the buttons laid out this frame.
    std::uint32_t Workbench::TakeSheetClick()
    {
        const std::uint32_t uiClicked = m_uiSheetClicked;
        m_uiSheetClicked = plUiInvalidIndex;
        m_SheetButtons.clear();
        return uiClicked;
    }

    void Workbench::AddSheetButton(plUiStringView sLabel, bool bPrimary, bool bQuiet, bool bDisabled, plUiStringView sIcon)
    {
        SheetButton& button = m_SheetButtons.emplace_back();
        button.m_sLabel = sLabel;
        button.m_bPrimary = bPrimary;
        button.m_bQuiet = bQuiet;
        button.m_bDisabled = bDisabled;
        button.m_sIcon = sIcon;
    }

    bool Workbench::BrowseFolder(plUiTextEditState& ref_edit, plUiStringView sTitle)
    {
        plUiFileDialogDesc desc;
        desc.m_sTitle = sTitle;
        plUiString folder(ref_edit.m_sText);
        desc.m_sInitialFolder = folder;
        plUiString sFolder;
        if (!plUiPlatformShell::PickFolderDialog(m_App.GetWindow().GetNativeHandle(), desc, sFolder))
            return false;
        plUiString native(sFolder);
        plUiString8::ReplaceAll(native, "/", "\\");
        ref_edit.SetText(native);
        return true;
    }

    // -----------------------------------------------------------------------------------------------------------------

    void Workbench::DrawNewRuleSheet(plUiContext& ref_ui, const plUiRect& rect)
    {
        const Palette& p = m_Palette;
        const plUiStringView sKind = m_Sheet == Sheet::NewModule ? "module" : m_Sheet == Sheet::NewTarget ? "target" : "workspace";
        const std::uint32_t uiClicked = TakeSheetClick();

        plUiString title(plUiString8::Concat("New ", sKind));
        const plUiStringView sSubtitle = m_Sheet == Sheet::NewModule   ? "A module is a set of source files that compile together."
                                       : m_Sheet == Sheet::NewTarget ? "A target is something you can build: a program or a library."
                                                                     : "A workspace groups targets into one IDE solution.";
        float y = rect.y + DrawSheetHeader(ref_ui, rect, title, sSubtitle);
        const plUiRect scroll(rect.x, y, rect.width, rect.Bottom() - y);
        const float fTop = Kit::BeginScroll(ref_ui, ref_ui.GetId("sheet.scroll"), scroll, m_fSheetContent, m_vSheetScroll);
        y = fTop + 4.0f;
        const float x = rect.x + kPad;
        const float fWidth = rect.width - 2.0f * kPad;

        // Name
        y += Caption(ref_ui, p, x, y, "Name");
        plUiString name(m_SheetName.m_sText);
        Text::Trim(name, " ");
        plUiString problem;
        if (name.empty())
            problem = "Give it a name.";
        else if (!Cli::IsValidIdentifier(name))
            problem = "Use letters, digits and underscores, and start with a letter. The name becomes a C# class.";
        else if ((sKind == "module" && m_Model.FindModule(name)) || (sKind == "target" && m_Model.FindTarget(name)) || (sKind == "workspace" && m_Model.FindWorkspace(name)))
            problem = plUiString8::Format("A {} named {} already exists.", sKind, name);

        const plUiId nameId = ref_ui.GetId("sheet.name");
        if (m_bSheetFocusName)
        {
            ref_ui.SetFocus(nameId);
            m_bSheetFocusName = false;
        }

        plUiTextEditOptions nameOptions;
        nameOptions.m_sPlaceholder = sKind == "module" ? "Physics" : sKind == "target" ? "MyGame" : "MyWorkspace";
        bool bEnter = plUiTextEdit::Draw(ref_ui, nameId, plUiRect(x, y, fWidth, 32.0f), m_SheetName, nameOptions).m_bCommitted;
        bEnter = bEnter && ref_ui.GetInput().WasKeyPressed(plUiKey::Enter);
        y += 38.0f;
        if (!problem.empty() && !name.empty())
        {
            ref_ui.Label(plUiFontSlot::Body, plUiRect(x, y, fWidth, 36.0f), problem, 12.5f, p.m_Err, plUiTextHAlign::Left, plUiTextVAlign::Top, true);
            y += ref_ui.MeasureTextWidth(plUiFontSlot::Body, problem, 12.5f) > fWidth ? 38.0f : 22.0f;
        }

        y += 10.0f;

        // Type
        plUiStringView sType;
        if (sKind != "workspace")
        {
            y += Caption(ref_ui, p, x, y, "Type");
            const bool bModule = sKind == "module";
            const plUiSpan<const plUiStringView> types = bModule ? plUiSpan<const plUiStringView>(kModuleTypes) : plUiSpan<const plUiStringView>(kTargetTypes);
            m_uiSheetType = plUiMath::Min(m_uiSheetType, static_cast<std::uint32_t>(types.size()) - 1);
            ref_ui.Dropdown(ref_ui.GetId("sheet.type"), plUiRect(x, y, 220.0f, 32.0f), types, m_uiSheetType);
            sType = types[m_uiSheetType];
            y += 48.0f;
        }

        // Folder
        y += Caption(ref_ui, p, x, y, "Folder");
        plUiTextEditOptions folderOptions;
        folderOptions.m_fFontSize = 12.5f;
        plUiTextEdit::Draw(ref_ui, ref_ui.GetId("sheet.folder"), plUiRect(x, y, fWidth - 96.0f, 32.0f), m_SheetFolder, folderOptions);
        if (ref_ui.Button(ref_ui.GetId("sheet.browse"), plUiRect(x + fWidth - 88.0f, y, 88.0f, 32.0f), "Browse"))
            BrowseFolder(m_SheetFolder, "Choose a folder");
        y += 38.0f;
        plUiString folder(m_SheetFolder.m_sText);
        Text::Trim(folder, " \"");
        plUiPath::MakeClean(folder);
        const bool bFolderMissing = folder.empty();
        if (bFolderMissing)
        {
            ref_ui.Label(plUiFontSlot::Body, plUiRect(x, y, fWidth, 20.0f), "Choose where the rule file goes.", 12.5f, p.m_Err);
            y += 22.0f;
        }
        else if (!plUiFile::ExistsDirectory(folder))
        {
            ref_ui.Label(plUiFontSlot::Body, plUiRect(x, y, fWidth, 20.0f), "This folder does not exist yet. It is created for you.", 12.5f, p.m_InkMuted);
            y += 22.0f;
        }

        y += 12.0f;

        // Related rules
        plUiArray<plUiString> choices;
        plUiStringView sRelatedCaption;
        plUiStringView sNone;
        if (sKind == "module")
        {
            for (const TargetInfo& target : m_Model.m_Targets)
                choices.push_back(target.m_sName);
            sRelatedCaption = "Add it to these targets";
            sNone = "There are no targets yet. You can add this to one later.";
        }
        else if (sKind == "target")
        {
            for (const ModuleInfo& module : m_Model.m_Modules)
                choices.push_back(module.m_sName);
            sRelatedCaption = "Modules it builds";
            sNone = "There are no modules yet. You can add them to the target later.";
        }
        else
        {
            for (const TargetInfo& target : m_Model.m_Targets)
                choices.push_back(target.m_sName);
            sRelatedCaption = "Targets it holds";
            sNone = "There are no targets yet. You can add this to one later.";
        }

        if (m_SheetRelated.size() != choices.size())
        {
            m_SheetRelated.resize(choices.size(), false);
            // A new module starts in the selected target, as in the Qt Workbench.
            for (std::uint32_t i = 0; i < choices.size() && sKind == "module"; ++i)
                m_SheetRelated[i] = plUiString8::IsEqualNoCase(choices[i], m_sTarget);
        }

        y += Caption(ref_ui, p, x, y, sRelatedCaption);
        if (choices.empty())
        {
            ref_ui.Label(plUiFontSlot::Body, plUiRect(x, y, fWidth, 20.0f), sNone, 12.5f, p.m_InkMuted);
            y += 26.0f;
        }

        plUiArray<plUiString> related;
        for (std::uint32_t i = 0; i < choices.size(); ++i)
        {
            bool bChecked = m_SheetRelated[i];
            if (ref_ui.Checkbox(ref_ui.GetId(plUiString8::Concat("sheet.rel.", choices[i])), plUiRect(x, y, 0.0f, 20.0f), choices[i], bChecked))
                m_SheetRelated[i] = bChecked;
            if (m_SheetRelated[i])
                related.push_back(choices[i]);
            y += 28.0f;
        }

        if (sKind == "module")
        {
            ref_ui.Label(plUiFontSlot::Body, plUiRect(x, y, fWidth, 36.0f), "A module is only compiled when a target lists it, or another module depends on it.", 12.5f,
                p.m_InkMuted, plUiTextHAlign::Left, plUiTextVAlign::Top, true);
            y += 40.0f;
        }

        y += 10.0f;

        // Preview
        const plUiString sRelative(Relative(m_sProjectPath, folder));
        const plUiString base(sRelative == "." ? plUiString() : plUiString8::Concat(sRelative, "/"));
        const plUiStringView sShown = name.empty() ? plUiStringView("Name") : plUiStringView(name);
        plUiString files;
        if (sKind == "module")
            files = plUiString8::Format("{0}{1}/{1}.module.cs\n{0}{1}/Public/{1}.h\n{0}{1}/Private/{1}.cpp", base, sShown);
        else
            files = plUiString8::Format("{}{}.{}.cs", base, sShown, sKind);
        y += Caption(ref_ui, p, x, y, "Files this creates");
        y += CodeBlock(ref_ui, p, x, y, fWidth, files) + 14.0f;

        const Cli::Arguments shownArguments = Cli::Create(sKind, sShown, sRelative, sType, related, false);
        const plUiString sCommand(Cli::CommandLine("plasmabuild", shownArguments));
        y += Caption(ref_ui, p, x, y, "The same thing from a terminal");
        y += CodeBlock(ref_ui, p, x, y, fWidth, sCommand) + 6.0f;
        if (Kit::QuietButton(ref_ui, p, ref_ui.GetId("sheet.copy"), plUiRect(x - 10.0f, y, 170.0f, 30.0f), "Copy the command", plUiIcons::kCopy))
        {
            CopyText(sCommand);
            Toast("Copied the command.", ToastKind::Ok);
        }

        y += 40.0f;
        if (!m_sSheetError.empty())
        {
            ref_ui.Label(plUiFontSlot::Mono, plUiRect(x, y, fWidth, 80.0f), m_sSheetError, 12.0f, p.m_Err, plUiTextHAlign::Left, plUiTextVAlign::Top, true);
            y += 90.0f;
        }

        m_fSheetContent = y - fTop + 10.0f;
        Kit::EndScroll(ref_ui);

        const bool bCanCreate = problem.empty() && !bFolderMissing && !m_CreateProcess.IsRunning() && !m_sCliPath.empty();
        AddSheetButton("Cancel", false, true);
        AddSheetButton(plUiString8::Concat("Create the ", sKind), true, false, !bCanCreate);
        if (uiClicked == 0)
        {
            m_Sheet = Sheet::None;
        }
        else if ((uiClicked == 1 || bEnter) && bCanCreate)
        {
            m_sCreatedKind = sKind;
            m_sCreatedName = name;
            m_sCreateOutput.clear();
            m_sSheetError.clear();
            if (!RunCli(m_CreateProcess, Cli::Create(sKind, name, folder, sType, related, true)))
                m_sSheetError = "The PlasmaBuild CLI did not start.";
        }
    }

    void Workbench::DrawNewProjectSheet(plUiContext& ref_ui, const plUiRect& rect)
    {
        const Palette& p = m_Palette;
        const std::uint32_t uiClicked = TakeSheetClick();
        float y = rect.y + DrawSheetHeader(ref_ui, rect, "New project", "A project is a folder with a workspace, a target and its first module.");
        const plUiRect scroll(rect.x, y, rect.width, rect.Bottom() - y);
        const float fTop = Kit::BeginScroll(ref_ui, ref_ui.GetId("sheet.scroll"), scroll, m_fSheetContent, m_vSheetScroll);
        y = fTop + 4.0f;
        const float x = rect.x + kPad;
        const float fWidth = rect.width - 2.0f * kPad;

        y += Caption(ref_ui, p, x, y, "Name");
        plUiString name(m_SheetName.m_sText);
        Text::Trim(name, " ");
        plUiString problem;
        if (name.empty())
            problem = "Give the project a name.";
        else if (!Cli::IsValidIdentifier(name))
            problem = "Use letters, digits and underscores, and start with a letter. The name becomes a C# class.";

        const plUiId nameId = ref_ui.GetId("sheet.name");
        if (m_bSheetFocusName)
        {
            ref_ui.SetFocus(nameId);
            m_bSheetFocusName = false;
        }

        plUiTextEditOptions nameOptions;
        nameOptions.m_sPlaceholder = "MyProject";
        bool bEnter = plUiTextEdit::Draw(ref_ui, nameId, plUiRect(x, y, fWidth, 32.0f), m_SheetName, nameOptions).m_bCommitted;
        bEnter = bEnter && ref_ui.GetInput().WasKeyPressed(plUiKey::Enter);
        y += 38.0f;
        if (!problem.empty() && !name.empty())
        {
            ref_ui.Label(plUiFontSlot::Body, plUiRect(x, y, fWidth, 36.0f), problem, 12.5f, p.m_Err, plUiTextHAlign::Left, plUiTextVAlign::Top, true);
            y += 38.0f;
        }

        y += 10.0f;
        y += Caption(ref_ui, p, x, y, "Where to put it");
        plUiTextEditOptions folderOptions;
        folderOptions.m_fFontSize = 12.5f;
        plUiTextEdit::Draw(ref_ui, ref_ui.GetId("sheet.folder"), plUiRect(x, y, fWidth - 96.0f, 32.0f), m_SheetFolder, folderOptions);
        if (ref_ui.Button(ref_ui.GetId("sheet.browse"), plUiRect(x + fWidth - 88.0f, y, 88.0f, 32.0f), "Browse"))
            BrowseFolder(m_SheetFolder, "Choose a folder for the project");
        y += 38.0f;
        plUiString folder(m_SheetFolder.m_sText);
        Text::Trim(folder, " \"");
        plUiPath::MakeClean(folder);
        const bool bFolderOk = !folder.empty() && plUiFile::ExistsDirectory(folder);
        if (!bFolderOk)
        {
            ref_ui.Label(plUiFontSlot::Body, plUiRect(x, y, fWidth, 36.0f), "Choose a folder that exists. The project gets its own folder inside it.", 12.5f, p.m_Err,
                plUiTextHAlign::Left, plUiTextVAlign::Top, true);
            y += 38.0f;
        }

        y += 12.0f;
        y += Caption(ref_ui, p, x, y, "Start from");
        m_uiSheetType = plUiMath::Min<std::uint32_t>(m_uiSheetType, PLUI_ARRAY_SIZE(kTemplates) - 1);
        for (std::uint32_t i = 0; i < PLUI_ARRAY_SIZE(kTemplates); ++i)
        {
            ref_ui.Radio(ref_ui.GetId(kTemplates[i].m_szName), plUiRect(x, y, 0.0f, 20.0f), kTemplates[i].m_szLabel, i, m_uiSheetType);
            y += 28.0f;
        }

        y += 14.0f;
        const plUiStringView sShown = name.empty() ? plUiStringView("MyProject") : plUiStringView(name);
        plUiString files;
        files = plUiString8::Format("{0}/{0}.workspace.cs\n{0}/{0}.target.cs", sShown);
        if (plUiStringView(kTemplates[m_uiSheetType].m_szName) != "empty")
            plUiString8::AppendFormat(files, "\n{0}/Source/{0}/{0}.module.cs\n{0}/Source/{0}/Private/...", sShown);
        y += Caption(ref_ui, p, x, y, "Files this creates");
        y += CodeBlock(ref_ui, p, x, y, fWidth, files) + 14.0f;

        Cli::Arguments arguments;
        for (plUiStringView sArgument : {plUiStringView("create"), plUiStringView("project"), sShown, plUiStringView("--path"), plUiStringView(folder), plUiStringView("--template"),
                 plUiStringView(kTemplates[m_uiSheetType].m_szName)})
            arguments.emplace_back(sArgument);
        y += Caption(ref_ui, p, x, y, "The same thing from a terminal");
        y += CodeBlock(ref_ui, p, x, y, fWidth, Cli::CommandLine("plasmabuild", arguments)) + 14.0f;

        if (m_sCliPath.empty())
        {
            ref_ui.Label(plUiFontSlot::Body, plUiRect(x, y, fWidth, 36.0f), "The PlasmaBuild CLI was not found, and it is what creates projects. Set it in Settings.",
                12.5f, p.m_Warn, plUiTextHAlign::Left, plUiTextVAlign::Top, true);
            y += 40.0f;
        }

        if (!m_sSheetError.empty())
        {
            ref_ui.Label(plUiFontSlot::Mono, plUiRect(x, y, fWidth, 80.0f), m_sSheetError, 12.0f, p.m_Err, plUiTextHAlign::Left, plUiTextVAlign::Top, true);
            y += 90.0f;
        }

        m_fSheetContent = y - fTop + 10.0f;
        Kit::EndScroll(ref_ui);

        const bool bCanCreate = problem.empty() && bFolderOk && !m_CreateProcess.IsRunning() && !m_sCliPath.empty();
        AddSheetButton("Cancel", false, true);
        AddSheetButton("Create the project", true, false, !bCanCreate);
        if (uiClicked == 0)
        {
            m_Sheet = Sheet::None;
        }
        else if ((uiClicked == 1 || bEnter) && bCanCreate)
        {
            arguments.push_back("--json");
            plUiString created(folder);
            plUiPath::Append(created, name);
            m_sCreatedKind = "project";
            m_sCreatedName = created;
            m_sCreateOutput.clear();
            m_sSheetError.clear();
            m_App.GetSettings().SetString("newProjectFolder", folder);
            m_App.GetSettings().SaveIfModified().IgnoreResult();
            if (!RunCli(m_CreateProcess, arguments, folder))
                m_sSheetError = "The PlasmaBuild CLI did not start.";
        }
    }

    float Workbench::DrawSheetScope(plUiContext& ref_ui, float x, float y, float fWidth, plUiString& out_sKind, plUiString& out_sName)
    {
        const Palette& p = m_Palette;
        const float fTop = y;

        // What to generate for: the workspace that builds the selected target, or the target alone.
        plUiString sWorkspace;
        if (m_sGenerateKind == "workspace" && m_Model.FindWorkspace(m_sGenerateName) != nullptr)
            sWorkspace = m_sGenerateName;
        if (sWorkspace.empty())
        {
            plUiArray<const WorkspaceInfo*> workspaces;
            m_Model.WorkspacesBuilding(m_sTarget, workspaces);
            if (!workspaces.empty())
                sWorkspace = workspaces[0]->m_sName;
            else if (!m_Model.m_Workspaces.empty())
                sWorkspace = m_Model.m_Workspaces[0].m_sName;
        }

        plUiString sTarget(m_sTarget);
        if (sTarget.empty() && !m_Model.m_Targets.empty())
            sTarget = m_Model.m_Targets[0].m_sName;

        y += Caption(ref_ui, p, x, y, "Include");
        if (sWorkspace.empty())
            m_uiSheetScope = 1;
        if (sTarget.empty())
            m_uiSheetScope = 0;

        plUiString whole(plUiString8::Concat("The workspace ", sWorkspace));
        plUiString only(plUiString8::Concat("Only ", sTarget));
        const plUiStringView scopes[] = {whole, only};
        if (!sWorkspace.empty() && !sTarget.empty())
        {
            std::uint32_t uiScope = m_uiSheetScope;
            ref_ui.Segmented(ref_ui.GetId("sheet.scope"), plUiRect(x, y, fWidth, 32.0f), plUiSpan(scopes), uiScope);
            // What is generated for does not change under a run.
            if (!m_GenerateRun.IsRunning())
                m_uiSheetScope = uiScope;
        }
        else
        {
            ref_ui.Label(plUiFontSlot::Body, plUiRect(x, y, fWidth, 32.0f), scopes[m_uiSheetScope], 13.5f, p.m_Ink);
        }

        y += 48.0f;
        out_sKind = m_uiSheetScope == 0 ? "workspace" : "target";
        out_sName = m_uiSheetScope == 0 ? sWorkspace : sTarget;
        return y - fTop;
    }

    void Workbench::DrawIdeSheet(plUiContext& ref_ui, const plUiRect& rect)
    {
        const Palette& p = m_Palette;
        const std::uint32_t uiClicked = TakeSheetClick();
        float y = rect.y + DrawSheetHeader(ref_ui, rect, "Open in IDE", {});
        const plUiRect scroll(rect.x, y, rect.width, rect.Bottom() - y);
        const float fTop = Kit::BeginScroll(ref_ui, ref_ui.GetId("sheet.scroll"), scroll, m_fSheetContent, m_vSheetScroll);
        y = fTop;
        const float x = rect.x + kPad;
        const float fWidth = rect.width - 2.0f * kPad;

        plUiString sKindText;
        plUiString sNameText;
        y += DrawSheetScope(ref_ui, x, y, fWidth, sKindText, sNameText);
        const plUiStringView sKind = sKindText;
        const plUiStringView sName = sNameText;
        const GeneratorScope scope = MakeGeneratorScope(sKind, sName);

        // Every IDE the CLI generates for. The ones this PC cannot generate stay in the list and say why.
        {
            const plUiStringView sLabel = "Generate several at once";
            const float fButton = ref_ui.MeasureTextWidth(plUiFontSlot::SemiBold, sLabel, 13.0f) + 24.0f;
            if (Kit::QuietButton(ref_ui, p, ref_ui.GetId("sheet.allfiles"), plUiRect(x + fWidth - fButton + 10.0f, y - 6.0f, fButton, 28.0f), sLabel))
            {
                m_sGenerateKind = sKind;
                m_sGenerateName = sName;
                OpenSheet(Sheet::ProjectFiles);
            }
        }

        y += Caption(ref_ui, p, x, y, "IDE");
        for (std::uint32_t i = 0; i < m_Generators.size(); ++i)
        {
            const GeneratorInfo& generator = m_Generators[i];
            if (!generator.IsIde())
                continue;

            const bool bUsable = IsUsable(generator, scope);
            const plUiString sNote(bUsable ? generator.m_sDescription : WhyUnusable(generator));
            const float fNoteWidth = fWidth - 52.0f;
            const std::uint32_t uiNoteLines = WrappedLines(ref_ui, plUiFontSlot::Body, sNote, 12.0f, fNoteWidth);
            const bool bSelected = bUsable && m_uiSheetIde == i;
            const plUiRect card(x, y, fWidth, 52.0f + (uiNoteLines - 1) * 16.0f);
            bool bHovered = false;
            if (bUsable && ref_ui.ButtonBehavior(ref_ui.GetId(plUiString8::Concat("sheet.ide.", generator.m_sId)), card, &bHovered))
                m_uiSheetIde = i;
            ref_ui.GetBuilder().AddRect(card, bSelected ? Kit::WithAlpha(p.m_Ember, 30) : bHovered ? p.m_Hover : bUsable ? p.m_Raised : p.m_Panel, 6.0f);
            ref_ui.GetBuilder().AddRectOutline(card, bSelected ? p.m_Ember : p.m_Line, 1.0f, 6.0f);

            // Radio mark
            const plUiRect mark(card.x + 14.0f, card.y + 11.0f, 14.0f, 14.0f);
            ref_ui.GetBuilder().AddRectOutline(mark, bSelected ? p.m_Ember : bUsable ? p.m_LineStrong : p.m_Line, 1.5f, 7.0f);
            if (bSelected)
                ref_ui.GetBuilder().AddRect(plUiRect(mark.x + 3.5f, mark.y + 3.5f, 7.0f, 7.0f), p.m_Ember, 3.5f);

            ref_ui.Label(plUiFontSlot::SemiBold, plUiRect(card.x + 40.0f, card.y + 7.0f, card.width - 190.0f, 20.0f), generator.m_sName, 13.5f,
                bUsable ? p.m_Ink : p.m_InkMuted);
            ref_ui.Label(plUiFontSlot::Body, plUiRect(card.x + 40.0f, card.y + 27.0f, fNoteWidth, uiNoteLines * 16.0f + 2.0f), sNote, 12.0f, p.m_InkMuted,
                plUiTextHAlign::Left, plUiTextVAlign::Top, uiNoteLines > 1);

            plUiColor8 statusColor;
            plUiString sReplacedBy;
            const GeneratedState cardState = sName.empty() ? GeneratedState::Missing : GeneratedStatus(generator, sKind, sName, &sReplacedBy);
            const plUiString sStatus(StatusText(p, bUsable, cardState, sReplacedBy, statusColor));
            ref_ui.Label(plUiFontSlot::Body, plUiRect(card.Right() - 162.0f, card.y + 7.0f, 150.0f, 20.0f), sStatus, 12.0f, statusColor, plUiTextHAlign::Right);
            y += card.height + 6.0f;
        }

        const GeneratorInfo* pIde = m_uiSheetIde < m_Generators.size() ? &m_Generators[m_uiSheetIde] : nullptr;
        if (pIde != nullptr && !IsUsable(*pIde, scope))
            pIde = nullptr;
        const GeneratedState state = pIde == nullptr || sName.empty() ? GeneratedState::Missing : GeneratedStatus(*pIde, sKind, sName);
        const plUiString sFile(pIde != nullptr ? GeneratorPath(pIde->m_sOpenFile, sName) : plUiString());

        y += 10.0f;
        const GeneratorInfo* pDatabase = FindGenerator(m_Generators, "compile-commands");
        if (pDatabase != nullptr && !IsUsable(*pDatabase, scope))
            pDatabase = nullptr;
        if (pDatabase != nullptr)
        {
            bool bCompileCommands = m_bSheetCompileCommands;
            if (ref_ui.Checkbox(ref_ui.GetId("sheet.ccjson"), plUiRect(x, y, 0.0f, 20.0f), "Also write compile_commands.json", bCompileCommands))
            {
                m_bSheetCompileCommands = bCompileCommands;
                m_App.GetSettings().SetBool("generateCompileCommands", bCompileCommands);
                m_App.GetSettings().SaveIfModified().IgnoreResult();
            }

            y += 26.0f;
            plUiString ccHelp;
            ccHelp = plUiString8::Format("For clangd and other tools that read a compilation database. Uses {} {} {} from the top bar.", m_sPlatform, m_sArchitecture, m_sConfiguration);
            ref_ui.Label(plUiFontSlot::Body, plUiRect(x + 26.0f, y, fWidth - 26.0f, 36.0f), ccHelp, 12.0f, p.m_InkMuted, plUiTextHAlign::Left, plUiTextVAlign::Top, true);
            y += 46.0f;
        }

        plUiArray<plUiString> ids;
        if (pIde != nullptr)
            ids.push_back(pIde->m_sId);
        if (pDatabase != nullptr && m_bSheetCompileCommands)
            ids.push_back(pDatabase->m_sId);

        if (pIde != nullptr)
        {
            y += Caption(ref_ui, p, x, y, "Equivalent command");
            plUiString command;
            for (const plUiString& sId : ids)
                command += plUiString8::Concat(command.empty() ? "" : "\n", Cli::CommandLine("plasmabuild", GeneratorArguments(*FindGenerator(m_Generators, sId), scope)));
            y += CodeBlock(ref_ui, p, x, y, fWidth, command) + 8.0f;

            plUiString where;
            if (state == GeneratedState::Stale)
                where = plUiString8::Format("A rule file changed after {} was written, so it is generated again first.", sFile);
            else if (state == GeneratedState::Replaced)
                where = plUiString8::Format("Another generator wrote {} since, so it is generated again first.", sFile);
            else
                where = plUiString8::Format("This writes {} into the project folder, next to the rule files.", sFile);
            const bool bAgain = state == GeneratedState::Stale || state == GeneratedState::Replaced;
            ref_ui.Label(plUiFontSlot::Body, plUiRect(x, y, fWidth, 36.0f), where, 12.0f, bAgain ? p.m_Warn : p.m_InkMuted, plUiTextHAlign::Left, plUiTextVAlign::Top, true);
            y += 40.0f;
        }
        else
        {
            ref_ui.Label(plUiFontSlot::Body, plUiRect(x, y, fWidth, 36.0f), "None of these IDEs can be generated for on this PC.", 12.5f, p.m_Warn);
            y += 40.0f;
        }

        m_fSheetContent = y - fTop + 10.0f;
        Kit::EndScroll(ref_ui);

        if (m_Sheet != Sheet::OpenInIde)
        {
            return; // the link above opened the other sheet, which lays out its own footer
        }

        // Footer: open what is there, or generate first.
        const bool bBusy = IsBusy() || sName.empty() || pIde == nullptr;
        if (state == GeneratedState::Fresh)
        {
            AddSheetButton("Generate again", false, false, bBusy);
            AddSheetButton(plUiString8::Concat("Open ", sFile), true, false, false, Icons::kExternal);
            if (uiClicked == 0 && !bBusy)
            {
                Generate(sKind, sName, ids);
                m_Sheet = Sheet::None;
            }
            else if (uiClicked == 1)
            {
                m_sGenerateKind = sKind;
                m_sGenerateName = sName;
                m_sGenerateIde = pIde->m_sId;
                OpenGeneratedProject(*pIde, sName);
                m_Sheet = Sheet::None;
            }
        }
        else
        {
            AddSheetButton("Generate only", false, false, bBusy);
            AddSheetButton("Generate and open", true, false, bBusy, Icons::kExternal);
            if ((uiClicked == 0 || uiClicked == 1) && !bBusy)
            {
                Generate(sKind, sName, ids, uiClicked == 1 ? plUiStringView(pIde->m_sId) : plUiStringView());
                m_Sheet = Sheet::None;
            }
        }
    }

    void Workbench::DrawProjectFilesSheet(plUiContext& ref_ui, const plUiRect& rect)
    {
        const Palette& p = m_Palette;
        plUiDrawBuilder& builder = ref_ui.GetBuilder();
        const std::uint32_t uiClicked = TakeSheetClick();
        float y = rect.y + DrawSheetHeader(ref_ui, rect, "Project files", "The files editors and other tools read this project from. Tick several to generate them in one go.");
        const plUiRect scroll(rect.x, y, rect.width, rect.Bottom() - y);
        const float fTop = Kit::BeginScroll(ref_ui, ref_ui.GetId("sheet.scroll"), scroll, m_fSheetContent, m_vSheetScroll);
        y = fTop;
        const float x = rect.x + kPad;
        const float fWidth = rect.width - 2.0f * kPad;

        plUiString sKindText;
        plUiString sNameText;
        y += DrawSheetScope(ref_ui, x, y, fWidth, sKindText, sNameText);
        const plUiStringView sKind = sKindText;
        const plUiStringView sName = sNameText;
        const GeneratorScope scope = MakeGeneratorScope(sKind, sName);

        // The rows double as the report of a run: the one under way, or the last one for this workspace or target.
        const bool bRunning = m_GenerateRun.IsRunning();
        const bool bRunHere =
            !m_GenerateRun.GetItems().empty() && (m_GenerateScope.m_sName.empty() || (m_GenerateScope.m_sKind == sKind && m_GenerateScope.m_sName == sName));
        const bool bGenerating = m_sOperation == "Generate";
        if (bGenerating)
            ref_ui.RequestRedraw(0.05f);

        plUiArray<plUiString> stale;
        bool bAnyFailed = false;
        auto row = [&](const GeneratorInfo& generator) -> float
        {
            const bool bUsable = IsUsable(generator, scope);
            const bool bTicked = bUsable && plUiContains(m_SheetGenerators, generator.m_sId);
            const GenerateRun::Item* pRun = bRunHere ? m_GenerateRun.Find(generator.m_sId) : nullptr;
            plUiString sReplacedBy;
            const GeneratedState state = sName.empty() ? GeneratedState::Missing : GeneratedStatus(generator, sKind, sName, &sReplacedBy);
            if (bUsable && state == GeneratedState::Stale)
                stale.push_back(generator.m_sId);

            const float fText = x + 30.0f;
            const float fTextWidth = fWidth - 30.0f;
            const plUiString sWhy(bUsable ? plUiString() : WhyUnusable(generator));
            const std::uint32_t uiWhyLines = bUsable ? 1 : WrappedLines(ref_ui, plUiFontSlot::Body, sWhy, 12.0f, fTextWidth);
            const bool bFailed = pRun != nullptr && pRun->m_Step == GenerateStep::Failed;
            const float fErrorWidth = fTextWidth - 20.0f;
            const std::uint32_t uiErrorLines = bFailed ? WrappedLines(ref_ui, plUiFontSlot::Mono, pRun->m_sError, 12.0f, fErrorWidth) : 0;
            const float fHeight = kRow + (uiWhyLines - 1) * 16.0f + (bFailed ? uiErrorLines * 17.0f + 24.0f : 0.0f);
            bAnyFailed = bAnyFailed || bFailed;

            // Ticking: the whole row left of its buttons.
            const plUiRect hit(x - 8.0f, y, fWidth - 60.0f, kRow);
            bool bHovered = false;
            if (bUsable && !bRunning && ref_ui.ButtonBehavior(ref_ui.GetId(plUiString8::Concat("sheet.gen.", generator.m_sId)), hit, &bHovered))
            {
                if (bTicked)
                    plUiRemove(m_SheetGenerators, generator.m_sId);
                else
                    m_SheetGenerators.push_back(generator.m_sId);
                SaveSheetGenerators();
            }

            if (bHovered)
                builder.AddRect(plUiRect(x - 8.0f, y + 2.0f, fWidth + 16.0f, kRow - 4.0f), p.m_Hover, 6.0f);

            const plUiRect box(x, y + 8.0f, 16.0f, 16.0f);
            if (bTicked)
            {
                builder.AddRect(box, bRunning ? Kit::Mix(p.m_Ember, p.m_Panel, 0.45f) : p.m_Ember, 4.0f);
                Kit::Icon(ref_ui, plUiIcons::kCheck, plUiRect(box.x + 3.0f, box.y + 3.0f, 10.0f, 10.0f), p.m_OnEmber);
            }
            else
            {
                builder.AddRectOutline(box, bUsable ? p.m_LineStrong : p.m_Line, 1.5f, 4.0f);
            }

            ref_ui.Label(plUiFontSlot::SemiBold, plUiRect(fText, y + 6.0f, fTextWidth - 190.0f, 20.0f), generator.m_sName, 13.5f, bUsable ? p.m_Ink : p.m_InkMuted);

            // Status: what the run is doing with it, or how current its files are.
            plUiColor8 statusColor = p.m_InkMuted;
            plUiString status;
            if (pRun != nullptr && pRun->m_Step == GenerateStep::Running)
            {
                status = "Generating";
                if (bGenerating) // a picture of a run has no clock
                    plUiString8::AppendFormat(status, ", {}", Format::Duration(plUiMath::Max(0.0, Now() - m_fOperationStartSeconds) * 1000.0));
                statusColor = p.m_EmberText;
            }
            else if (pRun != nullptr && pRun->m_Step == GenerateStep::Waiting)
            {
                status = "Waiting";
            }
            else if (pRun != nullptr && pRun->m_Step == GenerateStep::Done && state != GeneratedState::Stale && state != GeneratedState::Replaced)
            {
                status = plUiString8::Format("Generated in {}", Format::Duration(pRun->m_fSeconds * 1000.0));
                statusColor = p.m_Ok;
            }
            else if (bFailed)
            {
                status = "Failed";
                statusColor = p.m_Err;
            }
            else if (pRun != nullptr && pRun->m_Step == GenerateStep::Skipped)
            {
                status = "Not started";
            }
            else
            {
                status = StatusText(p, bUsable, state, sReplacedBy, statusColor);
            }

            ref_ui.Label(plUiFontSlot::Body, plUiRect(x + fWidth - 190.0f, y + 6.0f, 190.0f, 20.0f), status, 12.0f, statusColor, plUiTextHAlign::Right);

            if (!bUsable)
            {
                ref_ui.Label(plUiFontSlot::Body, plUiRect(fText, y + 26.0f, fTextWidth, uiWhyLines * 16.0f + 2.0f), sWhy, 12.0f, p.m_InkMuted, plUiTextHAlign::Left,
                    plUiTextVAlign::Top, uiWhyLines > 1);
            }
            else
            {
                // Where it lands: every file and folder it writes, as they are named on disk.
                plUiString files;
                for (const plUiString& sOutput : generator.m_Outputs)
                    files += plUiString8::Concat(files.empty() ? "" : ", ", GeneratorPath(sOutput, sName));
                plUiString forWhat;
                if (generator.UsesSelection())
                    forWhat = plUiString8::Format("for {} {} {}", m_sPlatform, m_sArchitecture, m_sConfiguration);
                const float fForWidth = forWhat.empty() ? 0.0f : ref_ui.MeasureTextWidth(plUiFontSlot::Body, forWhat, 12.0f) + 10.0f;
                const bool bExists = state != GeneratedState::Missing;
                const float fFilesWidth = fTextWidth - fForWidth - (bExists ? 64.0f : 0.0f);
                const plUiString sFiles(Kit::Elide(ref_ui, plUiFontSlot::Mono, files, 12.0f, fFilesWidth));
                ref_ui.Label(plUiFontSlot::Mono, plUiRect(fText, y + 26.0f, fFilesWidth, 18.0f), sFiles, 12.0f, bExists ? p.m_InkSoft : p.m_InkMuted);
                if (!forWhat.empty())
                {
                    const float fUsed = ref_ui.MeasureTextWidth(plUiFontSlot::Mono, sFiles, 12.0f);
                    ref_ui.Label(plUiFontSlot::Body, plUiRect(fText + fUsed + 10.0f, y + 24.5f, fForWidth, 18.0f), forWhat, 12.0f, p.m_InkMuted);
                }

                if (bExists)
                {
                    const plUiString sOpen(GeneratorPath(generator.m_sOpenFile, sName));
                    const plUiRect folder(x + fWidth - 26.0f, y + 22.0f, 26.0f, 26.0f);
                    const plUiRect open(folder.x - 28.0f, folder.y, 26.0f, 26.0f);
                    if (ref_ui.IconButton(ref_ui.GetId(plUiString8::Concat("sheet.gen.folder.", generator.m_sId)), folder,
                            {.m_sIconPath = plUiIcons::kFolder, .m_sTooltip = plUiString8::Concat("Show ", sOpen, " in its folder")}))
                        ShowFolder(sOpen);
                    if (ref_ui.IconButton(ref_ui.GetId(plUiString8::Concat("sheet.gen.open.", generator.m_sId)), open,
                            {.m_sIconPath = Icons::kExternal, .m_sTooltip = plUiString8::Concat("Open ", sOpen, generator.IsIde() ? "" : " in your editor")}))
                        OpenGeneratedProject(generator, sName);
                }
            }

            if (bFailed)
            {
                // What the CLI said, under the row it is about.
                const plUiRect well(fText, y + kRow - 2.0f, fTextWidth, uiErrorLines * 17.0f + 16.0f);
                builder.AddRect(well, p.m_Sunken, 6.0f);
                builder.AddRectOutline(well, Kit::Mix(p.m_Line, p.m_Err, 0.45f), 1.0f, 6.0f);
                ref_ui.Label(plUiFontSlot::Mono, plUiRect(well.x + 10.0f, well.y + 8.0f, fErrorWidth, well.height - 12.0f), pRun->m_sError, 12.0f, p.m_Err,
                    plUiTextHAlign::Left, plUiTextVAlign::Top, true);
            }

            if (pRun != nullptr && pRun->m_Step == GenerateStep::Running)
            {
                // A band that travels along the foot of the row while the CLI works.
                const plUiRect track(fText, y + fHeight - 2.0f, fTextWidth, 2.0f);
                const float fBand = track.width * 0.3f;
                const float fPhase = bGenerating ? plUiMath::Mod(ref_ui.GetTime(), 1.6f) / 1.6f : 0.5f;
                const float fStart = plUiMath::Clamp(track.x - fBand + (track.width + fBand) * fPhase, track.x, track.Right());
                const float fEnd = plUiMath::Clamp(track.x + (track.width + fBand) * fPhase, track.x, track.Right());
                builder.AddRect(track, p.m_Line);
                if (fEnd > fStart)
                    builder.AddRect(plUiRect(fStart, track.y, fEnd - fStart, track.height), p.m_Ember);
            }
            else
            {
                ref_ui.HLine(fText, y + fHeight - 1.0f, fTextWidth, p.m_Line);
            }

            return fHeight;
        };

        // Editors first, then the files other tools read.
        const float fEditorsCaption = y;
        y += Caption(ref_ui, p, x, y, "For editors");
        for (const GeneratorInfo& generator : m_Generators)
        {
            if (generator.IsIde())
                y += row(generator);
        }

        bool bOtherCaption = false;
        for (const GeneratorInfo& generator : m_Generators)
        {
            if (generator.IsIde())
                continue;
            if (!bOtherCaption)
            {
                bOtherCaption = true;
                y += 18.0f;
                y += Caption(ref_ui, p, x, y, "For other tools");
            }

            y += row(generator);
        }

        if (!stale.empty() && !bRunning)
        {
            const plUiStringView sLabel = "Tick what is out of date";
            const float fButton = ref_ui.MeasureTextWidth(plUiFontSlot::SemiBold, sLabel, 13.0f) + 24.0f;
            if (Kit::QuietButton(ref_ui, p, ref_ui.GetId("sheet.gen.stale"), plUiRect(x + fWidth - fButton + 10.0f, fEditorsCaption - 6.0f, fButton, 28.0f), sLabel))
            {
                m_SheetGenerators = stale;
                SaveSheetGenerators();
            }
        }

        y += 18.0f;

        // The same thing from a terminal.
        plUiArray<plUiString> ids;
        plUiString commands;
        for (const GeneratorInfo& generator : m_Generators)
        {
            if (IsUsable(generator, scope) && plUiContains(m_SheetGenerators, generator.m_sId))
            {
                ids.push_back(generator.m_sId);
                commands += plUiString8::Concat(commands.empty() ? "" : "\n", Cli::CommandLine("plasmabuild", GeneratorArguments(generator, scope)));
            }
        }

        if (!ids.empty())
        {
            y += Caption(ref_ui, p, x, y, ids.size() == 1 ? "Equivalent command" : "Equivalent commands");
            y += CodeBlock(ref_ui, p, x, y, fWidth, commands) + 6.0f;
            if (Kit::QuietButton(ref_ui, p, ref_ui.GetId("sheet.copy"), plUiRect(x - 10.0f, y, 190.0f, 30.0f), ids.size() == 1 ? "Copy the command" : "Copy the commands",
                    plUiIcons::kCopy))
            {
                CopyText(commands);
            }
        }
        else
        {
            ref_ui.Label(plUiFontSlot::Body, plUiRect(x, y, fWidth * 0.5f, 30.0f), "Tick what to generate.", 12.5f, p.m_InkMuted);
        }

        const plUiStringView sFolderLabel = "Show the project folder";
        const float fFolder = ref_ui.MeasureTextWidth(plUiFontSlot::SemiBold, sFolderLabel, 13.0f) + 46.0f;
        if (Kit::QuietButton(ref_ui, p, ref_ui.GetId("sheet.gen.root"), plUiRect(x + fWidth - fFolder + 10.0f, y, fFolder, 30.0f), sFolderLabel, plUiIcons::kFolder))
            ShowFolder(m_sProjectPath);
        y += 40.0f;

        if (bAnyFailed)
        {
            if (Kit::QuietButton(ref_ui, p, ref_ui.GetId("sheet.gen.output"), plUiRect(x - 10.0f, y, 200.0f, 30.0f), "Show the full output", Icons::kCode))
            {
                m_Sheet = Sheet::None;
                SelectScreen(Screen::Build);
                m_uiBuildTab = 2;
            }

            y += 40.0f;
        }

        m_fSheetContent = y - fTop + 10.0f;
        Kit::EndScroll(ref_ui);

        // Footer: how the run is going on the left, what to do on the right.
        plUiString note;
        plUiColor8 noteColor = p.m_InkSoft;
        if (bRunning)
        {
            const std::uint32_t uiTotal = static_cast<std::uint32_t>(m_GenerateRun.GetItems().size());
            note = plUiString8::Format("Generating {} of {}", uiTotal - m_GenerateRun.Count(GenerateStep::Waiting), uiTotal);
        }
        else if (IsBusy())
        {
            note = plUiString8::Format("{} is running.", m_sOperation);
            noteColor = p.m_Warn;
        }
        else if (bRunHere)
        {
            note = m_GenerateRun.Summary();
            noteColor = m_GenerateRun.Count(GenerateStep::Failed) > 0 ? p.m_Err : p.m_Ok;
        }

        ref_ui.Label(plUiFontSlot::Body, plUiRect(x, rect.Bottom(), 220.0f, kFooter), note, 12.5f, noteColor);

        AddSheetButton("Close", false, true);
        if (bRunning)
        {
            AddSheetButton("Cancel", false, false, !bGenerating, plUiIcons::kStop);
            if (uiClicked == 1 && bGenerating)
                CancelOperation();
        }
        else
        {
            plUiString label("Generate");
            if (ids.size() == 1)
                label += plUiString8::Concat(" ", FindGenerator(m_Generators, ids[0])->m_sName);
            else if (ids.size() > 1)
                plUiString8::AppendFormat(label, " {}", ids.size());
            const bool bCan = !ids.empty() && !IsBusy() && !sName.empty();
            AddSheetButton(label, true, false, !bCan);
            if (uiClicked == 1 && bCan)
                Generate(sKind, sName, ids);
        }

        if (uiClicked == 0)
            m_Sheet = Sheet::None;
    }
}
