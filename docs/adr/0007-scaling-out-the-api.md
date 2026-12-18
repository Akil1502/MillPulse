# 7. Scaling out the API: local fan-out, one leader, idempotent writes

Date: 2026-12-18 · Status: accepted

## Context

Phase 5 runs several API instances behind a load balancer, so that dashboards can be served by more than one
process and the API survives losing one. Until now one process did everything: it received the telemetry,
pushed live updates to every browser, stored readings and stop events, and ran the rollups and alert rules.
With two of them, two questions need answers. Which instance pushes what to which browser? And which instance
writes, so that nothing is lost or stored twice?

The usual answer to the first is the SignalR Redis backplane: one instance sends a message, and Redis carries
it to the browsers connected to every other instance.

## Decision

**Every instance serves its own browsers from its own live view.** Each instance subscribes to all the
telemetry over MQTT, as before, and keeps the whole floor in memory. Each pushes updates to the browsers
connected to it, twice a second. MQTT already delivers the telemetry to every instance. Routing the updates
through Redis as well would add a hop and a single sender to the hot path, and a Redis outage would freeze every
dashboard.

Browsers connect with WebSockets straight away, without SignalR's negotiate request. Behind a load balancer
without sticky sessions, negotiating with one instance and then connecting to another would fail.

**Redis carries only change notifications.** When alerts or work orders change on one instance, it publishes a
one-line notification on a Redis channel. The others reload the open alerts from PostgreSQL and push them to
their own browsers. If Redis is down, each instance still re-reads the open alerts every 15 seconds. The cache
is Garnet, Microsoft's Redis-compatible server written in .NET, hosted in a small project like the MQTT broker,
so the stack still runs without Docker.

**One leader writes and runs the jobs.** The leader is whichever instance holds a PostgreSQL advisory lock on a
dedicated connection. It alone stores readings and stop events, and runs the rollups, partition maintenance
and alert rules. PostgreSQL releases the lock if the leader's process or connection dies, and another instance
takes it within one check interval (5 seconds). Every instance tracks stops from the telemetry it receives.
On becoming leader, an instance reconciles the open stops in the database with what it has seen:

- It closes stops that have ended.
- It records stops that began during the handover.
- It ends stops of machines it has not heard from at their last stored reading.

**Correctness does not depend on there being exactly one writer: writes are idempotent.** Telemetry has a
unique index on (machine, time). Each batch is copied into a session-local staging table, then inserted with
`ON CONFLICT DO NOTHING`, so a reading written twice is stored once. That makes the awkward cases simple:

- **A leader that dies** takes with it the readings it had received but not yet written. Every instance keeps
  the last 15 seconds of readings, and an instance that takes over re-writes them; whatever is already stored is
  skipped.
- **A leader that loses its connection** (most often a database restart) becomes *uncertain*. It keeps queueing
  readings, and writes the backlog when the database is back, whether or not it still leads. It retries the lock
  every second, so after a database restart it usually wins it back.
- **A leader whose lock connection alone is cut** may write for a few seconds alongside the one that took
  over. Nothing is stored twice.

An earlier version used fencing tokens: an epoch written by each new leader, and handover rules for queued
readings. It closed some of these cases but not all, and was much harder to reason about. Idempotent writes
replaced it.

**A browser that does not read must not hold up the others.** SignalR writes each update to every connection
at once, but its broadcast to everyone completes only when the slowest write does. The broadcaster now waits for
a broadcast at most one interval, 500 ms; alert pushes wait at most a second. A frozen connection's write
finishes or fails by itself, and SignalR closes such a connection after its 10-second send timeout.

## Consequences

- An instance that goes down takes only its own browsers with it. They reconnect to another instance through the
  load balancer and take a fresh snapshot.
- The live view does not depend on the database, Redis or the leader, only on the MQTT broker.
- Storing a batch costs a staging copy and a unique-index check. At 2,100 readings a second this is a fraction
  of a core.
- Every instance receives every reading. That is cheap at this scale. A plant with tens of thousands of
  machines would partition the telemetry instead.
- Readings that arrive while no instance can write are queued up to the queue's limit (100,000 readings, about
  48 seconds at 2,100 a second) and written afterwards; beyond that they are dropped and counted.
- Garnet's newest release, 2.2.14, depends on System.Text.Json 11.0.0, which has two known high-severity
  advisories; the build treats such warnings as errors. 2.2.12, the last release on the .NET 10 libraries, is
  used instead.
- The numbers, and what happened in each failure drill, are in [load-testing.md](../load-testing.md).
