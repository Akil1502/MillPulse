import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { ReliabilityReport, WorkOrder } from '../core/models';
import { AuthService } from '../core/auth';
import { alert, me } from '../testing/fixtures';
import { MaintenancePage } from './maintenance-page';

const order = (id: number, patch: Partial<WorkOrder> = {}): WorkOrder => ({
  id,
  title: `RA-0${id}: motor running hot`,
  description: null,
  notes: null,
  priority: 'normal',
  status: 'open',
  sectionCode: 'RA',
  machineId: id,
  machineCode: `RA-0${id}`,
  alertId: null,
  alertRule: null,
  createdAt: '2026-12-17T09:00:00Z',
  createdBy: null,
  startedAt: null,
  startedBy: null,
  completedAt: null,
  completedBy: null,
  ...patch,
});

const report: ReliabilityReport = {
  days: 7,
  from: '2026-12-10T09:00:00Z',
  failures: 6,
  runHours: 1200,
  mtbfHours: 200,
  mttrMinutes: 9.5,
  alertsRaised: 4,
  meanMinutesToAcknowledge: 2.5,
  openWorkOrders: 2,
  machines: [
    { id: 4, code: 'RA-04', sectionCode: 'RA', failures: 3, runHours: 15, repairHours: 0.5, mtbfHours: 5, mttrMinutes: 10, openWorkOrders: 1 },
    { id: 5, code: 'RA-05', sectionCode: 'RA', failures: 1, runHours: 20, repairHours: 0.1, mtbfHours: 20, mttrMinutes: null, openWorkOrders: 0 },
    { id: 6, code: 'RA-06', sectionCode: 'RA', failures: 0, runHours: 22, repairHours: 0, mtbfHours: null, mttrMinutes: null, openWorkOrders: 0 },
  ],
};

const settle = async () => {
  await new Promise((resolve) => setTimeout(resolve));
  TestBed.tick();
};

describe('MaintenancePage', () => {
  let fixture: ComponentFixture<MaintenancePage>;
  let http: HttpTestingController;
  let page: HTMLElement;

  beforeEach(async () => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])] });
    http = TestBed.inject(HttpTestingController);
    TestBed.inject(AuthService).me.set(me('maintenance'));
    fixture = TestBed.createComponent(MaintenancePage);
    page = fixture.nativeElement;
    await settle();
    http.expectOne('/api/work-orders?days=7').flush([
      order(1),
      order(2, { priority: 'urgent', createdAt: '2026-12-17T09:05:00Z' }),
      order(3, { status: 'inProgress', startedAt: '2026-12-17T09:01:00Z' }),
      order(4, { status: 'done', completedAt: '2026-12-17T09:30:00Z', notes: 'Bearing replaced.' }),
    ]);
    http.expectOne('/api/maintenance/reliability?days=7').flush(report);
    http.expectOne('/api/alerts?open=false&hours=24').flush([
      alert(1, { resolvedAt: '2026-12-17T09:12:00Z', acknowledgedAt: '2026-12-17T09:02:00Z' }),
    ]);
    await fixture.whenStable();
  });

  afterEach(() => http.verify());

  const column = (name: string) =>
    [...page.querySelectorAll('.column')].find((c) => c.querySelector('h3')?.textContent?.startsWith(name))!;

  it('sorts work orders into open, in progress and done, urgent first', () => {
    expect([...column('Open').querySelectorAll('.id')].map((e) => e.textContent)).toEqual(['#2', '#1']);
    expect(column('In progress').querySelectorAll('.order')).toHaveLength(1);
    expect(column('Done').querySelector('.done')?.textContent).toContain('Done in 30 min 00 s: Bearing replaced.');
  });

  it('starts a work order', async () => {
    const start = column('Open').querySelector<HTMLButtonElement>('.order button')!;

    start.click();
    const request = http.expectOne('/api/work-orders/2/start');
    request.flush(order(2, { status: 'inProgress', priority: 'urgent' }));
    await settle();
    http.expectOne('/api/alerts?open=false&hours=24').flush([]);
    await fixture.whenStable();

    expect(column('In progress').querySelectorAll('.order')).toHaveLength(2);
  });

  it('completes a work order with notes on what was done', async () => {
    column('In progress').querySelector<HTMLButtonElement>('button.primary')!.click();
    await fixture.whenStable();
    const notes = page.querySelector<HTMLTextAreaElement>('textarea')!;
    notes.value = 'Replaced the motor bearing.';
    notes.dispatchEvent(new Event('input'));
    page.querySelector<HTMLButtonElement>('.complete button[type="submit"]')!.click();

    const request = http.expectOne('/api/work-orders/3/complete');
    expect(request.request.body).toEqual({ notes: 'Replaced the motor bearing.' });
    request.flush(order(3, { status: 'done', completedAt: '2026-12-17T09:20:00Z' }));
    await settle();
    http.expectOne('/api/alerts?open=false&hours=24').flush([]);
    http.expectOne('/api/maintenance/reliability?days=7').flush(report);
    await fixture.whenStable();

    expect(column('Done').querySelectorAll('.order')).toHaveLength(2);
  });

  it('on the public demo, completes a work order without asking for notes', async () => {
    TestBed.inject(AuthService).me.set(me('maintenance', { publicDemo: true }));
    column('In progress').querySelector<HTMLButtonElement>('button.primary')!.click();
    await fixture.whenStable();

    expect(page.querySelector('.complete textarea')).toBeNull();
    expect(page.querySelector('.complete .hint')?.textContent).toContain('not kept on the public demo');
    page.querySelector<HTMLButtonElement>('.complete button[type="submit"]')!.click();

    http.expectOne('/api/work-orders/3/complete').flush(order(3, { status: 'done', completedAt: '2026-12-17T09:20:00Z' }));
    await settle();
    http.expectOne('/api/alerts?open=false&hours=24').flush([]);
    http.expectOne('/api/maintenance/reliability?days=7').flush(report);
    await fixture.whenStable();
  });

  it('lists only machines that failed, least reliable first', () => {
    const rows = [...page.querySelectorAll('#reliability-heading ~ .scroll tbody tr')];

    expect(rows.map((r) => r.querySelector('th')?.textContent)).toEqual(['RA-04', 'RA-05']);
    expect(rows[1].querySelectorAll('td')[3].textContent).toBe('—');
  });

  it('shows how quickly alerts were acknowledged and cleared', () => {
    const cells = [...page.querySelectorAll('#alerts-heading ~ .scroll tbody td')].map((td) => td.textContent?.trim());

    expect(cells).toContain('2 min 00 s');
    expect(cells).toContain('Cleared after 12 min 00 s');
    expect(page.querySelector('.tiles')?.textContent).toContain('Time to acknowledge');
  });
});
