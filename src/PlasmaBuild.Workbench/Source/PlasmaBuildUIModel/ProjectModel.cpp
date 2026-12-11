// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#include <PlasmaBuildUIModel/Json.h>
#include <PlasmaBuildUIModel/ProjectModel.h>

namespace PlasmaBuild::Workbench
{
    bool Contains(const plUiArray<plUiString>& values, plUiStringView sValue)
    {
        for (const plUiString& value : values)
        {
            if (plUiString8::IsEqualNoCase(plUiStringView(value), sValue))
            {
                return true;
            }
        }

        return false;
    }

    bool TargetInfo::Supports(plUiStringView sPlatform) const
    {
        return m_SupportedPlatforms.empty() || Contains(m_SupportedPlatforms, sPlatform);
    }

    namespace
    {
        template <typename T>
        const T* FindByName(const plUiArray<T>& items, plUiStringView sName)
        {
            for (const T& item : items)
            {
                if (plUiString8::IsEqualNoCase(plUiStringView(item.m_sName), sName))
                {
                    return &item;
                }
            }

            return nullptr;
        }

        void ReadModule(const plUiJsonValue& json, ModuleInfo& out_module)
        {
            out_module.m_sName = Json::String(json, "name");
            out_module.m_sRuleType = Json::String(json, "ruleType");
            out_module.m_sType = Json::String(json, "type");
            out_module.m_sLanguage = Json::String(json, "language");
            out_module.m_sRulePath = Json::String(json, "rulePath");
            out_module.m_sSourceDirectory = Json::String(json, "sourceDirectory");
            Json::StringList(json, "publicDependencies", out_module.m_PublicDependencies);
            Json::StringList(json, "privateDependencies", out_module.m_PrivateDependencies);
            Json::StringList(json, "runtimeDependencies", out_module.m_RuntimeDependencies);
            out_module.m_sPchUsage = Json::String(json, "pchUsage");
            out_module.m_sCppStandard = Json::String(json, "cppStandard");
            out_module.m_bEnabled = Json::Bool(json, "enabled", true);
            out_module.m_sDisabledReason = Json::String(json, "disabledReason");

            if (const plUiJsonValue* pResolved = Json::Object(json, "resolved"))
            {
                Json::StringList(*pResolved, "dependents", out_module.m_Dependents);
                Json::StringList(*pResolved, "usedByTargets", out_module.m_UsedByTargets);
                Json::StringList(*pResolved, "compiledInto", out_module.m_CompiledInto);
            }
        }

        void ReadTarget(const plUiJsonValue& json, TargetInfo& out_target)
        {
            out_target.m_sName = Json::String(json, "name");
            out_target.m_sRuleType = Json::String(json, "ruleType");
            out_target.m_sType = Json::String(json, "type");
            out_target.m_sRulePath = Json::String(json, "rulePath");
            Json::StringList(json, "supportedPlatforms", out_target.m_SupportedPlatforms);
            Json::StringList(json, "modules", out_target.m_Modules);
            Json::StringList(json, "runtimeTargets", out_target.m_RuntimeTargets);
            out_target.m_sLaunchModule = Json::String(json, "launchModuleName");
            out_target.m_sOutputName = Json::String(json, "outputName");
            out_target.m_sOutputDirectory = Json::String(json, "outputDirectory");
            out_target.m_bUsePch = Json::Bool(json, "usePCHFiles");
            out_target.m_bUseUnityBuild = Json::Bool(json, "useUnityBuild");
            out_target.m_bUseIncrementalLinking = Json::Bool(json, "useIncrementalLinking");
            out_target.m_bEnableLto = Json::Bool(json, "enableLTO");

            const plUiJsonValue* pResolved = Json::Object(json, "resolved");
            if (pResolved == nullptr)
            {
                return;
            }

            if (const plUiJsonValue::ArrayType* pLinks = Json::Array(*pResolved, "links"))
            {
                for (const plUiJsonValue& value : *pLinks)
                {
                    if (!value.IsObject())
                    {
                        continue;
                    }

                    const plUiJsonValue& link = value;
                    TargetLink& out_link = out_target.m_Links.emplace_back();
                    out_link.m_sTarget = Json::String(link, "target");
                    out_link.m_sKind = Json::String(link, "kind", "listed");
                    out_link.m_bResolved = Json::Bool(link, "resolved", true);
                    out_link.m_sDependentModule = Json::String(link, "dependentModule");
                    out_link.m_sModule = Json::String(link, "module");
                }
            }

            Json::StringList(*pResolved, "buildOrder", out_target.m_BuildOrder);
            Json::StringList(*pResolved, "moduleClosure", out_target.m_ModuleClosure);
            Json::StringList(*pResolved, "compiledModules", out_target.m_CompiledModules);
            Json::StringList(*pResolved, "absorbedTargets", out_target.m_AbsorbedTargets);
            out_target.m_sError = Json::String(*pResolved, "error");

            if (const plUiJsonValue::ArrayType* pImported = Json::Array(*pResolved, "importedModules"))
            {
                for (const plUiJsonValue& value : *pImported)
                {
                    if (value.IsObject())
                    {
                        ImportedModules& out_set = out_target.m_ImportedModules.emplace_back();
                        out_set.m_sTarget = Json::String(value, "target");
                        Json::StringList(value, "modules", out_set.m_Modules);
                    }
                }
            }
        }

        void ReadWorkspace(const plUiJsonValue& json, WorkspaceInfo& out_workspace)
        {
            out_workspace.m_sName = Json::String(json, "name");
            out_workspace.m_sRuleType = Json::String(json, "ruleType");
            out_workspace.m_sRulePath = Json::String(json, "rulePath");
            Json::StringList(json, "targets", out_workspace.m_Targets);

            if (const plUiJsonValue* pResolved = Json::Object(json, "resolved"))
            {
                Json::StringList(*pResolved, "targets", out_workspace.m_IdeTargets);
                Json::StringList(*pResolved, "buildTargets", out_workspace.m_BuildTargets);
                out_workspace.m_sError = Json::String(*pResolved, "error");
            }
        }

        template <typename T>
        void ReadArray(const plUiJsonValue& root, plUiStringView sKey, plUiArray<T>& out_items, void (*read)(const plUiJsonValue&, T&))
        {
            out_items.clear();
            if (const plUiJsonValue::ArrayType* pArray = Json::Array(root, sKey))
            {
                for (const plUiJsonValue& value : *pArray)
                {
                    if (value.IsObject())
                    {
                        read(value, out_items.emplace_back());
                    }
                }
            }
        }
    }

    const TargetInfo* ProjectModel::FindTarget(plUiStringView sName) const
    {
        return FindByName(m_Targets, sName);
    }

    const ModuleInfo* ProjectModel::FindModule(plUiStringView sName) const
    {
        return FindByName(m_Modules, sName);
    }

    const WorkspaceInfo* ProjectModel::FindWorkspace(plUiStringView sName) const
    {
        return FindByName(m_Workspaces, sName);
    }

    void ProjectModel::WorkspacesBuilding(plUiStringView sTarget, plUiArray<const WorkspaceInfo*>& out_workspaces) const
    {
        out_workspaces.clear();
        for (const WorkspaceInfo& workspace : m_Workspaces)
        {
            if (Contains(workspace.m_BuildTargets, sTarget))
            {
                out_workspaces.push_back(&workspace);
            }
        }
    }

    void ProjectModel::Dependents(plUiStringView sTarget, plUiArray<const TargetInfo*>& out_targets) const
    {
        out_targets.clear();
        for (const TargetInfo& target : m_Targets)
        {
            if (!plUiString8::IsEqualNoCase(plUiStringView(target.m_sName), sTarget) && Contains(target.m_BuildOrder, sTarget))
            {
                out_targets.push_back(&target);
            }
        }
    }

    Status ReadProjectModel(plUiStringView sJson, ProjectModel& out_model)
    {
        out_model = ProjectModel();

        plUiJsonValue root;
        if (!Json::ParseObject(sJson, root))
        {
            return Status::Failure("The PlasmaBuild CLI did not print a project model. The output has the details.");
        }

        out_model.m_iSchemaVersion = Json::Int(root, "schemaVersion");
        if (out_model.m_iSchemaVersion < kMinimumInspectSchema)
        {
            return Status::Failure(plUiString8::Format("This PlasmaBuild CLI is too old for the Workbench: its project model is version {}, and version {} or newer is needed.",
                out_model.m_iSchemaVersion, kMinimumInspectSchema));
        }

        out_model.m_sRoot = Json::String(root, "projectRoot");
        out_model.m_sName = Json::String(root, "projectName");
        ReadArray<WorkspaceInfo>(root, "workspaces", out_model.m_Workspaces, &ReadWorkspace);
        ReadArray<TargetInfo>(root, "targets", out_model.m_Targets, &ReadTarget);
        ReadArray<ModuleInfo>(root, "modules", out_model.m_Modules, &ReadModule);
        Json::StringList(root, "unusedTargets", out_model.m_UnusedTargets);
        Json::StringList(root, "unusedModules", out_model.m_UnusedModules);

        if (const plUiJsonValue* pCapabilities = Json::Object(root, "capabilities"))
        {
            Json::StringList(*pCapabilities, "platforms", out_model.m_Capabilities.m_Platforms);
            Json::StringList(*pCapabilities, "architectures", out_model.m_Capabilities.m_Architectures);
            Json::StringList(*pCapabilities, "configurations", out_model.m_Capabilities.m_Configurations);
            Json::StringList(*pCapabilities, "ideGenerators", out_model.m_Capabilities.m_IdeGenerators);
        }

        return Status();
    }
}
