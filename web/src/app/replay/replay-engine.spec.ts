import { describe, expect, it } from 'vitest';
import { FloorLayout, ReplayData } from '../core/models';
import { alert } from '../testing/fixtures';
import { ReplayEngine } from './replay-engine';

const layout: FloorLayout = {
  plantName: 'Demo Spinning Mill',
  timeZone: 'Asia/Kolkata',
  sections: [
    {
      id: 1, code: 'RA', name: 'Ring Spinning A', kind: 'ringFrame', kindLabel: 'Ring frame', columns: 2,
      speedLabel: 'Spindle speed', speedUnit: 'rpm', breaksLabel: 'End breaks',
      machines: [
        { id: 1, code: 'RA-01', position: 1, ratedSpeed: 19000, ratedOutputKgPerHour: 26 },
        { id: 2, code: 'RA-02', position: 2, ratedSpeed: 19000, ratedOutputKgPerHour: 26 },
      ],
    },
  ],
};

// 20 minutes. RA-01 runs at 90% except a breakdown from 5:00 to 7:30; RA-02 reports nothing for the first 3 minutes.
const data: ReplayData = {
  date: '2026-12-17',
  shift: 'B',
  start: '2026-12-17T08:30:00Z',
  end: '2026-12-17T16:30:00Z',
  dataUntil: '2026-12-17T08:50:00Z',
  minutes: 20,
  inProgress: false,
  hasData: true,
  machines: [
    {
      id: 1,
      efficiency: Array.from({ length: 20 }, (_, m) => (m === 5 || m === 6 ? 0 : m === 7 ? 450 : 900)),
      breaks: Array.from({ length: 20 }, (_, m) => (m % 2 === 0 ? 1 : 0)),
      temperatureC: Array.from({ length: 20 }, (_, m) => (m === 3 ? null : 44 + m)),
    },
    {
      id: 2,
      efficiency: Array.from({ length: 20 }, (_, m) => (m < 3 ? null : 950)),
      breaks: new Array(20).fill(0),
      temperatureC: new Array(20).fill(45),
    },
  ],
  sections: [{ code: 'RA', humidityPct: new Array(20).fill(56.5) }],
  stops: [{ machineId: 1, start: 300, end: 450, state: 'stopped', code: 'mechanical' }],
  alerts: [
    alert(9, {
      machineId: 1,
      raisedAt: '2026-12-17T08:34:00Z',
      updatedAt: '2026-12-17T08:34:00Z',
      acknowledgedAt: '2026-12-17T08:36:00Z',
      resolvedAt: '2026-12-17T08:40:00Z',
      workOrderId: 3,
      workOrderStatus: 'done',
    }),
  ],
};

describe('ReplayEngine', () => {
  const engine = () => new ReplayEngine(layout, data);

  it('replays the minutes that were rolled up', () => {
    const replay = engine();

    expect(replay.duration).toBe(1200);
    expect(replay.clock(60)).toBe(Date.parse('2026-12-17T08:31:00Z'));
  });

  it('shows a machine stopped for exactly the seconds of its stop, and since when', () => {
    const replay = engine();

    expect(replay.frameAt(299).machines.get(1)?.state).toBe('running');
    const stopped = replay.frameAt(300).machines.get(1)!;
    expect(stopped.state).toBe('stopped');
    expect(stopped.stopCode).toBe('mechanical');
    expect(stopped.stateSince).toBe('2026-12-17T08:35:00.000Z');
    const back = replay.frameAt(451).machines.get(1)!;
    expect(back.state).toBe('running');
    expect(back.stateSince).toBe('2026-12-17T08:37:30.000Z');
  });

  it('shows minutes without data as offline', () => {
    const replay = engine();

    expect(replay.frameAt(120).machines.get(2)?.state).toBe('offline');
    const first = replay.frameAt(200).machines.get(2)!;
    expect(first.state).toBe('running');
    expect(first.stateSince).toBe('2026-12-17T08:33:00.000Z');
  });

  it('takes efficiency per minute, breaks over ten minutes and carries a missing temperature forward', () => {
    const replay = engine();

    const machine = replay.frameAt(3 * 60 + 30).machines.get(1)!;
    expect(machine.efficiency).toBe(0.9);
    // Minutes 0-3 have breaks in minutes 0 and 2: 2 breaks in 4 minutes is 30 an hour.
    expect(machine.breaksPerHour).toBe(30);
    expect(machine.temperatureC).toBe(46);
    expect(machine.humidityPct).toBe(56.5);
  });

  it('adds up the plant totals the live floor shows', () => {
    const totals = engine().frameAt(4 * 60).totals;

    expect(totals).toMatchObject({ running: 2, stopped: 0, offline: 0, shiftName: 'B', at: '2026-12-17T08:34:00.000Z' });
    expect(totals.efficiency).toBeCloseTo(0.925);
    expect(totals.yarnKgPerHour).toBeCloseTo(0.9 * 26 + 0.95 * 26, 1);
    // Four minutes of RA-01 at 90% and one of RA-02 at 95%.
    expect(totals.shiftYarnKg).toBeCloseTo((4 * 0.9 * 26 + 0.95 * 26) / 60, 1);
  });

  it('keeps the same snapshot object while nothing about the machine changes', () => {
    const replay = engine();

    const a = replay.frameAt(610).machines.get(1);
    const b = replay.frameAt(650).machines.get(1);
    const c = replay.frameAt(670).machines.get(1);

    expect(b).toBe(a);
    expect(c).not.toBe(a);
  });

  it('shows alerts as they stood at the time', () => {
    const replay = engine();

    expect(replay.alertsAt(3 * 60)).toEqual([]);
    const raised = replay.alertsAt(5 * 60);
    expect(raised).toHaveLength(1);
    expect(raised[0].acknowledgedAt).toBeNull();
    expect(raised[0].workOrderId).toBeNull();
    expect(raised[0].message).toBe('Motor at 57.0 °C, 12.0 °C above normal.');
    expect(replay.alertsAt(7 * 60)[0].acknowledgedAt).toBe('2026-12-17T08:36:00Z');
    expect(replay.alertsAt(10 * 60)).toEqual([]);
    expect(replay.alertMarks().map((m) => m.seconds)).toEqual([240]);
  });

  it('marks an alert reading taken after the moment being replayed', () => {
    const replay = new ReplayEngine(layout, {
      ...data,
      alerts: [alert(9, { raisedAt: '2026-12-17T08:34:00Z', updatedAt: '2026-12-17T08:39:00Z' })],
    });

    expect(replay.alertsAt(5 * 60)[0].message).toBe('Later reading: Motor at 57.0 °C, 12.0 °C above normal.');
    expect(replay.alertsAt(9 * 60)[0].message).toBe('Motor at 57.0 °C, 12.0 °C above normal.');
  });

  it('counts machines broken down in each minute for the timeline', () => {
    const replay = engine();

    expect(replay.breakdownsPerMinute.slice(4, 9)).toEqual([0, 1, 1, 0.5, 0]);
    expect(replay.noData.slice(0, 4)).toEqual([false, false, false, false]);
  });

  it('leaves temperature unknown for minutes rolled up before it was kept', () => {
    const replay = new ReplayEngine(layout, {
      ...data,
      machines: data.machines.map((m) => ({ ...m, temperatureC: new Array(20).fill(null) })),
    });

    expect(replay.frameAt(60).machines.get(1)?.temperatureC).toBeNaN();
  });
});
