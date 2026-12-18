import { ChangeDetectionStrategy, Component, computed, inject, input, linkedSignal, output, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { AuthService } from '../core/auth';
import { FloorApi } from '../core/floor-api';
import { MaintenanceApi } from '../core/maintenance-api';
import { formatDecimal, formatDuration, formatInteger, formatPercent } from '../core/format';
import { ALERT_TITLES, Alert, STATE_LABELS, STOP_REASONS, WorkOrderPriority } from '../core/models';
import { HISTORY_WINDOW_MS, SelectedMachine, SpeedPoint } from './floor-store';
import { Sparkline } from './sparkline';

/** Details of the selected machine, updating live. */
@Component({
  selector: 'mp-machine-drawer',
  imports: [Sparkline],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '(document:keydown.escape)': 'closed.emit()' },
  templateUrl: './machine-drawer.html',
  styleUrl: './machine-drawer.scss',
})
export class MachineDrawer {
  private readonly maintenance = inject(MaintenanceApi);
  private readonly floorApi = inject(FloorApi);
  protected readonly auth = inject(AuthService);

  readonly selection = input.required<SelectedMachine>();
  /** The machine's open alerts. */
  readonly alerts = input<Alert[]>([]);
  /** For a replay: no speed (the minute data does not keep it) and nothing to act on. */
  readonly replay = input(false);
  readonly history = input<SpeedPoint[]>([]);
  readonly now = input(Date.now());
  readonly closed = output<void>();

  protected readonly historyWindowMs = HISTORY_WINDOW_MS;
  protected readonly titles = ALERT_TITLES;

  private readonly code = computed(() => this.selection().machine.code);
  /** Reset when another machine is selected, but not by the live updates of this one. */
  protected readonly orderTitle = linkedSignal({ source: this.code, computation: (code) => `${code}: ` });
  protected readonly orderPriority = linkedSignal<string, WorkOrderPriority>({ source: this.code, computation: () => 'normal' });
  protected readonly message = linkedSignal<string, { text: string; error: boolean } | null>({
    source: this.code,
    computation: () => null,
  });
  protected readonly busy = signal(false);
  /** On the public demo, text one visitor types would be shown to every other, so work orders get a standard title. */
  protected readonly publicDemo = computed(() => this.auth.me()?.publicDemo ?? false);
  protected readonly canRaise = computed(
    () => this.publicDemo() || this.orderTitle().trim().length > this.code().length + 2,
  );

  protected async raiseWorkOrder(): Promise<void> {
    const { machine } = this.selection();
    await this.run(async () => {
      const order = await firstValueFrom(
        this.maintenance.createWorkOrder({
          title: this.publicDemo() ? `Check ${machine.code}` : this.orderTitle().trim(),
          machineId: machine.id,
          priority: this.orderPriority(),
        }),
      );
      this.orderTitle.set(`${machine.code}: `);
      return `Work order ${order.id} raised. Track it on the maintenance page.`;
    });
  }

  protected overheat(): Promise<void> {
    return this.run(async () => (await firstValueFrom(this.floorApi.overheat(this.code()))).message);
  }

  private async run(action: () => Promise<string>): Promise<void> {
    this.busy.set(true);
    this.message.set(null);
    try {
      this.message.set({ text: await action(), error: false });
    } catch (error) {
      this.message.set({ text: error instanceof Error ? error.message : 'Something went wrong.', error: true });
    } finally {
      this.busy.set(false);
    }
  }

  protected readonly state = computed(() => this.selection().live?.state ?? 'offline');
  protected readonly stateLabel = computed(() => STATE_LABELS[this.state()]);
  protected readonly reason = computed(() => {
    const live = this.selection().live;
    return live && live.state !== 'running' && live.state !== 'offline' ? STOP_REASONS[live.stopCode] : null;
  });
  protected readonly since = computed(() => {
    const live = this.selection().live;
    return live ? formatDuration(this.now() - Date.parse(live.stateSince)) : null;
  });

  protected readonly speed = computed(() => {
    const live = this.selection().live;
    return live ? formatInteger(live.speed) : '—';
  });
  protected readonly speedOfRated = computed(() => {
    const { live, machine } = this.selection();
    return live ? formatPercent(live.speed / machine.ratedSpeed) : '—';
  });
  protected readonly efficiency = computed(() => {
    const live = this.selection().live;
    return live && live.state !== 'offline' ? formatPercent(live.efficiency) : '—';
  });
  protected readonly breaks = computed(() => {
    const live = this.selection().live;
    return live && live.state !== 'offline' ? formatDecimal(live.breaksPerHour) : '—';
  });
  protected readonly temperature = computed(() => {
    const live = this.selection().live;
    return live && live.state !== 'offline' && Number.isFinite(live.temperatureC) ? formatDecimal(live.temperatureC) : '—';
  });
  protected readonly humidity = computed(() => {
    const live = this.selection().live;
    return live && live.state !== 'offline' && Number.isFinite(live.humidityPct) ? formatDecimal(live.humidityPct) : '—';
  });
  protected readonly ratedSpeed = computed(() => formatInteger(this.selection().machine.ratedSpeed));
  protected readonly ratedOutput = computed(() => formatInteger(this.selection().machine.ratedOutputKgPerHour));
}
