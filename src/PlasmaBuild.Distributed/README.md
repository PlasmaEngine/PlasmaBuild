# PlasmaBuildNet

The experimental coordinator accepts loopback connections and starts its own local agent. Start `plasmabuild coordinator start --dashboard` in a terminal. In another terminal, from a project with a Hello target, run

```shell
plasmabuild coordinator status --address 127.0.0.1:5051 --json
plasmabuild build Hello --distribute --coordinator 127.0.0.1:5051
```

Check that the status shows an active agent. Open http://127.0.0.1:5172/ to monitor it. Ctrl+C in the coordinator terminal stops the service. Standalone `agent start` exits with code 1. To share outputs between machines use `cache serve`.

See the [coordinator guide](../../docs/coordinator.md), [dashboard](../PlasmaBuildNet.Dashboard/README.md), [protocol](Protos/) and [server implementation](Server/).
