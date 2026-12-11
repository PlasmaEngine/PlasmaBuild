// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.Text.Json;

namespace PlasmaBuild.Core.Tests;

public class CompileCommandsGeneratorTests
{
    [Fact]
    public async Task GenerateAsync_ExpandsResponseFilesAndDeduplicatesEntries()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"PlasmaBuildCompileCommandsTests-{Guid.NewGuid():N}");
        var sourceDir = Path.Combine(tempDir, "src dir");
        var objectDir = Path.Combine(tempDir, "obj dir");
        Directory.CreateDirectory(sourceDir);
        Directory.CreateDirectory(objectDir);

        try
        {
            var sourceFile = Path.Combine(sourceDir, "Sample.cpp");
            var objectFile = Path.Combine(objectDir, "Sample.obj");
            var responseFile = Path.Combine(tempDir, "Sample.compile.rsp");
            var outputFile = Path.Combine(tempDir, "compile_commands.json");

            await File.WriteAllTextAsync(sourceFile, "int main() { return 0; }\n");
            await File.WriteAllLinesAsync(responseFile,
            [
                "/nologo",
                "/c",
                $"/Fo\"{objectFile}\"",
                $"\"{sourceFile}\"",
                "/DNAME=\\\"value\\\""
            ]);

            var action = new BuildAction
            {
                Id = "compile-sample",
                Type = ActionType.Compile,
                Description = "Compile Sample.cpp",
                CommandLine = $"\"C:\\Tools\\cl.exe\" @\"{responseFile}\"",
                WorkingDirectory = tempDir,
                Inputs = [new FileItem { Path = sourceFile }, new FileItem { Path = responseFile }],
                Outputs = [new FileItem { Path = objectFile }]
            };

            var count = await new CompileCommandsGenerator().GenerateAsync([action, action], outputFile);

            count.Should().Be(1);
            using var json = JsonDocument.Parse(await File.ReadAllTextAsync(outputFile));
            var entry = json.RootElement.EnumerateArray().Single();
            entry.GetProperty("directory").GetString().Should().Be(Path.GetFullPath(tempDir));
            entry.GetProperty("file").GetString().Should().Be(Path.GetFullPath(sourceFile));
            entry.GetProperty("output").GetString().Should().Be(Path.GetFullPath(objectFile));

            var arguments = entry.GetProperty("arguments")
                .EnumerateArray()
                .Select(value => value.GetString())
                .ToList();
            arguments.Should().ContainInOrder(
                "C:\\Tools\\cl.exe",
                "/nologo",
                "/c",
                $"/Fo{objectFile}",
                sourceFile,
                "/DNAME=\"value\"");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Theory]
    [InlineData("Bridge.m")]
    [InlineData("View.mm")]
    public void ReadCompileCommand_ObjectiveCSource_IsTheEntryFile(string fileName)
    {
        var directory = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "PlasmaBuildObjC"));
        var source = Path.Combine(directory, fileName);
        var action = new BuildAction
        {
            Id = "compile-objc",
            Type = ActionType.Compile,
            Description = $"Compile {fileName}",
            CommandLine = $"/usr/bin/clang++ -fobjc-arc -c \"{source}\" -o \"{source}.o\"",
            WorkingDirectory = directory,
            Inputs = [new FileItem { Path = Path.Combine(directory, "Prefix.h") }, new FileItem { Path = source }],
            Outputs = [new FileItem { Path = source + ".o" }]
        };

        var command = CompileCommandsGenerator.ReadCompileCommand(action);

        command.Should().NotBeNull();
        command!.Value.SourceFile.Should().Be(source);
        command.Value.Arguments.Should().ContainInOrder("/usr/bin/clang++", "-fobjc-arc", "-c", source);
    }

    [Fact]
    public void ReadCompileCommand_ActionWithoutASource_HasNoEntry()
    {
        var directory = Path.GetFullPath(Path.GetTempPath());
        var header = Path.Combine(directory, "Pch.h");
        var precompiledHeader = new BuildAction
        {
            Id = "pch",
            Type = ActionType.GeneratePCH,
            Description = "Generate Pch.h.pch",
            CommandLine = $"/usr/bin/clang++ -x objective-c++-header \"{header}\" -o \"{header}.pch\"",
            WorkingDirectory = directory,
            Inputs = [new FileItem { Path = header }],
            Outputs = [new FileItem { Path = header + ".pch" }]
        };
        var headerOnlyCompile = new BuildAction
        {
            Id = "compile-header",
            Type = ActionType.Compile,
            Description = "Compile Pch.h",
            CommandLine = precompiledHeader.CommandLine,
            WorkingDirectory = directory,
            Inputs = precompiledHeader.Inputs,
            Outputs = precompiledHeader.Outputs
        };

        CompileCommandsGenerator.ReadCompileCommand(precompiledHeader).Should().BeNull();
        CompileCommandsGenerator.ReadCompileCommand(headerOnlyCompile).Should().BeNull();
    }

    [Fact]
    public void SplitArguments_PreservesQuotedPaths()
    {
        var arguments = CompileCommandsGenerator.SplitArguments(
            "clang++ -c \"Source Folder/App.cpp\" -o \"Object Folder/App.o\"");

        arguments.Should().Equal(
            "clang++",
            "-c",
            "Source Folder/App.cpp",
            "-o",
            "Object Folder/App.o");
    }

    [Fact]
    public void SplitArguments_HandlesWindowsBackslashesAndEscapedQuotes()
    {
        var arguments = CompileCommandsGenerator.SplitArguments(
            "tool \"C:\\SDK\\\\\" /DNAME=\\\"quoted\\\"");

        arguments.Should().Equal(
            "tool",
            "C:\\SDK\\",
            "/DNAME=\"quoted\"");
    }

    [Fact]
    public async Task GenerateAsync_DoesNotRewriteUnchangedDatabase()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"PlasmaBuildCompileCommandsTests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var sourceFile = Path.Combine(tempDir, "Sample.cpp");
            var outputFile = Path.Combine(tempDir, "compile_commands.json");
            await File.WriteAllTextAsync(sourceFile, "void Sample() {}\n");
            var action = new BuildAction
            {
                Id = "compile-sample",
                Type = ActionType.Compile,
                Description = "Compile Sample.cpp",
                CommandLine = $"clang++ -c \"{sourceFile}\"",
                WorkingDirectory = tempDir,
                Inputs = [new FileItem { Path = sourceFile }],
                Outputs = [new FileItem { Path = Path.Combine(tempDir, "Sample.o") }]
            };

            await new CompileCommandsGenerator().GenerateAsync([action], outputFile);
            var originalTimestamp = DateTime.UtcNow.AddMinutes(-5);
            File.SetLastWriteTimeUtc(outputFile, originalTimestamp);

            await new CompileCommandsGenerator().GenerateAsync([action], outputFile);

            File.GetLastWriteTimeUtc(outputFile).Should().Be(originalTimestamp);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }
}
