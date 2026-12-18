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

## Phase 5: Scale and resilience

- Redis backplane so several API instances can serve SignalR clients.
- k6 load tests: 2,000 machines and 500 dashboards; publish the results.
- Failure drills: broker restart, database pause, slow consumers.

## Phase 6: Users and roles

- Sign-in with roles for operators, supervisors and managers.
- Audit log of scenario runs, acknowledgements and work orders.

## Phase 7: Delivery

- GitHub Actions: build, tests (PostgreSQL as a service container), Playwright end-to-end tests.
- Container images and deployment to Azure Container Apps with `azd`.
- A public demo and an animated GIF in the README.
