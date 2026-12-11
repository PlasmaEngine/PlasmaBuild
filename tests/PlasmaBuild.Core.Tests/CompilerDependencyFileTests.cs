using System.Security.Cryptography;
using PlasmaBuild.Core.Graph;
using PlasmaBuild.Core.Interfaces;

namespace PlasmaBuild.Core.Tests;

public sealed class CompilerDependencyFileTests
{
    [Fact]
    public void TryRead_MsvcJson_ParsesSourceAndIncludes()
    {
        var tempDirectory = CreateTempDirectory();
        try
        {
            var source = CreateFile(tempDirectory, "Source File.cpp");
            var header = CreateFile(tempDirectory, "Public Header.hpp");
            var dependencyFile = Path.Combine(tempDirectory, "Source.obj.deps.json");
            File.WriteAllText(
                dependencyFile,
                System.Text.Json.JsonSerializer.Serialize(new
                {
                    Version = "1.2",
                    Data = new { Source = source, Includes = new[] { header } }
                }));

            var success = CompilerDependencyFile.TryRead(
                dependencyFile,
                CompilerDependencyFormat.MsvcJson,
                tempDirectory,
                out var dependencies);

            success.Should().BeTrue();
            dependencies.Should().BeEquivalentTo(source, header);
        }
        finally
        {
            Directory.Delete(tempDirectory, recursive: true);
        }
    }

    [Fact]
    public void TryRead_MakeFile_ParsesEscapedSpacesAndContinuations()
    {
        var tempDirectory = CreateTempDirectory();
        try
        {
            var source = CreateFile(tempDirectory, "Source File.cpp");
            var header = CreateFile(tempDirectory, "Header File.hpp");
            var dependencyFile = Path.Combine(tempDirectory, "Source.o.d");
            File.WriteAllText(
                dependencyFile,
                $"Source.o: {EscapeMakePath(source)} \\\n {EscapeMakePath(header)}\n");

            var success = CompilerDependencyFile.TryRead(
                dependencyFile,
                CompilerDependencyFormat.Make,
                tempDirectory,
                out var dependencies);

            success.Should().BeTrue();
            dependencies.Should().BeEquivalentTo(source, header);
        }
        finally
        {
            Directory.Delete(tempDirectory, recursive: true);
        }
    }

    [Theory]
    [InlineData(CompilerDependencyFormat.MsvcJson)]
    [InlineData(CompilerDependencyFormat.Make)]
    public void Write_ProducesAFileTryReadReadsBack(CompilerDependencyFormat format)
    {
        var tempDirectory = CreateTempDirectory();
        try
        {
            var source = CreateFile(tempDirectory, "Source File.cpp");
            var header = CreateFile(tempDirectory, "Hash#Header.hpp");
            var dependencyFile = Path.Combine(tempDirectory, "Out", "Source.obj.d");

            CompilerDependencyFile.Write(dependencyFile, format, Path.Combine(tempDirectory, "Source.obj"), [source, header]);

            CompilerDependencyFile.TryRead(dependencyFile, format, tempDirectory, out var dependencies)
                .Should().BeTrue();
            dependencies.Should().Equal(source, header);
            Directory.GetFiles(Path.GetDirectoryName(dependencyFile)!).Should().ContainSingle();
        }
        finally
        {
            Directory.Delete(tempDirectory, recursive: true);
        }
    }

    [Fact]
    public void SideOutputs_DeclareDebugDatabasesAndImportLibrariesBesideTheOutput()
    {
        var compile = new CompileRequest
        {
            SourceFile = "Main.cpp",
            OutputFile = Path.Combine("Intermediate", "Main.obj"),
            Configuration = Configuration.BuildConfiguration.Debug,
            GenerateDebugInfo = true
        };
        var link = new LinkRequest
        {
            ObjectFiles = [],
            OutputFile = Path.Combine("Binaries", "Game.dll"),
            OutputType = Configuration.TargetType.SharedLibrary,
            Configuration = Configuration.BuildConfiguration.Debug
        };

        ActionSideOutputs.ForCompile(new Toolchains.MsvcCommandBuilder(), compile)
            .Should().Equal(Path.Combine("Intermediate", "Main.pdb"));
        ActionSideOutputs.ForCompile(new Toolchains.ClangCommandBuilder(), compile).Should().BeEmpty();
        ActionSideOutputs.ForLink(new Toolchains.ClangCommandBuilder(), link).Should().Equal(
            Path.Combine("Binaries", "Game.pdb"),
            Path.Combine("Binaries", "Game.lib"),
            Path.Combine("Binaries", "Game.exp"),
            Path.Combine("Binaries", "Game.ilk"));
    }

    [Fact]
    public void TryRead_MissingMalformedOrStaleFile_ReturnsFalse()
    {
        var tempDirectory = CreateTempDirectory();
        try
        {
            var dependencyFile = Path.Combine(tempDirectory, "Source.o.d");
            CompilerDependencyFile.TryRead(
                    dependencyFile,
                    CompilerDependencyFormat.Make,
                    tempDirectory,
                    out _)
                .Should().BeFalse();

            File.WriteAllText(dependencyFile, "not a dependency file");
            CompilerDependencyFile.TryRead(
                    dependencyFile,
                    CompilerDependencyFormat.Make,
                    tempDirectory,
                    out _)
                .Should().BeFalse();

            File.WriteAllText(dependencyFile, "Source.o: Missing.hpp\n");
            CompilerDependencyFile.TryRead(
                    dependencyFile,
                    CompilerDependencyFormat.Make,
                    tempDirectory,
                    out _)
                .Should().BeFalse();
        }
        finally
        {
            Directory.Delete(tempDirectory, recursive: true);
        }
    }

    [Fact]
    public void BuildInputSnapshot_ReusesDigestUntilInvalidated()
    {
        var tempDirectory = CreateTempDirectory();
        try
        {
            var first = CreateFile(tempDirectory, "First.hpp");
            var second = CreateFile(tempDirectory, "Second.hpp");
            var calculator = new CountingDigestCalculator();
            var snapshot = new BuildInputSnapshot(calculator, maxParallelism: 4);

            snapshot.GetDigests([first, second, first]);
            snapshot.GetDigests([first, second]);

            calculator.StreamDigestCount.Should().Be(2);

            snapshot.Invalidate([first]);
            snapshot.GetDigests([first, second]);

            calculator.StreamDigestCount.Should().Be(3);
        }
        finally
        {
            Directory.Delete(tempDirectory, recursive: true);
        }
    }

    [Fact]
    public void BuildInputSnapshot_CachesFileExistenceUntilInvalidated()
    {
        var tempDirectory = CreateTempDirectory();
        try
        {
            var header = CreateFile(tempDirectory, "Header.hpp");
            var snapshot = new BuildInputSnapshot(new CountingDigestCalculator(), maxParallelism: 2);

            snapshot.FileExists(header).Should().BeTrue();
            File.Delete(header);
            snapshot.FileExists(header).Should().BeTrue();

            snapshot.Invalidate([header]);
            snapshot.FileExists(header).Should().BeFalse();

            CreateFile(tempDirectory, "Header.hpp");
            snapshot.FileExists(header).Should().BeFalse();
            snapshot.Clear();
            snapshot.FileExists(header).Should().BeTrue();
        }
        finally
        {
            Directory.Delete(tempDirectory, recursive: true);
        }
    }

    [Fact]
    public void TryRead_UsesSuppliedExistenceCheckForReportedFiles()
    {
        var tempDirectory = CreateTempDirectory();
        try
        {
            var source = CreateFile(tempDirectory, "Source.cpp");
            var header = CreateFile(tempDirectory, "Header.hpp");
            var dependencyFile = Path.Combine(tempDirectory, "Source.d");
            File.WriteAllText(dependencyFile, $"Source.o: {EscapeMakePath(source)} {EscapeMakePath(header)}\n");
            var checkedPaths = new List<string>();

            CompilerDependencyFile.TryRead(
                    dependencyFile,
                    CompilerDependencyFormat.Make,
                    tempDirectory,
                    out var dependencies,
                    path =>
                    {
                        checkedPaths.Add(path);
                        return true;
                    })
                .Should().BeTrue();
            dependencies.Should().HaveCount(2);
            checkedPaths.Should().BeEquivalentTo([source, header]);

            CompilerDependencyFile.TryRead(
                    dependencyFile,
                    CompilerDependencyFormat.Make,
                    tempDirectory,
                    out _,
                    path => path != header)
                .Should().BeFalse();
        }
        finally
        {
            Directory.Delete(tempDirectory, recursive: true);
        }
    }

    private static string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), $"PlasmaBuildDependencyTests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private static string CreateFile(string directory, string name)
    {
        var path = Path.Combine(directory, name);
        File.WriteAllText(path, name);
        return path;
    }

    private static string EscapeMakePath(string path) => path.Replace(" ", "\\ ", StringComparison.Ordinal);

    private sealed class CountingDigestCalculator : IDigestCalculator
    {
        private int _streamDigestCount;

        public int StreamDigestCount => _streamDigestCount;
        public string AlgorithmName => "SHA256";

        public async Task<ContentDigest> ComputeFileDigestAsync(
            string filePath,
            CancellationToken ct = default)
        {
            await using var stream = File.OpenRead(filePath);
            return ComputeDigest(stream);
        }

        public ContentDigest ComputeDigest(ReadOnlySpan<byte> content)
        {
            var hash = SHA256.HashData(content);
            return new ContentDigest(Convert.ToHexString(hash), content.Length);
        }

        public ContentDigest ComputeDigest(Stream stream)
        {
            Interlocked.Increment(ref _streamDigestCount);
            using var sha = SHA256.Create();
            return new ContentDigest(Convert.ToHexString(sha.ComputeHash(stream)), stream.Length);
        }

        public ContentDigest ComputeDigest(string content) =>
            ComputeDigest(System.Text.Encoding.UTF8.GetBytes(content));
    }
}
