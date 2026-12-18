import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { AuditEntry } from '../core/models';
import { AuditPage } from './audit-page';

const entry = (id: number, patch: Partial<AuditEntry> = {}): AuditEntry => ({
  id,
  at: '2026-12-17T09:00:00Z',
  userId: 1,
  by: 'Kavitha',
  action: 'alertAcknowledged',
  target: 'RA-07',
  details: 'Motor at 57.0 °C.',
  ...patch,
});

const settle = async () => {
  await new Promise((resolve) => setTimeout(resolve));
  TestBed.tick();
};

describe('AuditPage', () => {
  let fixture: ComponentFixture<AuditPage>;
  let http: HttpTestingController;
  let page: HTMLElement;

  beforeEach(async () => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(AuditPage);
    page = fixture.nativeElement;
    http.expectOne('/api/audit?days=7').flush({
      entries: [entry(3), entry(2, { userId: null, by: null, action: 'alertAutoEscalated' })],
      before: 2,
    });
    await settle();
  });

  afterEach(() => http.verify());

  const cells = (n: number) => [...page.querySelectorAll('tbody tr')[n].querySelectorAll('td')].map((c) => c.textContent?.trim());

  it('shows who did what, on what, in plant time', () => {
    expect(cells(0)).toEqual(['17 Dec, 14:30:00', 'Kavitha', 'Acknowledged an alert', 'RA-07', 'Motor at 57.0 °C.']);
    expect(cells(1)[1]).toBe('System');
  });

  it('filters by what was done', async () => {
    const select = page.querySelector<HTMLSelectElement>('select')!;
    select.value = 'signInFailed';
    select.dispatchEvent(new Event('change'));

    http.expectOne('/api/audit?days=7&action=signInFailed').flush({ entries: [], before: null });
    await settle();

    expect(page.querySelector('.muted')?.textContent).toContain('Nothing recorded');
  });

  it('loads older entries after the last one shown', async () => {
    page.querySelector<HTMLButtonElement>('.more')!.click();

    http.expectOne('/api/audit?days=7&before=2').flush({ entries: [entry(1)], before: null });
    await settle();

    expect(page.querySelectorAll('tbody tr')).toHaveLength(3);
    expect(page.querySelector('.more')).toBeNull();
  });
});
