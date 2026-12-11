// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.CommandLine;
using System.CommandLine.Parsing;
using PlasmaBuild.Core.Configuration;

namespace PlasmaBuild.CLI;

/// <summary>
/// The <c>build</c> and <c>rebuild</c> options that choose build-wide code generation settings: sanitizers,
/// link-time optimization, profile-guided optimization and code coverage.
/// </summary>
internal sealed class CodeGenerationArguments
{
    private readonly Option<string[]> _sanitize = new(
        "--sanitize",
        "Instrument with sanitizers: address, undefined, thread (repeat the option or separate names with commas)");

    private readonly Option<bool> _lto = new(
        "--lto",
        "Optimize across translation units at link time (ThinLTO with Clang, /GL and /LTCG with MSVC)");

    private readonly Option<string?> _pgo = new(
        "--pgo",
        "Profile-guided optimization: generate[=<path>] builds an instrumented binary, use=<path> optimizes with its recorded profile");

    private readonly Option<bool> _coverage = new(
        "--coverage",
        "Instrument for code coverage (Clang and GCC)");

    private CodeGenerationArguments()
    {
    }

    /// <summary>
    /// Adds the options to a command, with a validator that rejects unknown values and invalid combinations.
    /// </summary>
    public static CodeGenerationArguments AddTo(Command command)
    {
        var arguments = new CodeGenerationArguments();
        command.AddOption(arguments._sanitize);
        command.AddOption(arguments._lto);
        command.AddOption(arguments._pgo);
        command.AddOption(arguments._coverage);
        command.AddValidator(result =>
        {
            if (!arguments.TryParse(result, out _, out var error))
            {
                result.ErrorMessage = error;
            }
        });
        return arguments;
    }

    /// <summary>
    /// The settings chosen on the command line. The command's validator has already rejected invalid values.
    /// </summary>
    public CodeGenerationSettings Parse(ParseResult result) =>
        TryParse(
            result.GetValueForOption(_sanitize) ?? [],
            result.GetValueForOption(_lto),
            result.GetValueForOption(_pgo),
            result.GetValueForOption(_coverage),
            out var settings,
            out _)
            ? settings
            : CodeGenerationSettings.Default;

    private bool TryParse(SymbolResult result, out CodeGenerationSettings settings, out string error) =>
        TryParse(
            result.GetValueForOption(_sanitize) ?? [],
            result.GetValueForOption(_lto),
            result.GetValueForOption(_pgo),
            result.GetValueForOption(_coverage),
            out settings,
            out error);

    /// <summary>
    /// Parses the option values into settings, or explains why they cannot be built.
    /// </summary>
    internal static bool TryParse(
        IReadOnlyList<string> sanitize,
        bool lto,
        string? pgo,
        bool coverage,
        out CodeGenerationSettings settings,
        out string error)
    {
        settings = CodeGenerationSettings.Default;
        error = string.Empty;

        var sanitizers = Sanitizers.None;
        foreach (var name in sanitize.SelectMany(value => value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)))
        {
            Sanitizers? sanitizer = name.ToLowerInvariant() switch
            {
                "address" or "asan" => Sanitizers.Address,
                "undefined" or "ubsan" => Sanitizers.Undefined,
                "thread" or "tsan" => Sanitizers.Thread,
                _ => null
            };

            if (sanitizer == null)
            {
                error = $"Unknown sanitizer '{name}'. Use address, undefined or thread.";
                return false;
            }

            sanitizers |= sanitizer.Value;
        }

        if (!TryParseProfileGuidedOptimization(pgo, out var stage, out var profilePath, out error))
        {
            return false;
        }

        settings = new CodeGenerationSettings
        {
            Sanitizers = sanitizers,
            LinkTimeOptimization = lto,
            ProfileGuidedOptimization = stage,
            ProfilePath = profilePath,
            Coverage = coverage
        };

        var problems = settings.Validate();
        if (problems.Count > 0)
        {
            error = string.Join(" ", problems);
            settings = CodeGenerationSettings.Default;
            return false;
        }

        return true;
    }

    private static bool TryParseProfileGuidedOptimization(
        string? value,
        out ProfileGuidedOptimization stage,
        out string? profilePath,
        out string error)
    {
        stage = ProfileGuidedOptimization.None;
        profilePath = null;
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        var separator = value.IndexOf('=');
        var mode = (separator < 0 ? value : value[..separator]).Trim();
        profilePath = separator < 0 ? null : value[(separator + 1)..].Trim();
        if (string.IsNullOrEmpty(profilePath))
        {
            profilePath = null;
        }

        switch (mode.ToLowerInvariant())
        {
            case "generate":
                stage = ProfileGuidedOptimization.Generate;
                return true;
            case "use":
                stage = ProfileGuidedOptimization.Use;
                if (profilePath != null)
                {
                    return true;
                }

                error = "--pgo use needs the recorded profile: --pgo use=<path>.";
                return false;
            default:
                error = $"Unknown --pgo value '{value}'. Use generate[=<path>] or use=<path>.";
                return false;
        }
    }
}
