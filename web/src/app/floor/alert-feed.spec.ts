import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { Alert } from '../core/models';
import { AlertFeed } from './alert-feed';
import { alert } from '../testing/fixtures';

const NOW = Date.parse('2026-12-17T09:07:30Z');

describe('AlertFeed', () => {
  let fixture: ComponentFixture<AlertFeed>;
  let http: HttpTestingController;
  let feed: HTMLElement;
  let changed: Alert[];

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])] });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(AlertFeed);
    fixture.componentRef.setInput('now', NOW);
    fixture.componentRef.setInput('timeZone', 'Asia/Kolkata');
    changed = [];
    fixture.componentInstance.changed.subscribe((a) => changed.push(a));
    feed = fixture.nativeElement;
  });

  afterEach(() => http.verify());

  async function show(alerts: Alert[]) {
    fixture.componentRef.setInput('alerts', alerts);
    await fixture.whenStable();
  }

  const button = (label: string) =>
    [...feed.querySelectorAll<HTMLButtonElement>('.actions button')].find((b) => b.textContent?.trim() === label)!;

  it('says so when nothing is wrong', async () => {
    await show([]);

    expect(feed.querySelector('.clear')?.textContent).toContain('No open alerts.');
    expect(feed.querySelectorAll('li')).toHaveLength(0);
  });

  it('shows what, where and when, with the severity in words', async () => {
    await show([alert(1, { severity: 'critical' })]);

    const item = feed.querySelector('li')!;
    expect(item.dataset['severity']).toBe('critical');
    expect(item.querySelector('.subject')?.textContent).toBe('RA-02');
    expect(item.querySelector('.rule')?.textContent).toBe('Motor running hot');
    expect(item.querySelector('.severity')?.textContent).toBe('Critical');
    expect(item.querySelector('.meta')?.textContent).toContain('Raised 14:30, 7 min ago');
  });

  it('acknowledges an alert and hands the result back', async () => {
    await show([alert(1)]);

    button('Acknowledge').click();
    const request = http.expectOne('/api/alerts/1/acknowledge');
    expect(request.request.method).toBe('POST');
    request.flush(alert(1, { acknowledgedAt: '2026-12-17T09:07:31Z' }));
    await fixture.whenStable();

    expect(changed[0].acknowledgedAt).toBe('2026-12-17T09:07:31Z');
  });

  it('raises a work order and links the alert to it', async () => {
    await show([alert(1)]);

    button('Work order').click();
    http.expectOne('/api/alerts/1/work-order').flush({ id: 12, status: 'open', createdAt: '2026-12-17T09:07:31Z' });
    await fixture.whenStable();

    expect(changed[0]).toMatchObject({ workOrderId: 12, workOrderStatus: 'open', acknowledgedAt: '2026-12-17T09:07:31Z' });
  });

  it('offers only the actions that are left, and shows escalation and the work order', async () => {
    await show([
      alert(1, {
        acknowledgedAt: '2026-12-17T09:01:00Z',
        escalatedAt: '2026-12-17T09:02:00Z',
        autoEscalated: true,
        workOrderId: 12,
        workOrderStatus: 'inProgress',
      }),
    ]);

    expect(feed.querySelectorAll('.actions button')).toHaveLength(0);
    expect(feed.querySelector('.escalated')?.textContent).toContain('not acknowledged in time');
    expect(feed.querySelector('.order')?.textContent).toContain('Work order 12 · In progress');
  });

  it('shows the error next to the alert when an action fails', async () => {
    await show([alert(1)]);

    button('Escalate').click();
    http.expectOne('/api/alerts/1/escalate').flush(
      { title: 'Alert already resolved', detail: 'This alert’s condition has cleared.' },
      { status: 409, statusText: 'Conflict' },
    );
    await fixture.whenStable();

    expect(feed.querySelector('.error')?.textContent).toBe('This alert’s condition has cleared.');
    expect(changed).toHaveLength(0);
  });

  it('shows four alerts until asked for all of them', async () => {
    await show([1, 2, 3, 4, 5, 6].map((id) => alert(id)));

    expect(feed.querySelectorAll('li')).toHaveLength(4);
    (feed.querySelector('.more') as HTMLButtonElement).click();
    await fixture.whenStable();
    expect(feed.querySelectorAll('li')).toHaveLength(6);
  });

  it('shows the alerts but no actions to a role that cannot handle them, and says who acted', async () => {
    fixture.componentRef.setInput('canAct', false);
    await show([alert(1, { acknowledgedAt: '2026-12-17T09:01:00Z', acknowledgedBy: 'Kavitha' })]);

    expect(feed.querySelectorAll('.actions')).toHaveLength(0);
    expect(feed.querySelector('.meta')?.textContent).toContain('Acknowledged by Kavitha');
  });
});
