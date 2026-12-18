# Load tests and failure drills

Phase 5 ran MillPulse at ten times its normal size, behind two API instances, with hundreds of dashboards
connected. It then broke parts of it on purpose. This page gives the numbers, the three problems the tests
found, and how each was fixed. The design is in [decision record 7](adr/0007-scaling-out-the-api.md).

## Setup

- **Machine:** one desktop: Intel Core i5-14400 (10 cores, 16 threads), 16 GB RAM, Windows 11. Everything ran
  on it: PostgreSQL 18, the MQTT broker, the cache, the API instances, the simulator and the load tool. All
  traffic went over localhost, so the latencies below include no real network.
- **Builds:** Release builds in the Production environment.
- **Floor:** 2,100 machines, the demo mill with every section ten times as long (`Plant:Scale=10`). Each reports
  once a second, so 2,100 readings a second, all stored.
- **Dashboards:** simulated by `tools/MillPulse.LoadTest`. Each connects to the SignalR hub with WebSockets as
  the browser does, takes a snapshot, then counts the updates pushed twice a second. Clients are spread
  evenly over the API instances.
- **Latency:** the time from the server stamping an update to a dashboard receiving it. The tool and the server
  share one clock.
- **Timing:** each run measured for 120 seconds after a 45-second warm-up; connections opened at 50 a second.

`./scripts/load-test.ps1` starts all of this, runs the tool and stops everything again (see the end of this
page).

## Results

| Run | Dashboards | Instances | Updates delivered | p50 | p95 | p99 | Max | Gaps over 2 s | CPU per instance | Memory per instance |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Before tuning | 500 | 2 | 100.0 % | 33.7 ms | 107.2 ms | 122.8 ms | 187 ms | 0 | 0.24 cores | 287 MB |
| After tuning, final build | 500 | 2 | 99.9 % | 6.6 ms | 17.5 ms | 35.4 ms | 334 ms | 0 | 0.21 cores | 279 MB |
| One instance | 500 | 1 | 100.0 % | 8.1 ms | 41.7 ms | 58.6 ms | 150 ms | 0 | 0.28 cores | 306 MB |
| Headroom | 1,000 | 2 | 100.0 % | 9.5 ms | 40.6 ms | 63.7 ms | 98 ms | 0 | 0.30 cores | 304 MB |

In every run, all 2,100 readings a second were stored and none were dropped.

How to read the table:

- **Updates delivered** is the share of the updates a dashboard should have received in the time it was
  connected.
- **CPU and memory** are averages over the instances. CPU is in cores, so 0.21 means a fifth of one of the
  machine's 16 threads.
- **Variance:** on a shared desktop, runs vary. The same configuration measured a p95 between 17 and 42 ms.
- **Update size:** after tuning, an update carries about 111 machines in 20.6 KB of JSON, about 41 KB a second
  per dashboard. Before tuning it was 399 machines and 74 KB.
- **Load tool:** at 500 dashboards the tool itself used 0.25 cores; at 1,000 it used 0.63.

## What the tests found

### 1. Updates were almost four times larger than needed

Each update is meant to carry only the machines that changed noticeably. In the first runs it carried 399 of
2,100, 74 KB each, so 500 dashboards drew 37 MB a second. Two settings were sending what nobody needed:

- **The heartbeat** re-sent every machine every 5 seconds, changed or not. A fifth of the floor went out in
  every update.
- **The speed threshold** sent a machine again when its speed moved 1% of rated. The simulated controllers'
  readings wander about 1% either way, so jitter alone kept passing it.

**Fix.** The heartbeat is now 60 seconds and the speed threshold 2.5% of rated. Changes are measured against
what was last sent, so small drifts add up and are still sent. Updates fell to 111 machines and 20.6 KB.
In the run straight after the change, latency at the 95th percentile fell from 107 ms to 42 ms, and CPU by about
a third.

### 2. Killing the leader lost 2 seconds of readings

One instance, the leader, stores the readings. When it was killed, the other instance took over 1.7 seconds
later, and the readings the dead leader had received but not yet written were gone. Counting stored readings
in 5-second buckets showed a hole of 4,200 readings: 2 seconds of the whole floor.

Coordinating the two instances more tightly, with fencing tokens and handovers, was tried first. It closed
some cases but not all, and the code got hard to reason about.

**Fix.** Make writes idempotent instead:

- PostgreSQL now has a unique index on (machine, time), and a batch is copied into a staging table and
  inserted with `ON CONFLICT DO NOTHING`. Writing a reading twice stores it once.
- Every instance keeps the last 15 seconds of readings. An instance that takes over re-writes them; whatever is
  already stored is skipped.
- A leader that loses its connection keeps its queue and writes it when the database is back, whether or not it
  still leads.

After the fix, killing the leader left no hole: every 5-second bucket held all 10,500 readings, with no
duplicates. The takeover that time took 4.9 seconds. The new leader re-wrote 31,500 readings: 21,000 were
skipped as already stored, and the other 10,500 filled the gap.

### 3. One frozen dashboard stalled everyone on its instance

A dashboard that stays connected but stops reading looks like a tab that has hung, or a phone on a dead-slow
link. The drill connected four of them, which kept sending pings so the server would not time them out.

Once a frozen dashboard's network buffers filled, the broadcaster waited for its write. All other dashboards on
that instance then received nothing until SignalR's 10-second send timeout closed the frozen connection. Every
one of the 200 healthy dashboards saw a gap of over 2 seconds, and 5.8% of updates never arrived.

SignalR writes to every connection at once, so healthy dashboards already had their copy. Only the wait was
wrong.

**Fix.** A broadcast now waits at most one broadcast interval (500 ms), then moves on. A slow write finishes or
fails by itself. Alert pushes, which an HTTP request (for example acknowledging an alert) waits on, wait at most
a second. With the fix, the same drill delivered 100% of updates with no gaps, and p99 was 15 ms. SignalR still
closed the frozen connections after its timeout.

### Also: the first runs measured the load tool

In the first run, latency climbed to almost 2 seconds. The load tool was the bottleneck: it parsed every
machine of every update, 1,000 updates a second of 400 machines each. It now only counts them, and measures
the update size on the server instead. Its own CPU use is part of every report.

## Failure drills

All on 2,100 machines and two API instances, with 200 dashboards connected and the final build unless noted.

| Drill | What happened to the dashboards | What happened to the data |
|---|---|---|
| MQTT broker stopped for 15 s | Updates kept arriving: 100% delivered, no gaps. Machines showed as offline after 10 s without readings. | Both API instances and the simulator reconnected by themselves; nearly all of the floor reported again within about 2.5 s of the restart. Readings from those 15 s were never sent, because the simulator, like most gateways, does not buffer. |
| Database stopped for 30 s | Unaffected: 100% delivered, no gaps, p99 13 ms. The live view does not use the database. | The leader kept queueing (44,100 readings after 15 s) and wrote the backlog within a second of the database returning. Every second of the outage was stored once: 10,500 readings in each 5-second bucket, none twice. |
| Leader killed | Its 100 dashboards reconnected to the other instance in 0.3 s; 100% delivered, no gaps (measured on an earlier build; reconnecting has not changed since). | Took over in 1.7 s on the earlier build and 4.9 s on the final one. Before the fix, 2 s of readings were lost; after it, none (see above). |
| Cache stopped | Live updates unaffected: they do not go through the cache. | An alert raised on the leader reached the other instance 9.2 s later, from its 15-second refresh. With the cache back, an acknowledgement on one instance reached the other in 0.28 s. |
| 4 frozen dashboards | Before the fix, every healthy dashboard had a gap of over 2 s. After it, 100% delivered, no gaps. | Not affected. |

The same failover was also tried in a browser, with the AppHost running two replicas behind Aspire's proxy.
Stopping the replica the page was connected to moved it to the other one by itself, and the survivor became
the leader.

## Limits of these tests

- **One machine.** Everything shared one desktop, so the numbers show contention, not network latency. Across
  machines, latency would add each dashboard's network round trip.
- **Not browsers.** The dashboards are .NET clients. They receive the same messages a browser does, but do not
  render them.
- **Bandwidth.** About 41 KB a second per dashboard is fine on a LAN, but heavy on mobile data. The next step
  would be SignalR's MessagePack protocol, or WebSocket compression.
- **Every instance receives every reading.** This keeps each instance's live view independent. At 2,100
  readings a second it costs little; a plant with tens of thousands of machines would partition the telemetry
  instead.
- **Not tested:** PostgreSQL failing over to a replica, network partitions between machines, and TLS.

## Running it yourself

```powershell
# 2,100 machines, two API instances, 500 dashboards for two minutes; writes a Markdown report.
./scripts/load-test.ps1 -Clients 500 -Scale 10 -Instances 2 -Duration 120 -Report load-test.md

# Leave the system running for drills, then stop or start one part at a time.
./scripts/load-test.ps1 -Mode Start -Scale 10 -Instances 2
./scripts/load-test.ps1 -Mode StopPart -Part broker -Scale 10 -Instances 2
./scripts/load-test.ps1 -Mode StartPart -Part broker -Scale 10 -Instances 2
dotnet tools/MillPulse.LoadTest/bin/Release/net10.0/MillPulse.LoadTest.dll --api http://localhost:5180,http://localhost:5181 --clients 200 --slow 4 --duration 120
./scripts/load-test.ps1 -Mode Stop
```

The load test uses a database of its own, `millpulse_load_<scale>`, so it does not touch the demo's data. Since
phase 6 every request needs sign-in: the script switches demo accounts on for its API instances, and the tool
signs in once as the demo manager and shares that cookie with every dashboard on every instance.
Every API instance reports what it has received, stored, dropped and skipped as duplicates at
`/api/diagnostics`. Each response names the instance that sent it in the `X-MillPulse-Instance` header.

The plan named k6 for these tests. They use a small .NET tool instead: k6 has no SignalR client, and the tests
needed latency against the server's clock and each instance's own figures.
