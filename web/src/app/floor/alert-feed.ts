import { ChangeDetectionStrategy, Component, computed, inject, input, output, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Observable, firstValueFrom } from 'rxjs';
import { formatAge, formatClock } from '../core/format';
import { MaintenanceApi } from '../core/maintenance-api';
import { ALERT_TITLES, Alert, SEVERITY_LABELS, WORK_ORDER_STATUS_LABELS } from '../core/models';

const COLLAPSED_COUNT = 4;

/**
 * The open alerts on the live floor, most urgent first, with what people can do about each one: acknowledge it,
 * escalate it to the supervisor, or raise a maintenance work order.
 */
@Component({
  selector: 'mp-alert-feed',
  imports: [RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './alert-feed.html',
  styleUrl: './alert-feed.scss',
})
export class AlertFeed {
  private readonly api = inject(MaintenanceApi);

  /** Open alerts, already sorted most urgent first. */
  readonly alerts = input.required<Alert[]>();
  readonly now = input.required<number>();
  readonly timeZone = input.required<string>();
  /** For a replay: the alerts as they stood, without actions. */
  readonly readonly = input(false);
  /** Whether the signed-in user's role may act on alerts. */
  readonly canAct = input(true);
  readonly selectMachine = output<number>();
  /** An alert the API returned after an action. */
  readonly changed = output<Alert>();

  protected readonly expanded = signal(false);
  protected readonly busyId = signal<number | null>(null);
  protected readonly error = signal<{ id: number; message: string } | null>(null);

  protected readonly visible = computed(() =>
    this.expanded() ? this.alerts() : this.alerts().slice(0, COLLAPSED_COUNT),
  );
  protected readonly hidden = computed(() => Math.max(0, this.alerts().length - COLLAPSED_COUNT));
  protected readonly criticalCount = computed(() => this.alerts().filter((a) => a.severity === 'critical').length);

  protected readonly titles = ALERT_TITLES;
  protected readonly severities = SEVERITY_LABELS;
  protected readonly orderStatuses = WORK_ORDER_STATUS_LABELS;

  protected raised(alert: Alert): string {
    return `Raised ${formatClock(alert.raisedAt, this.timeZone())}, ${formatAge(this.now() - Date.parse(alert.raisedAt))}`;
  }

  protected subject(alert: Alert): string {
    return alert.machineCode ?? alert.sectionName;
  }

  protected acknowledge(alert: Alert): Promise<void> {
    return this.act(alert, this.api.acknowledge(alert.id));
  }

  protected escalate(alert: Alert): Promise<void> {
    return this.act(alert, this.api.escalate(alert.id));
  }

  protected async raiseWorkOrder(alert: Alert): Promise<void> {
    this.busyId.set(alert.id);
    this.error.set(null);
    try {
      const order = await firstValueFrom(this.api.raiseWorkOrder(alert.id));
      this.changed.emit({
        ...alert,
        workOrderId: order.id,
        workOrderStatus: order.status,
        acknowledgedAt: alert.acknowledgedAt ?? order.createdAt,
      });
    } catch (error) {
      this.fail(alert, error);
    } finally {
      this.busyId.set(null);
    }
  }

  private async act(alert: Alert, request: Observable<Alert>): Promise<void> {
    this.busyId.set(alert.id);
    this.error.set(null);
    try {
      this.changed.emit(await firstValueFrom(request));
    } catch (error) {
      this.fail(alert, error);
    } finally {
      this.busyId.set(null);
    }
  }

  private fail(alert: Alert, error: unknown): void {
    this.error.set({ id: alert.id, message: error instanceof Error ? error.message : 'Something went wrong.' });
  }
}
