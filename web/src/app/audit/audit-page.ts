import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { AdminApi } from '../core/admin-api';
import { AUDIT_LABELS, AuditAction, AuditEntry } from '../core/models';

const TIME_ZONE = 'Asia/Kolkata';
const STAMP = new Intl.DateTimeFormat('en-IN', {
  day: 'numeric',
  month: 'short',
  hour: '2-digit',
  minute: '2-digit',
  second: '2-digit',
  hour12: false,
  timeZone: TIME_ZONE,
});

/** Who did what, newest first: sign-ins, scenarios, stop reasons, alerts, work orders and account changes. */
@Component({
  selector: 'mp-audit-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './audit-page.html',
  styleUrl: './audit-page.scss',
})
export class AuditPage {
  private readonly api = inject(AdminApi);

  protected readonly labels = AUDIT_LABELS;
  protected readonly actions = Object.keys(AUDIT_LABELS) as AuditAction[];
  protected readonly days = signal(7);
  protected readonly action = signal<AuditAction | ''>('');
  protected readonly entries = signal<AuditEntry[]>([]);
  protected readonly before = signal<number | null>(null);
  protected readonly loading = signal(false);
  protected readonly error = signal<string | null>(null);

  constructor() {
    void this.load(false);
  }

  protected setDays(days: number): Promise<void> {
    this.days.set(days);
    return this.load(false);
  }

  protected setAction(action: AuditAction | ''): Promise<void> {
    this.action.set(action);
    return this.load(false);
  }

  protected async load(more: boolean): Promise<void> {
    this.loading.set(true);
    this.error.set(null);
    try {
      const page = await firstValueFrom(
        this.api.audit({ days: this.days(), action: this.action(), before: more ? this.before() : null }),
      );
      this.entries.update((entries) => (more ? [...entries, ...page.entries] : page.entries));
      this.before.set(page.before);
    } catch (error) {
      this.error.set(error instanceof Error ? error.message : 'Could not load the audit log.');
    } finally {
      this.loading.set(false);
    }
  }

  protected stamp(entry: AuditEntry): string {
    return STAMP.format(new Date(entry.at));
  }

  /** Failed sign-ins and deactivations stand out; everything else reads as routine. */
  protected tone(entry: AuditEntry): 'warn' | 'normal' {
    return entry.action === 'signInFailed' || entry.action === 'userDeactivated' || entry.action === 'alertAutoEscalated'
      ? 'warn'
      : 'normal';
  }
}
