# PlasmaBuildNet.Dashboard

Run `plasmabuild coordinator start --dashboard`, then open http://127.0.0.1:5172/ to check Agents, Jobs, History and Cache. To change ports, pass `--port` for gRPC and `--dashboard-port` for HTTP. See [Coordinator and dashboard](../../docs/operations.md#coordinator-and-dashboard) for a build to monitor.

## Standalone dashboard from source

Start `plasmabuild coordinator start` without the dashboard to avoid a port conflict. In [appsettings.json](appsettings.json), set `CoordinatorHost` and `CoordinatorPort` under `PlasmaBuildNet` to match the coordinator (defaults localhost and 5051). Set `MetricsPollingIntervalSeconds` there to change polling. The web Settings form does not save changes. The service requests up to 100 history entries independently of `MaxHistoryEntries`. The standalone host does not apply `EnableAuthentication`. Keep it on loopback.

From the repository root run `dotnet run --project src/PlasmaBuildNet.Dashboard`. Use the HTTPS address printed by the host. The development profile opens a browser and uses port 5173 for HTTPS. The standalone host exposes `/api/health`, `/api/stats`, `/api/agents` and `/api/jobs`. The embedded host exposes the first three.
