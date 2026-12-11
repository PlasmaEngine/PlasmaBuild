// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#include <PlasmaBuildUIModel/ProjectModel.h>
#include <PlasmaBuildUIModel/Text.h>
#include <UiTest/UiTest.h>

using namespace PlasmaBuild::Workbench;

namespace
{
    constexpr const char* kInspect = R"json(Compiling rules...
{
  "schemaVersion": 2,
  "projectRoot": "C:/Work/Sample",
  "projectName": "Sample",
  "workspaces": [
    { "name": "Main", "ruleType": "MainWorkspace", "rulePath": "Main.workspace.cs", "targets": ["Game"],
      "resolved": { "targets": ["Game"], "buildTargets": ["Core", "Game"], "error": null } }
  ],
  "targets": [
    { "name": "Core", "type": "SharedLibrary", "supportedPlatforms": ["Windows", "Linux"], "modules": ["CoreModule"],
      "usePCHFiles": true, "resolved": { "links": [], "buildOrder": ["Core"], "moduleClosure": ["CoreModule"],
      "compiledModules": ["CoreModule"], "importedModules": [], "absorbedTargets": [], "error": null } },
    { "name": "Game", "type": "Executable", "supportedPlatforms": ["Windows"], "modules": ["GameModule"],
      "resolved": { "links": [{ "target": "Core", "kind": "inferred", "resolved": true, "dependentModule": "GameModule", "module": "CoreModule" }],
      "buildOrder": ["Core", "Game"], "moduleClosure": ["CoreModule", "GameModule"], "compiledModules": ["GameModule"],
      "importedModules": [{ "target": "Core", "modules": ["CoreModule"] }], "absorbedTargets": [], "error": null } },
    { "name": "Tool", "type": "Executable", "resolved": { "links": [{ "target": "Missing", "kind": "listed", "resolved": false }],
      "buildOrder": [], "error": "Target 'Tool' references unknown target dependency 'Missing'." } }
  ],
  "modules": [
    { "name": "CoreModule", "type": "Runtime", "enabled": true, "cppStandard": "Cpp20",
      "resolved": { "dependents": ["GameModule"], "usedByTargets": ["Core", "Game"], "compiledInto": ["Core"] } },
    { "name": "GameModule", "type": "Runtime", "privateDependencies": ["CoreModule"], "enabled": true,
      "resolved": { "dependents": [], "usedByTargets": ["Game"], "compiledInto": ["Game"] } },
    { "name": "OldModule", "enabled": false, "disabledReason": "Not on this platform.",
      "resolved": { "dependents": [], "usedByTargets": [], "compiledInto": [] } }
  ],
  "unusedTargets": ["Tool"],
  "unusedModules": ["OldModule"],
  "capabilities": { "platforms": ["Windows", "Linux"], "architectures": ["X64", "ARM64"], "configurations": ["Debug", "Development"], "ideGenerators": ["vs2026"] }
})json";
}

PLUI_CREATE_SIMPLE_TEST_GROUP(ProjectModel);

PLUI_CREATE_SIMPLE_TEST(ProjectModel, ReadsTheResolvedGraph)
{
    ProjectModel model;
    PLUI_TEST_BOOL(ReadProjectModel(kInspect, model).Succeeded());
    PLUI_TEST_STRING(model.m_sName, "Sample");
    PLUI_TEST_INT(model.m_Targets.size(), 3);

    const TargetInfo* pGame = model.FindTarget("game");
    PLUI_TEST_BOOL(pGame != nullptr);
    PLUI_TEST_INT(pGame->m_Links.size(), 1);
    PLUI_TEST_STRING(pGame->m_Links[0].m_sKind, "inferred");
    PLUI_TEST_STRING(pGame->m_Links[0].m_sDependentModule, "GameModule");
    PLUI_TEST_INT(pGame->m_BuildOrder.size(), 2);
    PLUI_TEST_STRING(pGame->m_ImportedModules[0].m_sTarget, "Core");
    PLUI_TEST_BOOL(pGame->Supports("windows"));
    PLUI_TEST_BOOL(!pGame->Supports("Linux"));
    PLUI_TEST_BOOL(pGame->m_sError.empty());

    PLUI_TEST_BOOL(model.FindTarget("Core")->IsLibrary());
    PLUI_TEST_BOOL(model.FindTarget("Core")->m_bUsePch);
    PLUI_TEST_BOOL(!model.FindTarget("Tool")->m_Links[0].m_bResolved);
    PLUI_TEST_BOOL(Text::Contains(model.FindTarget("Tool")->m_sError, "Missing"));

    PLUI_TEST_STRING(model.FindModule("CoreModule")->m_CompiledInto[0], "Core");
    PLUI_TEST_BOOL(!model.FindModule("OldModule")->m_bEnabled);
    PLUI_TEST_STRING(model.m_UnusedModules[0], "OldModule");
    PLUI_TEST_INT(model.m_Capabilities.m_Architectures.size(), 2);

    plUiArray<const WorkspaceInfo*> workspaces;
    model.WorkspacesBuilding("Core", workspaces);
    PLUI_TEST_INT(workspaces.size(), 1);

    plUiArray<const TargetInfo*> dependents;
    model.Dependents("Core", dependents);
    PLUI_TEST_INT(dependents.size(), 1);
    PLUI_TEST_STRING(dependents[0]->m_sName, "Game");
}

PLUI_CREATE_SIMPLE_TEST(ProjectModel, RejectsOldSchemasAndBadJson)
{
    ProjectModel model;
    const Status old = ReadProjectModel(R"({ "schemaVersion": 1, "targets": [] })", model);
    PLUI_TEST_BOOL(old.Failed());
    PLUI_TEST_BOOL(old.m_sMessage.find("too old") != plUiString::npos);
    PLUI_TEST_BOOL(ReadProjectModel("not json at all", model).Failed());
    PLUI_TEST_BOOL(ReadProjectModel("{ broken", model).Failed());
}
