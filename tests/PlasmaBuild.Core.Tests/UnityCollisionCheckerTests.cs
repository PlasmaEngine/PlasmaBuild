// Plasma Build System - Unit Tests
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuild.Optimizations;

namespace PlasmaBuild.Core.Tests;

/// <summary>
/// The unity collision checker finds file-local names and macros that clash when one unity file compiles several
/// sources, with the location of both definitions.
/// </summary>
public sealed class UnityCollisionCheckerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"PlasmaUnityCollisionTests-{Guid.NewGuid():N}");

    [Fact]
    public void Check_StaticVariablesWithTheSameName_ReportsTheLaterDefinitionWithBothLocations()
    {
        var first = Write("First.cpp", "#include \"Shared.h\"\n\nstatic State* s_pState = nullptr;\n");
        var second = Write("Second.cpp", "// second\nnamespace\n{\n}\nstatic State* s_pState;\n");

        var diagnostic = Check(first, second).Should().ContainSingle().Subject;

        diagnostic.Code.Should().Be(GraphDiagnostic.UnityFileLocalCollision);
        diagnostic.File.Should().Be(second);
        diagnostic.Line.Should().Be(5);
        diagnostic.Message.Should().Contain("s_pState").And.Contain($"{first}(3)").And.Contain("Batch.cpp");
        diagnostic.ToString().Should().StartWith($"{second}(5): warning PB5101: ");
    }

    [Fact]
    public void Check_AnonymousNamespaceConstantsWithTheSameName_AreReported()
    {
        var first = Write("Sharpen.cpp", "namespace\n{\n  const char* const s_szOwner = \"sharpen\";\n} // namespace\n");
        var second = Write("Blur.cpp", "namespace\n{\n  const char* const s_szOwner = \"blur\";\n  constexpr int s_iMode = 5;\n}\n");

        Check(first, second).Should().ContainSingle()
            .Which.Message.Should().Contain("s_szOwner");
    }

    [Fact]
    public void Check_StaticMutexesInTheSameNamedNamespace_AreReported_ButNotInDifferentNamespaces()
    {
        var first = Write("A.cpp", "namespace app::io\n{\n  static Mutex s_Mutex;\n}\n");
        var second = Write("B.cpp", "namespace app { namespace io { static Mutex s_Mutex; } }\n");
        var other = Write("C.cpp", "namespace app::fx\n{\n  static Mutex s_Mutex;\n}\n");

        Check(first, second).Should().ContainSingle();
        Check(first, other).Should().BeEmpty();
    }

    [Fact]
    public void Check_StaticFunctions_ReportsSameSignaturesOnly_ExceptInC()
    {
        var first = Write("A.cpp", "static int Clamp(int value) { return value; }\nstatic float Lerp(float a) { return a; }\n");
        var same = Write("B.cpp", "static int Clamp(int x)\n{\n  return x;\n}\n");
        var overload = Write("C.cpp", "static float Lerp(double a) { return 0; }\n");
        var firstC = Write("A.c", "static int helper(int value) { return value; }\n");
        var secondC = Write("B.c", "static int helper(void) { return 0; }\n");

        Check(first, same).Should().ContainSingle().Which.Message.Should().Contain("Clamp");
        Check(first, overload).Should().BeEmpty();
        Check(firstC, secondC).Should().ContainSingle().Which.Message.Should().Contain("helper");
    }

    [Fact]
    public void Check_NamespaceScopeConstants_HaveInternalLinkage()
    {
        var first = Write("A.cpp", "constexpr float kEpsilon = 0.001f;\nconst int kCount = 3;\nconst char* g_name = \"a\";\n");
        var second = Write("B.cpp", "constexpr float kEpsilon = 0.01f;\nconst int kCount = 4;\nconst char* g_name = \"b\";\n");

        Check(first, second).Select(diagnostic => diagnostic.Message)
            .Should().HaveCount(2)
            .And.Contain(message => message.Contains("'kEpsilon'"))
            .And.Contain(message => message.Contains("'kCount'"));
    }

    [Fact]
    public void Check_NamesWithExternalLinkageOrInnerScopes_AreNotReported()
    {
        const string content = """
            #include "Thing.h"
            int g_counter = 0;
            extern int g_shared;
            void Update() { static int s_frame = 0; ++s_frame; }
            class Thing { static int s_instances; static void Reset(); };
            int Thing::s_instances = 0;
            static void Declared(int value);
            // static int s_commented;
            const char* text = "static int s_inString;";
            PL_STATICLINK_FILE(Core, Thing);
            static_assert(sizeof(int) == 4, "int");
            """;
        var first = Write("A.cpp", content);
        var second = Write("B.cpp", content.Replace("Update", "Tick", StringComparison.Ordinal));

        Check(first, second).Should().BeEmpty();
    }

    [Fact]
    public void Check_AnonymousNamespaceTypesAndBraceInitializedStatics_AreReported()
    {
        var first = Write("A.cpp", "namespace { struct Vertex { float x; }; }\nstatic Settings s_settings{1, 2};\nstatic struct { int a; } s_state;\n");
        var second = Write("B.cpp", "namespace { struct Vertex { int y; }; }\nstatic Settings s_settings{};\nstatic struct State { int b; } s_state = {};\n");

        Check(first, second).Select(diagnostic => diagnostic.Message)
            .Should().HaveCount(3)
            .And.Contain(message => message.Contains("'Vertex' (type)"))
            .And.Contain(message => message.Contains("'s_settings'"))
            .And.Contain(message => message.Contains("'s_state'"));
    }

    [Fact]
    public void Check_MacroLeftDefinedAndRedefinedDifferently_IsReported()
    {
        var first = Write("A.cpp", "#define CHECK(x) \\\n  Assert(x)\nvoid A() {}\n");
        var second = Write("B.cpp", "void B() {}\n#define CHECK(x) Verify(x)\n");

        var diagnostic = Check(first, second).Should().ContainSingle().Subject;

        diagnostic.Code.Should().Be(GraphDiagnostic.UnityMacroRedefinition);
        diagnostic.File.Should().Be(second);
        diagnostic.Line.Should().Be(2);
        diagnostic.Message.Should().Contain("CHECK").And.Contain($"{first}(1)");
    }

    [Theory]
    [InlineData("#define CHECK(x) Assert(x)\n", "#define CHECK(x)   Assert(x)\n")]
    [InlineData("#define CHECK(x) Assert(x)\n#undef CHECK\n", "#define CHECK(x) Verify(x)\n")]
    [InlineData("#define CHECK(x) Assert(x)\n", "#undef CHECK\n#define CHECK(x) Verify(x)\n")]
    [InlineData("#define PI 3.14\n", "#ifndef PI\n#define PI 3.14159\n#endif\n")]
    [InlineData("#define PI 3.14\n", "#if !defined(PI)\n#define PI 3.14159\n#endif\n")]
    public void Check_MacrosThatCannotClash_AreNotReported(string firstContent, string secondContent)
    {
        var first = Write("A.cpp", firstContent);
        var second = Write("B.cpp", secondContent);

        Check(first, second).Should().BeEmpty();
    }

    [Fact]
    public void Check_MacroDefinedByALaterFile_DoesNotAffectEarlierFiles()
    {
        var first = Write("A.cpp", "#define MODE 1\n");
        var second = Write("B.cpp", "#define MODE 2\n");

        Check(second, first).Should().ContainSingle().Which.File.Should().Be(first);
        Check(first).Should().BeEmpty();
    }

    [Fact]
    public void Scan_SkipsRawStringsAndBlockComments()
    {
        var symbols = SourceSymbolScanner.Scan(
            "/* static int s_a;\n */\nconst char* q = R\"x(static int s_b; )\" )x\";\nstatic int s_c;\n");

        symbols.Definitions.Should().ContainSingle().Which.Should().Be(new FileLocalDefinition("s_c", "s_c", "variable", 4));
    }

    private IReadOnlyList<GraphDiagnostic> Check(params string[] files) =>
        new UnityCollisionChecker().Check("Batch.cpp", files);

    private string Write(string name, string content)
    {
        var path = Path.Combine(_root, name);
        Directory.CreateDirectory(_root);
        File.WriteAllText(path, content);
        return path;
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }
}
