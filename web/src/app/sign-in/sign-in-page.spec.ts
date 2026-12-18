import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { I18n } from '../core/i18n';
import { me } from '../testing/fixtures';
import { SignInPage } from './sign-in-page';

@Component({ template: '' })
class Blank {}

const settle = async () => {
  await new Promise((resolve) => setTimeout(resolve));
  TestBed.tick();
};

describe('SignInPage', () => {
  let fixture: ComponentFixture<SignInPage>;
  let http: HttpTestingController;
  let page: HTMLElement;
  let router: Router;

  async function open(returnUrl?: string, demo = true) {
    fixture = TestBed.createComponent(SignInPage);
    if (returnUrl) {
      fixture.componentRef.setInput('returnUrl', returnUrl);
    }
    page = fixture.nativeElement;
    http.expectOne('/api/auth/config').flush({
      demo,
      demoAccounts: demo
        ? [
            { role: 'operator', displayName: 'Kavitha' },
            { role: 'manager', displayName: 'Lakshmi' },
          ]
        : [],
    });
    await settle();
  }

  const type = (selector: string, value: string) => {
    const input = page.querySelector<HTMLInputElement>(selector)!;
    input.value = value;
    input.dispatchEvent(new Event('input'));
  };

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([
          { path: '', component: Blank },
          { path: 'reports', component: Blank },
        ]),
      ],
    });
    http = TestBed.inject(HttpTestingController);
    router = TestBed.inject(Router);
    TestBed.inject(I18n).setLang('en');
  });

  afterEach(() => http.verify());

  it('signs in and goes back to the page that asked', async () => {
    await open('/reports');
    type('#user-name', '  ravi ');
    type('#password', 'spindle-speed-19000');
    await fixture.whenStable();

    page.querySelector<HTMLButtonElement>('button[type="submit"]')!.click();
    const request = http.expectOne('/api/auth/sign-in');
    expect(request.request.body).toEqual({ userName: 'ravi', password: 'spindle-speed-19000' });
    request.flush(me('operator', { isDemo: false, displayName: 'Ravi' }));
    await settle();

    expect(router.url).toBe('/reports');
  });

  it('shows why a sign-in was refused and stays put', async () => {
    await open();
    type('#user-name', 'ravi');
    type('#password', 'wrong');
    await fixture.whenStable();

    page.querySelector<HTMLButtonElement>('button[type="submit"]')!.click();
    http.expectOne('/api/auth/sign-in').flush(
      { detail: 'Wrong username or password.' },
      { status: 401, statusText: 'Unauthorized' },
    );
    await settle();

    expect(page.querySelector('.error')?.textContent).toBe(
      'Wrong username or password. After five wrong tries an account waits five minutes.',
    );
    expect(router.url).toBe('/');
  });

  it('offers a button per demo account, which signs in as that role', async () => {
    await open();

    const buttons = [...page.querySelectorAll<HTMLButtonElement>('.accounts button')];
    expect(buttons.map((b) => [...b.querySelectorAll('span')].map((s) => s.textContent))).toEqual([
      ['Kavitha', 'Operator'],
      ['Lakshmi', 'Manager'],
    ]);
    buttons[1].click();
    const request = http.expectOne('/api/auth/demo');
    expect(request.request.body).toEqual({ role: 'manager' });
    request.flush(me('manager'));
    await settle();
  });

  it('hides the demo accounts when they are off', async () => {
    await open(undefined, false);

    expect(page.querySelector('.demo')).toBeNull();
  });

  it('switches to Tamil for operators on the floor', async () => {
    await open();

    page.querySelector<HTMLButtonElement>('.lang button[lang="ta"]')!.click();
    await fixture.whenStable();

    expect(page.querySelector('h1')?.textContent).toBe('உள்நுழையுங்கள்');
    expect(page.querySelector('label[for="password"]')?.textContent).toBe('கடவுச்சொல்');
    expect(page.querySelector('.accounts .role')?.textContent).toBe('ஆபரேட்டர்');
    expect(fixture.nativeElement.getAttribute('lang')).toBe('ta');
  });
});
