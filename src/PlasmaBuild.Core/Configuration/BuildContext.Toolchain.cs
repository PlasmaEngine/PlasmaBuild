// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

namespace PlasmaBuild.Core.Configuration;

public sealed partial class BuildContext
{
    private readonly Lock _toolchainLock = new();
    private ToolchainInfo? _toolchain;
    private bool _toolchainResolved;

    /// <summary>
    /// Resolves the toolchain of a platform and architecture for contexts without a
    /// <see cref="ToolchainResolver"/>. The command-line tool registers one that detects the installed SDKs.
    /// </summary>
    public static Func<TargetPlatform, TargetArchitecture, ToolchainInfo?>? DefaultToolchainResolver { get; set; }

    /// <summary>
    /// Resolves the toolchain of this context; <see cref="DefaultToolchainResolver"/> when not set.
    /// </summary>
    public Func<TargetPlatform, TargetArchitecture, ToolchainInfo?>? ToolchainResolver { get; init; }

    /// <summary>
    /// Read-only paths of the toolchain this context builds with (compiler, linker, SDK roots), or null when it is
    /// not available, for example because the platform's SDK is not installed. Resolved on first use.
    /// </summary>
    public ToolchainInfo? Toolchain
    {
        get
        {
            lock (_toolchainLock)
            {
                if (!_toolchainResolved)
                {
                    _toolchain = (ToolchainResolver ?? DefaultToolchainResolver)?.Invoke(Platform, Architecture);
                    _toolchainResolved = true;
                }

                return _toolchain;
            }
        }
    }
}
