# Deploy — IIoT/SCADA stack (Docker Compose)

```
docker compose -f deploy/docker-compose.yml up --build --scale collector=2 --scale hmi=2
```

| Service | URL | Notes |
|---------|-----|-------|
| HMI (Traefik) | http://localhost/ | Blazor Server, 2 replicas, **sticky** (SignalR) |
| Grafana | http://localhost:3000 | QuestDB datasource pre-provisioned |
| QuestDB | http://localhost:9000 | ILP write + REST SQL |
| Redis | localhost:6379 | leader election + live state |

## What runs

- **collector ×2** — `BioreactorOpcUaClient`; active/standby via **Redis lease** (`bioreactor:collector:leader`).
  Config: `collector.appsettings.json` (`Historian.Type=questdb`, `Redis.Enabled=true`).
- **hmi ×2** — `Bioreactor.Hmi`; stateless (live state from Redis, history from QuestDB), behind Traefik.
- **questdb / redis / traefik / grafana** — infra.

## Demo

- `DemoMode=true` → the collector runs `PlcSimulator` (CODESYS-equivalent control surface) — no PLC needed.
- **Failover demo:** `docker compose stop` the active collector container → the other acquires the lease within ~5 s (NFR-11).
- **Store-and-forward:** stop `questdb` → the collector buffers (bounded) and flushes on restart (FR-HIST-04).
- **HMI HA:** kill a `hmi` replica → Traefik routes to the survivor.

## Notes

- Base images (`mcr.microsoft.com/dotnet/*`, `questdb/questdb`, `redis`, `traefik`, `grafana/grafana`) require registry access on first build.
- For a real CODESYS backend set `OpcUa.DemoMode=false` and `OpcUa.EndpointUrl` to the server (`host.docker.internal` reaches the host).
- The Grafana QuestDB datasource is provisioned automatically (plugin `questdb-questdb-datasource`).
