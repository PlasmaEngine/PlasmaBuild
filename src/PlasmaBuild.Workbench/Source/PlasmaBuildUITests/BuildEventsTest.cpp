// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#include <PlasmaBuildUIModel/BuildEvents.h>
#include <PlasmaBuildUIModel/Diagnostics.h>
#include <PlasmaBuildUIModel/Platforms.h>
#include <PlasmaBuildUIModel/Trace.h>
#include <UiTest/UiTest.h>

using namespace PlasmaBuild::Workbench;

PLUI_CREATE_SIMPLE_TEST_GROUP(BuildOutput);

PLUI_CREATE_SIMPLE_TEST(BuildOutput, Diagnostics)
{
    Diagnostic diagnostic;
    PLUI_TEST_BOOL(ParseDiagnosticLine("C:\\Work\\Sample\\Game.cpp(12,5): error C2065: 'x': undeclared identifier", diagnostic));
    PLUI_TEST_BOOL(diagnostic.m_bError);
    PLUI_TEST_STRING(diagnostic.m_sFile, "C:\\Work\\Sample\\Game.cpp");
    PLUI_TEST_INT(diagnostic.m_uiLine, 12);
    PLUI_TEST_INT(diagnostic.m_uiColumn, 5);
    PLUI_TEST_STRING(diagnostic.m_sCode, "C2065");
    PLUI_TEST_STRING(diagnostic.m_sMessage, "'x': undeclared identifier");

    PLUI_TEST_BOOL(ParseDiagnosticLine("src/game.cpp:7:3: warning: unused variable 'y'", diagnostic));
    PLUI_TEST_BOOL(!diagnostic.m_bError);
    PLUI_TEST_STRING(diagnostic.m_sFile, "src/game.cpp");
    PLUI_TEST_INT(diagnostic.m_uiLine, 7);
    PLUI_TEST_STRING(diagnostic.m_sMessage, "unused variable 'y'");

    PLUI_TEST_BOOL(ParseDiagnosticLine("Game.obj : error LNK2019: unresolved external symbol Foo", diagnostic));
    PLUI_TEST_BOOL(diagnostic.m_bError);
    PLUI_TEST_STRING(diagnostic.m_sCode, "LNK2019");

    PLUI_TEST_BOOL(!ParseDiagnosticLine("Compiling Game.cpp", diagnostic));
    PLUI_TEST_BOOL(!ParseDiagnosticLine("", diagnostic));

    // The same message from two sources is one problem.
    Diagnostic a, b;
    ParseDiagnosticLine("C:/Work/A.h(3): warning C4100: unused parameter", a);
    ParseDiagnosticLine("c:/work/a.h(3): warning C4100: unused parameter", b);
    PLUI_TEST_STRING(a.Key(), b.Key());
}

PLUI_CREATE_SIMPLE_TEST(BuildOutput, Events)
{
    BuildEvent event;
    PLUI_TEST_BOOL(!ParseEventLine("[1/4] Compiling Game.cpp", event));
    PLUI_TEST_BOOL(!ParseEventLine("@@PB_EVENT@@{not json", event));

    PLUI_TEST_BOOL(ParseEventLine(R"(@@PB_EVENT@@{"eventType":"actionCompleted","target":"Game","module":"GameModule","actionId":"a7",)"
                                R"("action":"Game.cpp","actionType":"Compile","success":true,"cached":true,"remote":true,"agent":"build-02",)"
                                R"("durationMs":1250.5,"exitCode":0,"inputs":["Game.cpp"],"outputs":["Game.obj"],"standardOutput":"ok"})",
        event));
    PLUI_TEST_BOOL(event.m_Type == BuildEventType::ActionCompleted);
    PLUI_TEST_STRING(event.ActionKey(), "Game|a7");
    PLUI_TEST_STRING(event.m_sModule, "GameModule");
    PLUI_TEST_STRING(event.m_sAction, "Game.cpp");
    PLUI_TEST_BOOL(event.m_bSuccess && event.m_bCached && event.m_bRemote);
    PLUI_TEST_STRING(event.m_sAgent, "build-02");
    PLUI_TEST_DOUBLE(event.m_fDurationMs, 1250.5, 0.001);
    PLUI_TEST_INT(event.m_Outputs.size(), 1);
    PLUI_TEST_STRING(event.m_sStandardOutput, "ok");

    PLUI_TEST_BOOL(ParseEventLine(R"(@@PB_EVENT@@{"eventType":"buildResult","result":{"success":false,"exitCode":1,"durationMs":900,)"
                                R"("counts":{"totalActions":4,"executed":2,"failed":1,"skipped":1,"cached":0},)"
                                R"("targets":[{"name":"Game","status":"failed","durationMs":800}],)"
                                R"("warnings":[{"file":"B.cpp","line":2,"code":"C4100","message":"unused"}],)"
                                R"("errors":[{"file":"A.cpp","line":9,"column":4,"code":"C2065","message":"undeclared"}]}})",
        event));
    PLUI_TEST_BOOL(event.m_Type == BuildEventType::BuildResult);
    const BuildResult& result = event.m_Result;
    PLUI_TEST_BOOL(result.m_bValid && !result.m_bSuccess);
    PLUI_TEST_INT(result.m_iExitCode, 1);
    PLUI_TEST_INT(result.m_uiTotalActions, 4);
    PLUI_TEST_INT(result.m_uiFailed, 1);
    PLUI_TEST_INT(result.m_Diagnostics.size(), 2);
    PLUI_TEST_BOOL(result.m_Diagnostics[0].m_bError);
    PLUI_TEST_STRING(result.m_Diagnostics[0].m_sFile, "A.cpp");
    PLUI_TEST_INT(result.m_Diagnostics[0].m_uiColumn, 4);
    PLUI_TEST_BOOL(!result.m_Diagnostics[1].m_bError);
    PLUI_TEST_BOOL(result.FindTarget("Game") != nullptr);
    PLUI_TEST_STRING(result.FindTarget("Game")->m_sStatus, "failed");
    PLUI_TEST_BOOL(result.FindTarget("Tool") == nullptr);

    BuildResult file;
    PLUI_TEST_BOOL(ReadBuildResultFile(R"({"success":true,"exitCode":0,"counts":{"totalActions":3,"executed":3}})", file));
    PLUI_TEST_BOOL(file.m_bSuccess);
    PLUI_TEST_INT(file.m_uiExecuted, 3);
    PLUI_TEST_BOOL(!ReadBuildResultFile("nothing", file));
}

PLUI_CREATE_SIMPLE_TEST(BuildOutput, Trace)
{
    plUiArray<TracedAction> actions;
    PLUI_TEST_BOOL(!ReadTrace("[]", actions));

    PLUI_TEST_BOOL(ReadTrace(R"({"traceEvents":[)"
                           R"({"ph":"M","name":"process_name","pid":1,"args":{"name":"Game"}},)"
                           R"({"ph":"X","name":"Game.cpp","pid":1,"tid":3,"ts":2000,"dur":1500,"args":{"id":"a7","cached":false,"remote":true,"agent":"build-02"}},)"
                           R"({"ph":"X","name":"phase","pid":1,"tid":0,"ts":0,"dur":10,"args":{}}]})",
        actions));
    PLUI_TEST_INT(actions.size(), 1);
    PLUI_TEST_STRING(actions[0].ActionKey(), "Game|a7");
    PLUI_TEST_DOUBLE(actions[0].m_fStartMs, 2.0, 0.0001);
    PLUI_TEST_DOUBLE(actions[0].m_fDurationMs, 1.5, 0.0001);
    PLUI_TEST_INT(actions[0].m_uiSlot, 3);
    PLUI_TEST_BOOL(actions[0].m_bRemote);
    PLUI_TEST_STRING(actions[0].m_sAgent, "build-02");
}

PLUI_CREATE_SIMPLE_TEST(BuildOutput, Platforms)
{
    plUiArray<PlatformInfo> platforms;
    PLUI_TEST_BOOL(ReadPlatforms(R"({"platforms":[)"
                               R"({"name":"Windows","displayName":"Windows","architectures":["X64","ARM64"],"defaultArchitecture":"X64","isHost":true,)"
                               R"("sdk":{"status":"found","version":"10.0.26100"}},)"
                               R"({"name":"Linux","architectures":["X64"],"sdk":{"status":"notFound"}},)"
                               R"({"name":"WebAssembly","displayName":"WebAssembly","architectures":["Wasm32"],"defaultArchitecture":"Wasm32",)"
                               R"("isHost":false,"sdk":{"status":"found","version":"7.0.4"}}]})",
        platforms));
    PLUI_TEST_INT(platforms.size(), 3);

    const PlatformInfo* pWindows = FindPlatform(platforms, "Windows");
    PLUI_TEST_BOOL(pWindows != nullptr && pWindows->m_bIsHost && pWindows->HasSdk());
    PLUI_TEST_INT(pWindows->m_Architectures.size(), 2);
    PLUI_TEST_STRING(pWindows->SdkNote(), "SDK 10.0.26100");

    const PlatformInfo* pLinux = FindPlatform(platforms, "Linux");
    PLUI_TEST_BOOL(pLinux != nullptr && !pLinux->HasSdk());
    PLUI_TEST_STRING(pLinux->SdkNote(), "SDK not found");

    const PlatformInfo* pWebAssembly = FindPlatform(platforms, "WebAssembly");
    PLUI_TEST_BOOL(pWebAssembly != nullptr && !pWebAssembly->m_bIsHost && pWebAssembly->HasSdk());
    PLUI_TEST_INT(pWebAssembly->m_Architectures.size(), 1);
    PLUI_TEST_STRING(pWebAssembly->m_Architectures[0], "Wasm32");
    PLUI_TEST_STRING(pWebAssembly->SdkNote(), "SDK 7.0.4");
    PLUI_TEST_BOOL(FindPlatform(platforms, "Mac") == nullptr);
}
