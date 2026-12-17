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

## Phase 2: Production and OEE

- Rollup tables per machine per minute and per shift, filled by a background job.
- OEE per machine, section and shift (availability, performance, quality).
- Shift report page and Excel export.
- Downtime reasons confirmed by operators: a phone-friendly page (installable PWA) in Tamil and English.

## Phase 3: Alerts and maintenance

- Rules engine: end breaks above a limit, humidity out of range, motor temperature rising, repeated stops.
- Alert feed in the dashboard with acknowledge and escalate.
- Maintenance work orders raised from alerts; MTBF and MTTR per machine.

## Phase 4: Replay

- Replay any past shift from stored telemetry with a timeline scrubber, at 1× to 60×.
- Compare two shifts side by side.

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
