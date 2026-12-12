# Local and shared cache

The CLI uses a parallel local executor by default. Independent targets share the job limit. A second unchanged build should skip compilation and linking. After cleaning, restored outputs count as cache hits. Compare `plasmabuild explain Hello --all` and `plasmabuild build Hello --dry-run` before forcing a rebuild.

## Locate the cache

`plasmabuild cache stats` shows the local directory. Defaults are `%LOCALAPPDATA%\PlasmaBuild\Cache`, `~/Library/Caches/PlasmaBuild` on macOS and `$XDG_CACHE_HOME/plasmabuild` (normally `~/.cache/plasmabuild`) elsewhere. Override with `PLASMABUILD_CACHE_DIR` and `PLASMABUILD_CACHE_MAX_SIZE` (default 10 GiB, accepts `512M`, `20G` or bytes).

## Share outputs

Start `plasmabuild cache serve --port 8080 --max-size 20G` in one terminal. In another run `plasmabuild rebuild Hello --remote-cache http://127.0.0.1:8080`. Stop with Ctrl+C. A shared cache exchanges outputs between builds. It does not execute jobs. Set `PLASMABUILD_CACHE_TOKEN` on both ends. Without a token, anyone who can reach the server can read and write build outputs. Keep the default loopback binding for local testing. Use trusted storage and protected transport for a team cache.

See [cache measurements](build-performance.md#measuring-cache-restoration) for a controlled test.
