// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#include <PlasmaBuildUIModel/Generators.h>

#include <PlasmaBuildUIModel/Json.h>
#include <PlasmaBuildUIModel/Text.h>
#include <UiBase/UiMath.h>
#include <UiBase/UiString.h>

namespace PlasmaBuild::Workbench
{
    namespace
    {
        void ReadArguments(const plUiJsonValue& json, plUiStringView sKey, Cli::Arguments& out_arguments)
        {
            Json::StringList(json, sKey, out_arguments);
        }

        void Add(Cli::Arguments& ref_arguments, std::initializer_list<plUiStringView> values)
        {
            for (plUiStringView sValue : values)
            {
                ref_arguments.emplace_back(sValue);
            }
        }

        void AddIde(plUiArray<GeneratorInfo>& ref_generators, plUiStringView sId, plUiStringView sName, plUiStringView sDescription, plUiStringView sOpenFile,
            plUiStringView sStatusFile, std::initializer_list<plUiStringView> outputs)
        {
            GeneratorInfo& generator = ref_generators.emplace_back();
            generator.m_sId = sId;
            generator.m_sName = sName;
            generator.m_sKind = "ide";
            generator.m_sDescription = sDescription;
            generator.m_sOpenFile = sOpenFile;
            generator.m_sStatusFile = sStatusFile;
            for (plUiStringView sOutput : outputs)
            {
                generator.m_Outputs.emplace_back(sOutput);
            }

            Add(generator.m_WorkspaceArguments, {"generate", "workspace", "--ide", sId, "--workspace", "{name}"});
            Add(generator.m_TargetArguments, {"generate", "project", "--ide", sId, "--target", "{name}"});
        }

        /// The text without terminal colour sequences and without its line end.
        plUiString Plain(plUiStringView sLine)
        {
            plUiString plain;
            for (const char* p = sLine.data(); p < (sLine.data() + sLine.size()); ++p)
            {
                if (*p == '\x1b' && p + 1 < (sLine.data() + sLine.size()) && p[1] == '[')
                {
                    p += 2;
                    while (p < (sLine.data() + sLine.size()) && !((*p >= 'A' && *p <= 'Z') || (*p >= 'a' && *p <= 'z')))
                    {
                        ++p;
                    }

                    continue;
                }

                plain += plUiStringView(p, 1);
            }

            Text::TrimRight(plain, "\r\n");
            return plain;
        }
    }

    bool GeneratorInfo::UsesSelection() const
    {
        for (const Cli::Arguments* pArguments : {&m_WorkspaceArguments, &m_TargetArguments})
        {
            for (const plUiString& sArgument : *pArguments)
            {
                if (sArgument == "{platform}" || sArgument == "{arch}" || sArgument == "{configuration}")
                {
                    return true;
                }
            }
        }

        return false;
    }

    bool ReadGenerators(plUiStringView sJson, plUiArray<GeneratorInfo>& out_generators)
    {
        out_generators.clear();

        plUiJsonValue root;
        if (!Json::ParseObject(sJson, root))
        {
            return false;
        }

        const plUiJsonValue::ArrayType* pGenerators = Json::Array(root, "generators");
        if (pGenerators == nullptr)
        {
            return false;
        }

        for (const plUiJsonValue& value : *pGenerators)
        {
            if (!value.IsObject())
            {
                continue;
            }

            const plUiJsonValue& json = value;
            GeneratorInfo generator;
            generator.m_sId = Json::String(json, "id");
            if (generator.m_sId.empty())
            {
                continue;
            }

            generator.m_sName = Json::String(json, "displayName", generator.m_sId);
            generator.m_sKind = Json::String(json, "kind", "ide");
            generator.m_sDescription = Json::String(json, "description");
            generator.m_sPlatform = Json::String(json, "platform");
            generator.m_bAvailable = Json::Bool(json, "available", true);
            generator.m_sUnavailableReason = Json::String(json, "unavailableReason");
            generator.m_sOpenFile = Json::String(json, "openFile");
            generator.m_sStatusFile = Json::String(json, "statusFile", generator.m_sOpenFile);
            Json::StringList(json, "outputs", generator.m_Outputs);
            ReadArguments(json, "workspaceArguments", generator.m_WorkspaceArguments);
            ReadArguments(json, "targetArguments", generator.m_TargetArguments);
            out_generators.push_back(std::move(generator));
        }

        return !out_generators.empty();
    }

    void DefaultGenerators(plUiArray<GeneratorInfo>& out_generators)
    {
        out_generators.clear();
        AddIde(out_generators, "vs2026", "Visual Studio 2026", "SLNX solution and MSBuild projects", "{name}.slnx", "{name}.slnx",
            {"{name}.slnx", "Intermediate/ProjectFiles/"});
        AddIde(out_generators, "vs2022", "Visual Studio 2022", "Solution and MSBuild projects", "{name}.sln", "{name}.sln", {"{name}.sln", "Intermediate/ProjectFiles/"});
        AddIde(out_generators, "vs2019", "Visual Studio 2019", "Solution and MSBuild projects", "{name}.sln", "{name}.sln", {"{name}.sln", "Intermediate/ProjectFiles/"});
        AddIde(out_generators, "vscode", "VS Code", "Tasks, launch configurations and IntelliSense", "{name}.code-workspace", ".vscode/tasks.json",
            {"{name}.code-workspace", ".vscode/"});
        AddIde(out_generators, "rider", "Rider", "CMake model that builds through PlasmaBuild", "CMakeLists.txt", "CMakeLists.txt", {"CMakeLists.txt"});
        AddIde(out_generators, "cmake", "CMake", "CMakeLists.txt that builds with CMake itself", "CMakeLists.txt", "CMakeLists.txt", {"CMakeLists.txt"});
        AddIde(out_generators, "xcode", "Xcode", "Workspace with a scheme per target", "{name}.xcworkspace", "{name}.xcworkspace/contents.xcworkspacedata",
            {"{name}.xcworkspace", "Intermediate/ProjectFiles/Xcode/"});
        // The Workbench runs on Windows, and the CLI writes Xcode projects on macOS only.
        out_generators.back().m_bAvailable = false;
        out_generators.back().m_sUnavailableReason = "Xcode projects are generated on macOS with Xcode or the Command Line Tools installed.";
        out_generators.back().m_sPlatform = "Mac";

        GeneratorInfo& database = out_generators.emplace_back();
        database.m_sId = "compile-commands";
        database.m_sName = "compile_commands.json";
        database.m_sKind = "compilationDatabase";
        database.m_sDescription = "Compilation database for clangd and other tools";
        database.m_sOpenFile = "compile_commands.json";
        database.m_sStatusFile = "compile_commands.json";
        database.m_Outputs.push_back("compile_commands.json");
        for (bool bWorkspace : {true, false})
        {
            Add(bWorkspace ? database.m_WorkspaceArguments : database.m_TargetArguments,
                {"generate", "compile-commands", bWorkspace ? "--workspace" : "--target", "{name}", "--platform", "{platform}", "--configuration", "{configuration}",
                    "--arch", "{arch}", "--output", "compile_commands.json"});
        }
    }

    const GeneratorInfo* FindGenerator(const plUiArray<GeneratorInfo>& generators, plUiStringView sIdOrName)
    {
        for (const GeneratorInfo& generator : generators)
        {
            if (plUiString8::IsEqualNoCase(plUiStringView(generator.m_sId), sIdOrName))
            {
                return &generator;
            }
        }

        for (const GeneratorInfo& generator : generators)
        {
            if (plUiString8::IsEqualNoCase(plUiStringView(generator.m_sName), sIdOrName))
            {
                return &generator;
            }
        }

        return nullptr;
    }

    Cli::Arguments GeneratorArguments(const GeneratorInfo& generator, const GeneratorScope& scope)
    {
        Cli::Arguments arguments;
        for (const plUiString& sPattern : scope.m_sKind == "workspace" ? generator.m_WorkspaceArguments : generator.m_TargetArguments)
        {
            plUiString argument(sPattern);
            plUiString8::ReplaceAll(argument, "{name}", scope.m_sName);
            plUiString8::ReplaceAll(argument, "{platform}", scope.m_sPlatform.empty() ? plUiStringView("Windows") : plUiStringView(scope.m_sPlatform));
            plUiString8::ReplaceAll(argument, "{arch}", scope.m_sArchitecture.empty() ? plUiStringView("X64") : plUiStringView(scope.m_sArchitecture));
            plUiString8::ReplaceAll(argument, "{configuration}", scope.m_sConfiguration.empty() ? plUiStringView("Development") : plUiStringView(scope.m_sConfiguration));
            arguments.push_back(argument);
        }

        return arguments;
    }

    plUiString GeneratorPath(plUiStringView sPattern, plUiStringView sName)
    {
        plUiString path(sPattern);
        plUiString8::ReplaceAll(path, "{name}", sName);
        return path;
    }

    GeneratedState GetGeneratedState(std::uint64_t uiFileTime, std::uint64_t uiOwnRun, std::uint64_t uiOtherRun, std::uint64_t uiNewestRule)
    {
        if (uiFileTime == 0)
        {
            return GeneratedState::Missing;
        }

        if (uiOtherRun > uiOwnRun)
        {
            return GeneratedState::Replaced;
        }

        return plUiMath::Max(uiFileTime, uiOwnRun) < uiNewestRule ? GeneratedState::Stale : GeneratedState::Fresh;
    }

    void GenerateRun::Start(const plUiArray<plUiString>& generators)
    {
        m_Items.clear();
        m_uiCurrent = 0;
        m_sLastLine.clear();
        m_Wrap = Wrap::None;
        for (const plUiString& sGenerator : generators)
        {
            m_Items.emplace_back().m_sGenerator = sGenerator;
        }

        if (!m_Items.empty())
        {
            m_Items[0].m_Step = GenerateStep::Running;
        }
    }

    const GenerateRun::Item* GenerateRun::Find(plUiStringView sGenerator) const
    {
        for (const Item& item : m_Items)
        {
            if (item.m_sGenerator == sGenerator)
            {
                return &item;
            }
        }

        return nullptr;
    }

    std::uint32_t GenerateRun::Count(GenerateStep step) const
    {
        std::uint32_t uiCount = 0;
        for (const Item& item : m_Items)
        {
            uiCount += item.m_Step == step ? 1 : 0;
        }

        return uiCount;
    }

    void GenerateRun::AddOutput(plUiStringView sLine)
    {
        if (!IsRunning())
        {
            return;
        }

        // The console wraps long lines at 80 columns, so a line that filled it, or broke at a space, carries on in the
        // next one.
        const plUiString sRaw(Plain(sLine));
        plUiString text(sRaw);
        Text::Trim(text, " \t");
        if (text.empty())
        {
            return;
        }

        const Wrap wrap = m_Wrap;
        m_Wrap = sRaw.ends_with(" ") ? Wrap::AtSpace : plUiUtf8::CountCharacters(sRaw) >= 78 ? Wrap::InWord : Wrap::None;
        m_sLastLine = text;

        // From the first line that reports an error on; the rest is in the Output tab.
        Item& item = m_Items[m_uiCurrent];
        plUiString error(item.m_sError);
        if (error.empty())
        {
            if (Text::ContainsNoCase(text, "error"))
            {
                item.m_sError = text;
            }

            return;
        }

        if (wrap != Wrap::None)
        {
            error += plUiString8::Concat(wrap == Wrap::AtSpace ? " " : "", text);
        }
        else
        {
            std::uint32_t uiLines = 1;
            for (const char* p = error.data(); *p != '\0'; ++p)
            {
                uiLines += *p == '\n' ? 1 : 0;
            }

            if (uiLines >= 3)
            {
                return;
            }

            error += plUiString8::Concat("\n", text);
        }

        if (error.size() <= 600)
        {
            item.m_sError = error;
        }
    }

    bool GenerateRun::Finish(bool bSuccess, double fSeconds)
    {
        if (!IsRunning())
        {
            return false;
        }

        Item& item = m_Items[m_uiCurrent];
        item.m_Step = bSuccess ? GenerateStep::Done : GenerateStep::Failed;
        item.m_fSeconds = fSeconds;
        if (bSuccess)
        {
            item.m_sError.clear();
        }
        else if (item.m_sError.empty())
        {
            item.m_sError = m_sLastLine.empty() ? plUiString("The CLI stopped without saying why.") : m_sLastLine;
        }

        m_sLastLine.clear();
        m_Wrap = Wrap::None;
        ++m_uiCurrent;
        if (m_uiCurrent < m_Items.size())
        {
            m_Items[m_uiCurrent].m_Step = GenerateStep::Running;
            return true;
        }

        return false;
    }

    void GenerateRun::Cancel()
    {
        for (std::uint32_t i = m_uiCurrent; i < m_Items.size(); ++i)
        {
            Item& item = m_Items[i];
            if (item.m_Step == GenerateStep::Running)
            {
                item.m_Step = GenerateStep::Failed;
                item.m_sError = "Cancelled.";
            }
            else
            {
                item.m_Step = GenerateStep::Skipped;
            }
        }

        m_uiCurrent = static_cast<std::uint32_t>(m_Items.size());
    }

    plUiString GenerateRun::Summary() const
    {
        const std::uint32_t uiDone = Count(GenerateStep::Done);
        const std::uint32_t uiFailed = Count(GenerateStep::Failed);
        const std::uint32_t uiSkipped = Count(GenerateStep::Skipped);
        plUiString summary;
        summary = plUiString8::Format("{} generated", uiDone);
        if (uiFailed > 0)
        {
            plUiString8::AppendFormat(summary, ", {} failed", uiFailed);
        }

        if (uiSkipped > 0)
        {
            plUiString8::AppendFormat(summary, ", {} not started", uiSkipped);
        }

        return summary;
    }
}
