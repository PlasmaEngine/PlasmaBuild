// Plasma Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

#include <PlasmaBuildUIModel/Format.h>
#include <PlasmaBuildUIModel/Json.h>
#include <PlasmaBuildUIModel/Text.h>
#include <UiTest/UiTest.h>

using namespace PlasmaBuild::Workbench;

PLUI_CREATE_SIMPLE_TEST_GROUP(Format);

PLUI_CREATE_SIMPLE_TEST(Format, Duration)
{
    PLUI_TEST_STRING(Format::Duration(0.0), "0 ms");
    PLUI_TEST_STRING(Format::Duration(850.0), "850 ms");
    PLUI_TEST_STRING(Format::Duration(12400.0), "12.4 s");
    PLUI_TEST_STRING(Format::Duration(125000.0), "2 min 5 s");
    PLUI_TEST_STRING(Format::Duration(3780000.0), "1 h 3 min");
    PLUI_TEST_STRING(Format::Duration(-5.0), "0 ms");
}

PLUI_CREATE_SIMPLE_TEST(Format, Bytes)
{
    PLUI_TEST_STRING(Format::Bytes(512), "512 B");
    PLUI_TEST_STRING(Format::Bytes(3482), "3.4 KB");
    PLUI_TEST_STRING(Format::Bytes(21ull * 1024 * 1024 * 1024), "21 GB");
}

PLUI_CREATE_SIMPLE_TEST(Format, CountAndAgo)
{
    PLUI_TEST_STRING(Format::Count(1, "action", "actions"), "1 action");
    PLUI_TEST_STRING(Format::Count(3, "action", "actions"), "3 actions");
    PLUI_TEST_STRING(Format::Ago(10.0, 1, 1), "just now");
    PLUI_TEST_STRING(Format::Ago(240.0, 1, 1), "4 minutes ago");
    PLUI_TEST_STRING(Format::Ago(3600.0, 1, 1), "1 hour ago");
    PLUI_TEST_STRING(Format::Ago(100000.0, 1, 1), "yesterday");
    PLUI_TEST_STRING(Format::Ago(900000.0, 12, 3), "12 Mar");
}

PLUI_CREATE_SIMPLE_TEST(Format, ParseUInt)
{
    std::uint32_t uiValue = 0;
    PLUI_TEST_BOOL(Text::ParseUInt("9000", uiValue) && uiValue == 9000);
    PLUI_TEST_BOOL(Text::ParseUInt(" 9000", uiValue) && uiValue == 9000);
    PLUI_TEST_BOOL(Text::ParseUInt("+42", uiValue) && uiValue == 42);
    PLUI_TEST_BOOL(!Text::ParseUInt("", uiValue));
    PLUI_TEST_BOOL(!Text::ParseUInt("-1", uiValue));
}

PLUI_CREATE_SIMPLE_TEST(Format, JsonObjectWithSurroundingText)
{
    plUiJsonValue root;
    PLUI_TEST_BOOL(Json::ParseObject("log line\n{\"a\":{\"b\":\"}\"},\"c\":[1]}\ndone {ok}\n", root));
    const plUiJsonValue* pA = Json::Object(root, "a");
    PLUI_TEST_BOOL(pA != nullptr);
    if (pA != nullptr)
        PLUI_TEST_STRING(Json::String(*pA, "b"), "}");
    PLUI_TEST_BOOL(!Json::ParseObject("{\"a\":1", root));
    PLUI_TEST_BOOL(!Json::ParseObject("no object", root));
}
