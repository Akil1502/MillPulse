import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { Oee, ShiftReport, ShiftSummary } from '../core/models';
import { ReportPage } from './report-page';

const oee = (value: number, patch: Partial<Oee> = {}): Oee => ({
  oee: value,
  availability: 0.9,
  performance: 0.92,
  quality: 0.98,
  plannedHours: 100,
  fullyProductiveHours: value * 100,
  downtimeLossHours: 10,
  speedLossHours: 7.2,
  qualityLossHours: 1.66,
  ...patch,
});

const recent: ShiftSummary[] = [
  { date: '2026-12-17', shift: 'A', start: '2026-12-17T00:30:00Z', end: '2026-12-17T08:30:00Z', oee: 0.81 },
  { date: '2026-12-16', shift: 'C', start: '2026-12-16T16:30:00Z', end: '2026-12-17T00:30:00Z', oee: 0.79 },
];

const report: ShiftReport = {
  plantName: 'Demo Spinning Mill',
  timeZone: 'Asia/Kolkata',
  date: '2026-12-17',
  shift: 'A',
  start: '2026-12-17T00:30:00Z',
  end: '2026-12-17T08:30:00Z',
  inProgress: true,
  dataUntil: '2026-12-17T05:00:00Z',
  plant: oee(0.8114),
  yarnKg: 6123.4,
  wasteKg: 180.2,
  reasonsConfirmed: 0.4,
  sections: [{ code: 'RA', name: 'Ring Spinning A', kind: 'ringFrame', machines: 60, oee: oee(0.8), outputKg: 3000, wasteKg: 20 }],
  hours: [
    { hour: 0, start: '2026-12-17T00:30:00Z', oee: 0.82, availability: 0.9, yarnKg: 760 },
    { hour: 1, start: '2026-12-17T01:30:00Z', oee: null, availability: null, yarnKg: 0 },
  ],
  losses: [
    { reason: 'mechanical', planned: false, minutes: 42, stops: 3, confirmedShare: 0.5 },
    { reason: 'doffing', planned: true, minutes: 21, stops: 6, confirmedShare: null },
  ],
  machines: [
    { id: 1, code: 'RA-01', sectionCode: 'RA', oee: oee(0.95), outputKg: 50, wasteKg: 0.3, breaks: 10, stops: 0, downtimeMinutes: 0, mainReason: null },
    { id: 2, code: 'RA-02', sectionCode: 'RA', oee: oee(0.41), outputKg: 20, wasteKg: 0.2, breaks: 12, stops: 2, downtimeMinutes: 40, mainReason: 'mechanical' },
    { id: 3, code: 'RA-03', sectionCode: 'RA', oee: oee(0, { plannedHours: 0 }), outputKg: 0, wasteKg: 0, breaks: 0, stops: 0, downtimeMinutes: 0, mainReason: null },
  ],
};

const settle = async () => {
  await new Promise((resolve) => setTimeout(resolve));
  TestBed.tick();
};

describe('ReportPage', () => {
  let fixture: ComponentFixture<ReportPage>;
  let http: HttpTestingController;
  let page: HTMLElement;

  beforeEach(async () => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])] });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(ReportPage);
    page = fixture.nativeElement;
    await settle();
    http.expectOne('/api/reports/shifts?count=9').flush(recent);
    await settle();
    http.expectOne('/api/reports/shift?date=2026-12-17&shift=A').flush(report);
    await fixture.whenStable();
  });

  afterEach(() => http.verify());

  it('opens on the current shift with its headline figures', () => {
    expect(page.querySelector('.sub')?.textContent).toContain('Shift A · 17 Dec 2026 · 06:00–14:00');
    expect(page.querySelector('.status')?.textContent).toContain('In progress · data until 10:30');
    expect(page.querySelector('.tile.hero .value')?.textContent).toBe('81.1%');
    expect(page.querySelector('a.selected')?.textContent).toContain('A · 17 Dec 2026');
  });

  it('links the Excel export for the shift on screen', () => {
    const link = page.querySelector<HTMLAnchorElement>('a.button[download]');

    expect(link?.getAttribute('href')).toBe('/api/reports/shift.xlsx?date=2026-12-17&shift=A');
  });

  it('ranks machines by OEE and leaves out machines without data', () => {
    const rows = [...page.querySelectorAll('.worst tbody tr')].map((r) => r.querySelector('th')?.textContent);

    expect(rows).toEqual(['RA-02', 'RA-01']);
  });

  it('labels each stop reason as planned or a breakdown', () => {
    const reasons = [...page.querySelectorAll('.losses tbody th')].map((th) => th.textContent?.replace(/\s+/g, ' ').trim());

    expect(reasons).toEqual(['Mechanical fault Breakdown', 'Doffing Planned']);
    const confirmed = [...page.querySelectorAll('.losses tbody tr')].map((r) => r.lastElementChild?.textContent?.trim());
    expect(confirmed).toEqual(['50.0%', '—']);
  });

  it('shows hours without data as empty, not as zero', () => {
    const columns = page.querySelectorAll('mp-hour-chart .column');

    expect(columns).toHaveLength(2);
    expect(columns[0].querySelector('.bar')).not.toBeNull();
    expect(columns[1].querySelector('.bar')).toBeNull();
    expect(columns[1].getAttribute('aria-label')).toBe('07:00–08:00: no data yet');
  });

  it('splits planned time into fully productive time and the three losses', () => {
    const parts = [...page.querySelectorAll('mp-loss-bar .legend li')].map((li) =>
      [...li.querySelectorAll('.name, .hours')].map((s) => s.textContent?.trim()).join(' '),
    );

    expect(parts).toEqual([
      'Fully productive 81.1 h',
      'Lost to stops 10.0 h',
      'Lost to slow running 7.2 h',
      'Lost to waste 1.7 h',
    ]);
  });
});
