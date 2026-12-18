# 6. Replay from minute rollups and stop events, played in the browser

Date: 2026-12-18 · Status: accepted

## Context

Phase 4 replays any past shift on the floor map, with a timeline to scrub through it at 1× to 60×, and
compares two shifts side by side. Raw telemetry is the obvious source, but a shift is about six million
rows, and raw telemetry is kept for only three days. Scrubbing should feel instant, and a replay should look
exactly like the live floor, so that people learn one screen.

## Decision

**Source: the data already kept for reports.** A replay is built from three things:

- the minute rollups, kept for two weeks;
- the stop events, accurate to the second;
- the alerts, with the times they were raised, acknowledged, escalated and resolved.

The minute rollups now also keep each minute's hottest motor reading and average room humidity, so an
overheating motor shows in a replay.

**One request per shift, played in the browser.** `GET /api/replay` returns, for every machine, arrays with
one entry per minute: efficiency in thousandths, breaks and temperature. It also returns section humidity per
minute, every stop in seconds from the start of the shift, and the alerts. A full shift is about 1.2 MB of
JSON; with Brotli at its fastest level it is about 60 KB. Response compression is therefore on for the API.
Its responses carry no secrets, such as tokens or session data, so compressing them over HTTPS exposes
nothing; this should be looked at again when sign-in arrives. After that one request, playing, pausing and
scrubbing need nothing more from the server.

**Same screen as live.** A `ReplayEngine` in the browser turns the arrays into the same machine snapshots and
plant totals the live feed delivers. The live floor and the replay share the code that builds sections and
tiles, so the same components draw both. A machine whose state has not changed keeps the same snapshot object
between frames, so only changed tiles re-render, as on the live floor.

**What a replay can and cannot say:**

- Machine states change to the second, from the stop events. Efficiency and temperature change by the minute.
  Breaks per hour are a 10-minute rolling figure, like the live floor's. Speed is not kept per minute, so a
  replay shows efficiency instead.
- Stop reasons are the ones operators confirmed, so a replay shows the history as it is best known now.
- Alerts appear as they stood at the moment being replayed: acknowledged or escalated only if that had
  happened by then. An alert keeps only its latest reading and its highest severity; if that reading came
  later than the moment, it is labelled "Later reading" rather than passed off as the reading at the time.

**Comparing needs no new API.** The compare page loads two shift reports and shows the change in each figure,
OEE hour by hour as two lines, sections as a dumbbell chart, and minutes stopped by reason as paired bars.

## Consequences

- Any shift of the last two weeks can be replayed; raw telemetry would have allowed only three days.
- Minutes rolled up before this change have no temperature or humidity; a replay shows a dash for them.
- The replay of a running shift ends at the last rolled-up minute, about a minute and a half behind live.
- The payload grows with the number of machines. At the 2,000 machines of the phase 5 load test it would be
  about 12 MB raw, so it would then be split into hours, fetched ahead of the playhead.
