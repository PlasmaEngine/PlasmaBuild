// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

namespace PlasmaBuild.Core.Rules;

/// <summary>
/// macOS settings of a target, used when it is built for <see cref="Configuration.TargetPlatform.Mac"/> and ignored
/// on other platforms.
/// </summary>
public sealed class MacTargetSettings
{
    /// <summary>
    /// Whether to build one binary that runs natively on Apple silicon and Intel Macs, with an arm64 and an x86_64
    /// slice. Static libraries the target produces are universal too. The precompiled header is built for the
    /// target architecture only, so the other slice compiles the header normally.
    /// </summary>
    public bool UniversalBinary { get; set; }

    /// <summary>
    /// Whether to package an executable target as an application bundle, <c>&lt;OutputName&gt;.app</c>, next to the
    /// executable. The bundle holds the executable in <c>Contents/MacOS</c>, the dynamic libraries it links against
    /// and <see cref="BundleFrameworks"/> in <c>Contents/Frameworks</c> (found through the
    /// <c>@executable_path/../Frameworks</c> rpath), and <see cref="BundleResources"/> in <c>Contents/Resources</c>.
    /// The executable outside the bundle is still built, so tools and plugins that find it by path keep working.
    /// </summary>
    public bool AppBundle { get; set; }

    /// <summary>
    /// The bundle's <c>CFBundleIdentifier</c>, in reverse-DNS form such as <c>com.example.Game</c>. Defaults to
    /// <c>com.example.&lt;OutputName&gt;</c>; set your own before distributing the application.
    /// </summary>
    public string? BundleIdentifier { get; set; }

    /// <summary>
    /// The bundle's version, written as <c>CFBundleShortVersionString</c> and <c>CFBundleVersion</c>. Defaults to 1.0.
    /// </summary>
    public string? BundleVersion { get; set; }

    /// <summary>
    /// An Info.plist, relative to the project root, copied into the bundle instead of the generated one. Its
    /// <c>CFBundleExecutable</c> must name the target's output.
    /// </summary>
    public string? InfoPlist { get; set; }

    /// <summary>
    /// Keys added to, or replacing, the generated Info.plist's. Values may be strings, booleans or integers.
    /// </summary>
    public Dictionary<string, object> InfoPlistEntries { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Files or folders, relative to the project root, copied into <c>Contents/Resources</c>. A folder keeps its name
    /// and contents.
    /// </summary>
    public List<string> BundleResources { get; } = [];

    /// <summary>
    /// Dynamic libraries or frameworks, relative to the project root, copied into <c>Contents/Frameworks</c> besides
    /// the ones the target links against, such as plugins the application loads at run time.
    /// </summary>
    public List<string> BundleFrameworks { get; } = [];
}
