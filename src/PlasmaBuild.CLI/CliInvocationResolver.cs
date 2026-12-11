// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

namespace PlasmaBuild.CLI;

internal static class CliInvocationResolver
{
    internal static string Resolve(string? overrideCommand = null)
    {
        overrideCommand ??= Environment.GetEnvironmentVariable("PLASMABUILD_EXECUTABLE");
        if (!string.IsNullOrWhiteSpace(overrideCommand))
        {
            return QuoteExecutable(overrideCommand);
        }

        return "$(PlasmaBuildCommand)";
    }

    private static string QuoteExecutable(string path)
    {
        var trimmed = path.Trim().Trim('"');
        return $"\"{trimmed}\"";
    }
}
