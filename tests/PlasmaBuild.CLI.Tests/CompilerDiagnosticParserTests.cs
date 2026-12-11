using PlasmaBuild.CLI.Reporting;

namespace PlasmaBuild.CLI.Tests;

public class CompilerDiagnosticParserTests
{
    [Fact]
    public void TryParseLine_MsvcWarningWithColumn_ReadsEveryField()
    {
        CompilerDiagnosticParser.TryParseLine(
            @"C:\src\Game\Main.cpp(12,5): warning C4189: 'x': local variable is initialized but not referenced",
            out var diagnostic).Should().BeTrue();

        diagnostic.Severity.Should().Be(DiagnosticSeverity.Warning);
        diagnostic.File.Should().Be(@"C:\src\Game\Main.cpp");
        diagnostic.Line.Should().Be(12);
        diagnostic.Column.Should().Be(5);
        diagnostic.Code.Should().Be("C4189");
        diagnostic.Message.Should().Be("'x': local variable is initialized but not referenced");
        diagnostic.ToString().Should().Be(@"C:\src\Game\Main.cpp(12,5): warning C4189: 'x': local variable is initialized but not referenced");
    }

    [Fact]
    public void TryParseLine_MsvcErrorWithoutColumn_IsAnError()
    {
        CompilerDiagnosticParser.TryParseLine(@"C:\src\a.cpp(3): fatal error C1083: Cannot open include file: 'x.h'", out var diagnostic)
            .Should().BeTrue();

        diagnostic.Severity.Should().Be(DiagnosticSeverity.Error);
        diagnostic.Line.Should().Be(3);
        diagnostic.Column.Should().BeNull();
        diagnostic.Code.Should().Be("C1083");
    }

    [Theory]
    [InlineData("LINK : fatal error LNK1561: entry point must be defined", "LINK", "LNK1561", DiagnosticSeverity.Error)]
    [InlineData("Main.obj : error LNK2019: unresolved external symbol Foo", "Main.obj", "LNK2019", DiagnosticSeverity.Error)]
    [InlineData("cl : command line warning D9025: overriding '/W3' with '/W4'", "cl", "D9025", DiagnosticSeverity.Warning)]
    public void TryParseLine_MsvcWithoutLocation_RecordsTheOrigin(string line, string origin, string code, DiagnosticSeverity severity)
    {
        CompilerDiagnosticParser.TryParseLine(line, out var diagnostic).Should().BeTrue();

        diagnostic.File.Should().BeNull();
        diagnostic.Origin.Should().Be(origin);
        diagnostic.Code.Should().Be(code);
        diagnostic.Severity.Should().Be(severity);
    }

    [Fact]
    public void TryParseLine_ClangWarning_ReadsTheFlagAsCode()
    {
        CompilerDiagnosticParser.TryParseLine("/src/a.cpp:12:5: warning: unused variable 'x' [-Wunused-variable]", out var diagnostic)
            .Should().BeTrue();

        diagnostic.File.Should().Be("/src/a.cpp");
        diagnostic.Line.Should().Be(12);
        diagnostic.Column.Should().Be(5);
        diagnostic.Code.Should().Be("-Wunused-variable");
        diagnostic.Message.Should().Be("unused variable 'x'");
    }

    [Fact]
    public void TryParseLine_ClangErrorWithoutLocation_RecordsTheOrigin()
    {
        CompilerDiagnosticParser.TryParseLine("ld.lld: error: undefined symbol: Foo", out var diagnostic).Should().BeTrue();

        diagnostic.Origin.Should().Be("ld.lld");
        diagnostic.Severity.Should().Be(DiagnosticSeverity.Error);
        diagnostic.Message.Should().Be("undefined symbol: Foo");
    }

    [Theory]
    [InlineData("Main.cpp")]
    [InlineData("/src/a.cpp:3:1: note: declared here")]
    [InlineData("Compiling 3 files with no errors")]
    [InlineData("   Creating library Game.lib and object Game.exp")]
    public void TryParseLine_OtherOutput_IsNotADiagnostic(string line)
    {
        CompilerDiagnosticParser.TryParseLine(line, out _).Should().BeFalse();
    }

    [Fact]
    public void Parse_ReturnsDiagnosticsInOrder()
    {
        var output = "Main.cpp\r\nC:\\src\\Main.cpp(4): warning C4101: 'unused': unreferenced local variable\r\n" +
            "C:\\src\\Main.cpp(9): error C2065: 'y': undeclared identifier\r\n";

        CompilerDiagnosticParser.Parse(output).Select(diagnostic => diagnostic.Code).Should().Equal("C4101", "C2065");
    }

    [Fact]
    public void DeduplicationKey_SameWarningFromTwoTranslationUnits_IsEqual()
    {
        CompilerDiagnosticParser.TryParseLine(@"C:\src\Shared.h(4): warning C4101: 'unused': unreferenced local variable", out var first).Should().BeTrue();
        CompilerDiagnosticParser.TryParseLine(@"c:/src/shared.h(4): warning C4101: 'unused': unreferenced local variable", out var second).Should().BeTrue();
        CompilerDiagnosticParser.TryParseLine(@"C:\src\Shared.h(5): warning C4101: 'unused': unreferenced local variable", out var otherLine).Should().BeTrue();

        first.DeduplicationKey.Should().Be(second.DeduplicationKey);
        first.DeduplicationKey.Should().NotBe(otherLine.DeduplicationKey);
    }
}
