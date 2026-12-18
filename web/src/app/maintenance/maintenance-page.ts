import { httpResource } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, effect, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { AuthService } from '../core/auth';
import { friendlyMessage } from '../core/floor-api';
import { formatAge, formatClock, formatDecimal, formatDuration } from '../core/format';
import { MaintenanceApi } from '../core/maintenance-api';
import {
  ALERT_TITLES,
  Alert,
  MachineReliability,
  ReliabilityReport,
  SEVERITY_LABELS,
  WORK_ORDER_STATUS_LABELS,
  WorkOrder,
  WorkOrderStatus,
} from '../core/models';

const REFRESH_MS = 15_000;
const TIME_ZONE = 'Asia/Kolkata';
const RELIABILITY_ROWS = 12;

/** Work orders, machine reliability (MTBF and MTTR) and the last day's alerts. */
@Component({
  selector: 'mp-maintenance-page',
  imports: [RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './maintenance-page.html',
  styleUrl: './maintenance-page.scss',
})
export class MaintenancePage {
  private readonly api = inject(MaintenanceApi);
  protected readonly auth = inject(AuthService);

  protected readonly days = signal(7);
  protected readonly now = signal(Date.now());

  protected readonly orders = httpResource<WorkOrder[]>(() => `/api/work-orders?days=${this.days()}`);
  protected readonly reliability = httpResource<ReliabilityReport>(
    () => `/api/maintenance/reliability?days=${this.days()}`,
  );
  protected readonly history = httpResource<Alert[]>(() => '/api/alerts?open=false&hours=24');

  protected readonly report = computed(() => (this.reliability.hasValue() ? this.reliability.value() : undefined));
  protected readonly error = computed(() => {
    const error = this.orders.error() ?? this.reliability.error() ?? this.history.error();
    return error ? friendlyMessage(error) : null;
  });

  protected readonly columns = computed(() => {
    const all = this.orders.hasValue() ? this.orders.value() : [];
    const by = (status: WorkOrderStatus) => all.filter((o) => o.status === status);
    return [
      { status: 'open' as const, label: 'Open', orders: sortByUrgency(by('open')) },
      { status: 'inProgress' as const, label: 'In progress', orders: sortByUrgency(by('inProgress')) },
      { status: 'done' as const, label: 'Done', orders: by('done') },
    ];
  });

  protected readonly showAllMachines = signal(false);
  protected readonly machines = computed<MachineReliability[]>(() => {
    const rows = (this.report()?.machines ?? []).filter((m) => m.failures > 0);
    return this.showAllMachines() ? rows : rows.slice(0, RELIABILITY_ROWS);
  });
  protected readonly machinesWithFailures = computed(() => (this.report()?.machines ?? []).filter((m) => m.failures > 0).length);
  private readonly maxMtbf = computed(() => Math.max(1, ...this.machines().map((m) => m.mtbfHours ?? 0)));

  protected readonly alerts = computed(() => (this.history.hasValue() ? this.history.value() : []));

  /** The work order whose completion form is open, and the notes typed into it. */
  protected readonly completing = signal<number | null>(null);
  protected readonly notes = signal('');
  protected readonly busyId = signal<number | null>(null);
  protected readonly actionError = signal<{ id: number; message: string } | null>(null);

  protected readonly titles = ALERT_TITLES;
  protected readonly severities = SEVERITY_LABELS;
  protected readonly statuses = WORK_ORDER_STATUS_LABELS;

  constructor() {
    effect((onCleanup) => {
      const timer = setInterval(() => {
        this.now.set(Date.now());
        if (document.visibilityState !== 'hidden') {
          this.orders.reload();
          this.history.reload();
        }
      }, REFRESH_MS);
      onCleanup(() => clearInterval(timer));
    });
  }

  protected setDays(days: number): void {
    this.days.set(days);
    this.showAllMachines.set(false);
  }

  protected async start(order: WorkOrder): Promise<void> {
    await this.act(order, () => firstValueFrom(this.api.startWorkOrder(order.id)));
  }

  protected openCompletion(order: WorkOrder): void {
    this.completing.set(order.id);
    this.notes.set('');
  }

  protected async complete(order: WorkOrder): Promise<void> {
    await this.act(order, () => firstValueFrom(this.api.completeWorkOrder(order.id, this.notes())));
    if (!this.actionError()) {
      this.completing.set(null);
      this.reliability.reload();
    }
  }

  private async act(order: WorkOrder, action: () => Promise<WorkOrder>): Promise<void> {
    this.busyId.set(order.id);
    this.actionError.set(null);
    try {
      const updated = await action();
      this.orders.update((orders) => orders?.map((o) => (o.id === updated.id ? updated : o)));
      this.history.reload();
    } catch (error) {
      this.actionError.set({ id: order.id, message: error instanceof Error ? error.message : 'Something went wrong.' });
    } finally {
      this.busyId.set(null);
    }
  }

  protected subject(order: WorkOrder | Alert): string {
    return order.machineCode ?? order.sectionCode;
  }

  protected age(iso: string): string {
    return formatAge(this.now() - Date.parse(iso));
  }

  protected clock(iso: string): string {
    return formatClock(iso, TIME_ZONE);
  }

  /** Time from raising the work order to finishing it. */
  protected turnaround(order: WorkOrder): string {
    return order.completedAt ? formatDuration(Date.parse(order.completedAt) - Date.parse(order.createdAt)) : '';
  }

  protected after(from: string, to: string | null): string {
    return to ? formatDuration(Date.parse(to) - Date.parse(from)) : '—';
  }

  protected hours(value: number | null): string {
    return value === null ? '—' : formatDecimal(value);
  }

  protected mtbfWidth(machine: MachineReliability): number {
    return ((machine.mtbfHours ?? 0) / this.maxMtbf()) * 100;
  }
}

function sortByUrgency(orders: WorkOrder[]): WorkOrder[] {
  return [...orders].sort(
    (a, b) =>
      (a.priority === 'urgent' ? 0 : 1) - (b.priority === 'urgent' ? 0 : 1) ||
      Date.parse(a.createdAt) - Date.parse(b.createdAt),
  );
}
