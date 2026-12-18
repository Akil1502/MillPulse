import { ChangeDetectionStrategy, Component, effect, inject, input, signal } from '@angular/core';
import { Router } from '@angular/router';
import { AuthService, SignInRefused, safeReturnUrl } from '../core/auth';
import { I18n, Lang } from '../core/i18n';
import { AuthConfig, Role } from '../core/models';

/**
 * Sign-in, in English or Tamil, since operators sign in on the floor. When the demo accounts are on, one click
 * signs in as each role.
 */
@Component({
  selector: 'mp-sign-in-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './sign-in-page.html',
  styleUrl: './sign-in-page.scss',
  host: { '[attr.lang]': 'i18n.lang()' },
})
export class SignInPage {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  protected readonly i18n = inject(I18n);

  /** From the query string: where to go after signing in, and whether a session just ended. */
  readonly returnUrl = input<string>();
  readonly expired = input<string>();

  protected readonly config = signal<AuthConfig | null>(null);
  protected readonly userName = signal('');
  protected readonly password = signal('');
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  constructor() {
    this.auth.config().then(
      (config) => this.config.set(config),
      () => this.config.set({ demo: false, demoAccounts: [] }),
    );
    effect(() => {
      document.title = `${this.i18n.t('signInTitle')} · MillPulse`;
    });
  }

  protected setLang(lang: Lang): void {
    this.i18n.setLang(lang);
  }

  protected submit(): Promise<void> {
    return this.run(() => this.auth.signIn(this.userName().trim(), this.password()));
  }

  protected demo(role: Role): Promise<void> {
    return this.run(() => this.auth.signInAsDemo(role));
  }

  private async run(signIn: () => Promise<unknown>): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    try {
      await signIn();
      this.password.set('');
      await this.router.navigateByUrl(safeReturnUrl(this.returnUrl()));
    } catch (error) {
      // Refusals in the page's language; other failures (no connection, too many tries) as the API worded them.
      this.error.set(
        error instanceof SignInRefused
          ? this.i18n.t('wrongCredentials')
          : this.i18n.lang() === 'en' && error instanceof Error
            ? error.message
            : this.i18n.t('somethingWrong'),
      );
    } finally {
      this.busy.set(false);
    }
  }
}
