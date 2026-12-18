import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { friendlyMessage } from './floor-api';
import { AuthConfig, Me, Permission, Role } from './models';

/**
 * Who is signed in. The session is an HttpOnly cookie the page cannot read, so the app asks the API (/api/auth/me)
 * and keeps the answer here. Permissions come from the API too: the page shows only what the user may do, and the
 * API checks again.
 */
@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);

  /** Undefined until the first check; null when nobody is signed in. */
  readonly me = signal<Me | null | undefined>(undefined);
  readonly signedIn = computed(() => !!this.me());

  private loading?: Promise<Me | null>;

  can(permission: Permission): boolean {
    return this.me()?.permissions.includes(permission) ?? false;
  }

  /** Asks the API once who is signed in; later calls reuse the answer. */
  ensureLoaded(): Promise<Me | null> {
    const me = this.me();
    if (me !== undefined) {
      return Promise.resolve(me);
    }
    this.loading ??= firstValueFrom(this.http.get<Me>('/api/auth/me'))
      .then(
        (user) => user,
        () => null,
      )
      .then((user) => {
        this.me.set(user);
        this.loading = undefined;
        return user;
      });
    return this.loading;
  }

  config(): Promise<AuthConfig> {
    return firstValueFrom(this.http.get<AuthConfig>('/api/auth/config'));
  }

  signIn(userName: string, password: string): Promise<Me> {
    return this.establish(this.http.post<Me>('/api/auth/sign-in', { userName, password }));
  }

  signInAsDemo(role: Role): Promise<Me> {
    return this.establish(this.http.post<Me>('/api/auth/demo', { role }));
  }

  async signOut(): Promise<void> {
    try {
      await firstValueFrom(this.http.post('/api/auth/sign-out', null));
    } finally {
      this.me.set(null);
      await this.router.navigate(['/sign-in']);
    }
  }

  /** Asks the API again whether the session is alive; if not, goes to sign-in. For connections the interceptor cannot see. */
  async recheck(): Promise<void> {
    try {
      this.me.set(await firstValueFrom(this.http.get<Me>('/api/auth/me')));
    } catch (error) {
      if (error instanceof HttpErrorResponse && error.status === 401) {
        this.sessionEnded();
      }
    }
  }

  /** The API said the session is gone (expired, or the account was changed): go to sign-in, then come back. */
  sessionEnded(): void {
    if (this.me() === null && this.router.url.startsWith('/sign-in')) {
      return;
    }
    this.me.set(null);
    const returnUrl = this.router.url.startsWith('/sign-in') ? '/' : this.router.url;
    void this.router.navigate(['/sign-in'], { queryParams: { returnUrl, expired: 1 } });
  }

  private async establish(request: ReturnType<HttpClient['post']>): Promise<Me> {
    try {
      const me = (await firstValueFrom(request)) as Me;
      this.me.set(me);
      return me;
    } catch (error) {
      throw error instanceof HttpErrorResponse && error.status === 401 ? new SignInRefused() : new Error(friendlyMessage(error));
    }
  }
}

/** Wrong username or password (or a locked account; the API does not say which). The page words it in its language. */
export class SignInRefused extends Error {
  constructor() {
    super('Wrong username or password.');
  }
}

/** Only paths inside this app: never another site, so a crafted link cannot send someone elsewhere after sign-in. */
export function safeReturnUrl(url: string | null | undefined): string {
  return url && url.startsWith('/') && !url.startsWith('//') && !url.startsWith('/\\') && !url.startsWith('/sign-in') ? url : '/';
}
