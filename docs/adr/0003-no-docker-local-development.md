# 3. Local development without Docker, orchestrated by .NET Aspire

Date: 2026-12-17 · Status: accepted

## Context

The project has five processes: database, MQTT broker, API, simulator and web app. Docker is the usual
way to run the infrastructure, but it is not available on every machine a reviewer or a recruiter might
use, and it is heavy on Windows laptops.

## Decision

- PostgreSQL 18 runs from the `embedded-postgres` npm package (`tools/devdb`), with its data in `.data/`
  inside the repository, on port 5434 so it does not clash with an installed PostgreSQL.
- The MQTT broker is a small .NET app using MQTTnet, bound to localhost only.
- .NET Aspire starts everything with `dotnet run --project src/MillPulse.AppHost`, waits for each
  dependency to be healthy, passes connection details by service discovery and collects logs, traces and
  metrics in its dashboard.

## Consequences

- Cloning and running needs only the .NET SDK and Node.js.
- Production would use a managed PostgreSQL and a managed or containerised MQTT broker; only connection
  strings change.
- Integration tests use the same local server (database `millpulse_test`). CI will use a PostgreSQL
  service container instead (phase 7).
