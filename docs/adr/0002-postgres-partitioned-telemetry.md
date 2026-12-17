# 2. Telemetry in PostgreSQL, partitioned by day, written with COPY

Date: 2026-12-17 · Status: accepted

## Context

The floor produces about 18 million readings a day. Reports need recent data quickly, old raw data can
go after a few days once it is rolled up, and inserts must keep up without slowing down ingestion.

Options considered: a time-series database (InfluxDB, TimescaleDB), or plain PostgreSQL.

## Decision

Plain PostgreSQL 18:

- One `telemetry` table, range-partitioned by UTC day, with a default partition as a safety net.
  A background service creates partitions up to two days ahead and drops those past the retention
  period (3 days by default). Dropping a partition is instant, unlike deleting rows.
- Readings are written in batches of up to 5,000 rows with binary `COPY`, which is many times faster
  than row-by-row inserts.
- A bounded channel sits between MQTT and the writer. When it is full, new readings are dropped and
  counted in a metric, so a slow database never blocks the broker connection or the live view.
- Failed batches are retried twice (after 1 s and 3 s) and then dropped and counted.
- The relational data (sections, machines) lives in the same database and is managed with EF Core
  migrations; the telemetry table is created by the same migration with SQL.

## Consequences

- One database to run and back up, and the same SQL for live data and reports.
- Partition maintenance is our code, not a database feature; it is covered by integration tests.
- Rollups for reports (phase 2) are also our code. TimescaleDB could replace this later without changing
  the API, since the table shape would stay the same.
