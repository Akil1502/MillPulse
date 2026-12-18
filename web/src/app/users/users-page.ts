import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { AdminApi, FieldErrors } from '../core/admin-api';
import { AuthService } from '../core/auth';
import { formatAge } from '../core/format';
import { ROLES, ROLE_LABELS, Role, UserAccount } from '../core/models';

/** Managers create accounts, change roles and deactivate people who have left. Nobody is ever deleted. */
@Component({
  selector: 'mp-users-page',
  imports: [DatePipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './users-page.html',
  styleUrl: './users-page.scss',
})
export class UsersPage {
  private readonly api = inject(AdminApi);
  protected readonly auth = inject(AuthService);

  protected readonly roles = ROLES;
  protected readonly roleLabels = ROLE_LABELS;
  /** On the public demo anyone can be the demo manager, so the page only shows the accounts. */
  protected readonly readOnly = computed(() => this.auth.me()?.publicDemo ?? false);
  protected readonly users = signal<UserAccount[]>([]);
  protected readonly loadError = signal<string | null>(null);
  protected readonly busyId = signal<number | null>(null);
  protected readonly rowError = signal<{ id: number; message: string } | null>(null);

  protected readonly form = {
    displayName: signal(''),
    userName: signal(''),
    role: signal<Role>('operator'),
    password: signal(''),
  };
  protected readonly creating = signal(false);
  protected readonly fieldErrors = signal<Record<string, string[]>>({});
  protected readonly createError = signal<string | null>(null);
  protected readonly created = signal<string | null>(null);

  constructor() {
    void this.load();
  }

  protected async load(): Promise<void> {
    try {
      this.users.set(await firstValueFrom(this.api.users()));
      this.loadError.set(null);
    } catch (error) {
      this.loadError.set(error instanceof Error ? error.message : 'Could not load the accounts.');
    }
  }

  protected isSelf(user: UserAccount): boolean {
    return user.id === this.auth.me()?.id;
  }

  protected lastSeen(user: UserAccount): string {
    return user.lastSignInAt ? formatAge(Date.now() - Date.parse(user.lastSignInAt)) : 'Never';
  }

  protected async create(): Promise<void> {
    this.creating.set(true);
    this.fieldErrors.set({});
    this.createError.set(null);
    this.created.set(null);
    try {
      const user = await firstValueFrom(
        this.api.createUser({
          displayName: this.form.displayName().trim(),
          userName: this.form.userName().trim().toLowerCase(),
          role: this.form.role(),
          password: this.form.password(),
        }),
      );
      this.users.update((users) => [...users, user]);
      this.created.set(`Created ${user.displayName} (${user.userName}). Give them the password in person.`);
      this.form.displayName.set('');
      this.form.userName.set('');
      this.form.password.set('');
    } catch (error) {
      if (error instanceof FieldErrors) {
        this.fieldErrors.set(error.fields);
      } else {
        this.createError.set(error instanceof Error ? error.message : 'Could not create the account.');
      }
    } finally {
      this.creating.set(false);
    }
  }

  protected changeRole(user: UserAccount, role: Role): Promise<void> {
    return this.change(user, () => firstValueFrom(this.api.changeRole(user.id, role)));
  }

  protected setActive(user: UserAccount, active: boolean): Promise<void> {
    return this.change(user, () => firstValueFrom(this.api.setActive(user.id, active)));
  }

  private async change(user: UserAccount, action: () => Promise<UserAccount>): Promise<void> {
    this.busyId.set(user.id);
    this.rowError.set(null);
    try {
      const updated = await action();
      this.users.update((users) => users.map((u) => (u.id === updated.id ? updated : u)));
    } catch (error) {
      this.rowError.set({ id: user.id, message: error instanceof Error ? error.message : 'Could not change the account.' });
    } finally {
      this.busyId.set(null);
    }
  }
}
