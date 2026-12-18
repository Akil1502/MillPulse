import { Alert, FloorLayout, FloorTotals, MachineLayout, MachineSnapshot, MachineState, ReplayData, ReplayStop, StopCode } from '../core/models';
import { sortAlerts } from '../floor/floor-view';

/** Breaks per hour are averaged over this many minutes, like the live floor's 10-minute average. */
const BREAKS_WINDOW_MINUTES = 10;

interface Track {
  layout: MachineLayout;
  sectionCode: string;
  isRing: boolean;
  efficiency: (number | null)[];
  /** Hottest reading, carried forward over minutes without one. */
  temperature: number[];
  /** Breaks and minutes with data, as prefix sums for rolling windows. */
  breaksPrefix: number[];
  dataPrefix: number[];
  /** For each minute, the first minute of the run of minutes with (or without) data it belongs to. */
  runStart: number[];
  stops: ReplayStop[];
}

export interface ReplayFrame {
  machines: ReadonlyMap<number, MachineSnapshot>;
  totals: FloorTotals;
}

/**
 * Turns a shift's replay data into the floor as it was at any second: the same machine snapshots and plant totals
 * the live floor shows, so the same components draw both. A machine whose state has not changed keeps the same
 * snapshot object between frames, so only the tiles that changed re-render.
 */
export class ReplayEngine {
  readonly minutes: number;
  /** Seconds that can be replayed. */
  readonly duration: number;
  readonly startMs: number;
  /** Average number of machines broken down in each minute, for the timeline. */
  readonly breakdownsPerMinute: number[];
  /** Minutes in which no machine reported anything. */
  readonly noData: boolean[];

  private readonly tracks: Track[];
  private readonly humidity = new Map<string, number[]>();
  private readonly ringKgPerMinute: number[];
  private readonly ringKgPrefix: number[];
  private readonly alerts: Alert[];
  private readonly cache = new Map<number, MachineSnapshot>();

  constructor(
    layout: FloorLayout,
    private readonly data: ReplayData,
  ) {
    this.minutes = data.minutes;
    this.duration = data.minutes * 60;
    this.startMs = Date.parse(data.start);
    this.alerts = data.alerts;

    const stopsByMachine = new Map<number, ReplayStop[]>();
    for (const stop of data.stops) {
      stopsByMachine.set(stop.machineId, [...(stopsByMachine.get(stop.machineId) ?? []), stop]);
    }
    const replayById = new Map(data.machines.map((m) => [m.id, m]));

    this.tracks = [];
    for (const section of layout.sections) {
      for (const machine of section.machines) {
        const replay = replayById.get(machine.id);
        const efficiency = replay?.efficiency ?? new Array<number | null>(this.minutes).fill(null);
        this.tracks.push({
          layout: machine,
          sectionCode: section.code,
          isRing: section.kind === 'ringFrame',
          efficiency,
          temperature: carryForward(replay?.temperatureC ?? [], this.minutes),
          breaksPrefix: prefix(replay?.breaks ?? [], this.minutes),
          dataPrefix: prefix(efficiency.map((e) => (e === null ? 0 : 1)), this.minutes),
          runStart: runStarts(efficiency),
          stops: (stopsByMachine.get(machine.id) ?? []).sort((a, b) => a.start - b.start),
        });
      }
    }
    for (const section of data.sections) {
      this.humidity.set(section.code, carryForward(section.humidityPct, this.minutes));
    }

    this.ringKgPerMinute = new Array(this.minutes).fill(0);
    for (const track of this.tracks.filter((t) => t.isRing)) {
      track.efficiency.forEach((e, m) => {
        this.ringKgPerMinute[m] += ((e ?? 0) / 1000) * (track.layout.ratedOutputKgPerHour / 60);
      });
    }
    this.ringKgPrefix = prefix(this.ringKgPerMinute, this.minutes);

    this.breakdownsPerMinute = new Array(this.minutes).fill(0);
    for (const stop of data.stops) {
      if (stop.state === 'stopped') {
        spread(stop.start, stop.end ?? this.duration, this.breakdownsPerMinute);
      }
    }
    this.noData = Array.from({ length: this.minutes }, (_, m) => this.tracks.every((t) => t.efficiency[m] === null));
  }

  /** Epoch milliseconds of a position in the replay. */
  clock(seconds: number): number {
    return this.startMs + seconds * 1000;
  }

  frameAt(seconds: number): ReplayFrame {
    const t = Math.min(Math.max(0, seconds), Math.max(0, this.duration - 0.001));
    const minute = Math.min(this.minutes - 1, Math.floor(t / 60));
    const machines = new Map<number, MachineSnapshot>();
    let running = 0;
    let idle = 0;
    let stopped = 0;
    let offline = 0;
    let efficiencySum = 0;
    let yarnKgPerHour = 0;

    for (const track of this.tracks) {
      const snapshot = this.snapshot(track, t, minute);
      machines.set(snapshot.id, snapshot);
      switch (snapshot.state) {
        case 'running':
          running++;
          break;
        case 'idle':
          idle++;
          break;
        case 'stopped':
          stopped++;
          break;
        default:
          offline++;
          continue;
      }
      efficiencySum += snapshot.efficiency;
      if (track.isRing) {
        yarnKgPerHour += snapshot.efficiency * track.layout.ratedOutputKgPerHour;
      }
    }

    const reporting = running + idle + stopped;
    const minuteFraction = t / 60 - minute;
    return {
      machines,
      totals: {
        at: new Date(this.clock(t)).toISOString(),
        running,
        idle,
        stopped,
        offline,
        efficiency: reporting > 0 ? efficiencySum / reporting : 0,
        yarnKgPerHour: Math.round(yarnKgPerHour * 10) / 10,
        shiftName: this.data.shift,
        shiftStart: this.data.start,
        shiftEnd: this.data.end,
        shiftYarnKg:
          Math.round(((this.ringKgPrefix[minute] ?? 0) + (this.ringKgPerMinute[minute] ?? 0) * minuteFraction) * 10) / 10,
      },
    };
  }

  /** The alerts open at a position, as they stood then: acknowledged or escalated only if that had happened. */
  alertsAt(seconds: number): Alert[] {
    const at = this.clock(seconds);
    const open = this.alerts
      .filter((a) => Date.parse(a.raisedAt) <= at && (a.resolvedAt === null || Date.parse(a.resolvedAt) > at))
      .map((a) => {
        const acknowledged = a.acknowledgedAt !== null && Date.parse(a.acknowledgedAt) <= at;
        const escalated = a.escalatedAt !== null && Date.parse(a.escalatedAt) <= at;
        // An alert keeps only its latest reading; if that came after this moment, say so rather than pass it off as then.
        const later = Date.parse(a.updatedAt) > at;
        return {
          ...a,
          message: later ? `Later reading: ${a.message}` : a.message,
          acknowledgedAt: acknowledged ? a.acknowledgedAt : null,
          escalatedAt: escalated ? a.escalatedAt : null,
          autoEscalated: escalated && a.autoEscalated,
          resolvedAt: null,
          workOrderId: null,
          workOrderStatus: null,
        };
      });
    return sortAlerts(open);
  }

  /** Seconds into the replay of each alert being raised, for marks on the timeline. */
  alertMarks(): { seconds: number; alert: Alert }[] {
    return this.alerts
      .map((alert) => ({ seconds: (Date.parse(alert.raisedAt) - this.startMs) / 1000, alert }))
      .filter((mark) => mark.seconds >= 0 && mark.seconds <= this.duration);
  }

  private snapshot(track: Track, t: number, minute: number): MachineSnapshot {
    const efficiency = track.efficiency[minute];
    let state: MachineState = 'running';
    let stopCode: StopCode = 'none';
    let sinceSeconds = track.runStart[minute] * 60;

    if (efficiency === null) {
      state = 'offline';
    } else {
      const stop = lastStopStartedBy(track.stops, t);
      if (stop && (stop.end === null || stop.end > t)) {
        state = stop.state;
        stopCode = stop.code;
        sinceSeconds = stop.start;
      } else if (stop?.end != null) {
        sinceSeconds = Math.max(sinceSeconds, stop.end);
      }
    }

    const windowStart = Math.max(0, minute - BREAKS_WINDOW_MINUTES + 1);
    const breaks = track.breaksPrefix[minute + 1] - track.breaksPrefix[windowStart];
    const dataMinutes = track.dataPrefix[minute + 1] - track.dataPrefix[windowStart];
    const next: MachineSnapshot = {
      id: track.layout.id,
      state,
      stopCode,
      stateSince: new Date(this.clock(sinceSeconds)).toISOString(),
      // The rollups keep output, not speed; the replay shows efficiency instead.
      speed: 0,
      efficiency: (efficiency ?? 0) / 1000,
      breaksPerHour: dataMinutes > 0 ? Math.round((breaks / dataMinutes) * 60 * 10) / 10 : 0,
      temperatureC: track.temperature[minute] ?? NaN,
      humidityPct: this.humidity.get(track.sectionCode)?.[minute] ?? NaN,
    };

    const previous = this.cache.get(next.id);
    if (previous && sameSnapshot(previous, next)) {
      return previous;
    }
    this.cache.set(next.id, next);
    return next;
  }
}

function sameSnapshot(a: MachineSnapshot, b: MachineSnapshot): boolean {
  return (
    a.state === b.state &&
    a.stopCode === b.stopCode &&
    a.stateSince === b.stateSince &&
    a.efficiency === b.efficiency &&
    a.breaksPerHour === b.breaksPerHour &&
    Object.is(a.temperatureC, b.temperatureC) &&
    Object.is(a.humidityPct, b.humidityPct)
  );
}

/** The last stop that started at or before t (stops sorted by start). */
function lastStopStartedBy(stops: ReplayStop[], t: number): ReplayStop | undefined {
  let low = 0;
  let high = stops.length - 1;
  let found: ReplayStop | undefined;
  while (low <= high) {
    const mid = (low + high) >> 1;
    if (stops[mid].start <= t) {
      found = stops[mid];
      low = mid + 1;
    } else {
      high = mid - 1;
    }
  }
  return found;
}

function prefix(values: readonly (number | null)[], length: number): number[] {
  const sums = new Array<number>(length + 1).fill(0);
  for (let i = 0; i < length; i++) {
    sums[i + 1] = sums[i] + (values[i] ?? 0);
  }
  return sums;
}

/**
 * Fills gaps with the last value seen, so a missing reading does not blank the display. NaN where nothing is known
 * at all, for example minutes rolled up before temperatures were kept; the drawer shows those as a dash.
 */
function carryForward(values: readonly (number | null)[], length: number): number[] {
  const filled = new Array<number>(length);
  let last = values.find((v) => v !== null) ?? NaN;
  for (let i = 0; i < length; i++) {
    last = values[i] ?? last;
    filled[i] = last;
  }
  return filled;
}

function runStarts(values: readonly (number | null)[]): number[] {
  const starts = new Array<number>(values.length);
  for (let i = 0; i < values.length; i++) {
    const sameAsBefore = i > 0 && (values[i] === null) === (values[i - 1] === null);
    starts[i] = sameAsBefore ? starts[i - 1] : i;
  }
  return starts;
}

/** Adds the part of [from, to) that falls in each minute, as a fraction of the minute. */
function spread(from: number, to: number, minutes: number[]): void {
  for (let m = Math.floor(from / 60); m < minutes.length && m * 60 < to; m++) {
    const overlap = Math.min(to, (m + 1) * 60) - Math.max(from, m * 60);
    if (overlap > 0) {
      minutes[m] += overlap / 60;
    }
  }
}
