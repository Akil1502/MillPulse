import { TestBed } from '@angular/core/testing';
import { signal } from '@angular/core';
import { of, throwError } from 'rxjs';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { FloorApi } from '../core/floor-api';
import { FloorHub, FloorHubHandlers } from '../core/floor-hub';
import { FloorLayout, FloorTotals, FloorUpdate, MachineSnapshot } from '../core/models';
import { FloorStore } from './floor-store';

const layout: FloorLayout = {
  plantName: 'Demo Spinning Mill',
  timeZone: 'Asia/Kolkata',
  sections: [
    {
      id: 1,
      code: 'RA',
      name: 'Ring Spinning A',
      kind: 'ringFrame',
      kindLabel: 'Ring frame',
      columns: 2,
      speedLabel: 'Spindle speed',
      speedUnit: 'rpm',
      breaksLabel: 'End breaks',
      machines: [
        { id: 1, code: 'RA-01', position: 1, ratedSpeed: 19000, ratedOutputKgPerHour: 26 },
        { id: 2, code: 'RA-02', position: 2, ratedSpeed: 19000, ratedOutputKgPerHour: 26 },
      ],
    },
  ],
};

function totals(at: string): FloorTotals {
  return {
    at,
    running: 1,
    idle: 0,
    stopped: 1,
    offline: 0,
    efficiency: 0.9,
    yarnKgPerHour: 24,
    shiftName: 'B',
    shiftStart: '2026-12-17T08:30:00Z',
    shiftEnd: '2026-12-17T16:30:00Z',
    shiftYarnKg: 100,
  };
}

function machine(id: number, overrides: Partial<MachineSnapshot> = {}): MachineSnapshot {
  return {
    id,
    state: 'running',
    stopCode: 'none',
    stateSince: '2026-12-17T09:00:00Z',
    speed: 18_050,
    efficiency: 0.95,
    breaksPerHour: 40,
    temperatureC: 44,
    humidityPct: 55,
    ...overrides,
  };
}

describe('FloorStore', () => {
  let store: FloorStore;
  let handlers: FloorHubHandlers;
  const api = { getLayout: vi.fn() };
  const hub = {
    status: signal('connecting'),
    connect: vi.fn(async (h: FloorHubHandlers) => {
      handlers = h;
    }),
    disconnect: vi.fn(async () => undefined),
  };

  beforeEach(async () => {
    api.getLayout.mockReturnValue(of(layout));
    TestBed.configureTestingModule({
      providers: [FloorStore, { provide: FloorApi, useValue: api }, { provide: FloorHub, useValue: hub }],
    });
    store = TestBed.inject(FloorStore);
    await store.start();
  });

  const snapshot = (): FloorUpdate => ({
    machines: [machine(1), machine(2, { state: 'stopped', stopCode: 'mechanical', speed: 0, efficiency: 0.5 })],
    totals: totals('2026-12-17T09:00:00Z'),
  });

  it('loads the layout, then connects to the live feed', () => {
    expect(store.layout()).toEqual(layout);
    expect(hub.connect).toHaveBeenCalled();
    expect(store.machineCount()).toBe(2);
  });

  it('shows machines as offline until the first snapshot arrives', () => {
    const [section] = store.sections();
    expect(section.offline).toBe(2);
    expect(section.efficiency).toBeNull();
  });

  it('counts states and averages efficiency per section', () => {
    handlers.snapshot(snapshot());

    const [section] = store.sections();
    expect(section.running).toBe(1);
    expect(section.stopped).toBe(1);
    expect(section.efficiency).toBeCloseTo(0.725);
    expect(store.totals()?.shiftName).toBe('B');
  });

  it('keeps unchanged machines as the same objects, so only changed tiles re-render', () => {
    handlers.snapshot(snapshot());
    const before = store.sections()[0].tiles;

    handlers.delta({ machines: [machine(2)], totals: totals('2026-12-17T09:00:01Z') });

    const after = store.sections()[0].tiles;
    expect(after[0].live).toBe(before[0].live);
    expect(after[1].live).not.toBe(before[1].live);
    expect(after[1].live?.state).toBe('running');
  });

  it('ignores a delta that is older than the snapshot it would update', () => {
    handlers.snapshot(snapshot());

    handlers.delta({ machines: [machine(2)], totals: totals('2026-12-17T08:59:59Z') });

    expect(store.machines().get(2)?.state).toBe('stopped');
  });

  it('selects a machine, and clicking it again clears the selection', () => {
    handlers.snapshot(snapshot());

    store.select(2);
    expect(store.selected()?.machine.code).toBe('RA-02');
    expect(store.selected()?.live?.stopCode).toBe('mechanical');

    store.select(2);
    expect(store.selected()).toBeNull();
  });

  it('records speed history as a share of rated speed for the detail chart', () => {
    handlers.snapshot(snapshot());
    store.select(1);

    handlers.delta({ machines: [machine(1, { speed: 9_500 })], totals: totals('2026-12-17T09:00:02Z') });

    expect(store.selectedHistory().map((p) => p.ratio)).toEqual([0.95, 0.5]);
  });

  it('reports a layout failure instead of connecting', async () => {
    hub.connect.mockClear();
    api.getLayout.mockReturnValue(throwError(() => new Error('Cannot reach the MillPulse API.')));

    await store.start();

    expect(store.loadError()).toBe('Cannot reach the MillPulse API.');
    expect(hub.connect).not.toHaveBeenCalled();
  });
});
