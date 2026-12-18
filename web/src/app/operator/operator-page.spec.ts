import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { AuthService } from '../core/auth';
import { I18n } from '../core/i18n';
import { me } from '../testing/fixtures';
import { DowntimeEvent, FloorLayout, SectionDowntime } from '../core/models';
import { OperatorPage } from './operator-page';

const layout: FloorLayout = {
  plantName: 'Demo Spinning Mill',
  timeZone: 'Asia/Kolkata',
  sections: [
    { id: 5, code: 'RA', name: 'Ring Spinning A', kind: 'ringFrame', kindLabel: 'Ring frame', columns: 10, speedLabel: 'Spindle speed', speedUnit: 'rpm', breaksLabel: 'Ends down', machines: [] },
    { id: 6, code: 'RB', name: 'Ring Spinning B', kind: 'ringFrame', kindLabel: 'Ring frame', columns: 10, speedLabel: 'Spindle speed', speedUnit: 'rpm', breaksLabel: 'Ends down', machines: [] },
  ],
};

const stop = (id: number, code: string, patch: Partial<DowntimeEvent> = {}): DowntimeEvent => ({
  id,
  machineId: id,
  machineCode: code,
  startedAt: '2026-12-17T08:30:00Z',
  endedAt: null,
  durationSeconds: 185,
  state: 'stopped',
  reportedCode: 'mechanical',
  confirmedCode: null,
  reason: 'mechanical',
  needsReason: true,
  confirmedBy: null,
  ...patch,
});

const downtime: SectionDowntime = {
  sectionCode: 'RA',
  sectionName: 'Ring Spinning A',
  events: [
    stop(2, 'RA-12', { startedAt: '2026-12-17T08:20:00Z', endedAt: '2026-12-17T08:25:00Z', durationSeconds: 300, reportedCode: 'doffing', reason: 'doffing', state: 'idle', needsReason: false }),
    stop(1, 'RA-07'),
  ],
};

const tick = () => new Promise((resolve) => setTimeout(resolve));

describe('OperatorPage', () => {
  let fixture: ComponentFixture<OperatorPage>;
  let http: HttpTestingController;
  let page: HTMLElement;

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])] });
    http = TestBed.inject(HttpTestingController);
    TestBed.inject(I18n).setLang('en');
    TestBed.inject(AuthService).me.set(me('operator'));
  });

  afterEach(() => http.verify());

  async function open(section?: string, list: SectionDowntime | 'fail' = downtime) {
    fixture = TestBed.createComponent(OperatorPage);
    if (section) {
      fixture.componentRef.setInput('section', section);
    }
    page = fixture.nativeElement;
    TestBed.tick();
    http.expectOne('/api/floor').flush(layout);
    await fixture.whenStable();
    if (section) {
      await tick();
      const request = http.expectOne((r) => r.url === '/api/downtime');
      expect(request.request.params.get('section')).toBe(section);
      if (list === 'fail') {
        request.flush(null, { status: 0, statusText: 'Unknown Error' });
      } else {
        request.flush(list);
      }
      await fixture.whenStable();
    }
  }

  const text = () => page.textContent?.replace(/\s+/g, ' ') ?? '';

  it('asks for the section on first use', async () => {
    await open();

    expect(text()).toContain('Which section are you working in?');
    const buttons = [...page.querySelectorAll('.sections button')];
    expect(buttons.map((b) => [...b.querySelectorAll('span')].map((s) => s.textContent?.trim()))).toEqual([
      ['RA', 'Ring Spinning A'],
      ['RB', 'Ring Spinning B'],
    ]);
  });

  it('lists stops that need a reason apart from the others', async () => {
    await open('RA');

    const needs = [...page.querySelectorAll('.needs li')];
    expect(needs).toHaveLength(1);
    expect(needs[0].textContent).toContain('RA-07');
    expect(needs[0].textContent).toContain('Machine says: Mechanical fault');
    expect(needs[0].textContent).toMatch(/Stopped at 14:00, 3 min 0\d s so far/);
    expect(page.querySelector('.earlier')?.textContent).toContain('RA-12');
    expect(page.querySelector('.count')?.textContent?.trim()).toBe('1');
    expect(page.querySelector<HTMLSelectElement>('#section')?.value).toBe('RA');
  });

  it('saves the chosen reason and moves the stop out of the list', async () => {
    await open('RA');

    (page.querySelector('.needs button') as HTMLButtonElement).click();
    await fixture.whenStable();
    expect(page.querySelector('#sheet-heading')?.textContent).toBe('Why did RA-07 stop?');
    const electrical = [...page.querySelectorAll<HTMLButtonElement>('.choices button')].find((b) =>
      b.textContent?.includes('Electrical fault'),
    )!;
    electrical.click();
    TestBed.tick();

    const put = http.expectOne({ method: 'PUT', url: '/api/downtime/1/reason' });
    expect(put.request.body).toEqual({ code: 'electrical' });
    put.flush(stop(1, 'RA-07', { confirmedCode: 'electrical', reason: 'electrical', needsReason: false, durationSeconds: 200 }));
    await fixture.whenStable();

    expect(page.querySelectorAll('.needs li')).toHaveLength(0);
    expect(text()).toContain('Nothing to confirm. Every stop has a reason.');
    expect(page.querySelector('.toast')?.textContent).toBe('Saved: RA-07, Electrical fault');
    expect(page.querySelector('.earlier')?.textContent).toContain('Confirmed');
  });

  it('switches to Tamil', async () => {
    await open('RA');

    (page.querySelector('button[lang="ta"]') as HTMLButtonElement).click();
    await fixture.whenStable();

    expect(page.getAttribute('lang')).toBe('ta');
    expect(page.querySelector('h1')?.textContent).toBe('நிறுத்தக் காரணங்கள்');
    expect(page.querySelector('.needs li')?.textContent).toContain('இயந்திரக் கோளாறு');
    expect(document.title).toBe('நிறுத்தக் காரணங்கள் · MillPulse');
  });

  it('says when the server cannot be reached', async () => {
    await open('RA', 'fail');

    expect(page.querySelector('.banner')?.textContent).toBe('Cannot reach the server. Trying again…');
  });

  it('shows a fitter the stops but not the buttons to confirm them, and says who confirmed', async () => {
    TestBed.inject(AuthService).me.set(me('maintenance'));
    await open('RA', {
      ...downtime,
      events: [...downtime.events, stop(9, 'RA-09', { needsReason: false, confirmedCode: 'electrical', reason: 'electrical', confirmedBy: 'Kavitha' })],
    });

    expect(page.querySelector('.needs button')).toBeNull();
    expect(page.querySelector('.needs .readonly .code')?.textContent).toBe('RA-07');
    expect(page.querySelector('.change')).toBeNull();
    expect(text()).toContain('Your role cannot confirm stop reasons.');
    expect(text()).toContain('Confirmed by Kavitha');
    expect(page.querySelector('.who')?.textContent).toContain('Signed in as Murugan · Maintenance');
  });
});
