// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#include <PlasmaBuildUIModel/Generators.h>
#include <UiBase/UiString.h>
#include <UiTest/UiTest.h>

using namespace PlasmaBuild::Workbench;

namespace
{
    constexpr const char* kList = R"json({
  "generators": [
    {
      "id": "vs2026", "displayName": "Visual Studio 2026", "kind": "ide", "description": "SLNX solution and MSBuild projects",
      "platform": "Windows", "architecture": "X64", "available": true, "unavailableReason": null,
      "openFile": "{name}.slnx", "statusFile": "{name}.slnx", "outputs": ["{name}.slnx", "Intermediate/ProjectFiles/"],
      "workspaceArguments": ["generate", "workspace", "--ide", "vs2026", "--workspace", "{name}"],
      "targetArguments": ["generate", "project", "--ide", "vs2026", "--target", "{name}"]
    },
    {
      "id": "vscode", "displayName": "VS Code", "kind": "ide", "description": "Tasks",
      "platform": "Windows", "available": true, "openFile": "{name}.code-workspace", "statusFile": ".vscode/tasks.json",
      "outputs": ["{name}.code-workspace", ".vscode/"],
      "workspaceArguments": ["generate", "workspace", "--ide", "vscode", "--workspace", "{name}"],
      "targetArguments": ["generate", "project", "--ide", "vscode", "--target", "{name}"]
    },
    {
      "id": "xcode", "displayName": "Xcode", "kind": "ide", "platform": "Mac", "available": false,
      "unavailableReason": "Xcode projects are generated on macOS.", "openFile": "{name}.xcworkspace",
      "workspaceArguments": ["generate", "workspace", "--ide", "xcode", "--workspace", "{name}"],
      "targetArguments": ["generate", "project", "--ide", "xcode", "--target", "{name}"]
    },
    {
      "id": "compile-commands", "displayName": "compile_commands.json", "kind": "compilationDatabase", "platform": null,
      "available": true, "openFile": "compile_commands.json", "statusFile": "compile_commands.json", "outputs": ["compile_commands.json"],
      "workspaceArguments": ["generate", "compile-commands", "--workspace", "{name}", "--platform", "{platform}", "--configuration", "{configuration}",
        "--arch", "{arch}", "--output", "compile_commands.json"],
      "targetArguments": ["generate", "compile-commands", "--target", "{name}", "--platform", "{platform}", "--configuration", "{configuration}",
        "--arch", "{arch}", "--output", "compile_commands.json"]
    },
    { "displayName": "No id, so it is skipped" },
    { "id": "ninja" }
  ]
})json";

    plUiString Joined(const Cli::Arguments& arguments)
    {
        plUiString text;
        for (const plUiString& sArgument : arguments)
        {
            text += plUiString8::Concat(text.empty() ? "" : " ", sArgument);
        }

        return text;
    }

    GeneratorScope Scope(plUiStringView sKind, plUiStringView sName)
    {
        GeneratorScope scope;
        scope.m_sKind = sKind;
        scope.m_sName = sName;
        scope.m_sPlatform = "Linux";
        scope.m_sArchitecture = "ARM64";
        scope.m_sConfiguration = "Shipping";
        return scope;
    }
}

PLUI_CREATE_SIMPLE_TEST_GROUP(Generators);

PLUI_CREATE_SIMPLE_TEST(Generators, ReadsTheList)
{
    plUiArray<GeneratorInfo> generators;
    PLUI_TEST_BOOL(ReadGenerators(kList, generators));
    PLUI_TEST_INT(generators.size(), 5);

    const GeneratorInfo& vs = generators[0];
    PLUI_TEST_STRING(vs.m_sId, "vs2026");
    PLUI_TEST_STRING(vs.m_sName, "Visual Studio 2026");
    PLUI_TEST_BOOL(vs.IsIde());
    PLUI_TEST_BOOL(vs.m_bAvailable);
    PLUI_TEST_BOOL(!vs.UsesSelection());
    PLUI_TEST_STRING(vs.m_sPlatform, "Windows");
    PLUI_TEST_STRING(vs.m_sOpenFile, "{name}.slnx");
    PLUI_TEST_INT(vs.m_Outputs.size(), 2);
    PLUI_TEST_STRING(vs.m_Outputs[1], "Intermediate/ProjectFiles/");

    // The file that tells how old the generated files are is not always the one an IDE opens.
    PLUI_TEST_STRING(generators[1].m_sStatusFile, ".vscode/tasks.json");

    const GeneratorInfo& xcode = generators[2];
    PLUI_TEST_BOOL(!xcode.m_bAvailable);
    PLUI_TEST_STRING(xcode.m_sUnavailableReason, "Xcode projects are generated on macOS.");
    PLUI_TEST_STRING(xcode.m_sStatusFile, "{name}.xcworkspace"); // falls back to the file it opens

    const GeneratorInfo& database = generators[3];
    PLUI_TEST_BOOL(!database.IsIde());
    PLUI_TEST_BOOL(database.UsesSelection());
    PLUI_TEST_STRING(database.m_sPlatform, "");

    // A generator this Workbench has never heard of still lists, under its id.
    PLUI_TEST_STRING(generators[4].m_sName, "ninja");
    PLUI_TEST_BOOL(generators[4].m_bAvailable);
}

PLUI_CREATE_SIMPLE_TEST(Generators, RejectsTextWithoutAList)
{
    plUiArray<GeneratorInfo> generators;
    PLUI_TEST_BOOL(!ReadGenerators("Required command was not provided.\nUnrecognized command or argument 'list'.", generators));
    PLUI_TEST_BOOL(!ReadGenerators("{ \"platforms\": [] }", generators));
    PLUI_TEST_BOOL(!ReadGenerators("{ \"generators\": [] }", generators));
    PLUI_TEST_BOOL(generators.empty());
}

PLUI_CREATE_SIMPLE_TEST(Generators, BuildsTheArguments)
{
    plUiArray<GeneratorInfo> generators;
    PLUI_TEST_BOOL(ReadGenerators(kList, generators));

    PLUI_TEST_STRING(Joined(GeneratorArguments(generators[0], Scope("workspace", "Main"))), "generate workspace --ide vs2026 --workspace Main");
    PLUI_TEST_STRING(Joined(GeneratorArguments(generators[0], Scope("target", "Game"))), "generate project --ide vs2026 --target Game");
    PLUI_TEST_STRING(Joined(GeneratorArguments(generators[3], Scope("workspace", "Main"))),
        "generate compile-commands --workspace Main --platform Linux --configuration Shipping --arch ARM64 --output compile_commands.json");

    // An empty selection takes the Workbench's own platform.
    GeneratorScope scope;
    scope.m_sKind = "target";
    scope.m_sName = "Game";
    PLUI_TEST_STRING(Joined(GeneratorArguments(generators[3], scope)),
        "generate compile-commands --target Game --platform Windows --configuration Development --arch X64 --output compile_commands.json");

    // Nothing to run for a generator that gave no arguments.
    PLUI_TEST_BOOL(GeneratorArguments(generators[4], Scope("workspace", "Main")).empty());

    PLUI_TEST_STRING(GeneratorPath("{name}.slnx", "Main"), "Main.slnx");
    PLUI_TEST_STRING(GeneratorPath("{name}.xcworkspace/contents.xcworkspacedata", "Game"), "Game.xcworkspace/contents.xcworkspacedata");
    PLUI_TEST_STRING(GeneratorPath("CMakeLists.txt", "Game"), "CMakeLists.txt");
}

PLUI_CREATE_SIMPLE_TEST(Generators, DefaultsMatchWhatEveryCliGenerates)
{
    plUiArray<GeneratorInfo> generators;
    DefaultGenerators(generators);
    PLUI_TEST_INT(generators.size(), 8);

    for (const char* szId : {"vs2026", "vs2022", "vs2019", "vscode", "rider", "cmake", "xcode", "compile-commands"})
    {
        const GeneratorInfo* pGenerator = FindGenerator(generators, szId);
        PLUI_TEST_BOOL(pGenerator != nullptr);
        if (pGenerator != nullptr)
        {
            PLUI_TEST_BOOL(!pGenerator->m_sOpenFile.empty());
            PLUI_TEST_BOOL(!pGenerator->m_Outputs.empty());
            PLUI_TEST_BOOL(pGenerator->m_bAvailable == (pGenerator->m_sId != "xcode"));
        }
    }

    PLUI_TEST_STRING(Joined(GeneratorArguments(*FindGenerator(generators, "rider"), Scope("target", "Game"))), "generate project --ide rider --target Game");
    PLUI_TEST_STRING(Joined(GeneratorArguments(*FindGenerator(generators, "compile-commands"), Scope("target", "Game"))),
        "generate compile-commands --target Game --platform Linux --configuration Shipping --arch ARM64 --output compile_commands.json");
    PLUI_TEST_BOOL(!FindGenerator(generators, "xcode")->m_sUnavailableReason.empty());

    // Settings written before generators had ids hold the display name.
    PLUI_TEST_STRING(FindGenerator(generators, "Visual Studio 2022")->m_sId, "vs2022");
    PLUI_TEST_STRING(FindGenerator(generators, "VS Code")->m_sId, "vscode");
    PLUI_TEST_BOOL(FindGenerator(generators, "Eclipse") == nullptr);
}

PLUI_CREATE_SIMPLE_TEST(Generators, TellsHowCurrentGeneratedFilesAre)
{
    PLUI_TEST_BOOL(GetGeneratedState(0, 0, 0, 100) == GeneratedState::Missing);
    PLUI_TEST_BOOL(GetGeneratedState(0, 500, 0, 100) == GeneratedState::Missing); // the file was deleted since
    PLUI_TEST_BOOL(GetGeneratedState(200, 0, 0, 100) == GeneratedState::Fresh);
    PLUI_TEST_BOOL(GetGeneratedState(200, 0, 0, 300) == GeneratedState::Stale);

    // A generator leaves a file alone when its content did not change, so the run counts too.
    PLUI_TEST_BOOL(GetGeneratedState(200, 400, 0, 300) == GeneratedState::Fresh);
    PLUI_TEST_BOOL(GetGeneratedState(200, 250, 0, 300) == GeneratedState::Stale);

    // Rider and CMake both write CMakeLists.txt: the one that ran last owns it.
    PLUI_TEST_BOOL(GetGeneratedState(400, 200, 400, 100) == GeneratedState::Replaced);
    PLUI_TEST_BOOL(GetGeneratedState(400, 400, 200, 100) == GeneratedState::Fresh);
    PLUI_TEST_BOOL(GetGeneratedState(400, 0, 400, 100) == GeneratedState::Replaced);
}

PLUI_CREATE_SIMPLE_TEST(Generators, RunsSeveralOneAfterAnother)
{
    plUiArray<plUiString> ids;
    ids.push_back("vs2026");
    ids.push_back("cmake");
    ids.push_back("compile-commands");

    GenerateRun run;
    PLUI_TEST_BOOL(!run.IsRunning());
    PLUI_TEST_BOOL(!run.Finish(true, 1.0));

    run.Start(ids);
    PLUI_TEST_BOOL(run.IsRunning());
    PLUI_TEST_STRING(run.Current()->m_sGenerator, "vs2026");
    PLUI_TEST_BOOL(run.Find("cmake")->m_Step == GenerateStep::Waiting);
    PLUI_TEST_BOOL(run.Find("xcode") == nullptr);

    run.AddOutput("Compiling build rules...");
    PLUI_TEST_BOOL(run.Finish(true, 1.5));
    PLUI_TEST_BOOL(run.Find("vs2026")->m_Step == GenerateStep::Done);
    PLUI_TEST_BOOL(run.Find("vs2026")->m_fSeconds == 1.5);
    PLUI_TEST_STRING(run.Current()->m_sGenerator, "cmake");

    // A failure keeps what the CLI said, without colour codes, and the run carries on.
    run.AddOutput("Generating CMake workspace files...");
    run.AddOutput("\x1b[31mError:\x1b[0m No workspace found.");
    PLUI_TEST_BOOL(run.Finish(false, 0.4));
    PLUI_TEST_BOOL(run.Find("cmake")->m_Step == GenerateStep::Failed);
    PLUI_TEST_STRING(run.Find("cmake")->m_sError, "Error: No workspace found.");
    PLUI_TEST_STRING(run.Current()->m_sGenerator, "compile-commands");

    // The console breaks a long message into lines; the row shows it whole, with the hint that follows.
    {
        GenerateRun wrapped;
        plUiArray<plUiString> one;
        one.push_back("cmake");
        wrapped.Start(one);
        wrapped.AddOutput("\x1b[38;5;9mError:\x1b[0m Access to the path \r");
        wrapped.AddOutput("'C:/Users/Dev/AppData/Local/Temp/Projects/A-Long-Folder-Name/0123456789-0123456789-0123456\r");
        wrapped.AddOutput("78/CMakeLists.txt' is denied.\r");
        wrapped.AddOutput("Close the program that has it open.");
        wrapped.AddOutput("One");
        wrapped.AddOutput("Two, which is one line too many");
        PLUI_TEST_BOOL(!wrapped.Finish(false, 0.1));
        PLUI_TEST_STRING(wrapped.Find("cmake")->m_sError,
            "Error: Access to the path 'C:/Users/Dev/AppData/Local/Temp/Projects/A-Long-Folder-Name/0123456789-0123456789-012345678/CMakeLists.txt' is denied.\n"
            "Close the program that has it open.\nOne");
    }

    // Without an error line, the last thing it printed is the best there is.
    run.AddOutput("Could not create toolchain for Linux/ARM64.");
    run.AddOutput("   ");
    PLUI_TEST_BOOL(!run.Finish(false, 0.2));
    PLUI_TEST_STRING(run.Find("compile-commands")->m_sError, "Could not create toolchain for Linux/ARM64.");

    PLUI_TEST_BOOL(!run.IsRunning());
    PLUI_TEST_BOOL(run.Current() == nullptr);
    PLUI_TEST_INT(run.Count(GenerateStep::Done), 1);
    PLUI_TEST_INT(run.Count(GenerateStep::Failed), 2);
    PLUI_TEST_STRING(run.Summary(), "1 generated, 2 failed");
}

PLUI_CREATE_SIMPLE_TEST(Generators, CancelSkipsTheOnesThatDidNotStart)
{
    plUiArray<plUiString> ids;
    ids.push_back("vs2026");
    ids.push_back("cmake");
    ids.push_back("vscode");

    GenerateRun run;
    run.Start(ids);
    PLUI_TEST_BOOL(run.Finish(true, 1.0));
    run.Cancel();
    PLUI_TEST_BOOL(!run.IsRunning());
    PLUI_TEST_BOOL(run.Find("vs2026")->m_Step == GenerateStep::Done);
    PLUI_TEST_BOOL(run.Find("cmake")->m_Step == GenerateStep::Failed);
    PLUI_TEST_STRING(run.Find("cmake")->m_sError, "Cancelled.");
    PLUI_TEST_BOOL(run.Find("vscode")->m_Step == GenerateStep::Skipped);
    PLUI_TEST_STRING(run.Summary(), "1 generated, 1 failed, 1 not started");

    // A later exit of the cancelled process changes nothing.
    PLUI_TEST_BOOL(!run.Finish(false, 2.0));
    PLUI_TEST_STRING(run.Find("cmake")->m_sError, "Cancelled.");

    plUiArray<plUiString> none;
    run.Start(none);
    PLUI_TEST_BOOL(!run.IsRunning());
    PLUI_TEST_STRING(run.Summary(), "0 generated");
}
