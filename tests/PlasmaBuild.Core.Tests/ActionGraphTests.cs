// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

namespace PlasmaBuild.Core.Tests;

/// <summary>
/// Tests for ActionGraph dependency management and topological sorting.
/// </summary>
public class ActionGraphTests
{
    [Fact]
    public void AddAction_IncreasesCount()
    {
        // Arrange
        var graph = new ActionGraph();
        var action = CreateAction("action1");

        // Act
        graph.AddAction(action);

        // Assert
        graph.Count.Should().Be(1);
    }

    [Fact]
    public void AddAction_WithDuplicateId_ThrowsException()
    {
        // Arrange
        var graph = new ActionGraph();
        var action1 = CreateAction("action1");
        var action2 = CreateAction("action1");
        graph.AddAction(action1);

        // Act & Assert
        var act = () => graph.AddAction(action2);
        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*already exists*");
    }

    [Fact]
    public void GetAction_ReturnsCorrectAction()
    {
        // Arrange
        var graph = new ActionGraph();
        var action = CreateAction("test-action");
        graph.AddAction(action);

        // Act
        var result = graph.GetAction("test-action");

        // Assert
        result.Should().NotBeNull();
        result!.Id.Should().Be("test-action");
    }

    [Fact]
    public void GetAction_WithNonexistentId_ReturnsNull()
    {
        // Arrange
        var graph = new ActionGraph();

        // Act
        var result = graph.GetAction("nonexistent");

        // Assert
        result.Should().BeNull();
    }

    [Fact]
    public void AddDependency_CreatesDependencyRelationship()
    {
        // Arrange
        var graph = new ActionGraph();
        var action1 = CreateAction("action1");
        var action2 = CreateAction("action2");
        graph.AddAction(action1);
        graph.AddAction(action2);

        // Act
        graph.AddDependency("action2", "action1");

        // Assert
        action2.Dependencies.Should().Contain(action1);
        action1.Dependents.Should().Contain(action2);
    }

    [Fact]
    public void AddDependency_WithNonexistentDependent_ThrowsException()
    {
        // Arrange
        var graph = new ActionGraph();
        var action = CreateAction("action1");
        graph.AddAction(action);

        // Act & Assert
        var act = () => graph.AddDependency("nonexistent", "action1");
        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*not found*");
    }

    [Fact]
    public void GetTopologicalOrder_ReturnsDependenciesFirst()
    {
        // Arrange
        var graph = new ActionGraph();
        var action1 = CreateAction("compile1");
        var action2 = CreateAction("compile2");
        var action3 = CreateAction("link");
        
        graph.AddAction(action1);
        graph.AddAction(action2);
        graph.AddAction(action3);
        graph.AddDependency("link", "compile1");
        graph.AddDependency("link", "compile2");

        // Act
        var order = graph.GetTopologicalOrder();

        // Assert
        order.Should().HaveCount(3);
        var linkIndex = order.ToList().IndexOf(action3);
        var compile1Index = order.ToList().IndexOf(action1);
        var compile2Index = order.ToList().IndexOf(action2);
        
        linkIndex.Should().BeGreaterThan(compile1Index);
        linkIndex.Should().BeGreaterThan(compile2Index);
    }

    [Fact]
    public void GetTopologicalOrder_DetectsCircularDependency()
    {
        // Arrange
        var graph = new ActionGraph();
        var action1 = CreateAction("action1");
        var action2 = CreateAction("action2");
        
        graph.AddAction(action1);
        graph.AddAction(action2);
        
        // Create circular dependency manually
        action1.Dependencies.Add(action2);
        action2.Dependencies.Add(action1);

        // Act & Assert
        var act = () => graph.GetTopologicalOrder();
        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*Circular dependency*");
    }

    [Fact]
    public void GetReadyActions_ReturnsActionsWithCompletedDependencies()
    {
        // Arrange
        var graph = new ActionGraph();
        var action1 = CreateAction("action1");
        var action2 = CreateAction("action2");
        
        graph.AddAction(action1);
        graph.AddAction(action2);
        graph.AddDependency("action2", "action1");

        // Act - before completing action1
        var readyBefore = graph.GetReadyActions();

        // Assert
        readyBefore.Should().HaveCount(1);
        readyBefore.Should().Contain(action1);

        // Complete action1
        action1.Status = ActionStatus.Completed;

        // Act - after completing action1
        var readyAfter = graph.GetReadyActions();

        // Assert
        readyAfter.Should().HaveCount(1);
        readyAfter.Should().Contain(action2);
    }

    [Fact]
    public void IsComplete_ReturnsTrueWhenAllActionsComplete()
    {
        // Arrange
        var graph = new ActionGraph();
        var action1 = CreateAction("action1");
        var action2 = CreateAction("action2");
        
        graph.AddAction(action1);
        graph.AddAction(action2);

        // Act & Assert - initially not complete
        graph.IsComplete.Should().BeFalse();

        // Complete all actions
        action1.Status = ActionStatus.Completed;
        action2.Status = ActionStatus.Completed;

        // Now should be complete
        graph.IsComplete.Should().BeTrue();
    }

    [Fact]
    public void HasFailures_ReturnsTrueWhenAnyActionFailed()
    {
        // Arrange
        var graph = new ActionGraph();
        var action1 = CreateAction("action1");
        var action2 = CreateAction("action2");
        
        graph.AddAction(action1);
        graph.AddAction(action2);

        // Act & Assert - initially no failures
        graph.HasFailures.Should().BeFalse();

        // Mark one as failed
        action1.Status = ActionStatus.Failed;

        // Now should have failures
        graph.HasFailures.Should().BeTrue();
    }

    [Fact]
    public void GetStatistics_ReturnsCorrectCounts()
    {
        // Arrange
        var graph = new ActionGraph();
        graph.AddAction(CreateAction("compile1", ActionType.Compile));
        graph.AddAction(CreateAction("compile2", ActionType.Compile));
        graph.AddAction(CreateAction("compile3", ActionType.Compile));
        graph.AddAction(CreateAction("link1", ActionType.Link));
        graph.AddAction(CreateAction("archive1", ActionType.Archive));

        // Act
        var stats = graph.GetStatistics();

        // Assert
        stats.TotalActions.Should().Be(5);
        stats.CompileActions.Should().Be(3);
        stats.LinkActions.Should().Be(1);
        stats.ArchiveActions.Should().Be(1);
    }

    [Fact]
    public void Reset_SetsAllStatusesToPending()
    {
        // Arrange
        var graph = new ActionGraph();
        var action1 = CreateAction("action1");
        var action2 = CreateAction("action2");
        
        graph.AddAction(action1);
        graph.AddAction(action2);

        action1.Status = ActionStatus.Completed;
        action2.Status = ActionStatus.Failed;

        // Act
        graph.Reset();

        // Assert
        action1.Status.Should().Be(ActionStatus.Pending);
        action2.Status.Should().Be(ActionStatus.Pending);
    }

    [Fact]
    public void GetCriticalPath_ReturnsLongestChain()
    {
        // Arrange
        var graph = new ActionGraph();
        
        // Path 1: A -> B -> C (3 actions)
        var actionA = CreateAction("A", estimatedDuration: TimeSpan.FromSeconds(10));
        var actionB = CreateAction("B", estimatedDuration: TimeSpan.FromSeconds(10));
        var actionC = CreateAction("C", estimatedDuration: TimeSpan.FromSeconds(10));
        
        // Path 2: X -> Y (2 actions)
        var actionX = CreateAction("X", estimatedDuration: TimeSpan.FromSeconds(5));
        var actionY = CreateAction("Y", estimatedDuration: TimeSpan.FromSeconds(5));

        graph.AddAction(actionA);
        graph.AddAction(actionB);
        graph.AddAction(actionC);
        graph.AddAction(actionX);
        graph.AddAction(actionY);

        graph.AddDependency("B", "A");
        graph.AddDependency("C", "B");
        graph.AddDependency("Y", "X");

        // Act
        var criticalPath = graph.GetCriticalPath();

        // Assert
        criticalPath.Should().HaveCountGreaterOrEqualTo(3);
    }

    [Fact]
    public void ComputePriorities_AssignsLowerPriorityToCriticalPath()
    {
        // Arrange
        var graph = new ActionGraph();
        var actionA = CreateAction("A", estimatedDuration: TimeSpan.FromSeconds(100));
        var actionB = CreateAction("B", estimatedDuration: TimeSpan.FromSeconds(1));
        
        graph.AddAction(actionA);
        graph.AddAction(actionB);

        // Act
        graph.ComputePriorities();

        // Assert - all actions should have priorities assigned
        actionA.Priority.Should().BeLessThanOrEqualTo(1000);
        actionB.Priority.Should().BeLessThanOrEqualTo(1000);
    }

    [Fact]
    public void ComputePriorities_LongestRemainingChainStartsFirst()
    {
        // A (1s) -> B (1s) -> C (1s) is longer than X (2s), although X alone is the slowest action.
        var graph = new ActionGraph();
        var actionA = CreateAction("A", estimatedDuration: TimeSpan.FromSeconds(1));
        var actionB = CreateAction("B", estimatedDuration: TimeSpan.FromSeconds(1));
        var actionC = CreateAction("C", estimatedDuration: TimeSpan.FromSeconds(1));
        var actionX = CreateAction("X", estimatedDuration: TimeSpan.FromSeconds(2));
        foreach (var action in new[] { actionA, actionB, actionC, actionX })
            graph.AddAction(action);
        graph.AddDependency("B", "A");
        graph.AddDependency("C", "B");

        graph.ComputePriorities();

        actionA.Priority.Should().Be(-3000);
        actionB.Priority.Should().Be(-2000);
        actionC.Priority.Should().Be(-1000);
        actionX.Priority.Should().Be(-2000);
        actionA.Priority.Should().BeLessThan(actionX.Priority);
    }

    [Fact]
    public void ComputePriorities_UsesSuppliedDurationEstimates()
    {
        var graph = new ActionGraph();
        var quick = CreateAction("quick", estimatedDuration: TimeSpan.FromSeconds(10));
        var slow = CreateAction("slow", estimatedDuration: TimeSpan.FromSeconds(1));
        graph.AddAction(quick);
        graph.AddAction(slow);

        graph.ComputePriorities(action => action.Id == "slow" ? TimeSpan.FromMinutes(1) : TimeSpan.FromMilliseconds(5));

        slow.Priority.Should().Be(-60000);
        quick.Priority.Should().Be(-5);
    }

    [Fact]
    public void MarkUpToDateActionsAsSkipped_DoesNotSkipActionWithMissingDependencyOutput()
    {
        // Arrange
        var tempDir = Path.Combine(Path.GetTempPath(), $"PlasmaBuildTests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var sourceFile = Path.Combine(tempDir, "Source.cpp");
            var objectFile = Path.Combine(tempDir, "Source.obj");
            var executableFile = Path.Combine(tempDir, "Test.exe");

            File.WriteAllText(sourceFile, "source");
            File.WriteAllText(executableFile, "exe");
            File.SetLastWriteTimeUtc(sourceFile, DateTime.UtcNow.AddMinutes(-10));
            File.SetLastWriteTimeUtc(executableFile, DateTime.UtcNow);

            var compileAction = CreateAction("compile", outputs: [objectFile]);
            var linkAction = CreateAction(
                "link",
                ActionType.Link,
                inputs: [objectFile],
                outputs: [executableFile]);
            linkAction.Dependencies.Add(compileAction);
            compileAction.Dependents.Add(linkAction);

            var graph = new ActionGraph();
            graph.AddAction(compileAction);
            graph.AddAction(linkAction);

            // Act
            graph.MarkUpToDateActionsAsSkipped();

            // Assert
            linkAction.Status.Should().Be(ActionStatus.Pending);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void MarkUpToDateActionsAsSkipped_DoesNotSkipActionWithoutOutputs()
    {
        var graph = new ActionGraph();
        var action = CreateAction("custom", ActionType.Custom, outputs: []);
        graph.AddAction(action);

        var skipped = graph.MarkUpToDateActionsAsSkipped();

        skipped.Should().Be(0);
        action.Status.Should().Be(ActionStatus.Pending);
    }

    [Fact]
    public void MarkUpToDateActionsAsSkipped_SkipsManagedCustomActionWithCurrentOutputs()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"PlasmaBuildTests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var outputFile = Path.Combine(tempDir, "Deploy.stamp");
            File.WriteAllText(outputFile, "old");

            var graph = new ActionGraph();
            var action = CreateAction("managed", ActionType.Custom, outputs: [outputFile], managedAction: (_, _) => Task.FromResult(BuildStepResult.Succeeded()));
            graph.AddAction(action);

            var skipped = graph.MarkUpToDateActionsAsSkipped();

            skipped.Should().Be(1);
            action.Status.Should().Be(ActionStatus.Skipped);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Build_AddsPreAndPostBuildStepActions()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"PlasmaBuildTests-{Guid.NewGuid():N}");
        var sourceDir = Path.Combine(tempDir, "Source", "AppModule");
        Directory.CreateDirectory(sourceDir);

        try
        {
            File.WriteAllText(Path.Combine(sourceDir, "App.cpp"), "int main() { return 0; }");

            var context = new BuildContext
            {
                Platform = TargetPlatform.Windows,
                Architecture = TargetArchitecture.X64,
                Configuration = BuildConfiguration.Development,
                ProjectRoot = tempDir,
                OutputDirectory = Path.Combine(tempDir, "Binaries"),
                IntermediateDirectory = Path.Combine(tempDir, "Intermediate")
            };

            var target = new AppTarget(context);
            target.ExtraModules.Add("AppModule");
            target.PreBuildSteps.Add(new BuildStep { Description = "Generate code", Command = "generate" });
            target.PostBuildSteps.Add(new BuildStep { Description = "Deploy runtime", Command = "deploy" });

            var module = new AppModule(context)
            {
                SourceDirectory = "Source/AppModule"
            };

            var graph = new ActionGraphBuilder(context, new TestToolchain(), new Sha256DigestCalculator())
                .Build(target, new ModuleRules[] { module });

            var preBuild = graph.Actions.Single(a => a.Description == "Generate code");
            var postBuild = graph.Actions.Single(a => a.Description == "Deploy runtime");
            var compile = graph.Actions.Single(a => a.Type == ActionType.Compile);
            var link = graph.Actions.Single(a => a.Type == ActionType.Link);

            preBuild.Outputs.Should().BeEmpty();
            preBuild.Inputs.Should().BeEmpty();
            postBuild.Outputs.Should().BeEmpty();
            compile.Dependencies.Should().Contain(preBuild);
            link.Dependencies.Should().Contain(compile);
            postBuild.Dependencies.Should().Contain(preBuild);
            postBuild.Dependencies.Should().Contain(compile);
            postBuild.Dependencies.Should().Contain(link);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Build_ChainsPostBuildStepsInDeclarationOrder()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"PlasmaBuildTests-{Guid.NewGuid():N}");
        var sourceDir = Path.Combine(tempDir, "Source", "AppModule");
        Directory.CreateDirectory(sourceDir);

        try
        {
            File.WriteAllText(Path.Combine(sourceDir, "App.cpp"), "int main() { return 0; }");

            var context = new BuildContext
            {
                Platform = TargetPlatform.Windows,
                Architecture = TargetArchitecture.X64,
                Configuration = BuildConfiguration.Development,
                ProjectRoot = tempDir,
                OutputDirectory = Path.Combine(tempDir, "Binaries"),
                IntermediateDirectory = Path.Combine(tempDir, "Intermediate")
            };

            var target = new AppTarget(context);
            target.ExtraModules.Add("AppModule");
            target.PostBuildSteps.Add(new BuildStep { Description = "Deploy bundle", Command = "deploy-bundle" });
            target.PostBuildSteps.Add(new BuildStep { Description = "Finalize runtime", Command = "finalize-runtime" });

            var module = new AppModule(context)
            {
                SourceDirectory = "Source/AppModule"
            };

            var graph = new ActionGraphBuilder(context, new TestToolchain(), new Sha256DigestCalculator())
                .Build(target, new ModuleRules[] { module });

            var deployBundle = graph.Actions.Single(a => a.Description == "Deploy bundle");
            var finalizeRuntime = graph.Actions.Single(a => a.Description == "Finalize runtime");

            finalizeRuntime.Dependencies.Should().Contain(deployBundle);
            deployBundle.Dependents.Should().Contain(finalizeRuntime);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Build_PreservesManagedBuildStepAction()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"PlasmaBuildTests-{Guid.NewGuid():N}");
        var sourceDir = Path.Combine(tempDir, "Source", "AppModule");
        Directory.CreateDirectory(sourceDir);

        try
        {
            File.WriteAllText(Path.Combine(sourceDir, "App.cpp"), "int main() { return 0; }");

            var context = new BuildContext
            {
                Platform = TargetPlatform.Windows,
                Architecture = TargetArchitecture.X64,
                Configuration = BuildConfiguration.Development,
                ProjectRoot = tempDir,
                OutputDirectory = Path.Combine(tempDir, "Binaries"),
                IntermediateDirectory = Path.Combine(tempDir, "Intermediate")
            };

            var target = new AppTarget(context);
            target.ExtraModules.Add("AppModule");
            target.PostBuildSteps.Add(new BuildStep
            {
                Description = "Managed deploy",
                Command = "managed:deploy",
                ManagedAction = (_, _) => Task.FromResult(BuildStepResult.Succeeded())
            });

            var module = new AppModule(context)
            {
                SourceDirectory = "Source/AppModule"
            };

            var graph = new ActionGraphBuilder(context, new TestToolchain(), new Sha256DigestCalculator())
                .Build(target, new ModuleRules[] { module });

            var postBuild = graph.Actions.Single(a => a.Description == "Managed deploy");
            postBuild.ManagedAction.Should().NotBeNull();
            postBuild.CommandLine.Should().Be("managed:deploy");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Build_UsesUniqueObjectPathsForSameBasenameSources()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"PlasmaBuildTests-{Guid.NewGuid():N}");
        var firstSourceDir = Path.Combine(tempDir, "Source", "AppModule", "First");
        var secondSourceDir = Path.Combine(tempDir, "Source", "AppModule", "Second");
        Directory.CreateDirectory(firstSourceDir);
        Directory.CreateDirectory(secondSourceDir);

        try
        {
            File.WriteAllText(Path.Combine(firstSourceDir, "SharedName.cpp"), "void First() {}\n");
            File.WriteAllText(Path.Combine(secondSourceDir, "SharedName.cpp"), "void Second() {}\n");

            var context = new BuildContext
            {
                Platform = TargetPlatform.Windows,
                Architecture = TargetArchitecture.X64,
                Configuration = BuildConfiguration.Development,
                ProjectRoot = tempDir,
                OutputDirectory = Path.Combine(tempDir, "Binaries"),
                IntermediateDirectory = Path.Combine(tempDir, "Intermediate")
            };

            var target = new AppTarget(context);
            target.ExtraModules.Add("AppModule");

            var module = new AppModule(context)
            {
                SourceDirectory = "Source/AppModule"
            };

            var graph = new ActionGraphBuilder(context, new TestToolchain(), new Sha256DigestCalculator())
                .Build(target, new ModuleRules[] { module });

            var objectOutputs = graph.Actions
                .Where(action => action.Type == ActionType.Compile)
                .SelectMany(action => action.Outputs)
                .Select(output => output.Path)
                .ToList();

            objectOutputs.Should().HaveCount(2);
            objectOutputs.Should().OnlyHaveUniqueItems();
            objectOutputs.Should().Contain(path => path.EndsWith(Path.Combine("First", "SharedName.cpp.obj")));
            objectOutputs.Should().Contain(path => path.EndsWith(Path.Combine("Second", "SharedName.cpp.obj")));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Build_StaticLibraryTarget_UsesArchiver()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"PlasmaBuildTests-{Guid.NewGuid():N}");
        var sourceDir = Path.Combine(tempDir, "Source", "AppModule");
        Directory.CreateDirectory(sourceDir);

        try
        {
            File.WriteAllText(Path.Combine(sourceDir, "Library.cpp"), "void Library() {}\n");
            var context = CreateWindowsContext(tempDir);
            var target = new AppTarget(context) { Type = TargetType.StaticLibrary };
            var module = new AppModule(context) { SourceDirectory = "Source/AppModule" };

            var graph = new ActionGraphBuilder(context, new TestToolchain(), new Sha256DigestCalculator())
                .Build(target, new ModuleRules[] { module });

            var archive = graph.Actions.Single(action => action.Type == ActionType.Archive);
            archive.CommandLine.Should().StartWith("\"lib.exe\" @");
            archive.Outputs.Single().Path.Should().EndWith("App.lib");

            var responseFile = archive.Inputs.Single(input => input.Path.EndsWith(".archive.rsp")).Path;
            var arguments = File.ReadAllLines(responseFile);
            arguments.Should().Contain("/nologo");
            arguments.Should().Contain(argument => argument.StartsWith("/OUT:") && argument.Contains("App.lib"));
            arguments.Should().Contain(argument => argument.Contains("Library.cpp.obj"));
            arguments.Should().NotContain("/DEBUG");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Build_CompilesPlatformFolderSourcesOnlyForMatchingPlatformOrGroup()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"PlasmaBuildTests-{Guid.NewGuid():N}");
        var sourceDir = Path.Combine(tempDir, "Source", "AppModule");
        Directory.CreateDirectory(Path.Combine(sourceDir, "Platforms", "Windows"));
        Directory.CreateDirectory(Path.Combine(sourceDir, "Platforms", "Microsoft"));
        Directory.CreateDirectory(Path.Combine(sourceDir, "Platforms", "Linux"));
        Directory.CreateDirectory(Path.Combine(sourceDir, "Platforms", "UninstalledConsole"));

        try
        {
            File.WriteAllText(Path.Combine(sourceDir, "Common.cpp"), "void Common() {}\n");
            File.WriteAllText(Path.Combine(sourceDir, "Platforms", "Windows", "WindowsFile.cpp"), "\n");
            File.WriteAllText(Path.Combine(sourceDir, "Platforms", "Microsoft", "MicrosoftFile.cpp"), "\n");
            File.WriteAllText(Path.Combine(sourceDir, "Platforms", "Linux", "LinuxFile.cpp"), "\n");
            File.WriteAllText(Path.Combine(sourceDir, "Platforms", "UninstalledConsole", "ConsoleFile.cpp"), "\n");

            var context = CreateWindowsContext(tempDir);
            var target = new AppTarget(context);
            var module = new AppModule(context) { SourceDirectory = "Source/AppModule" };

            var graph = new ActionGraphBuilder(context, new TestToolchain(), new Sha256DigestCalculator())
                .Build(target, new ModuleRules[] { module });

            var compiledSources = graph.Actions
                .Where(action => action.Type == ActionType.Compile)
                .Select(action => Path.GetFileName(action.Inputs[0].Path))
                .ToList();

            compiledSources.Should().BeEquivalentTo("Common.cpp", "WindowsFile.cpp", "MicrosoftFile.cpp");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Build_GnuQuotingToolchain_EscapesBackslashesInResponseFiles()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"PlasmaBuildTests-{Guid.NewGuid():N}");
        var sourceDir = Path.Combine(tempDir, "Source", "AppModule");
        Directory.CreateDirectory(sourceDir);

        try
        {
            File.WriteAllText(Path.Combine(sourceDir, "Main.cpp"), "int main() { return 0; }\n");
            var context = CreateWindowsContext(tempDir);
            var toolchain = new TestToolchain { Builder = new GnuQuotingClangBuilder() };

            var graph = new ActionGraphBuilder(context, toolchain, new Sha256DigestCalculator())
                .Build(new AppTarget(context), new ModuleRules[] { new AppModule(context) { SourceDirectory = "Source/AppModule" } });

            var compile = graph.Actions.Single(action => action.Type == ActionType.Compile);
            var responseFile = compile.Inputs.Single(input => input.Path.EndsWith(".compile.rsp")).Path;
            var sourceLine = File.ReadAllLines(responseFile).Single(line => line.EndsWith("Main.cpp\""));
            sourceLine.Should().Be($"\"{Path.Combine(sourceDir, "Main.cpp").Replace("\\", "\\\\")}\"");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Toolchain_DefaultImportLibraryName_UsesStaticLibraryExtension()
    {
        IToolchain toolchain = new TestToolchain();
        toolchain.GetImportLibraryFileName("Engine", TargetType.SharedLibrary).Should().Be("Engine.lib");
    }

    private sealed class GnuQuotingClangBuilder : PlasmaBuild.Core.Toolchains.ClangCommandBuilder
    {
        public override PlasmaBuild.Core.Toolchains.ResponseFileQuoting ResponseFileQuoting =>
            PlasmaBuild.Core.Toolchains.ResponseFileQuoting.Gnu;
    }

    private static BuildContext CreateWindowsContext(string projectRoot) => new()
    {
        Platform = TargetPlatform.Windows,
        Architecture = TargetArchitecture.X64,
        Configuration = BuildConfiguration.Development,
        ProjectRoot = projectRoot,
        OutputDirectory = Path.Combine(projectRoot, "Binaries"),
        IntermediateDirectory = Path.Combine(projectRoot, "Intermediate")
    };

    [Fact]
    public void Build_TracksOnlyCompilerReportedHeadersThroughCompactStateInput()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"PlasmaBuildTests-{Guid.NewGuid():N}");
        var appDir = Path.Combine(tempDir, "Source", "AppModule");
        var coreDir = Path.Combine(tempDir, "Source", "CoreModule");
        Directory.CreateDirectory(Path.Combine(appDir, "Private"));
        Directory.CreateDirectory(Path.Combine(coreDir, "Public"));

        try
        {
            var sourceFile = Path.Combine(appDir, "App.cpp");
            var privateHeader = Path.Combine(appDir, "Private", "AppInternal.hpp");
            var dependencyHeader = Path.Combine(coreDir, "Public", "Core.h");
            var unrelatedHeader = Path.Combine(coreDir, "Public", "Unused.h");
            File.WriteAllText(sourceFile, "int main() { return 0; }\n");
            File.WriteAllText(privateHeader, "void RunApp();\n");
            File.WriteAllText(dependencyHeader, "void RunCore();\n");
            File.WriteAllText(unrelatedHeader, "void RunUnused();\n");

            var context = new BuildContext
            {
                Platform = TargetPlatform.Windows,
                Architecture = TargetArchitecture.X64,
                Configuration = BuildConfiguration.Development,
                ProjectRoot = tempDir,
                OutputDirectory = Path.Combine(tempDir, "Binaries"),
                IntermediateDirectory = Path.Combine(tempDir, "Intermediate")
            };
            var target = new AppTarget(context);
            target.ExtraModules.Add("AppModule");
            var core = new CoreModule(context) { SourceDirectory = "Source/CoreModule" };
            var app = new AppModule(context) { SourceDirectory = "Source/AppModule" };
            app.PublicDependencies.Add("CoreModule");

            var bootstrapGraph = new ActionGraphBuilder(context, new TestToolchain(), new Sha256DigestCalculator())
                .Build(target, new ModuleRules[] { core, app });
            var bootstrapCompile = bootstrapGraph.Actions.Single(action =>
                action.Type == ActionType.Compile && action.ModuleName == "AppModule");
            WriteMsvcDependencyFile(
                $"{bootstrapCompile.Outputs.Single().Path}.deps.json",
                sourceFile,
                privateHeader,
                dependencyHeader);

            var initialGraph = new ActionGraphBuilder(context, new TestToolchain(), new Sha256DigestCalculator())
                .Build(target, new ModuleRules[] { core, app });
            var initialCompile = initialGraph.Actions.Single(action =>
                action.Type == ActionType.Compile && action.ModuleName == "AppModule");
            initialCompile.CommitIncrementalInputState();

            var graph = new ActionGraphBuilder(context, new TestToolchain(), new Sha256DigestCalculator())
                .Build(target, new ModuleRules[] { core, app });
            var compile = graph.Actions.Single(action =>
                action.Type == ActionType.Compile && action.ModuleName == "AppModule");

            var contentState = compile.Inputs.Single(input => input.Path.EndsWith(".inputs.state"));
            File.Exists(contentState.Path).Should().BeTrue();
            contentState.ForceOutOfDate.Should().BeFalse();

            var oldTimestamp = DateTime.UtcNow.AddMinutes(-10);
            foreach (var input in compile.Inputs)
            {
                File.SetLastWriteTimeUtc(input.Path, oldTimestamp);
            }

            foreach (var output in compile.Outputs)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(output.Path)!);
                File.WriteAllText(output.Path, "object");
                File.SetLastWriteTimeUtc(output.Path, DateTime.UtcNow.AddMinutes(-5));
            }

            graph.IsUpToDate(compile).Should().BeTrue();
            var unrelatedTimestamp = File.GetLastWriteTimeUtc(unrelatedHeader);
            File.WriteAllText(unrelatedHeader, "void RunDifferentUnused();\n");
            File.SetLastWriteTimeUtc(unrelatedHeader, unrelatedTimestamp);

            var unrelatedChangeGraph = new ActionGraphBuilder(
                    context,
                    new TestToolchain(),
                    new Sha256DigestCalculator())
                .Build(target, new ModuleRules[] { core, app });
            var unaffectedCompile = unrelatedChangeGraph.Actions.Single(action =>
                action.Type == ActionType.Compile && action.ModuleName == "AppModule");
            unaffectedCompile.Inputs.Single(input => input.Path.EndsWith(".inputs.state"))
                .ForceOutOfDate.Should().BeFalse();
            unrelatedChangeGraph.IsUpToDate(unaffectedCompile).Should().BeTrue();

            var preservedTimestamp = File.GetLastWriteTimeUtc(dependencyHeader);
            File.WriteAllText(dependencyHeader, "void RunMoreCore();\n");
            File.SetLastWriteTimeUtc(dependencyHeader, preservedTimestamp);

            var changedGraph = new ActionGraphBuilder(context, new TestToolchain(), new Sha256DigestCalculator())
                .Build(target, new ModuleRules[] { core, app });
            var changedCompile = changedGraph.Actions.Single(action =>
                action.Type == ActionType.Compile && action.ModuleName == "AppModule");
            changedCompile.Inputs.Single(input => input.Path.EndsWith(".inputs.state"))
                .ForceOutOfDate.Should().BeTrue();
            changedGraph.IsUpToDate(changedCompile).Should().BeFalse();
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Build_SourceContentChangeWithPreservedTimestamp_InvalidatesOnlyItsCompileAction()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"PlasmaBuildTests-{Guid.NewGuid():N}");
        var sourceDir = Path.Combine(tempDir, "Source", "AppModule", "Private");
        Directory.CreateDirectory(sourceDir);

        try
        {
            var firstSource = Path.Combine(sourceDir, "First.cpp");
            var secondSource = Path.Combine(sourceDir, "Second.cpp");
            File.WriteAllText(firstSource, "int First() { return 1; }\n");
            File.WriteAllText(secondSource, "int Second() { return 2; }\n");

            var context = new BuildContext
            {
                Platform = TargetPlatform.Windows,
                Architecture = TargetArchitecture.X64,
                Configuration = BuildConfiguration.Development,
                ProjectRoot = tempDir,
                OutputDirectory = Path.Combine(tempDir, "Binaries"),
                IntermediateDirectory = Path.Combine(tempDir, "Intermediate")
            };
            var target = new AppTarget(context);
            var app = new AppModule(context) { SourceDirectory = "Source/AppModule" };

            var bootstrapGraph = new ActionGraphBuilder(context, new TestToolchain(), new Sha256DigestCalculator())
                .Build(target, new ModuleRules[] { app });
            foreach (var action in bootstrapGraph.Actions.Where(action => action.Type == ActionType.Compile))
            {
                var source = action.Description == "Compile First.cpp" ? firstSource : secondSource;
                WriteMsvcDependencyFile($"{action.Outputs.Single().Path}.deps.json", source);
            }

            var initialGraph = new ActionGraphBuilder(context, new TestToolchain(), new Sha256DigestCalculator())
                .Build(target, new ModuleRules[] { app });
            foreach (var action in initialGraph.Actions.Where(action => action.Type == ActionType.Compile))
            {
                action.CommitIncrementalInputState();
            }

            var graph = new ActionGraphBuilder(context, new TestToolchain(), new Sha256DigestCalculator())
                .Build(target, new ModuleRules[] { app });
            var compileActions = graph.Actions.Where(action => action.Type == ActionType.Compile).ToList();
            var oldTimestamp = DateTime.UtcNow.AddMinutes(-10);

            foreach (var action in compileActions)
            {
                foreach (var input in action.Inputs)
                {
                    File.SetLastWriteTimeUtc(input.Path, oldTimestamp);
                }

                foreach (var output in action.Outputs)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(output.Path)!);
                    File.WriteAllText(output.Path, "object");
                    File.SetLastWriteTimeUtc(output.Path, DateTime.UtcNow.AddMinutes(-5));
                }

                graph.IsUpToDate(action).Should().BeTrue();
            }

            File.WriteAllText(firstSource, "int First() { return 9; }\n");
            File.SetLastWriteTimeUtc(firstSource, oldTimestamp);

            var changedGraph = new ActionGraphBuilder(context, new TestToolchain(), new Sha256DigestCalculator())
                .Build(target, new ModuleRules[] { app });
            var changedActions = changedGraph.Actions.Where(action => action.Type == ActionType.Compile).ToList();
            var firstCompile = changedActions.Single(action => action.Description == "Compile First.cpp");
            var secondCompile = changedActions.Single(action => action.Description == "Compile Second.cpp");

            changedGraph.IsUpToDate(firstCompile).Should().BeFalse();
            changedGraph.IsUpToDate(secondCompile).Should().BeTrue();
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void WriteResponseFileIfChanged_DoesNotTouchUnchangedFile()
    {
        // Arrange
        var tempDir = Path.Combine(Path.GetTempPath(), $"PlasmaBuildTests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var responseFile = Path.Combine(tempDir, "Compile.rsp");
            var arguments = new[] { "/nologo", "/c", "Source.cpp" };

            ActionGraphBuilder.WriteResponseFileIfChanged(responseFile, arguments);
            var originalTimestamp = DateTime.UtcNow.AddMinutes(-5);
            File.SetLastWriteTimeUtc(responseFile, originalTimestamp);

            // Act
            var changed = ActionGraphBuilder.WriteResponseFileIfChanged(responseFile, arguments);

            // Assert
            changed.Should().BeFalse();
            File.GetLastWriteTimeUtc(responseFile).Should().Be(originalTimestamp);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void WriteResponseFileIfChanged_UpdatesChangedFile()
    {
        // Arrange
        var tempDir = Path.Combine(Path.GetTempPath(), $"PlasmaBuildTests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var responseFile = Path.Combine(tempDir, "Compile.rsp");
            var originalTimestamp = DateTime.UtcNow.AddMinutes(-5);

            ActionGraphBuilder.WriteResponseFileIfChanged(responseFile, ["/nologo", "/c", "Source.cpp"]);
            File.SetLastWriteTimeUtc(responseFile, originalTimestamp);

            // Act
            var changed = ActionGraphBuilder.WriteResponseFileIfChanged(
                responseFile,
                ["/nologo", "/c", "Other.cpp"]);

            // Assert
            changed.Should().BeTrue();
            File.ReadAllText(responseFile).Should().Contain("Other.cpp");
            File.GetLastWriteTimeUtc(responseFile).Should().BeAfter(originalTimestamp);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static BuildAction CreateAction(
        string id, 
        ActionType type = ActionType.Compile,
        TimeSpan? estimatedDuration = null,
        IReadOnlyList<string>? inputs = null,
        IReadOnlyList<string>? outputs = null,
        Func<BuildStepContext, CancellationToken, Task<BuildStepResult>>? managedAction = null) => new()
    {
        Id = id,
        Type = type,
        Description = $"Test action {id}",
        CommandLine = "test.exe",
        WorkingDirectory = "/test",
        ManagedAction = managedAction,
        Inputs = inputs?.Select(path => new FileItem { Path = path }).ToList() ?? [],
        Outputs = outputs?.Select(path => new FileItem { Path = path }).ToList() ?? [],
        EstimatedDuration = estimatedDuration ?? TimeSpan.FromSeconds(5)
    };

    private static void WriteMsvcDependencyFile(string path, params string[] dependencies)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var source = dependencies[0];
        var includes = dependencies.Skip(1).ToArray();
        File.WriteAllText(
            path,
            System.Text.Json.JsonSerializer.Serialize(new
            {
                Version = "1.2",
                Data = new
                {
                    Source = source,
                    Includes = includes
                }
            }));
    }

    private sealed class AppTarget : TargetRules
    {
        public AppTarget(BuildContext context) : base(context) { }
    }

    private sealed class AppModule : ModuleRules
    {
        public AppModule(BuildContext context) : base(context) { }
    }

    private sealed class CoreModule : ModuleRules
    {
        public CoreModule(BuildContext context) : base(context) { }
    }

    private sealed class TestToolchain : IToolchain
    {
        public TargetPlatform Platform => TargetPlatform.Windows;
        public TargetArchitecture Architecture => TargetArchitecture.X64;
        public string Name => "Test Toolchain";
        public string Version => "1.0";
        public string CompilerPath => "cl.exe";
        public string LinkerPath => "link.exe";
        public string ArchiverPath => "lib.exe";
        public string? SysrootPath => null;
        public string ObjectFileExtension => ".obj";
        public string StaticLibraryExtension => ".lib";
        public string SharedLibraryExtension => ".dll";
        public string ExecutableExtension => ".exe";
        public IReadOnlyDictionary<string, string> Environment => new Dictionary<string, string>();
        public IToolCommandBuilder? Builder { get; init; }
        public IToolCommandBuilder CommandBuilder => Builder ?? new PlasmaBuild.Core.Toolchains.MsvcCommandBuilder();
    }
}
