// PlasmaBuild Build System
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using System.CommandLine;
using System.Net;
using System.Text.Json;
using Spectre.Console;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PlasmaBuild.Core.Implementations;
using PlasmaBuild.Distributed.CAS;
using PlasmaBuild.Distributed.Server;
using PlasmaBuild.Distributed.Protos;
using PlasmaBuildNet.Dashboard.Services;
using Cmd = System.CommandLine.Command;

namespace PlasmaBuild.CLI.Commands;

public static class CoordinatorCommand
{
    public static Cmd Create()
    {
        var command = new Cmd("coordinator", "Manage the experimental build coordinator");

        command.AddCommand(CreateStartCommand());
        command.AddCommand(CreateStatusCommand());
        command.AddCommand(CreateStopCommand());

        return command;
    }

    private static Cmd CreateStartCommand()
    {
        var command = new Cmd("start", "Start the coordinator with an embedded local build agent");

        var portOption = new Option<int>(
            "--port",
            () => 5051,
            "gRPC port to listen on");

        var dashboardOption = new Option<bool>(
            "--dashboard",
            () => false,
            "Start the experimental PlasmaBuildNet web dashboard");

        var dashboardPortOption = new Option<int>(
            "--dashboard-port",
            () => 5172,
            "Port for the web dashboard");

        var redisOption = new Option<string?>(
            "--redis",
            "Reserved option. The value is displayed and storage remains local. Omit credentials.");

        var casPathOption = new Option<string?>(
            "--cas-path",
            "Path for content-addressable storage");

        command.AddOption(portOption);
        command.AddOption(dashboardOption);
        command.AddOption(dashboardPortOption);
        command.AddOption(redisOption);
        command.AddOption(casPathOption);

        command.SetHandler(async (context) =>
        {
            var port = context.ParseResult.GetValueForOption(portOption);
            var withDashboard = context.ParseResult.GetValueForOption(dashboardOption);
            var dashboardPort = context.ParseResult.GetValueForOption(dashboardPortOption);
            var redis = context.ParseResult.GetValueForOption(redisOption);
            var casPath = context.ParseResult.GetValueForOption(casPathOption);
            // The global --quiet option disables the live console display for graphical hosts.
            var quiet = CliOutput.Verbosity == OutputVerbosity.Quiet;

            var ct = context.GetCancellationToken();

            if (!quiet)
            {
                AnsiConsole.Write(new Rule("[cyan1]Plasma Build Coordinator[/]").RuleStyle("dim"));
                AnsiConsole.WriteLine();

                var table = new Table().Border(TableBorder.Rounded);
                table.AddColumn("Setting");
                table.AddColumn("Value");
                table.AddRow("gRPC Port", port.ToString());
                table.AddRow("Dashboard", withDashboard ? $"Enabled (port {dashboardPort})" : "Disabled");
                table.AddRow("Local Agent", $"Enabled ({Environment.MachineName})");
                table.AddRow("Redis", redis ?? "(local mode)");
                table.AddRow("CAS Path", casPath ?? "(temp)");

                AnsiConsole.Write(table);
                AnsiConsole.WriteLine();
            }

            try
            {
                if (!quiet)
                {
                    await AnsiConsole.Status()
                        .Spinner(Spinner.Known.Dots)
                        .StartAsync("Initializing services...", async ctx =>
                        {
                            await Task.Delay(300, ct);
                            ctx.Status("Starting gRPC server...");
                            await Task.Delay(200, ct);
                        });
                }

                // Start the coordinator host
                var host = CreateCoordinatorHost(port, withDashboard ? dashboardPort : null, redis, casPath);
                await host.StartAsync(ct);

                if (quiet)
                {
                    Console.WriteLine($"Local coordinator and agent ready on localhost:{port}");
                }
                else
                {
                    AnsiConsole.MarkupLine($"[green] gRPC coordinator started on port {port}[/]");
                    if (withDashboard)
                    {
                        AnsiConsole.MarkupLine($"[green] Dashboard available at http://localhost:{dashboardPort}[/]");
                    }
                    AnsiConsole.MarkupLine("[dim]Press Ctrl+C to stop[/]");
                    AnsiConsole.WriteLine();
                }

                if (quiet)
                {
                    try
                    {
                        await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested)
                    {
                    }
                }
                else
                {
                    var state = host.Services.GetRequiredService<CoordinatorState>();
                    var statusTable = new Table().Border(TableBorder.Rounded);
                    statusTable.AddColumn("Metric");
                    statusTable.AddColumn("Value");

                    await AnsiConsole.Live(statusTable)
                        .AutoClear(false)
                        .StartAsync(async ctx =>
                        {
                            while (!ct.IsCancellationRequested)
                            {
                                var stats = state.GetStats();

                                statusTable.Rows.Clear();
                                statusTable.AddRow("Connected Agents", stats.RegisteredAgents.ToString());
                                statusTable.AddRow("Active Agents", stats.ActiveAgents.ToString());
                                statusTable.AddRow("Queued Operations", stats.QueuedOperations.ToString());
                                statusTable.AddRow("Active Operations", stats.ExecutingOperations.ToString());
                                statusTable.AddRow("Completed", stats.CompletedOperations.ToString());
                                statusTable.AddRow("Failed", stats.FailedOperations.ToString());
                                statusTable.AddRow("Cache Hit Rate", $"{stats.CacheHitRate:P1}");

                                ctx.Refresh();

                                try
                                {
                                    await Task.Delay(2000, ct);
                                }
                                catch (OperationCanceledException)
                                {
                                    break;
                                }
                            }
                        });
                }

                if (!quiet) AnsiConsole.MarkupLine("\n[yellow]Shutting down coordinator...[/]");
                await host.StopAsync();
                context.ExitCode = 0;
            }
            catch (Exception ex)
            {
                AnsiConsole.MarkupLine($"[red]Error: {ex.Message.EscapeMarkup()}[/]");
                context.ExitCode = 1;
            }
        });

        return command;
    }

    private static IHost CreateCoordinatorHost(
        int grpcPort,
        int? dashboardPort,
        string? redisConnection,
        string? casPath)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            WebRootPath = Path.Combine(AppContext.BaseDirectory, "wwwroot")
        });

        // Configure Kestrel for gRPC and optionally HTTP
        builder.WebHost.ConfigureKestrel(options =>
        {
            // gRPC endpoint (HTTP/2)
            options.Listen(IPAddress.Loopback, grpcPort, listenOptions =>
            {
                listenOptions.Protocols = HttpProtocols.Http2;
            });

            // Dashboard endpoint (HTTP/1.1 and HTTP/2)
            if (dashboardPort.HasValue)
            {
                options.Listen(IPAddress.Loopback, dashboardPort.Value, listenOptions =>
                {
                    listenOptions.Protocols = HttpProtocols.Http1AndHttp2;
                });
            }
        });

        // Keep framework noise out of the normal CLI output while retaining errors
        // that make an embedded dashboard failure diagnosable.
        builder.Logging.ClearProviders();
        builder.Logging.AddConsole();
        builder.Logging.AddFilter("Microsoft", LogLevel.Warning);
        builder.Logging.AddFilter("Grpc", LogLevel.Warning);

        // Register persistent action metadata and the file-backed content store.
        var resolvedCasPath = Path.GetFullPath(casPath ??
            Path.Combine(Path.GetTempPath(), "PlasmaBuild", "coordinator-cas"));
        Directory.CreateDirectory(resolvedCasPath);
        builder.Services.AddSingleton(new LocalContentAddressableStorage(
            Path.Combine(resolvedCasPath, "blobs"),
            new Sha256DigestCalculator()));
        builder.Services.AddSingleton(new CoordinatorState(
            Path.Combine(resolvedCasPath, "action-results")));
        builder.Services.AddHostedService<EmbeddedLocalAgent>();

        if (!string.IsNullOrWhiteSpace(redisConnection))
        {
            builder.Logging.AddFilter("PlasmaBuild.Distributed.Redis", LogLevel.Information);
        }

        // gRPC services
        builder.Services.AddGrpc(options =>
        {
            options.MaxReceiveMessageSize = 256 * 1024 * 1024;
            options.MaxSendMessageSize = 256 * 1024 * 1024;
        });

        // Dashboard services (if enabled)
        if (dashboardPort.HasValue)
        {
            builder.Services.AddRazorComponents()
                .AddInteractiveServerComponents();
            builder.Services.Configure<PlasmaBuildNetOptions>(options =>
            {
                options.CoordinatorHost = "127.0.0.1";
                options.CoordinatorPort = grpcPort;
            });
            builder.Services.AddSingleton<ICoordinatorClient, CoordinatorClient>();
            builder.Services.AddSingleton<IDashboardService, DashboardService>();
            builder.Services.AddHostedService<MetricsCollector>();
        }

        var app = builder.Build();

        // Map gRPC services
        app.MapGrpcService<PlasmaBuildCoordinatorService>();
        app.MapGrpcService<PlasmaBuildAgentService>();
        app.MapGrpcService<PlasmaBuildContentAddressableStorageService>();

        // Map dashboard (if enabled)
        if (dashboardPort.HasValue)
        {
            app.UseStaticFiles();
            app.UseAntiforgery();
            app.MapRazorComponents<PlasmaBuildNet.Dashboard.Components.App>()
                .AddInteractiveServerRenderMode();

            // Health and API endpoints
            app.MapGet("/api/health", () => Results.Ok(new { Status = "Healthy" }));
            app.MapGet("/api/stats", (CoordinatorState state) =>
            {
                var stats = state.GetStats();
                return Results.Ok(stats);
            });
            app.MapGet("/api/agents", (CoordinatorState state) =>
            {
                var agents = state.GetAgentInfoList();
                return Results.Ok(agents);
            });
        }

        return app;
    }

    private static Cmd CreateStatusCommand()
    {
        var command = new Cmd("status", "Show coordinator status");

        var addressOption = new Option<string>(
            "--address",
            () => "127.0.0.1:5051",
            "Coordinator address");
        var jsonOption = new Option<bool>("--json", "Emit JSON status for graphical tools");

        command.AddOption(addressOption);
        command.AddOption(jsonOption);

        command.SetHandler(async (context) =>
        {
            var address = context.ParseResult.GetValueForOption(addressOption) ?? "127.0.0.1:5051";
            var json = context.ParseResult.GetValueForOption(jsonOption);

            if (!json)
            {
                AnsiConsole.MarkupLine($"[blue]Checking coordinator at {address.EscapeMarkup()}...[/]");
            }

            try
            {
                var transportAddress = address.StartsWith("localhost:", StringComparison.OrdinalIgnoreCase)
                    ? "127.0.0.1:" + address[(address.IndexOf(':') + 1)..]
                    : address;
                using var channel = Grpc.Net.Client.GrpcChannel.ForAddress($"http://{transportAddress}");
                var client = new PlasmaBuildCoordinator.PlasmaBuildCoordinatorClient(channel);
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));

                var response = await client.GetStatusAsync(new GetStatusRequest(), cancellationToken: timeout.Token);

                if (json)
                {
                    var operations = await client.ListOperationsAsync(new ListOperationsRequest
                    {
                        IncludeCompleted = true,
                        Limit = 100
                    }, cancellationToken: timeout.Token);
                    Console.WriteLine(JsonSerializer.Serialize(new
                    {
                        online = true,
                        address,
                        response.Version,
                        startTime = response.StartTimestamp,
                        response.RegisteredAgents,
                        response.ActiveAgents,
                        response.QueuedOperations,
                        response.ExecutingOperations,
                        response.CompletedOperations,
                        response.FailedOperations,
                        response.CacheHits,
                        response.CacheMisses,
                        response.ActionCacheEntries,
                        response.CasBlobs,
                        response.CasSizeBytes,
                        agents = response.Agents.Select(agent => new
                        {
                            agent.AgentId,
                            state = agent.IsActive ? "Active" : "Offline",
                            os = agent.Platform?.Properties.GetValueOrDefault("os") ?? "Unknown",
                            architecture = agent.Platform?.Properties.GetValueOrDefault("arch") ?? "Unknown",
                            activeActions = agent.Status?.ActiveActions ?? 0,
                            queuedActions = agent.Status?.QueuedActions ?? 0,
                            cpuUsage = agent.Status?.CpuUsage ?? 0,
                            availableMemoryBytes = agent.Status?.AvailableMemoryBytes ?? 0,
                            cacheSizeBytes = agent.Status?.CacheSizeBytes ?? 0,
                            maxConcurrency = agent.Capabilities?.MaxConcurrentActions ?? 0,
                            agent.LastHeartbeat,
                            toolchains = agent.Capabilities?.SupportedToolchains.ToArray() ?? []
                        }),
                        operations = operations.Operations.Select(operation => new
                        {
                            operation.OperationName,
                            operation.InstanceName,
                            state = operation.State.ToString(),
                            operation.AssignedAgentId,
                            operation.QueuedTimestamp,
                            operation.StartedTimestamp,
                            operation.CompletedTimestamp,
                            operation.ExitCode,
                            operation.ErrorMessage
                        })
                    }, new JsonSerializerOptions
                    {
                        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
                    }));
                    context.ExitCode = 0;
                    return;
                }

                var table = new Table().Border(TableBorder.Rounded);
                table.AddColumn("Metric");
                table.AddColumn("Value");
                table.AddRow("Registered Agents", response.RegisteredAgents.ToString());
                table.AddRow("Active Agents", response.ActiveAgents.ToString());
                table.AddRow("Queued Operations", response.QueuedOperations.ToString());
                table.AddRow("Executing Operations", response.ExecutingOperations.ToString());
                table.AddRow("Completed", response.CompletedOperations.ToString());
                table.AddRow("Failed", response.FailedOperations.ToString());

                AnsiConsole.Write(table);
                context.ExitCode = 0;
            }
            catch (Exception ex)
            {
                if (json)
                {
                    Console.WriteLine(JsonSerializer.Serialize(new
                    {
                        online = false,
                        address,
                        error = ex.Message
                    }, new JsonSerializerOptions
                    {
                        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
                    }));
                }
                else
                {
                    AnsiConsole.MarkupLine($"[red]Could not connect to coordinator: {ex.Message.EscapeMarkup()}[/]");
                }
                context.ExitCode = 1;
            }
        });

        return command;
    }

    private static Cmd CreateStopCommand()
    {
        var command = new Cmd("stop", "Show how to stop the coordinator with Ctrl+C");

        command.SetHandler((context) =>
        {
            AnsiConsole.MarkupLine("[yellow]Stop must be done via Ctrl+C on the running coordinator[/]");
            context.ExitCode = 0;
        });

        return command;
    }
}
