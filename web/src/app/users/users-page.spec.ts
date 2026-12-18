import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { AuthService } from '../core/auth';
import { UserAccount } from '../core/models';
import { me } from '../testing/fixtures';
import { UsersPage } from './users-page';

const account = (id: number, patch: Partial<UserAccount> = {}): UserAccount => ({
  id,
  userName: `user${id}`,
  displayName: `User ${id}`,
  role: 'operator',
  isActive: true,
  isDemo: false,
  createdAt: '2026-12-17T09:00:00Z',
  lastSignInAt: null,
  ...patch,
});

const settle = async () => {
  await new Promise((resolve) => setTimeout(resolve));
  TestBed.tick();
};

describe('UsersPage', () => {
  let fixture: ComponentFixture<UsersPage>;
  let http: HttpTestingController;
  let page: HTMLElement;

  beforeEach(async () => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
    TestBed.inject(AuthService).me.set(me('manager'));
    fixture = TestBed.createComponent(UsersPage);
    page = fixture.nativeElement;
    http.expectOne('/api/users').flush([
      account(4, { userName: 'demo-manager', displayName: 'Lakshmi', role: 'manager', isDemo: true }),
      account(10, { displayName: 'Ravi' }),
      account(11, { displayName: 'Anitha', isActive: false }),
    ]);
    await settle();
  });

  afterEach(() => http.verify());

  const row = (name: string) => [...page.querySelectorAll('tbody tr')].find((r) => r.querySelector('th')?.textContent?.includes(name))!;

  it('lists accounts with what can be changed: not demo accounts, not your own', () => {
    expect(row('Lakshmi').querySelector('th')?.textContent).toContain('demo');
    expect(row('Lakshmi').querySelector('th')?.textContent).toContain('you');
    expect(row('Lakshmi').querySelector('select, .actions button')).toBeNull();
    expect(row('Ravi').querySelector('select')).not.toBeNull();
    expect(row('Anitha').querySelector('.actions button')?.textContent?.trim()).toBe('Reactivate');
  });

  it('on the public demo, shows the accounts but offers no changes', async () => {
    TestBed.inject(AuthService).me.set(me('manager', { publicDemo: true }));
    await settle();

    expect(page.querySelector('.note')?.textContent).toContain('public demo');
    expect(row('Ravi').querySelector('select, .actions button')).toBeNull();
    expect(row('Anitha').querySelector('.actions button')).toBeNull();
    expect(page.querySelector('#new-name')).toBeNull();
  });

  it('changes a role', async () => {
    const select = row('Ravi').querySelector<HTMLSelectElement>('select')!;
    select.value = 'maintenance';
    select.dispatchEvent(new Event('change'));

    const request = http.expectOne('/api/users/10/role');
    expect(request.request.body).toEqual({ role: 'maintenance' });
    request.flush(account(10, { displayName: 'Ravi', role: 'maintenance' }));
    await settle();
  });

  it('deactivates someone', async () => {
    row('Ravi').querySelector<HTMLButtonElement>('.actions button')!.click();

    http.expectOne('/api/users/10/deactivate').flush(account(10, { displayName: 'Ravi', isActive: false }));
    await settle();

    expect(row('Ravi').classList).toContain('inactive');
  });

  it('shows the API’s reason next to the field it is about', async () => {
    const set = (id: string, value: string) => {
      const input = page.querySelector<HTMLInputElement>(id)!;
      input.value = value;
      input.dispatchEvent(new Event('input'));
    };
    set('#new-name', 'Selvi');
    set('#new-username', 'Selvi.K');
    set('#new-password', 'short');
    page.querySelector<HTMLButtonElement>('button[type="submit"]')!.click();

    const request = http.expectOne('/api/users');
    expect(request.request.body).toEqual({ displayName: 'Selvi', userName: 'selvi.k', role: 'operator', password: 'short' });
    request.flush(
      { errors: { Password: ['Passwords must be at least 10 characters.'] } },
      { status: 400, statusText: 'Bad Request' },
    );
    await settle();

    expect(page.querySelector('#password-hint + .error')?.textContent).toBe('Passwords must be at least 10 characters.');
  });
});
