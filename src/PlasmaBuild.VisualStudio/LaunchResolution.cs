namespace PlasmaBuild.VisualStudio;

internal sealed class LaunchResolution
{
    private LaunchResolution(LaunchProjectInfo? project, string? errorCode, string? errorMessage)
    {
        Project = project;
        ErrorCode = errorCode;
        ErrorMessage = errorMessage;
    }

    internal LaunchProjectInfo? Project { get; }
    internal string? ErrorCode { get; }
    internal string? ErrorMessage { get; }
    internal bool IsPlasmaBuild => Project is not null || ErrorCode is not null;

    internal static LaunchResolution NotPlasmaBuild() => new(null, null, null);
    internal static LaunchResolution Success(LaunchProjectInfo project) => new(project, null, null);
    internal static LaunchResolution Error(string code, string message) => new(null, code, message);
}
