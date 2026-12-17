# 1. MQTT in, throttled SignalR deltas out

Date: 2026-12-17 · Status: accepted

## Context

Machines on a real floor talk to PLCs and gateways, which usually publish over MQTT. Browsers cannot
speak MQTT over TCP, and 210 machines each reporting once a second is 210 messages a second: too many to
forward to every browser one by one, and far more often than a person can see a change.

## Decision

- Machines (the simulator) publish to an MQTT broker, one topic per machine:
  `millpulse/telemetry/{section}/{machine}`, QoS 0. Losing a reading is acceptable; the next one comes a
  second later.
- Demo commands go the other way on `millpulse/commands/simulator` with QoS 1, because a lost command
  would be visible to the person who clicked.
- The API keeps the state of the floor in memory and sends browsers a delta over SignalR every 500 ms,
  containing only machines whose state, efficiency, speed or breaks changed noticeably, plus each
  machine at least every 5 seconds as a heartbeat. A new or reconnected client first asks for a full
  snapshot.

## Consequences

- Browser traffic depends on how much changes, not on how many readings arrive: a quiet floor sends a few
  machines per delta.
- A change reaches the screen in at most about 1.5 seconds (1 s reading interval plus 0.5 s delta).
- The in-memory state is per API instance. Running more than one instance needs a SignalR backplane and
  a shared subscription (phase 5).
