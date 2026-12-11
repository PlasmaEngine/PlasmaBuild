// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#include <PlasmaBuildUIModel/CliCommands.h>
#include <PlasmaBuildUIModel/Coordinator.h>
#include <PlasmaBuildUIModel/QtSettingsImport.h>
#include <UiBase/UiString.h>
#include <UiTest/UiTest.h>

using namespace PlasmaBuild::Workbench;

namespace
{
    plUiString Joined(const Cli::Arguments& arguments)
    {
        plUiString text;
        for (const plUiString& sArgument : arguments)
        {
            text += plUiString8::Concat(text.empty() ? "" : " ", sArgument);
        }

        return text;
    }

    struct FakeDisk
    {
        plUiArray<plUiString> m_Files;
        plUiArray<plUiString> m_Frameworks;

        bool Exists(plUiStringView sPath) const { return plUiContains(m_Files, sPath); }
        void List(plUiStringView, plUiArray<plUiString>& out_folders) const { out_folders = m_Frameworks; }
    };

    Cli::SearchContext Context(const FakeDisk& disk)
    {
        Cli::SearchContext context;
        context.m_sApplicationDirectory = "C:/Repo/src/PlasmaBuild.Workbench/Binaries/Windows_Development";
        context.m_sHomeDirectory = "C:/Users/Dev";
        context.m_sProgramFiles = "C:/Program Files";
        context.m_PathDirectories.push_back("C:/Tools");
        context.m_FileExists = std::bind_front(&FakeDisk::Exists, &disk);
        context.m_ListFrameworkFolders = std::bind_front(&FakeDisk::List, &disk);
        return context;
    }
}

PLUI_CREATE_SIMPLE_TEST_GROUP(Cli);

PLUI_CREATE_SIMPLE_TEST(Cli, FindsTheCli)
{
    FakeDisk disk;
    PLUI_TEST_STRING(Cli::FindCli(Context(disk)), "");

    disk.m_Files.push_back("C:/Program Files/PlasmaBuild/plasmabuild.exe");
    PLUI_TEST_STRING(Cli::FindCli(Context(disk)), "C:/Program Files/PlasmaBuild/plasmabuild.exe");

    disk.m_Files.push_back("C:/Tools/plasmabuild.exe");
    PLUI_TEST_STRING(Cli::FindCli(Context(disk)), "C:/Tools/plasmabuild.exe");

    // A CLI built in the repository wins over an installed one, the newest .NET first.
    disk.m_Frameworks.push_back("net9.0");
    disk.m_Frameworks.push_back("net10.0");
    disk.m_Files.push_back("C:/Repo/src/PlasmaBuild.CLI/bin/Debug/net9.0/plasmabuild.dll");
    PLUI_TEST_STRING(Cli::FindCli(Context(disk)), "C:/Repo/src/PlasmaBuild.CLI/bin/Debug/net9.0/plasmabuild.dll");
    disk.m_Files.push_back("C:/Repo/src/PlasmaBuild.CLI/bin/Debug/net10.0/plasmabuild.dll");
    PLUI_TEST_STRING(Cli::FindCli(Context(disk)), "C:/Repo/src/PlasmaBuild.CLI/bin/Debug/net10.0/plasmabuild.dll");

    // The installed layout puts it beside the Workbench.
    disk.m_Files.push_back("C:/Repo/src/PlasmaBuild.Workbench/Binaries/Windows_Development/plasmabuild.exe");
    PLUI_TEST_STRING(Cli::FindCli(Context(disk)), "C:/Repo/src/PlasmaBuild.Workbench/Binaries/Windows_Development/plasmabuild.exe");

    Cli::SearchContext context = Context(disk);
    context.m_sExplicitExecutable = "D:/Custom/plasmabuild.exe";
    disk.m_Files.push_back("D:/Custom/plasmabuild.exe");
    PLUI_TEST_STRING(Cli::FindCli(context), "D:/Custom/plasmabuild.exe");
}

PLUI_CREATE_SIMPLE_TEST(Cli, CommandLines)
{
    plUiString sProgram;
    Cli::Arguments arguments;
    Cli::MakeInvocation("C:/Repo/plasmabuild.dll", Cli::PlatformsList(), sProgram, arguments);
    PLUI_TEST_STRING(sProgram, "dotnet");
    PLUI_TEST_STRING(Joined(arguments), "C:/Repo/plasmabuild.dll platforms list --json");

    Cli::MakeInvocation("C:/Program Files/PlasmaBuild/plasmabuild.exe", Cli::Inspect("Windows", "", "Debug"), sProgram, arguments);
    PLUI_TEST_STRING(sProgram, "C:/Program Files/PlasmaBuild/plasmabuild.exe");
    PLUI_TEST_STRING(Joined(arguments), "inspect --format json --platform Windows --configuration Debug");
    PLUI_TEST_STRING(Cli::CommandLine(sProgram, arguments), "\"C:/Program Files/PlasmaBuild/plasmabuild.exe\" inspect --format json --platform Windows --configuration Debug");

    Cli::BuildOptions options;
    options.m_sTarget = "Game";
    options.m_sPlatform = "Windows";
    options.m_sArchitecture = "X64";
    options.m_sConfiguration = "Development";
    options.m_uiJobs = 12;
    PLUI_TEST_STRING(Joined(Cli::Build(options)),
        "build Game --platform Windows --arch X64 --configuration Development --diagnostics-format visualstudio --emit-events --jobs 12");

    options.m_bRebuild = true;
    options.m_uiJobs = 0;
    options.m_sCoordinator = "127.0.0.1:5051";
    options.m_sResultJsonPath = "C:/Temp/result.json";
    options.m_sTracePath = "C:/Temp/trace.json";
    PLUI_TEST_STRING(Joined(Cli::Build(options)),
        "rebuild Game --platform Windows --arch X64 --configuration Development --diagnostics-format visualstudio --emit-events "
        "--distribute --coordinator 127.0.0.1:5051 --result-json C:/Temp/result.json --trace C:/Temp/trace.json");

    PLUI_TEST_STRING(Joined(Cli::Clean("Game", "Windows", "Debug")), "clean Game --platform Windows --configuration Debug");
    PLUI_TEST_STRING(Joined(Cli::GeneratorsList()), "generate list --json");

    plUiArray<plUiString> related;
    related.push_back("CoreModule");
    related.push_back("GameModule");
    PLUI_TEST_STRING(Joined(Cli::Create("target", "Tool", "Source", "Executable", related, true)),
        "create target Tool --path Source --type Executable --module CoreModule --module GameModule --json");
    related.resize(1);
    PLUI_TEST_STRING(Joined(Cli::Create("module", "Net", ".", "", related, false)), "create module Net --path . --target CoreModule");

    PLUI_TEST_STRING(Joined(Cli::CoordinatorStatus("127.0.0.1:5051")), "coordinator status --address 127.0.0.1:5051 --json");
    PLUI_TEST_STRING(Joined(Cli::CoordinatorStart(6000, "C:/Cache")), "coordinator start --port 6000 --cas-path C:/Cache --quiet");

    PLUI_TEST_BOOL(Cli::IsValidIdentifier("Game_2"));
    PLUI_TEST_BOOL(Cli::IsValidIdentifier("_Internal"));
    PLUI_TEST_BOOL(!Cli::IsValidIdentifier("2Game"));
    PLUI_TEST_BOOL(!Cli::IsValidIdentifier("My Game"));
    PLUI_TEST_BOOL(!Cli::IsValidIdentifier(""));
}

PLUI_CREATE_SIMPLE_TEST(Cli, Coordinator)
{
    PLUI_TEST_STRING(NormalizeCoordinatorAddress(""), "127.0.0.1:5051");
    PLUI_TEST_STRING(NormalizeCoordinatorAddress(" http://localhost:6000/ "), "127.0.0.1:6000");
    PLUI_TEST_STRING(NormalizeCoordinatorAddress("https://build-host:7000"), "build-host:7000");
    PLUI_TEST_INT(CoordinatorPort("127.0.0.1:6000"), 6000);
    PLUI_TEST_INT(CoordinatorPort("build-host"), kDefaultCoordinatorPort);
    PLUI_TEST_INT(CoordinatorPort("build-host:x"), kDefaultCoordinatorPort);

    PLUI_TEST_BOOL(!ReadCoordinatorStatus("", true).m_bOnline);
    PLUI_TEST_BOOL(!ReadCoordinatorStatus(R"({"online":true})", false).m_bOnline);

    const CoordinatorStatus status = ReadCoordinatorStatus(R"({"online":true,"version":"0.1.0","startTime":1700000000000,"activeAgents":2,)"
                                                           R"("registeredAgents":3,"queuedOperations":1,"cacheHits":3,"cacheMisses":1,"casSizeBytes":4096,)"
                                                           R"("agents":[{"agentId":"a","activeActions":2,"maxConcurrency":8,"toolchains":["MSVC",{"name":"Clang"}]},)"
                                                           R"({"agentId":"b","activeActions":1,"maxConcurrency":4}],)"
                                                           R"("operations":[{"operationName":"old","state":"Completed","queuedTimestamp":10},)"
                                                           R"({"operationName":"new","state":"Failed","queuedTimestamp":20,"exitCode":2}]})",
        true);
    PLUI_TEST_BOOL(status.m_bOnline);
    PLUI_TEST_STRING(status.m_sVersion, "0.1.0");
    PLUI_TEST_INT(status.m_uiActiveAgents, 2);
    PLUI_TEST_INT(status.SlotsInUse(), 3);
    PLUI_TEST_INT(status.SlotCapacity(), 12);
    PLUI_TEST_DOUBLE(status.HitRate(), 75.0, 0.001);
    PLUI_TEST_INT(status.m_Agents[0].m_Toolchains.size(), 2);
    PLUI_TEST_STRING(status.m_Agents[0].m_Toolchains[1], "Clang");
    PLUI_TEST_STRING(status.m_Operations[0].m_sName, "new");
    PLUI_TEST_INT(status.m_Operations[0].m_iExitCode, 2);

    PLUI_TEST_BOOL(CoordinatorStatus().HitRate() < 0.0);
}

PLUI_CREATE_SIMPLE_TEST(Cli, QtSettings)
{
    // The first 16 hex digits of SHA-1("c:/work/sample"), as the Qt Workbench keyed a project.
    PLUI_TEST_STRING(QtSettings::ProjectKey("C:/Work/Sample", "history"), "projects/07890cdbfe141a0e/history");

    PLUI_TEST_STRING(QtSettings::Unquote("dark"), "dark");
    PLUI_TEST_STRING(QtSettings::Unquote("@@at"), "@at");
    PLUI_TEST_STRING(QtSettings::Unquote("@Invalid()"), "");

    // Reading must not fail when the Qt Workbench was never installed.
    plUiArray<QtSettings::Value> values;
    QtSettings::Read(values);
}
