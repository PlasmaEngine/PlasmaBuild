// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Configuration;

namespace PlasmaBuild.Core.Rules;

public abstract partial class ModuleRules
{
    private WarningLevel? _warningLevel;
    private bool? _treatWarningsAsErrors;
    private CppStandard? _cppStandard;

    /// <summary>
    /// Whether the rule set <see cref="WarningLevel"/>; otherwise the target's default applies.
    /// </summary>
    public bool IsWarningLevelSet => _warningLevel.HasValue;

    /// <summary>
    /// Whether the rule set <see cref="TreatWarningsAsErrors"/>; otherwise the target's default applies.
    /// </summary>
    public bool IsTreatWarningsAsErrorsSet => _treatWarningsAsErrors.HasValue;

    /// <summary>
    /// Whether the rule set <see cref="CppStandard"/>; otherwise the target's default applies.
    /// </summary>
    public bool IsCppStandardSet => _cppStandard.HasValue;
}

/// <summary>
/// The compile settings a module is built with by a target: the module's own value where its rule sets one, and the
/// target's default (<see cref="TargetRules.DefaultCppStandard"/>, <see cref="TargetRules.DefaultWarningLevel"/>,
/// <see cref="TargetRules.DefaultTreatWarningsAsErrors"/>) otherwise.
/// </summary>
public sealed record ModuleLanguageSettings(CppStandard CppStandard, WarningLevel WarningLevel, bool TreatWarningsAsErrors)
{
    /// <summary>
    /// Resolves the settings of <paramref name="module"/> when <paramref name="target"/> builds it.
    /// </summary>
    public static ModuleLanguageSettings Resolve(ModuleRules module, TargetRules target) => new(
        module.IsCppStandardSet ? module.CppStandard : target.DefaultCppStandard,
        module.IsWarningLevelSet ? module.WarningLevel : target.DefaultWarningLevel,
        module.IsTreatWarningsAsErrorsSet ? module.TreatWarningsAsErrors : target.DefaultTreatWarningsAsErrors);
}
