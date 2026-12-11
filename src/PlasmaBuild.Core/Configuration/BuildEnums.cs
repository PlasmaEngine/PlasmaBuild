// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

namespace PlasmaBuild.Core.Configuration;

/// <summary>
/// Target architecture for compilation.
/// </summary>
public enum TargetArchitecture
{
    Unknown,
    X64,
    X86,
    ARM64,
    ARMv7,

    /// <summary>
    /// 32-bit WebAssembly.
    /// </summary>
    Wasm32
}

/// <summary>
/// Build configuration type.
/// </summary>
public enum BuildConfiguration
{
    Debug,
    Development,
    Release,
    Shipping
}

/// <summary>
/// Type of build target.
/// </summary>
public enum TargetType
{
    Executable,
    StaticLibrary,
    SharedLibrary,
    HeaderOnly
}

/// <summary>
/// Generated output type for an individual module.
/// </summary>
public enum ModuleOutputType
{
    Default,
    StaticLibrary,
    SharedLibrary
}

/// <summary>
/// Type of module.
/// </summary>
public enum ModuleType
{
    Runtime,
    Editor,
    ThirdParty,
    Plugin,
    Test
}

/// <summary>
/// Programming language for the module.
/// </summary>
public enum ModuleLanguage
{
    Cpp,
    CSharp
}

/// <summary>
/// Precompiled header usage mode.
/// </summary>
public enum PCHUsage
{
    None,
    UseExplicitOrShared,
    UseSharedPCHs,
    NoPCHs
}

/// <summary>
/// Optimization level for compilation.
/// </summary>
public enum OptimizationLevel
{
    Disabled,
    Debug,
    Development,
    Shipping,
    Size,
    SizeAndSpeed
}

/// <summary>
/// Warning level for compilation.
/// </summary>
public enum WarningLevel
{
    Off,
    Level1,
    Level2,
    Level3,
    Level4,
    EnableAll
}

/// <summary>
/// Link type for targets.
/// </summary>
public enum LinkType
{
    Default,
    Monolithic,
    Modular
}

/// <summary>
/// C++ language standard.
/// </summary>
public enum CppStandard
{
    Cpp14,
    Cpp17,
    Cpp20,
    Cpp23,
    Latest
}

/// <summary>
/// C language standard.
/// </summary>
public enum CStandard
{
    C11,
    C17,
    C23,
    Latest
}

/// <summary>
/// C# language version.
/// </summary>
public enum CSharpVersion
{
    CSharp10,
    CSharp11,
    CSharp12,
    CSharp13,
    Latest,
    CSharp14
}

/// <summary>
/// .NET target framework.
/// </summary>
public enum DotNetFramework
{
    Net60,
    Net70,
    Net80,
    Net90,
    NetStandard20,
    NetStandard21,
    Net100
}

/// <summary>
/// Qt major version.
/// </summary>
public enum QtVersion
{
    None,
    Qt5,
    Qt6
}
