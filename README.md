# MillPulse

**A live digital twin of a spinning mill floor.** 210 simulated machines, from the blow room to the
winding section, stream telemetry over MQTT once a second. A .NET 10 service stores every reading in
PostgreSQL and pushes the state of the floor to an Angular dashboard over SignalR, so a stopped machine
turns red on screen within a second.

![The live floor during a power cut in Ring Spinning A](docs/images/live-floor.png)

> Cut the power to a section from the dashboard and watch 60 ring frames go down, the plant's
> efficiency drop, and the machines come back one by one as they would on a real floor.

## What it shows

| | |
|---|---|
| **Real-time pipeline** | MQTT ingestion through a bounded channel, binary `COPY` into PostgreSQL in batches, SignalR deltas twice a second with only the machines that changed. |
| **Time-series storage** | Telemetry table range-partitioned by day, with partitions created ahead and old ones dropped by a background service. About 18 million rows a day. |
| **Domain modelling** | Six machine kinds with their own speeds, units, stop reasons and break rates. Planned stops (doffing, count change) are told apart from breakdowns. Production is counted per shift (A, B, C) in the plant's time zone. |
| **Realistic simulation** | Each machine has its own wear, hazard-based random stops, ramp-up after a restart and motor temperature that warms and cools. End breaks rise when the room humidity drifts. Seeded, so a run can be repeated exactly. |
| **Cloud-native .NET** | .NET Aspire runs all five processes with one command, with OpenTelemetry traces, metrics and logs, health checks and service discovery. |
| **Modern Angular** | Angular 22, standalone components, signals, zoneless change detection, `OnPush` everywhere. Unchanged machines keep the same object, so only the tiles that changed re-render. 76 kB initial download. |
| **Accessible UI** | Every tile is a button with a spoken label ("RA-07: breakdown, power failure"), states have patterns as well as colours, keyboard support, reduced-motion support. |
| **Tested** | 87 tests: simulator and live-state logic, API integration tests against a real PostgreSQL and a real SignalR connection, and Angular unit tests with Vitest. |

## Architecture

```mermaid
flowchart LR
    sim["Simulator<br/>(.NET worker)<br/>210 machines"] -- "telemetry, 1/s per machine<br/>MQTT QoS 0" --> broker["MQTT broker<br/>(MQTTnet)"]
    broker -- "millpulse/telemetry/#" --> api
    api -- "power cut / restore<br/>MQTT QoS 1" --> broker
    broker -- "millpulse/commands/simulator" --> sim

    subgraph api["API (ASP.NET Core)"]
        bridge["MQTT bridge"] --> channel[["bounded channel"]]
        channel --> writer["batch writer<br/>binary COPY"]
        bridge --> live["live floor state<br/>(in memory)"]
        live --> broadcaster["broadcaster<br/>deltas every 500 ms"]
    end

    writer --> pg[("PostgreSQL<br/>partitioned by day")]
    broadcaster -- "SignalR" --> web["Angular dashboard"]
    web -- "REST: layout, scenarios" --> api
```

- **Simulator** gets the machine list from the API, steps every machine once a second and publishes a
  reading per machine to `millpulse/telemetry/{section}/{machine}`. It also listens for demo commands.
- **API** subscribes to all telemetry. Each reading goes two ways: into an in-memory model of the floor
  (state, two-minute efficiency, breaks per hour, shift production), and into a channel that a background
  writer drains into PostgreSQL in batches of up to 5,000 rows. If the database falls behind, the channel fills
  and new readings are dropped and counted, rather than the broker connection stalling. The live view
  is not affected, because it is updated before the channel.
- **Broadcaster** sends each connected browser only what changed, twice a second, with a heartbeat so
  that idle tiles still stay fresh. Machines that stop reporting are shown as offline after 10 seconds.
- **Dashboard** loads the layout once, takes a full snapshot when it connects (and after every
  reconnect), then applies deltas.

The reasons behind the main choices are written up as decision records in [docs/adr](docs/adr).

## Run it

You need the [.NET 10 SDK](https://dot.net) and [Node.js](https://nodejs.org) 22 or later.
No Docker and no database install: PostgreSQL 18 runs from an npm package in `tools/devdb`.

```powershell
./scripts/setup-dev.ps1
dotnet run --project src/MillPulse.AppHost
```

The Aspire dashboard opens with links to every process. Open the **web** endpoint for the live floor.
The API's reference documentation is at `/scalar` on the **api** endpoint.

<details>
<summary>Running the pieces without Aspire</summary>

```powershell
node tools/devdb/devdb.mjs start      # PostgreSQL on localhost:5434
dotnet run --project src/MillPulse.Broker
dotnet run --project src/MillPulse.Api --launch-profile http
$env:Simulator__ApiBaseAddress = 'http://localhost:5180'; dotnet run --project src/MillPulse.Simulator
npm start --prefix web                # http://localhost:4200
```

</details>

## Tests

```powershell
node tools/devdb/devdb.mjs start      # the API tests use the millpulse_test database
dotnet test
npm test --prefix web
```

| Suite | What it covers |
|---|---|
| `tests/MillPulse.Core.Tests` | Floor layout, simulator behaviour and repeatability, power cuts, efficiency and break-rate maths, change detection and stale machines, shift boundaries. |
| `tests/MillPulse.Api.Tests` | REST endpoints, validation and problem details, rate limiting, SignalR snapshot and live push, bulk `COPY` and partition maintenance against real PostgreSQL. |
| `web` (Vitest) | Store logic (snapshots, deltas, stale deltas, selection), API error messages, formatting in the plant's time zone, tile labels. |

## Project layout

```
src/
  MillPulse.AppHost          .NET Aspire: starts and wires every process
  MillPulse.ServiceDefaults  OpenTelemetry, health checks, resilience
  MillPulse.Core             Domain, simulation and live-floor logic (no I/O)
  MillPulse.Broker           MQTT broker
  MillPulse.Simulator        Machine simulator
  MillPulse.Api              Ingestion, storage, REST, SignalR
web/                         Angular dashboard
tools/devdb/                 Local PostgreSQL without Docker
docs/                        Plan and decision records
```

## Roadmap

The live floor is phase 1. Next: OEE and shift reports, downtime reasons entered by operators on the
floor (in Tamil and English), alert rules and maintenance work orders, replaying any past shift,
and scaling out with a Redis backplane. See [docs/PLAN.md](docs/PLAN.md).

## Note

MillPulse is a portfolio project. The plant, machines and all data are simulated; the machine ratings
are plausible for a mill spinning 40s count cotton yarn but do not describe any real mill.
