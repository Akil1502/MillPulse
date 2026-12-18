# 5. Alert rules on the live floor, with work orders that close the loop

Date: 2026-12-17 · Status: accepted

## Context

Phase 3 adds alerts, an alert feed with acknowledge and escalate, maintenance work orders, and MTBF and MTTR
per machine. The rules must react within seconds, must not flood people with alerts that flicker on and off
around a limit, and must survive an API restart without closing and reopening every alert. On a real floor
the payoff of an alert is the repair it leads to, so the demo should show that loop too, not just a list of
warnings.

## Decision

**Rules run on the live state, in memory.** An `AlertEngine` in the core library evaluates four rules
every 5 seconds against the same in-memory floor state the dashboard shows. It needs no extra database
reads, and the logic is unit tested without I/O:

| Rule | Subject | Raised when | Held for |
|---|---|---|---|
| Motor temperature | machine | 10 °C above the machine kind's normal running temperature (critical at 25 °C) | 20 s |
| Repeated stops | machine | 3 breakdowns in 30 minutes (critical at 5); power cuts and planned stops do not count | at once |
| Humidity | section | 5 points away from the set point (critical at 10) | 30 s |
| End breaks | section | 1.25× the normal rate among running machines (critical at 1.6×) | 1 min |

Each rule must hold for its time before it raises an alert, and clears only well inside its limit (for
example below 6 °C over normal, not just below 10 °C) and only once that has held as long. While an alert
is open its severity can rise but does not fall. A rule that cannot be judged keeps its last answer: a
motor that has tripped and cooled down keeps its temperature alert until it runs normally again. End
breaks are judged only where they are frequent enough to measure, which in practice means ring spinning
and winding. The rate on a single draw frame is too noisy to judge.

**Alerts are rows with a lifecycle.** The alert service turns the engine's conditions into rows: a new
condition raises an alert, a continuing one updates its reading, a cleared one resolves it. A partial unique
index allows one open alert per rule and subject. People acknowledge an alert (someone is on it) or
escalate it (the supervisor should know). An alert nobody acknowledges within 10 minutes escalates by
itself. For 90 seconds after a restart, alerts are raised but not resolved: the engine has no history yet,
and an alert left open by the previous run should not close just because its condition has not been seen
again. Every change is pushed to the browsers over the existing SignalR hub, and the open alerts come with
the snapshot a browser takes when it connects.

**Work orders close the loop.** A work order can be raised from an alert or from a machine, then started
and completed. In the simulation, a motor fault heats the motor for several minutes before the overload
trips it. Completing the machine's work order is what repairs it; if nobody does, the machine comes back
after 30 minutes.

**Reliability from the data already kept.** A failure is a stop whose reason, as confirmed by an operator,
or else as reported, is mechanical or electrical. Waiting for material, quality stops, power cuts and
planned stops say nothing about a machine's own reliability. MTBF is running hours (from the shift
rollups) per failure. MTTR is the average length of the failures that have ended. The maintenance page
also shows how long alerts waited to be acknowledged.

## Consequences

- Alerts appear within seconds and do not flicker; the hold times add a short delay before the first alert.
- The engine's state is in memory, so after a restart the hold timers and trends start again. The warm-up
  period keeps open alerts open meanwhile.
- With several API instances (phase 5), each would evaluate the rules. The unique index stops duplicate
  alerts, but the evaluation should move to one instance or to a leader before then.
- Anyone who can reach the API can acknowledge alerts and complete work orders until sign-in arrives in
  phase 6. These actions are rate limited per address.
