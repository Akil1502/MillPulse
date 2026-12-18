import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ActivatedRouteSnapshot, Router, RouterStateSnapshot, UrlTree, provideRouter } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { me } from '../testing/fixtures';
import { AuthService, SignInRefused, safeReturnUrl } from './auth';
import { authGuard, sessionInterceptor } from './auth-guard';

@Component({ template: '' })
class Blank {}

describe('AuthService', () => {
  let auth: AuthService;
  let http: HttpTestingController;
  let router: Router;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([sessionInterceptor])),
        provideHttpClientTesting(),
        provideRouter([
          { path: '', component: Blank },
          { path: 'floor', component: Blank },
          { path: 'sign-in', component: Blank },
        ]),
      ],
    });
    auth = TestBed.inject(AuthService);
    http = TestBed.inject(HttpTestingController);
    router = TestBed.inject(Router);
  });

  afterEach(() => http.verify());

  const guard = (permission?: string, url = '/floor') =>
    TestBed.runInInjectionContext(() =>
      authGuard({ data: permission ? { permission } : {} } as unknown as ActivatedRouteSnapshot, { url } as RouterStateSnapshot),
    ) as Promise<boolean | UrlTree>;

  it('asks the API once who is signed in', async () => {
    const first = auth.ensureLoaded();
    const second = auth.ensureLoaded();
    http.expectOne('/api/auth/me').flush(me('operator'));

    expect(await first).toEqual(me('operator'));
    expect(await second).toEqual(me('operator'));
    expect(auth.can('confirmStops')).toBe(true);
    expect(auth.can('runScenarios')).toBe(false);
  });

  it('treats a refused check as nobody signed in', async () => {
    const loaded = auth.ensureLoaded();
    http.expectOne('/api/auth/me').flush(null, { status: 401, statusText: 'Unauthorized' });

    expect(await loaded).toBeNull();
    expect(auth.signedIn()).toBe(false);
  });

  it('shows the API’s own refusal when a sign-in fails', async () => {
    const signIn = auth.signIn('ravi', 'wrong');
    http.expectOne('/api/auth/sign-in').flush(
      { title: 'Not signed in', detail: 'Wrong username or password.' },
      { status: 401, statusText: 'Unauthorized' },
    );

    await expect(signIn).rejects.toBeInstanceOf(SignInRefused);
    expect(auth.me()).toBeUndefined();
  });

  it('sends a visitor who is not signed in to sign-in, remembering where they were going', async () => {
    const result = guard();
    http.expectOne('/api/auth/me').flush(null, { status: 401, statusText: 'Unauthorized' });

    expect(router.serializeUrl((await result) as UrlTree)).toBe('/sign-in?returnUrl=%2Ffloor');
  });

  it('lets a signed-in user in only where their role allows', async () => {
    auth.me.set(me('supervisor'));

    expect(await guard()).toBe(true);
    expect(await guard('viewAudit')).toBe(true);
    expect(router.serializeUrl((await guard('manageUsers')) as UrlTree)).toBe('/');
  });

  it('goes to sign-in when the API says the session has ended', async () => {
    auth.me.set(me('operator'));
    await router.navigateByUrl('/floor');

    const request = firstValueFrom(TestBed.inject(HttpClient).get('/api/floor')).catch(() => undefined);
    http.expectOne('/api/floor').flush(null, { status: 401, statusText: 'Unauthorized' });
    await request;
    await new Promise((resolve) => setTimeout(resolve));

    expect(auth.me()).toBeNull();
    expect(router.url).toBe('/sign-in?returnUrl=%2Ffloor&expired=1');
  });

  it('only returns to pages inside the app after signing in', () => {
    expect(safeReturnUrl('/reports?date=2026-12-17')).toBe('/reports?date=2026-12-17');
    expect(safeReturnUrl('https://example.com')).toBe('/');
    expect(safeReturnUrl('//example.com')).toBe('/');
    expect(safeReturnUrl('/\\example.com')).toBe('/');
    expect(safeReturnUrl('/sign-in')).toBe('/');
    expect(safeReturnUrl(undefined)).toBe('/');
  });
});
