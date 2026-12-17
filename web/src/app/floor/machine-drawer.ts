import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { formatDecimal, formatDuration, formatInteger, formatPercent } from '../core/format';
import { STATE_LABELS, STOP_REASONS } from '../core/models';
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
  readonly selection = input.required<SelectedMachine>();
  readonly history = input<SpeedPoint[]>([]);
  readonly now = input(Date.now());
  readonly closed = output<void>();

  protected readonly historyWindowMs = HISTORY_WINDOW_MS;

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
    return live && live.state !== 'offline' ? formatDecimal(live.temperatureC) : '—';
  });
  protected readonly humidity = computed(() => {
    const live = this.selection().live;
    return live && live.state !== 'offline' ? formatDecimal(live.humidityPct) : '—';
  });
  protected readonly ratedSpeed = computed(() => formatInteger(this.selection().machine.ratedSpeed));
  protected readonly ratedOutput = computed(() => formatInteger(this.selection().machine.ratedOutputKgPerHour));
}
