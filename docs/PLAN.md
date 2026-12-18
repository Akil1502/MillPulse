# MillPulse plan

Each phase ends with something that works end to end and can be shown.

## Phase 1: Live floor (done)

- Simulated floor: 7 sections, 210 machines, 6 machine kinds with realistic ratings and stop reasons.
- MQTT broker, simulator and ingestion service, orchestrated with .NET Aspire.
- Telemetry in PostgreSQL, partitioned by day, written with binary `COPY`.
- Live floor model: state, efficiency, breaks per hour, shift production.
- Angular dashboard over SignalR: floor map, KPIs, machine details with a speed chart.
- Demo scenario: cut and restore the power to a section.
- Unit and integration tests; local PostgreSQL without Docker.

## Phase 2: Production and OEE (done)

- Rollup tables per machine per minute and per shift, filled by a background job with a watermark;
  idempotent, so any range can be rolled up again.
- OEE per machine, section, hour and shift (availability, performance, quality) from summed times.
- Waste in the simulator (a share of output plus a little per end break), feeding the quality rate.
- Stop events recorded from state changes, one open event per machine.
- Shift report page: OEE and its losses, hourly OEE, stops by reason, sections, lowest machines.
- Excel export with a sheet per table.
- Downtime reasons confirmed by operators: a phone page in Tamil and English that installs as an app
  and opens without a connection.
- Decision record: [0004](adr/0004-oee-rollups-and-confirmed-stop-reasons.md).

## Phase 3: Alerts and maintenance (done)

- Rules engine on the live floor: end breaks above normal, humidity out of range, motor temperature rising,
  repeated breakdowns. Hold times and hysteresis, so alerts do not flicker.
- Alert feed on the live floor, pushed over SignalR: acknowledge, escalate (automatically after 10 minutes
  without acknowledgement), raise a work order. Alert flags on machine tiles and section panels.
- Maintenance work orders raised from alerts or machines, started and completed with notes.
- Maintenance page: work orders by status, MTBF and MTTR per machine, time to acknowledge, alert history.
- Simulated motor faults that heat up and trip until repaired, and humidity drifts that raise end breaks.
- Decision record: [0005](adr/0005-alert-rules-and-work-orders.md).

## Phase 4: Replay (done)

- Replay any shift of the last two weeks on the floor map, at 1× to 60×, with a timeline showing machines
  broken down minute by minute, gaps in the data and alerts. Built from the minute rollups, stop events and
  alerts rather than raw telemetry, and played entirely in the browser after one request.
- Alerts as they stood at each moment; replay links from the alert history, the shift report and the compare
  page.
- Compare two shifts side by side: headline figures with the change, OEE hour by hour, OEE by section and
  minutes stopped by reason.
- Response compression for the API: a shift's replay goes from 1.2 MB to about 60 KB.
- Decision record: [0006](adr/0006-replay-from-rollups-in-the-browser.md).

## Phase 5: Scale and resilience (done)

- Several API instances: each serves its own browsers from its own live view, and one leader, chosen with a
  PostgreSQL advisory lock, stores data and runs the jobs. A Redis-compatible cache (Garnet) carries change
  notifications between instances, rather than being a SignalR backplane. Two instances by default under Aspire.
- Idempotent writes: one row per machine per second, so a reading written twice is stored once. A new leader
  re-writes the last 15 seconds.
- Load tests at 2,100 machines with 500 and 1,000 dashboards, with a .NET load tool in place of k6, which has
  no SignalR client. Results and findings in [load-testing.md](load-testing.md).
- Failure drills: broker restart, database outage, leader killed, cache down, frozen dashboards. Each one
  either passed or led to a fix.
- Decision record: [0007](adr/0007-scaling-out-the-api.md).

## Phase 6: Users and roles (done)

- Sign-in with ASP.NET Core Identity and an HttpOnly, SameSite=Strict session cookie that works on every API
  instance. Every endpoint needs a signed-in user unless it says otherwise.
- Four roles: operator, maintenance (a fourth role, since fitters and electricians carry out the work orders),
  supervisor and manager. Their permissions come from one table that both the API and the web app use.
- Managers create accounts, change roles and deactivate people; changes take effect within a minute.
- Audit log of sign-ins, scenario runs, stop reasons, acknowledgements, escalations, work orders and account
  changes, written in the same transaction as each change. Pages show who acted.
- Sign-in page in English and Tamil, with one-click demo accounts for the public demo. The simulator reads the
  machine list with a key of its own.
- Decision record: [0008](adr/0008-sign-in-roles-and-audit.md).

## Phase 7: Delivery (done)

- GitHub Actions on every push and pull request: the .NET tests with PostgreSQL as a service container, the
  Angular tests and build, a compile and lint of the Azure templates, then Playwright end-to-end tests in
  Chromium against the container images, started with `compose.yaml`. On `main`, the tested images are
  published to GitHub's container registry.
- Container images built by the .NET SDK on chiseled Ubuntu bases, without Dockerfiles. The API serves the
  Angular build, with a strict content security policy. `docker compose up` runs everything.
- Deployment to Azure Container Apps with `azd`: one app of three containers that scales to zero when nobody
  is looking, and a managed PostgreSQL. Forwarded headers from the TLS proxy are trusted when configured.
  Demo sessions on the public demo cannot change accounts or write text other visitors would see.
- An animated GIF at the top of the README.
- Decision record: [0009](adr/0009-delivery-ci-images-and-a-demo-that-sleeps.md).
