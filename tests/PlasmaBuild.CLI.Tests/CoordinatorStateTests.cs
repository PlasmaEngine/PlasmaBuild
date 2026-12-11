using PlasmaBuild.Distributed.Protos;
using PlasmaBuild.Distributed.Server;

namespace PlasmaBuild.CLI.Tests;

public class CoordinatorStateTests
{
    [Fact]
    public void DequeueOperation_OnlyAssignsWorkToMatchingAgentPlatform()
    {
        var state = new CoordinatorState();
        var windowsAgent = Register(state, "windows-agent", "Windows", "X64");
        var linuxAgent = Register(state, "linux-agent", "Linux", "X64");
        var action = new PlasmaBuild.Distributed.Protos.Action
        {
            Platform = new Platform { Properties = { { "os", "Linux" }, { "arch", "X64" } } }
        };
        state.QueueOperation("operation-1", "ExampleGame", action);

        state.DequeueOperation(windowsAgent).Should().BeNull();
        state.DequeueOperation(linuxAgent).Should().NotBeNull();
    }

    [Fact]
    public void CancelOperation_ProducesTerminalCancelledStatus()
    {
        var state = new CoordinatorState();
        state.QueueOperation("operation-1", "ExampleGame", new PlasmaBuild.Distributed.Protos.Action());

        state.CancelOperation("operation-1").Should().BeTrue();

        var status = state.GetOperationStatus("operation-1");
        status.Should().NotBeNull();
        status!.Done.Should().BeTrue();
        status.State.Should().Be(OperationState.Cancelled);
        status.ErrorMessage.Should().Be("Cancelled by user");
    }

    [Fact]
    public void GetOperations_SeparatesActiveWorkFromHistory()
    {
        var state = new CoordinatorState();
        state.QueueOperation("active", "ExampleGame", new PlasmaBuild.Distributed.Protos.Action());
        state.QueueOperation("cancelled", "ExampleGame", new PlasmaBuild.Distributed.Protos.Action());
        state.CancelOperation("cancelled");

        state.GetOperations(includeCompleted: false, limit: 100)
            .Should().ContainSingle(operation => operation.OperationName == "active");
        state.GetOperations(includeCompleted: true, limit: 100)
            .Should().HaveCount(2);
    }

    [Fact]
    public void DequeueOperation_PreservesExecutableCommandForLocalAgent()
    {
        var state = new CoordinatorState();
        var agent = Register(state, "local-agent", "Windows", "X64");
        var command = new Command
        {
            WorkingDirectory = "C:\\work",
            Arguments = { "cmd.exe", "/C", "echo coordinated" }
        };

        state.QueueOperation("operation-1", "ExampleGame", new PlasmaBuild.Distributed.Protos.Action(), command);

        var operation = state.DequeueOperation(agent);
        operation.Should().NotBeNull();
        operation!.Command.WorkingDirectory.Should().Be("C:\\work");
        operation.Command.Arguments.Should().Equal("cmd.exe", "/C", "echo coordinated");
    }

    [Theory]
    [InlineData("http://build.example.com:5051")]
    [InlineData("192.0.2.1:5051")]
    public void LoopbackCoordinatorClient_RejectsNonLocalAddresses(string address)
    {
        var create = () => new PlasmaBuild.Distributed.LoopbackCoordinatorClient(address);

        create.Should().Throw<ArgumentException>()
            .WithMessage("*loopback*");
    }

    [Fact]
    public void ActionCache_PersistsResultMetadataAcrossCoordinatorRestart()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"plasmabuild-state-{Guid.NewGuid():N}");
        try
        {
            var digest = new Digest { Hash = "0123456789abcdef", SizeBytes = 42 };
            var first = new CoordinatorState(directory);
            first.CacheResult(digest, new ActionResult
            {
                ExitCode = 0,
                OutputFiles =
                {
                    new OutputFile
                    {
                        Path = "cached.obj",
                        Digest = new Digest { Hash = "fedcba9876543210", SizeBytes = 12 }
                    }
                }
            });

            var restarted = new CoordinatorState(directory);

            restarted.ActionCacheEntries.Should().Be(1);
            restarted.PeekCachedResult(digest).Should().NotBeNull();
            restarted.PeekCachedResult(digest)!.OutputFiles.Should().ContainSingle();
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    private static string Register(CoordinatorState state, string id, string os, string architecture)
    {
        return state.RegisterAgent(new RegisterRequest
        {
            AgentId = id,
            Capabilities = new AgentCapabilities
            {
                Platform = new Platform { Properties = { { "os", os }, { "arch", architecture } } },
                MaxConcurrentActions = 4
            }
        });
    }
}
