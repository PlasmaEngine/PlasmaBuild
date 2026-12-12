# Coordinator and dashboard

## Start the service

The experimental coordinator listens on loopback. Start `plasmabuild coordinator start --dashboard` in a terminal and leave it running. From the project directory in another terminal run the following.

```shell
plasmabuild coordinator status --address 127.0.0.1:5051 --json
plasmabuild build Hello --distribute --coordinator 127.0.0.1:5051
```

Check for an active embedded agent. The hybrid executor routes process actions through that agent on this computer. An up-to-date target may send no work. To try a separate port use `--port` on start, `--address` on status and `--coordinator` on build. Use `--cas-path` for the blob and action-result directories (default `PlasmaBuild/coordinator-cas` under system temp). Stop with Ctrl+C in the first terminal. Remote agents are unavailable. Leave `--redis` unset because the startup display echoes it and persistence uses local files.

## Monitor a build

Open http://127.0.0.1:5172/ or choose `--dashboard-port` at startup. Check Agents, Jobs, History and Cache for coordinator activity. The embedded host exposes `/api/health`, `/api/stats` and `/api/agents`. Health alone does not confirm an active agent. The Settings page's Save button does not persist changes. Use startup flags or configure the standalone dashboard's `PlasmaBuildNet` section in `appsettings.json` before launch.


To share outputs between computers, use the [shared cache](cache.md#share-outputs).
