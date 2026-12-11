// PlasmaBuildNet Dashboard
// Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.

using PlasmaBuildNet.Dashboard.Components;
using PlasmaBuildNet.Dashboard.Services;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

// PlasmaBuildNet services
builder.Services.Configure<PlasmaBuildNetOptions>(
    builder.Configuration.GetSection("PlasmaBuildNet"));
builder.Services.AddSingleton<ICoordinatorClient, CoordinatorClient>();
builder.Services.AddSingleton<IDashboardService, DashboardService>();
builder.Services.AddHostedService<MetricsCollector>();

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseAntiforgery();

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

// API endpoints for external tools
app.MapGet("/api/health", () => Results.Ok(new { Status = "Healthy" }));
app.MapGet("/api/stats", (IDashboardService svc) => Results.Ok(svc.GetCurrentStats()));
app.MapGet("/api/agents", (IDashboardService svc) => Results.Ok(svc.GetAgents()));
app.MapGet("/api/jobs", (IDashboardService svc) => Results.Ok(svc.GetActiveJobs()));

app.Run();
