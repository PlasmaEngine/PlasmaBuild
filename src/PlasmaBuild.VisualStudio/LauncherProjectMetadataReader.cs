using System;
using System.Linq;
using System.Xml.Linq;

namespace PlasmaBuild.VisualStudio;

internal static class LauncherProjectMetadataReader
{
    internal static string ReadConditionalProperty(
        XElement root,
        string configuration,
        string platform,
        string propertyName)
    {
        var ns = root.Name.Namespace;
        return root
            .Elements(ns + "PropertyGroup")
            .Where(group => ConditionMatches(
                (string?)group.Attribute("Condition"),
                configuration,
                platform))
            .Select(group => group.Element(ns + propertyName))
            .FirstOrDefault(element => element is not null)?
            .Value.Trim() ?? string.Empty;
    }

    private static bool ConditionMatches(string? condition, string configuration, string platform) =>
        condition?.IndexOf($"'{configuration}|{platform}'", StringComparison.OrdinalIgnoreCase) >= 0;
}
