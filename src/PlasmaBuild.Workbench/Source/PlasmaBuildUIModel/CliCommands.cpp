// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#include <PlasmaBuildUIModel/CliCommands.h>

#include <PlasmaBuildUIModel/Text.h>
#include <UiBase/UiString.h>

namespace PlasmaBuild::Workbench::Cli
{
    namespace
    {
        plUiString Join(plUiStringView sDirectory, plUiStringView sRelative)
        {
            plUiString path(sDirectory);
            plUiPath::Append(path, sRelative);
            plUiPath::MakeClean(path);
            return path;
        }

        /// "net10.0" is newer than "net9.0": compare the numbers, not the text.
        bool NewerFramework(const plUiString& a, const plUiString& b)
        {
            auto version = [](plUiStringView sName, std::uint32_t& out_uiMajor, std::uint32_t& out_uiMinor)
            {
                out_uiMajor = 0;
                out_uiMinor = 0;
                if (!sName.starts_with("net"))
                {
                    return;
                }

                const char* pEnd = nullptr;
                plUiStringView sNumbers(sName.data() + 3, (sName.data() + sName.size()));
                if (Text::ParseUInt(sNumbers, out_uiMajor, &pEnd) && pEnd != (sName.data() + sName.size()) && *pEnd == '.')
                {
                    Text::ParseUInt(plUiStringView(pEnd + 1, (sName.data() + sName.size())), out_uiMinor);
                }
            };

            std::uint32_t uiMajorA, uiMinorA, uiMajorB, uiMinorB;
            version(a, uiMajorA, uiMinorA);
            version(b, uiMajorB, uiMinorB);
            return uiMajorA != uiMajorB ? uiMajorA > uiMajorB : uiMinorA > uiMinorB;
        }

        void Add(Arguments& ref_arguments, std::initializer_list<plUiStringView> values)
        {
            for (plUiStringView sValue : values)
            {
                ref_arguments.emplace_back(sValue);
            }
        }
    }

    plUiString FindCli(const SearchContext& context)
    {
        auto exists = [&context](plUiStringView sPath)
        { return !sPath.empty() && context.m_FileExists != nullptr && context.m_FileExists(sPath); };

        if (exists(context.m_sExplicitExecutable))
        {
            return context.m_sExplicitExecutable;
        }

        plUiArray<plUiString> candidates;
        if (!context.m_sApplicationDirectory.empty())
        {
            candidates.push_back(Join(context.m_sApplicationDirectory, "plasmabuild.exe"));
            candidates.push_back(Join(context.m_sApplicationDirectory, "plasmabuild.dll"));

            // A development checkout builds the Workbench to src/PlasmaBuild.Workbench/Binaries/<Platform_Configuration>
            // and the CLI to src/PlasmaBuild.CLI/bin/<Configuration>/<TargetFramework>.
            for (plUiStringView sConfiguration : {plUiStringView("Debug"), plUiStringView("Release")})
            {
                const plUiString output = plUiString8::Concat("../../../PlasmaBuild.CLI/bin/", sConfiguration);
                const plUiString sOutput(Join(context.m_sApplicationDirectory, output));
                plUiArray<plUiString> frameworks;
                if (context.m_ListFrameworkFolders != nullptr)
                {
                    context.m_ListFrameworkFolders(sOutput, frameworks);
                }

                std::sort(frameworks.begin(), frameworks.end(), [](const plUiString& a, const plUiString& b)
                    { return NewerFramework(a, b); });
                for (const plUiString& sFramework : frameworks)
                {
                    plUiString cli(plUiString8::Concat(sFramework, "/plasmabuild.dll"));
                    candidates.push_back(Join(sOutput, cli));
                }
            }
        }

        if (!context.m_sInstallDirectory.empty())
        {
            candidates.push_back(Join(context.m_sInstallDirectory, "plasmabuild.exe"));
        }

        for (const plUiString& sDirectory : context.m_PathDirectories)
        {
            if (!sDirectory.empty())
            {
                candidates.push_back(Join(sDirectory, "plasmabuild.exe"));
            }
        }

        if (!context.m_sHomeDirectory.empty())
        {
            candidates.push_back(Join(context.m_sHomeDirectory, ".dotnet/tools/plasmabuild.exe"));
        }

        if (!context.m_sProgramFiles.empty())
        {
            candidates.push_back(Join(context.m_sProgramFiles, "PlasmaBuild/plasmabuild.exe"));
        }

        for (const plUiString& sCandidate : candidates)
        {
            if (exists(sCandidate))
            {
                return sCandidate;
            }
        }

        return {};
    }

    void MakeInvocation(plUiStringView sCliPath, const Arguments& arguments, plUiString& out_sProgram, Arguments& out_arguments)
    {
        out_arguments.clear();
        if (plUiString8::EndsWithNoCase(sCliPath, ".dll"))
        {
            out_sProgram = "dotnet";
            out_arguments.emplace_back(sCliPath);
        }
        else
        {
            out_sProgram = sCliPath;
        }

        plUiAppend(out_arguments, arguments);
    }

    plUiString CommandLine(plUiStringView sProgram, const Arguments& arguments)
    {
        plUiString line;
        auto append = [&line](plUiStringView sWord)
        {
            if (!line.empty())
            {
                line += " ";
            }

            const bool bQuote = sWord.empty() || Text::Contains(sWord, " ") || Text::Contains(sWord, "\t");
            if (bQuote)
            {
                line += plUiString8::Concat("\"", sWord, "\"");
            }
            else
            {
                line += sWord;
            }
        };

        append(sProgram);
        for (const plUiString& sArgument : arguments)
        {
            append(sArgument);
        }

        return line;
    }

    Arguments Inspect(plUiStringView sPlatform, plUiStringView sArchitecture, plUiStringView sConfiguration)
    {
        Arguments arguments;
        Add(arguments, {"inspect", "--format", "json"});
        if (!sPlatform.empty()) Add(arguments, {"--platform", sPlatform});
        if (!sArchitecture.empty()) Add(arguments, {"--arch", sArchitecture});
        if (!sConfiguration.empty()) Add(arguments, {"--configuration", sConfiguration});
        return arguments;
    }

    Arguments PlatformsList()
    {
        Arguments arguments;
        Add(arguments, {"platforms", "list", "--json"});
        return arguments;
    }

    Arguments Build(const BuildOptions& options)
    {
        Arguments arguments;
        Add(arguments, {options.m_bRebuild ? "rebuild" : "build", options.m_sTarget, "--platform", options.m_sPlatform, "--arch", options.m_sArchitecture,
                           "--configuration", options.m_sConfiguration, "--diagnostics-format", "visualstudio", "--emit-events"});
        if (options.m_uiJobs > 0)
        {
            plUiString jobs;
            jobs = plUiString8::Format("{}", options.m_uiJobs);
            Add(arguments, {"--jobs", jobs});
        }

        if (!options.m_sCoordinator.empty()) Add(arguments, {"--distribute", "--coordinator", options.m_sCoordinator});
        if (!options.m_sResultJsonPath.empty()) Add(arguments, {"--result-json", options.m_sResultJsonPath});
        if (!options.m_sTracePath.empty()) Add(arguments, {"--trace", options.m_sTracePath});
        return arguments;
    }

    Arguments Clean(plUiStringView sTarget, plUiStringView sPlatform, plUiStringView sConfiguration)
    {
        Arguments arguments;
        Add(arguments, {"clean", sTarget, "--platform", sPlatform, "--configuration", sConfiguration});
        return arguments;
    }

    Arguments GeneratorsList()
    {
        Arguments arguments;
        Add(arguments, {"generate", "list", "--json"});
        return arguments;
    }

    Arguments Create(plUiStringView sKind, plUiStringView sName, plUiStringView sFolder, plUiStringView sType, const plUiArray<plUiString>& related, bool bJson)
    {
        Arguments arguments;
        Add(arguments, {"create", sKind, sName, "--path", sFolder});
        if (!sType.empty()) Add(arguments, {"--type", sType});
        for (const plUiString& sRelated : related)
        {
            Add(arguments, {sKind == "target" ? "--module" : "--target", sRelated});
        }

        if (bJson) Add(arguments, {"--json"});
        return arguments;
    }

    Arguments CoordinatorStatus(plUiStringView sAddress)
    {
        Arguments arguments;
        Add(arguments, {"coordinator", "status", "--address", sAddress, "--json"});
        return arguments;
    }

    Arguments CoordinatorStart(std::uint16_t uiPort, plUiStringView sCachePath)
    {
        plUiString port;
        port = plUiString8::Format("{}", uiPort);
        Arguments arguments;
        Add(arguments, {"coordinator", "start", "--port", port, "--cas-path", sCachePath, "--quiet"});
        return arguments;
    }

    bool IsValidIdentifier(plUiStringView sName)
    {
        if (sName.empty())
        {
            return false;
        }

        bool bFirst = true;
        for (const char* p = sName.data(); p < (sName.data() + sName.size()); ++p)
        {
            const char c = *p;
            const bool bLetter = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '_';
            const bool bDigit = c >= '0' && c <= '9';
            if (bFirst ? !bLetter : !(bLetter || bDigit))
            {
                return false;
            }

            bFirst = false;
        }

        return true;
    }
}
