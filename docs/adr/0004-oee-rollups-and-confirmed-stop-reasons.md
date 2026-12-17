# 4. OEE from summed times, rolled up in SQL, with stop reasons confirmed by operators

Date: 2026-12-17 · Status: accepted

## Context

Phase 2 adds OEE per machine, section, hour and shift, a downtime breakdown by reason, and an Excel
export. Raw telemetry is about 18 million rows a day, so a shift report cannot be computed from raw
readings on every request. The stop code a machine reports is also only its own guess: on a real floor
a breakdown often shows a generic code, and a loss analysis is only as good as its reasons.

## Decision

**OEE time model.** OEE follows the standard loss model, in time:

| Time | How it is measured |
|---|---|
| Planned time | seconds the machine reported (one reading a second) |
| Run time | seconds it was running |
| Net run time | output ÷ rated output per second |
| Fully productive time | good output (output − waste) ÷ rated output per second |

Availability = run ÷ planned, performance = net run ÷ run, quality = fully productive ÷ net run, and
OEE = fully productive ÷ planned, which equals A × P × Q. A section, an hour or a shift **sums the times**
and divides once; it never averages percentages, so a machine weighs as much as the time it ran.
Performance and quality are left empty (not 0 % or 100 %) when there was no run time or no output.
Planned stops such as doffing count as availability loss for now; there is no production schedule yet.

**Rollups in SQL.** A background job rolls telemetry up into `machine_minutes` (one row per machine per
minute, using `date_bin` and `count(*) FILTER (...)`), then into `machine_shifts`. Every write is an
upsert, so rolling up any range again gives the same rows. The job keeps a watermark in `job_watermarks`:
every 30 seconds it rolls up from the watermark minus 3 minutes (to pick up late readings) to one minute
ago, in one-hour chunks, and after a long outage it catches up at most 3 days. Minute rows are kept for
14 days; shift rows are kept.

Rejected: computing OEE in memory from the live stream (lost on restart and impossible to recompute),
and TimescaleDB continuous aggregates (an extension the local PostgreSQL does not have, and a tie to
one vendor for a job that plain SQL does well).

**Stops as events, reasons confirmed by people.** The API turns each machine's state changes into
`downtime_events` (start, end, state and the code the machine reported). A partial unique index allows
one open event per machine, and on startup any event left open is closed at the machine's last reading.
Operators confirm or correct the reason on a phone page; reports use the confirmed reason when there is
one. Only breakdowns longer than a minute ask for a reason. Power cuts, planned stops and short stops do
not, which keeps the operator's list short. The report shows how much of that time has a confirmed
reason, so a supervisor knows how far to trust the downtime breakdown.

## Consequences

- A shift report reads about 210 shift rows, the shift's stop events and an hourly aggregate of the
  minute rows. It stays fast however long the plant has been running.
- Reports trail the live floor by up to about 90 seconds (one minute of lateness plus the job interval).
- An integration test rolls the same range up twice and checks that the numbers do not change.
- "One reading is one second" holds for the simulator. Real PLC data arriving at irregular intervals
  would need durations from the gap to the next reading.
- The operator page has no sign-in until phase 6: anyone who can reach it can confirm a reason. The
  endpoint is rate limited to 120 requests a minute per address.
