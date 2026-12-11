// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#include <PlasmaBuildUIModel/BuildState.h>
#include <UiTest/UiTest.h>

using namespace PlasmaBuild::Workbench;

namespace
{
    BuildEvent Event(BuildEventType type, plUiStringView sTarget, plUiStringView sId, plUiStringView sModule = {})
    {
        BuildEvent event;
        event.m_Type = type;
        event.m_sTarget = sTarget;
        event.m_sActionId = sId;
        event.m_sModule = sModule;
        return event;
    }

    BuildEvent Completed(plUiStringView sTarget, plUiStringView sId, bool bSuccess, bool bCached, double fDurationMs, plUiStringView sError = {})
    {
        BuildEvent event = Event(BuildEventType::ActionCompleted, sTarget, sId);
        event.m_bSuccess = bSuccess;
        event.m_bCached = bCached;
        event.m_fDurationMs = fDurationMs;
        event.m_sStandardError = sError;
        return event;
    }
}

PLUI_CREATE_SIMPLE_TEST_GROUP(Build);

PLUI_CREATE_SIMPLE_TEST(Build, FollowsTheEvents)
{
    BuildState build;
    build.m_sLocalAgentName = "THIS-PC";
    build.Begin("Build", "Game", "Windows", "X64", "Development", "this PC", false, 1000);
    PLUI_TEST_BOOL(build.m_Phase == BuildPhase::Running);

    PLUI_TEST_INT(build.ApplyEvent(Event(BuildEventType::ActionPlan, "Game", "a1", "GameModule"), 0), 0);
    PLUI_TEST_INT(build.ApplyEvent(Event(BuildEventType::ActionPlan, "Game", "a2", "GameModule"), 0), 1);
    PLUI_TEST_INT(build.ApplyEvent(Event(BuildEventType::ActionPlan, "Game", "a3", "Target:post"), 0), 2);
    PLUI_TEST_INT(build.ApplyEvent(Event(BuildEventType::ActionPlan, "Tool", "a1", "ToolModule"), 0), 3);
    PLUI_TEST_INT(build.ApplyEvent(Event(BuildEventType::ModulePlan, "Game", ""), 0), -1);

    // Action ids repeat between targets; the key tells them apart.
    PLUI_TEST_INT(build.GetActions().size(), 4);
    PLUI_TEST_STRING(build.FindAction("Game|a3")->m_sModule, "Post-build steps");
    PLUI_TEST_STRING(build.FindAction("Game|a1")->m_sName, "a1");

    build.ApplyEvent(Event(BuildEventType::ActionStarted, "Game", "a1"), 100);
    PLUI_TEST_BOOL(build.FindAction("Game|a1")->m_State == ActionState::Running);
    PLUI_TEST_DOUBLE(build.FindAction("Game|a1")->m_fStartMs, 100.0, 0.001);

    // A later event without a module keeps the one already known.
    build.ApplyEvent(Completed("Game", "a1", true, false, 400), 500);
    const BuildAction* pA1 = build.FindAction("Game|a1");
    PLUI_TEST_BOOL(pA1->m_State == ActionState::Done);
    PLUI_TEST_STRING(pA1->m_sModule, "GameModule");
    PLUI_TEST_STRING(pA1->m_sAgent, "THIS-PC");
    PLUI_TEST_DOUBLE(pA1->m_fEndMs, 500.0, 0.001);

    build.ApplyEvent(Completed("Game", "a2", false, false, 300, "Game.cpp(4): error C2065: 'x': undeclared identifier\nnote: see Game.h"), 800);
    PLUI_TEST_BOOL(build.FindAction("Game|a2")->m_State == ActionState::Failed);
    PLUI_TEST_DOUBLE(build.FindAction("Game|a2")->m_fStartMs, 500.0, 0.001); // never started: derived from the duration
    PLUI_TEST_INT(build.GetProblems().size(), 1);
    PLUI_TEST_STRING(build.GetProblems()[0].m_sActionKey, "Game|a2");

    build.ApplyEvent(Completed("Tool", "a1", true, true, 5), 810);
    build.ApplyEvent(Event(BuildEventType::TargetCompleted, "Game", ""), 820);
    PLUI_TEST_BOOL(build.FindAction("Game|a3")->m_State == ActionState::NotRun); // target failed

    BuildCounts counts = build.Counts();
    PLUI_TEST_INT(counts.m_uiTotal, 4);
    PLUI_TEST_INT(counts.m_uiRan, 1);
    PLUI_TEST_INT(counts.m_uiRanLocal, 1);
    PLUI_TEST_INT(counts.m_uiCached, 1);
    PLUI_TEST_INT(counts.m_uiFailed, 1);
    PLUI_TEST_INT(counts.m_uiNotRun, 1);
    PLUI_TEST_INT(counts.Finished(), 4);

    plUiArray<ModuleProgress> modules;
    build.Modules(modules);
    PLUI_TEST_INT(modules.size(), 3);
    PLUI_TEST_STRING(modules[0].m_sModule, "GameModule");
    PLUI_TEST_INT(modules[0].m_uiTotal, 2);
    PLUI_TEST_INT(modules[0].m_uiFailed, 1);

    plUiArray<std::uint32_t> slowest;
    build.SlowestActions(5, slowest);
    PLUI_TEST_INT(slowest.size(), 2); // cached and not-run actions did no work
    PLUI_TEST_STRING(build.GetActions()[slowest[0]].m_sKey, "Game|a1");

    build.Finish(false, false, 900);
    PLUI_TEST_BOOL(build.m_Phase == BuildPhase::Failed);
    PLUI_TEST_INT(build.ErrorCount(), 1);
    PLUI_TEST_INT(build.WarningCount(), 0);
}

PLUI_CREATE_SIMPLE_TEST(Build, ProblemsAndResult)
{
    BuildState build;
    build.Begin("Build", "Game", "Windows", "X64", "Development", "this PC", false, 0);

    // The same header warning from two sources is one problem.
    build.ScanOutput("A.h(3): warning C4100: unused\nA.h(3): warning C4100: unused\nB.cpp(1): error C1083: missing", "Game|a1");
    PLUI_TEST_INT(build.GetProblems().size(), 2);

    // The result's diagnostics replace the scanned ones and keep the action that printed them.
    BuildEvent result;
    result.m_Type = BuildEventType::BuildResult;
    result.m_Result.m_bValid = true;
    Diagnostic error;
    error.m_sFile = "B.cpp";
    error.m_uiLine = 1;
    error.m_sCode = "C1083";
    error.m_sMessage = "missing";
    result.m_Result.m_Diagnostics.push_back(error);
    build.ApplyEvent(result, 0);
    PLUI_TEST_INT(build.GetProblems().size(), 1);
    PLUI_TEST_STRING(build.GetProblems()[0].m_sActionKey, "Game|a1");
    PLUI_TEST_BOOL(build.m_Result.m_bValid);

    // Starting again clears the last build but keeps the machine name.
    build.m_sLocalAgentName = "THIS-PC";
    build.Begin("Rebuild", "Game", "Windows", "X64", "Development", "this PC", false, 0);
    PLUI_TEST_INT(build.GetProblems().size(), 0);
    PLUI_TEST_INT(build.GetActions().size(), 0);
    PLUI_TEST_STRING(build.m_sLocalAgentName, "THIS-PC");
}

PLUI_CREATE_SIMPLE_TEST(Build, FinishTraceAndEstimate)
{
    BuildState build;
    build.Begin("Build", "Game", "Windows", "X64", "Development", "this PC", false, 0);
    for (const char* szId : {"a1", "a2", "a3", "a4"})
    {
        build.ApplyEvent(Event(BuildEventType::ActionPlan, "Game", szId, "GameModule"), 0);
    }

    PLUI_TEST_BOOL(build.EstimateRemainingMs() < 0.0); // nothing finished yet

    build.ApplyEvent(Completed("Game", "a1", true, false, 100), 100);
    build.m_fElapsedMs = 200;
    PLUI_TEST_DOUBLE(build.EstimateRemainingMs(), 600.0, 0.001); // 1 of 4 in 200 ms

    build.ApplyEvent(Event(BuildEventType::ActionStarted, "Game", "a2"), 150);

    plUiArray<TracedAction> trace;
    TracedAction& traced = trace.emplace_back();
    traced.m_sTarget = "Game";
    traced.m_sActionId = "a1";
    traced.m_fStartMs = 12;
    traced.m_fDurationMs = 80;
    traced.m_uiSlot = 2;
    build.ApplyTrace(trace);
    PLUI_TEST_DOUBLE(build.FindAction("Game|a1")->m_fStartMs, 12.0, 0.001);
    PLUI_TEST_DOUBLE(build.FindAction("Game|a1")->m_fEndMs, 92.0, 0.001);
    PLUI_TEST_INT(build.FindAction("Game|a1")->m_uiSlot, 2);

    // A successful build leaves the rest up to date; nothing is left running.
    build.Finish(true, false, 300);
    PLUI_TEST_BOOL(build.m_Phase == BuildPhase::Succeeded);
    PLUI_TEST_INT(build.Counts().m_uiUpToDate, 3);
    PLUI_TEST_BOOL(build.EstimateRemainingMs() < 0.0);

    BuildState cancelled;
    cancelled.Begin("Build", "Game", "Windows", "X64", "Development", "this PC", false, 0);
    cancelled.ApplyEvent(Event(BuildEventType::ActionStarted, "Game", "a1"), 0);
    cancelled.Finish(false, true, 50);
    PLUI_TEST_BOOL(cancelled.m_Phase == BuildPhase::Cancelled);
    PLUI_TEST_INT(cancelled.Counts().m_uiNotRun, 1);
}

PLUI_CREATE_SIMPLE_TEST(Build, History)
{
    BuildState build;
    build.Begin("Build", "Game \"Main\"", "Windows", "X64", "Development", "this PC", false, 0);
    build.ApplyEvent(Completed("Game", "a1", true, false, 100), 100);
    build.ApplyEvent(Completed("Game", "a2", true, true, 1), 101);
    build.Finish(true, false, 1234.7);

    const BuildRecord record = MakeRecord(build, "2026-12-09T10:00:00");
    PLUI_TEST_STRING(record.m_sResult, "succeeded");
    PLUI_TEST_INT(record.m_uiRan, 1);
    PLUI_TEST_INT(record.m_uiCached, 1);

    plUiArray<BuildRecord> history;
    AddToHistory(history, record);
    const plUiString sJson(WriteHistory(history));
    PLUI_TEST_BOOL(sJson.starts_with("[{\"when\":\"2026-12-09T10:00:00\",\"operation\":\"Build\",\"target\":\"Game \\\"Main\\\"\""));

    plUiArray<BuildRecord> read;
    ReadHistory(sJson, read);
    PLUI_TEST_INT(read.size(), 1);
    PLUI_TEST_STRING(read[0].m_sTarget, "Game \"Main\"");
    PLUI_TEST_STRING(read[0].m_sConfiguration, "Development");
    PLUI_TEST_DOUBLE(read[0].m_fDurationMs, 1234.0, 0.001);
    PLUI_TEST_INT(read[0].m_uiCached, 1);

    // The Qt Workbench wrote the same fields.
    ReadHistory(R"([{"when":"2026-01-02T03:04:05","operation":"Rebuild","target":"Tool","result":"failed","durationMs":50,"failed":2,"errors":3}])", read);
    PLUI_TEST_INT(read.size(), 1);
    PLUI_TEST_STRING(read[0].m_sOperation, "Rebuild");
    PLUI_TEST_INT(read[0].m_uiErrors, 3);

    ReadHistory("", read);
    PLUI_TEST_INT(read.size(), 0);
    ReadHistory("not json", read);
    PLUI_TEST_INT(read.size(), 0);

    for (std::uint32_t i = 0; i < kMaxHistory + 5; ++i)
    {
        AddToHistory(history, record);
    }

    PLUI_TEST_INT(history.size(), kMaxHistory);
}
