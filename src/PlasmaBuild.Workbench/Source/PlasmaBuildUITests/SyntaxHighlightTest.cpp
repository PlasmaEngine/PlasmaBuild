// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#include <PlasmaBuildUIModel/SyntaxHighlight.h>
#include <UiBase/UiString.h>
#include <UiTest/UiTest.h>

using namespace PlasmaBuild::Workbench;

namespace
{
    // The line with each token wrapped as [kind:text], for readable comparisons.
    plUiString Marked(SourceLanguage language, plUiStringView sLine, HighlightState& ref_state)
    {
        plUiArray<SourceToken> tokens;
        HighlightLine(language, sLine, ref_state, tokens);

        const char* kNames[] = {"kw", "type", "str", "num", "com", "pre"};
        plUiString out;
        std::uint32_t uiAt = 0;
        for (const SourceToken& token : tokens)
        {
            out += plUiStringView(sLine.data() + uiAt, sLine.data() + token.m_uiStart);
            out += plUiString8::Concat("[", kNames[static_cast<int>(token.m_Kind)], ":", plUiStringView(sLine.data() + token.m_uiStart, token.m_uiLength), "]");
            uiAt = token.m_uiStart + token.m_uiLength;
        }
        out += plUiStringView(sLine.data() + uiAt, (sLine.data() + sLine.size()));
        return out;
    }

    plUiString Marked(SourceLanguage language, plUiStringView sLine)
    {
        HighlightState state;
        return Marked(language, sLine, state);
    }
}

PLUI_CREATE_SIMPLE_TEST_GROUP(SyntaxHighlight);

PLUI_CREATE_SIMPLE_TEST(SyntaxHighlight, LanguageFromExtension)
{
    PLUI_TEST_BOOL(LanguageForFile("Source/Core/Core.cpp") == SourceLanguage::Cpp);
    PLUI_TEST_BOOL(LanguageForFile("Shaders/Lit.HLSL") == SourceLanguage::Cpp);
    PLUI_TEST_BOOL(LanguageForFile("Core.module.cs") == SourceLanguage::CSharp);
    PLUI_TEST_BOOL(LanguageForFile("plasmabuild.json") == SourceLanguage::Json);
    PLUI_TEST_BOOL(LanguageForFile("README.md") == SourceLanguage::PlainText);
    PLUI_TEST_BOOL(LanguageForFile("LICENSE") == SourceLanguage::PlainText);
}

PLUI_CREATE_SIMPLE_TEST(SyntaxHighlight, CSharpRules)
{
    PLUI_TEST_STRING(Marked(SourceLanguage::CSharp, "public class CoreTestTarget : TargetRules"),
        "[kw:public] [kw:class] [type:CoreTestTarget] : [type:TargetRules]");
    PLUI_TEST_STRING(Marked(SourceLanguage::CSharp, "    public CoreTestTarget(BuildContext context) : base(context)"),
        "    [kw:public] CoreTestTarget([type:BuildContext] context) : [kw:base](context)");
    PLUI_TEST_STRING(Marked(SourceLanguage::CSharp, "        Type = TargetType.Executable;"), "        Type = [type:TargetType].Executable;");
    PLUI_TEST_STRING(Marked(SourceLanguage::CSharp, "        UsePCHFiles = true; // fast"), "        UsePCHFiles = [kw:true]; [com:// fast]");
    PLUI_TEST_STRING(Marked(SourceLanguage::CSharp, "TargetDependencies.Add(\"Core\");"), "[type:TargetDependencies].Add([str:\"Core\"]);");
    PLUI_TEST_STRING(Marked(SourceLanguage::CSharp, "#if DEBUG"), "[pre:#if DEBUG]");
    PLUI_TEST_STRING(Marked(SourceLanguage::CSharp, "var s = $\"{a} \\\" b\" + 1.5e-3f;"), "[kw:var] s = [str:$\"{a} \\\" b\"] + [num:1.5e-3f];");
    PLUI_TEST_STRING(Marked(SourceLanguage::CSharp, "if (Count is 0)"), "[kw:if] (Count [kw:is] [num:0])");
}

PLUI_CREATE_SIMPLE_TEST(SyntaxHighlight, CppRules)
{
    PLUI_TEST_STRING(Marked(SourceLanguage::Cpp, "#include <Foundation/Types/Types.h>"), "[pre:#include] [str:<Foundation/Types/Types.h>]");
    PLUI_TEST_STRING(Marked(SourceLanguage::Cpp, "  #define PL_VALUE 0x1F"), "  [pre:#define] PL_VALUE [num:0x1F]");
    PLUI_TEST_STRING(Marked(SourceLanguage::Cpp, "const Widget* pWidget = nullptr;"), "[kw:const] [type:Widget]* pWidget = [kw:nullptr];");
    PLUI_TEST_STRING(Marked(SourceLanguage::Cpp, "Ui::Draw(a && B, 1'000);"), "[type:Ui]::Draw(a && B, [num:1'000]);");
    PLUI_TEST_STRING(Marked(SourceLanguage::Cpp, "char c = '\\''; auto s = u8\"x\";"), "[kw:char] c = [str:'\\'']; [kw:auto] s = [str:u8\"x\"];");
    PLUI_TEST_STRING(Marked(SourceLanguage::Cpp, "MACRO_NAME(Value);"), "MACRO_NAME(Value);");
}

PLUI_CREATE_SIMPLE_TEST(SyntaxHighlight, OpenAcrossLines)
{
    HighlightState state;
    PLUI_TEST_STRING(Marked(SourceLanguage::Cpp, "int a; /* starts", state), "[kw:int] a; [com:/* starts]");
    PLUI_TEST_BOOL(state.m_Open == HighlightState::Open::BlockComment);
    PLUI_TEST_STRING(Marked(SourceLanguage::Cpp, "still */ return 1;", state), "[com:still */] [kw:return] [num:1];");
    PLUI_TEST_BOOL(state.m_Open == HighlightState::Open::None);

    PLUI_TEST_STRING(Marked(SourceLanguage::Cpp, "auto s = R\"x(one )\" two", state), "[kw:auto] s = [str:R\"x(one )\" two]");
    PLUI_TEST_STRING(Marked(SourceLanguage::Cpp, "three)x\"; int b;", state), "[str:three)x\"]; [kw:int] b;");

    PLUI_TEST_STRING(Marked(SourceLanguage::CSharp, "var p = @\"C:\\a \"\"q\"\"", state), "[kw:var] p = [str:@\"C:\\a \"\"q\"\"]");
    PLUI_TEST_STRING(Marked(SourceLanguage::CSharp, "end\"; return;", state), "[str:end\"]; [kw:return];");

    PLUI_TEST_STRING(Marked(SourceLanguage::CSharp, "var j = \"\"\"", state), "[kw:var] j = [str:\"\"\"]");
    PLUI_TEST_STRING(Marked(SourceLanguage::CSharp, "  { \"a\": 1 }", state), "[str:  { \"a\": 1 }]");
    PLUI_TEST_STRING(Marked(SourceLanguage::CSharp, "  \"\"\";", state), "[str:  \"\"\"];");
}

PLUI_CREATE_SIMPLE_TEST(SyntaxHighlight, JsonAndAnsi)
{
    PLUI_TEST_STRING(Marked(SourceLanguage::Json, "{ \"name\": \"Core\", \"on\": true, \"n\": -2 }"),
        "{ [str:\"name\"]: [str:\"Core\"], [str:\"on\"]: [kw:true], [str:\"n\"]: -[num:2] }");

    PLUI_TEST_STRING(HighlightToAnsi(SourceLanguage::Cpp, "int a;\n// b"), "\x1b[34mint\x1b[0m a;\n\x1b[2m// b\x1b[0m");
    PLUI_TEST_STRING(HighlightToAnsi(SourceLanguage::PlainText, "plain \x1b[31mtext"), "plain [31mtext");
    PLUI_TEST_STRING(HighlightToAnsi(SourceLanguage::CSharp, "a\x1b;"), "a;");
}
