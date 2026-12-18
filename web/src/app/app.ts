import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { filter, map } from 'rxjs';
import { AuthService } from './core/auth';
import { ROLE_LABELS } from './core/models';

@Component({
  selector: 'mp-root',
  imports: [RouterOutlet, RouterLink, RouterLinkActive],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './app.html',
  styleUrl: './app.scss',
})
export class App {
  private readonly router = inject(Router);
  private readonly url = toSignal(
    this.router.events.pipe(
      filter((e) => e instanceof NavigationEnd),
      map((e) => e.urlAfterRedirects),
    ),
    { initialValue: this.router.url },
  );

  protected readonly auth = inject(AuthService);
  protected readonly roles = ROLE_LABELS;

  /** The operator page is used on phones on the floor and has its own compact header; sign-in has none. */
  protected readonly showTopbar = computed(
    () => !this.url().startsWith('/operator') && !this.url().startsWith('/sign-in') && this.auth.signedIn(),
  );
}
