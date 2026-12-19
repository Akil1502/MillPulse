# MillPulse

[![CI](https://github.com/Akil1502/MillPulse/actions/workflows/ci.yml/badge.svg)](https://github.com/Akil1502/MillPulse/actions/workflows/ci.yml)

**A live digital twin of a spinning mill floor.** 210 simulated machines, from the blow room to the
winding section, stream telemetry over MQTT once a second. A .NET 10 service stores every reading in
PostgreSQL and pushes the state of the floor to an Angular dashboard over SignalR, so a stopped machine
turns red on screen within a second. Behind the live view, a background job turns the readings into OEE
per machine, section and shift, and operators confirm why machines stopped from their phones, in Tamil
or English. Alert rules watch for trouble on the way, such as a motor heating up, humidity drifting or end
breaks climbing, and turn it into maintenance work orders. Any shift of the last two weeks can be replayed
on the same floor map, or compared with another. It runs as several API instances and has been load-tested at
ten times the demo floor, with failure drills. People sign in with a role (operator, maintenance, supervisor or
manager) that decides what they may do, and an audit log records who did what. Every change is tested end to
end in a real browser against its container images, which run anywhere with `docker compose up` and on Azure
Container Apps.

![Signing in as the demo supervisor, the live floor, one ring frame's details, then a power cut that stops all 60 frames of Ring Spinning A](docs/images/millpulse-demo.gif)

> Cut the power to a section from the dashboard and watch 60 ring frames go down, the plant's
> efficiency drop, and the machines come back one by one as they would on a real floor.

## What it shows

| | |
|---|---|
| **Real-time pipeline** | MQTT ingestion through a bounded channel, binary `COPY` into PostgreSQL in batches, SignalR deltas twice a second with only the machines that changed. |
| **Time-series storage** | Telemetry table range-partitioned by day, with partitions created ahead and old ones dropped by a background service. About 18 million rows a day. |
| **Domain modelling** | Six machine kinds with their own speeds, units, stop reasons and break rates. Planned stops (doffing, count change) are told apart from breakdowns. Production is counted per shift (A, B, C) in the plant's time zone. |
| **OEE, computed properly** | Availability × performance × quality from summed times (the standard loss model), never an average of percentages. Rolled up in SQL per minute and per shift by a job with a watermark; every write is an upsert, so any period can be recomputed and gives the same numbers. |
| **Reporting** | Shift report with OEE, its losses, hourly OEE, stops by reason, sections and the weakest machines. Charts are built without a chart library, each with hover details and a table view. Excel export (ClosedXML) with a sheet per table. |
| **Alerts and maintenance** | Rules evaluated every 5 seconds against the live floor, with hold times and hysteresis so alerts do not flicker. Alerts are pushed over SignalR, acknowledged, escalated (by themselves after 10 minutes), and turned into work orders. MTBF and MTTR per machine. |
| **Replay and comparison** | A whole shift loads in one compressed request (about 60 KB) and plays in the browser at 1× to 60×, with a timeline to scrub. It uses the same components as the live floor. It is built from minute rollups and stop events, not raw telemetry, so two weeks can be replayed instead of three days. Two shifts can be compared side by side. |
| **Sign-in, roles, audit** | ASP.NET Core Identity with an HttpOnly, SameSite=Strict session cookie that works on every API instance. Every endpoint needs sign-in unless it says otherwise, and a test checks it. Four roles, with permissions from one table shared by the API and the web app. An audit log is written in the same transaction as each change. Accounts lock after repeated wrong passwords, and refusals never say whether an account exists. |
| **Operator app** | A phone page that installs as an app (service worker and manifest) and opens without a connection. It refreshes only while on screen, has large touch targets, and works in English and Tamil, using the words the shop floor uses. |
| **Realistic simulation** | Each machine has its own wear, hazard-based random stops, ramp-up after a restart and motor temperature that warms and cools. End breaks and waste rise when the room humidity drifts. A faulty motor heats up for minutes before it trips, and stays down until its work order is done. Seeded, so a run can be repeated exactly. |
| **Scale-out, load-tested** | Several API instances, each serving its own browsers. One leader, chosen with a PostgreSQL advisory lock, stores the data, and writes are idempotent. At 2,100 machines and 1,000 dashboards on two instances, every update arrived, with p99 at 64 ms. Killing the leader or stopping the database for 30 s lost no reading and stored none twice. [Results and findings](docs/load-testing.md). |
| **Cloud-native .NET** | .NET Aspire runs the whole system with one command, two API instances behind a load-balancing proxy included, with OpenTelemetry traces, metrics and logs, health checks and service discovery. |
| **Delivery** | GitHub Actions runs every test on each change, then starts the container images and runs Playwright end-to-end tests against them in a real browser; only images that passed are published. The .NET SDK builds the images on chiseled Ubuntu bases, with no Dockerfiles. `azd up` puts the public demo on Azure Container Apps as one app that sleeps when nobody is looking. The page carries a strict content security policy, the cookie is `Secure` behind the TLS proxy, and demo visitors cannot change accounts or post text others would see. |
| **Modern Angular** | Angular 22, standalone components, signals, `httpResource`, zoneless change detection, `OnPush` everywhere. Unchanged machines keep the same object, so only the tiles that changed re-render. 87 kB initial download; each page loads on demand. |
| **Accessible UI** | Every tile is a button with a spoken label ("RA-07: breakdown, power failure"), states have patterns as well as colours, keyboard support, reduced-motion support. |
| **Tested** | 350 tests: simulator, OEE, alert rules and live-state logic, and API integration tests against a real PostgreSQL and a real SignalR connection, including leader election and failover. Angular unit tests run with Vitest, and end-to-end tests with Playwright against the container images. Load tests and failure drills come on top. |

## Shift reports and stop reasons

![The shift report: OEE, where the time went, OEE by hour, stops by reason and sections](docs/images/shift-report.png)

Every 30 seconds a background job rolls the new readings up into OEE per machine, section, hour and shift.
The shift report shows where the planned machine-hours went, and **Export to Excel** downloads the same
report as a workbook.

<p align="center">
  <img src="docs/images/operator-phone.png" alt="The operator page on a phone: the list of stops in English, and the reason buttons in Tamil" width="640">
</p>

When a machine breaks down for more than a minute, it waits on the operator page until someone on the
floor taps it and picks the reason. The report then uses the reason the operator gave, and shows how much
of the breakdown time has one. The reasons behind this design are in
[decision record 4](docs/adr/0004-oee-rollups-and-confirmed-stop-reasons.md).

## Sign-in and roles

<p align="center">
  <img src="docs/images/sign-in.png" alt="The sign-in page, with one-click demo accounts for each role" width="360">
</p>

Each person signs in with one of four roles: operator, maintenance, supervisor or manager. The page shows only
what that role may do. An operator sees no demo controls, and a fitter can see stops but not confirm their
reasons. The API checks every action again. The demo offers one account per role, so a visitor can see the app
as each of them. Managers create accounts and deactivate people who leave, and the change takes effect within
a minute.

![The audit log: who signed in, confirmed stop reasons, ran scenarios and created accounts](docs/images/audit-log.png)

Every action goes into an audit log, written in the same transaction as the change itself. The design, and
what is still to do (users changing their own password), is in
[decision record 8](docs/adr/0008-sign-in-roles-and-audit.md).

## Alerts and maintenance

![The live floor with its alert feed: end breaks high in Ring Spinning B, escalated because nobody acknowledged it, and RA-23's motor running hot with a work order open](docs/images/alerts.png)

Four rules watch the floor: motor temperature, repeated breakdowns, humidity and end breaks. Try the
whole loop in the demo:

1. Open a machine and choose **Give this motor a fault**. Its temperature starts to climb.
2. About three minutes later an alert appears, with the rate of the rise. The motor trips a few minutes after
   that.
3. Raise a work order from the alert, then start and complete it on the maintenance page. Completing it
   repairs the machine, and the alert clears once the motor runs normally again.

Pick **Humidity too high** in the demo bar instead, and a humidity alert appears within a minute. The
end breaks follow it a few minutes later.

![The maintenance page: work orders by status, MTBF and MTTR, and the least reliable machines](docs/images/maintenance.png)

The design is in [decision record 5](docs/adr/0005-alert-rules-and-work-orders.md).

## Replay and comparison

![A replay of a shift at 09:55: the timeline above the floor shows breakdowns minute by minute and an alert mark; RB-14's motor alert is open and its details show the hottest reading in the minute](docs/images/replay.png)

Pick a shift and press play, or drag along the timeline. The floor, the plant figures and the alerts are
shown as they stood at that moment. The timeline itself shows the whole shift: how many machines were
broken down minute by minute, gaps in the data, and a mark for every alert, which jumps there when
clicked. Each alert in the maintenance page's history has a **Replay** link that opens the floor two
minutes before it was raised.

![Two shifts compared: headline figures with the change, OEE hour by hour as two lines, OEE by section as a dumbbell chart, and minutes stopped by reason as paired bars](docs/images/compare.png)

The comparison reads from the first shift to the second, with arrows for the direction and colour for
better or worse. How the replay is built is in
[decision record 6](docs/adr/0006-replay-from-rollups-in-the-browser.md).

## Architecture

```mermaid
flowchart LR
    sim["Simulator<br/>(.NET worker)<br/>210 machines"] -- "telemetry, 1/s per machine<br/>MQTT QoS 0" --> broker["MQTT broker<br/>(MQTTnet)"]
    broker -- "millpulse/telemetry/#" --> api
    api -- "scenarios, repairs<br/>MQTT QoS 1" --> broker
    broker -- "millpulse/commands/simulator" --> sim

    subgraph api["API instances (ASP.NET Core), one of them the leader"]
        bridge["MQTT bridge"] --> channel[["bounded channel"]]
        channel --> writer["batch writer<br/>binary COPY"]
        bridge --> live["live floor state<br/>(in memory)"]
        live --> broadcaster["broadcaster<br/>deltas every 500 ms"]
        bridge --> stops["stop tracker"] --> recorder["downtime recorder"]
        live --> alerting["alert rules<br/>every 5 s"]
        rollup["rollup job<br/>every 30 s"]
    end

    writer --> pg[("PostgreSQL<br/>partitioned by day")]
    recorder -- "stop events" --> pg
    rollup -- "per minute, per shift" --> pg
    alerting -- "alerts" --> pg
    broadcaster -- "SignalR" --> web["Angular dashboard"]
    alerting -- "SignalR: alerts" --> web
    web -- "REST: layout, scenarios, reports,<br/>alerts, work orders" --> api
    phone["Operator app<br/>(installable)"] -- "REST: stops, reasons" --> api
    api <-- "change notifications" --> cache["Cache<br/>(Garnet, Redis protocol)"]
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
- **Stop tracker** turns each machine's state changes into stop events with the code the machine
  reported. They are written in batches, with at most one open stop per machine.
- **Rollup job** reads telemetry into one row per machine per minute, then per shift, from a watermark
  with a few minutes of overlap for late readings. Reports read these rows, never the raw telemetry.
- **Alert rules** run every 5 seconds on the in-memory floor. New conditions raise alerts, cleared ones
  resolve them, and every change is pushed to the browsers. Completing a machine's work order sends the
  simulator a repair.
- **Replay** reads a shift's minute rows, stop events and alerts in one request; the browser turns them into
  the same snapshots the live feed sends.
- **Scale-out:** every API instance subscribes to all telemetry and serves its own browsers. Only the leader
  runs the batch writer, downtime recorder, rollup job and alert rules; another instance takes over within
  seconds if it goes. Writes are idempotent, so a takeover neither loses nor doubles readings. The cache only
  tells instances that alerts changed.

The reasons behind the main choices are written up as decision records in [docs/adr](docs/adr).

## Run it

**With Docker or Podman**, nothing else to install:

```powershell
docker compose up
```

Then open http://localhost:8080 and pick a demo account. These are the images CI built, tested end to end and
published from `main`: PostgreSQL, the broker, the API (which serves the web app) and the simulator.

**From source**, you need the [.NET 10 SDK](https://dot.net) and [Node.js](https://nodejs.org) 22 or later.
No Docker and no database install: PostgreSQL 18 runs from an npm package in `tools/devdb`.

```powershell
./scripts/setup-dev.ps1
dotnet run --project src/MillPulse.AppHost
```

The Aspire dashboard opens with links to every process. Open the **web** endpoint and sign in with one of
the demo accounts (development only: `Auth:Demo` is on in `appsettings.Development.json`).
Two API instances run behind Aspire's proxy; hover over the **Live** badge to see which one the page is using
(set `MillPulse:ApiReplicas` in the AppHost to change the count).
The shift report is at `/reports` (with links to compare and replay it), replays at `/replay`,
maintenance at `/maintenance`, and the operator page at `/operator` (try it at a phone width).
Reports fill in about a minute after start. The API's reference documentation is at `/scalar` on the
**api** endpoint.

<details>
<summary>Running the pieces without Aspire</summary>

```powershell
node tools/devdb/devdb.mjs start      # PostgreSQL on localhost:5434
dotnet run --project src/MillPulse.Broker
dotnet run --project src/MillPulse.Cache       # optional with one API instance; set ConnectionStrings__redis to use it
dotnet run --project src/MillPulse.Api --launch-profile http
$env:Simulator__ApiBaseAddress = 'http://localhost:5180'; dotnet run --project src/MillPulse.Simulator
npm start --prefix web                # http://localhost:4200
```

</details>

<details>
<summary>Trying the installable operator app</summary>

The service worker runs only in a production build, which the dev server does not serve. Build the web
app and serve it with the small static server in `web/scripts`, which forwards API calls to
`localhost:5180` (set `services__api__http__0` to use another address):

```powershell
npm run build --prefix web
npm run serve:dist --prefix web       # http://localhost:4300/operator
```

Then install it from the browser's menu. It opens even when the server is down, and says so.

</details>

## Tests

```powershell
node tools/devdb/devdb.mjs start      # the API tests use the millpulse_test database
dotnet test
npm test --prefix web
```

The end-to-end tests drive a running MillPulse in a browser: by default the one `docker compose up` starts.
They sign in more often than the default limit of ten a minute allows, so raise it first:

```powershell
$env:MILLPULSE_SIGN_INS_PER_MINUTE = 1000; docker compose up --detach
cd e2e; npm ci; npx playwright install chromium
npx playwright test                   # BASE_URL for another address, PLAYWRIGHT_CHANNEL=msedge for Edge
```

[CI](.github/workflows/ci.yml) runs all of it on every push and pull request, the end-to-end tests against
images it has just built. The load tests and failure drills are in [docs/load-testing.md](docs/load-testing.md),
with the script that runs them.

| Suite | What it covers |
|---|---|
| `tests/MillPulse.Core.Tests` | Floor layout, simulator behaviour and repeatability, waste, power cuts, motor faults and repairs, humidity drifts, efficiency and break-rate maths, OEE time model, stop tracking, which stops need a reason, alert rules (hold times, hysteresis, severity), MTBF and MTTR, change detection and stale machines, reconciling stored stops after a change of leader, the scaled-up floor, shift boundaries, which role has which permission. |
| `tests/MillPulse.Api.Tests` | REST endpoints, validation and problem details, rate limiting, SignalR snapshot and live push, bulk `COPY` and partition maintenance, minute and shift rollups (and rolling up again), shift report and Excel export, stop events and confirming reasons, alerts from raising to resolving, auto-escalation, work orders and the repair they send, reliability figures, the replay of a shift (minutes, stops, alerts), leader election and failover (including a cut-off leader), idempotent writes, change notifications, diagnostics, and broadcasts that do not wait on frozen browsers. Also sign-in with real cookies, lockout, identical refusals, a session working on another instance, what each role may and may not do, account changes ending sessions, the gateway key, and that no endpoint is open by mistake. All against real PostgreSQL. |
| `web` (Vitest) | Store logic (snapshots, deltas, stale deltas, selection, alerts), API error messages, formatting in the plant's time zone, tile labels, the alert feed and its actions, the shift report, the maintenance page, the replay engine (states to the second, offline minutes, rolling figures, alerts as they stood) and player, the shift comparison, the operator page in English and Tamil, sign-in (redirects, safe return addresses, demo accounts, Tamil), the users and audit pages, actions hidden by role or on the public demo, and a check that every English text has a Tamil one. |
| `e2e` (Playwright) | The running system in a real browser: signing in and being sent back to the page asked for, a refused password, signing out, the live floor filling up from the simulator through MQTT and SignalR with the content security policy on, what an operator does not see, a work order raised by a supervisor and done by a fitter in two browsers and both steps in the audit log, the operator page on a phone in Tamil, and the security headers. |

## Deploy it

The public demo runs on Azure Container Apps, described in `infra/` (Bicep) for the
[Azure Developer CLI](https://aka.ms/azd). With an Azure subscription:

```powershell
winget install microsoft.azd
azd auth login
azd up                                # asks for an environment name, a subscription and a region
```

`azd up` creates a resource group with:

- one container app with three containers: the API (with the web app), the broker and the simulator;
- a managed PostgreSQL 18 (Burstable B1ms);
- a Log Analytics workspace, capped at 0.1 GB a day.

The app sleeps five minutes after the last visitor, so the containers cost nothing while nobody is looking. The
database costs about $22 a month in Central India. The demo runs the images CI published; pin one with
`azd env set MILLPULSE_IMAGE_TAG sha-<commit>`. `azd down --purge` deletes everything. The design and its costs
are in [decision record 9](docs/adr/0009-delivery-ci-images-and-a-demo-that-sleeps.md).

## Project layout

```
src/
  MillPulse.AppHost          .NET Aspire: starts and wires every process
  MillPulse.ServiceDefaults  OpenTelemetry, health checks, resilience
  MillPulse.Core             Domain, simulation and live-floor logic (no I/O)
  MillPulse.Broker           MQTT broker
  MillPulse.Cache            Redis-compatible cache (Garnet) for change notifications
  MillPulse.Simulator        Machine simulator
  MillPulse.Api              Ingestion, storage, REST, SignalR
web/                         Angular dashboard
e2e/                         Playwright end-to-end tests
tools/devdb/                 Local PostgreSQL without Docker
tools/MillPulse.LoadTest/    Load generator: hundreds of dashboards on the SignalR hub
scripts/                     Developer setup and the load-test runner
infra/                       Azure resources (Bicep) for azd; azure.yaml points to them
compose.yaml                 The whole system from its container images
.github/workflows/           CI
docs/                        Plan, decision records and screenshots
```

## Roadmap

All seven phases of the plan are done. The live floor was phase 1; OEE, shift reports and operator stop reasons
were phase 2; alerts and maintenance were phase 3; replay and comparison were phase 4; scale-out, load tests and
failure drills were phase 5; sign-in, roles and the audit log were phase 6; CI, container images and the public
demo were phase 7. See [docs/PLAN.md](docs/PLAN.md).

## Note

MillPulse is a portfolio project. The plant, machines and all data are simulated; the machine ratings
are plausible for a mill spinning 40s count cotton yarn but do not describe any real mill.

## Licence

[MIT](LICENSE).
