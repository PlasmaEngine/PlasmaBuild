# PlasmaBuildNet.Dashboard

Quickstart:

- Build and run the dashboard: `dotnet run --project src/PlasmaBuildNet.Dashboard`
- Configure dashboard to point at the coordinator via the `appsettings.json` `CoordinatorHost`/`CoordinatorPort` settings.
- Or start the coordinator with its dashboard: `plasmabuild coordinator start --dashboard --dashboard-port <port>`.

The coordinator and dashboard are described under [Distributed Builds](../../README.md#distributed-builds-plasmabuildnet)
in the top-level README. The documentation site lives in [`docs/`](../../docs/index.html); `scripts/build-docs-site.sh`
builds it with the rendered Markdown pages and the API documentation.
