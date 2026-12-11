// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Text;
using System.Security.Cryptography;
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Rules;

namespace PlasmaBuild.Core.Generators;

/// <summary>
/// Generates Visual Studio solution and project files.
/// Supports C++ (.vcxproj), C# (.csproj), and Qt projects.
/// </summary>
public sealed partial class VisualStudioGenerator
{
    private static readonly BuildConfiguration[] GeneratorConfigurations =
    [
        BuildConfiguration.Debug,
        BuildConfiguration.Development,
        BuildConfiguration.Shipping
    ];

    private readonly string _projectRoot;
    private readonly VisualStudioVersion _version;
    private readonly string _plasmaBuildCommand;
    private Dictionary<string, ModuleRules> _moduleDict = new();

    public enum VisualStudioVersion
    {
        VS2019,
        VS2022,
        VS2026
    }

    public VisualStudioGenerator(
        string projectRoot,
        VisualStudioVersion version = VisualStudioVersion.VS2022,
        string plasmaBuildCommand = "plasmabuild")
    {
        _projectRoot = projectRoot;
        _version = version;
        _plasmaBuildCommand = plasmaBuildCommand;
    }

    private static string EscapeXmlAttribute(string value)
    {
        return value
            .Replace("&", "&amp;")
            .Replace("\"", "&quot;")
            .Replace("<", "&lt;")
            .Replace(">", "&gt;");
    }

    private static bool IsCompatibleWithGeneratedVisualStudioLinkage(string definition)
    {
        var name = definition.Split('=', 2)[0];
        return !name.Equals("BUILDSYSTEM_COMPILE_ENGINE_AS_DLL", StringComparison.OrdinalIgnoreCase);
    }

    private static Guid GenerateGuid(string name)
    {
        // Generate a deterministic GUID based on name
        using var md5 = MD5.Create();
        var hash = md5.ComputeHash(Encoding.UTF8.GetBytes($"PlasmaBuild.{name}"));
        return new Guid(hash);
    }
}
