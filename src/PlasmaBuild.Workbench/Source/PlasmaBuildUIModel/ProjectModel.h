// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#pragma once

#include <UiBase/UiString.h>

namespace PlasmaBuild::Workbench
{
    /// The lowest `plasmabuild inspect` schema the Workbench reads: version 2 adds the resolved build graph.
    inline constexpr std::int64_t kMinimumInspectSchema = 2;

    /// A dependency of one target on another, as `inspect` resolves it.
    struct TargetLink
    {
        plUiString m_sTarget;
        plUiString m_sKind; ///< listed, inferred, optional, runtime or host
        bool m_bResolved = true;
        plUiString m_sDependentModule;
        plUiString m_sModule;
    };

    struct ImportedModules
    {
        plUiString m_sTarget;
        plUiArray<plUiString> m_Modules;
    };

    struct ModuleInfo
    {
        plUiString m_sName;
        plUiString m_sRuleType;
        plUiString m_sType;
        plUiString m_sLanguage;
        plUiString m_sRulePath;
        plUiString m_sSourceDirectory;
        plUiArray<plUiString> m_PublicDependencies;
        plUiArray<plUiString> m_PrivateDependencies;
        plUiArray<plUiString> m_RuntimeDependencies;
        plUiString m_sPchUsage;
        plUiString m_sCppStandard;
        bool m_bEnabled = true;
        plUiString m_sDisabledReason;

        plUiArray<plUiString> m_Dependents;
        plUiArray<plUiString> m_UsedByTargets;
        plUiArray<plUiString> m_CompiledInto;
    };

    struct TargetInfo
    {
        plUiString m_sName;
        plUiString m_sRuleType;
        plUiString m_sType;
        plUiString m_sRulePath;
        plUiArray<plUiString> m_SupportedPlatforms;
        plUiArray<plUiString> m_Modules;
        plUiArray<plUiString> m_RuntimeTargets;
        plUiString m_sLaunchModule;
        plUiString m_sOutputName;
        plUiString m_sOutputDirectory;
        bool m_bUsePch = false;
        bool m_bUseUnityBuild = false;
        bool m_bUseIncrementalLinking = false;
        bool m_bEnableLto = false;

        plUiArray<TargetLink> m_Links;
        plUiArray<plUiString> m_BuildOrder;
        plUiArray<plUiString> m_ModuleClosure;
        plUiArray<plUiString> m_CompiledModules;
        plUiArray<ImportedModules> m_ImportedModules;
        plUiArray<plUiString> m_AbsorbedTargets;
        plUiString m_sError;

        bool IsLibrary() const { return m_sType == "SharedLibrary" || m_sType == "StaticLibrary"; }
        bool Supports(plUiStringView sPlatform) const;
    };

    struct WorkspaceInfo
    {
        plUiString m_sName;
        plUiString m_sRuleType;
        plUiString m_sRulePath;
        plUiArray<plUiString> m_Targets;     ///< as listed in the rule
        plUiArray<plUiString> m_IdeTargets;   ///< listed targets and their runtime targets
        plUiArray<plUiString> m_BuildTargets; ///< everything built for the workspace
        plUiString m_sError;
    };

    struct Capabilities
    {
        plUiArray<plUiString> m_Platforms;
        plUiArray<plUiString> m_Architectures;
        plUiArray<plUiString> m_Configurations;
        plUiArray<plUiString> m_IdeGenerators;
    };

    /// The project as `plasmabuild inspect --format json` reports it.
    struct ProjectModel
    {
        std::int64_t m_iSchemaVersion = 0;
        plUiString m_sRoot;
        plUiString m_sName;
        plUiArray<WorkspaceInfo> m_Workspaces;
        plUiArray<TargetInfo> m_Targets;
        plUiArray<ModuleInfo> m_Modules;
        Capabilities m_Capabilities;
        plUiArray<plUiString> m_UnusedTargets;
        plUiArray<plUiString> m_UnusedModules;

        /// Lookups ignore case, as the CLI does.
        const TargetInfo* FindTarget(plUiStringView sName) const;
        const ModuleInfo* FindModule(plUiStringView sName) const;
        const WorkspaceInfo* FindWorkspace(plUiStringView sName) const;

        /// Workspaces whose build includes the target.
        void WorkspacesBuilding(plUiStringView sTarget, plUiArray<const WorkspaceInfo*>& out_workspaces) const;

        /// Targets whose build order includes the target, excluding itself.
        void Dependents(plUiStringView sTarget, plUiArray<const TargetInfo*>& out_targets) const;
    };

    /// Reads the output of `inspect`. Fails with a readable message for invalid JSON or a schema older than
    /// kMinimumInspectSchema.
    /// Whether something worked, and why not.
    struct Status
    {
        static Status Failure(plUiStringView sMessage) { return Status{plUiString(sMessage), false}; }

        bool Succeeded() const { return m_bSucceeded; }
        bool Failed() const { return !m_bSucceeded; }

        plUiString m_sMessage;
        bool m_bSucceeded = true;
    };

    Status ReadProjectModel(plUiStringView sJson, ProjectModel& out_model);

    bool Contains(const plUiArray<plUiString>& values, plUiStringView sValue);
}
