using FluentAssertions;
using Xunit;

namespace PlasmaBuild.VisualStudio.Tests;

public sealed class LaunchWorkflowRulesTests
{
    [Fact]
    public void BuildOperation_RequestsBuildWithoutForcingRebuild()
    {
        var operation = LaunchWorkflowRules.BuildOperation;

        const uint build = 65_536;
        const uint forceUpdate = 4_194_304;
        (operation & build).Should().Be(build);
        (operation & forceUpdate).Should().Be(0);
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    public void IsSuccessfulUpdate_UsesVisualStudioCompletionFlags(
        bool succeeded,
        bool cancelled,
        bool expected)
    {
        LaunchWorkflowRules.IsSuccessfulUpdate(succeeded, cancelled).Should().Be(expected);
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public void CanBegin_RejectsConcurrentOrBusyBuilds(bool active, bool busy, bool expected)
    {
        LaunchWorkflowRules.CanBegin(active, busy).Should().Be(expected);
    }

    [Theory]
    [InlineData(false, false, (int)BuildCompletionGate.FailedOrCancelled)]
    [InlineData(false, true, (int)BuildCompletionGate.FailedOrCancelled)]
    [InlineData(true, false, (int)BuildCompletionGate.MissingOutput)]
    [InlineData(true, true, (int)BuildCompletionGate.Continue)]
    public void EvaluateBuild_StopsAtEveryFailureGate(
        bool succeeded,
        bool outputExists,
        int expected)
    {
        LaunchWorkflowRules.EvaluateBuild(succeeded, outputExists).Should().Be((BuildCompletionGate)expected);
    }

    [Fact]
    public void SelectLaunchFlags_UsesNativeDebuggingForF5()
    {
        LaunchWorkflowRules.SelectLaunchFlags(debug: true, noDebugFlag: 0x1234).Should().Be(0);
    }

    [Fact]
    public void SelectLaunchFlags_UsesNoDebugFlagForControlF5()
    {
        LaunchWorkflowRules.SelectLaunchFlags(debug: false, noDebugFlag: 0x1234).Should().Be(0x1234);
    }
}
