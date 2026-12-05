# Bioreactor OPC UA Client

C# (.NET 8) OPC UA client for the **ISA-88 Bioreactor Automation Template**. It
connects to the **CODESYS OPC UA server**, subscribes to the bioreactor symbol
set, supports guarded writes, and persists history + alarms to **SQLite**.

Implements Phases 2–4 of `ROADMAP.md` (requirements `FR-CLI-*`, `FR-DB-*`; the
server side, `FR-SRV-*`, is set up in the CODESYS IDE — see `../PHASE1-RUNBOOK.md`).

## Requirements

- **.NET 8 SDK**
- A reachable **CODESYS OPC UA server** (Phase 1) with the symbols published.

## Layout

```
OPC UA/
├── BioreactorOpcUaClient.slnx
└── src/BioreactorOpcUaClient/
    ├── BioreactorOpcUaClient.csproj   # net8.0; OPC Foundation + Microsoft.Data.Sqlite
    ├── appsettings.json               # endpoint, tags, DB (no secrets in code)
    ├── Program.cs                     # host loop (start, reconnect, clean shutdown)
    ├── AppConfig.cs                   # config models (OpcUa, Database, TagDefinition)
    ├── OpcUaClientService.cs          # connect/browse/subscribe/read/write/reconnect
    ├── SqliteHistoryStore.cs          # batched WAL persistence (TagHistory, Alarms)
    └── TagSample.cs
```

## Build & run

```powershell
dotnet build src/BioreactorOpcUaClient/BioreactorOpcUaClient.csproj
dotnet run   --project src/BioreactorOpcUaClient/BioreactorOpcUaClient.csproj
```

## Configuration (`appsettings.json`)

| Section | Field | Meaning |
|---------|-------|---------|
| `OpcUa` | `EndpointUrl` | e.g. `opc.tcp://<host>:4840` |
| `OpcUa` | `SecurityPolicy` / `SecurityMode` | `None` (lab) → `Basic256Sha256` + `Sign`/`SignAndEncrypt` (prod, `SEC-01`) |
| `OpcUa` | `Username` / `Password` | optional; required for authenticated writes (`SEC-03`) |
| `OpcUa` | `PublishingIntervalMs` | subscription rate (target 200–1000 ms) |
| `Database` | `Path`, `BatchSize`, `FlushIntervalMs`, `RetentionDays`, `QueueCapacity` | SQLite behaviour |
| `Tags[]` | `Name`, `NodeId`, `Writable`, `Deadband` | the published symbol contract (`REQUIREMENTS.md` §9) |

> Fill `Tags[].NodeId` with the real NodeIds from **UaExpert** (paste from the
> running server). Only the writable set in `REQUIREMENTS.md` §9.1 is `Writable: true`.

## Data

SQLite database at `Database.Path` (default `data/bioreactor.db`), opened in **WAL**
mode. Tables: `TagHistory` (timestamp, tag, value, quality) and `Alarms`
(timestamp, code, message, active, latched). Timestamps are **UTC**.

## Status

- **Done:** connect/browse/read, subscriptions + DataChange, guarded writes,
  auto-reconnect, batched WAL persistence with retention (Phases 2–4).
- **Partial:** security (`SecurityPolicy` is config-driven; certificate/`AddSecurityConfiguration`
  hardening to finish in Phase 5).
- **Blocked for live testing:** needs the CODESYS OPC UA server (Phase 1).

## Safety

- Never set `SecurityPolicy=None` for production (a warning is emitted).
- No secrets are hard-coded; keep credentials out of source control.
