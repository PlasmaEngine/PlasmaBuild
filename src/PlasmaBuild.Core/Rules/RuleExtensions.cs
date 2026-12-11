// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Platforms;

namespace PlasmaBuild.Core.Rules;

/// <summary>
/// Restricts a <see cref="ModuleExtension{TModule}"/> or <see cref="TargetExtension{TTarget}"/> to a
/// platform or platform group. Extensions without this attribute apply to every platform.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class PlatformExtensionAttribute : Attribute
{
    public PlatformExtensionAttribute(string platformOrGroup)
    {
        PlatformOrGroup = platformOrGroup;
    }

    /// <summary>
    /// Platform or group name, for example <c>SamplePlatform</c> or <c>Console</c>.
    /// </summary>
    public string PlatformOrGroup { get; }
}

/// <summary>
/// Adds platform-specific settings to an existing module rule from a separate rule file.
/// </summary>
/// <remarks>
/// Place extensions under a <c>Platforms/&lt;Platform&gt;/</c> folder so they are only compiled when
/// that platform is available. The extension runs after the module's constructor.
/// <code>
/// [PlatformExtension("SamplePlatform")]
/// public class CoreModuleSamplePlatform : ModuleExtension&lt;CoreModule&gt;
/// {
///     public override void Apply(CoreModule module)
///     {
///         module.PublicSystemLibraries.Add("sampleplatform.lib");
///     }
/// }
/// </code>
/// </remarks>
public abstract class ModuleExtension<TModule> : IRuleExtension where TModule : ModuleRules
{
    /// <summary>
    /// Build context the module was created for.
    /// </summary>
    protected BuildContext Context { get; private set; } = null!;

    /// <summary>
    /// Applies the extension to a module instance.
    /// </summary>
    public abstract void Apply(TModule module);

    Type IRuleExtension.RuleType => typeof(TModule);

    void IRuleExtension.Apply(object rule, BuildContext context)
    {
        Context = context;
        Apply((TModule)rule);
    }
}

/// <summary>
/// Adds platform-specific settings to an existing target rule from a separate rule file.
/// </summary>
/// <remarks>
/// Place extensions under a <c>Platforms/&lt;Platform&gt;/</c> folder so they are only compiled when
/// that platform is available. The extension runs after the target's constructor.
/// </remarks>
public abstract class TargetExtension<TTarget> : IRuleExtension where TTarget : TargetRules
{
    /// <summary>
    /// Build context the target was created for.
    /// </summary>
    protected BuildContext Context { get; private set; } = null!;

    /// <summary>
    /// Applies the extension to a target instance.
    /// </summary>
    public abstract void Apply(TTarget target);

    Type IRuleExtension.RuleType => typeof(TTarget);

    void IRuleExtension.Apply(object rule, BuildContext context)
    {
        Context = context;
        Apply((TTarget)rule);
    }
}

/// <summary>
/// Non-generic view of a rule extension used by the rule loader.
/// </summary>
public interface IRuleExtension
{
    /// <summary>
    /// Rule type the extension applies to. Instances of derived types are also extended.
    /// </summary>
    Type RuleType { get; }

    /// <summary>
    /// Applies the extension.
    /// </summary>
    void Apply(object rule, BuildContext context);
}

internal static class RuleExtensionApplicator
{
    /// <summary>
    /// Whether an extension type applies to the platform in <paramref name="context"/>.
    /// </summary>
    public static bool AppliesTo(Type extensionType, BuildContext context)
    {
        var attributes = extensionType
            .GetCustomAttributes(typeof(PlatformExtensionAttribute), inherit: false)
            .Cast<PlatformExtensionAttribute>()
            .ToList();

        return attributes.Count == 0 ||
            attributes.Any(attribute => PlatformRegistry.IsInGroup(context.Platform, attribute.PlatformOrGroup));
    }
}
