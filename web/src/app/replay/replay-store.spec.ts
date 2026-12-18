import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { FloorLayout, ReplayData } from '../core/models';
import { ReplayStore } from './replay-store';

const layout: FloorLayout = {
  plantName: 'Demo Spinning Mill',
  timeZone: 'Asia/Kolkata',
  sections: [
    {
      id: 1, code: 'RA', name: 'Ring Spinning A', kind: 'ringFrame', kindLabel: 'Ring frame', columns: 1,
      speedLabel: 'Spindle speed', speedUnit: 'rpm', breaksLabel: 'End breaks',
      machines: [{ id: 1, code: 'RA-01', position: 1, ratedSpeed: 19000, ratedOutputKgPerHour: 26 }],
    },
  ],
};

const data: ReplayData = {
  date: '2026-12-17', shift: 'B', start: '2026-12-17T08:30:00Z', end: '2026-12-17T16:30:00Z',
  dataUntil: '2026-12-17T09:30:00Z', minutes: 60, inProgress: false, hasData: true,
  machines: [{ id: 1, efficiency: new Array(60).fill(900), breaks: new Array(60).fill(0), temperatureC: new Array(60).fill(44) }],
  sections: [{ code: 'RA', humidityPct: new Array(60).fill(55) }],
  stops: [{ machineId: 1, start: 600, end: 900, state: 'stopped', code: 'electrical' }],
  alerts: [],
};

describe('ReplayStore', () => {
  let store: ReplayStore;

  beforeEach(() => {
    vi.useFakeTimers();
    TestBed.configureTestingModule({ providers: [ReplayStore] });
    store = TestBed.inject(ReplayStore);
    store.load(layout, data, 0);
  });

  afterEach(() => vi.useRealTimers());

  it('plays at the chosen speed and pauses', () => {
    store.speed.set(60);
    store.play();
    vi.advanceTimersByTime(10_000);
    store.pause();

    expect(store.position()).toBeGreaterThan(590);
    expect(store.position()).toBeLessThan(610);
    expect(store.playing()).toBe(false);
  });

  it('stops at the end of the replay', () => {
    store.seek(3_590);
    store.speed.set(60);
    store.play();
    vi.advanceTimersByTime(2_000);

    expect(store.position()).toBe(3_600);
    expect(store.playing()).toBe(false);
  });

  it('draws the floor at the playhead', () => {
    store.seek(700);

    const [section] = store.sections();
    expect(section.stopped).toBe(1);
    expect(store.frame()?.totals.at).toBe('2026-12-17T08:41:40.000Z');
    store.select(1);
    expect(store.selected()?.live?.stopCode).toBe('electrical');
  });

  it('keeps seeking and skipping inside the replay', () => {
    store.skip(-300);
    expect(store.position()).toBe(0);
    store.seek(99_999);
    expect(store.position()).toBe(3_600);
  });
});
