# ISA-88 Bioreactor Automation Template

A reference implementation of **ISA-88** batch control integrated with a modern
**OPC UA** and **IIoT / SCADA** stack. It shows how a standards-based automation
architecture can be built from reusable equipment modules and connected to live
dashboards, historians and redundant data acquisition — packaged so it can be
adapted to a new site through configuration.

![.NET](https://img.shields.io/badge/.NET-11.0-512BD4)
![License: GPL v3](https://img.shields.io/badge/License-GPLv3-blue.svg)

## Overview

| | |
|---|---|
| **Domain** | Batch / process automation (bioreactor / tank farm) |
| **Standard** | ISA-88 modular control |
| **Connectivity** | OPC UA |
| **Services** | .NET / C# data acquisition, Blazor web HMI |
| **Storage** | Time-series historian + shared live state |
| **Operations** | Redundant collectors, containerised deployment |

## Architecture (high level)

```mermaid
flowchart LR
    C["Control application\n(OPC UA server)"] --> A["Data acquisition\n(active / standby)"]
    A --> T[("Time-series\nhistorian")]
    A --> S[("Shared\nlive state")]
    H["Web HMI"] --> S
    H --> T
    O["Operator"] --> H
```

## Capabilities

- **Modular ISA-88 control** — reusable equipment modules composed into a batch sequence.
- **Standards-based connectivity** — the control application exposed over OPC UA.
- **Redundant acquisition** — active/standby collectors with automatic failover and guarded writes.
- **Resilient historisation** — bounded store-and-forward buffering when the historian is unavailable.
- **Live SCADA HMI** — a stateless web interface for live values, trends, alarms and operator controls.
- **Configuration-driven** — site-specific settings live in configuration, not code.

## Getting started

```powershell
docker compose -f "OPC UA/deploy/docker-compose.yml" up --build
```

Runs the complete demo stack with no external hardware required.

## License

Released under the [GNU General Public License v3.0](LICENSE).
