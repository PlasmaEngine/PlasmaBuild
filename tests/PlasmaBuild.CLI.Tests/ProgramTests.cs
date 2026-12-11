using System.Reflection;

namespace PlasmaBuild.CLI.Tests;

public class ProgramTests
{
    [Fact]
    public void GetActionableException_UnwrapsReflectionAndSingleAggregateWrappers()
    {
        var cause = new InvalidOperationException("The actual rule failure.");
        var exception = new TargetInvocationException(new AggregateException(cause));

        var result = Program.GetActionableException(exception);

        result.Should().BeSameAs(cause);
    }

    [Fact]
    public void GetActionableException_PreservesMultiErrorAggregate()
    {
        var exception = new AggregateException(
            new InvalidOperationException("First failure."),
            new InvalidOperationException("Second failure."));

        var result = Program.GetActionableException(exception);

        result.Should().BeSameAs(exception);
    }
}
