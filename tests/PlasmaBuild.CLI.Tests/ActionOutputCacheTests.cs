using PlasmaBuild.Core.Graph;
using PlasmaBuild.Core.Implementations;
using PlasmaBuild.Core.Interfaces;
using PlasmaBuild.Distributed.Cache;
using PlasmaBuild.Executors;
using PlasmaBuild.Executors.Caching;

namespace PlasmaBuild.CLI.Tests;

public sealed class ActionOutputCacheTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"PlasmaBuildCacheTests-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public async Task Lookup_OutputlessAction_IsNeverRestoredOrStored()
    {
        var checkout = CreateCheckout("first");
        var cache = CreateCache(checkout.Root);
        var compile = checkout.CreateCompile();
        var action = new BuildAction
        {
            Id = "hook", Type = ActionType.Compile, Description = "hook", CommandLine = compile.CommandLine,
            WorkingDirectory = checkout.Root, Inputs = compile.Inputs, Outputs = []
        };

        var lookup = await cache.LookupAsync(action);
        await cache.StoreAsync(lookup, Succeeded(action), DateTime.UtcNow.AddMinutes(-1));

        lookup.Result.Should().BeNull();
        (await LocalCache().Actions.GetStatisticsAsync()).TotalEntries.Should().Be(0);
    }

    [Fact]
    public async Task Lookup_AfterStore_RestoresOutputsSideOutputsAndDependencyFile()
    {
        var checkout = CreateCheckout("first");
        var cache = CreateCache(checkout.Root);
        await checkout.CompileAndStoreAsync(cache);
        var expectedObject = File.ReadAllText(checkout.Object);
        var restoreStarted = DateTime.UtcNow.AddSeconds(-1);
        checkout.DeleteOutputs();

        var lookup = await cache.LookupAsync(checkout.CreateCompile());

        lookup.Result.Should().NotBeNull();
        lookup.Result!.WasCached.Should().BeTrue();
        lookup.Result.WasRemote.Should().BeFalse();
        lookup.Result.StandardOutput.Should().Be($"compiled {Path.Combine(checkout.Root, "Source", "Main.cpp")}");
        File.ReadAllText(checkout.Object).Should().Be(expectedObject);
        File.GetLastWriteTimeUtc(checkout.Object).Should().BeOnOrAfter(restoreStarted,
            "a restored output must be newer than its inputs so the next build finds it up to date");
        File.ReadAllText(checkout.DebugDatabase).Should().Be("debug");
        checkout.ReadDependencies().Should().BeEquivalentTo([checkout.Source, checkout.Header]);
        cache.Session.LocalHits.Should().Be(1);
        cache.Session.Stores.Should().Be(1);
    }

    [Fact]
    public async Task Lookup_HeaderChanged_MissesUntilTheHeaderMatchesAgain()
    {
        var checkout = CreateCheckout("first");
        var cache = CreateCache(checkout.Root);
        await checkout.CompileAndStoreAsync(cache);
        checkout.DeleteOutputs();

        File.WriteAllText(checkout.Header, "#define VALUE 2");
        var changed = await cache.LookupAsync(checkout.CreateCompile());
        File.WriteAllText(checkout.Header, "#define VALUE 1");
        var reverted = await cache.LookupAsync(checkout.CreateCompile());

        changed.Result.Should().BeNull();
        reverted.Result.Should().NotBeNull();
    }

    [Fact]
    public async Task Lookup_DeclaredInputChanged_Misses()
    {
        var checkout = CreateCheckout("first");
        var cache = CreateCache(checkout.Root);
        await checkout.CompileAndStoreAsync(cache);

        File.WriteAllText(checkout.Source, "int main() { return 1; }");

        (await cache.LookupAsync(checkout.CreateCompile())).Result.Should().BeNull();
        cache.Session.Misses.Should().Be(2);
    }

    [Fact]
    public async Task Lookup_InAnotherCheckout_RestoresAgainstThatCheckout()
    {
        var first = CreateCheckout("first");
        var second = CreateCheckout("second");
        await first.CompileAndStoreAsync(CreateCache(first.Root));
        var cache = CreateCache(second.Root);

        var lookup = await cache.LookupAsync(second.CreateCompile());

        lookup.Result.Should().NotBeNull("keys are relative to the project root");
        lookup.Result!.StandardOutput.Should().Be($"compiled {Path.Combine(second.Root, "Source", "Main.cpp")}");
        File.Exists(second.Object).Should().BeTrue();
        second.ReadDependencies().Should().BeEquivalentTo([second.Source, second.Header]);
    }

    [Fact]
    public async Task Store_OutputNotWrittenByTheExecution_IsNotStored()
    {
        var checkout = CreateCheckout("first");
        var cache = CreateCache(checkout.Root);
        var action = checkout.CreateCompile();
        var lookup = await cache.LookupAsync(action);
        checkout.WriteOutputs();
        File.SetLastWriteTimeUtc(checkout.Object, DateTime.UtcNow.AddHours(-1));

        await cache.StoreAsync(lookup, Succeeded(action), DateTime.UtcNow);

        cache.Session.Stores.Should().Be(0);
        (await cache.LookupAsync(checkout.CreateCompile())).Result.Should().BeNull();
    }

    [Fact]
    public async Task Store_SideOutputLeftByAnEarlierBuild_IsNotRestored()
    {
        var checkout = CreateCheckout("first");
        var cache = CreateCache(checkout.Root);
        await checkout.CompileAndStoreAsync(cache, sideOutputAge: TimeSpan.FromHours(1));
        checkout.DeleteOutputs();

        (await cache.LookupAsync(checkout.CreateCompile())).Result.Should().NotBeNull();

        File.Exists(checkout.Object).Should().BeTrue();
        File.Exists(checkout.DebugDatabase).Should().BeFalse();
    }

    [Fact]
    public async Task Store_InputChangedWhileTheActionRan_IsNotStored()
    {
        var checkout = CreateCheckout("first");
        var cache = CreateCache(checkout.Root);
        var action = checkout.CreateCompile();
        var lookup = await cache.LookupAsync(action);
        var started = DateTime.UtcNow.AddSeconds(-5);
        checkout.WriteOutputs();
        File.SetLastWriteTimeUtc(checkout.Header, DateTime.UtcNow);

        await cache.StoreAsync(lookup, Succeeded(action), started);

        cache.Session.Stores.Should().Be(0);
    }

    [Fact]
    public async Task Flush_RecordsActivityInTheLocalCache()
    {
        var checkout = CreateCheckout("first");
        var cache = CreateCache(checkout.Root);
        await checkout.CompileAndStoreAsync(cache);
        checkout.DeleteOutputs();
        await cache.LookupAsync(checkout.CreateCompile());

        await cache.FlushAsync();
        await cache.FlushAsync();

        var activity = LocalCache().ReadActivity();
        activity.Should().BeEquivalentTo(new CacheActivity
        {
            LocalHits = 1, Misses = 1, Stores = 1,
            StoredBytes = activity.StoredBytes, RestoredBytes = activity.RestoredBytes
        });
        activity.StoredBytes.Should().BePositive();
        activity.RestoredBytes.Should().Be(activity.StoredBytes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ParallelExecutor_WithCache_RestoresDeletedOutputInsteadOfRunningTheTool(bool executable)
    {
        var root = Path.Combine(_directory, "process");
        Directory.CreateDirectory(root);
        var input = Path.Combine(root, "input.txt");
        var output = Path.Combine(root, "output.obj");
        File.WriteAllText(input, "content");
        File.SetLastWriteTimeUtc(input, DateTime.UtcNow.AddHours(-1));
        var options = new ExecutionOptions { Cache = CreateCache(root) };

        var results = new List<BuildResult>();
        for (var build = 0; build < 2; build++)
        {
            if (File.Exists(output))
                File.Delete(output);
            var graph = new ActionGraph();
            graph.AddAction(CopyAction(root, input, output, executable));
            results.Add(await new ParallelExecutor(1, options).ExecuteAsync(graph));
        }

        results.Should().OnlyContain(result => result.Success);
        results[0].CachedActions.Should().Be(0);
        results[1].CachedActions.Should().Be(1);
        results[1].ActionResults.Single().WasCached.Should().BeTrue();
        if (!OperatingSystem.IsWindows())
            File.GetUnixFileMode(output).HasFlag(UnixFileMode.UserExecute).Should().Be(executable);
        File.ReadAllText(output).Should().Be("content");
    }

    [Fact]
    public async Task ParallelExecutor_WithCache_StillRunsOutputlessHooksOnEveryBuild()
    {
        var root = Path.Combine(_directory, "hook");
        Directory.CreateDirectory(root);
        var log = Path.Combine(root, "hook.log");
        var options = new ExecutionOptions { Cache = CreateCache(root) };

        for (var build = 0; build < 2; build++)
        {
            var graph = new ActionGraph();
            graph.AddAction(new BuildAction
            {
                Id = "hook", Type = ActionType.Custom, Description = "hook",
                CommandLine = OperatingSystem.IsWindows() ? $"echo run>> \"{log}\"" : $"echo run >> \"{log}\"",
                WorkingDirectory = root
            });
            var result = await new ParallelExecutor(1, options).ExecuteAsync(graph);
            result.CachedActions.Should().Be(0);
        }

        File.ReadAllLines(log).Should().HaveCount(2);
    }

    internal static BuildAction CopyAction(string root, string input, string output, bool executable = false) => new()
    {
        Id = "copy",
        Type = ActionType.Compile,
        Description = "Compile input.txt",
        CommandLine = OperatingSystem.IsWindows()
            ? $"\"{Path.Combine(Environment.SystemDirectory, "cmd.exe")}\" /D /C type {Path.GetFileName(input)} > {Path.GetFileName(output)}"
            : $"\"/bin/cp\" {Path.GetFileName(input)} {Path.GetFileName(output)}",
        WorkingDirectory = root,
        Inputs = [new FileItem { Path = input }],
        Outputs = [new FileItem { Path = output, IsExecutable = executable }]
    };

    internal static ActionResult Succeeded(BuildAction action, string output = "") => new()
    {
        Action = action, Success = true, Duration = TimeSpan.FromSeconds(1), StandardOutput = output
    };

    private LocalBuildCache LocalCache() =>
        new(Path.Combine(_directory, "cache"), new Sha256DigestCalculator());

    private ActionOutputCache CreateCache(string root) =>
        new(new ActionOutputCacheOptions { ProjectRoot = root, Local = LocalCache() });

    private Checkout CreateCheckout(string name) => new(Path.Combine(_directory, name));

    /// <summary>
    /// A checkout with one source file including one header, compiled by a fake tool. The fake compilation writes
    /// the object, a debug database and a make-style dependency file, as a real compiler would.
    /// </summary>
    internal sealed class Checkout
    {
        public Checkout(string root)
        {
            Root = root;
            Directory.CreateDirectory(Path.Combine(root, "Source"));
            Directory.CreateDirectory(Path.Combine(root, "Tools"));
            Directory.CreateDirectory(Path.Combine(root, "Intermediate"));
            Write(Tool, "compiler v1");
            Write(Source, "#include \"Main.h\"\nint main() { return VALUE; }");
            Write(Header, "#define VALUE 1");
            Write(ResponseFile, $"\"{Source}\"\n/Fo\"{Object}\"\n/I\"{Path.Combine(root, "Source")}\"");
        }

        public string Root { get; }
        public string Tool => Path.Combine(Root, "Tools", "cc.exe");
        public string Source => Path.Combine(Root, "Source", "Main.cpp");
        public string Header => Path.Combine(Root, "Source", "Main.h");
        public string ResponseFile => Path.Combine(Root, "Intermediate", "Main.compile.rsp");
        public string Object => Path.Combine(Root, "Intermediate", "Main.obj");
        public string DebugDatabase => Path.Combine(Root, "Intermediate", "Main.pdb");
        public string DependencyFile => Path.Combine(Root, "Intermediate", "Main.obj.d");

        public BuildAction CreateCompile() => new()
        {
            Id = "compile",
            Type = ActionType.Compile,
            Description = "Compile Main.cpp",
            CommandLine = $"\"{Tool}\" @\"{ResponseFile}\"",
            WorkingDirectory = Root,
            Inputs =
            [
                new FileItem { Path = Source },
                new FileItem { Path = ResponseFile },
                new FileItem { Path = $"{Object}.inputs.state", IgnoreTimestamp = true, ForceOutOfDate = true }
            ],
            Outputs = [new FileItem { Path = Object }],
            SideOutputs = [DebugDatabase],
            DependencyFile = DependencyFile,
            DependencyFormat = CompilerDependencyFormat.Make
        };

        public async Task CompileAndStoreAsync(ActionOutputCache cache, TimeSpan? sideOutputAge = null)
        {
            var action = CreateCompile();
            var lookup = await cache.LookupAsync(action);
            lookup.Result.Should().BeNull();
            var started = DateTime.UtcNow;
            WriteOutputs();
            if (sideOutputAge != null)
                File.SetLastWriteTimeUtc(DebugDatabase, started - sideOutputAge.Value);
            await cache.StoreAsync(lookup, Succeeded(action, $"compiled {Source}"), started);
        }

        public void WriteOutputs()
        {
            File.WriteAllText(Object, File.ReadAllText(Source) + File.ReadAllText(Header));
            File.WriteAllText(DebugDatabase, "debug");
            File.WriteAllText(DependencyFile, $"{Object}: {Source} {Header}\n");
        }

        public void DeleteOutputs()
        {
            File.Delete(Object);
            File.Delete(DebugDatabase);
            File.Delete(DependencyFile);
        }

        public IReadOnlyList<string> ReadDependencies()
        {
            // Make syntax: "target: dependency dependency", with backslash-newline continuations.
            var content = File.ReadAllText(DependencyFile).Replace("\\\n", " ", StringComparison.Ordinal);
            return content[(content.IndexOf(": ", StringComparison.Ordinal) + 2)..]
                .Split([' ', '\n'], StringSplitOptions.RemoveEmptyEntries);
        }

        private static void Write(string path, string content)
        {
            File.WriteAllText(path, content);
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddHours(-1));
        }
    }
}
