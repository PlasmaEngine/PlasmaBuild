using System.ComponentModel;
using System.Diagnostics;
using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Generators;
using PlasmaBuild.Core.Rules;

namespace PlasmaBuild.Core.Tests;

public class CMakeGeneratorTests
{
    [Fact]
    public void Generate_EmitsNativeTargetsInterfaceModulesAndPortablePaths()
    {
        var projectRoot = CreateProjectRoot();
        try
        {
            Directory.CreateDirectory(Path.Combine(projectRoot, "Source", "App"));
            Directory.CreateDirectory(Path.Combine(projectRoot, "ThirdParty", "External", "include"));
            Directory.CreateDirectory(Path.Combine(projectRoot, "Generated", "QtCode"));
            File.WriteAllText(Path.Combine(projectRoot, "Source", "App", "main.cpp"), "int main() { return 0; }");
            File.WriteAllText(Path.Combine(projectRoot, "Source", "App", "helper.c"), "int Helper(void) { return 1; }");

            var context = CreateContext(projectRoot);
            var externalModule = new ExternalModule(context);
            var appModule = new AppModule(context);
            var appTarget = new AppTarget(context);
            var generator = new CMakeGenerator(projectRoot);

            var cmake = NormalizeLineEndings(generator.Generate(
                "Test Workspace",
                context,
                [appTarget],
                [appTarget],
                [externalModule, appModule]));

            cmake.Should().Contain("project(Test_Workspace LANGUAGES C CXX)");
            cmake.Should().Contain("set(CMAKE_CONFIGURATION_TYPES \"Debug;Development;Release;Shipping\"");
            cmake.Should().Contain("set(CMAKE_BUILD_TYPE \"Development\"");
            cmake.Should().Contain("$<$<CONFIG:Development>:PLASMABUILD_DEVELOPMENT=1>");
            cmake.Should().Contain("\"$<IF:$<CONFIG:Debug>,${PLASMABUILD_UNOPTIMIZED_OPTIONS},${PLASMABUILD_OPTIMIZED_OPTIONS}>\"");
            cmake.Should().Contain("RUNTIME_OUTPUT_DIRECTORY_DEVELOPMENT \"${CMAKE_CURRENT_SOURCE_DIR}/Binaries/Windows_Development\"");
            cmake.Should().Contain("RUNTIME_OUTPUT_DIRECTORY_RELEASE \"${CMAKE_CURRENT_SOURCE_DIR}/Binaries/Windows_Release\"");
            cmake.Should().Contain("if(WIN32)\n    add_custom_command(TARGET App PRE_BUILD");
            cmake.Should().Contain("-- cmd.exe /D /S /C \"echo Preparing App\"");
            cmake.Should().NotContain("$<$<PLATFORM_ID:Windows>:cmd.exe>");
            cmake.Should().Contain("add_library(ExternalModule INTERFACE)");
            cmake.Should().Contain("add_library(pb_obj_App_AppModule OBJECT");
            cmake.Should().Contain("add_executable(App\n    $<TARGET_OBJECTS:pb_obj_App_AppModule>\n)");
            cmake.Should().Contain("\"${CMAKE_CURRENT_SOURCE_DIR}/Generated/QtCode\"");
            cmake.Should().Contain("\"${CMAKE_CURRENT_SOURCE_DIR}/ThirdParty/External/lib/external.lib\"");
            cmake.Should().Contain("\"user32.lib\"");
            cmake.Should().NotContain($"Source/App/{Path.GetPathRoot(projectRoot)!.Replace('\\', '/')}");
            cmake.Should().NotContain("add_library(AppModule SHARED");
            cmake.Should().NotContain("\\");
        }
        finally
        {
            Directory.Delete(projectRoot, recursive: true);
        }
    }

    [Fact]
    public void Generate_NonDefaultArchitecture_OutputsToTheArchitectureFolder()
    {
        var projectRoot = CreateProjectRoot();
        try
        {
            Directory.CreateDirectory(Path.Combine(projectRoot, "Source", "App"));
            File.WriteAllText(Path.Combine(projectRoot, "Source", "App", "main.cpp"), "int main() { return 0; }");
            var context = new BuildContext
            {
                Platform = TargetPlatform.Windows,
                Architecture = TargetArchitecture.ARM64,
                Configuration = BuildConfiguration.Development,
                ProjectRoot = projectRoot,
                IntermediateDirectory = Path.Combine(projectRoot, "Intermediate"),
                OutputDirectory = Path.Combine(projectRoot, "Binaries", "Windows_ARM64_Development")
            };
            var target = new AppTarget(context);

            var cmake = NormalizeLineEndings(new CMakeGenerator(projectRoot).Generate(
                "Arm Workspace", context, [target], [target], [new ExternalModule(context), new AppModule(context)]));

            cmake.Should().Contain("RUNTIME_OUTPUT_DIRECTORY_DEVELOPMENT \"${CMAKE_CURRENT_SOURCE_DIR}/Binaries/Windows_ARM64_Development\"");
            cmake.Should().Contain("RUNTIME_OUTPUT_DIRECTORY_RELEASE \"${CMAKE_CURRENT_SOURCE_DIR}/Binaries/Windows_ARM64_Release\"");
            cmake.Should().NotContain("Binaries/Windows_ARM64_Development/Windows_ARM64");
        }
        finally
        {
            Directory.Delete(projectRoot, recursive: true);
        }
    }

    [Fact]
    public void Generate_UsesTheBuildIncludePathsAndDefinitions()
    {
        var projectRoot = CreateProjectRoot();
        try
        {
            Directory.CreateDirectory(Path.Combine(projectRoot, "Source", "Foundation", "Public"));
            Directory.CreateDirectory(Path.Combine(projectRoot, "Source", "Foundation", "Private"));
            Directory.CreateDirectory(Path.Combine(projectRoot, "Source", "Editor"));
            File.WriteAllText(Path.Combine(projectRoot, "Source", "Foundation", "Foundation.cpp"), "void Foundation() {}");
            File.WriteAllText(Path.Combine(projectRoot, "Source", "Editor", "Editor.cpp"), "int main() { return 0; }");

            var context = new BuildContext
            {
                Platform = TargetPlatform.Windows,
                Architecture = TargetArchitecture.X64,
                Configuration = BuildConfiguration.Development,
                ProjectRoot = projectRoot,
                IntermediateDirectory = Path.Combine(projectRoot, "Intermediate"),
                OutputDirectory = Path.Combine(projectRoot, "Binaries", "Windows_Development"),
                GlobalDefinitions = ["CONTEXT_VALUE=1"]
            };
            var foundationModule = new FoundationModule(context);
            var editorModule = new EditorModule(context);
            foundationModule.PublicDefinitions.Add("FOUNDATION_PUBLIC=1");
            foundationModule.PrivateDefinitions.Add("FOUNDATION_PRIVATE=1");
            var editorTarget = new EditorTarget(context);
            editorTarget.TargetDependencies.Clear();
            editorTarget.ExtraModules.Add(nameof(FoundationModule));

            var cmake = NormalizeLineEndings(new CMakeGenerator(projectRoot).Generate(
                "Engine",
                context,
                [editorTarget],
                [editorTarget],
                [foundationModule, editorModule]));

            var editorObjects = cmake[cmake.IndexOf("add_library(pb_obj_Editor_EditorModule OBJECT", StringComparison.Ordinal)..];
            editorObjects = editorObjects[..editorObjects.IndexOf("set_target_properties", StringComparison.Ordinal)];
            editorObjects.Should().Contain("\"PLASMABUILD_WINDOWS=1\"")
                .And.Contain("\"CONTEXT_VALUE=1\"")
                .And.Contain("\"FOUNDATION_PUBLIC=1\"")
                .And.NotContain("FOUNDATION_PRIVATE")
                .And.Contain("\"${CMAKE_CURRENT_SOURCE_DIR}/Source/Foundation/Public\"")
                .And.NotContain("Source/Foundation/Private");
        }
        finally
        {
            Directory.Delete(projectRoot, recursive: true);
        }
    }

    [Fact]
    public void Generate_OptimisesEveryConfigurationButDebugLikeTheBuild()
    {
        var projectRoot = CreateProjectRoot();
        try
        {
            Directory.CreateDirectory(Path.Combine(projectRoot, "Source", "App"));
            File.WriteAllText(Path.Combine(projectRoot, "Source", "App", "main.cpp"), "int main() { return 0; }");
            var context = CreateContext(projectRoot);
            var appModule = new SoloModule(context);
            var steppedModule = new SoloModule(context) { OptimizeCode = OptimizationLevel.Disabled };
            var appTarget = new SoloTarget(context);

            var cmake = NormalizeLineEndings(new CMakeGenerator(projectRoot).Generate(
                "App", context, [appTarget], [appTarget], [appModule]));
            var stepped = NormalizeLineEndings(new CMakeGenerator(projectRoot).Generate(
                "App", context, [appTarget], [appTarget], [steppedModule]));

            cmake.Should().Contain("set(CMAKE_${plasmabuild_language}_FLAGS_${plasmabuild_config} \"\")")
                .And.Contain("foreach(plasmabuild_config IN ITEMS DEBUG DEVELOPMENT RELEASE SHIPPING)")
                .And.Contain("set(PLASMABUILD_OPTIMIZED_OPTIONS /O2)")
                .And.Contain("set(PLASMABUILD_OPTIMIZED_OPTIONS -O3)")
                .And.Contain("\"$<IF:$<CONFIG:Debug>,${PLASMABUILD_UNOPTIMIZED_OPTIONS},${PLASMABUILD_OPTIMIZED_OPTIONS}>\"")
                .And.Contain("\"${PLASMABUILD_DEBUG_INFO_COMPILE_OPTIONS}\"")
                .And.Contain("\"${PLASMABUILD_DEBUG_INFO_LINK_OPTIONS}\"")
                .And.NotContain("/INCREMENTAL")
                .And.NotContain("$<CONFIG:Development>,$<COMPILE_LANG_AND_ID");
            stepped.Should().Contain("    \"${PLASMABUILD_UNOPTIMIZED_OPTIONS}\"")
                .And.NotContain("$<IF:$<CONFIG:Debug>");
        }
        finally
        {
            Directory.Delete(projectRoot, recursive: true);
        }
    }

    [Fact]
    public void Generate_CompilesPlatformFolderSourcesOnlyForTheirPlatform()
    {
        var projectRoot = CreateProjectRoot();
        try
        {
            var sourceDirectory = Path.Combine(projectRoot, "Source", "App");
            Directory.CreateDirectory(Path.Combine(sourceDirectory, "Platforms", "Windows"));
            Directory.CreateDirectory(Path.Combine(sourceDirectory, "Platforms", "Linux"));
            File.WriteAllText(Path.Combine(sourceDirectory, "main.cc"), "int main() { return 0; }");
            File.WriteAllText(Path.Combine(sourceDirectory, "Platforms", "Windows", "WindowsWindow.cpp"), "void Window() {}");
            File.WriteAllText(Path.Combine(sourceDirectory, "Platforms", "Linux", "LinuxWindow.cpp"), "void Window() {}");
            var context = CreateContext(projectRoot);
            var appTarget = new SoloTarget(context);

            var cmake = NormalizeLineEndings(new CMakeGenerator(projectRoot).Generate(
                "App", context, [appTarget], [appTarget], [new SoloModule(context)]));

            cmake.Should().Contain("Source/App/main.cc")
                .And.Contain("Source/App/Platforms/Windows/WindowsWindow.cpp")
                .And.NotContain("LinuxWindow.cpp");
        }
        finally
        {
            Directory.Delete(projectRoot, recursive: true);
        }
    }

    [Fact]
    public void Generate_EmitsRuleSettingsThatDifferBetweenConfigurationsForTheirConfiguration()
    {
        var projectRoot = CreateProjectRoot();
        try
        {
            Directory.CreateDirectory(Path.Combine(projectRoot, "Source", "App"));
            File.WriteAllText(Path.Combine(projectRoot, "Source", "App", "main.cpp"), "int main() { return 0; }");
            var context = CreateContext(projectRoot);
            var configurationRules = Enum.GetValues<BuildConfiguration>().ToDictionary(
                configuration => configuration,
                configuration =>
                {
                    var configurationContext = CreateContext(projectRoot, configuration);
                    var module = new SoloModule(configurationContext);
                    module.PublicDefinitions.Add("APP_COMMON=1");
                    module.PrivateDefinitions.Add($"APP_{configuration.ToString().ToUpperInvariant()}=1");
                    if (configuration != BuildConfiguration.Shipping)
                    {
                        module.PrivateDefinitions.Add("APP_TOOLS=1");
                        module.AdditionalCompilerFlags.Add("/bigobj");
                    }

                    var target = new SoloTarget(configurationContext);
                    return new CMakeConfigurationRules { Targets = [target], Modules = [module] };
                });
            var developmentRules = configurationRules[BuildConfiguration.Development];

            var cmake = NormalizeLineEndings(new CMakeGenerator(projectRoot).Generate(
                "App",
                context,
                developmentRules.Targets,
                developmentRules.Targets,
                developmentRules.Modules,
                configurationRules));

            cmake.Should().Contain("    \"APP_COMMON=1\"")
                .And.Contain("\"$<$<CONFIG:Debug>:APP_DEBUG=1>\"")
                .And.Contain("\"$<$<CONFIG:Shipping>:APP_SHIPPING=1>\"")
                .And.Contain("\"$<$<CONFIG:Debug,Development,Release>:APP_TOOLS=1>\"")
                .And.Contain("\"$<$<CONFIG:Debug,Development,Release>:/bigobj>\"")
                .And.NotContain("    \"APP_DEVELOPMENT=1\"");
        }
        finally
        {
            Directory.Delete(projectRoot, recursive: true);
        }
    }

    [Fact]
    public void Generate_UsesTargetOwnershipAndOutputNames()
    {
        var projectRoot = CreateProjectRoot();
        try
        {
            Directory.CreateDirectory(Path.Combine(projectRoot, "Source", "Foundation"));
            Directory.CreateDirectory(Path.Combine(projectRoot, "Source", "Editor"));
            File.WriteAllText(Path.Combine(projectRoot, "Source", "Foundation", "Foundation.cpp"), "void Foundation() {}");
            File.WriteAllText(Path.Combine(projectRoot, "Source", "Editor", "Editor.cpp"), "int main() { return 0; }");

            var context = CreateContext(projectRoot);
            var foundationModule = new FoundationModule(context);
            var editorModule = new EditorModule(context);
            var foundationTarget = new FoundationTarget(context);
            var editorTarget = new EditorTarget(context);
            var generator = new CMakeGenerator(projectRoot);

            var cmake = NormalizeLineEndings(generator.Generate(
                "Engine",
                context,
                [editorTarget],
                [foundationTarget, editorTarget],
                [foundationModule, editorModule]));

            cmake.Should().Contain("add_library(Foundation SHARED");
            cmake.Should().Contain("OUTPUT_NAME \"plFoundation\"");
            cmake.Should().Contain("add_library(pb_obj_Editor_EditorModule OBJECT");
            cmake.Should().NotContain("pb_obj_Editor_FoundationModule");
            cmake.Should().Contain("target_link_libraries(Editor PRIVATE\n    Foundation\n)");
            cmake.Should().Contain("add_dependencies(Editor\n    Foundation\n)");
        }
        finally
        {
            Directory.Delete(projectRoot, recursive: true);
        }
    }

    [Fact]
    public async Task Generate_PlasmaBuildBackendEmitsRiderCodeModelAndProxyTargets()
    {
        var projectRoot = CreateProjectRoot();
        try
        {
            Directory.CreateDirectory(Path.Combine(projectRoot, "Source", "App", "Public"));
            File.WriteAllText(
                Path.Combine(projectRoot, "Source", "App", "main.cpp"),
                "int main() { return 0; }");
            File.WriteAllText(
                Path.Combine(projectRoot, "Source", "App", "Public", "App.hpp"),
                "#pragma once");
            File.WriteAllText(
                Path.Combine(projectRoot, "App.target.cs"),
                "// Rider should display PlasmaBuild rule files.");

            var context = CreateContext(projectRoot);
            var externalModule = new ExternalModule(context);
            var module = new AppModule(context);
            var target = new AppTarget(context);
            var generator = new CMakeGenerator(projectRoot, CMakeBuildBackend.PlasmaBuild);

            var cmake = NormalizeLineEndings(generator.Generate(
                "Rider Proxy",
                context,
                [target],
                [target],
                [externalModule, module]));

            cmake.Should().Contain("project(Rider_Proxy LANGUAGES C CXX)");
            cmake.Should().Contain("add_library(pb_ide_App_AppModule OBJECT EXCLUDE_FROM_ALL");
            cmake.Should().Contain("\"${CMAKE_CURRENT_SOURCE_DIR}/Source/App/Public/App.hpp\"");
            cmake.Should().Contain("add_custom_target(App\n");
            cmake.Should().Contain("COMMAND \"${PLASMABUILD_EXECUTABLE}\" build \"App\"");
            cmake.Should().Contain("--configuration \"$<CONFIG>\"");
            cmake.Should().Contain("add_custom_target(App_Rebuild\n");
            cmake.Should().Contain("--clean");
            cmake.Should().Contain("add_custom_target(App_Clean\n");
            cmake.Should().Contain("add_custom_target(App_Run\n");
            cmake.Should().Contain("add_custom_target(PlasmaBuild_All ALL\n");
            cmake.Should().Contain("add_custom_target(PlasmaBuild_Rules SOURCES");
            cmake.Should().NotContain("add_executable(App\n");
            cmake.Should().NotContain("target_link_libraries(App PRIVATE");

            if (CanStartCMake())
            {
                await generator.GenerateAsync(
                    "Rider Proxy",
                    context,
                    [target],
                    [target],
                    [externalModule, module]);
                using var process = Process.Start(new ProcessStartInfo
                {
                    FileName = "cmake",
                    ArgumentList =
                    {
                        "-S", projectRoot,
                        "-B", Path.Combine(projectRoot, "rider-build"),
                        "-D", "PLASMABUILD_EXECUTABLE=plasmabuild"
                    },
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
                process.Should().NotBeNull();

                var standardOutput = await process!.StandardOutput.ReadToEndAsync();
                var standardError = await process.StandardError.ReadToEndAsync();
                await process.WaitForExitAsync();

                process.ExitCode.Should().Be(
                    0,
                    $"CMake Rider proxy output:{Environment.NewLine}{standardOutput}{Environment.NewLine}{standardError}");
            }
        }
        finally
        {
            Directory.Delete(projectRoot, recursive: true);
        }
    }

    [Fact]
    public async Task Generate_ConfiguresWithCMakeWhenAvailable()
    {
        if (!CanStartCMake())
        {
            return;
        }

        var projectRoot = CreateProjectRoot();
        try
        {
            Directory.CreateDirectory(Path.Combine(projectRoot, "Source", "Smoke"));
            File.WriteAllText(Path.Combine(projectRoot, "Source", "Smoke", "main.cpp"), "int main() { return 0; }");
            File.WriteAllText(Path.Combine(projectRoot, "Source", "Smoke", "helper.c"), "int Helper(void) { return 1; }");

            var context = CreateContext(projectRoot);
            var module = new SmokeModule(context);
            var target = new SmokeTarget(context);
            var generator = new CMakeGenerator(projectRoot);
            await generator.GenerateAsync("Smoke", context, [target], [target], [module]);

            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = "cmake",
                ArgumentList =
                {
                    "-S", projectRoot,
                    "-B", Path.Combine(projectRoot, "build"),
                    "-D", "CMAKE_BUILD_TYPE=Development"
                },
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            });
            process.Should().NotBeNull();

            var standardOutput = await process!.StandardOutput.ReadToEndAsync();
            var standardError = await process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();

            process.ExitCode.Should().Be(0, $"CMake output:{Environment.NewLine}{standardOutput}{Environment.NewLine}{standardError}");

            using var buildProcess = Process.Start(new ProcessStartInfo
            {
                FileName = "cmake",
                ArgumentList =
                {
                    "--build", Path.Combine(projectRoot, "build"),
                    "--config", "Development",
                    "--target", nameof(SmokeTarget).Replace("Target", string.Empty)
                },
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            });
            buildProcess.Should().NotBeNull();

            var buildOutput = await buildProcess!.StandardOutput.ReadToEndAsync();
            var buildError = await buildProcess.StandardError.ReadToEndAsync();
            await buildProcess.WaitForExitAsync();

            buildProcess.ExitCode.Should().Be(0, $"CMake build output:{Environment.NewLine}{buildOutput}{Environment.NewLine}{buildError}");
        }
        finally
        {
            Directory.Delete(projectRoot, recursive: true);
        }
    }

    private static string CreateProjectRoot()
    {
        var path = Path.Combine(Path.GetTempPath(), $"PlasmaBuildCMakeTests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private static string NormalizeLineEndings(string value) => value.Replace("\r\n", "\n");

    private static bool CanStartCMake()
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = "cmake",
                Arguments = "--version",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            });
            process?.WaitForExit();
            return process?.ExitCode == 0;
        }
        catch (Win32Exception)
        {
            return false;
        }
    }

    private static BuildContext CreateContext(
        string projectRoot,
        BuildConfiguration configuration = BuildConfiguration.Development) => new()
    {
        Platform = TargetPlatform.Windows,
        Architecture = TargetArchitecture.X64,
        Configuration = configuration,
        ProjectRoot = projectRoot,
        IntermediateDirectory = Path.Combine(projectRoot, "Intermediate"),
        OutputDirectory = Path.Combine(projectRoot, "Binaries", $"Windows_{configuration}")
    };

    private sealed class ExternalModule : ModuleRules
    {
        public ExternalModule(BuildContext context) : base(context)
        {
            Type = ModuleType.ThirdParty;
            SourceDirectory = "ThirdParty/External";
            ExportsSymbols = false;
            PublicIncludePaths.Add("include");
            PublicLibraries.Add("ThirdParty/External/lib/external.lib");
        }
    }

    private sealed class AppModule : ModuleRules
    {
        public AppModule(BuildContext context) : base(context)
        {
            SourceDirectory = "Source/App";
            PublicIncludePaths.Add(Path.Combine(context.ProjectRoot, "Generated", "QtCode"));
            PublicDependencies.Add(nameof(ExternalModule));
            PublicSystemLibraries.Add("user32.lib");
        }
    }

    private sealed class AppTarget : TargetRules
    {
        public AppTarget(BuildContext context) : base(context)
        {
            ExtraModules.Add(nameof(AppModule));
            PreBuildSteps.Add(new BuildStep
            {
                Command = "echo Preparing App",
                Description = "Prepare App"
            });
        }
    }

    private sealed class SoloModule : ModuleRules
    {
        public SoloModule(BuildContext context) : base(context)
        {
            SourceDirectory = "Source/App";
        }
    }

    private sealed class SoloTarget : TargetRules
    {
        public SoloTarget(BuildContext context) : base(context)
        {
            ExtraModules.Add(nameof(SoloModule));
        }
    }

    private sealed class FoundationModule : ModuleRules
    {
        public FoundationModule(BuildContext context) : base(context)
        {
            SourceDirectory = "Source/Foundation";
        }
    }

    private sealed class EditorModule : ModuleRules
    {
        public EditorModule(BuildContext context) : base(context)
        {
            SourceDirectory = "Source/Editor";
            PublicDependencies.Add(nameof(FoundationModule));
        }
    }

    private sealed class FoundationTarget : TargetRules
    {
        public FoundationTarget(BuildContext context) : base(context)
        {
            Type = TargetType.SharedLibrary;
            OutputName = "plFoundation";
            ExtraModules.Add(nameof(FoundationModule));
        }
    }

    private sealed class EditorTarget : TargetRules
    {
        public EditorTarget(BuildContext context) : base(context)
        {
            ExtraModules.Add(nameof(EditorModule));
            TargetDependencies.Add(nameof(FoundationTarget).Replace("Target", string.Empty));
        }
    }

    private sealed class SmokeModule : ModuleRules
    {
        public SmokeModule(BuildContext context) : base(context)
        {
            SourceDirectory = "Source/Smoke";
            PCHUsage = PCHUsage.None;
        }
    }

    private sealed class SmokeTarget : TargetRules
    {
        public SmokeTarget(BuildContext context) : base(context)
        {
            ExtraModules.Add(nameof(SmokeModule));
            UseUnityBuild = false;
            UsePCHFiles = false;
        }
    }
}
