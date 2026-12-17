import { ComponentFixture, TestBed } from '@angular/core/testing';
import { beforeEach, describe, expect, it } from 'vitest';
import { MachineLayout, MachineSnapshot } from '../core/models';
import { MachineTile } from './machine-tile';

const layout: MachineLayout = { id: 7, code: 'RA-07', position: 7, ratedSpeed: 19000, ratedOutputKgPerHour: 26 };

const live: MachineSnapshot = {
  id: 7,
  state: 'running',
  stopCode: 'none',
  stateSince: '2026-12-17T09:00:00Z',
  speed: 18_300,
  efficiency: 0.962,
  breaksPerHour: 40,
  temperatureC: 44,
  humidityPct: 55,
};

describe('MachineTile', () => {
  let fixture: ComponentFixture<MachineTile>;
  let button: HTMLButtonElement;

  beforeEach(async () => {
    fixture = TestBed.createComponent(MachineTile);
    fixture.componentRef.setInput('machine', layout);
    await fixture.whenStable();
    button = fixture.nativeElement.querySelector('button');
  });

  it('shows a machine with no data as offline', () => {
    expect(button.dataset['state']).toBe('offline');
    expect(button.getAttribute('aria-label')).toBe('RA-07: offline, no data');
    expect(button.textContent?.trim()).toBe('07');
  });

  it('describes a running machine with its efficiency', async () => {
    fixture.componentRef.setInput('live', live);
    await fixture.whenStable();

    expect(button.dataset['state']).toBe('running');
    expect(button.getAttribute('aria-label')).toBe('RA-07: running, 96.2% efficiency');
  });

  it('gives the reason for a breakdown', async () => {
    fixture.componentRef.setInput('live', { ...live, state: 'stopped', stopCode: 'powerFailure', speed: 0 });
    await fixture.whenStable();

    expect(button.dataset['state']).toBe('stopped');
    expect(button.getAttribute('aria-label')).toBe('RA-07: breakdown, power failure');
  });

  it('emits the machine id when picked', () => {
    let picked: number | undefined;
    fixture.componentInstance.pick.subscribe((id) => (picked = id));

    button.click();

    expect(picked).toBe(7);
  });
});
