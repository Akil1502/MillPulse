import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { Oee, ShiftReport, ShiftSummary } from '../core/models';
import { ComparePage } from './compare-page';

const oee = (value: number, patch: Partial<Oee> = {}): Oee => ({
  oee: value,
  availability: 0.9,
  performance: 0.95,
  quality: 0.99,
  plannedHours: 100,
  fullyProductiveHours: value * 100,
  downtimeLossHours: 8,
  speedLossHours: 4,
  qualityLossHours: 1,
  ...patch,
});

const report = (date: string, shift: string, value: number, patch: Partial<ShiftReport> = {}): ShiftReport => ({
  plantName: 'Demo Spinning Mill',
  timeZone: 'Asia/Kolkata',
  date,
  shift,
  start: `${date}T08:30:00Z`,
  end: `${date}T16:30:00Z`,
  inProgress: false,
  dataUntil: `${date}T16:30:00Z`,
  plant: oee(value),
  yarnKg: 6000,
  wasteKg: 150,
  reasonsConfirmed: null,
  sections: [{ code: 'RA', name: 'Ring Spinning A', kind: 'ringFrame', machines: 60, oee: oee(value), outputKg: 3000, wasteKg: 20 }],
  hours: [
    { hour: 0, start: `${date}T08:30:00Z`, oee: value, availability: 0.9, yarnKg: 700 },
    { hour: 1, start: `${date}T09:30:00Z`, oee: null, availability: null, yarnKg: 0 },
  ],
  losses: [{ reason: 'mechanical', planned: false, minutes: 40, stops: 4, confirmedShare: null }],
  machines: [],
  ...patch,
});

const recent: ShiftSummary[] = [
  { date: '2026-12-18', shift: 'A', start: '2026-12-18T00:30:00Z', end: '2026-12-18T08:30:00Z', oee: null },
  { date: '2026-12-17', shift: 'C', start: '2026-12-17T16:30:00Z', end: '2026-12-18T00:30:00Z', oee: 0.84 },
  { date: '2026-12-17', shift: 'B', start: '2026-12-17T08:30:00Z', end: '2026-12-17T16:30:00Z', oee: 0.8 },
];

const settle = async () => {
  await new Promise((resolve) => setTimeout(resolve));
  TestBed.tick();
};

describe('ComparePage', () => {
  let fixture: ComponentFixture<ComparePage>;
  let http: HttpTestingController;
  let page: HTMLElement;

  async function open(params: Record<string, string> = {}) {
    fixture = TestBed.createComponent(ComparePage);
    for (const [name, value] of Object.entries(params)) {
      fixture.componentRef.setInput(name, value);
    }
    page = fixture.nativeElement;
    await settle();
    http.expectOne('/api/reports/shifts?count=21').flush(recent);
    await settle();
  }

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])] });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('compares the two latest shifts with data, older first', async () => {
    await open();

    http.expectOne('/api/reports/shift?date=2026-12-17&shift=B').flush(report('2026-12-17', 'B', 0.8));
    http.expectOne('/api/reports/shift?date=2026-12-17&shift=C').flush(report('2026-12-17', 'C', 0.84, { wasteKg: 120 }));
    await fixture.whenStable();

    const cells = (label: string) =>
      [...page.querySelectorAll('.figures tbody tr')]
        .find((r) => r.querySelector('th')?.textContent === label)!
        .querySelectorAll('td');
    expect([...cells('OEE')].map((c) => c.textContent?.trim())).toEqual(['80.0%', '84.0%', '+4.0 points (better)']);
    expect(cells('Waste')[2].textContent?.trim()).toBe('−30.0 kg (−20.0%) (better)');
    expect(cells('Breakdowns')[2].textContent?.trim()).toBe('no change');
  });

  it('picks the shift before the one given when only the second is chosen', async () => {
    await open({ b: '2026-12-17.C' });

    http.expectOne('/api/reports/shift?date=2026-12-17&shift=B').flush(report('2026-12-17', 'B', 0.8));
    http.expectOne('/api/reports/shift?date=2026-12-17&shift=C').flush(report('2026-12-17', 'C', 0.75));
    await fixture.whenStable();

    expect(page.querySelector('.change[data-tone="worse"]')?.textContent).toContain('−5.0 points');
  });

  it('draws each section as two dots on one scale, with the values in words', async () => {
    await open();
    http.expectOne('/api/reports/shift?date=2026-12-17&shift=B').flush(report('2026-12-17', 'B', 0.8));
    http.expectOne('/api/reports/shift?date=2026-12-17&shift=C').flush(report('2026-12-17', 'C', 0.84));
    await fixture.whenStable();

    const row = page.querySelector('.dumbbells li')!;
    expect(row.getAttribute('aria-label')).toBe('Ring Spinning A: 80.0% then 84.0%');
    // The scale runs from 70% (a little under the lowest value) to 100%.
    expect(parseFloat((row.querySelector('.dot.one') as HTMLElement).style.left)).toBeCloseTo(33.3, 1);
    expect(parseFloat((row.querySelector('.dot.two') as HTMLElement).style.left)).toBeCloseTo(46.7, 1);
    expect([...page.querySelectorAll('.scale span')].map((s) => s.textContent)).toEqual(['70.0%', '85.0%', '100%']);
  });

  it('leaves hours without data out of the lines but keeps them in the table', async () => {
    await open();
    http.expectOne('/api/reports/shift?date=2026-12-17&shift=B').flush(report('2026-12-17', 'B', 0.8));
    http.expectOne('/api/reports/shift?date=2026-12-17&shift=C').flush(report('2026-12-17', 'C', 0.84));
    await fixture.whenStable();

    expect(page.querySelectorAll('mp-hour-lines .dot')).toHaveLength(2);
    const rows = [...page.querySelectorAll('mp-hour-lines tbody tr')].map((r) => [...r.children].map((c) => c.textContent?.trim()).join(' '));
    expect(rows).toEqual(['Hour 1 80.0% 84.0%', 'Hour 2 — —']);
  });
});
